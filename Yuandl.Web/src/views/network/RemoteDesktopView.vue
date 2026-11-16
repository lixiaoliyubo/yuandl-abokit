<!--
  工具：远程桌面（菜单：网络与调试）
  路由：/management/remote-desktop
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、hostApi.data、hostApi.des、hostApi.file、@/api/bridge、@/api/appData
-->

<script setup lang="ts">

import { formatHostError } from '@/api/bridge'

import {
  Connection,
  CopyDocument,
  Delete,
  DocumentChecked,
  Download,
  Edit,
  Lock,
  MoreFilled,
  Plus,
  Position,
  Refresh,
  Search,
  Star,
  Upload,
} from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import type {
  RdpConnectionDto,
  RdpConnectionGroupDto,
  RdpCredentialItem,
} from '@/types/host'
import RowActionMenu from '@/components/RowActionMenu.vue'

const { t } = useI18n()
defineOptions({ name: "management-remote-desktop" });

/**
 * 远程桌面连接管理。
 *
 * 功能基线：分组增删改排序、连接 CRUD、搜索、批量删除、导入导出 JSON、
 * mstsc 一键连接与凭据保存、中英双语。
 *
 * 🔴 安全口径：Host / UserName / PassWord 三列在库里是 DES 密文。
 *   列表只解密 Host / UserName；密码保持密文，仅在「连接」和「导出含密码」
 *   时按行按需解密，避免一次性把全部明文密码拉进前端内存。
 *
 * 🔴 勾选一致性：切换分组或提交搜索时清空勾选，防止批量删除误删不可见行。
 * 🔴 删分组走宿主级联（把其下连接 GroupId 归零），不留悬空外键。
 * 🔴 收藏 / 最近连接 / 视图 / 凭据模式是纯 UI 偏好，落 localStorage；
 *    远程库禁 DDL，连接数据始终走通用表桥接。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 伪分组 id：「全部」/「收藏」/「最近连接」 */
const ALL_GROUPS = 0
const FAVORITES_GROUP = -1
const RECENT_GROUP = -2

/**
 * localStorage 键。
 *
 * 🔴 收藏不再在这里：收藏走数据库列 `RdpConnection_Info.Favorite`（用户 2026-11-16 定：
 *    收藏全部入库）；这里只留「最近连接 / 上次连接时间 / 视图偏好」这类本机使用偏好。
 */
const RECENT_KEY = 'yd-rdp-recent'
const LAST_KEY = 'yd-rdp-last-connected'
const VIEW_KEY = 'yd-rdp-view-mode'
const CRED_KEY = 'yd-rdp-credential-mode'

/** 连通性状态 */
type ReachState = 'reachable' | 'unreachable' | 'untested'

/** 单行连通性缓存（内存态，刷新页面即失效） */
interface StatusEntry {
  state: ReachState
  elapsedMs?: number
  testing?: boolean
}

/** 导入预览行 */
interface ImportRow {
  selected: boolean
  conflict: boolean
  id?: number
  name: string
  groupId: number
  groupName: string
  host: string
  port: number
  domain: string
  userName: string
  remark: string
  passWord: string
}

/** 从 localStorage 读数字数组，坏数据静默回退空数组 */
function readIds(key: string): number[] {
  try {
    const raw: unknown = JSON.parse(localStorage.getItem(key) ?? '[]')
    return Array.isArray(raw) ? raw.filter((n): n is number => typeof n === 'number') : []
  } catch {
    return []
  }
}

/** 从 localStorage 读数字→字符串映射 */
function readStampMap(key: string): Record<number, string> {
  try {
    const raw: unknown = JSON.parse(localStorage.getItem(key) ?? '{}')
    return raw && typeof raw === 'object' && !Array.isArray(raw)
      ? (raw as Record<number, string>)
      : {}
  } catch {
    return {}
  }
}

const connections = ref<RdpConnectionDto[]>([])
const groups = ref<RdpConnectionGroupDto[]>([])
const selectedGroupId = ref<number>(ALL_GROUPS)
const keyword = ref('')
/** 由「搜索」按钮提交的关键词；与输入框分离，避免按钮成为摆设 */
const appliedKeyword = ref('')
const loading = ref(false)
const selectedConnections = ref<RdpConnectionDto[]>([])
const tableRef = ref<{ clearSelection(): void } | null>(null)

const viewMode = ref<'list' | 'card'>(
  localStorage.getItem(VIEW_KEY) === 'card' ? 'card' : 'list',
)
/** 已收藏连接的 id（由数据库 `Favorite` 列派生，见 loadData） */
const favoriteIds = computed(() =>
  connections.value.filter((c) => c.favorite === true).map((c) => c.id),
)
const recentIds = ref<number[]>(readIds(RECENT_KEY))
const lastConnected = ref<Record<number, string>>(readStampMap(LAST_KEY))
const credentialMode = ref<'save' | 'ask'>(
  localStorage.getItem(CRED_KEY) === 'ask' ? 'ask' : 'save',
)
const statusMap = ref<Record<number, StatusEntry>>({})
const connectingIds = reactive(new Set<number>())
const testingIds = reactive(new Set<number>())
/** 按表格可用宽度收起次要列，避免固定操作列遮挡内容 */
const tableAreaRef = ref<HTMLElement | null>(null)
const compact = ref(false)
const veryDense = ref(false)
const tiny = ref(false)
let tableResizeObserver: ResizeObserver | undefined

/** 依据容器宽度重算列的可见性 */
function onTableResize(width: number): void {
  compact.value = width < 900
  veryDense.value = width < 700
  tiny.value = width < 600
}

watch(recentIds, (value) => localStorage.setItem(RECENT_KEY, JSON.stringify(value)))
watch(lastConnected, (value) => localStorage.setItem(LAST_KEY, JSON.stringify(value)))
watch(viewMode, (value) => localStorage.setItem(VIEW_KEY, value))
watch(credentialMode, (value) => localStorage.setItem(CRED_KEY, value))

/** 连接 / 编辑对话框 */
const dialogVisible = ref(false)
const editingId = ref<number | null>(null)
const saving = ref(false)
const form = ref({
  name: '',
  groupId: 0,
  remark: '',
  host: '',
  port: 3389,
  domain: '',
  userName: '',
  passWord: '',
  favorite: false,
})

/** 分组对话框 */
const groupDialogVisible = ref(false)
const groupDialogTitle = computed(() =>
  groupForm.value.id === 0
    ? t('pages.remoteDesktop.addGroup')
    : t('pages.remoteDesktop.renameGroup'),
)
const groupForm = ref({ id: 0, name: '' })

/** 导入对话框 */
const importDialogVisible = ref(false)
const importRows = ref<ImportRow[]>([])
const importConflictPolicy = ref<'skip' | 'overwrite' | 'copy'>('skip')
const importGroupMapping = ref<'match' | 'ungrouped'>('match')
const importIncludeGroups = ref(true)
const importing = ref(false)

/** 导出对话框 */
const exportDialogVisible = ref(false)
const exportScope = ref<'filtered' | 'all'>('filtered')
const exportIncludeGroups = ref(true)
const exportIncludePassword = ref(false)

/** 凭据对话框 */
const credentialDialogVisible = ref(false)
const credentials = ref<RdpCredentialItem[]>([])
const credentialLoading = ref(false)

/** 返回桥接层就绪 */
function bridgeReady(): boolean {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.remoteDesktop.bridgeUnavailable'))
    return false
  }
  return true
}

/** 从远程库加载分组与连接（只解密主机与用户名，密码保持密文） */
async function loadData(): Promise<void> {
  loading.value = true
  try {
    const [groupRows, connRows] = await Promise.all([
      hostApi.data.list<RdpConnectionGroupDto>(APP_TABLES.rdpConnectionGroup),
      hostApi.data.list<RdpConnectionDto>(APP_TABLES.rdpConnection),
    ])

    groups.value = [...groupRows].sort((a, b) => b.rank - a.rank || a.id - b.id)

    const [hosts, users] = await Promise.all([
      hostApi.des.decryptMany(connRows.map((r) => r.host ?? '')),
      hostApi.des.decryptMany(connRows.map((r) => r.userName ?? '')),
    ])

    connections.value = connRows.map((row, index) => ({
      ...row,
      host: hosts[index] ?? row.host,
      userName: users[index] ?? row.userName,
      passWord: row.passWord ?? '',
    }))

    const alive = new Set(connections.value.map((c) => c.id))
    recentIds.value = recentIds.value.filter((id) => alive.has(id))
    clearSelection()
  } catch (cause: unknown) {
    connections.value = []
    groups.value = []
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.loadConnections')))
  } finally {
    loading.value = false
  }
}

/** 清空勾选（含表格组件内部状态） */
function clearSelection(): void {
  selectedConnections.value = []
  tableRef.value?.clearSelection()
}

/** 过滤 + 分组 + 搜索；最近连接按连接时间倒序 */
const filteredConnections = computed(() => {
  const q = appliedKeyword.value.trim().toLowerCase()
  let list = connections.value

  if (selectedGroupId.value === FAVORITES_GROUP) {
    list = list.filter((c) => favoriteIds.value.includes(c.id))
  } else if (selectedGroupId.value === RECENT_GROUP) {
    const rank = new Map(recentIds.value.map((id, index) => [id, index]))
    list = list
      .filter((c) => rank.has(c.id))
      .sort((a, b) => (rank.get(a.id) ?? 0) - (rank.get(b.id) ?? 0))
  } else if (selectedGroupId.value !== ALL_GROUPS) {
    list = list.filter((c) => c.groupId === selectedGroupId.value)
  }

  if (q) {
    list = list.filter(
      (c) =>
        c.name.toLowerCase().includes(q) ||
        c.host.toLowerCase().includes(q) ||
        (c.remark ?? '').toLowerCase().includes(q) ||
        (c.userName ?? '').toLowerCase().includes(q),
    )
  }
  return list
})

/** 提交搜索并清空勾选 */
function doSearch(): void {
  appliedKeyword.value = keyword.value.trim().toLowerCase()
  clearSelection()
}

/** 刷新：重新拉库并清空勾选与过期状态缓存 */
async function refresh(): Promise<void> {
  await loadData()
  statusMap.value = {}
}

/** 分组 / 搜索变化后勾选必须失效，否则批量删除会删掉不可见行 */
watch([selectedGroupId, appliedKeyword], () => clearSelection())

const groupName = (id: number): string => groups.value.find((g) => g.id === id)?.name ?? ''

/** 单行状态 */
function statusOf(row: RdpConnectionDto): StatusEntry {
  return statusMap.value[row.id] ?? { state: 'untested' }
}

/** 把连通性状态转成当前语言文案 */
function statusLabel(row: RdpConnectionDto): string {
  const state = statusOf(row).state
  if (state === 'reachable') return t('pages.remoteDesktop.statusReachable')
  if (state === 'unreachable') return t('pages.remoteDesktop.statusUnreachable')
  return t('pages.remoteDesktop.statusUntested')
}

/** 格式化最近连接时间（无记录时显示占位文案） */
function connectedAt(row: RdpConnectionDto): string {
  const stamp = lastConnected.value[row.id]
  return stamp ? stamp.slice(5, 16).replace('T', ' ') : t('pages.remoteDesktop.neverConnected')
}

/* 连接 CRUD */

function openAdd(): void {
  editingId.value = null
  form.value = {
    name: '',
    groupId: selectedGroupId.value > 0 ? selectedGroupId.value : (groups.value[0]?.id ?? 0),
    remark: '',
    host: '',
    port: 3389,
    domain: '',
    userName: 'administrator',
    passWord: '',
    favorite: false,
  }
  dialogVisible.value = true
}

/** 打开编辑；密码不回显，留空即保持原密码 */
function openEdit(row: RdpConnectionDto): void {
  editingId.value = row.id
  form.value = {
    name: row.name,
    groupId: row.groupId,
    remark: row.remark ?? '',
    host: row.host ?? '',
    port: row.port,
    domain: row.domain ?? '',
    userName: row.userName ?? '',
    passWord: '',
    favorite: row.favorite === true,
  }
  dialogVisible.value = true
}

/** 打开副本：沿用原配置，作为新连接保存 */
function openCopy(row: RdpConnectionDto): void {
  editingId.value = null
  form.value = {
    name: `${row.name} - copy`,
    groupId: row.groupId,
    remark: row.remark ?? '',
    host: row.host ?? '',
    port: row.port,
    domain: row.domain ?? '',
    userName: row.userName ?? '',
    passWord: '',
    favorite: false,
  }
  dialogVisible.value = true
}

/** 表单校验：主机格式、端口范围、同组重名 */
function validateForm(): boolean {
  const value = form.value
  if (!value.name.trim() || !value.host.trim()) {
    ElMessage.warning(t('pages.remoteDesktop.needNameAndHost'))
    return false
  }
  if (!/^[A-Za-z0-9._:\[\]-]+$/.test(value.host.trim())) {
    ElMessage.warning(t('pages.remoteDesktop.invalidHost'))
    return false
  }
  if (!Number.isInteger(value.port) || value.port < 1 || value.port > 65535) {
    ElMessage.warning(t('pages.remoteDesktop.invalidPort'))
    return false
  }
  const duplicate = connections.value.some(
    (c) =>
      c.id !== editingId.value &&
      c.groupId === value.groupId &&
      c.name.trim().toLowerCase() === value.name.trim().toLowerCase(),
  )
  if (duplicate) {
    ElMessage.warning(t('pages.remoteDesktop.duplicateName'))
    return false
  }
  return true
}

/** 保存连接；编辑时密码留空则沿用原密文；按钮防重复提交 */
async function saveConnection(): Promise<void> {
  if (saving.value || !validateForm()) return
  saving.value = true
  try {
    const value = form.value
    const payload = {
      name: value.name.trim(),
      groupId: value.groupId,
      remark: value.remark.trim(),
      port: value.port || 3389,
      domain: value.domain.trim(),
      // 收藏入库（RdpConnection_Info.Favorite），不再写 localStorage
      favorite: value.favorite,
    }

    const [host, userName] = await hostApi.des.encryptMany([
      value.host.trim(),
      value.userName.trim(),
    ])
    const existing = editingId.value == null
      ? undefined
      : connections.value.find((c) => c.id === editingId.value)
    const passWord = editingId.value != null && !value.passWord
      ? existing?.passWord ?? ''
      : (await hostApi.des.encryptMany([value.passWord]))[0] ?? ''

    if (editingId.value == null) {
      await hostApi.data.insert(APP_TABLES.rdpConnection, {
        ...payload,
        host,
        userName,
        passWord,
        createTime: nowLocalIso(),
      })
      ElMessage.success(t('pages.remoteDesktop.addOk'))
    } else {
      await hostApi.data.update(APP_TABLES.rdpConnection, {
        id: editingId.value,
        ...payload,
        host,
        userName,
        passWord,
        modifyTime: nowLocalIso(),
      })
      ElMessage.success(t('pages.remoteDesktop.editOk'))
    }

    await loadData()
    dialogVisible.value = false
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.saveConnection')))
  } finally {
    saving.value = false
  }
}

/** 删除后同步清掉本地引用 */
function forgetIds(ids: number[]): void {
  const gone = new Set(ids)
  recentIds.value = recentIds.value.filter((id) => !gone.has(id))
}

/** 删除单条连接 */
async function deleteConnection(row: RdpConnectionDto): Promise<void> {
  try {
    await ElMessageBox.confirm(t('pages.remoteDesktop.confirmDeleteOne', { p0: row.name }), t('pages.remoteDesktop.deleteConnection'), {
      confirmButtonText: t('pages.remoteDesktop.confirm'),
      cancelButtonText: t('pages.remoteDesktop.cancel'),
      type: 'warning',
    })
  } catch {
    return
  }

  try {
    await hostApi.data.remove(APP_TABLES.rdpConnection, row.id)
    forgetIds([row.id])
    await loadData()
    ElMessage.success(t('pages.remoteDesktop.deleteOk'))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.deleteConnection')))
  }
}

/** 批量删除；只删除当前可见的勾选项（切换筛选时已清空） */
async function deleteSelected(): Promise<void> {
  if (selectedConnections.value.length === 0) {
    ElMessage.warning(t('pages.remoteDesktop.selectToDelete'))
    return
  }

  try {
    await ElMessageBox.confirm(t('pages.remoteDesktop.confirmDeleteMany', { p0: selectedConnections.value.length }), t('pages.remoteDesktop.batchDelete'), {
      confirmButtonText: t('pages.remoteDesktop.confirm'),
      cancelButtonText: t('pages.remoteDesktop.cancel'),
      type: 'warning',
    })
  } catch {
    return
  }

  const ids = selectedConnections.value.map((c) => c.id)
  try {
    await hostApi.data.removeMany(APP_TABLES.rdpConnection, ids)
    forgetIds(ids)
    await loadData()
    ElMessage.success(t('pages.remoteDesktop.deleted', { p0: ids.length }))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.batchDelete')))
  }
}

/** 响应表格选中项改变 */
function onSelectionChange(rows: RdpConnectionDto[]): void {
  selectedConnections.value = rows
}

/** 连接远程桌面：密码按行按需解密，域账号与非 3389 端口交宿主处理 */
async function connect(row: RdpConnectionDto): Promise<void> {
  if (connectingIds.has(row.id) || !bridgeReady()) return
  connectingIds.add(row.id)
  try {
    const decrypted = row.passWord
      ? await hostApi.des.decryptMany([row.passWord])
      : ['']
    const hostForTip = row.port && row.port !== 3389 ? `${row.host}:${row.port}` : row.host
    await hostApi.native.connectRdpEx({
      host: row.host,
      port: row.port || 3389,
      domain: row.domain ?? '',
      userName: row.userName ?? '',
      password: decrypted[0] ?? '',
      saveCredential: credentialMode.value === 'save',
    })
    recentIds.value = [row.id, ...recentIds.value.filter((id) => id !== row.id)].slice(0, 12)
    lastConnected.value = { ...lastConnected.value, [row.id]: nowLocalIso() }
    statusMap.value = { ...statusMap.value, [row.id]: { state: 'untested' } }
    ElMessage.success(t('pages.remoteDesktop.connecting', { p0: hostForTip }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.connectFailed', { p0: formatHostError(cause) }))
  } finally {
    connectingIds.delete(row.id)
  }
}

/** 测试端口连通性（3 秒超时由宿主保证） */
async function testConnection(row: RdpConnectionDto): Promise<void> {
  if (testingIds.has(row.id) || !bridgeReady()) return
  testingIds.add(row.id)
  statusMap.value = {
    ...statusMap.value,
    [row.id]: { state: 'untested', testing: true },
  }
  try {
    const result = await hostApi.native.testRdpPort(row.host, row.port || 3389)
    statusMap.value = {
      ...statusMap.value,
      [row.id]: {
        state: result.reachable ? 'reachable' : 'unreachable',
        elapsedMs: result.elapsedMs,
      },
    }
    ElMessage.success(
      result.reachable
        ? t('pages.remoteDesktop.testResultOk', { p0: String(result.elapsedMs) })
        : t('pages.remoteDesktop.testResultFail'),
    )
  } catch (cause: unknown) {
    statusMap.value = { ...statusMap.value, [row.id]: { state: 'untested' } }
    ElMessage.error(t('pages.remoteDesktop.testFailed', { p0: formatHostError(cause) }))
  } finally {
    testingIds.delete(row.id)
  }
}

/**
 * 切换收藏 —— 写库（`RdpConnection_Info.Favorite`）。
 *
 * 只提交 `id + favorite + modifyTime` 两列：通用更新接口按 JSON 里出现的字段更新，
 * 不会把未提交的列以默认值覆盖（密文字段尤其不能重写）。
 */
async function toggleFavorite(row: RdpConnectionDto): Promise<void> {
  const next = row.favorite !== true
  try {
    await hostApi.data.update(APP_TABLES.rdpConnection, {
      id: row.id,
      favorite: next,
      modifyTime: nowLocalIso(),
    })
    row.favorite = next
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.saveConnection')))
  }
}

/** 行操作分发 */
function onRowCommand(command: string, row: RdpConnectionDto): void {
  switch (command) {
    case 'connect':
      void connect(row)
      break
    case 'edit':
      openEdit(row)
      break
    case 'copy':
      openCopy(row)
      break
    case 'test':
      void testConnection(row)
      break
    case 'favorite':
      void toggleFavorite(row)
      break
    case 'delete':
      void deleteConnection(row)
      break
  }
}

/** 行的操作菜单项（超过一个动作统一收进下拉） */
function rowItems(row: RdpConnectionDto) {
  return [
    { command: 'connect', label: t('pages.remoteDesktop.cmdConnect'), icon: Position },
    { command: 'test', label: t('pages.remoteDesktop.cmdTest'), icon: Connection },
    { command: 'edit', label: t('pages.remoteDesktop.cmdEdit'), icon: Edit },
    { command: 'copy', label: t('pages.remoteDesktop.cmdCopy'), icon: CopyDocument },
    {
      command: 'favorite',
      label: favoriteIds.value.includes(row.id)
        ? t('pages.remoteDesktop.cmdUnfavorite')
        : t('pages.remoteDesktop.cmdFavorite'),
      icon: Star,
    },
    {
      command: 'delete',
      label: t('pages.remoteDesktop.delete'),
      icon: Delete,
      danger: true,
      divided: true,
    },
  ]
}

/* 分组 */

function openAddGroup(): void {
  groupForm.value = { id: 0, name: '' }
  groupDialogVisible.value = true
}

/** 打开重命名分组 */
function openRenameGroup(group: RdpConnectionGroupDto): void {
  groupForm.value = { id: group.id, name: group.name }
  groupDialogVisible.value = true
}

/** 保存分组 */
async function saveGroup(): Promise<void> {
  const name = groupForm.value.name.trim()
  if (!name) {
    ElMessage.warning(t('pages.remoteDesktop.needGroupName'))
    return
  }

  try {
    if (groupForm.value.id === 0) {
      await hostApi.data.insert(APP_TABLES.rdpConnectionGroup, {
        name,
        rank: 0,
        createTime: nowLocalIso(),
      })
      ElMessage.success(t('pages.remoteDesktop.addGroupOk'))
    } else {
      await hostApi.data.update(APP_TABLES.rdpConnectionGroup, { id: groupForm.value.id, name })
      ElMessage.success(t('pages.remoteDesktop.editOk'))
    }
    await loadData()
    groupDialogVisible.value = false
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.saveGroup')))
  }
}

/** 删除分组（宿主级联把其下连接归零） */
async function deleteGroup(group: RdpConnectionGroupDto): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t('pages.remoteDesktop.confirmDeleteGroup', { p0: group.name }),
      t('pages.remoteDesktop.deleteGroup'),
      { confirmButtonText: t('pages.remoteDesktop.confirm'), cancelButtonText: t('pages.remoteDesktop.cancel'), type: 'warning' },
    )
  } catch {
    return
  }

  try {
    const result = await hostApi.native.deleteRdpGroup(group.id)
    if (selectedGroupId.value === group.id) selectedGroupId.value = ALL_GROUPS
    await loadData()
    ElMessage.success(
      result.ungrouped > 0
        ? t('pages.remoteDesktop.ungroupedAfterDelete', { p0: String(result.ungrouped) })
        : t('pages.remoteDesktop.deleteOk'),
    )
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.deleteGroup')))
  }
}

/** 上移 / 下移分组：按新显示序重排 Rank，只提交变化的行 */
async function moveGroup(index: number, delta: number): Promise<void> {
  const target = index + delta
  if (target < 0 || target >= groups.value.length) return

  const reordered = [...groups.value]
  const [moved] = reordered.splice(index, 1)
  reordered.splice(target, 0, moved)

  const ranked = reordered.map((g, i) => ({ ...g, rank: reordered.length - i }))
  const changed = ranked.filter((g) => g.rank !== groups.value.find((x) => x.id === g.id)?.rank)

  try {
    for (const g of changed) {
      await hostApi.data.update(APP_TABLES.rdpConnectionGroup, { id: g.id, rank: g.rank })
    }
    groups.value = ranked
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.reorderGroup')))
    await loadData()
  }
}

/** 分组悬浮菜单分发 */
function onGroupCommand(command: string, group: RdpConnectionGroupDto, index: number): void {
  switch (command) {
    case 'up':
      void moveGroup(index, -1)
      break
    case 'down':
      void moveGroup(index, 1)
      break
    case 'rename':
      openRenameGroup(group)
      break
    case 'delete':
      void deleteGroup(group)
      break
  }
}

/** 各分组的连接数（伪分组由本地偏好计算） */
function groupCount(id: number): number {
  if (id === ALL_GROUPS) return connections.value.length
  if (id === FAVORITES_GROUP) return favoriteIds.value.length
  if (id === RECENT_GROUP) return recentIds.value.length
  return connections.value.filter((c) => c.groupId === id).length
}

/* 导入 / 导出 */

/** 旧格式键名可能是 PascalCase，也可能是 camelCase */
function pick(raw: Record<string, unknown>, camel: string, pascal: string): unknown {
  return raw[camel] ?? raw[pascal]
}

/** 打开导入：读文件 → 解析 → 生成预览（密文列临时解密用于展示） */
async function openImport(): Promise<void> {
  if (!bridgeReady()) return
  try {
    const pickResult = await hostApi.file.pickOpen({
      title: t('pages.remoteDesktop.importConnections'),
      filter: 'JSON files (*.json)|*.json|All files (*.*)|*.*',
    })
    const path = pickResult.paths?.[0]
    if (pickResult.canceled || !path) return

    const file = await hostApi.file.readText(path)
    const parsed: unknown = JSON.parse(file.text ?? '[]')
    if (!Array.isArray(parsed) || parsed.length === 0) {
      ElMessage.warning(t('pages.remoteDesktop.importFileInvalid'))
      return
    }

    const rawRows = parsed as Record<string, unknown>[]
    const [hosts, users] = await Promise.all([
      hostApi.des.decryptMany(rawRows.map((r) => String(pick(r, 'host', 'Host') ?? ''))),
      hostApi.des.decryptMany(rawRows.map((r) => String(pick(r, 'userName', 'UserName') ?? ''))),
    ])

    const existing = new Set(
      connections.value.map((c) => `${c.name.trim().toLowerCase()}|${(c.host ?? '').trim().toLowerCase()}`),
    )
    importRows.value = rawRows.map((raw, index) => ({
      selected: true,
      conflict: existing.has(
        `${String(pick(raw, 'name', 'Name') ?? '').trim().toLowerCase()}|${(hosts[index] ?? '').trim().toLowerCase()}`,
      ),
      id: Number(pick(raw, 'id', 'Id') ?? 0) || undefined,
      name: String(pick(raw, 'name', 'Name') ?? ''),
      groupId: Number(pick(raw, 'groupId', 'GroupId') ?? 0) || 0,
      groupName: String(pick(raw, 'groupName', 'GroupName') ?? ''),
      host: hosts[index] ?? '',
      port: Number(pick(raw, 'port', 'Port') ?? 3389) || 3389,
      domain: String(pick(raw, 'domain', 'Domain') ?? ''),
      userName: users[index] ?? '',
      remark: String(pick(raw, 'remark', 'Remark') ?? ''),
      passWord: String(pick(raw, 'passWord', 'PassWord') ?? ''),
    }))
    importDialogVisible.value = true
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.importFailed', { p0: formatHostError(cause) }))
  }
}

/** 确认导入：按冲突策略插入 / 覆盖；分组名可映射到现有分组 */
async function confirmImport(): Promise<void> {
  const picked = importRows.value.filter((r) => r.selected)
  if (picked.length === 0) {
    ElMessage.warning(t('pages.remoteDesktop.noValidConnections'))
    return
  }
  if (importing.value) return
  importing.value = true
  try {
    const now = nowLocalIso()
    let createdGroups = [...groups.value]
    const toInsert: Record<string, unknown>[] = []
    const toUpdate: { id: number; payload: Record<string, unknown> }[] = []

    for (const row of picked) {
      let groupId = row.groupId
      if (importGroupMapping.value === 'ungrouped') {
        groupId = 0
      } else if (row.groupName && importIncludeGroups.value) {
        let group = createdGroups.find((g) => g.name === row.groupName)
        if (!group) {
          const inserted = await hostApi.data.insert(APP_TABLES.rdpConnectionGroup, {
            name: row.groupName,
            rank: 0,
            createTime: now,
          })
          group = {
            id: inserted || 0,
            name: row.groupName,
            rank: 0,
            createTime: now,
            modifyTime: null,
          }
          createdGroups = [...createdGroups, group]
        }
        groupId = group.id
      }

      const existing = row.conflict
        ? connections.value.find(
            (c) =>
              c.name.trim().toLowerCase() === row.name.trim().toLowerCase() &&
              (c.host ?? '').trim().toLowerCase() === row.host.trim().toLowerCase(),
          )
        : undefined

      const payload = {
        name: row.name,
        groupId,
        remark: row.remark,
        host: row.host,
        port: row.port,
        domain: row.domain,
        userName: row.userName,
        passWord: row.passWord,
      }

      if (existing && importConflictPolicy.value === 'skip') continue
      if (existing && importConflictPolicy.value === 'overwrite') {
        toUpdate.push({ id: existing.id, payload: { ...payload, modifyTime: now } })
      } else {
        toInsert.push({ ...payload, createTime: now })
      }
    }

    if (toInsert.length > 0) await hostApi.data.insertMany(APP_TABLES.rdpConnection, toInsert)
    for (const item of toUpdate) {
      await hostApi.data.update(APP_TABLES.rdpConnection, { id: item.id, ...item.payload })
    }

    await loadData()
    importDialogVisible.value = false
    ElMessage.success(t('pages.remoteDesktop.imported', { p0: String(toInsert.length + toUpdate.length) }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.importFailed', { p0: formatHostError(cause) }))
  } finally {
    importing.value = false
  }
}

/** 按旧格式导出：PascalCase + 密文；密码密文默认不带，分组名写入 GroupName 列 */
async function confirmExport(): Promise<void> {
  if (!bridgeReady()) return
  const rows = exportScope.value === 'filtered' ? filteredConnections.value : connections.value
  if (rows.length === 0) {
    ElMessage.warning(t('pages.remoteDesktop.nothingToExport'))
    return
  }

  try {
    const save = await hostApi.file.pickSave({
      title: t('pages.remoteDesktop.exportConnections'),
      filter: 'JSON files (*.json)|*.json|All files (*.*)|*.*',
      fileName: 'rdp_connections.json',
    })
    if (save.canceled || !save.path) return

    const [hosts, users] = await Promise.all([
      hostApi.des.encryptMany(rows.map((r) => r.host ?? '')),
      hostApi.des.encryptMany(rows.map((r) => r.userName ?? '')),
    ])
    const encryptedPasswords = exportIncludePassword.value
      ? await hostApi.des.encryptMany(
          await Promise.all(
            rows.map(async (r) => (r.passWord ? (await hostApi.des.decryptMany([r.passWord]))[0] ?? '' : '')),
          ),
        )
      : rows.map(() => '')

    const payload = rows.map((r, i) => ({
      Id: r.id,
      CreateBy: r.createBy ?? null,
      CreateTime: r.createTime,
      ModifyBy: r.modifyBy ?? null,
      ModifyTime: r.modifyTime ?? null,
      Name: r.name,
      GroupId: r.groupId,
      Remark: r.remark ?? '',
      Host: hosts[i] ?? '',
      Port: r.port,
      Domain: r.domain ?? '',
      UserName: users[i] ?? '',
      PassWord: encryptedPasswords[i] ?? '',
      GroupName: exportIncludeGroups.value ? groupName(r.groupId) : null,
    }))

    await hostApi.file.writeText(save.path, JSON.stringify(payload, null, 2))
    exportDialogVisible.value = false
    ElMessage.success(t('pages.remoteDesktop.exported', { p0: String(payload.length) }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.exportFailed', { p0: formatHostError(cause) }))
  }
}

/* 凭据管理 */

/** 打开凭据对话框并拉取列表（只含目标与用户名） */
async function openCredentials(): Promise<void> {
  if (!bridgeReady()) return
  credentialLoading.value = true
  credentialDialogVisible.value = true
  try {
    const result = await hostApi.native.listRdpCredentials()
    credentials.value = result.items ?? []
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.loadCredentialsFailed', { p0: formatHostError(cause) }))
  } finally {
    credentialLoading.value = false
  }
}

/** 清除一条凭据 */
async function clearCredential(row: RdpCredentialItem): Promise<void> {
  try {
    await hostApi.native.deleteRdpCredential(row.target)
    credentials.value = credentials.value.filter((c) => c.target !== row.target)
    ElMessage.success(t('pages.remoteDesktop.clearedCredential'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.loadCredentialsFailed', { p0: formatHostError(cause) }))
  }
}

onMounted(() => {
  void loadData()
  if (tableAreaRef.value) {
    onTableResize(tableAreaRef.value.clientWidth)
    tableResizeObserver = new ResizeObserver((entries) => {
      onTableResize(entries[0]?.contentRect.width ?? 0)
    })
    tableResizeObserver.observe(tableAreaRef.value)
  }
})

onUnmounted(() => {
  tableResizeObserver?.disconnect()
})
</script>

<template>
  <div class="remote-desktop">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" :icon="Plus" @click="openAdd">{{ t('pages.remoteDesktop.addConnection') }}</el-button>
        <el-button
          type="danger"
          :disabled="selectedConnections.length === 0"
          :icon="Delete"
          @click="deleteSelected"
        >{{ t('pages.remoteDesktop.batchDelete') }}{{ selectedConnections.length > 0 ? `（${selectedConnections.length}）` : '' }}
        </el-button>
        <div class="toolbar-spacer"></div>
        <el-button :icon="Refresh" :loading="loading" @click="refresh">{{ t('pages.remoteDesktop.refresh') }}</el-button>
        <el-input
          v-model="keyword"
          :placeholder="t('pages.remoteDesktop.searchPlaceholder')"
          clearable
          class="search"
          @keyup.enter="doSearch"
        >
          <template #append>
            <el-button :icon="Search" @click="doSearch">{{ t('pages.remoteDesktop.search') }}</el-button>
          </template>
        </el-input>
      </div>
    </el-card>

    <div class="body">
      <div class="group-panel" :class="{ 'is-compact': compact }">
        <div class="group-fixed">
          <div
            class="group-item"
            :class="{ active: selectedGroupId === ALL_GROUPS }"
            @click="selectedGroupId = ALL_GROUPS"
          >
            <span class="group-label">{{ t('pages.remoteDesktop.all') }}</span>
            <span class="group-count">{{ groupCount(ALL_GROUPS) }}</span>
          </div>
          <div
            class="group-item"
            :class="{ active: selectedGroupId === FAVORITES_GROUP }"
            @click="selectedGroupId = FAVORITES_GROUP"
          >
            <Star class="group-icon" />
            <span class="group-label">{{ t('pages.remoteDesktop.favorites') }}</span>
            <span class="group-count">{{ groupCount(FAVORITES_GROUP) }}</span>
          </div>
          <div
            class="group-item"
            :class="{ active: selectedGroupId === RECENT_GROUP }"
            @click="selectedGroupId = RECENT_GROUP"
          >
            <Connection class="group-icon" />
            <span class="group-label">{{ t('pages.remoteDesktop.recent') }}</span>
            <span class="group-count">{{ groupCount(RECENT_GROUP) }}</span>
          </div>
          <div class="group-divider"></div>
        </div>
        <div class="group-scroll">
          <div
            v-for="(g, i) in groups"
            :key="g.id"
            class="group-item"
            :class="{ active: selectedGroupId === g.id }"
            @click="selectedGroupId = g.id"
          >
            <span class="group-label">{{ g.name || t('pages.remoteDesktop.unnamed') }}</span>
            <span class="group-count">{{ groupCount(g.id) }}</span>
            <el-dropdown trigger="click" @command="(cmd: string) => onGroupCommand(cmd, g, i)">
              <el-button text class="group-menu" :aria-label="t('pages.remoteDesktop.groupMenu')" @click.stop>
                <el-icon><MoreFilled /></el-icon>
              </el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item command="up" :disabled="i === 0">↑ {{ t('pages.remoteDesktop.moveUp') }}</el-dropdown-item>
                  <el-dropdown-item command="down" :disabled="i === groups.length - 1">↓ {{ t('pages.remoteDesktop.moveDown') }}</el-dropdown-item>
                  <el-dropdown-item command="rename" divided>{{ t('pages.remoteDesktop.rename') }}</el-dropdown-item>
                  <el-dropdown-item command="delete" divided>{{ t('pages.remoteDesktop.deleteGroup') }}</el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
          <el-empty v-if="groups.length === 0" :image-size="40" :description="t('pages.remoteDesktop.noGroups')" />
        </div>
        <el-button text class="group-add" :icon="Plus" @click="openAddGroup">
          {{ t('pages.remoteDesktop.addGroup') }}
        </el-button>
      </div>

      <div ref="tableAreaRef" class="table-area">
      <el-table
        v-if="viewMode === 'list'"
        ref="tableRef"
        v-loading="loading"
        :data="filteredConnections"
        height="100%"
        :empty-text="t('pages.remoteDesktop.noConnections')"
        row-key="id"
        stripe
        @selection-change="onSelectionChange"
        @row-dblclick="(row: RdpConnectionDto) => connect(row)"
      >
        <el-table-column type="selection" width="40" />
        <el-table-column :label="t('pages.remoteDesktop.colName')" prop="name" min-width="100" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colHost')" width="150" show-overflow-tooltip>
          <template #default="{ row }">
            <span>{{ row.host }}</span><span class="host-port">:{{ row.port }}</span>
          </template>
        </el-table-column>
        <el-table-column v-if="!tiny" :label="t('pages.remoteDesktop.colGroup')" width="110" show-overflow-tooltip>
          <template #default="{ row }">{{ groupName(row.groupId) || t('pages.remoteDesktop.ungroupedOption') }}</template>
        </el-table-column>
        <el-table-column v-if="!veryDense" :label="t('pages.remoteDesktop.colLogin')" min-width="130" show-overflow-tooltip>
          <template #default="{ row }">{{ row.domain ? `${row.domain}\\${row.userName}` : row.userName }}</template>
        </el-table-column>
        <el-table-column v-if="!compact" :label="t('pages.remoteDesktop.lastConnected')" width="110">
          <template #default="{ row }">{{ connectedAt(row) }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.remoteDesktop.colStatus')" width="76">
          <template #default="{ row }">
            <span class="status" :class="`is-${statusOf(row).state}`">
              <i class="status-dot"></i>{{ statusLabel(row) }}
            </span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.remoteDesktop.colActions')" width="84" fixed="right">
          <template #default="{ row }">
            <RowActionMenu :items="rowItems(row)" @command="(c: string) => onRowCommand(c, row)" />
          </template>
        </el-table-column>
      </el-table>

      <div v-else v-loading="loading" class="card-view">
        <el-card
          v-for="row in filteredConnections"
          :key="row.id"
          shadow="never"
          class="conn-card"
          @dblclick="connect(row)"
        >
          <div class="card-head">
            <span class="card-name">{{ row.name }}</span>
            <el-icon v-if="favoriteIds.includes(row.id)" class="card-star"><Star /></el-icon>
          </div>
          <div class="card-line">{{ row.host }}:{{ row.port }}</div>
          <div class="card-line">{{ groupName(row.groupId) || t('pages.remoteDesktop.ungroupedOption') }} · {{ connectedAt(row) }}</div>
          <div class="card-foot">
            <span class="status" :class="`is-${statusOf(row).state}`"><i class="status-dot"></i>{{ statusLabel(row) }}</span>
            <RowActionMenu :items="rowItems(row)" @command="(c: string) => onRowCommand(c, row)" />
          </div>
        </el-card>
        <el-empty v-if="filteredConnections.length === 0" :description="t('pages.remoteDesktop.noConnections')" />
      </div>
      </div>
    </div>

    <div class="statusbar">
      <span>{{ t('pages.remoteDesktop.listView') }} / {{ t('pages.remoteDesktop.cardView') }}</span>
      <el-switch v-model="viewMode" active-value="card" inactive-value="list" />
      <div class="statusbar-actions">
        <el-button text :icon="Upload" @click="openImport">{{ t('pages.remoteDesktop.import') }}</el-button>
        <el-button text :icon="Download" @click="exportDialogVisible = true">{{ t('pages.remoteDesktop.export') }}</el-button>
        <el-button text :icon="Lock" @click="openCredentials">{{ t('pages.remoteDesktop.cmdCredentials') }}</el-button>
      </div>
    </div>

    <el-dialog v-model="dialogVisible" :title="editingId == null ? t('pages.remoteDesktop.addConnection') : t('pages.remoteDesktop.editConnectionTitle')" width="560px">
      <el-form label-width="108px">
        <el-form-item :label="t('pages.remoteDesktop.colName')">
          <el-input v-model="form.name" :placeholder="t('pages.remoteDesktop.namePlaceholder')" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.colGroup')">
          <el-select v-model="form.groupId" :placeholder="t('pages.remoteDesktop.groupPlaceholder')" class="full">
            <el-option :label="t('pages.remoteDesktop.ungroupedOption')" :value="0" />
            <el-option v-for="g in groups" :key="g.id" :label="g.name" :value="g.id" />
          </el-select>
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.hostLabel')">
          <el-input v-model="form.host" :placeholder="t('pages.remoteDesktop.hostPlaceholder')" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.colPort')">
          <el-input-number v-model="form.port" :min="1" :max="65535" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.colDomain')">
          <el-input v-model="form.domain" :placeholder="t('pages.remoteDesktop.domainPlaceholder')" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.colUserName')">
          <el-input v-model="form.userName" placeholder="administrator" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.passwordLabel')">
          <el-input
            v-model="form.passWord"
            type="password"
            show-password
            :placeholder="editingId == null ? t('pages.remoteDesktop.passwordPlaceholder') : t('pages.remoteDesktop.passwordKeep')"
          />
          <div class="field-hint">{{ t('pages.remoteDesktop.saveCredentialHint') }}</div>
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.credentialMode')">
          <el-select v-model="credentialMode" class="full">
            <el-option :label="t('pages.remoteDesktop.credentialModeSaved')" value="save" />
            <el-option :label="t('pages.remoteDesktop.credentialModeAsk')" value="ask" />
          </el-select>
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.favorites')">
          <el-checkbox v-model="form.favorite" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.colRemark')">
          <el-input v-model="form.remark" type="textarea" :rows="2" :placeholder="t('pages.remoteDesktop.remarkPlaceholder')" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogVisible = false">{{ t('pages.remoteDesktop.cancel') }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" :loading="saving" @click="saveConnection">{{ t('pages.remoteDesktop.save') }}</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="groupDialogVisible" :title="groupDialogTitle" width="360px">
      <el-form label-width="70px">
        <el-form-item :label="t('pages.remoteDesktop.colName')">
          <el-input v-model="groupForm.name" :placeholder="t('pages.remoteDesktop.groupNamePlaceholder')" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="groupDialogVisible = false">{{ t('pages.remoteDesktop.cancel') }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" @click="saveGroup">{{ t('pages.remoteDesktop.save') }}</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="importDialogVisible" :title="t('pages.remoteDesktop.importPreview')" width="620px">
      <div class="import-summary">
        <span>{{ t('pages.remoteDesktop.newCount', { p0: String(importRows.filter((r) => !r.conflict).length) }) }}</span>
        <span>{{ t('pages.remoteDesktop.conflictCount', { p0: String(importRows.filter((r) => r.conflict).length) }) }}</span>
      </div>
      <el-table :data="importRows" height="240px" stripe>
        <el-table-column width="44">
          <template #default="{ row }"><el-checkbox v-model="row.selected" /></template>
        </el-table-column>
        <el-table-column :label="t('pages.remoteDesktop.colName')" prop="name" min-width="120" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colHost')" prop="host" min-width="130" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colGroup')" prop="groupName" width="110" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colStatus')" width="90">
          <template #default="{ row }">{{ row.conflict ? t('pages.remoteDesktop.conflictOverwrite') : t('pages.remoteDesktop.newCount', { p0: '1' }) }}</template>
        </el-table-column>
      </el-table>
      <div class="dialog-section">
        <span class="dialog-label">{{ t('pages.remoteDesktop.importConflictPolicy') }}</span>
        <el-radio-group v-model="importConflictPolicy">
          <el-radio value="skip">{{ t('pages.remoteDesktop.conflictSkip') }}</el-radio>
          <el-radio value="overwrite">{{ t('pages.remoteDesktop.conflictOverwrite') }}</el-radio>
          <el-radio value="copy">{{ t('pages.remoteDesktop.conflictCopy') }}</el-radio>
        </el-radio-group>
      </div>
      <div class="dialog-section">
        <span class="dialog-label">{{ t('pages.remoteDesktop.groupMapping') }}</span>
        <el-select v-model="importGroupMapping" class="full">
          <el-option :label="t('pages.remoteDesktop.groupMatch')" value="match" />
          <el-option :label="t('pages.remoteDesktop.groupUngrouped')" value="ungrouped" />
        </el-select>
        <el-checkbox v-model="importIncludeGroups">{{ t('pages.remoteDesktop.includeGroupNames') }}</el-checkbox>
      </div>
      <template #footer>
        <el-button @click="importDialogVisible = false">{{ t('pages.remoteDesktop.cancel') }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" :loading="importing" @click="confirmImport">{{ t('pages.remoteDesktop.import') }}</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="exportDialogVisible" :title="t('pages.remoteDesktop.exportOptions')" width="460px">
      <div class="dialog-section">
        <span class="dialog-label">{{ t('pages.remoteDesktop.exportScope') }}</span>
        <el-select v-model="exportScope" class="full">
          <el-option :label="t('pages.remoteDesktop.scopeFiltered')" value="filtered" />
          <el-option :label="t('pages.remoteDesktop.scopeAll')" value="all" />
        </el-select>
      </div>
      <div class="dialog-section dialog-checks">
        <el-checkbox v-model="exportIncludeGroups">{{ t('pages.remoteDesktop.includeGroupNames') }}</el-checkbox>
        <el-checkbox v-model="exportIncludePassword">{{ t('pages.remoteDesktop.exportPassword') }}</el-checkbox>
      </div>
      <template #footer>
        <el-button @click="exportDialogVisible = false">{{ t('pages.remoteDesktop.cancel') }}</el-button>
        <el-button type="primary" :icon="Download" @click="confirmExport">{{ t('pages.remoteDesktop.export') }}</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="credentialDialogVisible" :title="t('pages.remoteDesktop.credentialsTitle')" width="520px">
      <el-table v-loading="credentialLoading" :data="credentials" height="280px" stripe :empty-text="t('pages.remoteDesktop.credentialsEmpty')">
        <el-table-column :label="t('pages.remoteDesktop.credentialTarget')" prop="target" min-width="180" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.credentialUser')" prop="userName" min-width="150" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colActions')" width="90">
          <template #default="{ row }">
            <el-button text type="danger" :icon="Delete" @click="clearCredential(row)">{{ t('pages.remoteDesktop.clearCredential') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.remote-desktop {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.toolbar-spacer {
  flex: 1;
}

.search {
  width: 300px;
  flex-shrink: 0;
}

.body {
  flex: 1;
  min-height: 0;
  display: flex;
  gap: 12px;
}

.group-panel {
  width: 230px;
  flex-shrink: 0;
  overflow: hidden;
  background: var(--el-bg-color-overlay);
  border-radius: 6px;
  padding: 6px;
  display: flex;
  flex-direction: column;
}

.group-fixed {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.group-scroll {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.group-item {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 8px;
  border-radius: 6px;
  cursor: pointer;
  font-size: var(--ydl-font-xs);
}

.group-item:hover {
  background: var(--el-fill-color-light);
}

.group-item.active {
  background: var(--el-color-primary-light-9);
  color: var(--el-color-primary);
}

.group-panel.is-compact {
  width: 210px;
}

.group-icon {
  width: 14px;
  height: 14px;
  flex-shrink: 0;
}

.group-label {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.group-count {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}

.group-menu {
  padding: 2px;
  height: auto;
}

.group-add {
  flex-shrink: 0;
  width: 100%;
  height: auto;
  min-height: 30px;
  justify-content: flex-start;
  padding: 6px 8px;
  margin-top: 4px;
  font-size: var(--ydl-font-xs);
  color: var(--el-color-primary);
  border-top: 1px solid var(--el-border-color-lighter);
}

.group-divider {
  height: 1px;
  background: var(--el-border-color-lighter);
  margin: 4px 2px;
}

.table-area {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.table-area > .el-table {
  flex: 1;
  min-width: 0;
}

.host-port {
  color: var(--el-text-color-secondary);
}

.status {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: var(--ydl-font-xs);
  white-space: nowrap;
}

.status-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--el-text-color-placeholder);
  flex-shrink: 0;
}

.status.is-reachable {
  color: var(--el-color-success);
}

.status.is-reachable .status-dot {
  background: var(--el-color-success);
}

.status.is-unreachable {
  color: var(--el-color-danger);
}

.status.is-unreachable .status-dot {
  background: var(--el-color-danger);
}

.card-view {
  flex: 1;
  min-width: 0;
  overflow: auto;
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
  align-content: start;
  gap: 12px;
}

.conn-card {
  cursor: default;
}

.card-head {
  display: flex;
  align-items: center;
  gap: 6px;
}

.card-name {
  font-weight: 500;
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.card-star {
  color: var(--el-color-warning);
}

.card-line {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  margin-top: 6px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.card-foot {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-top: 10px;
}

.full {
  width: 100%;
}

.field-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.4;
}

.dialog-section {
  display: flex;
  flex-direction: column;
  gap: 8px;
  margin-top: 14px;
}

.dialog-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.dialog-checks {
  gap: 10px;
}

.import-summary {
  display: flex;
  gap: 16px;
  margin-bottom: 10px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.statusbar {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.statusbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: 2px;
}

.statusbar-actions :deep(.el-button) {
  height: 24px;
  padding: 0 8px;
  font-size: var(--ydl-font-xs);
}
</style>
