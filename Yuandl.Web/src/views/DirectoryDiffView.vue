<script setup lang="ts">

import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { DirDiffItem, DirDiffOutcome } from '@/types/host'
defineOptions({ name: "management-directory-diff" });

/**
 * 文件 / 目录对比（Diff）
 * ----------------------------------------------------------------------------
 * 与「文本对比」页的分工：那个比**两段文本**，本页比**两棵目录树**。
 *
 * 为什么必须在宿主（`native.DirCompare`）：
 *   1. WebView2 的 `webkitdirectory` 要用户每次都重新手选一遍，且拿不到绝对路径
 *      —— 而本页的核心用法是「把上次发布的目录和这次对一遍」；
 *   2. 要比内容就得读文件算 SHA-256，浏览器里只能靠 FileReader 逐个读，
 *      上千文件时既慢又得持有全部 Blob。
 *
 * 默认「只比大小」：绝大多数文件没变，逐个读全量字节在 GB 级目录上是分钟级 IO。
 * 需要严格结果时打开「比对文件内容」即可（走 SHA-256，大小相同才算候选）。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

const leftPath = ref('')
const rightPath = ref('')

const compareContent = ref(false)
const ignoreCase = ref(true)
const includeSame = ref(false)
const excludeGlobs = ref('node_modules, .git, dist, bin, obj, .vs')
const maxEntries = ref(60000)

const loading = ref(false)
const outcome = ref<DirDiffOutcome | null>(null)
const errorText = ref('')
const elapsedMs = ref(0)

/** 结果筛选：默认只看差异，避免"相同"项把有用的顶下去 */
const filterKind = ref<'changed' | 'all' | 'added' | 'removed' | 'modified' | 'same'>('changed')

/** 路径搜索 */
const keyword = ref('')

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

const items = computed<DirDiffItem[]>(() => outcome.value?.items ?? [])
const summary = computed(() => outcome.value?.summary ?? null)

const filtered = computed(() => {
  let rows = items.value
  if (filterKind.value === 'changed') {
    rows = rows.filter((item) => item.kind !== 'same')
  } else if (filterKind.value !== 'all') {
    rows = rows.filter((item) => item.kind === filterKind.value)
  }
  const kw = keyword.value.trim().toLowerCase()
  if (kw) {
    rows = rows.filter((item) => item.path.toLowerCase().includes(kw))
  }
  return rows
})

const canCompare = computed(() => leftPath.value.trim().length > 0 && rightPath.value.trim().length > 0 && !loading.value)

/* -------------------------------------------------------------------------- */
/* 路径选择                                                                     */
/* -------------------------------------------------------------------------- */

async function pickFolder(side: 'left' | 'right'): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前环境不支持系统文件夹对话框')
    return
  }
  try {
    const picked = await hostApi.file.pickFolder({ title: side === 'left' ? '选择左侧目录' : '选择右侧目录' })
    if (picked.canceled || !picked.path) {
      return
    }
    if (side === 'left') {
      leftPath.value = picked.path
    } else {
      rightPath.value = picked.path
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择目录失败：${toMessage(cause)}`)
  }
}

async function pickFile(side: 'left' | 'right'): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({ title: side === 'left' ? '选择左侧文件' : '选择右侧文件' })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    if (side === 'left') {
      leftPath.value = picked.paths[0]
    } else {
      rightPath.value = picked.paths[0]
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择文件失败：${toMessage(cause)}`)
  }
}

function swapSides(): void {
  const temp = leftPath.value
  leftPath.value = rightPath.value
  rightPath.value = temp
  if (outcome.value) {
    // 交换后旧结果的 added/removed 语义反了，直接清掉更诚实
    outcome.value = null
  }
}

/* -------------------------------------------------------------------------- */
/* 对比                                                                         */
/* -------------------------------------------------------------------------- */

async function runCompare(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning('目录对比需要宿主环境（浏览器里无法遍历本地目录）')
    return
  }
  if (!canCompare.value) {
    return
  }
  loading.value = true
  errorText.value = ''
  const startedAt = performance.now()
  try {
    outcome.value = await hostApi.native.dirCompare({
      leftPath: leftPath.value.trim(),
      rightPath: rightPath.value.trim(),
      compareContent: compareContent.value,
      ignoreCase: ignoreCase.value,
      includeSame: includeSame.value,
      excludeGlobs: excludeGlobs.value,
      maxEntries: maxEntries.value,
    })
    elapsedMs.value = Math.round(performance.now() - startedAt)
    filterKind.value = 'changed'
    keyword.value = ''
    const total = summary.value ? summary.value.added + summary.value.removed + summary.value.modified : 0
    if (total === 0) {
      ElMessage.success('两侧完全一致')
    } else {
      ElMessage.success(`发现 ${total} 处差异`)
    }
  } catch (cause: unknown) {
    errorText.value = toMessage(cause)
    outcome.value = null
    ElMessage.error(`对比失败：${errorText.value}`)
  } finally {
    loading.value = false
  }
}

function reset(): void {
  outcome.value = null
  errorText.value = ''
  keyword.value = ''
}

/* -------------------------------------------------------------------------- */
/* 展示辅助                                                                     */
/* -------------------------------------------------------------------------- */

const KIND_META: Record<DirDiffItem['kind'], { label: string; tag: 'success' | 'danger' | 'warning' | 'info' }> = {
  added: { label: '新增', tag: 'success' },
  removed: { label: '删除', tag: 'danger' },
  modified: { label: '修改', tag: 'warning' },
  same: { label: '相同', tag: 'info' },
}

const REASON_LABEL: Record<string, string> = {
  size: '大小不同',
  content: '内容不同',
  'time-only': '仅时间不同',
}

function kindLabel(kind: DirDiffItem['kind']): string {
  return KIND_META[kind].label
}

function kindTag(kind: DirDiffItem['kind']): 'success' | 'danger' | 'warning' | 'info' {
  return KIND_META[kind].tag
}

/** 字节 → 人类可读（1024 进制，保留 1 位小数） */
function formatBytes(bytes: number): string {
  if (!bytes || bytes < 0) {
    return '0 B'
  }
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let index = 0
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024
    index++
  }
  return `${index === 0 ? value : value.toFixed(1)} ${units[index]}`
}

/** 大小变化：正数 = 变大（红），负数 = 变小（绿）—— 沿用国内涨红跌绿的直觉 */
function sizeDelta(row: DirDiffItem): string {
  const delta = row.rightSize - row.leftSize
  if (delta === 0) {
    return '—'
  }
  const sign = delta > 0 ? '+' : '-'
  return `${sign}${formatBytes(Math.abs(delta))}`
}

function deltaClass(row: DirDiffItem): string {
  const delta = row.rightSize - row.leftSize
  if (delta === 0) {
    return 'delta-flat'
  }
  return delta > 0 ? 'delta-up' : 'delta-down'
}

/** 双击行 → 在资源管理器里定位（存在的那一侧） */
async function revealRow(row: DirDiffItem): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    return
  }
  const base = row.kind === 'added' ? rightPath.value : leftPath.value
  if (!base) {
    return
  }
  const sep = base.includes('\\') ? '\\' : '/'
  const target = base.endsWith(sep) || base.endsWith('/') ? `${base}${row.path}` : `${base}${sep}${row.path}`
  try {
    await hostApi.native.revealInExplorer(target.replace(/\//g, sep))
  } catch (cause: unknown) {
    ElMessage.error(`定位失败：${toMessage(cause)}`)
  }
}

async function copyPaths(): Promise<void> {
  if (filtered.value.length === 0) {
    return
  }
  const text = filtered.value.map((row) => row.path).join('\n')
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`已复制 ${filtered.value.length} 条路径`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

async function copyReport(): Promise<void> {
  if (!summary.value) {
    return
  }
  const s = summary.value
  const lines = [
    `目录对比报告`,
    `左侧：${leftPath.value}`,
    `右侧：${rightPath.value}`,
    `模式：${compareContent.value ? '比对内容（SHA-256）' : '只比大小'}`,
    `排除：${excludeGlobs.value || '（无）'}`,
    ``,
    `新增 ${s.added} / 删除 ${s.removed} / 修改 ${s.modified} / 相同 ${s.same}`,
    `左侧合计 ${formatBytes(s.totalLeftBytes)}，右侧合计 ${formatBytes(s.totalRightBytes)}`,
    ``,
    ...items.value
      .filter((row) => row.kind !== 'same')
      .map((row) => `${kindLabel(row.kind).padEnd(2, ' ')}\t${row.path}\t${formatBytes(row.leftSize)} → ${formatBytes(row.rightSize)}`),
  ]
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(lines.join('\n'))
    } else {
      await navigator.clipboard.writeText(lines.join('\n'))
    }
    ElMessage.success('报告已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}
</script>

<template>
  <div class="dir-diff">
    <el-card shadow="never" class="options">
      <div class="path-row">
        <span class="option-label">左侧</span>
        <el-input v-model="leftPath" placeholder="旧版本目录或文件（可直接粘贴路径）" clearable>
          <template #append>
            <el-button :disabled="!fileBridgeAvailable" @click="pickFolder('left')">目录</el-button>
            <el-button :disabled="!fileBridgeAvailable" @click="pickFile('left')">文件</el-button>
          </template>
        </el-input>
      </div>

      <div class="path-row">
        <span class="option-label">右侧</span>
        <el-input v-model="rightPath" placeholder="新版本目录或文件" clearable>
          <template #append>
            <el-button :disabled="!fileBridgeAvailable" @click="pickFolder('right')">目录</el-button>
            <el-button :disabled="!fileBridgeAvailable" @click="pickFile('right')">文件</el-button>
          </template>
        </el-input>
      </div>

      <div class="option-row">
        <el-checkbox v-model="compareContent">比对文件内容（SHA-256）</el-checkbox>
        <el-checkbox v-model="ignoreCase">路径忽略大小写</el-checkbox>
        <el-checkbox v-model="includeSame">结果包含「相同」项</el-checkbox>

        <span class="option-label">排除</span>
        <el-input v-model="excludeGlobs" class="w-320" size="default" placeholder="node_modules, .git, dist（逗号分隔，支持 * 与 ?）" />

        <span class="option-label">上限</span>
        <el-input-number v-model="maxEntries" :min="100" :max="500000" :step="10000" controls-position="right" class="w-140" />

        <div class="option-actions">
          <el-button :disabled="!leftPath || !rightPath" @click="swapSides">交换</el-button>
          <el-button :disabled="!outcome" @click="reset">清空结果</el-button>
          <el-button type="primary" :loading="loading" :disabled="!canCompare" @click="runCompare">开始对比</el-button>
        </div>
      </div>

      <div class="hint">
        「只比大小」是默认：目录树动辄上千文件，逐个读字节在 GB 级目录上是分钟级 IO。要严格结果就勾上「比对文件内容」。
        符号链接 / 联接点不会被跟随，避免成环与重复计数。
      </div>
    </el-card>

    <template v-if="summary">
      <el-card shadow="never" class="summary">
        <div class="summary-row">
          <div class="summary-cell">
            <span class="summary-label">新增</span>
            <span class="summary-value c-added">{{ summary.added }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">删除</span>
            <span class="summary-value c-removed">{{ summary.removed }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">修改</span>
            <span class="summary-value c-modified">{{ summary.modified }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">相同</span>
            <span class="summary-value">{{ summary.same }}</span>
          </div>
          <el-divider direction="vertical" />
          <div class="summary-cell">
            <span class="summary-label">左侧合计</span>
            <span class="summary-value">{{ formatBytes(summary.totalLeftBytes) }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">右侧合计</span>
            <span class="summary-value">{{ formatBytes(summary.totalRightBytes) }}</span>
          </div>
          <div class="summary-cell">
            <span class="summary-label">耗时</span>
            <span class="summary-value">{{ elapsedMs }} ms</span>
          </div>

          <span class="summary-actions">
            <el-button size="small" text :disabled="filtered.length === 0" @click="copyPaths">复制路径</el-button>
            <el-button size="small" text @click="copyReport">复制报告</el-button>
          </span>
        </div>

        <el-alert
          v-if="summary.truncated"
          type="warning"
          :closable="false"
          show-icon
          class="truncate-alert"
          title="结果被截断"
          description="条目数超过上限，统计与列表都不完整。缩小对比范围，或调高「上限」后重跑。"
        />
        <el-alert
          v-if="summary.warnings.length > 0"
          type="info"
          :closable="false"
          show-icon
          class="truncate-alert"
          :title="`有 ${summary.warnings.length} 个路径没能读取`"
        >
          <div class="warning-list">
            <div v-for="(warn, index) in summary.warnings.slice(0, 20)" :key="index" class="warning-line">{{ warn }}</div>
            <div v-if="summary.warnings.length > 20" class="warning-line">…还有 {{ summary.warnings.length - 20 }} 条</div>
          </div>
        </el-alert>
      </el-card>

      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">差异明细</span>
            <span class="pane-actions">
              <el-radio-group v-model="filterKind" size="small">
                <el-radio-button value="changed">全部差异</el-radio-button>
                <el-radio-button value="added">新增</el-radio-button>
                <el-radio-button value="removed">删除</el-radio-button>
                <el-radio-button value="modified">修改</el-radio-button>
                <el-radio-button value="same">相同</el-radio-button>
                <el-radio-button value="all">全部</el-radio-button>
              </el-radio-group>
              <el-input v-model="keyword" size="small" class="w-220" placeholder="按路径筛选…" clearable />
              <el-tag size="small" effect="plain">{{ filtered.length }} / {{ items.length }}</el-tag>
            </span>
          </div>
        </template>

        <el-table :data="filtered" class="yd-zebra" size="small" height="100%" stripe @row-dblclick="revealRow">
          <el-table-column label="类型" width="76" align="center">
            <template #default="{ row }">
              <el-tag :type="kindTag(row.kind)" size="small" effect="plain">{{ kindLabel(row.kind) }}</el-tag>
            </template>
          </el-table-column>
          <el-table-column prop="path" label="路径" min-width="320" show-overflow-tooltip />
          <el-table-column label="左侧" width="110" align="right">
            <template #default="{ row }">{{ row.kind === 'added' ? '—' : formatBytes(row.leftSize) }}</template>
          </el-table-column>
          <el-table-column label="右侧" width="110" align="right">
            <template #default="{ row }">{{ row.kind === 'removed' ? '—' : formatBytes(row.rightSize) }}</template>
          </el-table-column>
          <el-table-column label="变化" width="110" align="right">
            <template #default="{ row }">
              <span :class="deltaClass(row)">{{ sizeDelta(row) }}</span>
            </template>
          </el-table-column>
          <el-table-column label="原因" width="110" align="center">
            <template #default="{ row }">
              <span class="reason-text">{{ row.reason ? REASON_LABEL[row.reason] ?? row.reason : '—' }}</span>
            </template>
          </el-table-column>
          <el-table-column label="左侧时间" width="150">
            <template #default="{ row }">{{ row.leftModified || '—' }}</template>
          </el-table-column>
          <el-table-column label="右侧时间" width="150">
            <template #default="{ row }">{{ row.rightModified || '—' }}</template>
          </el-table-column>
        </el-table>
      </el-card>
    </template>

    <el-card v-else shadow="never" class="empty-card">
      <el-empty :description="errorText || '选好左右两侧后点「开始对比」'" />
      <div class="empty-hint">
        典型用法：把两次发布产物（<code>publish-old</code> / <code>publish-new</code>）对一遍，
        或者比对本地目录与备份目录。双击结果行可在资源管理器里定位。
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.dir-diff {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.path-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.option-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.option-label {
  flex-shrink: 0;
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.w-140 {
  width: 140px;
}

.w-220 {
  width: 220px;
}

.w-320 {
  width: 320px;
}

.hint {
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}

.summary {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 10px 16px;
  }
}

.summary-row {
  display: flex;
  align-items: center;
  gap: 20px;
  flex-wrap: wrap;
}

.summary-cell {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.summary-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.summary-value {
  font-size: 15px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.c-added {
  color: var(--el-color-success);
}

.c-removed {
  color: var(--el-color-danger);
}

.c-modified {
  color: var(--el-color-warning);
}

.summary-actions {
  display: flex;
  gap: 4px;
  margin-left: auto;
}

.truncate-alert {
  margin-top: 2px;
}

.warning-list {
  max-height: 120px;
  overflow: auto;
  font-size: 12px;
  line-height: 1.6;
}

.warning-line {
  white-space: pre-wrap;
  word-break: break-all;
}

.result-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 8px 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: 13px;
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.delta-up {
  color: var(--el-color-danger);
}

.delta-down {
  color: var(--el-color-success);
}

.delta-flat {
  color: var(--el-text-color-placeholder);
}

.reason-text {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.empty-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 8px;
    flex: 1;
    min-height: 0;
  }
}

.empty-hint {
  max-width: 620px;
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-placeholder);
  text-align: center;
}
</style>
