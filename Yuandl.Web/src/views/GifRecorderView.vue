<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { ElMessage } from 'element-plus'

import { HostCallError, hostApi, isDomainAvailable } from '@/api/host'
import { HostMessageNames, type GifDonePayload, type GifStatePayload } from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import type { GifRecorderPhaseName } from '@/types/host'

/**
 * GIF 录制
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Mediaing/GifGatherPage`（xaml 43 + cs 62 + VM 294 行）
 * 与配套的 `Views/GifGatherWindow`（覆盖层）+ `Controls/GifGatherTools`（工具条）。
 *
 * 🔴 **链路分工**：屏幕捕获、全屏选区覆盖层、逐帧 GIF 编码**全部在宿主**
 * （浏览器碰不到屏幕 DC，产物又是本地文件）；本页只做三件事 ——
 * 配置参数、发起会话、把成品 GIF 显示出来。
 *
 * 🔴 **本页不画选区**：选区覆盖层是原生窗口（要盖在所有程序之上、还要能被排除出
 * 屏幕捕获），故不归 Vue。这也符合"外壳归原生、内容归 Vue"的分界。
 *
 * 与旧实现的差异（均见 README §6.55）：
 *   · 帧率做成可调（旧版固定 20）；输出目录可选（旧版强制桌面）；
 *   · 覆盖层用 `WDA_EXCLUDEFROMCAPTURE` 排除出捕获，红框/工具条都不会进成品；
 *   · 录制中覆盖层打开鼠标穿透，用户可以继续操作别的程序去"制造要录的画面"；
 *   · 宿主窗口在录制结束后会还原（旧版把还原那行注释掉了，窗口一直最小化）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 输出目录（空串 = 让宿主取桌面，与旧版默认一致） */
const outputDirectory = ref('')
/** 是否把鼠标指针画进每一帧（旧版「录制鼠标」复选框，默认勾选） */
const includeCursor = ref(true)
/** 目标帧率；旧版是写死的 20，这里做成可调（宿主会把越界值夹到 5–30） */
const fps = ref(20)

/** 宿主下发的会话状态 */
const phase = ref<GifRecorderPhaseName>('Idle')
const frameCount = ref(0)
const elapsedSeconds = ref(0)
const regionWidth = ref(0)
const regionHeight = ref(0)

/** 最近一次的收尾结果 */
const result = ref<GifDonePayload | null>(null)

/** 成品预览（`data:` URL）；浏览器对 GIF 是原生逐帧播放的，不需要额外的动图库 */
const previewUrl = ref('')
const previewLoading = ref(false)
/** 体积过大的成品不自动读进内存，改为用户点击后再读 */
const previewSkipped = ref(false)

/** 单次发起请求在飞（防连点） */
const beginPending = ref(false)

/** 自动预览的体积门槛：超过就等用户点（Base64 会让字符串膨胀约 1/3） */
const AUTO_PREVIEW_LIMIT = 24 * 1024 * 1024

const fpsOptions = [
  { label: '5 fps（文件最小）', value: 5 },
  { label: '10 fps', value: 10 },
  { label: '15 fps', value: 15 },
  { label: '20 fps（与旧版一致）', value: 20 },
  { label: '25 fps', value: 25 },
  { label: '30 fps（最流畅、文件最大）', value: 30 },
]

/** 会话是否还没收尾 */
const sessionActive = computed(
  () => phase.value === 'Selecting' || phase.value === 'Recording' || phase.value === 'Paused',
)

/** 是否正在录（工具条上的暂停/完成才有意义） */
const recording = computed(() => phase.value === 'Recording' || phase.value === 'Paused')

const phaseText = computed(() => {
  switch (phase.value) {
    case 'Selecting':
      return '等待框选区域'
    case 'Recording':
      return '录制中'
    case 'Paused':
      return '已暂停'
    case 'Finished':
      return '已完成'
    case 'Canceled':
      return '已取消'
    default:
      return '空闲'
  }
})

const phaseTagType = computed(() => {
  switch (phase.value) {
    case 'Recording':
      return 'danger'
    case 'Paused':
      return 'warning'
    case 'Selecting':
      return 'primary'
    case 'Finished':
      return 'success'
    default:
      return 'info'
  }
})

const timerText = computed(() => {
  const total = Math.max(0, Math.floor(elapsedSeconds.value))
  const minutes = String(Math.floor(total / 60)).padStart(2, '0')
  const seconds = String(total % 60).padStart(2, '0')
  return `${minutes}:${seconds}`
})

const regionText = computed(() =>
  regionWidth.value > 0 ? `${regionWidth.value} × ${regionHeight.value}` : '—',
)

const outputDirectoryText = computed(() => outputDirectory.value || '桌面（默认）')

/** 成品体积的可读文本 */
function formatBytes(bytes: number): string {
  if (!bytes || bytes <= 0) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit += 1
  }
  return `${value.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`
}

/** GIF 自身时长（各帧延迟之和，不含暂停） */
function formatGifDuration(ms: number): string {
  if (!ms || ms <= 0) return '—'
  const total = ms / 1000
  const minutes = Math.floor(total / 60)
  const seconds = total - minutes * 60
  return minutes > 0 ? `${minutes} 分 ${seconds.toFixed(1)} 秒` : `${seconds.toFixed(1)} 秒`
}

function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message
  return cause instanceof Error ? cause.message : String(cause)
}

// ----------------------------------------------------------------------------
// 宿主消息
// ----------------------------------------------------------------------------

function applyState(payload: GifStatePayload): void {
  phase.value = payload.phase
  frameCount.value = payload.frameCount
  elapsedSeconds.value = payload.elapsedSeconds
  regionWidth.value = payload.regionWidth
  regionHeight.value = payload.regionHeight
}

function onState(payload: GifStatePayload): void {
  applyState(payload)
}

async function onDone(payload: GifDonePayload): Promise<void> {
  phase.value = payload.canceled ? 'Canceled' : 'Finished'
  frameCount.value = payload.frameCount

  result.value = payload
  previewUrl.value = ''
  previewSkipped.value = false

  if (payload.error) {
    ElMessage.error(`录制失败：${payload.error}`)
    return
  }

  if (payload.canceled || !payload.filePath) {
    ElMessage.info('已取消录制，未生成文件')
    return
  }

  ElMessage.success(
    `录制完成：${payload.fileName}（${payload.frameCount} 帧 · ${formatBytes(payload.sizeBytes)}）`,
  )

  if (payload.sizeBytes > AUTO_PREVIEW_LIMIT) {
    previewSkipped.value = true
    return
  }

  await loadPreview()
}

// ----------------------------------------------------------------------------
// 动作
// ----------------------------------------------------------------------------

async function onBegin(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('当前环境没有宿主桥接，GIF 录制不可用')
    return
  }

  beginPending.value = true
  // 清掉上一次的成品，避免"新会话开着、旧图还挂在旁边"造成误读
  result.value = null
  previewUrl.value = ''
  previewSkipped.value = false
  frameCount.value = 0
  elapsedSeconds.value = 0

  try {
    await hostApi.gif.begin({
      includeCursor: includeCursor.value,
      fps: fps.value,
      outputDirectory: outputDirectory.value,
    })
    phase.value = 'Selecting'
  } catch (cause) {
    ElMessage.error(describeError(cause))
  } finally {
    beginPending.value = false
  }
}

async function onCancel(): Promise<void> {
  try {
    await hostApi.gif.cancel()
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onPickDirectory(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: '选择 GIF 保存目录' })
    if (!picked.canceled && picked.path) {
      outputDirectory.value = picked.path
    }
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

function onResetDirectory(): void {
  outputDirectory.value = ''
}

async function loadPreview(): Promise<void> {
  const path = result.value?.filePath
  if (!path) return

  previewLoading.value = true
  try {
    const data = await hostApi.file.readBase64(path)
    previewUrl.value = `data:${data.mimeType || 'image/gif'};base64,${data.base64}`
    previewSkipped.value = false
  } catch (cause) {
    ElMessage.error(`读取成品失败：${describeError(cause)}`)
  } finally {
    previewLoading.value = false
  }
}

async function onOpenLocation(): Promise<void> {
  if (!result.value?.filePath) return
  try {
    await hostApi.native.revealInExplorer(result.value.filePath)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onOpenFile(): Promise<void> {
  if (!result.value?.filePath) return
  try {
    await hostApi.native.openPath(result.value.filePath)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onSaveAs(): Promise<void> {
  const source = result.value
  if (!source?.filePath) return

  try {
    const picked = await hostApi.file.pickSave({
      title: '另存为 GIF',
      filter: 'GIF 动图 (*.gif)|*.gif|所有文件 (*.*)|*.*',
      fileName: source.fileName || 'recording.gif',
    })

    if (picked.canceled || !picked.path) return

    // 用户可能把扩展名删了 —— 补回 .gif，否则双击打不开
    const target = /\.gif$/i.test(picked.path) ? picked.path : `${picked.path}.gif`
    const data = await hostApi.file.readBase64(source.filePath)
    await hostApi.file.writeBase64(target, data.base64)

    ElMessage.success(`已另存为 ${target}`)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<GifStatePayload>(HostMessageNames.GifState, onState))
  disposers.push(onHostEvent<GifDonePayload>(HostMessageNames.GifDone, (payload) => void onDone(payload)))

  if (!nativeBridgeAvailable) return

  try {
    // 页面重挂时对齐：过程通知是"尽力而为"的，挂载前的推送已经丢了
    applyState(await hostApi.gif.state())
  } catch {
    // 会话查询失败不影响本页可用性，静默按 Idle 处理
  }
})

onUnmounted(() => {
  for (const dispose of disposers) dispose()

  // ⚠️ 只在"还在框选"阶段放弃会话；已经在录就让它跑完（收尾结果照样会推到下次挂载的页面）
  if (sessionActive.value && nativeBridgeAvailable) {
    void hostApi.gif.reset().catch(() => {})
  }
})
</script>

<template>
  <div class="gif-recorder">
    <el-card shadow="never" class="settings">
      <template #header>
        <div class="card-header">
          <span>录制设置</span>
          <el-tag :type="phaseTagType" size="small" effect="dark">{{ phaseText }}</el-tag>
        </div>
      </template>

      <div class="field">
        <div class="field-label">录制鼠标</div>
        <el-checkbox v-model="includeCursor" :disabled="sessionActive">
          把鼠标指针画进每一帧
        </el-checkbox>
      </div>

      <div class="field">
        <div class="field-label">帧率</div>
        <el-select v-model="fps" :disabled="sessionActive" class="fill">
          <el-option v-for="item in fpsOptions" :key="item.value" :label="item.label" :value="item.value" />
        </el-select>
      </div>

      <div class="field">
        <div class="field-label">保存目录</div>
        <el-input :model-value="outputDirectoryText" readonly>
          <template #append>
            <el-button :disabled="sessionActive" @click="onPickDirectory">选择</el-button>
          </template>
        </el-input>
        <el-button v-if="outputDirectory" link type="primary" :disabled="sessionActive" @click="onResetDirectory">
          恢复为桌面
        </el-button>
      </div>

      <div class="actions">
        <el-button type="primary" :loading="beginPending" :disabled="sessionActive" @click="onBegin">
          开始录制
        </el-button>
        <el-button v-if="sessionActive" @click="onCancel">取消录制</el-button>
      </div>

      <el-descriptions :column="2" border size="small" class="stats">
        <el-descriptions-item label="计时">{{ timerText }}</el-descriptions-item>
        <el-descriptions-item label="已录帧数">{{ frameCount }}</el-descriptions-item>
        <el-descriptions-item label="录制区域" :span="2">{{ regionText }}</el-descriptions-item>
      </el-descriptions>

      <el-alert v-if="phase === 'Selecting'" type="primary" :closable="false" show-icon class="hint">
        <template #title>请在屏幕上的覆盖层里框选录制区域</template>
        把光标停在某个窗口上可直接框住它；框好后点控制条上的「开始录制」。按 Esc 或点右键取消。
      </el-alert>

      <el-alert v-else-if="recording" type="warning" :closable="false" show-icon class="hint">
        <template #title>录制进行中</template>
        控制条上可暂停 / 继续；点「完成」结束并保存 GIF。录制期间你可以正常操作其他窗口，
        覆盖层与控制条都不会被录进画面。
      </el-alert>

      <el-alert v-else type="info" :closable="false" show-icon class="hint">
        <template #title>关于 GIF 录制</template>
        开始后宿主会先把本窗口最小化，再弹出全屏选区覆盖层。成品默认保存到桌面，
        文件名形如 <code>2026-01-01-09-30-00.gif</code>。
      </el-alert>
    </el-card>

    <el-card shadow="never" class="preview">
      <template #header>
        <div class="card-header">
          <span>成品预览</span>
          <div v-if="result && !result.canceled && result.filePath" class="header-actions">
            <el-button link type="primary" @click="onOpenFile">打开</el-button>
            <el-button link type="primary" @click="onOpenLocation">所在文件夹</el-button>
            <el-button link type="primary" @click="onSaveAs">另存为…</el-button>
          </div>
        </div>
      </template>

      <div class="preview-body">
        <el-empty v-if="!result" description="还没有录制成品">
          <template #description>
            <p>还没有录制成品</p>
            <p class="muted">左侧选好参数后点「开始录制」，框选一块区域即可。</p>
          </template>
        </el-empty>

        <el-empty v-else-if="result.canceled" :description="result.error || '本次录制已取消'" />

        <template v-else>
          <div v-if="previewUrl" class="preview-stage">
            <img :src="previewUrl" alt="录制的 GIF" />
          </div>

          <div v-else-if="previewSkipped" class="preview-stage skipped">
            <p>成品体积较大（{{ formatBytes(result.sizeBytes) }}），已跳过自动预览以免占满内存。</p>
            <el-button :loading="previewLoading" @click="loadPreview">仍然加载预览</el-button>
          </div>

          <div v-else class="preview-stage skipped">
            <el-button :loading="previewLoading" @click="loadPreview">加载预览</el-button>
          </div>

          <el-descriptions :column="3" border size="small" class="result-meta">
            <el-descriptions-item label="文件名">{{ result.fileName }}</el-descriptions-item>
            <el-descriptions-item label="体积">{{ formatBytes(result.sizeBytes) }}</el-descriptions-item>
            <el-descriptions-item label="帧数">{{ result.frameCount }}</el-descriptions-item>
            <el-descriptions-item label="动画时长">{{ formatGifDuration(result.durationMs) }}</el-descriptions-item>
            <el-descriptions-item label="画面尺寸">{{ result.width }} × {{ result.height }}</el-descriptions-item>
            <el-descriptions-item label="保存位置">
              <span class="path" :title="result.filePath">{{ result.filePath }}</span>
            </el-descriptions-item>
          </el-descriptions>
        </template>
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.gif-recorder {
  display: flex;
  gap: 12px;
  height: 100%;
  align-items: stretch;
}

.settings {
  width: 340px;
  flex: 0 0 340px;
  overflow: auto;
}

.preview {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.preview :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.header-actions {
  display: flex;
  gap: 4px;
}

.field {
  margin-bottom: 14px;
}

.field-label {
  margin-bottom: 6px;
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.fill {
  width: 100%;
}

.actions {
  display: flex;
  gap: 8px;
  margin-bottom: 14px;
}

.stats {
  margin-bottom: 12px;
}

.hint {
  margin-top: 4px;
}

.preview-body {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.preview-stage {
  flex: 1;
  min-height: 120px;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: auto;
  padding: 12px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.preview-stage img {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
}

.preview-stage.skipped {
  flex-direction: column;
  gap: 10px;
  text-align: center;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.result-meta {
  flex: 0 0 auto;
}

.path {
  word-break: break-all;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}
</style>
