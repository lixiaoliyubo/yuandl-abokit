<script setup lang="ts">

import { onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent, formatHostError } from '@/api/bridge'
import { HostMessageNames, type TextReplaceDonePayload, type TextReplaceProgressPayload } from '@/api/messages'
import type { EncodingInfo, TextReplaceParams } from '@/types/host'
import { usePageLoading } from '@/composables/usePageLoading'
import { FolderOpened, VideoPause, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "string-text-replace" });

/**
 * 本文批量替换
 * ----------------------------------------------------------------------------
 *
 * 核心的文件遍历 / 过滤 / 匹配 / 替换 / 备份 / 恢复都在 **C# 侧**（`file.TextReplaceStart`）
 * 异步执行，进度经消息通道 `textreplace.progress` 回推、完成经 `textreplace.done` 回推 ——
 * 这样既避免文件 IO 往返，也保留了 .NET Regex 语义，还支持**实时进度**与**停止执行**。
 */

const { t } = useI18n()

type Mode = 'search' | 'replace' | 'restore'

const fileBridgeAvailable = isDomainAvailable('file')
const nativeBridgeAvailable = isDomainAvailable('native')

const folderPath = ref('')
const ignoreCase = ref(false)
const singleline = ref(false)
const multiline = ref(false)
const compiled = ref(false)
const explicitCapture = ref(false)
const regularCheck = ref(false)
const childCheck = ref(false)
const beforeBackup = ref(true)
const mode = ref<Mode>('search')
const fileType = ref('txt|asp|aspx|html|htm|css|js|php|jsp|do|sql|cs|xml')
const coding = ref('')
const beforeText = ref('')
const afterText = ref('')

const encodings = ref<EncodingInfo[]>([])
const isRunning = ref(false)
const progress = ref(0)
const currentPath = ref('')
const resultFiles = ref<string[]>([])
const lastElapsedMs = ref(0)

let currentTaskId: string | null = null
let unsubscribeProgress: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    if (!fileBridgeAvailable) return
    try {
      encodings.value = await hostApi.file.getEncodings()
    } catch {
      // 编码列表加载失败不阻塞页面
    }

    // 订阅进度 / 完成回推
    unsubscribeProgress = onHostEvent<TextReplaceProgressPayload>(HostMessageNames.TextReplaceProgress, (payload) => {
      if (currentTaskId && payload?.taskId === currentTaskId) {
        progress.value = payload.progress
        currentPath.value = payload.currentPath
      }
    })
    unsubscribeDone = onHostEvent<TextReplaceDonePayload>(HostMessageNames.TextReplaceDone, (payload) => {
      if (currentTaskId && payload?.taskId === currentTaskId) {
        currentTaskId = null
        isRunning.value = false
        resultFiles.value = payload.files
        lastElapsedMs.value = payload.elapsedMs
        const seconds = (payload.elapsedMs / 1000).toFixed(3)
        ElMessage.success(
          payload.canceled
            ? t('pages.textReplace.canceled', { count: payload.count, seconds })
            : t('pages.textReplace.done', { count: payload.count, seconds }),
        )
      }
    })
  } finally {
    markLoaded()
  }
  })

onBeforeUnmount(() => {
  unsubscribeProgress?.()
  unsubscribeDone?.()
})

/** 响应打开文件夹事件。 */
async function onOpenFolder(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t('pages.textReplace.bridgeUnavailable'))
    return
  }
  try {
    const result = await hostApi.file.pickFolder({ title: t('pages.textReplace.pickTitle') })
    if (!result.canceled && result.path) {
      folderPath.value = result.path
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.textReplace.pickFailed', { msg: formatHostError(cause) }),
    )
  }
}

/** 收集参数。 */
function collectParams(): TextReplaceParams {
  return {
    folderPath: folderPath.value,
    childCheck: childCheck.value,
    fileTypes: fileType.value,
    beforeText: beforeText.value,
    afterText: afterText.value,
    regularCheck: regularCheck.value,
    ignoreCase: ignoreCase.value,
    singleline: singleline.value,
    multiline: multiline.value,
    compiled: compiled.value,
    explicitCapture: explicitCapture.value,
    coding: coding.value,
    beforeBackup: beforeBackup.value,
    mode: mode.value,
  }
}

/** 响应启动事件。 */
async function onStart(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t('pages.textReplace.bridgeUnavailable'))
    return
  }
  if (!folderPath.value) {
    ElMessage.warning(t('pages.textReplace.needFolder'))
    return
  }
  if (mode.value !== 'restore' && !beforeText.value) {
    ElMessage.warning(t('pages.textReplace.needText'))
    return
  }

  isRunning.value = true
  progress.value = 0
  resultFiles.value = []
  try {
    const result = await hostApi.file.textReplaceStart(collectParams())
    currentTaskId = result.taskId
  } catch (cause: unknown) {
    isRunning.value = false
    ElMessage.error(t('pages.textReplace.runFailed', { msg: formatHostError(cause) }))
  }
}

/** 响应停止事件。 */
async function onStop(): Promise<void> {
  if (!currentTaskId) return
  try {
    await hostApi.file.textReplaceCancel(currentTaskId)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.textReplace.stopFailed', { msg: formatHostError(cause) }))
  }
}

/** 响应打开文件事件。 */
async function onOpenFile(path: string): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.textReplace.bridgeUnavailable'))
    return
  }
  try {
    await hostApi.native.openPath(path)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.textReplace.openFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div v-loading="pageLoading" class="text-replace">
    <el-card shadow="never" class="params">
      <div class="row">
        <span class="label">{{ t('pages.textReplace.labelFolder') }}</span>
        <el-input
          :model-value="folderPath"
          readonly
          :placeholder="t('pages.textReplace.pickTitle')"
          class="path-input"
        />
        <el-button :icon="FolderOpened" @click="onOpenFolder">{{ t('pages.textReplace.pickButton') }}</el-button>
        <el-button v-if="!isRunning" type="primary" :icon="VideoPlay" @click="onStart">
          {{ t('pages.textReplace.start') }}
        </el-button>
        <el-button v-else type="danger" :icon="VideoPause" @click="onStop">{{ t('pages.textReplace.stop') }}</el-button>
      </div>

      <div class="row">
        <span class="label">{{ t('pages.textReplace.labelMatch') }}</span>
        <el-checkbox v-model="ignoreCase">{{ t('pages.textReplace.ignoreCase') }}</el-checkbox>
        <el-checkbox v-model="singleline">{{ t('pages.textReplace.singleline') }}</el-checkbox>
        <el-checkbox v-model="multiline">{{ t('pages.textReplace.multiline') }}</el-checkbox>
        <el-checkbox v-model="compiled">{{ t('pages.textReplace.compiled') }}</el-checkbox>
        <el-checkbox v-model="explicitCapture">{{ t('pages.textReplace.explicitCapture') }}</el-checkbox>
      </div>

      <div class="row">
        <span class="label">{{ t('pages.textReplace.labelCoding') }}</span>
        <el-select
          v-model="coding"
          :placeholder="t('pages.textReplace.codingPlaceholder')"
          clearable
          class="coding-select"
        >
          <el-option v-for="item in encodings" :key="item.name" :label="item.displayName" :value="item.name" />
        </el-select>
        <el-checkbox v-model="regularCheck">{{ t('pages.textReplace.regularCheck') }}</el-checkbox>
      </div>

      <div class="row">
        <span class="label">{{ t('pages.textReplace.labelOptions') }}</span>
        <el-checkbox v-model="childCheck">{{ t('pages.textReplace.childCheck') }}</el-checkbox>
        <el-checkbox v-model="beforeBackup">{{ t('pages.textReplace.beforeBackup') }}</el-checkbox>
      </div>

      <div class="row">
        <span class="label">{{ t('pages.textReplace.labelMode') }}</span>
        <el-radio-group v-model="mode">
          <el-radio-button value="search">{{ t('pages.textReplace.modeSearch') }}</el-radio-button>
          <el-radio-button value="replace">{{ t('pages.textReplace.modeReplace') }}</el-radio-button>
          <el-radio-button value="restore">{{ t('pages.textReplace.modeRestore') }}</el-radio-button>
        </el-radio-group>
      </div>

      <div class="row">
        <span class="label">{{ t('pages.textReplace.labelFileType') }}</span>
        <el-input v-model="fileType" class="type-input" />
      </div>
    </el-card>

    <div class="io">
      <el-input
        v-model="beforeText"
        type="textarea"
        :rows="8"
        :placeholder="t('pages.textReplace.beforePlaceholder')"
      />
      <el-input
        v-model="afterText"
        type="textarea"
        :rows="8"
        :placeholder="t('pages.textReplace.afterPlaceholder')"
      />
    </div>

    <el-card v-if="isRunning" shadow="never" class="progress-card">
      <el-progress :percentage="progress" />
      <div class="current-path" :title="currentPath">
        {{ t('pages.textReplace.processing', { path: currentPath || '…' }) }}
      </div>
    </el-card>

    <el-card shadow="never" class="results">
      <template #header>
        <div class="results-header">
          <span>{{ t('pages.textReplace.matchedFiles', { count: resultFiles.length }) }}</span>
          <span v-if="lastElapsedMs > 0" class="elapsed">
            {{ t('pages.textReplace.elapsed', { seconds: (lastElapsedMs / 1000).toFixed(3) }) }}
          </span>
        </div>
      </template>
      <el-table
        :data="resultFiles.map((p) => ({ path: p }))"
        size="small"
        border
        max-height="320"
        highlight-current-row
        @row-dblclick="(row: { path: string }) => onOpenFile(row.path)"
      >
        <el-table-column type="index" width="56" label="#" />
        <el-table-column :label="t('pages.textReplace.colPath')" prop="path" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="file-path" :title="t('pages.textReplace.openHint')" @click="onOpenFile(row.path)">
              {{ row.path }}
            </span>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.text-replace {
  display: flex;
  flex-direction: column;
  gap: 12px;
  /* 🔴 min-height 而不是 height：参数卡片 + 两个 8 行文本域 + 结果表格的总高度
     在常见窗口下就会超过内容区。height:100% 会把页面钉死，中间的 .io 被压成 0 高、
     文本域与结果卡片互相重叠；min-height:100% 让页面自然增高，由 el-main 整页滚动。 */
  min-height: 100%;
}

.params {
  flex: none;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 10px;
}

.row:last-child {
  margin-bottom: 0;
}

.label {
  /* 英文标签更长（"Execution mode:"）—— 用 min-width 让它按内容撑开，别挤出固定宽度 */
  min-width: 90px;
  flex: none;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  text-align: right;
}

.path-input {
  flex: 1;
  min-width: 200px;
}

.coding-select {
  width: 240px;
}

.type-input {
  flex: 1;
  min-width: 200px;
}

.io {
  display: flex;
  gap: 10px;
  /* 文本域是固定 8 行（高度由内容决定），不参与压缩：
     一旦写成 flex:1 + min-height:0，窗口变矮时会被压到 0 高并与下方卡片重叠。 */
  flex: none;
}

.io > * {
  flex: 1;
  min-width: 0;
}

.results {
  flex: none;
}

.progress-card {
  flex: none;
}

.current-path {
  margin-top: 6px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.results-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.elapsed {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.file-path {
  cursor: pointer;
  color: var(--el-color-primary);
}
</style>
