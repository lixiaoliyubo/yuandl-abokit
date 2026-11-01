<!--
  工具：Git 代码审查（菜单：文件工具）
  路由：/management/git-review
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、hostApi.native、@/api/bridge、@/api/messages
-->

<script setup lang="ts">
/**
 * Git 代码审查（#10 GitDiffReviewer 复刻，B4）。
 * 数据全部来自宿主（`gitReview.*` 桥接）：变更集 = git name-status/numstat 的
 * 结构化解析；diff 行由前端 `utils/gitDiff/diff.ts` 的 LCS 纯函数计算。
 *
 * 功能对齐源工具（docs/UX_FIX_AND_TOOLS_PLAN.md §2.10）：
 * 工作区未提交改动 / 文件树（树形·平铺·搜索·状态筛选）/ 行内 diff + minimap /
 * 就地编辑保存（宿主保留原编码）/ 提交历史切换 / 右键菜单（打开文件夹·忽略·删除）。
 */

import { ArrowDown, DocumentChecked, Plus, Refresh, VideoPause } from '@element-plus/icons-vue'
import { gitReview, hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable, onHostEvent } from '@/api/bridge'
import { HostMessageNames } from '@/api/messages'
import type {
  GitReviewChangeEntryDto,
  GitReviewChangeSetDto,
  GitReviewCommitDto,
  GitReviewFileContentDto,
  GitReviewRepoInfoDto,
} from '@/types/host'
import { computeLineDiff, GIT_DIFF_MAX_LINES, type GitDiffOp } from '@/utils/gitDiff/diff'
import type { CodeLanguage } from '@/utils/codeLanguages'
import CodeEditor from '@/components/CodeEditor.vue'

defineOptions({ name: 'files-git-review' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))

// 仓库
const repos = ref<GitReviewRepoInfoDto[]>([])
const activeRepo = ref('')
const booting = ref(false)

// 变更集
const changeSet = ref<GitReviewChangeSetDto | null>(null)
const headSha = ref('')
const loading = ref(false)
const allFiles = ref<string[]>([])
const showUnchanged = ref(false)
const ignoredPaths = ref<Set<string>>(new Set())

// 列表
const searchQ = ref('')
const filter = ref('all')
const viewMode = ref<'tree' | 'flat'>('tree')
const expandedDirs = ref<Set<string>>(new Set())

// 详情
const rightTab = ref<'diff' | 'edit'>('diff')
const currentPath = ref('')
const currentStatus = ref<GitReviewChangeEntryDto['status'] | 'unchanged'>('modified')
const currentData = ref<GitReviewFileContentDto | null>(null)
const editContent = ref('')
const originalContent = ref('')
const saving = ref(false)
const openTabs = ref<{ path: string; status: GitReviewChangeEntryDto['status'] | 'unchanged' }[]>([])
const isDirty = computed(() => editContent.value !== originalContent.value)

// diff / minimap
const diffHostEl = ref<HTMLElement | null>(null)
const minimapEl = ref<HTMLElement | null>(null)
const minimapViewportTop = ref(0)
const minimapViewportH = ref(30)

// 提交历史（左栏「变更 / 历史」分段切换）
const leftTab = ref<'changes' | 'history'>('changes')
const commits = ref<GitReviewCommitDto[]>([])
const commitMode = ref(false)
const currentCommit = ref<GitReviewCommitDto | null>(null)

// 事件提示
const pendingTreeChange = ref(false)
const pendingHeadChange = ref(false)

// 右键菜单
const ctxMenu = ref({ visible: false, x: 0, y: 0, path: '', isDir: false })
let unsubs: (() => void)[] = []

// ============================ 仓库 ============================

async function bootstrap(): Promise<void> {
  if (!hostAvailable.value || booting.value) return
  booting.value = true
  try {
    const data = await gitReview.bootstrap()
    repos.value = data.repos ?? []
    activeRepo.value = data.activeRepo ?? ''
    if (activeRepo.value) await loadChanges()
  } catch (e) {
    ElMessage.error(t('pages.gitReview.repoFailed', { msg: formatHostError(e) }))
  } finally {
    booting.value = false
  }
}

/** 切换仓库：持久化活动仓库并重拉变更集。 */
async function onRepoChange(): Promise<void> {
  if (!activeRepo.value) return
  try {
    await gitReview.selectRepo(activeRepo.value)
  } catch (e) {
    ElMessage.error(t('pages.gitReview.repoFailed', { msg: formatHostError(e) }))
    return
  }
  resetDetail()
  commitMode.value = false
  currentCommit.value = null
  commits.value = []
  expandedDirs.value = new Set()
  leftTab.value = 'changes'
  await loadChanges()
}

/** 弹出系统目录选择器，登记并打开新仓库。 */
async function onAddRepo(): Promise<void> {
  try {
    const pick = await hostApi.file.pickFolder({ title: t('pages.gitReview.addRepoTitle') })
    if (pick.canceled || !pick.path) return
    await gitReview.addRepo(pick.path)
    const data = await gitReview.bootstrap()
    repos.value = data.repos ?? []
    activeRepo.value = data.activeRepo ?? ''
    resetDetail()
    await loadChanges()
  } catch (e) {
    ElMessage.error(t('pages.gitReview.repoFailed', { msg: formatHostError(e) }))
  }
}

/** 从登记列表移除仓库（宿主不删文件）。 */
async function onRemoveRepo(repo: GitReviewRepoInfoDto | undefined): Promise<void> {
  if (!repo) return
  try {
    await ElMessageBox.confirm(
      t('pages.gitReview.removeRepoConfirm', { name: repo.name }),
      t('pages.gitReview.removeRepo'),
      { type: 'warning' },
    )
  } catch {
    return
  }
  try {
    await gitReview.removeRepo(repo.path)
    repos.value = repos.value.filter((r) => r.path !== repo.path)
    if (activeRepo.value === repo.path) {
      activeRepo.value = ''
      changeSet.value = null
      resetDetail()
    }
  } catch (e) {
    ElMessage.error(t('pages.gitReview.repoFailed', { msg: formatHostError(e) }))
  }
}

/** 顶栏「管理」下拉命令分发：添加 / 移除当前仓库。 */
function onRepoCommand(cmd: string): void {
  if (cmd === 'add') void onAddRepo()
  else if (cmd === 'remove') void onRemoveRepo(repos.value.find((r) => r.path === activeRepo.value))
}

// ============================ 变更集 ============================

async function loadChanges(): Promise<void> {
  if (!activeRepo.value) return
  loading.value = true
  try {
    const data = await gitReview.listChanges()
    changeSet.value = data.changeSet
    headSha.value = data.headSha
    commitMode.value = false
    currentCommit.value = null
    pendingTreeChange.value = false
    // 首次自动展开顶层目录
    if (expandedDirs.value.size === 0) {
      const topDirs = new Set<string>()
      for (const e of data.changeSet.entries) {
        const i = e.path.indexOf('/')
        if (i > 0) topDirs.add(e.path.slice(0, i))
      }
      if (topDirs.size > 0) expandedDirs.value = topDirs
    }
  } catch (e) {
    ElMessage.error(t('pages.gitReview.loadFailed', { msg: formatHostError(e) }))
  } finally {
    loading.value = false
  }
}

/** 查看某提交 → 工作区的变更集（提交历史模式）。 */
async function onCommitClick(c: GitReviewCommitDto): Promise<void> {
  loading.value = true
  try {
    const data = await gitReview.getCommitDiff(c.sha)
    changeSet.value = data.changeSet
    commitMode.value = true
    currentCommit.value = c
    currentPath.value = ''
    currentData.value = null
    editContent.value = ''
    originalContent.value = ''
    rightTab.value = 'diff'
    leftTab.value = 'changes'
  } catch (e) {
    ElMessage.error(t('pages.gitReview.loadFailed', { msg: formatHostError(e) }))
  } finally {
    loading.value = false
  }
}

/** 退出提交历史模式，回到工作区 vs HEAD。 */
async function backToWorktree(): Promise<void> {
  await loadChanges()
  resetDetail()
}

/** 清空右侧详情与打开的文件 tabs。 */
function resetDetail(): void {
  currentPath.value = ''
  currentData.value = null
  editContent.value = ''
  originalContent.value = ''
  openTabs.value = []
  rightTab.value = 'diff'
}

// ============================ 列表 ============================

interface TreeRow {
  /** 行主键：文件行用相对路径，目录行带 `dir:` 前缀，避免与同名文件冲突 */
  key: string
  /** 相对仓库根的路径（`/` 分隔） */
  path: string
  /** 树节点显示名（路径最后一段） */
  name: string
  /** 缩进层级（0 为仓库根下的第一层） */
  depth: number
  /** 是否为目录行（目录行不计入 diff，只承载聚合统计） */
  isDir: boolean
  /** 变更类型；目录行固定标 `modified` 以便统一渲染，`unchanged` 表示未改动的文件 */
  status: GitReviewChangeEntryDto['status'] | 'unchanged'
  /** 新增行数（目录行为 0） */
  insertions: number
  /** 删除行数（目录行为 0） */
  deletions: number
  /** 目录内的文件总数（仅目录行有意义） */
  dirCount: number
  /** 目录内是否含修改/删除/重命名（决定目录行是否标红点） */
  hasModify: boolean
  /** 目录内是否含新增文件（决定目录行是否标绿点） */
  hasAdd: boolean
}

const visibleEntries = computed<GitReviewChangeEntryDto[]>(() => {
  if (!changeSet.value) return []
  let entries: (GitReviewChangeEntryDto & { status: GitReviewChangeEntryDto['status'] | 'unchanged' })[] = [
    ...changeSet.value.entries,
  ]
  if (showUnchanged.value && allFiles.value.length > 0) {
    const changed = new Set(changeSet.value.entries.map((e) => e.path))
    const unchanged = allFiles.value
      .filter((p) => !changed.has(p))
      .map((p) => ({
        path: p,
        oldPath: null,
        status: 'unchanged' as const,
        score: null,
        insertions: 0,
        deletions: 0,
        binary: false,
      }))
    entries = [...entries, ...unchanged]
  }
  const q = searchQ.value.toLowerCase()
  return entries.filter((e) => {
    if (filter.value !== 'all' && e.status !== filter.value) return false
    if (q && !e.path.toLowerCase().includes(q)) return false
    if (ignoredPaths.value.size > 0) {
      for (const ig of ignoredPaths.value) {
        if (e.path === ig || e.path.startsWith(ig + '/')) return false
      }
    }
    return true
  })
})

const treeRows = computed<TreeRow[]>(() => {
  const entries = visibleEntries.value
  if (entries.length === 0) return []
  if (viewMode.value === 'flat') {
    return [...entries]
      .sort((a, b) => a.path.localeCompare(b.path))
      .map((e) => ({
        key: e.path,
        path: e.path,
        name: e.path.split('/').pop() ?? e.path,
        depth: 0,
        isDir: false,
        status: e.status,
        insertions: e.insertions,
        deletions: e.deletions,
        dirCount: 0,
        hasModify: false,
        hasAdd: false,
      }))
  }
  interface Node {
    /** 目录名（最后一段；根节点为空串） */
    name: string
    /** 相对仓库根的完整路径（根节点为空串） */
    path: string
    /** 子目录表，键为目录名 */
    children: Map<string, Node>
    /** 直接挂在本目录下的变更条目（子目录里的不在其中） */
    entries: GitReviewChangeEntryDto[]
  }
  const root: Node = { name: '', path: '', children: new Map(), entries: [] }
  for (const e of entries) {
    const parts = e.path.split('/')
    let node = root
    let acc = ''
    for (let i = 0; i < parts.length - 1; i++) {
      const seg = parts[i]
      acc = acc ? acc + '/' + seg : seg
      if (!node.children.has(seg)) node.children.set(seg, { name: seg, path: acc, children: new Map(), entries: [] })
      node = node.children.get(seg)!
    }
    node.entries.push(e)
  }
  const result: TreeRow[] = []
  /** 递归聚合目录节点的文件数与红/绿标记。 */
  function aggregate(node: Node): { files: number; hasModify: boolean; hasAdd: boolean } {
    let files = node.entries.length
    let hasModify = false
    let hasAdd = false
    for (const e of node.entries) {
      if (e.status === 'modified' || e.status === 'deleted' || e.status === 'renamed') hasModify = true
      if (e.status === 'added') hasAdd = true
    }
    for (const child of node.children.values()) {
      const a = aggregate(child)
      files += a.files
      if (a.hasModify) hasModify = true
      if (a.hasAdd) hasAdd = true
    }
    return { files, hasModify, hasAdd }
  }
  /** 按展开状态把目录树拍平成行（含目录聚合信息）。 */
  function walk(node: Node, depth: number): void {
    const dirs = [...node.children.entries()].sort((a, b) => a[0].localeCompare(b[0]))
    for (const [name, child] of dirs) {
      const agg = aggregate(child)
      result.push({
        key: 'dir:' + child.path,
        path: child.path,
        name,
        depth,
        isDir: true,
        status: 'modified',
        insertions: 0,
        deletions: 0,
        dirCount: agg.files,
        hasModify: agg.hasModify,
        hasAdd: agg.hasAdd,
      })
      if (expandedDirs.value.has(child.path)) walk(child, depth + 1)
    }
    for (const f of [...node.entries].sort((a, b) => a.path.localeCompare(b.path))) {
      result.push({
        key: 'file:' + f.path,
        path: f.path,
        name: f.path.split('/').pop() ?? f.path,
        depth: depth + 1,
        isDir: false,
        status: f.status,
        insertions: f.insertions,
        deletions: f.deletions,
        dirCount: 0,
        hasModify: false,
        hasAdd: false,
      })
    }
  }
  walk(root, 0)
  return result
})

const statsText = computed(() => {
  if (!changeSet.value) return ''
  const adds = showUnchanged.value
    ? changeSet.value.totalInsertions
    : visibleEntries.value.reduce((sum, e) => sum + e.insertions, 0)
  const dels = showUnchanged.value
    ? changeSet.value.totalDeletions
    : visibleEntries.value.reduce((sum, e) => sum + e.deletions, 0)
  return t('pages.gitReview.stats', { count: visibleEntries.value.length, adds, dels })
})

/** 展开/收起目录节点。 */
function toggleDir(row: TreeRow): void {
  const next = new Set(expandedDirs.value)
  if (next.has(row.path)) next.delete(row.path)
  else next.add(row.path)
  expandedDirs.value = next
}

/** 状态标识 → 词条键（pages.gitReview.statusXxx）。 */
function statusKey(status: string): string {
  return `pages.gitReview.status${status.charAt(0).toUpperCase()}${status.slice(1)}`
}

/** 状态标识 → el-tag 语义色。 */
function statusTagType(status: string): 'success' | 'warning' | 'danger' | 'info' {
  if (status === 'added') return 'success'
  if (status === 'deleted' || status === 'broken') return 'danger'
  if (status === 'modified' || status === 'renamed' || status === 'copied' || status === 'typechanged') return 'warning'
  return 'info'
}

// ============================ 文件详情 ============================

async function openFile(path: string, status: GitReviewChangeEntryDto['status'] | 'unchanged'): Promise<void> {
  currentPath.value = path
  currentStatus.value = status
  rightTab.value = 'diff'
  if (!openTabs.value.some((tab) => tab.path === path)) {
    openTabs.value = [...openTabs.value, { path, status }]
  }
  try {
    const data = await gitReview.getFileContent(path)
    currentData.value = data
    editContent.value = data.newText ?? ''
    originalContent.value = editContent.value
    await nextTick()
    updateMinimapPosition()
  } catch (e) {
    ElMessage.error(formatHostError(e))
  }
}

/** 切换到已打开的文件 tab。 */
function switchTab(tab: { path: string; status: GitReviewChangeEntryDto['status'] | 'unchanged' }): void {
  if (currentPath.value === tab.path) return
  void openFile(tab.path, tab.status)
}

/** 关闭文件 tab；若为当前文件则一并清详情。 */
function closeTab(tab: { path: string }): void {
  openTabs.value = openTabs.value.filter((item) => item.path !== tab.path)
  if (currentPath.value === tab.path) {
    currentPath.value = ''
    currentData.value = null
    editContent.value = ''
    originalContent.value = ''
  }
}

/** 保存编辑内容（宿主保留原编码写回），成功后刷新变更集。 */
async function saveFile(): Promise<void> {
  if (!currentPath.value || !isDirty.value || saving.value) return
  saving.value = true
  try {
    const res = await gitReview.saveFile(currentPath.value, editContent.value)
    originalContent.value = editContent.value
    ElMessage.success(t('pages.gitReview.saved', { encoding: res.encoding }))
    void loadChanges()
  } catch (e) {
    ElMessage.error(t('pages.gitReview.saveFailed', { msg: formatHostError(e) }))
  } finally {
    saving.value = false
  }
}

/** 放弃编辑，还原为加载时的内容。 */
function cancelEdit(): void {
  editContent.value = originalContent.value
}

const editorLanguage = computed<CodeLanguage | null>(() => {
  const lang = currentData.value?.language ?? ''
  const known = ['javascript', 'typescript', 'css', 'xml', 'sql', 'json', 'yaml', 'csharp', 'java', 'cpp', 'go', 'php']
  return (known as string[]).includes(lang) ? (lang as CodeLanguage) : null
})

// ============================ diff / minimap ============================

const diffOps = computed<GitDiffOp[] | null>(() => {
  const d = currentData.value
  if (!d || d.binary) return null
  const oldLines = (d.oldText ?? '').replace(/\r\n/g, '\n').split('\n').length
  const newLines = (d.newText ?? '').replace(/\r\n/g, '\n').split('\n').length
  if (oldLines > GIT_DIFF_MAX_LINES || newLines > GIT_DIFF_MAX_LINES) return null
  return computeLineDiff(d.oldText ?? '', d.newText ?? '')
})

const diffTooLarge = computed(() => {
  const d = currentData.value
  if (!d || d.binary) return false
  const oldLines = (d.oldText ?? '').replace(/\r\n/g, '\n').split('\n').length
  const newLines = (d.newText ?? '').replace(/\r\n/g, '\n').split('\n').length
  return oldLines > GIT_DIFF_MAX_LINES || newLines > GIT_DIFF_MAX_LINES
})

interface DiffRow {
  /** 行类型：`ctx` 上下文 / `del` 仅旧文件有 / `add` 仅新文件有 */
  kind: 'ctx' | 'del' | 'add'
  /** 旧文件行号（`add` 行为 null） */
  oldNo: number | null
  /** 新文件行号（`del` 行为 null） */
  newNo: number | null
  /** 行内容（不含行尾换行符） */
  text: string
  /** 行首标记：`+` / `-` / 空格，用于渲染与复制 */
  prefix: string
}

const diffRows = computed<DiffRow[]>(() => {
  const ops = diffOps.value
  if (!ops) return []
  const rows: DiffRow[] = []
  let oldNo = 1
  let newNo = 1
  for (const op of ops) {
    if (op.t === 'ctx') {
      rows.push({ kind: 'ctx', oldNo: oldNo++, newNo: newNo++, text: op.o ?? '', prefix: ' ' })
    } else if (op.t === 'del') {
      rows.push({ kind: 'del', oldNo: oldNo++, newNo: null, text: op.o ?? '', prefix: '-' })
    } else {
      rows.push({ kind: 'add', oldNo: null, newNo: newNo++, text: op.n ?? '', prefix: '+' })
    }
  }
  return rows
})

/** 按 diff 区滚动比例同步 minimap 视口位置（与 onMinimapClick 同一坐标系：行区比例）。 */
function updateMinimapPosition(): void {
  const host = diffHostEl.value
  const mm = minimapEl.value
  if (!host || !mm) return
  const max = host.scrollHeight - host.clientHeight
  const ratio = max > 0 ? host.scrollTop / max : 0
  const contentH = Math.max(1, mm.clientHeight - 8)
  // 视口高度 = 可见行数占比 × 行区高；top = 上内边距 4px + 滚动比例 × (行区高 - 视口高)
  const vh = (host.clientHeight / host.scrollHeight) * contentH
  minimapViewportTop.value = 4 + Math.max(0, Math.min(contentH - vh, ratio * (contentH - vh)))
  minimapViewportH.value = Math.max(8, vh)
}

/** diff 区滚动事件：联动 minimap。 */
function onDiffScroll(): void {
  updateMinimapPosition()
}

/** 点击 minimap：把点击位置换算为 diff 区滚动位置（行高恒为 容器高/行数，比例精确）。 */
function onMinimapClick(e: MouseEvent): void {
  const mm = minimapEl.value
  const host = diffHostEl.value
  if (!mm || !host) return
  const rect = mm.getBoundingClientRect()
  // inner 有 4px 上下内边距，点击坐标要先扣掉才落到「行区」上
  const contentH = Math.max(1, rect.height - 8)
  const clickY = e.clientY - rect.top - 4
  const ratio = Math.max(0, Math.min(1, clickY / contentH))
  const max = host.scrollHeight - host.clientHeight
  host.scrollTop = ratio * max
}

/**
 * minimap 的行清单（桶聚合后）。
 *
 * 🔴 为什么要聚合：行高恒为「容器高 / 行数」，行数超过像素后浏览器按设备像素
 * 取整渲染，比例必然失真（点击定位与标注对不上就是这个原因）。
 * 行数超过可用像素时按 ceil(rows/px) 聚桶 —— 桶数 ≤ 像素数，每行 ≥1px，
 * 渲染与换算都精确。桶的颜色：含新增用绿、否则含删除用红、其余灰。
 */
/** 每行高度的 CSS 值：行高 = 行区高 / 行数（含桶聚合后的行数），渲染与点击同比例。 */
const minimapLineH = computed(() => `calc(100% / ${Math.max(minimapRows.value.length, 1)})`)

const minimapRows = computed<{ kind: 'ctx' | 'del' | 'add' }[]>(() => {
  const ops = diffOps.value
  if (!ops) return []
  const MM_MAX_ROWS = 700
  if (ops.length <= MM_MAX_ROWS) {
    return ops.map((op) => ({
      kind: op.t === 'add' ? 'add' : op.t === 'del' ? 'del' : 'ctx',
    }))
  }
  const bucketSize = Math.ceil(ops.length / MM_MAX_ROWS)
  const rows: { kind: 'ctx' | 'del' | 'add' }[] = []
  for (let i = 0; i < ops.length; i += bucketSize) {
    let kind: 'ctx' | 'del' | 'add' = 'ctx'
    for (let j = i; j < Math.min(i + bucketSize, ops.length); j++) {
      if (ops[j].t === 'add') { kind = 'add'; break }
      if (ops[j].t === 'del') kind = 'del'
    }
    rows.push({ kind })
  }
  return rows
})

const formattedSize = computed(() => {
  const size = currentData.value?.size ?? 0
  if (size < 1024) return `${size} B`
  if (size < 1024 * 1024) return `${(size / 1024).toFixed(1)} KB`
  return `${(size / 1024 / 1024).toFixed(1)} MB`
})

const formattedModified = computed(() => {
  const iso = currentData.value?.modifiedUtc
  if (!iso) return ''
  const d = new Date(iso)
  if (Number.isNaN(d.getTime())) return ''
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`
})

// ============================ 右键菜单 ============================

/** 打开文件右键菜单（记录落点与目标路径）。 */
function openCtxMenu(e: MouseEvent, row: TreeRow): void {
  ctxMenu.value = { visible: true, x: e.clientX, y: e.clientY, path: row.path, isDir: row.isDir }
}

/** 关闭右键菜单。 */
function closeCtxMenu(): void {
  ctxMenu.value = { ...ctxMenu.value, visible: false }
}

/** 右键菜单：在资源管理器中定位该文件。 */
async function ctxReveal(): Promise<void> {
  closeCtxMenu()
  try {
    await hostApi.native.revealInExplorer(ctxMenu.value.path)
  } catch (e) {
    ElMessage.error(formatHostError(e))
  }
}

/** 右键菜单：忽略/取消忽略该文件（按仓库持久化）。 */
function ctxToggleIgnore(): void {
  const path = ctxMenu.value.path
  const next = new Set(ignoredPaths.value)
  if (next.has(path)) next.delete(path)
  else next.add(path)
  ignoredPaths.value = next
  persistIgnores()
  closeCtxMenu()
}

/** 右键菜单：删除文件（二次确认，宿主递归删除）。 */
async function ctxDelete(): Promise<void> {
  const path = ctxMenu.value.path
  closeCtxMenu()
  try {
    await ElMessageBox.confirm(t('pages.gitReview.deleteConfirm', { path }), t('pages.gitReview.ctxDelete'), {
      type: 'warning',
      confirmButtonText: t('pages.gitReview.ctxDelete'),
    })
  } catch {
    return
  }
  try {
    await gitReview.deleteFile(path)
    ElMessage.success(t('pages.gitReview.deleted'))
    openTabs.value = openTabs.value.filter((tab) => tab.path !== path)
    if (currentPath.value === path) resetDetail()
    void loadChanges()
  } catch (e) {
    ElMessage.error(t('pages.gitReview.deleteFailed', { msg: formatHostError(e) }))
  }
}

// 忽略列表持久化（按仓库隔离）

const IGNORE_KEY = 'yd.gitreview.ignored.v1'

/** 从 localStorage 读取当前仓库的忽略清单。 */
function loadIgnores(): void {
  try {
    const raw = localStorage.getItem(IGNORE_KEY)
    if (!raw) return
    const map = JSON.parse(raw) as Record<string, string[]>
    const list = activeRepo.value ? (map[activeRepo.value] ?? []) : []
    ignoredPaths.value = new Set(list)
  } catch {
    ignoredPaths.value = new Set()
  }
}

/** 把当前仓库的忽略清单写入 localStorage。 */
function persistIgnores(): void {
  try {
    const raw = localStorage.getItem(IGNORE_KEY)
    const map = raw ? (JSON.parse(raw) as Record<string, string[]>) : {}
    if (activeRepo.value) map[activeRepo.value] = [...ignoredPaths.value]
    localStorage.setItem(IGNORE_KEY, JSON.stringify(map))
  } catch {
    // 持久化失败不影响使用
  }
}

// ============================ 提交历史 ============================

/** 首次切到「历史」段时拉取提交列表（懒加载一次）。 */
async function ensureCommits(): Promise<void> {
  if (commits.value.length > 0) return
  try {
    const data = await gitReview.listCommits()
    commits.value = data.commits ?? []
  } catch (e) {
    ElMessage.error(formatHostError(e))
  }
}

watch(leftTab, (tab) => {
  if (tab === 'history') void ensureCommits()
})

/** ISO 日期 → yyyy-MM-dd HH:mm 展示。 */
function formatDate(iso: string): string {
  try {
    const d = new Date(iso)
    const pad = (n: number) => String(n).padStart(2, '0')
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`
  } catch {
    return iso
  }
}

// ============================ 事件 / 快捷键 ============================

/** 宿主回推工作区变化：提示条 + 静默刷新变更集。 */
async function onTreeChanged(): Promise<void> {
  pendingTreeChange.value = true
  // 已有变更集时自动静默刷新（保留选中文件）
  if (changeSet.value && !loading.value) void loadChanges()
}

/** 宿主回推 HEAD 变化：显示提示条。 */
async function onHeadChanged(): Promise<void> {
  pendingHeadChange.value = true
}

/** 页面级快捷键：Ctrl+R 刷新、Ctrl+S 保存。 */
function onKeydown(e: KeyboardEvent): void {
  const target = e.target as HTMLElement
  const inInput = target?.tagName === 'INPUT' || target?.tagName === 'TEXTAREA' || target?.closest('.cm-editor')
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'r') {
    e.preventDefault()
    void loadChanges()
  }
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && !inInput) {
    e.preventDefault()
    void saveFile()
  }
}

onMounted(() => {
  void bootstrap()
  loadIgnores()
  window.addEventListener('keydown', onKeydown)
  unsubs = [
    onHostEvent<{ repoRoot: string; count: number }>(HostMessageNames.GitReviewTreeChanged, (payload) => {
      if (!activeRepo.value || payload.repoRoot === activeRepo.value) void onTreeChanged()
    }),
    onHostEvent<{ repoRoot: string; headSha: string }>(HostMessageNames.GitReviewHeadChanged, (payload) => {
      if (!activeRepo.value || payload.repoRoot === activeRepo.value) void onHeadChanged()
    }),
  ]
})

onActivated(() => {
  loadIgnores()
  // keep-alive 恢复时若从未加载过则补一次引导（首帧落在其它页时）
  if (!changeSet.value && activeRepo.value) void loadChanges()
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
  for (const unsub of unsubs) unsub()
  unsubs = []
})

watch(showUnchanged, async (show) => {
  if (show && allFiles.value.length === 0) {
    try {
      const data = await gitReview.listAllFiles()
      allFiles.value = data.files ?? []
    } catch (e) {
      ElMessage.error(formatHostError(e))
      showUnchanged.value = false
    }
  }
})

watch(viewMode, () => {
  // 树形/平铺切换无需额外处理（computed 即可）
})
</script>

<template>
  <div class="git-review" @click="closeCtxMenu">
    <template v-if="hostAvailable">
      <!-- 顶栏：左 = 仓库簇（选择 + 管理），右 = 模式徽标 + 统计 + 刷新 -->
      <header class="topbar">
        <div class="topbar__cluster">
          <el-select
            v-model="activeRepo"
            class="topbar__repo"
            filterable
            :placeholder="t('pages.gitReview.noRepo')"
            @change="onRepoChange"
          >
            <el-option v-for="r in repos" :key="r.path" :value="r.path" :label="r.name" />
          </el-select>
          <el-dropdown trigger="click" @command="onRepoCommand">
            <el-button>
              {{ t('pages.gitReview.repoManage') }}
              <el-icon class="topbar__caret"><arrow-down /></el-icon>
            </el-button>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item command="add">{{ t('pages.gitReview.addRepo') }}</el-dropdown-item>
                <el-dropdown-item command="remove" divided :disabled="!activeRepo">
                  {{ t('pages.gitReview.removeRepo') }}
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </div>
        <div class="topbar__spacer" />
        <div v-if="statsText" class="topbar__mode">
          <span class="topbar__dot" :class="commitMode ? 'is-commit' : 'is-worktree'" />
          <span class="topbar__mode-text" :title="commitMode ? t('pages.gitReview.commitModeHint', { short: currentCommit?.short }) : t('pages.gitReview.worktreeModeHint')">
            {{ commitMode ? t('pages.gitReview.commitModeHint', { short: currentCommit?.short }) : t('pages.gitReview.worktreeModeHint') }}
          </span>
          <el-divider direction="vertical" />
          <span class="topbar__stats">{{ statsText }}</span>
        </div>
        <el-tooltip :content="t('pages.gitReview.refresh')" placement="bottom">
          <el-button class="topbar__refresh" circle :loading="loading" @click="loadChanges">
            <el-icon><refresh /></el-icon>
          </el-button>
        </el-tooltip>
      </header>

      <!-- 事件提示条（轻量，桌面软件风格） -->
      <div v-if="pendingHeadChange" class="hintbar hintbar--warn">
        <span class="hintbar__text">{{ t('pages.gitReview.headChangedHint') }}</span>
        <span class="hintbar__close" @click="pendingHeadChange = false">×</span>
      </div>
      <div v-else-if="pendingTreeChange" class="hintbar hintbar--info">
        <span class="hintbar__text">{{ t('pages.gitReview.treeChangedHint') }}</span>
        <span class="hintbar__close" @click="pendingTreeChange = false">×</span>
      </div>

      <!-- 空态 -->
      <div v-if="!activeRepo" class="git-review__empty">
        <el-empty :description="t('pages.gitReview.noRepo')">
          <el-button type="primary" :icon="Plus" @click="onAddRepo">{{ t('pages.gitReview.addRepo') }}</el-button>
        </el-empty>
      </div>

      <!-- 主体 -->
      <div v-else class="main">
        <!-- 左栏：变更 / 历史（分段切换，类似 Git 桌面客户端的 SCM 侧栏） -->
        <aside class="side">
          <div class="seg side__seg">
            <button class="seg__btn" :class="{ 'is-active': leftTab === 'changes' }" @click="leftTab = 'changes'">
              {{ t('pages.gitReview.sectionChanges') }}
            </button>
            <button class="seg__btn" :class="{ 'is-active': leftTab === 'history' }" @click="leftTab = 'history'">
              {{ t('pages.gitReview.sectionHistory') }}
            </button>
          </div>

          <!-- 提交模式条：正在查看某提交，可返回工作区 -->
          <div v-if="commitMode" class="side__modebar">
            <span class="side__modebar-text" :title="t('pages.gitReview.commitModeHint', { short: currentCommit?.short })">
              {{ t('pages.gitReview.commitModeHint', { short: currentCommit?.short }) }}
            </span>
            <el-button link type="primary" size="small" @click="backToWorktree">
              {{ t('pages.gitReview.backToWorktree') }}
            </el-button>
          </div>

          <template v-if="leftTab === 'changes'">
            <el-input
              v-model="searchQ"
              class="side__search"
              clearable
              :placeholder="t('pages.gitReview.searchPlaceholder')"
              prefix-icon="Search"
            />
            <div class="side__filters">
              <el-radio-group v-model="filter">
                <el-radio-button value="all">{{ t('pages.gitReview.filterAll') }}</el-radio-button>
                <el-radio-button value="added">{{ t('pages.gitReview.filterAdded') }}</el-radio-button>
                <el-radio-button value="modified">{{ t('pages.gitReview.filterModified') }}</el-radio-button>
                <el-radio-button value="deleted">{{ t('pages.gitReview.filterDeleted') }}</el-radio-button>
                <el-radio-button value="renamed">{{ t('pages.gitReview.filterRenamed') }}</el-radio-button>
              </el-radio-group>
            </div>
            <div class="side__tools-row">
              <el-radio-group v-model="viewMode">
                <el-radio-button value="tree">{{ t('pages.gitReview.viewTree') }}</el-radio-button>
                <el-radio-button value="flat">{{ t('pages.gitReview.viewFlat') }}</el-radio-button>
              </el-radio-group>
              <el-checkbox v-model="showUnchanged">{{ t('pages.gitReview.showUnchanged') }}</el-checkbox>
            </div>
            <div class="side__tree">
              <div
                v-for="row in treeRows"
                :key="row.key"
                class="tree-row"
                :class="{ 'is-active': !row.isDir && currentPath === row.path }"
                :style="{ paddingLeft: row.depth * 14 + 8 + 'px' }"
                @click="row.isDir ? toggleDir(row) : openFile(row.path, row.status)"
                @contextmenu.prevent="openCtxMenu($event, row)"
              >
                <span v-if="row.isDir" class="tree-row__arrow" :class="{ 'is-open': expandedDirs.has(row.path) }">▸</span>
                <span v-else class="tree-row__arrow tree-row__arrow--leaf" />
                <span class="tree-row__name" :class="`tree-row__name--${row.isDir ? (row.hasModify ? 'modify' : row.hasAdd ? 'add' : 'dir') : row.status}`">
                  {{ row.name }}
                </span>
                <span v-if="row.isDir" class="tree-row__count">{{ row.dirCount }}</span>
                <template v-else-if="row.status !== 'unchanged'">
                  <span v-if="row.insertions > 0" class="tree-row__adds">+{{ row.insertions }}</span>
                  <span v-if="row.deletions > 0" class="tree-row__dels">-{{ row.deletions }}</span>
                </template>
              </div>
              <div v-if="treeRows.length === 0" class="side__empty">{{ t('pages.gitReview.emptyDiff') }}</div>
            </div>
          </template>

          <template v-else>
            <div class="side__timeline">
              <div
                v-for="c in commits"
                :key="c.sha"
                class="commit"
                :class="{ 'is-active': currentCommit?.sha === c.sha }"
                @click="onCommitClick(c)"
              >
                <span class="commit__dot" />
                <div class="commit__body">
                  <div class="commit__line1">
                    <span class="commit__sha">{{ c.short }}</span>
                    <span class="commit__date">{{ formatDate(c.dateIso) }}</span>
                  </div>
                  <div class="commit__msg" :title="c.message">{{ c.message }}</div>
                  <div class="commit__author">{{ c.author }}</div>
                </div>
              </div>
              <div v-if="commits.length === 0" class="side__empty">{{ t('pages.gitReview.commitPanelEmpty') }}</div>
            </div>
          </template>
        </aside>

        <!-- 右栏：文件 tabs（编辑器位）→ 文件头 → diff / 编辑 -->
        <section class="detail">
          <div v-if="openTabs.length > 0 && currentPath" class="filetabs">
            <div
              v-for="tab in openTabs"
              :key="tab.path"
              class="filetabs__item"
              :class="{ 'is-active': tab.path === currentPath }"
              :title="tab.path"
              @click="switchTab(tab)"
            >
              <span class="filetabs__name">{{ tab.path.split('/').pop() }}</span>
              <span class="filetabs__close" @click.stop="closeTab(tab)">×</span>
            </div>
          </div>

          <template v-if="currentPath && currentData">
            <div class="detail__head">
              <span class="detail__path" :title="currentPath">{{ currentPath }}</span>
              <el-tag size="small" :type="statusTagType(currentStatus)">{{ t(statusKey(currentStatus)) }}</el-tag>
              <span v-if="currentStatus !== 'unchanged' && currentStatus !== 'added'" class="detail__pm detail__pm--add">
                +{{ diffRows.filter((r) => r.kind === 'add').length }}
              </span>
              <span v-if="currentStatus !== 'unchanged' && currentStatus !== 'deleted'" class="detail__pm detail__pm--del">
                -{{ diffRows.filter((r) => r.kind === 'del').length }}
              </span>
              <div class="detail__spacer" />
              <div class="seg">
                <button class="seg__btn" :class="{ 'is-active': rightTab === 'diff' }" @click="rightTab = 'diff'">
                  {{ t('pages.gitReview.tabDiff') }}
                </button>
                <button class="seg__btn" :class="{ 'is-active': rightTab === 'edit' }" :disabled="currentData.binary" @click="rightTab = 'edit'">
                  {{ t('pages.gitReview.tabEdit') }}
                </button>
              </div>
              <el-button size="small" type="primary" :disabled="!isDirty" :loading="saving" :icon="DocumentChecked" @click="saveFile">
                {{ t('pages.gitReview.save') }}
              </el-button>
              <el-button v-if="isDirty" size="small" :icon="VideoPause" @click="cancelEdit">{{ t('pages.gitReview.cancelEdit') }}</el-button>
            </div>
            <div class="detail__sub">
              <span>{{ t('pages.gitReview.encodingLabel') }}: {{ currentData.encoding }}</span>
              <span>{{ t('pages.gitReview.sizeLabel') }}: {{ formattedSize }}</span>
              <span v-if="formattedModified">{{ t('pages.gitReview.modifiedLabel') }}: {{ formattedModified }}</span>
            </div>

            <!-- diff 视图 -->
            <div v-show="rightTab === 'diff'" class="diff-area">
              <div ref="diffHostEl" class="diff-host" @scroll="onDiffScroll">
                <div v-if="currentData.binary" class="diff-placeholder">{{ t('pages.gitReview.binaryFile') }}</div>
                <div v-else-if="diffTooLarge" class="diff-placeholder">
                  {{ t('pages.gitReview.tooLarge', { max: GIT_DIFF_MAX_LINES }) }}
                </div>
                <table v-else class="diff-table">
                  <tbody>
                    <tr v-for="(row, idx) in diffRows" :key="idx" :class="`diff-table__${row.kind}`">
                      <td class="diff-table__ln">{{ row.oldNo ?? '' }}</td>
                      <td class="diff-table__ln">{{ row.newNo ?? '' }}</td>
                      <td class="diff-table__code"><span class="diff-table__prefix">{{ row.prefix }}</span>{{ row.text || ' ' }}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
              <div v-if="!currentData.binary && !diffTooLarge" class="minimap">
                <div ref="minimapEl" class="minimap__inner" @click="onMinimapClick">
                  <div
                    v-for="(row, idx) in minimapRows"
                    :key="idx"
                    class="minimap__line"
                    :class="`minimap__line--${row.kind}`"
                  />
                </div>
                <div class="minimap__viewport" :style="{ top: minimapViewportTop + 'px', height: minimapViewportH + 'px' }" />
              </div>
            </div>

            <!-- 编辑视图 -->
            <div v-show="rightTab === 'edit'" class="edit-area">
              <div v-if="isDirty" class="edit-area__dirty">{{ t('pages.gitReview.editing') }}</div>
              <CodeEditor
                v-model="editContent"
                class="edit-area__editor"
                :language="editorLanguage"
                :placeholder="''"
              />
            </div>
          </template>
          <div v-else class="detail__placeholder">
            <el-empty :description="t('pages.gitReview.emptyDiff')" />
          </div>
        </section>
      </div>

      <!-- 右键菜单 -->
      <Teleport to="body">
        <div
          v-if="ctxMenu.visible"
          class="ctx-menu"
          :style="{ left: ctxMenu.x + 'px', top: ctxMenu.y + 'px' }"
          @click.stop
        >
          <div class="ctx-menu__item" @click="ctxReveal">{{ t('pages.gitReview.ctxOpenFolder') }}</div>
          <div class="ctx-menu__item" @click="ctxToggleIgnore">
            {{ ignoredPaths.has(ctxMenu.path) ? t('pages.gitReview.ctxUnignore') : t('pages.gitReview.ctxIgnore') }}
          </div>
          <div v-if="!ctxMenu.isDir" class="ctx-menu__item ctx-menu__item--danger" @click="ctxDelete">
            {{ t('pages.gitReview.ctxDelete') }}
          </div>
        </div>
      </Teleport>
    </template>
    <div v-else class="git-review__empty">
      <el-empty :description="t('pages.gitReview.hostUnavailable')" />
    </div>
  </div>
</template>

<style lang="scss" scoped>
.git-review {
  display: flex;
  flex-direction: column;
  min-height: 0;
  height: 100%;
  gap: 8px;
}

// 顶栏：仓库簇（左） / 模式徽标 + 统计 + 刷新（右）
.topbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;

  &__cluster {
    display: flex;
    align-items: center;
    gap: 6px;
  }

  &__repo {
    width: 240px;
  }

  &__caret {
    margin-left: 4px;
  }

  &__spacer {
    flex: 1;
  }

  &__mode {
    display: flex;
    align-items: center;
    gap: 6px;
    min-width: 0;
  }

  &__dot {
    width: 7px;
    height: 7px;
    border-radius: 50%;
    flex: none;

    &.is-worktree {
      background: var(--el-color-success);
    }

    &.is-commit {
      background: var(--el-color-primary);
    }
  }

  &__mode-text {
    font-size: 13px;
    color: var(--el-text-color-secondary);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__stats {
    font-size: 12px;
    font-family: var(--el-font-family, monospace);
    color: var(--el-text-color-regular);
    white-space: nowrap;
  }

  &__refresh {
    flex: none;
  }
}

// 事件提示条（轻量单行，替代 el-alert）
.hintbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
  padding: 4px 10px;
  border-radius: 4px;
  font-size: 12px;
  border: 1px solid transparent;

  &--warn {
    color: var(--el-color-warning);
    background: var(--el-color-warning-light-9);
    border-color: var(--el-color-warning-light-8);
  }

  &--info {
    color: var(--el-color-info);
    background: var(--el-fill-color-light);
    border-color: var(--el-border-color-lighter);
  }

  &__text {
    flex: 1;
    min-width: 0;
  }

  &__close {
    cursor: pointer;
    padding: 0 4px;
    border-radius: 3px;
    line-height: 1.4;

    &:hover {
      background: var(--el-fill-color);
    }
  }
}

// 分段切换（左栏「变更/历史」、右栏「对比/编辑」共用）
.seg {
  display: inline-flex;
  align-self: flex-start;
  padding: 2px;
  gap: 2px;
  background: var(--el-fill-color);
  border-radius: 6px;

  &__btn {
    border: none;
    background: transparent;
    padding: 4px 14px;
    border-radius: 4px;
    font-size: 12px;
    font-family: inherit;
    color: var(--el-text-color-regular);
    cursor: pointer;
    transition: background 0.15s, color 0.15s;

    &:hover:not(.is-active):not(:disabled) {
      color: var(--el-text-color-primary);
    }

    &.is-active {
      background: var(--el-bg-color);
      color: var(--el-color-primary);
      font-weight: 600;
    }

    &:disabled {
      cursor: not-allowed;
      color: var(--el-text-color-placeholder);
    }
  }
}

.main {
  display: flex;
  flex: 1;
  min-height: 0;
  gap: 8px;
}

.side {
  display: flex;
  flex-direction: column;
  min-height: 0;
  width: 320px;
  flex: none;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-extra-light);
  padding: 8px;
  gap: 8px;

  // 分段切换撑满左栏宽度
  &__seg {
    align-self: stretch;

    .seg__btn {
      flex: 1;
      padding: 5px 14px;
    }
  }

  // 提交模式条（正在查看某提交）
  &__modebar {
    display: flex;
    align-items: center;
    gap: 6px;
    padding: 5px 8px;
    border-radius: 4px;
    background: var(--el-color-primary-light-9);
    border: 1px solid var(--el-color-primary-light-8);
  }

  &__modebar-text {
    flex: 1;
    min-width: 0;
    font-size: 12px;
    color: var(--el-color-primary);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__filters {
    display: flex;
    gap: 6px;
  }

  &__tools-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 6px;
    flex-wrap: wrap;
  }

  &__tree {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }

  &__empty {
    padding: 24px 12px;
    text-align: center;
    color: var(--el-text-color-secondary);
    font-size: 13px;
  }
}

// 提交历史时间线（左栏「历史」段）
.side__timeline {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.commit {
  position: relative;
  display: flex;
  padding: 7px 6px 7px 22px;
  cursor: pointer;
  border-radius: 4px;
  user-select: none;

  // 时间线竖线段
  &::before {
    content: '';
    position: absolute;
    left: 7px;
    top: 0;
    bottom: 0;
    width: 1px;
    background: var(--el-border-color-lighter);
  }

  &:first-child::before {
    top: 13px;
  }

  &:last-child::before {
    top: 13px;
    height: 13px;
  }

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.is-active {
    background: var(--el-color-primary-light-9);

    .commit__dot {
      border-color: var(--el-color-primary-light-9);
      background: var(--el-color-primary);
    }

    .commit__sha {
      color: var(--el-color-primary);
    }
  }

  &__dot {
    position: absolute;
    left: 4px;
    top: 10px;
    width: 7px;
    height: 7px;
    border-radius: 50%;
    background: var(--el-text-color-placeholder);
    border: 2px solid var(--el-fill-color-extra-light);
    box-sizing: border-box;
    z-index: 1;
  }

  &__body {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 1px;
  }

  &__line1 {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 8px;
  }

  &__sha {
    font-family: var(--el-font-family, monospace);
    font-size: 12px;
    color: var(--el-color-primary);
    flex: none;
  }

  &__date {
    font-size: 11px;
    color: var(--el-text-color-secondary);
    white-space: nowrap;
  }

  &__msg {
    font-size: 12px;
    color: var(--el-text-color-primary);
    overflow: hidden;
    text-overflow: ellipsis;
    display: -webkit-box;
    -webkit-line-clamp: 2;
    -webkit-box-orient: vertical;
  }

  &__author {
    font-size: 11px;
    color: var(--el-text-color-secondary);
  }
}

.tree-row {
  display: flex;
  align-items: center;
  gap: 4px;
  height: 26px;
  padding-right: 8px;
  font-size: 13px;
  cursor: pointer;
  border-radius: 4px;
  user-select: none;

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.is-active {
    background: var(--el-color-primary-light-9);
  }

  &__arrow {
    width: 14px;
    text-align: center;
    color: var(--el-text-color-secondary);
    transition: transform 0.15s;
    flex: none;

    &.is-open {
      transform: rotate(90deg);
    }

    &--leaf {
      flex: none;
    }
  }

  &__name {
    flex: 1;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;

    &--dir {
      color: var(--el-text-color-primary);
      font-weight: 500;
    }

    &--add {
      color: var(--el-color-success);
    }

    &--deleted {
      color: var(--el-color-danger);
      text-decoration: line-through;
    }

    &--renamed,
    &--copied,
    &--typechanged,
    &--broken {
      color: var(--el-color-warning);
    }
  }

  &__count {
    color: var(--el-text-color-secondary);
    font-size: 12px;
  }

  &__adds {
    color: var(--el-color-success);
    font-size: 12px;
  }

  &__dels {
    color: var(--el-color-danger);
    font-size: 12px;
  }
}

.detail {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-bg-color);
  overflow: hidden;
  gap: 4px;

  &__head {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
    padding: 8px 10px 0;
  }

  &__path {
    font-family: var(--el-font-family, monospace);
    font-size: 13px;
    color: var(--el-text-color-primary);
    max-width: 45%;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__pm {
    font-size: 12px;

    &--add {
      color: var(--el-color-success);
    }

    &--del {
      color: var(--el-color-danger);
    }
  }

  &__spacer {
    flex: 1;
  }

  &__sub {
    display: flex;
    align-items: center;
    gap: 14px;
    padding: 2px 10px 6px;
    border-bottom: 1px solid var(--el-border-color-extra-light);
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }

  &__placeholder {
    flex: 1;
    display: flex;
    align-items: center;
    justify-content: center;
  }
}

// 文件 tabs（编辑器位：右栏顶部，下划线式）
.filetabs {
  display: flex;
  align-items: flex-end;
  gap: 2px;
  flex: none;
  padding: 0 6px;
  border-bottom: 1px solid var(--el-border-color-lighter);
  overflow-x: auto;

  &__item {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 5px 10px;
    font-size: 12px;
    color: var(--el-text-color-regular);
    cursor: pointer;
    border-bottom: 2px solid transparent;
    max-width: 200px;
    user-select: none;
    flex: none;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &.is-active {
      color: var(--el-color-primary);
      border-bottom-color: var(--el-color-primary);
    }
  }

  &__name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__close {
    color: var(--el-text-color-secondary);
    border-radius: 3px;
    padding: 0 3px;
    line-height: 1.2;

    &:hover {
      background: var(--el-fill-color);
      color: var(--el-color-danger);
    }
  }
}

.diff-area {
  display: flex;
  flex: 1;
  min-height: 0;
  gap: 4px;
  padding: 6px 10px 10px;
}

.diff-host {
  flex: 1;
  min-width: 0;
  min-height: 0;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background: var(--el-bg-color);
}

.diff-placeholder {
  padding: 32px;
  text-align: center;
  color: var(--el-text-color-secondary);
}

.diff-table {
  border-collapse: collapse;
  width: 100%;
  font-family: var(--el-font-family, monospace);
  font-size: 12px;
  line-height: 20px;

  &__ln {
    width: 48px;
    min-width: 48px;
    padding: 0 6px;
    text-align: right;
    color: var(--el-text-color-secondary);
    background: var(--el-fill-color-extra-light);
    user-select: none;
    vertical-align: top;
  }

  &__code {
    white-space: pre;
    padding: 0 8px;
    color: var(--el-text-color-primary);
  }

  &__prefix {
    display: inline-block;
    width: 14px;
    user-select: none;
  }

  &__add &__code {
    background: var(--el-color-success-light-9);
  }

  &__add &__ln {
    background: var(--el-color-success-light-8);
  }

  &__del &__code {
    background: var(--el-color-danger-light-9);
  }

  &__del &__ln {
    background: var(--el-color-danger-light-8);
  }
}

.minimap {
  position: relative;
  width: 52px;
  flex: none;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background: var(--el-fill-color-extra-light);
  overflow: hidden;

  &__inner {
    position: absolute;
    inset: 0;
    padding: 4px 8px;
    display: flex;
    flex-direction: column;
    cursor: pointer;
  }

  // 🔴 行高恒为「行区高 / 行数」（100% = inner 内容区高）—— 渲染与点击换算同比例，
  //    配合 minimapRows 的桶聚合（行数 ≤ 700），定位始终精确。
  &__line {
    height: v-bind(minimapLineH);
    min-height: 0.5px;
    flex: none;
    border-radius: 1px;

    &--add {
      background: var(--el-color-success);
    }

    &--del {
      background: var(--el-color-danger);
    }

    &--ctx {
      background: var(--el-border-color);
    }
  }

  &__viewport {
    position: absolute;
    left: 0;
    right: 0;
    border: 1px solid var(--el-color-primary);
    border-left: none;
    border-right: none;
    background: var(--el-color-primary-light-9);
    opacity: 0.6;
    pointer-events: none;
  }
}

.edit-area {
  position: relative;
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding: 6px 10px 10px;

  // 🔴 flex 高度链：CodeEditor 容器每层都要 min-height:0
  &__editor {
    flex: 1;
    min-height: 0;

    :deep(.code-editor) {
      height: 100%;
    }
  }

  &__dirty {
    flex: none;
    padding: 4px 8px;
    font-size: 12px;
    color: var(--el-color-warning);
    background: var(--el-color-warning-light-9);
    border-radius: 4px;
    margin-bottom: 4px;
  }
}

.ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 160px;
  padding: 4px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: 6px;
  box-shadow: var(--el-box-shadow-light);

  &__item {
    padding: 6px 12px;
    font-size: 13px;
    border-radius: 4px;
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &--danger {
      color: var(--el-color-danger);

      &:hover {
        background: var(--el-color-danger-light-9);
      }
    }
  }
}

.git-review__empty {
  flex: 1;
  display: flex;
  align-items: center;
  justify-content: center;
}
</style>
