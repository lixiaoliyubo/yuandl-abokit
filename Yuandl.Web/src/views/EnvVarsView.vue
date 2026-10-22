<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { EnvOutcome, EnvPathVariable } from '@/types/host'

/**
 * 环境变量可视化
 * ----------------------------------------------------------------------------
 * 开发者最常见的三类环境问题，这个页面各给一块：
 *   1. **改了没生效** —— 三层（进程/用户/系统）分开列，生效值按 进程 > 用户 > 系统
 *      取，多层值不同的行会标出来；
 *   2. **PATH 里有死目录** —— 逐条判断是否存在、是否重复、是否含空格没加引号；
 *   3. **命令跑的不是想要的那个** —— 同名 .exe/.cmd 落在多个 PATH 目录里，
 *      按 PATH 顺序第一个才是生效的，这里直接列出来。
 *
 * 全部只读。改环境变量要广播 WM_SETTINGCHANGE 才对新进程生效，改错会让整机工具链
 * 失效，写入留给系统设置面板。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const loading = ref(false)
const outcome = ref<EnvOutcome | null>(null)

const activeTab = ref<'path' | 'vars' | 'conflicts'>('path')
const keyword = ref('')
const showShadowedOnly = ref(false)

/* -------------------------------------------------------------------------- */
/* 数据                                                                        */
/* -------------------------------------------------------------------------- */

async function load(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中运行，无法读取系统环境变量')
    return
  }
  loading.value = true
  try {
    outcome.value = await hostApi.native.envCollect()
  } catch (cause: unknown) {
    ElMessage.error(`读取环境变量失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    loading.value = false
  }
}

onMounted(load)

/* -------------------------------------------------------------------------- */
/* 派生                                                                        */
/* -------------------------------------------------------------------------- */

const shadowedSet = computed(() => new Set(outcome.value?.shadowed ?? []))

const variables = computed(() => {
  const list = outcome.value?.variables ?? []
  const trimmed = keyword.value.trim().toLowerCase()
  return list.filter((item) => {
    if (showShadowedOnly.value && !shadowedSet.value.has(item.name)) {
      return false
    }
    if (!trimmed) {
      return true
    }
    return (
      item.name.toLowerCase().includes(trimmed) ||
      item.value.toLowerCase().includes(trimmed) ||
      item.expanded.toLowerCase().includes(trimmed)
    )
  })
})

const pathIssues = computed<EnvPathVariable[]>(() => (outcome.value?.pathDetails ?? []).filter((item) => item.issues.length > 0))

const pathStats = computed(() => {
  const details = outcome.value?.pathDetails ?? []
  return {
    total: details.length,
    missing: details.filter((item) => item.issues.includes('missing')).length,
    duplicate: details.filter((item) => item.issues.includes('duplicate')).length,
    spaces: details.filter((item) => item.issues.includes('spaces')).length,
    empty: details.filter((item) => item.issues.includes('empty')).length,
    nonAscii: details.filter((item) => item.issues.includes('nonAscii')).length,
    healthy: details.filter((item) => item.issues.length === 0).length,
  }
})

function scopeLabel(scope: string): string {
  if (scope === 'process') return '进程'
  if (scope === 'user') return '用户'
  return '系统'
}

function scopeType(scope: string): 'primary' | 'warning' | 'info' {
  if (scope === 'process') return 'primary'
  if (scope === 'user') return 'warning'
  return 'info'
}

function issueLabel(issue: string): string {
  switch (issue) {
    case 'empty':
      return '空条目'
    case 'missing':
      return '目录不存在'
    case 'duplicate':
      return '重复'
    case 'spaces':
      return '含空格未加引号'
    case 'nonAscii':
      return '含非 ASCII 字符'
    case 'relative':
      return '相对路径'
    default:
      return issue
  }
}

function issueType(issue: string): 'danger' | 'warning' | 'info' {
  if (issue === 'missing' || issue === 'empty') return 'danger'
  if (issue === 'duplicate' || issue === 'spaces') return 'warning'
  return 'info'
}

function filteredPaths(): EnvPathVariable[] {
  const list = outcome.value?.pathDetails ?? []
  const trimmed = keyword.value.trim().toLowerCase()
  if (activeTab.value !== 'path' || !trimmed) {
    return list
  }
  return list.filter((item) => item.expanded.toLowerCase().includes(trimmed))
}

function copyValue(text: string, label: string): void {
  navigator.clipboard
    .writeText(text)
    .then(() => ElMessage.success(`已复制${label}`))
    .catch(() => ElMessage.error('复制失败'))
}

function copyReport(): void {
  const data = outcome.value
  if (!data) {
    return
  }
  const lines: string[] = [
    `# 环境变量体检报告  ${new Date().toLocaleString()}`,
    '',
    `变量总数：进程 ${data.processCount} / 用户 ${data.userCount} / 系统 ${data.machineCount}`,
    `PATH 条目：${pathStats.value.total}，正常 ${pathStats.value.healthy}，目录不存在 ${pathStats.value.missing}，重复 ${pathStats.value.duplicate}`,
    '',
    '## PATH 条目',
  ]
  for (const item of data.pathDetails) {
    const issues = item.issues.length ? `  [${item.issues.map(issueLabel).join(' / ')}]` : ''
    lines.push(`${String(item.index).padStart(2, ' ')}. ${item.expanded}${issues}`)
  }
  if (data.conflicts.length) {
    lines.push('', '## 同名可执行文件冲突')
    for (const conflict of data.conflicts) {
      lines.push(`${conflict.name}`)
      for (const dir of conflict.directories) {
        lines.push(`    ${dir}`)
      }
    }
  }
  const text = lines.join('\n')
  copyValue(text, '体检报告')
}
</script>

<template>
  <div class="env-vars">
    <el-card shadow="never" class="toolbar">
      <el-tabs v-model="activeTab" class="tool-tabs">
        <el-tab-pane name="path">
          <template #label>
            <span>PATH 体检</span>
            <el-badge v-if="pathIssues.length" :value="pathIssues.length" type="warning" class="tab-badge" />
          </template>
        </el-tab-pane>
        <el-tab-pane name="vars">
          <template #label>
            <span>全部变量</span>
            <el-badge v-if="outcome?.shadowed.length" :value="outcome.shadowed.length" type="primary" class="tab-badge" />
          </template>
        </el-tab-pane>
        <el-tab-pane name="conflicts">
          <template #label>
            <span>同名命令</span>
            <el-badge v-if="outcome?.conflicts.length" :value="outcome.conflicts.length" type="info" class="tab-badge" />
          </template>
        </el-tab-pane>
      </el-tabs>
      <div class="toolbar-actions">
        <el-input v-model="keyword" size="small" placeholder="过滤" clearable class="w-180" />
        <el-button text size="small" :loading="loading" @click="load">重新读取</el-button>
        <el-button text size="small" @click="copyReport">复制报告</el-button>
      </div>
    </el-card>

    <el-card v-if="outcome" shadow="never" class="summary-card">
      <div class="summary-row">
        <div class="summary-cell">
          <span class="summary-label">进程变量</span>
          <span class="summary-value">{{ outcome.processCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">用户变量</span>
          <span class="summary-value">{{ outcome.userCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">系统变量</span>
          <span class="summary-value">{{ outcome.machineCount }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">多层值不同</span>
          <span class="summary-value" :class="{ 'c-warn': outcome.shadowed.length > 0 }">{{ outcome.shadowed.length }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">PATH 条目</span>
          <span class="summary-value">{{ pathStats.total }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">有问题</span>
          <span class="summary-value" :class="{ 'c-warn': pathIssues.length > 0 }">{{ pathIssues.length }}</span>
        </div>
        <div class="summary-cell">
          <span class="summary-label">耗时</span>
          <span class="summary-value">{{ outcome.elapsedMs }}ms</span>
        </div>
      </div>
      <el-alert v-if="outcome.warnings.length" type="info" :closable="false" class="tip">
        <div v-for="(warning, index) in outcome.warnings.slice(0, 5)" :key="index" class="warning-line">{{ warning }}</div>
      </el-alert>
    </el-card>

    <!-- ───────────────────────── PATH 体检 ───────────────────────── -->
    <el-card v-if="outcome" v-show="activeTab === 'path'" shadow="never" class="list-card">
      <div class="path-table yd-zebra">
        <div class="table-head">
          <span class="col-index">#</span>
          <span class="col-path">目录</span>
          <span class="col-exe">可执行</span>
          <span class="col-issues">问题</span>
        </div>
        <div
          v-for="item in filteredPaths()"
          :key="item.index"
          class="table-row"
          :class="{ 'row-bad': item.issues.includes('missing') || item.issues.includes('empty') }"
        >
          <span class="col-index">{{ item.index }}</span>
          <span class="col-path">
            <span class="path-expanded">{{ item.expanded || '（空）' }}</span>
            <span v-if="item.raw !== item.expanded && item.raw" class="path-raw">原始：{{ item.raw }}</span>
          </span>
          <span class="col-exe">{{ item.executableCount || '—' }}</span>
          <span class="col-issues">
            <el-tag
              v-for="issue in item.issues"
              :key="issue"
              :type="issueType(issue)"
              size="small"
              effect="light"
              class="issue-tag"
            >{{ issueLabel(issue) }}</el-tag>
            <span v-if="item.issues.length === 0" class="ok-mark">正常</span>
          </span>
        </div>
      </div>
    </el-card>

    <!-- ───────────────────────── 全部变量 ───────────────────────── -->
    <el-card v-if="outcome" v-show="activeTab === 'vars'" shadow="never" class="list-card">
      <div class="list-toolbar">
        <el-checkbox v-model="showShadowedOnly" size="small">只看多层值不同的</el-checkbox>
        <span class="count-text">共 {{ variables.length }} 项</span>
      </div>
      <div class="var-list yd-zebra">
        <div v-for="item in variables" :key="item.name" class="var-row" :class="{ shadowed: shadowedSet.has(item.name) }">
          <div class="var-head">
            <span class="var-name">{{ item.name }}</span>
            <el-tag
              v-for="scope in item.scopes"
              :key="scope"
              :type="scopeType(scope)"
              size="small"
              effect="plain"
              class="scope-tag"
            >{{ scopeLabel(scope) }}</el-tag>
            <el-tag v-if="item.kind === 'ExpandString'" type="success" size="small" effect="plain" class="scope-tag">可展开</el-tag>
            <span v-if="shadowedSet.has(item.name)" class="shadow-hint">值被上层覆盖</span>
            <el-button text size="small" class="copy-btn" @click="copyValue(item.effective, ` ${item.name} 的值`)">复制</el-button>
          </div>
          <div class="var-value">{{ item.expanded || '（空）' }}</div>
          <div v-if="item.value !== item.expanded" class="var-raw">原始：{{ item.value }}</div>
        </div>
      </div>
    </el-card>

    <!-- ───────────────────────── 同名命令 ───────────────────────── -->
    <el-card v-if="outcome" v-show="activeTab === 'conflicts'" shadow="never" class="list-card">
      <el-alert type="info" :closable="false" class="conflict-tip">
        PATH 里同名命令有多份时，<b>只有排在前面的那个会生效</b>。这一页列出所有"一个名字落在多个目录"的情况，
        第一个就是实际会被执行到的。
      </el-alert>
      <div class="conflict-list yd-zebra">
        <div v-for="conflict in outcome.conflicts" :key="conflict.name" class="conflict-row">
          <span class="conflict-name">{{ conflict.name }}</span>
          <div class="conflict-dirs">
            <div v-for="(dir, index) in conflict.directories" :key="dir" class="conflict-dir" :class="{ winner: index === 0 }">
              <span class="dir-order">{{ index + 1 }}</span>
              <span class="dir-path">{{ dir }}</span>
              <span v-if="index === 0" class="dir-badge">生效</span>
            </div>
          </div>
        </div>
      </div>
      <el-empty v-if="outcome.conflicts.length === 0" description="没有同名命令冲突" :image-size="70" />
    </el-card>

    <el-card v-if="!outcome && loading" shadow="never" class="list-card">
      <el-skeleton :rows="6" animated />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.env-vars {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    align-items: center;
    padding: 4px 16px;
    width: 100%;
  }
}

.tool-tabs {
  flex: 1;

  :deep(.el-tabs__header) {
    margin: 0;
  }
}

.tab-badge {
  margin-left: 6px;

  :deep(.el-badge__content) {
    position: static;
    transform: none;
    height: 16px;
    line-height: 15px;
    padding: 0 5px;
  }
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-shrink: 0;
}

.w-180 {
  width: 180px;
}

.summary-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.summary-row {
  display: flex;
  gap: 28px;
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
  font-size: 16px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-primary);

  &.c-warn {
    color: var(--el-color-warning);
  }
}

.tip {
  margin-top: 10px;
}

.warning-line {
  font-size: 12px;
  line-height: 1.7;
}

.list-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  overflow: hidden;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 0;
    overflow: hidden;
  }
}

/* ── PATH 表 ── */
.path-table {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.table-head,
.table-row {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  padding: 7px 16px;
  font-size: 12.5px;
}

.table-head {
  position: sticky;
  top: 0;
  z-index: 1;
  font-weight: 600;
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color-light);
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.table-row {
  border-bottom: 1px solid var(--el-border-color-lighter);

  &.row-bad {
    background: var(--el-color-danger-light-9);
  }
}

.col-index {
  width: 32px;
  flex-shrink: 0;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-placeholder);
}

.col-path {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.col-exe {
  width: 56px;
  flex-shrink: 0;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.col-issues {
  width: 260px;
  flex-shrink: 0;
  display: flex;
  gap: 4px;
  flex-wrap: wrap;
}

.path-expanded {
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.path-raw {
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: 11.5px;
  color: var(--el-text-color-placeholder);
  word-break: break-all;
}

.issue-tag {
  font-size: 11px;
}

.ok-mark {
  font-size: 11.5px;
  color: var(--el-color-success);
}

/* ── 变量列表 ── */
.list-toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.count-text {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.var-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.var-row {
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);

  &.shadowed {
    border-left: 3px solid var(--el-color-primary);
  }
}

.var-head {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.var-name {
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: 12.5px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.scope-tag {
  height: 18px;
  font-size: 11px;
}

.shadow-hint {
  font-size: 11.5px;
  color: var(--el-color-primary);
}

.copy-btn {
  margin-left: auto;
  height: 20px;
  padding: 0 4px;
}

.var-value {
  margin-top: 3px;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.var-raw {
  margin-top: 2px;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: 11.5px;
  color: var(--el-text-color-placeholder);
  word-break: break-all;
}

/* ── 同名命令 ── */
.conflict-tip {
  margin: 12px 16px 0;
  font-size: 12px;
}

.conflict-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding-top: 8px;
}

.conflict-row {
  display: flex;
  gap: 16px;
  padding: 8px 16px;
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.conflict-name {
  width: 180px;
  flex-shrink: 0;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: 12.5px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.conflict-dirs {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.conflict-dir {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 12px;
  color: var(--el-text-color-secondary);

  &.winner {
    color: var(--el-color-primary);
    font-weight: 600;
  }
}

.dir-order {
  width: 16px;
  flex-shrink: 0;
  text-align: right;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-placeholder);
}

.dir-path {
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  word-break: break-all;
}

.dir-badge {
  padding: 0 5px;
  border-radius: 3px;
  font-size: 11px;
  line-height: 16px;
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}
</style>
