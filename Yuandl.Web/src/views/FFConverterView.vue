<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'

import { hostApi, isDomainAvailable } from '@/api/host'
import {
  HostMessageNames,
  type FFConverterDonePayload,
  type FFConverterLogPayload,
  type FFConverterProgressPayload,
} from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import { HostCallError } from '@/api/bridge'
import type { FFmpegJobDto, FFmpegJobStatus } from '@/types/host'

/**
 * 音视频格式转换
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Converters/FFConverterPage`（xaml 84 + cs 116 + VM 278 行）。
 *
 * 🔴 **链路分工**：转码（起 ffmpeg.exe 子进程 / 解析进度流 / 写本地文件 / 进程级并行）
 * **全部在宿主**（Services/FFConverter）；本页只负责 —— 选文件夹、选格式、建表格、
 * 展示逐行进度与日志。
 *
 * 🔴 **与旧版的刻意差异**（登记在 README §6.62）：
 *   · 不再截断前 30 秒（旧版 `MaxVideoDuration=30s` 是旧实现最要命的缺陷）；
 *   · 按目标格式类别分流参数（视频/音频），避免"MP3 目标却带视频轨"；
 *   · 并发度可配（旧版实际串行）；
 *   · 以 `taskId` 精确对行（旧版按文件名匹配，同名文件会串）。
 *
 * 旧版文案逐字保留：「要转换的格式不能为空.」「媒体文件夹不能为空.」「输出文件夹不能为空.」
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 输入文件夹里展开出的媒体文件绝对路径 */
const inputFiles = ref<string[]>([])
/** 输出文件夹（写盘目录） */
const outputFolder = ref('')
/** 选中的目标格式（大写） */
const format = ref('MP4')
/** 可选格式（宿主返回；未连接时给一份与宿主一致的兜底） */
const formats = ref<string[]>([
  'MP4', 'AVI', 'MKV', 'MOV', 'WMV', 'FLV', 'WEBM', 'MPEG', 'M4V', 'TS', '3GP', 'F4V', 'RMVB',
  'MP3', 'WAV', 'M4A', 'AAC', 'FLAC', 'OGG', 'WMA', 'ALAC', 'AIFF', 'PCM', 'AC3', 'DSD',
])

/** 并发度；0 = 自动（宿主按 CPU 核数/2） */
const maxParallel = ref(0)

/** ffmpeg 可用性 */
const ffmpegPath = ref('')
const ffmpegAvailable = ref(true)
const probing = ref(false)

/** 会话是否在跑（决定按钮文案「开始转换」/「停止转换」） */
const running = ref(false)
/** 每个 taskId 一个任务行 */
const jobs = reactive(new Map<string, FFmpegJobDto>())
/** 表格行（数组视图，保持插入顺序） */
const jobRows = ref<FFmpegJobDto[]>([])

/** 会话日志（追加；上限 500 行，照旧版 `FFConverterPage.xaml.cs`） */
const logLines = ref<string[]>([])
const LOG_MAX_LINES = 500

const logBox = ref<HTMLDivElement | null>(null)

const startDisabled = computed(
  () => running.value || !ffmpegAvailable.value || inputFiles.value.length === 0 || !outputFolder.value,
)

const summary = computed(() => {
  const total = jobRows.value.length
  const done = jobRows.value.filter((j) => j.status === 'Completed').length
  const failed = jobRows.value.filter((j) => j.status === 'Failed').length
  const canceled = jobRows.value.filter((j) => j.status === 'Canceled').length
  return { total, done, failed, canceled }
})

function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message
  return cause instanceof Error ? cause.message : String(cause)
}

// ----------------------------------------------------------------------------
// 格式化辅助（旧版 `FileHelper.FormatSize` 的等价物：0.## B/KB/MB/GB）
// ----------------------------------------------------------------------------

function formatSize(bytes: number): string {
  if (!bytes || bytes < 0) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  const rounded = Math.round(value * 100) / 100
  return `${Number.isInteger(rounded) ? rounded : rounded.toFixed(2).replace(/0+$/, '').replace(/\.$/, '')} ${units[unit]}`
}

const statusText: Record<FFmpegJobStatus, string> = {
  Pending: '等待中',
  Running: '转换中',
  Completed: '已完成',
  Canceled: '已取消',
  Failed: '失败',
}

const statusType: Record<FFmpegJobStatus, 'info' | 'primary' | 'success' | 'warning' | 'danger'> = {
  Pending: 'info',
  Running: 'primary',
  Completed: 'success',
  Canceled: 'warning',
  Failed: 'danger',
}

/**
 * 状态标签的图标 —— **不只靠颜色传达状态**（WCAG 1.4.1：不能仅用颜色作为唯一信息载体）。
 * 色觉障碍用户靠形状也能区分「失败(叉) / 完成(勾) / 取消(停止) / 进行中(转圈)」。
 */
function statusIcon(status: FFmpegJobStatus): string {
  switch (status) {
    case 'Completed':
      return 'CircleCheck'
    case 'Failed':
      return 'CircleClose'
    case 'Canceled':
      return 'Remove'
    case 'Running':
      return 'Loading'
    default:
      return 'Clock'
  }
}

// ----------------------------------------------------------------------------
// 选择文件夹（宿主 file 域，返回绝对路径，不复制文件）
// ----------------------------------------------------------------------------

async function onPickInputFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: '选择要转换的媒体文件夹' })
    if (picked.canceled || !picked.path) return

    const listing = await hostApi.file.list(picked.path)
    inputFiles.value = listing.entries.filter((e) => !e.isDirectory).map((e) => e.fullPath)
    ElMessage.success(`已载入 ${inputFiles.value.length} 个文件`)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onPickOutputFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: '选择输出文件夹' })
    if (picked.canceled || !picked.path) return
    outputFolder.value = picked.path
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

// ----------------------------------------------------------------------------
// 日志
// ----------------------------------------------------------------------------

function pushLog(line: string): void {
  const stamp = new Date().toLocaleTimeString('zh-CN', { hour12: false })
  logLines.value.push(`${stamp} > ${line}`)
  if (logLines.value.length > LOG_MAX_LINES) {
    logLines.value.splice(0, logLines.value.length - LOG_MAX_LINES)
  }
  void scrollLogToBottom()
}

async function scrollLogToBottom(): Promise<void> {
  await Promise.resolve()
  const box = logBox.value
  if (box) box.scrollTop = box.scrollHeight
}

// ----------------------------------------------------------------------------
// 开始 / 停止转换
// ----------------------------------------------------------------------------

async function onStartOrStop(): Promise<void> {
  if (running.value) {
    await onStop()
    return
  }
  await onStart()
}

async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('当前环境没有宿主桥接，格式转换不可用')
    return
  }
  if (!ffmpegAvailable.value) {
    ElMessage.error('未检测到 ffmpeg.exe，无法转换')
    return
  }
  // 校验顺序与旧版一致：格式 → 媒体文件夹 → 输出文件夹
  if (!format.value) {
    ElMessage.error('要转换的格式不能为空.')
    return
  }
  if (inputFiles.value.length === 0) {
    ElMessage.error('媒体文件夹不能为空.')
    return
  }
  if (!outputFolder.value) {
    ElMessage.error('输出文件夹不能为空.')
    return
  }

  jobs.clear()
  jobRows.value = []
  logLines.value = []

  try {
    const result = await hostApi.ffConverter.start({
      inputs: inputFiles.value,
      outputFolder: outputFolder.value,
      format: format.value,
      maxParallel: maxParallel.value,
    })

    for (const job of result.jobs) {
      jobs.set(job.taskId, { ...job })
      jobRows.value.push(jobs.get(job.taskId)!)
    }
    running.value = true
    ElMessage.success(`已开始转换 ${result.jobs.length} 个文件（并发度 ${result.maxParallel}）`)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onStop(): Promise<void> {
  try {
    const confirmed = await ElMessageBox.confirm('确定要停止当前全部转换任务吗？', '停止转换', {
      type: 'warning',
      confirmButtonText: '停止',
      cancelButtonText: '继续转换',
    }).then(
      () => true,
      () => false,
    )
    if (!confirmed) return

    await hostApi.ffConverter.cancel()
    ElMessage.warning('已请求停止，正在结束进程…')
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

function onOpenOutputFolder(): void {
  if (!outputFolder.value) return
  void hostApi.native.openPath(outputFolder.value).catch((cause) => {
    ElMessage.error(describeError(cause))
  })
}

// ----------------------------------------------------------------------------
// 消息回推
// ----------------------------------------------------------------------------

function onProgress(payload: FFConverterProgressPayload): void {
  const job = jobs.get(payload.taskId)
  if (!job) return
  job.status = payload.status
  job.progress = payload.progress
  job.totalDuration = payload.totalDuration
  job.fps = payload.fps
  job.frame = payload.frame
  job.bitrate = payload.bitrate
  job.outputSizeBytes = payload.outputSizeBytes
  job.error = payload.error
}

function onDone(payload: FFConverterDonePayload): void {
  const job = jobs.get(payload.taskId)
  if (!job) return
  job.status = payload.status
  job.progress = payload.progress
  job.outputSizeBytes = payload.outputSizeBytes
  job.error = payload.error
  job.outputPath = payload.outputPath

  // 全部结束 → 放开按钮
  if (!jobRows.value.some((j) => j.status === 'Pending' || j.status === 'Running')) {
    running.value = false
    const { total, done, failed, canceled } = summary.value
    const parts = [`共 ${total} 个文件`, `成功 ${done}`]
    if (failed) parts.push(`失败 ${failed}`)
    if (canceled) parts.push(`取消 ${canceled}`)
    const text = `转换结束：${parts.join('，')}`
    if (failed) {
      ElMessage.error(text)
    } else if (canceled) {
      ElMessage.warning(text)
    } else {
      ElMessage.success(text)
    }
  }
}

function onLog(payload: FFConverterLogPayload): void {
  pushLog(payload.line)
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<FFConverterProgressPayload>(HostMessageNames.FFConverterProgress, onProgress))
  disposers.push(onHostEvent<FFConverterDonePayload>(HostMessageNames.FFConverterDone, onDone))
  disposers.push(onHostEvent<FFConverterLogPayload>(HostMessageNames.FFConverterLog, onLog))

  if (!nativeBridgeAvailable) {
    ffmpegAvailable.value = false
    return
  }

  probing.value = true
  try {
    const probe = await hostApi.ffConverter.probe()
    ffmpegAvailable.value = probe.available
    ffmpegPath.value = probe.ffmpegPath
    if (!probe.available) {
      pushLog('⚠️ 未检测到 ffmpeg.exe，请把它放到程序目录、配置 appsettings.json 的 Ffmpeg:Path，或设置环境变量 YUANDL_FFMPEG。')
    }

    const catalog = await hostApi.ffConverter.formats()
    if (catalog.formats.length > 0) formats.value = catalog.formats
  } catch (cause) {
    pushLog(`探测 ffmpeg 失败：${describeError(cause)}`)
  } finally {
    probing.value = false
  }
})

onUnmounted(() => {
  for (const dispose of disposers) dispose()
  if (nativeBridgeAvailable) {
    void hostApi.ffConverter.reset().catch(() => {})
  }
})
</script>

<template>
  <div class="ffconverter">
    <!-- 顶部：路径 + 格式 + 操作 -->
    <section class="toolbar">
      <div class="field">
        <label id="yd-input-folder-label" class="label" for="yd-input-folder">媒体文件夹</label>
        <el-input
          id="yd-input-folder"
          :model-value="inputFiles.length ? `${inputFiles.length} 个文件` : ''"
          placeholder="选择要转换的文件夹"
          readonly
          class="path-input"
          aria-labelledby="yd-input-folder-label"
        />
        <el-button @click="onPickInputFolder">选择文件夹</el-button>
      </div>

      <div class="field">
        <label id="yd-output-folder-label" class="label" for="yd-output-folder">输出文件夹</label>
        <el-input
          id="yd-output-folder"
          v-model="outputFolder"
          placeholder="选择输出文件夹"
          readonly
          class="path-input"
          aria-labelledby="yd-output-folder-label"
        />
        <el-button @click="onPickOutputFolder">选择文件夹</el-button>
      </div>

      <div class="field">
        <label id="yd-format-label" class="label" for="yd-format">目标格式</label>
        <el-select
          id="yd-format"
          v-model="format"
          class="format-select"
          filterable
          aria-labelledby="yd-format-label"
        >
          <el-option v-for="item in formats" :key="item" :label="item" :value="item" />
        </el-select>

        <label id="yd-parallel-label" class="label" for="yd-parallel">并发度</label>
        <el-select
          id="yd-parallel"
          v-model="maxParallel"
          class="parallel-select"
          aria-labelledby="yd-parallel-label"
        >
          <el-option :value="0" label="自动" />
          <el-option v-for="n in 8" :key="n" :value="n" :label="String(n)" />
        </el-select>

        <el-button
          :type="running ? 'danger' : 'primary'"
          :plain="running"
          :disabled="!running && startDisabled"
          class="start-button"
          @click="onStartOrStop"
        >
          {{ running ? '停止转换' : '开始转换' }}
        </el-button>
      </div>

      <!-- 环境检测结果：探测中 → 成功/失败三态。
           「探测 ffmpeg」是**环境自检**，不是转换任务，故不挂在「开始转换」按钮上
           （挂上去会让用户误以为转换已启动） -->
      <el-alert
        v-if="probing"
        type="info"
        :closable="false"
        show-icon
        title="正在检测 ffmpeg 环境…"
      />
      <el-alert
        v-else-if="!ffmpegAvailable"
        type="error"
        :closable="false"
        show-icon
        title="未检测到 ffmpeg.exe"
        description="请将 ffmpeg.exe 放在程序目录，或在 appsettings.json 中配置 Ffmpeg:Path，或设置环境变量 YUANDL_FFMPEG。"
      />
      <el-alert
        v-else-if="ffmpegPath"
        type="success"
        :closable="false"
        show-icon
        :title="`已就绪：${ffmpegPath}`"
      />
    </section>

    <!-- 任务表格 -->
    <section class="pane-table">
      <div class="table-head">
        <span class="summary">
          共 {{ summary.total }} 个 · 成功 {{ summary.done }} · 失败 {{ summary.failed }} ·
          取消 {{ summary.canceled }}
        </span>
        <el-button link :disabled="!outputFolder" @click="onOpenOutputFolder">打开输出目录</el-button>
      </div>

      <el-table :data="jobRows" height="100%" size="small" class="jobs-table">
        <el-table-column prop="fileName" label="文件名" min-width="180" show-overflow-tooltip />
        <el-table-column prop="fileType" label="目标格式" width="90" />
        <el-table-column label="大小" width="100">
          <template #default="{ row }">{{ formatSize(row.sizeBytes) }}</template>
        </el-table-column>
        <el-table-column label="时长" width="90">
          <template #default="{ row }">{{ row.totalDuration || '—' }}</template>
        </el-table-column>
        <el-table-column label="进度" min-width="200">
          <template #default="{ row }">
            <el-progress
              :percentage="Math.round(row.progress)"
              :status="row.status === 'Failed' ? 'exception' : row.status === 'Completed' ? 'success' : undefined"
              :stroke-width="12"
            />
          </template>
        </el-table-column>
        <el-table-column label="帧率" width="80">
          <template #default="{ row }">{{ row.fps || '—' }}</template>
        </el-table-column>
        <el-table-column label="输出大小" width="110">
          <template #default="{ row }">{{ formatSize(row.outputSizeBytes) }}</template>
        </el-table-column>
        <el-table-column label="状态" width="108">
          <template #default="{ row }">
            <el-tooltip v-if="row.error" :content="row.error" placement="top">
              <el-tag :type="statusType[row.status as FFmpegJobStatus]" size="small">
                <el-icon><component :is="statusIcon(row.status as FFmpegJobStatus)" /></el-icon>
                <span class="tag-text">{{ statusText[row.status as FFmpegJobStatus] }}</span>
              </el-tag>
            </el-tooltip>
            <el-tag v-else :type="statusType[row.status as FFmpegJobStatus]" size="small">
              <el-icon><component :is="statusIcon(row.status as FFmpegJobStatus)" /></el-icon>
              <span class="tag-text">{{ statusText[row.status as FFmpegJobStatus] }}</span>
            </el-tag>
          </template>
        </el-table-column>

        <template #empty>
          <el-empty description="还没有转换任务" :image-size="80" />
        </template>
      </el-table>
    </section>

    <!-- 日志 -->
    <section class="pane-log">
      <div ref="logBox" class="log-box">
        <p v-for="(line, index) in logLines" :key="index" class="log-line">{{ line }}</p>
        <p v-if="logLines.length === 0" class="muted">转换日志将显示在这里。</p>
      </div>
    </section>
  </div>
</template>

<style scoped>
.ffconverter {
  display: flex;
  flex-direction: column;
  gap: var(--yd-gap);
  height: 100%;
  min-height: 0;
}

/* 工具条：卡片表面一档（--yd-surface），不再是"空白填充" */
.toolbar {
  flex: 0 0 auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: var(--yd-pad);
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  background: var(--yd-surface);
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.label {
  flex: 0 0 auto;
  width: 74px;
  color: var(--el-text-color-regular);
  font-size: 13px;
}

.path-input {
  flex: 1 1 200px;
  min-width: 160px;
}

.format-select {
  width: 120px;
}

.parallel-select {
  width: 90px;
}

.start-button {
  margin-left: auto;
  min-width: 110px;
}

/* 表格卡：抬升一档，表格自身不重复描边 */
.pane-table {
  flex: 1 1 auto;
  min-height: 0;
  display: flex;
  flex-direction: column;
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  overflow: hidden;
  background: var(--yd-surface);
}

/* 表头条：比卡片再提亮一档做分区，不靠描边硬切 */
.table-head {
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px var(--yd-pad);
  border-bottom: 1px solid var(--yd-surface-border);
  background: var(--el-fill-color-light);
}

.summary {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.jobs-table {
  flex: 1 1 auto;
}

/* 日志卡：与表格卡同级；内部日志区走"内陷"语义（--yd-surface-sunken） */
.pane-log {
  flex: 0 0 auto;
  height: 150px;
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  overflow: hidden;
  background: var(--yd-surface);
}

.log-box {
  height: 100%;
  overflow: auto;
  padding: 8px var(--yd-pad);
  background: var(--yd-surface-sunken);
  font-family: 'Cascadia Mono', Consolas, 'Courier New', monospace;
  font-size: 12px;
  line-height: 1.5;
}

.log-line {
  margin: 0;
  white-space: pre-wrap;
  word-break: break-all;
}

.muted {
  margin: 0;
  color: var(--el-text-color-secondary);
}

/* 标签内 图标+文字 间距（el-tag 内 flex 排布） */
.tag-text {
  margin-left: 4px;
}
</style>
