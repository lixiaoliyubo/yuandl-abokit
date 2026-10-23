<script setup lang="ts">

import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import {
  ArrowLeft,
  Box,
  ChatDotRound,
  CircleCheckFilled,
  Compass,
  Document,
  Files,
  Monitor,
  RefreshRight,
  Search,
  Suitcase,
  VideoPlay,
  WarningFilled,
} from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import {
  HostMessageNames,
  type JunkCleanerDonePayload,
  type JunkCleanerItemPayload,
  type JunkCleanerProgressPayload,
} from '@/api/messages'
import type { CleanupCommandItem, CleanupSelection, CleanupTab } from '@/types/host'
defineOptions({ name: "management-junk-cleaner" });

/**
 * 垃圾清理（JunkCleaner）—— 专业清理软件式四态交互：
 * idle（选类别+一键扫描）→ scanning/cleaning（环形进度+实时动态）
 * → scanned（分组结果树+汇总栏）→ done（清理报告）。
 *
 * 扫描/清理全部由宿主侧执行（文件系统与注册表是系统边界），前端只做呈现与选择。
 *
 * **显示层差异（已登记）**：单个类别明细超过 MAX_RENDER_DETAILS 条时只渲染前若干条，
 * 勾选状态仍作用于全部明细。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 单类别明细的最大渲染条数（超出部分仅计数展示，勾选状态不受影响） */
const MAX_RENDER_DETAILS = 500

type Phase = 'idle' | 'scanning' | 'cleaning' | 'scanned' | 'done'

const tab = ref<CleanupTab>('file')
/** 页面状态机：驱动四种完全不同的布局 */
const phase = ref<Phase>('idle')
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
const progressValue = ref(0)
const statusText = ref('准备就绪')
/** 扫描/清理实时动态（原执行日志，改造成滚动动态流） */
const logLines = ref<string[]>([])
const logBox = ref<HTMLElement | null>(null)

/** 清理完成报告（done 阶段渲染） */
interface CleanReport {
  totalSize: number
  successItems: number
  failedItems: number
  canceled: boolean
  cleanedBytes: number
}
const report = ref<CleanReport | null>(null)

let currentTaskId: string | null = null
let unsubscribeProgress: (() => void) | null = null
let unsubscribeItem: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

const isProcessing = computed(() => phase.value === 'scanning' || phase.value === 'cleaning')

// ---------------------------------------------------------------------------
// 环形进度的缓动显示（progressValue 是宿主跳变的，显示层做补间）
// ---------------------------------------------------------------------------

const displayedPct = ref(0)
let pctRaf = 0

watch(progressValue, (target) => {
  cancelAnimationFrame(pctRaf)
  const from = displayedPct.value
  const delta = target - from
  if (Math.abs(delta) < 0.5) {
    displayedPct.value = target
    return
  }
  const start = performance.now()
  const duration = Math.min(600, 120 + Math.abs(delta) * 8)
  const step = (now: number) => {
    const t = Math.min(1, (now - start) / duration)
    const eased = 1 - Math.pow(1 - t, 3)
    displayedPct.value = from + delta * eased
    if (t < 1) pctRaf = requestAnimationFrame(step)
  }
  pctRaf = requestAnimationFrame(step)
})

onBeforeUnmount(() => cancelAnimationFrame(pctRaf))

/** 能量头角度：dashboard 弧共 270°，起点在左下（-135°），随补间百分比旋转 */
const headAngle = computed(() => -135 + Math.min(displayedPct.value, 100) * 2.7)

// ---------------------------------------------------------------------------
// 状态间返回导航
// ---------------------------------------------------------------------------

/** 返回上一状态：扫描/清理中 = 取消任务并退回；结果页 = 回类别选择；报告页 = 回结果 */
function goBack(): void {
  switch (phase.value) {
    case 'scanning':
    case 'cleaning':
      void onStop()
      // 宿主的 done(canceled) 事件回来后会把 phase 归位；这里先行离开任务视图
      phase.value = results.value.length > 0 ? 'scanned' : 'idle'
      statusText.value = '已取消，正在停止后台任务...'
      break
    case 'scanned':
      phase.value = 'idle'
      statusText.value = '准备就绪'
      break
    case 'done':
      phase.value = results.value.length > 0 ? 'scanned' : 'idle'
      break
    default:
      break
  }
}

/** 是否显示顶栏返回键（任务进行中也显示 = 取消并返回） */
const canGoBack = computed(() => phase.value !== 'idle')

/** 可清理总量（扫描结果中各类别大小之和） */
const totalSize = computed(() => results.value.reduce((sum, r) => sum + r.size, 0))

const totalItemCount = computed(() => results.value.reduce((sum, r) => sum + r.details.length, 0))

/** 清理范围：勾选的类别 ∩ 有扫描结果的类别 */
const cleanableResults = computed(() => results.value.filter((r) => checkedIndexes.value.includes(r.index)))

/** 已勾选明细总数 */
const selectedDetailCount = computed(() =>
  cleanableResults.value.reduce((sum, r) => sum + r.checked.filter(Boolean).length, 0),
)

/** 已勾选明细总大小（主按钮显示"已选 x.x GB"用） */
const selectedSize = computed(() =>
  cleanableResults.value.reduce(
    (sum, r) => sum + r.details.reduce((s, d, i) => (r.checked[i] ? s + d.size : s), 0),
    0,
  ),
)

// ---------------------------------------------------------------------------
// 类别分组（66 个命令平铺难找，按名称关键词归组 + 搜索过滤）
// ---------------------------------------------------------------------------

interface CommandGroup {
  key: string
  label: string
  icon: typeof Monitor
  collapsed: boolean
}

/** 固定分组顺序与图标；classify 按名称关键词把命令归入组 */
const GROUP_DEFS: CommandGroup[] = [
  { key: 'browser', label: '浏览器', icon: Compass, collapsed: false },
  { key: 'dev', label: '开发工具', icon: Suitcase, collapsed: false },
  { key: 'app', label: '应用缓存', icon: ChatDotRound, collapsed: false },
  { key: 'report', label: '日志与报告', icon: Document, collapsed: true },
  { key: 'cache', label: '系统缓存', icon: Monitor, collapsed: false },
  { key: 'misc', label: '系统清理', icon: Box, collapsed: false },
  { key: 'registry', label: '注册表', icon: Files, collapsed: false },
]

function classifyCommand(name: string, tab0: CleanupTab): string {
  if (tab0 === 'registry') return 'registry'
  if (/Chrome|Edge|Firefox|Opera|Brave|Vivaldi|IE/i.test(name)) return 'browser'
  if (/NuGet|Gradle|npm|yarn|pnpm|pip|Go 模块|Cargo|Conda|JetBrains|VS Code|Trae|ASP\.NET|Azure|app_shell/i.test(name)) return 'dev'
  if (/飞书|Discord|Slack|Obsidian|远程桌面|应用商店/.test(name)) return 'app'
  if (/日志|报告|转储|WER|Chkdsk|Defender|错误/.test(name)) return 'report'
  if (/缓存|预取|补丁/.test(name)) return 'cache'
  return 'misc'
}

const filterKeyword = ref('')

const commandGroups = computed(() => {
  const kw = filterKeyword.value.trim().toLowerCase()
  return GROUP_DEFS.map((g) => ({
    ...g,
    items: commands.value.filter(
      (c) => classifyCommand(c.name, tab.value) === g.key
        && (!kw || c.name.toLowerCase().includes(kw) || (c.description ?? '').toLowerCase().includes(kw)),
    ),
  })).filter((g) => g.items.length > 0)
})

function groupChecked(g: { items: CleanupCommandItem[] }): boolean {
  return g.items.length > 0 && g.items.every((c) => checkedIndexes.value.includes(c.index))
}

function groupIndeterminate(g: { items: CleanupCommandItem[] }): boolean {
  const some = g.items.some((c) => checkedIndexes.value.includes(c.index))
  return some && !groupChecked(g)
}

function toggleGroup(g: { items: CleanupCommandItem[] }): void {
  const all = groupChecked(g)
  for (const c of g.items) {
    const at = checkedIndexes.value.indexOf(c.index)
    if (all && at >= 0) checkedIndexes.value.splice(at, 1)
    if (!all && at < 0) checkedIndexes.value.push(c.index)
  }
}

/** 扫描结果按同样规则分组聚合 */
const resultGroups = computed(() => {
  return GROUP_DEFS.map((g) => ({
    ...g,
    results: results.value.filter((r) => classifyCommand(r.name, tab.value) === g.key),
  })).filter((g) => g.results.length > 0)
})

/** 敏感类别（清理前给醒目提示） */
const sensitiveResults = computed(() =>
  results.value.filter((r) => /回收站|Defender|最近打开/.test(r.name)),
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

// ---------------------------------------------------------------------------
// 宿主交互（与旧版逻辑一致，仅状态机换轨）
// ---------------------------------------------------------------------------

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
  report.value = null
  statusText.value = '准备就绪'
  filterKeyword.value = ''
  phase.value = 'idle'
  await loadCommands()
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
  report.value = null
  statusText.value = '正在扫描...'
  phase.value = 'scanning'

  try {
    const r = await hostApi.cleanup.scanStart(tab.value, checkedIndexes.value)
    currentTaskId = r.taskId
  } catch (cause: unknown) {
    phase.value = 'idle'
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
      `即将清理 ${selections.length} 个类别、共 ${selectedDetailCount.value} 项（约 ${formatSize(selectedSize.value)}），清理后不可恢复。是否继续？`,
      '确认清理',
      { type: 'warning', confirmButtonText: '开始清理', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  progressValue.value = 0
  statusText.value = '正在清理...'
  phase.value = 'cleaning'

  try {
    const r = await hostApi.cleanup.cleanStart(tab.value, selections)
    currentTaskId = r.taskId
  } catch (cause: unknown) {
    phase.value = 'scanned'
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

function toggleResultGroup(g: { results: CategoryResult[] }): void {
  const all = g.results.every((r) => r.checked.every(Boolean))
  for (const r of g.results) r.checked = r.checked.map(() => !all)
}

function resultGroupChecked(g: { results: CategoryResult[] }): boolean {
  return g.results.length > 0 && g.results.every((r) => r.checked.every(Boolean))
}

function resultGroupIndeterminate(g: { results: CategoryResult[] }): boolean {
  const some = g.results.some((r) => r.checked.some(Boolean))
  return some && !resultGroupChecked(g)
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

function toggleAllResults(): void {
  const all = results.value.every((r) => r.checked.every(Boolean))
  for (const r of results.value) r.checked = r.checked.map(() => !all)
}

/** 导出清理报告（txt 下载，纯前端） */
function exportReport(): void {
  if (!report.value) return
  const r = report.value
  const lines = [
    `垃圾清理报告  ${new Date().toLocaleString()}`,
    `页签：${tab.value === 'file' ? '文件清理' : '注册表清理'}`,
    `清理量：${formatSize(r.cleanedBytes)}`,
    `成功：${r.successItems} 项    失败：${r.failedItems} 项`,
    '',
    '—— 各类别明细 ——',
    ...results.value.map((c) => `  ${c.name}：保留 ${c.details.length} 项 / ${formatSize(c.size)}`),
  ]
  const blob = new Blob([lines.join('\r\n')], { type: 'text/plain;charset=utf-8' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = `清理报告_${Date.now()}.txt`
  a.click()
  URL.revokeObjectURL(a.href)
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
      expanded: false,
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
  // 明细勾选默认全选
  item.checked = item.details.map(() => true)
  return item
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
    isScanningEnded()
    progressValue.value = 100

    if (wasScan) {
      if (payload.canceled) {
        statusText.value = '扫描已停止'
        // 已有部分结果则回到结果页，否则回首页
        phase.value = results.value.length > 0 ? 'scanned' : 'idle'
      } else {
        statusText.value = `扫描完成，共发现可清理垃圾 ${formatSize(payload.totalSize)}`
        phase.value = 'scanned'
        ElMessage.success(statusText.value)
      }
      appendLog(statusText.value)
    } else if (payload.canceled) {
      statusText.value = '清理已停止'
      appendLog(statusText.value)
      phase.value = 'scanned'
    } else {
      report.value = {
        totalSize: payload.totalSize,
        successItems: payload.successItems,
        failedItems: payload.failedItems,
        canceled: false,
        cleanedBytes: payload.totalSize,
      }
      statusText.value = `清理完成：成功 ${payload.successItems} 项，失败 ${payload.failedItems} 项`
      appendLog(statusText.value)
      phase.value = 'done'
      ElMessage.success('清理完成')
    }
  })

  await loadCommands()
})

function isScanningEnded(): void {
  if (phase.value === 'scanning') phase.value = 'scanned'
  if (phase.value === 'cleaning') phase.value = 'done'
}

onBeforeUnmount(() => {
  unsubscribeProgress?.()
  unsubscribeItem?.()
  unsubscribeDone?.()
})
</script>

<template>
  <div class="junk-cleaner">
    <!-- 顶栏：返回键 + 页签 + 说明 -->
    <div class="head">
      <el-button
        v-if="canGoBack"
        class="back-btn"
        :icon="ArrowLeft"
        circle
        text
        title="返回上一步"
        @click="goBack"
      />
      <el-radio-group :model-value="tab" :disabled="isProcessing" @change="onTabChange">
        <el-radio-button :value="'file'">文件清理</el-radio-button>
        <el-radio-button :value="'registry'">注册表清理</el-radio-button>
      </el-radio-group>
      <span class="hint">
        {{
          tab === 'file'
            ? '选择清理类别后一键扫描，再确认清理——全部本机执行'
            : '注册表清理默认扫描全部类别，勾选扫描结果后执行清理'
        }}
      </span>
    </div>

    <!-- ======================== idle：类别选择 + 一键扫描 ======================== -->
    <template v-if="phase === 'idle'">
      <div class="idle-grid">
        <el-card class="categories" shadow="never" body-class="category-body">
          <template #header>
            <div class="card-head">
              <span class="card-title">清理类别（{{ checkedIndexes.length }}/{{ commands.length }}）</span>
              <el-link type="primary" :underline="false" @click="onToggleSelectAll">全选/反选</el-link>
            </div>
          </template>
          <el-input v-model="filterKeyword" placeholder="搜索清理类别…" clearable class="cat-search">
            <template #prefix><el-icon><Search /></el-icon></template>
          </el-input>
          <div class="category-groups">
            <div v-for="g in commandGroups" :key="g.key" class="cat-group">
              <div class="cat-group-head" @click="g.collapsed = !g.collapsed">
                <el-icon class="cat-group-icon" :size="15"><component :is="g.icon" /></el-icon>
                <el-checkbox
                  :model-value="groupChecked(g)"
                  :indeterminate="groupIndeterminate(g)"
                  :disabled="isProcessing"
                  @click.stop
                  @change="() => toggleGroup(g)"
                />
                <span class="cat-group-label">{{ g.label }}</span>
                <span class="cat-group-count">{{ g.items.filter((c) => checkedIndexes.includes(c.index)).length }}/{{ g.items.length }}</span>
                <span class="cat-arrow">{{ g.collapsed ? '▸' : '▾' }}</span>
              </div>
              <div v-show="!g.collapsed" class="cat-items">
                <el-checkbox
                  v-for="item in g.items"
                  :key="item.index"
                  :model-value="checkedIndexes.includes(item.index)"
                  :disabled="isProcessing"
                  :title="item.description"
                  class="cat-item"
                  @change="() => { const at = checkedIndexes.indexOf(item.index); at >= 0 ? checkedIndexes.splice(at, 1) : checkedIndexes.push(item.index) }"
                >
                  {{ item.name }}
                </el-checkbox>
              </div>
            </div>
          </div>
        </el-card>

        <div class="hero">
          <div class="hero-ring" @click="onScan">
            <span class="hero-orbit" />
            <el-progress
              type="dashboard"
              :percentage="8"
              :width="168"
              :stroke-width="10"
              :color="'#409eff'"
              class="hero-ring-bg"
            />
            <div class="hero-ring-core">
              <el-icon :size="34"><VideoPlay /></el-icon>
              <span class="hero-ring-text">一键扫描</span>
            </div>
          </div>
          <div class="hero-summary">
            <div class="hero-stat">
              <span class="hero-stat-num">{{ checkedIndexes.length }}</span>
              <span class="hero-stat-label">已选类别</span>
            </div>
            <div class="hero-divider" />
            <div class="hero-stat">
              <span class="hero-stat-num">{{ commands.length }}</span>
              <span class="hero-stat-label">全部类别</span>
            </div>
            <div class="hero-divider" />
            <div class="hero-stat">
              <span class="hero-stat-num">{{ tab === 'file' ? commands.length : '—' }}</span>
              <span class="hero-stat-label">覆盖范围</span>
            </div>
          </div>
          <p class="hero-tip">
            扫描不会删除任何文件；扫描完成后可逐项勾选确认，清理前还会再次确认。
          </p>
          <el-button v-if="results.length > 0" text type="primary" @click="phase = 'scanned'">
            查看上次扫描结果（{{ results.length }} 类 / {{ formatSize(totalSize) }}）
          </el-button>
        </div>
      </div>
    </template>

    <!-- ======================== scanning / cleaning：环形进度 + 实时动态 ======================== -->
    <template v-else-if="isProcessing">
      <div class="run-grid">
        <el-card class="run-hero" shadow="never">
          <div class="run-ring" :class="phase === 'cleaning' ? 'is-clean' : 'is-scan'">
            <!-- 装饰层：能量光晕 / 旋转虚线外环（带轨道光点）/ 能量头 -->
            <div class="run-ring-halo" />
            <div class="run-ring-dashes" />
            <div
              class="run-ring-head"
              :style="{ transform: `rotate(${headAngle}deg)` }"
            >
              <span class="run-ring-head-dot" />
            </div>
            <el-progress
              type="dashboard"
              :percentage="Math.min(displayedPct, 100)"
              :width="188"
              :stroke-width="12"
              :color="phase === 'cleaning' ? '#67c23a' : '#409eff'"
            >
              <template #default>
                <div class="run-ring-core">
                  <span class="run-ring-core-glow" />
                  <span class="run-ring-pct">{{ Math.min(Math.round(displayedPct), 100) }}<span class="run-ring-pct-sign">%</span></span>
                  <span class="run-ring-label">
                    {{ phase === 'cleaning' ? '正在清理' : '正在扫描' }}<span class="run-dots"><i /><i /><i /></span>
                  </span>
                </div>
              </template>
            </el-progress>
          </div>
          <div class="run-info">
            <p class="run-current">{{ statusText }}</p>
            <p class="run-sub">任务由宿主本机执行，可随时停止；已发现结果实时显示在下方</p>
            <div class="run-info-actions">
              <el-button type="danger" plain :icon="RefreshRight" @click="onStop">停止</el-button>
              <el-button text :icon="ArrowLeft" @click="goBack">取消并返回</el-button>
            </div>
          </div>
        </el-card>

        <el-card class="run-side" shadow="never" body-class="run-side-body">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ phase === 'cleaning' ? '清理动态' : '扫描动态' }}</span>
              <span class="dim">已发现 {{ results.length }} 类 / {{ formatSize(totalSize) }}</span>
            </div>
          </template>
          <div ref="logBox" class="log-box">
            <div v-if="logLines.length === 0" class="log-empty">等待宿主输出…</div>
            <div v-for="(line, i) in logLines" :key="i" class="log-line">{{ line }}</div>
          </div>
        </el-card>
      </div>

      <el-card v-if="results.length > 0" class="run-found" shadow="never" body-class="run-found-body">
        <div v-for="r in results" :key="r.index" class="found-row">
          <el-icon class="found-done" :size="14"><CircleCheckFilled /></el-icon>
          <span class="found-name">{{ r.name }}</span>
          <span class="found-size">{{ formatSize(r.size) }}</span>
          <span class="found-count">{{ r.details.length }} 项</span>
        </div>
      </el-card>
    </template>

    <!-- ======================== scanned：分组结果树 + 汇总栏 ======================== -->
    <template v-else-if="phase === 'scanned'">
      <div class="result-grid">
        <el-card class="result-tree" shadow="never" body-class="tree-body">
          <template #header>
            <div class="card-head">
              <span class="card-title">扫描结果（{{ results.length }} 类 / {{ totalItemCount }} 项）</span>
              <div class="head-links">
                <el-link type="primary" :underline="false" @click="toggleAllResults">全选/反选</el-link>
                <el-link type="primary" :underline="false" @click="onScan">重新扫描</el-link>
              </div>
            </div>
          </template>
          <div v-for="g in resultGroups" :key="g.key" class="res-group">
            <div class="res-group-head" @click="g.collapsed = !g.collapsed">
              <el-icon class="cat-group-icon" :size="15"><component :is="g.icon" /></el-icon>
              <span class="res-group-label">{{ g.label }}</span>
              <span class="res-group-meta">
                {{ formatSize(g.results.reduce((s, r) => s + r.size, 0)) }} · {{ g.results.length }} 类
              </span>
              <el-checkbox
                :model-value="resultGroupChecked(g)"
                :indeterminate="resultGroupIndeterminate(g)"
                @click.stop
                @change="() => toggleResultGroup(g)"
              />
              <span class="cat-arrow">{{ g.collapsed ? '▸' : '▾' }}</span>
            </div>
            <div v-show="!g.collapsed" class="res-cats">
              <div v-for="category in g.results" :key="category.index" class="res-cat">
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
                <div v-show="category.expanded" class="detail-list yd-zebra">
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
          </div>
        </el-card>

        <div class="summary-rail">
          <el-card shadow="never" class="sum-card">
            <div class="sum-big">{{ formatSize(totalSize) }}</div>
            <div class="sum-label">可清理总量 · {{ totalItemCount }} 项</div>
            <div class="sum-bars">
              <div
                v-for="g in resultGroups"
                :key="g.key"
                class="sum-bar-row"
                :title="`${g.label}：${formatSize(g.results.reduce((s, r) => s + r.size, 0))}`"
              >
                <span class="sum-bar-label">{{ g.label }}</span>
                <div class="sum-bar-track">
                  <div
                    class="sum-bar-fill"
                    :style="{
                      width: `${Math.max(4, (g.results.reduce((s, r) => s + r.size, 0) / Math.max(totalSize, 1)) * 100)}%`,
                    }"
                  />
                </div>
              </div>
            </div>
          </el-card>
          <el-alert
            v-for="r in sensitiveResults"
            :key="r.index"
            :title="`${r.name}（${formatSize(r.size)}）含个人信息或近期数据，请确认后再清理`"
            type="warning"
            :closable="false"
            class="sum-alert"
          />
        </div>
      </div>
    </template>

    <!-- ======================== done：清理报告 ======================== -->
    <template v-else-if="phase === 'done' && report">
      <div class="done-grid">
        <el-card class="done-hero" shadow="never">
          <el-icon class="done-icon" :size="52" color="#67c23a"><CircleCheckFilled /></el-icon>
          <h2 class="done-title">清理完成</h2>
          <p class="done-sub">
            已清理 {{ formatSize(report.cleanedBytes) }} · 成功 {{ report.successItems }} 项
            <template v-if="report.failedItems > 0"> · 失败 {{ report.failedItems }} 项</template>
          </p>
          <div class="done-actions">
            <el-button type="primary" :icon="VideoPlay" @click="onScan">再扫一次</el-button>
            <el-button v-if="results.length > 0" @click="phase = 'scanned'">查看保留项（{{ results.length }} 类）</el-button>
            <el-button text @click="exportReport">导出报告</el-button>
          </div>
        </el-card>

        <el-card v-if="results.length > 0" class="done-rest" shadow="never" body-class="run-found-body">
          <template #header>
            <span class="card-title">未清理项（{{ results.length }} 类，通常为被占用或新产生）</span>
          </template>
          <div v-for="r in results" :key="r.index" class="found-row">
            <el-icon class="found-warn" :size="14"><WarningFilled /></el-icon>
            <span class="found-name">{{ r.name }}</span>
            <span class="found-size">{{ formatSize(r.size) }}</span>
            <span class="found-count">{{ r.details.length }} 项</span>
          </div>
        </el-card>
        <el-card v-else shadow="never" class="done-rest">
          <el-empty description="全部清理干净，没有残留项" :image-size="90" />
        </el-card>
      </div>
    </template>

    <!-- ======================== 固定底部操作条 ======================== -->
    <div class="action-bar">
      <div v-if="isProcessing" class="bar-progress">
        <el-progress :percentage="Math.min(progressValue, 100)" :show-text="false" :stroke-width="6" />
      </div>
      <div class="bar-row">
        <span class="bar-status">{{ statusText }}</span>
        <div class="actions">
          <template v-if="phase === 'idle'">
            <el-button
              type="primary"
              size="large"
              class="shimmer-btn"
              :disabled="tab === 'file' && checkedIndexes.length === 0"
              @click="onScan"
            >
              扫描垃圾
            </el-button>
          </template>
          <template v-else-if="phase === 'scanned'">
            <el-button :disabled="results.length === 0" @click="toggleAllResults">全选/反选</el-button>
            <el-button :disabled="results.length === 0" @click="onScan">重新扫描</el-button>
            <el-button
              type="primary"
              size="large"
              class="shimmer-btn shimmer-fast"
              :disabled="selectedDetailCount === 0"
              @click="onClean"
            >
              开始清理（已选 {{ formatSize(selectedSize) }} / {{ selectedDetailCount }} 项）
            </el-button>
          </template>
          <template v-else-if="phase === 'done'">
            <el-button @click="onScan">再扫一次</el-button>
            <el-button text @click="exportReport">导出报告</el-button>
          </template>
        </div>
      </div>
    </div>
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

.back-btn {
  font-size: 16px;
  color: var(--el-text-color-regular);
}

.hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.head-links {
  display: flex;
  gap: 12px;
}

.card-title {
  font-size: 13px;
  font-weight: 600;
}

.dim {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

/* ---------- idle ---------- */
/* 行高必须锁死为 minmax(0,1fr)：默认 auto 行会被内容撑开，
   内层 overflow:auto 永远不触发，表现为"显示不全且不能滚动" */
.idle-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.1fr) minmax(320px, 0.9fr);
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.categories {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.categories :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.cat-search {
  flex: 0 0 auto;
}

.category-groups {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.cat-group {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  margin-bottom: 8px;
  overflow: hidden;
}

.cat-group-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 10px;
  background: var(--el-fill-color-light);
  cursor: pointer;
  user-select: none;
}

.cat-group-icon {
  color: var(--el-color-primary);
}

.cat-group-label {
  font-size: 13px;
  font-weight: 600;
}

.cat-group-count {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.cat-arrow {
  margin-left: auto;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.cat-items {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(180px, 1fr));
  gap: 2px 10px;
  padding: 8px 10px;
}

.cat-item {
  margin-right: 0;
}

.cat-item :deep(.el-checkbox__label) {
  font-size: 12.5px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.hero {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 20px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-bg-color);
  padding: 24px;
}

.hero-ring {
  position: relative;
  cursor: pointer;
  transition: transform 0.2s;
}

.hero-ring:hover {
  transform: scale(1.03);
}

/* 静置时缓慢旋转的虚线外环 + 悬停发光，暗示"可点击" */
.hero-ring::before {
  content: '';
  position: absolute;
  inset: -9px;
  border-radius: 50%;
  border: 1.5px dashed var(--el-color-primary-light-5);
  animation: jc-spin 20s linear infinite;
  pointer-events: none;
  transition: border-color 0.2s;
}

.hero-ring:hover::before {
  border-color: var(--el-color-primary-light-3);
}

/* 外轨道：两颗发光卫星随环旋转 */
.hero-orbit {
  position: absolute;
  inset: -9px;
  border-radius: 50%;
  animation: jc-spin 20s linear infinite;
  pointer-events: none;
}

.hero-orbit::before,
.hero-orbit::after {
  content: '';
  position: absolute;
  border-radius: 50%;
}

.hero-orbit::before {
  width: 7px;
  height: 7px;
  top: -3px;
  left: calc(50% - 3px);
  background: var(--el-color-primary);
  box-shadow: 0 0 10px var(--el-color-primary);
}

.hero-orbit::after {
  width: 4px;
  height: 4px;
  bottom: 8px;
  right: 6px;
  background: var(--el-color-primary-light-3);
  box-shadow: 0 0 7px var(--el-color-primary-light-3);
}

.hero-ring:hover :deep(.el-progress-circle__path) {
  filter: drop-shadow(0 0 8px rgb(64 158 255 / 45%));
}

/* 装饰底环：百分比文本隐藏，中央覆盖自定义内容 */
.hero-ring-bg :deep(.el-progress__text) {
  display: none;
}

.hero-ring-core {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 6px;
  color: var(--el-color-primary);
}

.hero-ring-text {
  font-size: 17px;
  font-weight: 600;
}

.hero-summary {
  display: flex;
  align-items: center;
  gap: 24px;
}

.hero-stat {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
}

.hero-stat-num {
  font-size: 22px;
  font-weight: 700;
  font-family: Consolas, monospace;
}

.hero-stat-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.hero-divider {
  width: 1px;
  height: 30px;
  background: var(--el-border-color-lighter);
}

.hero-tip {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  text-align: center;
  margin: 0;
  max-width: 380px;
}

/* ---------- scanning / cleaning ---------- */
.run-grid {
  display: grid;
  grid-template-columns: minmax(320px, 0.9fr) minmax(0, 1.1fr);
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.run-hero {
  display: flex;
  align-items: center;
  justify-content: center;
}

.run-hero :deep(.el-card__body) {
  display: flex;
  align-items: center;
  gap: 28px;
}

/* ---------- 运行中圆环：渐变描边 + 旋转虚线外环 + 呼吸光晕 ---------- */

.run-ring {
  position: relative;
  display: flex;
}

/* 圆弧描边跟随百分比平滑过渡 + 轻微发光 */
.run-ring :deep(.el-progress-circle__path) {
  transition: stroke-dasharray 0.45s cubic-bezier(0.22, 1, 0.36, 1);
  filter: drop-shadow(0 0 6px rgb(64 158 255 / 55%));
}

.run-ring.is-clean :deep(.el-progress-circle__path) {
  filter: drop-shadow(0 0 6px rgb(103 194 58 / 55%));
}

/* 呼吸光晕：盘面底色随进度色缓慢脉动 */
.run-ring-halo {
  position: absolute;
  inset: 14px;
  border-radius: 50%;
  pointer-events: none;
  animation: jc-halo 2.4s ease-in-out infinite;
}

.run-ring.is-scan .run-ring-halo {
  background: radial-gradient(circle, rgb(64 158 255 / 14%) 0%, transparent 68%);
}

.run-ring.is-clean .run-ring-halo {
  background: radial-gradient(circle, rgb(103 194 58 / 14%) 0%, transparent 68%);
}

/* 旋转虚线外环：暗示"正在工作" */
.run-ring-dashes {
  position: absolute;
  inset: -6px;
  border-radius: 50%;
  border: 1.5px dashed var(--el-color-primary-light-5);
  animation: jc-spin 14s linear infinite;
  pointer-events: none;
}

.run-ring.is-clean .run-ring-dashes {
  border-color: var(--el-color-success-light-5);
  animation-direction: reverse;
}

/* 轨道光点（参考能量环：外环上两颗发光卫星随环旋转） */
.run-ring-dashes::before,
.run-ring-dashes::after {
  content: '';
  position: absolute;
  border-radius: 50%;
}

.run-ring-dashes::before {
  width: 8px;
  height: 8px;
  top: -5px;
  left: calc(50% - 4px);
  background: var(--el-color-primary);
  box-shadow: 0 0 12px var(--el-color-primary);
}

.run-ring-dashes::after {
  width: 5px;
  height: 5px;
  bottom: 10px;
  right: 8px;
  background: var(--el-color-primary-light-3);
  box-shadow: 0 0 8px var(--el-color-primary-light-3);
}

.run-ring.is-clean .run-ring-dashes::before {
  background: var(--el-color-success);
  box-shadow: 0 0 12px var(--el-color-success);
}

.run-ring.is-clean .run-ring-dashes::after {
  background: var(--el-color-success-light-3);
  box-shadow: 0 0 8px var(--el-color-success-light-3);
}

/* 能量头：跟随进度端点的白色发光点 */
.run-ring-head {
  position: absolute;
  inset: 6px;
  pointer-events: none;
  transition: transform 0.45s cubic-bezier(0.22, 1, 0.36, 1);
}

.run-ring-head-dot {
  position: absolute;
  top: -3px;
  left: calc(50% - 3px);
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #fff;
  box-shadow:
    0 0 10px var(--el-color-primary),
    0 0 4px #fff;
  opacity: 0;
  animation: jc-head-in 0.4s ease 0.2s forwards;
}

.run-ring.is-clean .run-ring-head-dot {
  box-shadow:
    0 0 10px var(--el-color-success),
    0 0 4px #fff;
}

@keyframes jc-head-in {
  to {
    opacity: 1;
  }
}

@keyframes jc-spin {
  to {
    transform: rotate(360deg);
  }
}

@keyframes jc-halo {
  0%,
  100% {
    opacity: 0.45;
    transform: scale(0.96);
  }
  50% {
    opacity: 1;
    transform: scale(1.02);
  }
}

.run-ring-core {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
}

/* 中心辉光核：内发光圆盘缓慢呼吸（参考能量环 inner-core） */
.run-ring-core-glow {
  position: absolute;
  inset: -34px;
  border-radius: 50%;
  background: radial-gradient(circle at 32% 30%, rgb(64 158 255 / 16%), rgb(64 158 255 / 5%) 55%, transparent 75%);
  border: 1px solid var(--el-color-primary-light-7);
  box-shadow:
    inset 0 0 28px rgb(64 158 255 / 22%),
    0 0 22px rgb(64 158 255 / 18%);
  animation: jc-core-breath 3s ease-in-out infinite;
  pointer-events: none;
}

.run-ring.is-clean .run-ring-core-glow {
  background: radial-gradient(circle at 32% 30%, rgb(103 194 58 / 16%), rgb(103 194 58 / 5%) 55%, transparent 75%);
  border-color: var(--el-color-success-light-7);
  box-shadow:
    inset 0 0 28px rgb(103 194 58 / 22%),
    0 0 22px rgb(103 194 58 / 18%);
}

@keyframes jc-core-breath {
  0%,
  100% {
    box-shadow:
      inset 0 0 24px rgb(64 158 255 / 18%),
      0 0 18px rgb(64 158 255 / 14%);
  }
  50% {
    box-shadow:
      inset 0 0 36px rgb(64 158 255 / 32%),
      0 0 32px rgb(64 158 255 / 26%);
  }
}

.run-ring-pct {
  font-size: 34px;
  font-weight: 700;
  font-family: Consolas, monospace;
  line-height: 1;
  font-variant-numeric: tabular-nums;
  /* 渐变文字（能量感），明暗主题都保证可读 */
  background: linear-gradient(180deg, var(--el-color-primary-light-3), var(--el-color-primary-dark-2));
  background-clip: text;
  -webkit-background-clip: text;
  color: transparent;
}

.run-ring-pct-sign {
  font-size: 15px;
  font-weight: 600;
  color: var(--el-text-color-secondary);
  margin-left: 2px;
}

.run-ring-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  display: inline-flex;
  align-items: center;
}

/* 跳动的三个点 */
.run-dots {
  display: inline-flex;
  gap: 3px;
  margin-left: 4px;
}

.run-dots i {
  width: 4px;
  height: 4px;
  border-radius: 50%;
  background: currentColor;
  animation: jc-dot 1.2s ease-in-out infinite;
}

.run-dots i:nth-child(2) {
  animation-delay: 0.15s;
}

.run-dots i:nth-child(3) {
  animation-delay: 0.3s;
}

@keyframes jc-dot {
  0%,
  60%,
  100% {
    opacity: 0.25;
    transform: translateY(0);
  }
  30% {
    opacity: 1;
    transform: translateY(-3px);
  }
}

.run-info {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
}

.run-info-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.run-current {
  font-size: 15px;
  font-weight: 600;
  margin: 0;
  word-break: break-all;
}

.run-sub {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  margin: 0;
}

.run-side {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.run-side :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 6px 12px;
}

.run-found {
  flex: 0 0 auto;
  max-height: 200px;
  overflow: auto;
}

.run-found :deep(.run-found-body) {
  padding: 4px 12px;
  overflow: auto;
}

.found-row {
  flex-shrink: 0;
  display: grid;
  grid-template-columns: 20px 1fr 90px 70px;
  align-items: center;
  gap: 8px;
  padding: 5px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);
  font-size: 12.5px;
}

.found-row:last-child {
  border-bottom: none;
}

.found-done {
  color: var(--el-color-success);
}

.found-warn {
  color: var(--el-color-warning);
}

.found-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.found-size {
  text-align: right;
  font-family: Consolas, monospace;
  color: var(--el-text-color-regular);
}

.found-count {
  text-align: right;
  color: var(--el-text-color-secondary);
}

/* ---------- scanned ---------- */
.result-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 280px;
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.result-tree {
  display: flex;
  flex-direction: column;
  min-height: 0;
  overflow: hidden;
}

/* body-class 挂的元素不带本组件 scoped 属性，必须走 :deep 才能命中 */
.result-tree :deep(.tree-body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

/* 🔴 全局 :where(.el-card__body) 让卡片体是 flex column：
   .res-group 作为 flex 子项默认可收缩，叠加自身 overflow:hidden（最小高度归 0），
   会被压扁到正好塞满容器 —— 表现为"没有滚动条且内容被裁"。必须禁用收缩 */
.result-tree :deep(.res-group) {
  flex-shrink: 0;
}

.res-group {
  margin-bottom: 8px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.res-group-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 10px;
  background: var(--el-fill-color-light);
  cursor: pointer;
  user-select: none;
}

.res-group-label {
  font-size: 13px;
  font-weight: 600;
}

.res-group-meta {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.res-group-head .el-checkbox {
  margin-left: auto;
}

.res-cats {
  padding: 4px 10px;
}

.res-cat {
  border-bottom: 1px dashed var(--el-border-color-lighter);
}

.res-cat:last-child {
  border-bottom: none;
}

.group-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 5px 0;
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

.group-size {
  margin-left: auto;
  font-family: Consolas, monospace;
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

.detail-more {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  padding: 4px 0;
}

.summary-rail {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 0;
  overflow: auto;
}

.sum-card :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.sum-big {
  font-size: 30px;
  font-weight: 700;
  font-family: Consolas, monospace;
  color: var(--el-color-primary);
}

.sum-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.sum-bars {
  display: flex;
  flex-direction: column;
  gap: 7px;
}

.sum-bar-row {
  display: grid;
  grid-template-columns: 62px 1fr;
  align-items: center;
  gap: 8px;
}

.sum-bar-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.sum-bar-track {
  height: 8px;
  border-radius: 4px;
  background: var(--el-fill-color);
  overflow: hidden;
}

.sum-bar-fill {
  height: 100%;
  border-radius: 4px;
  background: linear-gradient(90deg, #79bbff, #409eff);
}

.sum-alert {
  flex: 0 0 auto;
}

/* ---------- done ---------- */
.done-grid {
  display: grid;
  grid-template-columns: minmax(300px, 0.9fr) minmax(0, 1.1fr);
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.done-hero {
  display: flex;
  align-items: center;
  justify-content: center;
}

.done-hero :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
  text-align: center;
}

.done-title {
  margin: 0;
  font-size: 22px;
}

.done-sub {
  margin: 0;
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.done-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  justify-content: center;
}

.done-rest {
  display: flex;
  flex-direction: column;
  min-height: 0;
  overflow: auto;
}

/* ---------- 底部操作条 ---------- */
.action-bar {
  flex: 0 0 auto;
  border-top: 1px solid var(--el-border-color-lighter);
  background: var(--el-bg-color);
  padding: 10px 4px 2px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.bar-progress {
  margin-top: -4px;
}

.bar-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.bar-status {
  font-size: 13px;
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

/* ---------- 流光按钮：高光斜带周期性扫过 ---------- */

.shimmer-btn {
  position: relative;
  overflow: hidden;
  border: none;
  transition:
    transform 0.2s,
    box-shadow 0.2s;
}

/* 主按钮扫流光 */
.shimmer-btn::after {
  content: '';
  position: absolute;
  top: -20%;
  bottom: -20%;
  left: -80%;
  width: 45%;
  background: linear-gradient(
    105deg,
    transparent 0%,
    rgb(255 255 255 / 18%) 35%,
    rgb(255 255 255 / 55%) 50%,
    rgb(255 255 255 / 18%) 65%,
    transparent 100%
  );
  transform: skewX(-22deg);
  animation: jc-shimmer 2.6s cubic-bezier(0.4, 0, 0.2, 1) infinite;
  pointer-events: none;
}

@keyframes jc-shimmer {
  0% {
    left: -80%;
  }
  55%,
  100% {
    left: 160%;
  }
}

.shimmer-btn:hover:not(.is-disabled) {
  transform: translateY(-2px);
  box-shadow: 0 8px 20px rgb(64 158 255 / 45%);
}

.shimmer-btn:active:not(.is-disabled) {
  transform: translateY(0);
}

/* 绿色变体（开始清理）：光带 + 阴影换成成功色 */
.shimmer-green::after {
  background: linear-gradient(
    105deg,
    transparent 0%,
    rgb(255 255 255 / 20%) 35%,
    rgb(255 255 255 / 55%) 50%,
    rgb(255 255 255 / 20%) 65%,
    transparent 100%
  );
}

.shimmer-green:hover:not(.is-disabled) {
  box-shadow: 0 8px 20px rgb(103 194 58 / 45%);
}

/* 大按钮在扫描态下流光加速 */
.shimmer-fast::after {
  animation-duration: 1.4s;
}

/* ---------- 动态日志 ---------- */
.log-box {
  height: 100%;
  overflow: auto;
  font-family: Consolas, 'Courier New', monospace;
  font-size: 12px;
  line-height: 1.6;
}

.log-empty {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  padding: 4px 0;
}

.log-line {
  white-space: pre-wrap;
  word-break: break-all;
}
</style>
