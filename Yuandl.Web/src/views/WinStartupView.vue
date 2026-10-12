<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Delete, Edit, FolderOpened, InfoFilled, Position, SetUp } from '@element-plus/icons-vue'
import FileIcon from '@/components/FileIcon.vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { preloadFileIcons, retryFileIcons } from '@/composables/useFileIcons'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { FileDetails, StartupItem } from '@/types/host'

/**
 * Windows 启动项管理
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/WinStartupPage`（VM 527 行 + StartupManager 1051 行）。
 * 核心是注册表 Run 键 + StartupApproved 键读写 → 走桥接（`native.ListStartupItems` 等）。
 * 简化：只做注册表启动项，跳过启动文件夹/任务计划/启动耗时评估等高级功能
 * （启动文件夹部分见 README 登记；本条与旧「简化」说明保持一致）。
 *
 * 本轮（#155）补齐旧页缺失的 6 项交互：
 *   浏览选程序、编辑启动项、打开所在注册表、打开所在文件位置、打开文件属性、文件详细信息。
 *   前两项对应旧 `OnBrowseFileButton` / `OnModifyStartupItem`，后四项对应旧右键菜单四连。
 *
 * 图标列/详情图标（旧 `WinStartupPage.xaml` 的 `Image Source="{Binding Icon}"`，
 * 24px 列内 + 50px 详情）：图标像素取**启动程序 exe 的图标** ——
 * 旧版是 `StartupManager` 里 `_appInfoHelper.GetIcon(item.Path)`，这里同一来源
 * （宿主随列表返回的 `path`），改走 `native.GetFileIcons` 批量通道（见 `useFileIcons`）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const items = ref<StartupItem[]>([])
const loading = ref(false)

/** 添加/编辑对话框共用一份表单（编辑时 mode='edit'）。 */
const dialogVisible = ref(false)
const dialogMode = ref<'add' | 'edit'>('add')
const form = ref({ name: '', path: '', arguments: '', allUsers: false })
/** 编辑态的原始条目（用于定位要删除的注册表值）。 */
const editing = ref<StartupItem | null>(null)

/** 文件详细信息对话框 */
const detailsVisible = ref(false)
const details = ref<FileDetails | null>(null)
const detailsLoading = ref(false)
/** 详情对话框对应的启动项（用于显示程序图标与名称） */
const detailsItem = ref<StartupItem | null>(null)

const dialogTitle = computed(() => (dialogMode.value === 'add' ? '添加启动项' : '修改启动项'))

async function refresh(): Promise<void> {
  if (!nativeBridgeAvailable) return
  loading.value = true
  try {
    const list = await hostApi.native.listStartupItems()
    items.value = list
    // 图标是列表的装饰信息：放行上轮失败的路径，并主动批量预取（不等模板逐行入队）
    retryFileIcons()
    preloadFileIcons(list.map((item) => item.path))
  } catch (cause: unknown) {
    ElMessage.error(`刷新失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    loading.value = false
  }
}

onMounted(refresh)

function openAdd(): void {
  dialogMode.value = 'add'
  editing.value = null
  form.value = { name: '', path: '', arguments: '', allUsers: false }
  dialogVisible.value = true
}

/**
 * 打开编辑对话框。
 * 预填时把注册表值数据（完整命令行）拆成「程序路径」+「启动参数」两段 ——
 * 旧实现直接整条命令行当作参数回填，保存后会拼出重复路径（见 `ModifyStartupItem` 注释）。
 */
function openEdit(row: StartupItem): void {
  dialogMode.value = 'edit'
  editing.value = row
  form.value = {
    name: row.name,
    path: row.path,
    arguments: extractArguments(row.command, row.path),
    allUsers: row.allUsers,
  }
  dialogVisible.value = true
}

/** 从完整命令行里剥掉已解析出的路径前缀，剩下的即启动参数。 */
function extractArguments(command: string, path: string): string {
  const trimmed = command.trim()
  if (trimmed.startsWith('"')) {
    const closing = trimmed.indexOf('"', 1)
    return closing >= 0 ? trimmed.slice(closing + 1).trim() : ''
  }
  return trimmed.toLowerCase().startsWith(path.toLowerCase()) ? trimmed.slice(path.length).trim() : ''
}

/** 「浏览...」——转录旧 `OnBrowseFileButton`：选程序后回填路径，并自动带出去扩展名的名称。 */
async function onBrowse(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择启动程序',
      filter: '可执行文件(*.exe)|*.exe|DLL文件(*.dll)|*.dll|批处理文件(*.bat;*.cmd)|*.bat;*.cmd|快捷方式(*.lnk)|*.lnk|所有文件(*.*)|*.*',
    })
    const pickedPath = picked.paths[0]
    if (!picked.canceled && pickedPath) {
      form.value.path = pickedPath
      const fileName = pickedPath.split(/[\\/]/).pop() ?? ''
      const dot = fileName.lastIndexOf('.')
      form.value.name = dot > 0 ? fileName.slice(0, dot) : fileName
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择文件失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onSubmit(): Promise<void> {
  if (!form.value.name || !form.value.path) {
    ElMessage.warning('请输入名称和程序路径')
    return
  }
  try {
    if (dialogMode.value === 'add') {
      await hostApi.native.addStartupItem(form.value.name, buildCommandLine(), form.value.allUsers)
      ElMessage.success(`启动项「${form.value.name}」添加成功`)
    } else if (editing.value) {
      const row = editing.value
      await hostApi.native.modifyStartupItem({
        oldName: row.name,
        oldAllUsers: row.allUsers,
        oldRegistryPath: row.registryPath,
        enabled: row.enabled,
        newName: form.value.name,
        newPath: form.value.path,
        newArguments: form.value.arguments,
        newAllUsers: form.value.allUsers,
      })
      ElMessage.success(`启动项「${row.name}」已修改为「${form.value.name}」`)
    }
    dialogVisible.value = false
    await refresh()
  } catch (cause: unknown) {
    ElMessage.error(`${dialogMode.value === 'add' ? '添加' : '修改'}失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 拼命令行：路径含空格加引号（与桥接侧 `BuildStartupCommandLine` 同规则）。 */
function buildCommandLine(): string {
  const quoted = form.value.path.includes(' ') ? `"${form.value.path}"` : form.value.path
  return form.value.arguments ? `${quoted} ${form.value.arguments}` : quoted
}

async function onDelete(item: StartupItem): Promise<void> {
  try {
    await ElMessageBox.confirm(`确定删除启动项「${item.name}」？`, '删除确认', { type: 'warning' })
  } catch {
    return
  }
  try {
    await hostApi.native.deleteStartupItem(item.name, item.allUsers)
    ElMessage.success(`启动项「${item.name}」删除成功`)
    await refresh()
  } catch (cause: unknown) {
    ElMessage.error(`删除失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function onToggle(item: StartupItem): Promise<void> {
  try {
    await hostApi.native.setStartupEnabled(item.name, item.allUsers, item.enabled)
  } catch (cause: unknown) {
    ElMessage.error(`设置失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 「打开所在注册表」——桥接写 regedit LastKey 后启动 regedit 定位。 */
async function onOpenRegistry(item: StartupItem): Promise<void> {
  const hive = item.allUsers ? 'HKEY_LOCAL_MACHINE' : 'HKEY_CURRENT_USER'
  try {
    await hostApi.native.openRegistryLocation(`${hive}\\${item.registryPath}`)
    ElMessage.success('已打开注册表并定位到该项')
  } catch (cause: unknown) {
    ElMessage.error(`打开注册表失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 「打开所在文件位置」—— explorer /select 选中该程序文件。 */
async function onOpenFileLocation(item: StartupItem): Promise<void> {
  try {
    await hostApi.native.revealInExplorer(item.path)
  } catch (cause: unknown) {
    ElMessage.error(`打开文件位置失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 「打开文件属性」—— Shell 属性对话框，COM 失败由宿主降级 explorer /select。 */
async function onOpenFileProperties(item: StartupItem): Promise<void> {
  try {
    const r = await hostApi.native.showFileProperties(item.path)
    if (r.fallback) {
      ElMessage.warning('无法通过 COM 打开属性窗口，已改用资源管理器定位该文件')
    }
  } catch (cause: unknown) {
    ElMessage.error(`打开文件属性失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 「文件详细信息」——读 FileVersionInfo / FileInfo 后弹只读面板。 */
async function onShowDetails(item: StartupItem): Promise<void> {
  detailsVisible.value = true
  detailsLoading.value = true
  details.value = null
  detailsItem.value = item
  try {
    details.value = await hostApi.native.getFileDetails(item.path)
  } catch (cause: unknown) {
    detailsVisible.value = false
    ElMessage.error(`读取文件详细信息失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    detailsLoading.value = false
  }
}

/** 「更多」下拉的分发（与 PortManagerView 同款写法）。 */
async function onMore(command: string, row: StartupItem): Promise<void> {
  switch (command) {
    case 'edit':
      openEdit(row)
      break
    case 'registry':
      await onOpenRegistry(row)
      break
    case 'location':
      await onOpenFileLocation(row)
      break
    case 'properties':
      await onOpenFileProperties(row)
      break
    case 'details':
      await onShowDetails(row)
      break
    case 'delete':
      await onDelete(row)
      break
    default:
      break
  }
}

/** 详情面板的行定义（顺序与旧对话框一致）。 */
function detailRows(d: FileDetails): Array<[string, string]> {
  return [
    ['文件类型', d.fileType],
    ['产品名称', d.productName],
    ['版权', d.legalCopyright],
    ['描述', d.description],
    ['语言', d.language],
    ['大小', d.size],
    ['文件版本', d.fileVersion],
    ['产品版本', d.productVersion],
    ['原始文件名', d.originalFilename],
    ['位置', d.location],
    ['创建时间', d.creationTime],
    ['修改时间', d.lastWriteTime],
    ['访问时间', d.lastAccessTime],
    ['只读', d.isReadOnly ? '是' : '否'],
  ]
}
</script>

<template>
  <div class="win-startup">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" @click="openAdd">添加启动项</el-button>
        <el-button :loading="loading" @click="refresh">刷新</el-button>
      </div>
    </el-card>

    <el-table :data="items" size="small" border height="100%">
      <!-- 图标列 56px：与进程管理/软件管理同宽（项目内既有先例）。
           图标来源 = 启动程序 exe 的图标（旧的 Image Source="{Binding Icon}"） -->
      <el-table-column label="图标" width="56" align="center">
        <template #default="{ row }">
          <FileIcon :source="row.path" />
        </template>
      </el-table-column>
      <el-table-column label="名称" prop="name" min-width="180" show-overflow-tooltip />
      <el-table-column label="命令" prop="command" min-width="280" show-overflow-tooltip />
      <el-table-column label="范围" width="100">
        <template #default="{ row }">{{ row.allUsers ? '所有用户' : '当前用户' }}</template>
      </el-table-column>
      <el-table-column label="启用" width="80">
        <template #default="{ row }">
          <el-switch v-model="row.enabled" @change="onToggle(row)" />
        </template>
      </el-table-column>
      <el-table-column label="操作" width="110" fixed="right">
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              { command: 'edit', label: '编辑', icon: Edit },
              { command: 'registry', label: '打开所在注册表', icon: SetUp },
              { command: 'location', label: '打开所在文件位置', icon: Position },
              { command: 'properties', label: '打开文件属性', icon: FolderOpened },
              { command: 'details', label: '文件详细信息', icon: InfoFilled },
              { command: 'delete', label: '删除', icon: Delete, danger: true, divided: true },
            ]"
            @command="(c: string) => onMore(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <el-dialog v-model="dialogVisible" :title="dialogTitle" width="560px">
      <el-form label-width="90px">
        <el-form-item label="名称">
          <el-input v-model="form.name" placeholder="启动项名称" />
        </el-form-item>
        <el-form-item label="程序路径">
          <div class="path-row">
            <el-input v-model="form.path" placeholder="完整程序路径，如 C:\path\app.exe" />
            <el-button @click="onBrowse">浏览...</el-button>
          </div>
        </el-form-item>
        <el-form-item label="启动参数">
          <el-input v-model="form.arguments" placeholder="可留空，如 -arg1 -arg2" />
        </el-form-item>
        <el-form-item label="范围">
          <el-checkbox v-model="form.allUsers">所有用户（HKLM）</el-checkbox>
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="dialogVisible = false">取消</el-button>
        <el-button type="primary" @click="onSubmit">{{ dialogMode === 'add' ? '确定' : '保存' }}</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="detailsVisible" title="启动项详细信息" width="620px">
      <!-- 程序图标 + 名称（旧版详情区左侧是一张 50×50 的 Icon） -->
      <div v-if="detailsItem" class="details-head">
        <FileIcon :source="detailsItem.path" :size="40" />
        <div class="details-head-text">
          <div class="details-head-name">{{ detailsItem.name }}</div>
          <div class="details-head-path">{{ detailsItem.path }}</div>
        </div>
      </div>
      <div v-loading="detailsLoading" class="details">
        <template v-if="details">
          <div v-for="[label, value] in detailRows(details)" :key="label" class="detail-row">
            <span class="detail-label">{{ label }}</span>
            <span class="detail-value">{{ value || '—' }}</span>
          </div>
        </template>
      </div>
      <template #footer>
        <el-button type="primary" @click="detailsVisible = false">确定</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.win-startup {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  gap: 8px;
}

.path-row {
  display: flex;
  gap: 8px;
  width: 100%;
}

.details {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-height: 120px;
}

/* 详情头部：程序图标 + 名称/路径（只用极浅底色差区分，与全局区域口径一致） */
.details-head {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 10px;
  margin-bottom: 8px;
  background: var(--el-fill-color-lighter);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.details-head-text {
  min-width: 0;
}

.details-head-name {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.details-head-path {
  font-size: 12px;
  color: var(--el-text-color-secondary);
  word-break: break-all;
}

.detail-row {
  display: flex;
  gap: 12px;
  padding: 4px 0;
  border-bottom: 1px solid var(--el-border-color-lighter);
  font-size: 13px;
}

.detail-label {
  flex: 0 0 84px;
  color: var(--el-text-color-secondary);
}

.detail-value {
  flex: 1;
  word-break: break-all;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.win-startup > .el-table {
  flex: 1;
  min-height: 0;
}
</style>
