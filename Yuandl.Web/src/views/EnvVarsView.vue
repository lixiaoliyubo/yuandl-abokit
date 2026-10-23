<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { EnvOutcome, EnvPathVariable, EnvVariableEntry } from '@/types/host'
defineOptions({ name: "management-env-vars" });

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
 * 修改能力（v2）：用户/系统层支持右键修改/删除，PATH 条目可右键打开目录、
 * 删除；工具条提供「一键处理问题」（清理用户层 PATH 的不存在/空/重复条目）。
 * 进程层是本会话继承的快照，一律只读；系统层写入需要管理员身份，失败时
 * 宿主原样回传错误。写完自动重新收集，界面即刻反映最新状态。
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

/** 一键处理可清理的条目数（missing / empty / duplicate 三类） */
const cleanableCount = computed(
  () => pathIssues.value.filter((p) => p.issues.some((i) => i === 'missing' || i === 'empty' || i === 'duplicate')).length,
)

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

/* -------------------------------------------------------------------------- */
/* 修改 / 删除 / 一键处理                                                        */
/* -------------------------------------------------------------------------- */

/** 写入后统一收尾：重新收集 + 提示 */
async function reloadAfter(action: string): Promise<void> {
  try {
    outcome.value = await hostApi.native.envCollect()
  } catch {
    /* 重读失败不掩盖写入成功的提示 */
  }
  ElMessage.success(`${action}成功；已运行的程序不会自动更新，新开的终端/程序会拿到新值`)
}

/** 变量可写的层：用户优先于系统（进程层不可写） */
function writableScope(item: EnvVariableEntry): 'user' | 'machine' | null {
  if (item.scopes.includes('user')) return 'user'
  if (item.scopes.includes('machine')) return 'machine'
  return null
}

/** 右键菜单状态 */
const menuVisible = ref(false)
const menuX = ref(0)
const menuY = ref(0)
type MenuTarget =
  | { kind: 'var'; item: EnvVariableEntry }
  | { kind: 'path'; item: EnvPathVariable }

const menuTarget = ref<MenuTarget | null>(null)
const menuItems = computed(() => {
  const target = menuTarget.value
  if (!target) return []
  if (target.kind === 'var') {
    const scope = writableScope(target.item)
    const items: Array<{ key: string; label: string; danger?: boolean; disabled?: boolean }> = [
      { key: 'copy', label: '复制值' },
    ]
    if (scope) {
      items.push({ key: 'edit', label: `修改值（${scope === 'user' ? '用户' : '系统'}层）` })
      items.push({ key: 'delete', label: `删除变量（${scope === 'user' ? '用户' : '系统'}层）`, danger: true })
    } else {
      items.push({ key: 'edit', label: '修改值（仅存在于进程层，不可修改）', disabled: true })
    }
    return items
  }

  // PATH 条目
  const items: Array<{ key: string; label: string; danger?: boolean; disabled?: boolean }> = [
    { key: 'open', label: '打开目录' },
    { key: 'copy', label: '复制路径' },
  ]
  const userRaw = outcome.value?.pathEntries ?? []
  // 原始片段在用户层 PATH 里出现过才可删（进程层 PATH = 用户+系统合并，删系统层条目要走系统设置）
  if (target.item.raw && userRaw.includes(target.item.raw)) {
    items.push({ key: 'removePath', label: '从用户 PATH 删除该条目', danger: true })
  }
  return items
})

function openMenu(event: MouseEvent, target: MenuTarget): void {
  menuTarget.value = target
  menuX.value = event.clientX
  menuY.value = event.clientY
  menuVisible.value = true
}

function closeMenu(): void {
  menuVisible.value = false
}

/** 点击菜单外部关闭（菜单内部点击不关闭，留给 click 动作处理）；ESC 同理 */
function onGlobalPointerDown(event: PointerEvent): void {
  const target = event.target as HTMLElement | null
  if (target?.closest('.ctx-menu')) return
  closeMenu()
}
function onGlobalKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape') closeMenu()
}
onMounted(() => {
  document.addEventListener('pointerdown', onGlobalPointerDown, true)
  document.addEventListener('keydown', onGlobalKeydown)
})
onBeforeUnmount(() => {
  document.removeEventListener('pointerdown', onGlobalPointerDown, true)
  document.removeEventListener('keydown', onGlobalKeydown)
})

async function onMenuAction(key: string): Promise<void> {
  menuVisible.value = false
  const target = menuTarget.value
  if (!target) return

  if (key === 'copy') {
    const text = target.kind === 'var' ? target.item.effective : target.item.expanded
    copyValue(text, target.kind === 'var' ? '值' : '路径')
    return
  }

  if (target.kind === 'var') {
    const scope = writableScope(target.item)
    if (!scope) return
    if (key === 'edit') {
      await editVariable(target.item, scope)
    } else if (key === 'delete') {
      await deleteVariable(target.item, scope)
    }
    return
  }

  // PATH 条目动作
  if (key === 'open') {
    if (!target.item.expanded) return
    try {
      await hostApi.native.openPath(target.item.expanded)
    } catch (cause: unknown) {
      ElMessage.error(`打开失败：${toMessage(cause)}`)
    }
  } else if (key === 'removePath') {
    await removePathEntry(target.item)
  }
}

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

/** 修改变量值：弹一个简单的 prompt 式对话框 */
async function editVariable(item: EnvVariableEntry, scope: 'user' | 'machine'): Promise<void> {
  let value = ''
  try {
    const result = await ElMessageBox.prompt(`修改${scope === 'user' ? '用户' : '系统'}层变量 ${item.name}`, '修改环境变量', {
      inputValue: item.value,
      inputType: 'textarea',
      confirmButtonText: '保存',
      cancelButtonText: '取消',
    })
    value = result.value ?? ''
  } catch {
    return
  }
  try {
    await hostApi.native.envSetValue(scope, item.name, value)
    await reloadAfter('修改')
  } catch (cause: unknown) {
    ElMessage.error(`修改失败：${toMessage(cause)}`)
  }
}

async function deleteVariable(item: EnvVariableEntry, scope: 'user' | 'machine'): Promise<void> {
  try {
    await ElMessageBox.confirm(
      `确定删除${scope === 'user' ? '用户' : '系统'}层变量 ${item.name}？被依赖它的程序（如 PATH 里的 %VAR%）会失效。`,
      '删除环境变量',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }
  try {
    await hostApi.native.envDeleteValue(scope, item.name)
    await reloadAfter('删除')
  } catch (cause: unknown) {
    ElMessage.error(`删除失败：${toMessage(cause)}`)
  }
}

/** 从用户层 PATH 删除一个条目（读原始注册表值，去掉该片段后整体写回） */
async function removePathEntry(item: EnvPathVariable): Promise<void> {
  if (!item.raw) {
    ElMessage.warning('该条目不是来自用户层 PATH（可能来自系统层或进程继承），请通过系统设置修改')
    return
  }
  try {
    await ElMessageBox.confirm(
      `从用户 PATH 删除条目：${item.expanded || item.raw}`,
      '删除 PATH 条目',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }
  cleaning.value = true
  try {
    const rawPath = await hostApi.native.envGetUserPath()
    const parts = rawPath.split(';')
    const kept = parts.filter((part) => part.trim() !== item.raw.trim())
    if (kept.length === parts.length) {
      ElMessage.warning('未在用户 PATH 中找到该条目，可能已被删除或来自系统层')
      return
    }
    await hostApi.native.envSetUserPath(kept.join(';'))
    await reloadAfter('删除 PATH 条目')
  } catch (cause: unknown) {
    ElMessage.error(`删除失败：${toMessage(cause)}`)
  } finally {
    cleaning.value = false
  }
}

/** 一键处理问题：清理用户层 PATH 的不存在/空/重复条目 */
const cleaning = ref(false)
async function cleanPath(): Promise<void> {
  const issues = pathIssues.value.filter((p) => p.issues.some((i) => i === 'missing' || i === 'empty' || i === 'duplicate'))
  if (issues.length === 0) {
    ElMessage.success('PATH 没有需要处理的问题条目')
    return
  }
  try {
    await ElMessageBox.confirm(
      `将从用户 PATH 删除 ${issues.length} 个问题条目（不存在 / 空 / 重复）：\n${issues
        .slice(0, 8)
        .map((p) => p.expanded || '（空）')
        .join('\n')}${issues.length > 8 ? '\n…' : ''}`,
      '一键处理问题条目',
      { type: 'warning', confirmButtonText: '处理', cancelButtonText: '取消' },
    )
  } catch {
    return
  }
  cleaning.value = true
  try {
    const result = await hostApi.native.envCleanPath()
    await reloadAfter('清理')
    if (result.notes?.length) {
      ElMessage.info(`清理明细：${result.notes.join('；')}`)
    }
  } catch (cause: unknown) {
    ElMessage.error(`清理失败：${toMessage(cause)}`)
  } finally {
    cleaning.value = false
  }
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
        <el-button
          text
          size="small"
          type="warning"
          :loading="cleaning"
          :disabled="!cleanableCount"
          @click="cleanPath"
        >一键处理问题（{{ cleanableCount }}）</el-button>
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
          @contextmenu.prevent="openMenu($event, { kind: 'path', item })"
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
        <div
          v-for="item in variables"
          :key="item.name"
          class="var-row"
          :class="{ shadowed: shadowedSet.has(item.name) }"
          @contextmenu.prevent="openMenu($event, { kind: 'var', item })"
        >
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

    <!-- 右键菜单：变量行 / PATH 行通用 -->
    <teleport to="body">
      <div
        v-if="menuVisible"
        class="ctx-menu"
        :style="{ left: `${menuX}px`, top: `${menuY}px` }"
        @contextmenu.prevent
      >
        <button
          v-for="entry in menuItems"
          :key="entry.key"
          type="button"
          class="ctx-menu__item"
          :class="{ 'is-danger': entry.danger, 'is-disabled': entry.disabled }"
          :disabled="entry.disabled"
          @click="onMenuAction(entry.key)"
        >{{ entry.label }}</button>
      </div>
    </teleport>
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

<style lang="scss">
/* 右键菜单 teleport 到 body，scoped 选择器作用不到，这里用全局样式（yd- 前缀防冲突） */
.ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 180px;
  padding: 4px;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-light);
  background: var(--el-bg-color-overlay);
  box-shadow: var(--el-box-shadow-light);
  display: flex;
  flex-direction: column;
}

.ctx-menu__item {
  appearance: none;
  border: none;
  background: transparent;
  text-align: left;
  padding: 6px 12px;
  border-radius: 4px;
  font-size: 12.5px;
  line-height: 1.5;
  color: var(--el-text-color-primary);
  cursor: pointer;
  white-space: nowrap;

  &:hover {
    background: var(--el-fill-color);
  }

  &.is-danger {
    color: var(--el-color-danger);
  }

  &.is-disabled,
  &:disabled {
    color: var(--el-text-color-placeholder);
    cursor: not-allowed;
    background: transparent;
  }
}
</style>
