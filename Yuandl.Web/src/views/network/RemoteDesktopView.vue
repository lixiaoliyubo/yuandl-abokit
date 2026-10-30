<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Delete, DocumentChecked, Download, Edit, Plus, Position, Upload } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import type { RdpConnectionDto, RdpConnectionGroupDto } from '@/types/host'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
defineOptions({ name: "management-remote-desktop" });

/**
 * 远程桌面连接
 * ----------------------------------------------------------------------------
 * 核心是分组 + 连接 CRUD + 搜索 + 导入/导出 JSON + mstsc 连接（cmdkey 保存凭据）。
 *
 * 🔴 持久化（README §6.47 D2 决策）：落**远程库** `RdpConnection_Info`（4 行真实配置）
 * 与 `RdpConnectionGroup_Info`（1 行），经宿主通用表桥接读写；不再用 `localStorage`。
 *
 * 🔴 加解密：`Host` / `UserName` / `PassWord` 三列在库里是 `EncodeHelper.DESEncrypt` 的
 * **密文**（旧 VM 写入前加密、读取后解密）。前端不自己实现 DES（密钥在宿主、算法要
 * 逐字节一致），统一走 `hostApi.des.encryptMany/decryptMany` 批量转换。
 * DES-CBC + 固定密钥/IV ⇒ 同一明文必得同一密文，故「只改名称」的编辑重加密后其余列字节不变。
 *
 * 差异说明：
 *   ① 搜索对解密后的 Name/Host/Remark/UserName 匹配，即修复后的语义；
 *   ② 分组上移/下移改为「按新显示序重排 Rank」并只提交变化的行；
 *   ③ 连接时非 3389 端口会在主机后附 `:端口`。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 「全部」伪分组 id */
const ALL_GROUPS = 0

const connections = ref<RdpConnectionDto[]>([])
const groups = ref<RdpConnectionGroupDto[]>([])
const selectedGroupId = ref<number>(ALL_GROUPS)
const keyword = ref('')
const loading = ref(false)
/** 表格勾选的连接（批量删除用，对应旧页 DataGrid.SelectedItems）。 */
const selectedConnections = ref<RdpConnectionDto[]>([])

const dialogVisible = ref(false)
const editingId = ref<number | null>(null)
const form = ref({
  name: '',
  groupId: 0,
  remark: '',
  host: '',
  port: 3389,
  domain: '',
  userName: '',
  passWord: '',
})

const groupDialogVisible = ref(false)
const groupDialogTitle = ref(t('pages.remoteDesktop.addGroup'))
const groupForm = ref({ id: 0, name: '' })

/** 返回桥接层就绪的。 */
function bridgeReady(): boolean {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.remoteDesktop.bridgeUnavailable'))
    return false
  }
  return true
}

/** 从远程库加载分组与连接（三个密文列批量解密，共 3 次跨进程往返） */
async function loadData(): Promise<void> {
  loading.value = true
  try {
    const [groupRows, connRows] = await Promise.all([
      hostApi.data.list<RdpConnectionGroupDto>(APP_TABLES.rdpConnectionGroup),
      hostApi.data.list<RdpConnectionDto>(APP_TABLES.rdpConnection),
    ])

    // 旧 `LoadGroups`：OrderByDescending(Rank)
    groups.value = [...groupRows].sort((a, b) => b.rank - a.rank || a.id - b.id)

    const [hosts, users, passwords] = await Promise.all([
      hostApi.des.decryptMany(connRows.map((r) => r.host ?? '')),
      hostApi.des.decryptMany(connRows.map((r) => r.userName ?? '')),
      hostApi.des.decryptMany(connRows.map((r) => r.passWord ?? '')),
    ])

    connections.value = connRows.map((row, index) => ({
      ...row,
      host: hosts[index] ?? row.host,
      userName: users[index] ?? row.userName,
      passWord: passwords[index] ?? row.passWord,
    }))
  } catch (cause: unknown) {
    connections.value = []
    groups.value = []
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.loadConnections')))
  } finally {
    loading.value = false
  }
}

const groupName = (id: number): string => groups.value.find((g) => g.id === id)?.name ?? ''

const filteredConnections = computed(() => {
  const q = keyword.value.trim().toLowerCase()
  let list = connections.value
  if (selectedGroupId.value !== ALL_GROUPS) {
    list = list.filter((c) => c.groupId === selectedGroupId.value)
  }
  if (q) {
    list = list.filter(
      (c) =>
        c.name.toLowerCase().includes(q) ||
        c.host.toLowerCase().includes(q) ||
        c.remark.toLowerCase().includes(q) ||
        c.userName.toLowerCase().includes(q),
    )
  }
  return list
})

/* -------------------- 连接 CRUD -------------------- */

function openAdd(): void {
  editingId.value = null
  form.value = {
    name: '',
    groupId: selectedGroupId.value === ALL_GROUPS ? (groups.value[0]?.id ?? 0) : selectedGroupId.value,
    remark: '',
    host: '',
    port: 3389,
    domain: '',
    userName: 'administrator',
    passWord: '',
  }
  dialogVisible.value = true
}

/** 打开编辑。 */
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
    passWord: row.passWord ?? '',
  }
  dialogVisible.value = true
}

/** 保存连接。 */
async function saveConnection(): Promise<void> {
  if (!form.value.name.trim() || !form.value.host.trim()) {
    ElMessage.warning(t('pages.remoteDesktop.needNameAndHost'))
    return
  }

  // 远程列几乎全为 NOT NULL → 空串而非 null（Port 用 3389 兜底）
  const payload = {
    name: form.value.name.trim(),
    groupId: form.value.groupId,
    remark: form.value.remark.trim(),
    port: form.value.port || 3389,
    domain: form.value.domain.trim(),
  }

  try {
    const [host, userName, passWord] = await hostApi.des.encryptMany([
      form.value.host.trim(),
      form.value.userName.trim(),
      form.value.passWord,
    ])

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
    ElMessage.error(describeDataError(cause, editingId.value == null ? t('pages.remoteDesktop.addConnection') : t('pages.remoteDesktop.saveConnection')))
  }
}

/** 删除连接。 */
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
    await loadData()
    ElMessage.success(t('pages.remoteDesktop.deleteOk'))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.deleteConnection')))
  }
}

/**
 * 批量删除勾选的连接（补齐旧页 `OnDelete`：DataGrid 多选 + 二次确认 + 按 ID 集合批量删）。
 */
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
    selectedConnections.value = []
    await loadData()
    ElMessage.success(t('pages.remoteDesktop.deleted', { p0: ids.length }))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.batchDelete')))
  }
}

/** 响应选中项改变事件。 */
function onSelectionChange(rows: RdpConnectionDto[]): void {
  selectedConnections.value = rows
}

/** 连接远程桌面（cmdkey 存凭据 + mstsc 都在宿主侧；此处传解密后的明文） */
async function connect(row: RdpConnectionDto): Promise<void> {
  if (!bridgeReady()) return
  const host = row.port && row.port !== 3389 ? `${row.host}:${row.port}` : row.host
  try {
    await hostApi.native.connectRdp(host, row.userName, row.passWord)
    ElMessage.success(t('pages.remoteDesktop.connecting', { p0: host }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.connectFailed', { p0: formatHostError(cause) }))
  }
}

/** 操作列下拉：连接 / 编辑 / 删除 */
function onRowCommand(command: string, row: RdpConnectionDto): void {
  switch (command) {
    case 'connect':
      void connect(row)
      break
    case 'edit':
      openEdit(row)
      break
    case 'delete':
      void deleteConnection(row)
      break
  }
}

/* -------------------- 分组 -------------------- */

function openAddGroup(): void {
  groupDialogTitle.value = t('pages.remoteDesktop.addGroup')
  groupForm.value = { id: 0, name: '' }
  groupDialogVisible.value = true
}

/** 打开重命名分组。 */
function openRenameGroup(group: RdpConnectionGroupDto): void {
  groupDialogTitle.value = t('pages.remoteDesktop.renameGroup')
  groupForm.value = { id: group.id, name: group.name }
  groupDialogVisible.value = true
}

/** 保存分组。 */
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

/** 删除分组。 */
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
    await hostApi.data.remove(APP_TABLES.rdpConnectionGroup, group.id)
    if (selectedGroupId.value === group.id) selectedGroupId.value = ALL_GROUPS
    await loadData()
    ElMessage.success(t('pages.remoteDesktop.deleteOk'))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.remoteDesktop.deleteGroup')))
  }
}

/** 上移/下移分组：本地调换位置后按新显示序重排 `Rank`，只提交真正变化的行 */
async function moveGroup(index: number, delta: number): Promise<void> {
  const target = index + delta
  if (target < 0 || target >= groups.value.length) return

  const reordered = [...groups.value]
  const [moved] = reordered.splice(index, 1)
  reordered.splice(target, 0, moved)

  // 显示序为 Rank 递减 → 第 i 位的 Rank = 总数 - i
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

/* -------------------- 导入 / 导出 -------------------- */

/**
 * 导出当前筛选出的连接为 JSON。
 *
 * 导出格式与旧数据兼容：`Host` / `UserName` / `PassWord` **以密文导出**，
 * 键名用 C# 属性名 **PascalCase**、
 * 顺序为「基类审计列在前、派生列在后」、缩进 2 空格；`GroupName` 是 SqlSugar 的
 * `IsIgnore`（不是 STJ 的忽略），序列化成 `null`，一并保留。
 * 这样导出的文件能被本页原样导回。
 */
async function exportConnections(): Promise<void> {
  if (!bridgeReady()) return
  const rows = filteredConnections.value
  if (rows.length === 0) {
    ElMessage.warning(t('pages.remoteDesktop.nothingToExport'))
    return
  }

  try {
    const pick = await hostApi.file.pickSave({
      title: t('pages.remoteDesktop.exportConnections'),
      filter: 'JSON files (*.json)|*.json|All files (*.*)|*.*',
      fileName: 'rdp_connections.json',
    })
    if (pick.canceled || !pick.path) return

    const [hosts, users, passwords] = await Promise.all([
      hostApi.des.encryptMany(rows.map((r) => r.host ?? '')),
      hostApi.des.encryptMany(rows.map((r) => r.userName ?? '')),
      hostApi.des.encryptMany(rows.map((r) => r.passWord ?? '')),
    ])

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
      PassWord: passwords[i] ?? '',
      GroupName: null,
    }))

    await hostApi.file.writeText(pick.path, JSON.stringify(payload, null, 2))
    ElMessage.success(t('pages.remoteDesktop.exported', { p0: payload.length }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.exportFailed', { p0: formatHostError(cause) }))
  }
}

/** 导入连接（清空主键与时间，密文原样入库） */
async function importConnections(): Promise<void> {
  if (!bridgeReady()) return

  try {
    const pick = await hostApi.file.pickOpen({
      title: t('pages.remoteDesktop.importConnections'),
      filter: 'JSON files (*.json)|*.json|All files (*.*)|*.*',
    })
    const path = pick.paths?.[0]
    if (pick.canceled || !path) return

    const file = await hostApi.file.readText(path)
    const parsed: unknown = JSON.parse(file.text ?? '[]')
    if (!Array.isArray(parsed) || parsed.length === 0) {
      ElMessage.warning(t('pages.remoteDesktop.noValidConnections'))
      return
    }

    const now = nowLocalIso()
    const rows = (parsed as Record<string, unknown>[]).map((raw) => ({
      Id: 0,
      CreateTime: now,
      ModifyTime: now,
      Name: String(raw.Name ?? ''),
      GroupId: Number(raw.GroupId ?? 0),
      Remark: String(raw.Remark ?? ''),
      Host: String(raw.Host ?? ''),
      Port: Number(raw.Port ?? 3389) || 3389,
      Domain: String(raw.Domain ?? ''),
      UserName: String(raw.UserName ?? ''),
      PassWord: String(raw.PassWord ?? ''),
    }))

    const inserted = await hostApi.data.insertMany(APP_TABLES.rdpConnection, rows)
    await loadData()
    ElMessage.success(t('pages.remoteDesktop.imported', { p0: inserted }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.remoteDesktop.importFailed', { p0: formatHostError(cause) }))
  }
}

onMounted(() => {
  void loadData()
})
</script>

<template>
  <div class="remote-desktop">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" :icon="Plus" @click="openAdd">{{ t('pages.remoteDesktop.addConnection') }}</el-button>
        <el-button :icon="Plus" @click="openAddGroup">{{ t('pages.remoteDesktop.addGroup') }}</el-button>
        <el-button
          type="danger"
          :disabled="selectedConnections.length === 0"
          :icon="Delete"
          @click="deleteSelected"
        >{{ t('pages.remoteDesktop.batchDelete') }}{{ selectedConnections.length > 0 ? `（${selectedConnections.length}）` : '' }}
        </el-button>
        <el-button :icon="Download" @click="exportConnections">{{ t('pages.remoteDesktop.export') }}</el-button>
        <el-button :icon="Upload" @click="importConnections">{{ t('pages.remoteDesktop.import') }}</el-button>
        <el-input v-model="keyword" :placeholder="t('pages.remoteDesktop.searchPlaceholder')" clearable class="search" />
      </div>
    </el-card>

    <div class="body">
      <!-- 分组列表（原生侧边导航由宿主负责，这里只是本页的筛选维度） -->
      <div class="group-panel">
        <div
          class="group-item"
          :class="{ active: selectedGroupId === ALL_GROUPS }"
          @click="selectedGroupId = ALL_GROUPS"
        >
          <span class="group-label">{{ t('pages.remoteDesktop.all') }}</span>
          <span class="group-count">{{ connections.length }}</span>
        </div>
        <div
          v-for="(g, i) in groups"
          :key="g.id"
          class="group-item"
          :class="{ active: selectedGroupId === g.id }"
          @click="selectedGroupId = g.id"
        >
          <span class="group-label">{{ g.name || t('pages.remoteDesktop.unnamed') }}</span>
          <span class="group-count">{{ connections.filter((c) => c.groupId === g.id).length }}</span>
          <span class="group-ops">
            <el-button size="small" text :disabled="i === 0" @click.stop="moveGroup(i, -1)">↑</el-button>
            <el-button
              size="small"
              text
              :disabled="i === groups.length - 1"
              @click.stop="moveGroup(i, 1)"
            >
              ↓
            </el-button>
            <el-button size="small" text @click.stop="openRenameGroup(g)">{{ t('pages.remoteDesktop.rename') }}</el-button>
            <el-button size="small" text type="danger" :icon="Delete" @click.stop="deleteGroup(g)">{{ t('pages.remoteDesktop.delete') }}</el-button>
          </span>
        </div>
        <el-empty v-if="groups.length === 0" :image-size="40" :description="t('pages.remoteDesktop.noGroups')" />
      </div>

      <el-table
        v-loading="loading"
        :data="filteredConnections"
        size="small"
        border
        height="100%"
        :empty-text="t('pages.remoteDesktop.noConnections')"
        row-key="id"
        @selection-change="onSelectionChange"
      >
        <el-table-column type="selection" width="46" />
        <el-table-column :label="t('pages.remoteDesktop.colName')" prop="name" width="150" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colGroup')" width="120" show-overflow-tooltip>
          <template #default="{ row }">{{ groupName(row.groupId) || t('pages.remoteDesktop.ungroupedOption') }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.remoteDesktop.colHost')" prop="host" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colPort')" prop="port" width="70" />
        <el-table-column :label="t('pages.remoteDesktop.colDomain')" prop="domain" width="110" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colUserName')" prop="userName" width="130" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colRemark')" prop="remark" show-overflow-tooltip />
        <el-table-column :label="t('pages.remoteDesktop.colActions')" width="110" fixed="right">
          <template #default="{ row }">
            <RowActionMenu
              :items="[
                { command: 'connect', label: t('pages.remoteDesktop.cmdConnect'), icon: Position },
                { command: 'edit', label: t('pages.remoteDesktop.cmdEdit'), icon: Edit },
                { command: 'delete', label: t('pages.remoteDesktop.delete'), icon: Delete, danger: true, divided: true },
              ]"
              @command="(c: string) => onRowCommand(c, row)"
            />
          </template>
        </el-table-column>
      </el-table>
    </div>

    <el-dialog v-model="dialogVisible" :title="editingId == null ? t('pages.remoteDesktop.addConnection') : t('pages.remoteDesktop.editConnectionTitle')" width="520px">
      <el-form label-width="80px">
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
          <el-input v-model="form.passWord" type="password" show-password :placeholder="t('pages.remoteDesktop.passwordPlaceholder')" />
        </el-form-item>
        <el-form-item :label="t('pages.remoteDesktop.colRemark')">
          <el-input v-model="form.remark" type="textarea" :rows="2" :placeholder="t('pages.remoteDesktop.remarkPlaceholder')" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogVisible = false">{{ t('pages.remoteDesktop.cancel') }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" @click="saveConnection">{{ t('pages.remoteDesktop.save') }}</el-button>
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
}

.search {
  flex: 1;
  max-width: 320px;
  margin-left: auto;
}

.body {
  flex: 1;
  min-height: 0;
  display: flex;
  gap: 12px;
}

.group-panel {
  width: 220px;
  flex-shrink: 0;
  overflow: auto;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: 6px;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.group-item {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 4px 8px;
  border-radius: 4px;
  cursor: pointer;
  font-size: var(--yd-font-xs);
}

.group-item:hover {
  background: var(--el-fill-color-light);
}

.group-item.active {
  background: var(--el-color-primary-light-9);
  color: var(--el-color-primary);
}

.group-label {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.group-count {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.group-ops {
  display: none;
  align-items: center;
}

.group-item:hover .group-ops {
  display: inline-flex;
}

.group-item:hover .group-count {
  display: none;
}

.full {
  width: 100%;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.body > .el-table {
  flex: 1;
  min-width: 0;
}
</style>
