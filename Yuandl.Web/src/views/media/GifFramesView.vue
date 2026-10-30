<script setup lang="ts">
/**
 * GIF 拆帧 / 合成（#43）。
 *
 * 两个方向都只是"文件进、文件出"，全部逻辑在宿主（`GifFramesService`）：
 * 前端负责选文件、设参数、展示结果与打开目录。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { GifFrameDto, GifInfoDto, GifComposeResultDto } from '@/types/host'
import { Delete, FolderOpened, Plus, Position } from '@element-plus/icons-vue'

defineOptions({ name: 'media-gif-frames' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const activeTab = ref<'split' | 'compose'>('split')

/* -------------------------------------------------------------------------- */
/* 拆帧                                                                        */
/* -------------------------------------------------------------------------- */

const gifPath = ref('')
const gifInfo = ref<GifInfoDto | null>(null)
const inspecting = ref(false)
const fromFrame = ref(1)
const toFrame = ref(0)
const outputDirectory = ref('')
const splitting = ref(false)
const splitFrames = ref<GifFrameDto[]>([])
const splitDirectory = ref('')

/** 选择 GIF 并读信息 */
async function pickGif(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.gifFrames.pickGif'),
      filter: 'GIF (*.gif)|*.gif|所有文件 (*.*)|*.*',
    })
    const path = picked.paths?.[0]
    if (!path) {
      return
    }

    gifPath.value = path
    splitFrames.value = []
    splitDirectory.value = ''
    inspecting.value = true
    gifInfo.value = await hostApi.native.gifFramesInspect(path)
    fromFrame.value = 1
    // 默认导出整个 GIF：上限回填为总帧数（0 表示"还没选 GIF"）
    toFrame.value = gifInfo.value.totalFrames
  } catch (error) {
    gifInfo.value = null
    ElMessage.error(t('pages.gifFrames.errors.inspectFailed', { msg: formatHostError(error) }))
  } finally {
    inspecting.value = false
  }
}

/** 选择输出目录 */
async function pickOutputDirectory(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.gifFrames.pickOutputDir') })
    if (picked.path) {
      outputDirectory.value = picked.path
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 导出帧 */
async function split(): Promise<void> {
  if (!gifPath.value) {
    ElMessage.warning(t('pages.gifFrames.errors.noGif'))
    return
  }

  if (fromFrame.value > toFrame.value) {
    ElMessage.warning(t('pages.gifFrames.errors.invalidRange'))
    return
  }

  if (!outputDirectory.value) {
    ElMessage.warning(t('pages.gifFrames.errors.noOutput'))
    return
  }

  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.gifFrames.hostUnavailable'))
    return
  }

  splitting.value = true
  try {
    const result = await hostApi.native.gifFramesSplit({
      inputPath: gifPath.value,
      outputDirectory: outputDirectory.value,
      fromFrame: fromFrame.value,
      toFrame: toFrame.value,
    })
    splitFrames.value = result.frames
    splitDirectory.value = result.outputDirectory
    ElMessage.success(t('pages.gifFrames.splitDone', { count: result.frames.length }))
  } catch (error) {
    ElMessage.error(t('pages.gifFrames.errors.splitFailed', { msg: formatHostError(error) }))
  } finally {
    splitting.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 合成                                                                        */
/* -------------------------------------------------------------------------- */

const images = ref<string[]>([])
const outputPath = ref('')
const delayMs = ref(100)
const loopCount = ref(0)
const maxWidth = ref(0)
const quality = ref('bit8')
const composing = ref(false)
const composeResult = ref<GifComposeResultDto | null>(null)

/** 追加图片 */
async function addImages(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.gifFrames.pickImages'),
      multiselect: true,
      filter: '图片 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件 (*.*)|*.*',
    })
    for (const path of picked.paths ?? []) {
      if (!images.value.includes(path)) {
        images.value.push(path)
      }
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 上移 / 下移 */
function move(index: number, delta: number): void {
  const target = index + delta
  if (target < 0 || target >= images.value.length) {
    return
  }

  const list = [...images.value]
  const [item] = list.splice(index, 1)
  list.splice(target, 0, item)
  images.value = list
}

/** 移除 */
function removeAt(index: number): void {
  images.value = images.value.filter((_, position) => position !== index)
}

/** 选择输出文件 */
async function pickOutputPath(): Promise<void> {
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.gifFrames.pickOutputPath'),
      fileName: 'animation.gif',
      filter: 'GIF (*.gif)|*.gif|所有文件 (*.*)|*.*',
    })
    if (picked.path) {
      outputPath.value = picked.path
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 合成 */
async function compose(): Promise<void> {
  if (images.value.length === 0) {
    ElMessage.warning(t('pages.gifFrames.errors.noImages'))
    return
  }

  if (!outputPath.value) {
    ElMessage.warning(t('pages.gifFrames.errors.noOutput'))
    return
  }

  composing.value = true
  try {
    const result = await hostApi.native.gifFramesCompose({
      inputPaths: images.value,
      outputPath: outputPath.value,
      delayMs: delayMs.value,
      loopCount: loopCount.value,
      maxWidth: maxWidth.value,
      quality: quality.value,
    })
    composeResult.value = result
    ElMessage.success(t('pages.gifFrames.composeDone', { count: result.frameCount }))
  } catch (error) {
    ElMessage.error(t('pages.gifFrames.errors.composeFailed', { msg: formatHostError(error) }))
  } finally {
    composing.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 展示辅助                                                                     */
/* -------------------------------------------------------------------------- */

/** 字节数 → 可读大小 */
function formatBytes(bytes: number): string {
  if (!bytes) {
    return '0 B'
  }

  const units = ['B', 'KB', 'MB', 'GB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit += 1
  }

  return `${value.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`
}

/** 毫秒 → 秒 */
function formatDuration(ms: number): string {
  return `${(ms / 1000).toFixed(2)} s`
}

/** 取文件名 */
function fileName(path: string): string {
  const index = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'))
  return index >= 0 ? path.slice(index + 1) : path
}

/** 在资源管理器中打开 */
async function reveal(path: string): Promise<void> {
  try {
    await hostApi.native.revealInExplorer(path)
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          <span class="panel-title">{{ t('pages.gifFrames.title') }}</span>
          <span class="subtitle">{{ t('pages.gifFrames.subtitle') }}</span>
          <el-radio-group v-model="activeTab" size="small" class="tabs">
            <el-radio-button value="split">{{ t('pages.gifFrames.tabSplit') }}</el-radio-button>
            <el-radio-button value="compose">{{ t('pages.gifFrames.tabCompose') }}</el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <!-- 拆帧 -->
      <div v-if="activeTab === 'split'" v-loading="inspecting || splitting" class="body">
        <div class="row">
          <el-button size="small" type="primary" :icon="FolderOpened" @click="pickGif">{{ t('pages.gifFrames.pickGif') }}</el-button>
          <span class="path mono">{{ gifPath || t('pages.gifFrames.noFile') }}</span>
        </div>

        <div v-if="gifInfo" class="info-row">
          <el-tag size="small" type="info" disable-transitions>
            {{ t('pages.gifFrames.infoFrames') }}: {{ gifInfo.totalFrames }}
          </el-tag>
          <el-tag size="small" type="info" disable-transitions>
            {{ t('pages.gifFrames.infoSize') }}: {{ gifInfo.width }}×{{ gifInfo.height }}
          </el-tag>
          <el-tag size="small" type="info" disable-transitions>
            {{ t('pages.gifFrames.infoDuration') }}: {{ formatDuration(gifInfo.durationMs) }}
          </el-tag>
          <el-tag size="small" type="info" disable-transitions>
            {{ t('pages.gifFrames.infoFileSize') }}: {{ formatBytes(gifInfo.sizeBytes) }}
          </el-tag>
        </div>

        <div class="row">
          <span class="label">{{ t('pages.gifFrames.rangeFrom') }}</span>
          <el-input-number
            v-model="fromFrame"
            size="small"
            :min="1"
            :max="gifInfo?.totalFrames ?? 1"
            controls-position="right"
            class="num"
          />
          <span class="label">{{ t('pages.gifFrames.rangeTo') }}</span>
          <el-input-number
            v-model="toFrame"
            size="small"
            :min="0"
            :max="gifInfo?.totalFrames ?? 0"
            controls-position="right"
            class="num"
          />
          <span class="hint">{{ t('pages.gifFrames.rangeToHint') }}</span>
        </div>

        <div class="row">
          <span class="label">{{ t('pages.gifFrames.outputDir') }}</span>
          <el-input v-model="outputDirectory" size="small" class="grow" :placeholder="t('pages.gifFrames.outputDirHint')" />
          <el-button size="small" :icon="FolderOpened" @click="pickOutputDirectory">{{ t('pages.gifFrames.pickOutputDir') }}</el-button>
          <el-button size="small" type="primary" :disabled="!gifPath" @click="split">
            {{ splitting ? t('pages.gifFrames.splitting') : t('pages.gifFrames.split') }}
          </el-button>
        </div>

        <div class="result-head">
          <span class="section-title">{{ t('pages.gifFrames.splitResult') }}</span>
          <el-button v-if="splitDirectory" size="small" text :icon="FolderOpened" @click="reveal(splitDirectory)">
            {{ t('pages.gifFrames.openFolder') }}
          </el-button>
          <span v-if="splitDirectory" class="path mono">{{ splitDirectory }}</span>
        </div>

        <div v-if="splitFrames.length === 0" class="empty">{{ t('pages.gifFrames.framesEmpty') }}</div>
        <el-table v-else :data="splitFrames" size="small" stripe max-height="360">
          <el-table-column prop="index" :label="t('pages.gifFrames.colIndex')" width="90" />
          <el-table-column :label="t('pages.gifFrames.colDelay')" width="110">
            <template #default="{ row }">{{ row.delayMs }} ms</template>
          </el-table-column>
          <el-table-column :label="t('pages.gifFrames.colPath')" show-overflow-tooltip>
            <template #default="{ row }">
              <span class="mono">{{ row.path }}</span>
            </template>
          </el-table-column>
          <el-table-column width="90">
            <template #default="{ row }">
              <el-button link size="small" :icon="Position" @click="reveal(row.path)">{{ t('pages.gifFrames.reveal') }}</el-button>
            </template>
          </el-table-column>
        </el-table>
      </div>

      <!-- 合成 -->
      <div v-else v-loading="composing" class="body">
        <div class="row">
          <el-button size="small" type="primary" :icon="Plus" @click="addImages">{{ t('pages.gifFrames.addImages') }}</el-button>
          <el-button size="small" :disabled="images.length === 0" :icon="Delete" @click="images = []">
            {{ t('pages.gifFrames.clearList') }}
          </el-button>
          <span class="hint">{{ images.length }}</span>
        </div>

        <div v-if="images.length === 0" class="empty">{{ t('pages.gifFrames.composeEmpty') }}</div>
        <div v-else class="file-list">
          <div v-for="(path, index) in images" :key="path" class="file-row">
            <span class="file-index">{{ index + 1 }}</span>
            <span class="mono file-name" :title="path">{{ fileName(path) }}</span>
            <el-button link size="small" :disabled="index === 0" @click="move(index, -1)">
              {{ t('pages.gifFrames.moveUp') }}
            </el-button>
            <el-button link size="small" :disabled="index === images.length - 1" @click="move(index, 1)">
              {{ t('pages.gifFrames.moveDown') }}
            </el-button>
            <el-button link size="small" type="danger" :icon="Delete" @click="removeAt(index)">
              {{ t('pages.gifFrames.remove') }}
            </el-button>
          </div>
        </div>

        <div class="row">
          <span class="label">{{ t('pages.gifFrames.outputPath') }}</span>
          <el-input v-model="outputPath" size="small" class="grow" readonly />
          <el-button size="small" :icon="FolderOpened" @click="pickOutputPath">{{ t('pages.gifFrames.pickOutputPath') }}</el-button>
        </div>

        <div class="row">
          <span class="label">{{ t('pages.gifFrames.delay') }}</span>
          <el-input-number v-model="delayMs" size="small" :min="10" :max="10000" :step="10" controls-position="right" class="num" />
          <span class="label">{{ t('pages.gifFrames.loop') }}</span>
          <el-input-number v-model="loopCount" size="small" :min="0" :max="65535" controls-position="right" class="num" />
          <span class="hint">{{ t('pages.gifFrames.loopHint') }}</span>
          <span class="label">{{ t('pages.gifFrames.maxWidth') }}</span>
          <el-input-number v-model="maxWidth" size="small" :min="0" :max="4096" :step="64" controls-position="right" class="num" />
          <span class="hint">{{ t('pages.gifFrames.maxWidthHint') }}</span>
          <span class="label">{{ t('pages.gifFrames.quality') }}</span>
          <el-select v-model="quality" size="small" class="quality">
            <el-option value="bit8" :label="t('pages.gifFrames.qualityBit8')" />
            <el-option value="bit4" :label="t('pages.gifFrames.qualityBit4')" />
            <el-option value="grayscale" :label="t('pages.gifFrames.qualityGray')" />
            <el-option value="default" :label="t('pages.gifFrames.qualityDefault')" />
          </el-select>
          <el-button size="small" type="primary" :disabled="images.length === 0 || !outputPath" @click="compose">
            {{ composing ? t('pages.gifFrames.composing') : t('pages.gifFrames.compose') }}
          </el-button>
        </div>

        <div v-if="composeResult" class="result-box">
          <div class="section-title">{{ t('pages.gifFrames.composeResult') }}</div>
          <div class="info-row">
            <el-tag size="small" type="success" disable-transitions>{{ composeResult.frameCount }} frames</el-tag>
            <el-tag size="small" type="info" disable-transitions>
              {{ composeResult.width }}×{{ composeResult.height }}
            </el-tag>
            <el-tag size="small" type="info" disable-transitions>{{ formatBytes(composeResult.sizeBytes) }}</el-tag>
            <span class="path mono">{{ composeResult.path }}</span>
            <el-button size="small" text :icon="Position" @click="reveal(composeResult.path)">{{ t('pages.gifFrames.reveal') }}</el-button>
          </div>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.panel {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    overflow: auto;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.tabs {
  margin-left: auto;
}

.body {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
  min-height: 0;
}

.row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.num {
  width: 120px;
}

.grow {
  flex: 1;
  min-width: 200px;
}

.quality {
  width: 180px;
}

.path {
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.info-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.result-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  margin-top: var(--yd-space-1);
}

.result-box {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--yd-space-2);
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.section-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.file-list {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  max-height: 260px;
  overflow: auto;
}

.file-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  padding: 4px var(--yd-space-2);
  border-bottom: 1px solid var(--el-border-color-lighter);

  &:last-child {
    border-bottom: none;
  }
}

.file-index {
  width: 28px;
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
}

.file-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.empty {
  margin: var(--yd-space-6) auto;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-sm);
}
</style>
