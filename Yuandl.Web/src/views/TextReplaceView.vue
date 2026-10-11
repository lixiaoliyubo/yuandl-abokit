<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import { HostMessageNames, type TextReplaceDonePayload, type TextReplaceProgressPayload } from '@/api/messages'
import type { EncodingInfo, TextReplaceParams } from '@/types/host'

/**
 * 本文批量替换
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/String/TextReplacePage`（XAML 140 + VM 551 行）。
 *
 * 核心的文件遍历 / 过滤 / 匹配 / 替换 / 备份 / 恢复都在 **C# 侧**（`file.TextReplaceStart`）
 * 异步执行，进度经消息通道 `textreplace.progress` 回推、完成经 `textreplace.done` 回推 ——
 * 这样既避免文件 IO 往返，也保留了 .NET Regex 语义，还支持**实时进度**与**停止执行**。
 */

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

onMounted(async () => {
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
      ElMessage.success(
        payload.canceled
          ? `已停止：找到 ${payload.count} 个文件，耗时 ${(payload.elapsedMs / 1000).toFixed(3)} 秒`
          : `执行完成：共找到 ${payload.count} 个符合条件的文件，耗时 ${(payload.elapsedMs / 1000).toFixed(3)} 秒`,
      )
    }
  })
})

onBeforeUnmount(() => {
  unsubscribeProgress?.()
  unsubscribeDone?.()
})

async function onOpenFolder(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  try {
    const result = await hostApi.file.pickFolder({ title: '选择文件夹' })
    if (!result.canceled && result.path) {
      folderPath.value = result.path
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择文件夹失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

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

async function onStart(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!folderPath.value) {
    ElMessage.warning('请先选择文件夹')
    return
  }
  if (mode.value !== 'restore' && !beforeText.value) {
    ElMessage.warning('请输入要查找或要替换的内容')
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
    ElMessage.error(`执行失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onStop(): Promise<void> {
  if (!currentTaskId) return
  try {
    await hostApi.file.textReplaceCancel(currentTaskId)
  } catch (cause: unknown) {
    ElMessage.error(`停止失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onOpenFile(path: string): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  try {
    await hostApi.native.openPath(path)
  } catch (cause: unknown) {
    ElMessage.error(`打开文件失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="text-replace">
    <el-card shadow="never" class="params">
      <div class="row">
        <span class="label">文件夹路径：</span>
        <el-input :model-value="folderPath" readonly placeholder="选择文件夹" class="path-input" />
        <el-button @click="onOpenFolder">选择...</el-button>
        <el-button v-if="!isRunning" type="primary" @click="onStart">立即开始</el-button>
        <el-button v-else type="danger" @click="onStop">停止执行</el-button>
      </div>

      <div class="row">
        <span class="label">匹配模式：</span>
        <el-checkbox v-model="ignoreCase">忽略大小写</el-checkbox>
        <el-checkbox v-model="singleline">单行模式</el-checkbox>
        <el-checkbox v-model="multiline">多行模式</el-checkbox>
        <el-checkbox v-model="compiled">编辑模式</el-checkbox>
        <el-checkbox v-model="explicitCapture">分割模式</el-checkbox>
      </div>

      <div class="row">
        <span class="label">更改编码：</span>
        <el-select v-model="coding" placeholder="请选择（默认自动检测）" clearable class="coding-select">
          <el-option v-for="item in encodings" :key="item.name" :label="item.displayName" :value="item.name" />
        </el-select>
        <el-checkbox v-model="regularCheck">以正则表达式进行</el-checkbox>
      </div>

      <div class="row">
        <span class="label">选项：</span>
        <el-checkbox v-model="childCheck">包括下级文件夹</el-checkbox>
        <el-checkbox v-model="beforeBackup">替换前备份</el-checkbox>
      </div>

      <div class="row">
        <span class="label">执行模式：</span>
        <el-radio-group v-model="mode">
          <el-radio-button value="search">查找模式</el-radio-button>
          <el-radio-button value="replace">替换模式</el-radio-button>
          <el-radio-button value="restore">还原备份模式</el-radio-button>
        </el-radio-group>
      </div>

      <div class="row">
        <span class="label">文件类型：</span>
        <el-input v-model="fileType" class="type-input" />
      </div>
    </el-card>

    <div class="io">
      <el-input v-model="beforeText" type="textarea" :rows="8" placeholder="请在这里输入你要查找或替换的内容" />
      <el-input v-model="afterText" type="textarea" :rows="8" placeholder="替换为（替换模式）" />
    </div>

    <el-card v-if="isRunning" shadow="never" class="progress-card">
      <el-progress :percentage="progress" />
      <div class="current-path" :title="currentPath">正在处理：{{ currentPath || '…' }}</div>
    </el-card>

    <el-card shadow="never" class="results">
      <template #header>
        <div class="results-header">
          <span>匹配文件（{{ resultFiles.length }}）</span>
          <span v-if="lastElapsedMs > 0" class="elapsed">耗时 {{ (lastElapsedMs / 1000).toFixed(3) }}s</span>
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
        <el-table-column label="文件路径" prop="path" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="file-path" title="双击打开" @click="onOpenFile(row.path)">{{ row.path }}</span>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped>
.text-replace {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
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
  width: 90px;
  flex: none;
  color: var(--el-text-color-secondary);
  font-size: 13px;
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
  flex: 1;
  min-height: 0;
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
  font-size: 12px;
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
  font-size: 12px;
}

.file-path {
  cursor: pointer;
  color: var(--el-color-primary);
}
</style>
