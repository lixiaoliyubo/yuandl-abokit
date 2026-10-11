<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import {
  HostMessageNames,
  type JunkCleanerDonePayload,
  type JunkCleanerItemPayload,
  type JunkCleanerProgressPayload,
} from '@/api/messages'
import type { CleanupCommandItem, CleanupSelection, CleanupTab } from '@/types/host'

/**
 * 垃圾清理（JunkCleaner）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/JunkCleanerPage`（VM 607 行）
 * + `FileCleanupService`（1061 行）+ `RegistryCleanupService`（1364 行）。
 *
 * 扫描/清理全部由宿主侧执行（文件系统与注册表是系统边界），前端负责：
 * 类别勾选、结果树展示与明细勾选、进度/日志呈现、取消、打开位置。
 *
 * **显示层差异（已登记）**：单个类别的明细超过 `MAX_RENDER_DETAILS` 条时，
 * 结果树只渲染前若干条以保证流畅（勾选状态仍作用于**全部**明细，全选/取消不受影响）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 单类别明细的最大渲染条数（超出部分仅计数展示，勾选状态不受影响） */
const MAX_RENDER_DETAILS = 500

const tab = ref<CleanupTab>('file')
const commands = ref<CleanupCommandItem[]>([])
const checkedIndexes = ref<number[]>([])

interface DetailRow {
  name: string
  fullPath: string
  size: number
  itemType: string
  fileType: string
}

interface CategoryResult {
  index: number
  name: string
  size: number
  details: DetailRow[]
  /** 与 details 平行的勾选状态 */
  checked: boolean[]
  expanded: boolean
}

const results = ref<CategoryResult[]>([])
const isScanning = ref(false)
const isCleaning = ref(false)
const progressValue = ref(0)
const statusText = ref('准备就绪')
const logLines = ref<string[]>([])
const logBox = ref<HTMLElement | null>(null)

let currentTaskId: string | null = null
let unsubscribeProgress: (() => void) | null = null
let unsubscribeItem: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

const isProcessing = computed(() => isScanning.value || isCleaning.value)

/** 可清理总量（扫描结果中各类别大小之和） */
const totalSize = computed(() => results.value.reduce((sum, r) => sum + r.size, 0))

/** 勾选的类别（左侧列表） */
const checkedCommands = computed(() => commands.value.filter((c) => checkedIndexes.value.includes(c.index)))

/** 清理范围：勾选的类别 ∩ 有扫描结果的类别 */
const cleanableResults = computed(() => results.value.filter((r) => checkedIndexes.value.includes(r.index)))

/** 清理范围里已勾选的明细总数 */
const selectedDetailCount = computed(() =>
  cleanableResults.value.reduce((sum, r) => sum + r.checked.filter(Boolean).length, 0),
)

/** 与 C# `CleanupFileHelper.FormatSize`（`{len:0.##}`）对齐的格式化 */
function formatSize(bytes: number): string {
  const sizes = ['B', 'KB', 'MB', 'GB']
  let order = 0
  let len = bytes
  while (len >= 1024 && order < sizes.length - 1) {
    order++
    len /= 1024
  }
  const fixed = len.toFixed(2)
  const trimmed = fixed.replace(/\.00$/, '').replace(/(\.\d)0$/, '$1')
  return `${trimmed} ${sizes[order]}`
}

function appendLog(message: string): void {
  if (!message) return
  const now = new Date()
  const hh = String(now.getHours()).padStart(2, '0')
  const mm = String(now.getMinutes()).padStart(2, '0')
  const ss = String(now.getSeconds()).padStart(2, '0')
  logLines.value.push(`[${hh}:${mm}:${ss}] ${message}`)
  if (logLines.value.length > 2000) {
    logLines.value.splice(0, logLines.value.length - 2000)
  }
  void nextTick(() => {
    if (logBox.value) {
      logBox.value.scrollTop = logBox.value.scrollHeight
    }
  })
}

async function loadCommands(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const r = await hostApi.cleanup.listCommands(tab.value)
    commands.value = r.commands
    checkedIndexes.value = r.commands.filter((c) => c.selected).map((c) => c.index)
  } catch (cause: unknown) {
    ElMessage.error(`加载清理类别失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onTabChange(value: string | number | boolean | undefined): Promise<void> {
  if (isProcessing.value) {
    ElMessage.warning('请先等待当前任务结束')
    return
  }
  tab.value = value as CleanupTab
  results.value = []
  logLines.value = []
  progressValue.value = 0
  statusText.value = '准备就绪'
  await loadCommands()
}

function toggleCommand(index: number): void {
  const at = checkedIndexes.value.indexOf(index)
  if (at >= 0) {
    checkedIndexes.value.splice(at, 1)
  } else {
    checkedIndexes.value.push(index)
  }
}

async function onToggleSelectAll(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const r = await hostApi.cleanup.toggleSelectAll(tab.value, checkedIndexes.value)
    checkedIndexes.value = [...r.selected]
  } catch (cause: unknown) {
    ElMessage.error(`操作失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function ensureResult(payload: JunkCleanerItemPayload): CategoryResult | null {
  if (payload.index < 0) return null
  let item = results.value.find((r) => r.index === payload.index)
  if (!item) {
    item = {
      index: payload.index,
      name: payload.name,
      size: payload.size,
      details: [],
      checked: [],
      expanded: true,
    }
    results.value.push(item)
  }
  item.name = payload.name
  item.size = payload.size
  item.details = payload.details.map((d) => ({
    name: d.name,
    fullPath: d.fullPath,
    size: d.size,
    itemType: d.itemType,
    fileType: d.fileType,
  }))
  // 明细勾选默认全选（与旧版 `ScanResultDetailItem.IsSelected = true` 一致）
  item.checked = item.details.map(() => true)
  return item
}

async function onScan(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (isProcessing.value) return

  if (tab.value === 'file' && checkedIndexes.value.length === 0) {
    ElMessage.warning('请先选择要扫描的清理选项')
    return
  }

  results.value = []
  logLines.value = []
  progressValue.value = 0
  statusText.value = '开始扫描垃圾...'
  isScanning.value = true

  try {
    const r = await hostApi.cleanup.scanStart(tab.value, checkedIndexes.value)
    currentTaskId = r.taskId
  } catch (cause: unknown) {
    isScanning.value = false
    ElMessage.error(`扫描失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onClean(): Promise<void> {
  if (!nativeBridgeAvailable || isProcessing.value) return

  const selections: CleanupSelection[] = cleanableResults.value
    .map((r) => ({
      index: r.index,
      details: r.checked.map((checked, i) => (checked ? i : -1)).filter((i) => i >= 0),
    }))
    .filter((s) => s.details.length > 0)

  if (selections.length === 0) {
    ElMessage.warning('请先选择要执行的清理选项')
    return
  }

  try {
    await ElMessageBox.confirm(
      `即将清理 ${selections.length} 个类别、共 ${selectedDetailCount.value} 项，清理后不可恢复。是否继续？`,
      '确认清理',
      { type: 'warning', confirmButtonText: '开始清理', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  progressValue.value = 0
  isCleaning.value = true
  statusText.value = '开始清理...'

  try {
    const r = await hostApi.cleanup.cleanStart(tab.value, selections)
    currentTaskId = r.taskId
  } catch (cause: unknown) {
    isCleaning.value = false
    ElMessage.error(`清理失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onStop(): Promise<void> {
  if (currentTaskId) {
    try {
      await hostApi.cleanup.cancel(currentTaskId)
    } catch {
      /* 忽略 */
    }
  }
  statusText.value = '正在停止...'
}

async function openLocation(detail: DetailRow): Promise<void> {
  try {
    await hostApi.cleanup.openLocation(detail.itemType, detail.fullPath)
  } catch (cause: unknown) {
    ElMessage.error(`定位失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function toggleDetail(category: CategoryResult, detailIndex: number): void {
  category.checked[detailIndex] = !category.checked[detailIndex]
}

function toggleCategoryAll(category: CategoryResult): void {
  const allChecked = category.checked.every(Boolean)
  category.checked = category.checked.map(() => !allChecked)
}

onMounted(async () => {
  unsubscribeProgress = onHostEvent<JunkCleanerProgressPayload>(
    HostMessageNames.JunkCleanerProgress,
    (payload) => {
      if (!payload || payload.taskId !== currentTaskId) return
      if (payload.currentName) {
        statusText.value = payload.currentName
      }
      if (payload.percentage > 0) {
        progressValue.value = payload.percentage
      }
      appendLog(payload.message)
    },
  )

  unsubscribeItem = onHostEvent<JunkCleanerItemPayload>(HostMessageNames.JunkCleanerItem, (payload) => {
    if (!payload || payload.taskId !== currentTaskId) return
    const item = ensureResult(payload)
    if (item && payload.details.length === 0) {
      // 清理后该类别已无剩余明细 → 从结果树移除
      results.value = results.value.filter((r) => r.index !== payload.index)
    }
  })

  unsubscribeDone = onHostEvent<JunkCleanerDonePayload>(HostMessageNames.JunkCleanerDone, (payload) => {
    if (!payload || payload.taskId !== currentTaskId) return
    currentTaskId = null
    const wasScan = payload.phase === 'scan'
    isScanning.value = false
    isCleaning.value = false
    progressValue.value = 100

    if (wasScan) {
      statusText.value = payload.canceled
        ? '扫描已停止'
        : `扫描完成，共发现可清理垃圾 ${formatSize(payload.totalSize)}`
      appendLog(statusText.value)
      ElMessage.success(statusText.value)
    } else if (payload.canceled) {
      statusText.value = '清理已停止'
      appendLog(statusText.value)
    } else {
      statusText.value = `清理完成：成功 ${payload.successItems} 项，失败 ${payload.failedItems} 项`
      appendLog(statusText.value)
      ElMessage.success('清理完成')
    }
  })

  await loadCommands()
})

onBeforeUnmount(() => {
  unsubscribeProgress?.()
  unsubscribeItem?.()
  unsubscribeDone?.()
})
</script>

<template>
  <div class="junk-cleaner">
    <div class="head">
      <el-radio-group :model-value="tab" :disabled="isProcessing" @change="onTabChange">
        <el-radio-button :value="'file'">文件清理</el-radio-button>
        <el-radio-button :value="'registry'">注册表清理</el-radio-button>
      </el-radio-group>
      <span class="hint">
        {{
          tab === 'file'
            ? '勾选左侧清理类别后点击「扫描垃圾」，再勾选扫描结果执行清理'
            : '注册表清理默认扫描全部类别，勾选扫描结果后执行清理'
        }}
      </span>
    </div>

    <div class="body">
      <!-- 左：清理类别 -->
      <el-card class="categories" shadow="never" body-class="category-body">
        <template #header>
          <span class="card-title">清理类别（{{ checkedCommands.length }}/{{ commands.length }}）</span>
        </template>
        <div class="category-list">
          <div
            v-for="item in commands"
            :key="item.index"
            class="category-row"
            :title="item.description"
          >
            <el-checkbox
              :model-value="checkedIndexes.includes(item.index)"
              :disabled="isProcessing"
              @change="() => toggleCommand(item.index)"
            />
            <span class="category-name">{{ item.name }}</span>
          </div>
        </div>
      </el-card>

      <!-- 右：扫描结果 -->
      <el-card class="results" shadow="never" body-class="result-body">
        <template #header>
          <span class="card-title">
            扫描结果（{{ results.length }} 个类别 / {{ formatSize(totalSize) }}）
          </span>
        </template>
        <div class="result-list">
          <el-empty v-if="results.length === 0" description="暂无结果，请先扫描" :image-size="80" />
          <div v-for="category in results" :key="category.index" class="result-group">
            <div class="group-head">
              <el-checkbox
                :model-value="category.checked.every(Boolean)"
                :indeterminate="category.checked.some(Boolean) && !category.checked.every(Boolean)"
                @change="toggleCategoryAll(category)"
              />
              <span class="group-name" @click="category.expanded = !category.expanded">
                {{ category.expanded ? '▾' : '▸' }} {{ category.name }}
              </span>
              <span class="group-size">{{ formatSize(category.size) }}</span>
              <span class="group-count">{{ category.details.length }} 项</span>
            </div>
            <div v-show="category.expanded" class="detail-list">
              <div
                v-for="(detail, di) in category.details.slice(0, MAX_RENDER_DETAILS)"
                :key="di"
                class="detail-row"
              >
                <el-checkbox
                  :model-value="category.checked[di]"
                  @change="toggleDetail(category, di)"
                />
                <span class="detail-name" :title="detail.name">{{ detail.name }}</span>
                <span class="detail-size">{{ formatSize(detail.size) }}</span>
                <el-link
                  class="detail-path"
                  type="primary"
                  :title="detail.fullPath"
                  @click="openLocation(detail)"
                >
                  {{ detail.fullPath }}
                </el-link>
              </div>
              <div v-if="category.details.length > MAX_RENDER_DETAILS" class="detail-more">
                仅显示前 {{ MAX_RENDER_DETAILS }} 条（共 {{ category.details.length }} 条，全选/勾选仍作用于全部）
              </div>
            </div>
          </div>
        </div>
      </el-card>
    </div>

    <div class="foot">
      <el-progress :percentage="Math.min(progressValue, 100)" :show-text="false" />
      <div class="foot-row">
        <span class="status">扫描状态：{{ statusText }}</span>
        <div class="actions">
          <el-button type="success" plain :disabled="isProcessing" @click="onToggleSelectAll">
            全选/反选
          </el-button>
          <el-button type="primary" :disabled="isProcessing" @click="onScan">扫描垃圾</el-button>
          <el-button
            type="primary"
            :disabled="isProcessing || cleanableResults.length === 0"
            @click="onClean"
          >
            开始清理（{{ selectedDetailCount }}）
          </el-button>
          <el-button v-if="isProcessing" type="danger" plain @click="onStop">停止</el-button>
        </div>
      </div>
    </div>

    <el-card class="log-card" shadow="never" body-class="log-body">
      <template #header>
        <div class="log-head">
          <span class="card-title">执行日志</span>
          <el-button size="small" text @click="logLines = []">清空</el-button>
        </div>
      </template>
      <div ref="logBox" class="log-box">
        <div v-if="logLines.length === 0" class="log-empty">暂无日志</div>
        <div v-for="(line, i) in logLines" :key="i" class="log-line">{{ line }}</div>
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.junk-cleaner {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.head {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.body {
  display: grid;
  grid-template-columns: 240px 1fr;
  gap: 10px;
  flex: 1;
  min-height: 260px;
}

.categories,
.results {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.categories :deep(.el-card__body),
.results :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.card-title {
  font-size: 13px;
  font-weight: 600;
}

.category-list {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.category-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 2px 4px;
  border-radius: 4px;
  cursor: pointer;
}

.category-row:hover {
  background: var(--el-fill-color-light);
}

.category-name {
  font-size: 13px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.result-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.result-group {
  border-bottom: 1px dashed var(--el-border-color-lighter);
  padding-bottom: 4px;
}

.group-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.group-name {
  font-weight: 600;
  font-size: 13px;
  cursor: pointer;
}

.group-size,
.group-count {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.detail-list {
  margin-left: 26px;
  display: flex;
  flex-direction: column;
}

.detail-row {
  display: grid;
  grid-template-columns: 22px 200px 90px 1fr;
  align-items: center;
  gap: 6px;
  font-size: 12px;
}

.detail-name,
.detail-path {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.detail-path {
  justify-content: flex-start;
  font-size: 12px;
}

.detail-more,
.log-empty {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  padding: 4px 0;
}

.foot {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.foot-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.status {
  font-size: 13px;
}

.actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.log-card {
  flex: 0 0 180px;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.log-card :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  padding: 6px 12px;
}

.log-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.log-box {
  height: 100%;
  overflow: auto;
  font-family: Consolas, 'Courier New', monospace;
  font-size: 12px;
  line-height: 1.6;
}

.log-line {
  white-space: pre-wrap;
  word-break: break-all;
}
</style>
