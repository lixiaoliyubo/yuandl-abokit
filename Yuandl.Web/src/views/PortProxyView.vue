<script setup lang="ts">
import { nextTick, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Delete, Edit, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { HostCallError, hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import { HostMessageNames, type PortProxyLogPayload } from '@/api/messages'
import type { PortProxyRuleDto, PortProxyValidateCode } from '@/types/host'
import RowActionMenu from '@/components/RowActionMenu.vue'

/**
 * 端口转发
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Debugging/PortProxyPage`（XAML 182 行 +
 * `PortProxyPageViewModel` 348 行 + `PortForwardingService` 218 行）。
 *
 * 布局与旧版 XAML 一一对应：
 *   第 1 行 = 添加 / 刷新
 *   第 2 行 = 规则表格（本地端口/远程主机/远程端口/备注/状态/操作）
 *   第 3 行 = 「连接日志」（清除按钮 + 可编辑的多行文本框，高 150）
 * 「操作」列 = 启停按钮（启动/停止/已禁用）+ 编辑 + 删除；新增与编辑共用同一个对话框。
 *
 * 几条必须记住的旧版事实（详见 README §6.46 差异表）：
 *  1. 规则落宿主侧 SQLite（`mydatabase.db` 的 `PortProxy` 表），本页只持镜像；
 *  2. **离开页面不会停转发**（旧版 `Destroy` 只退订事件），故卸载时只回收规则库句柄；
 *  3. 日志行由本页拼时间戳：`[HH:mm:ss.fff] [id] {正文}`（正文由宿主经
 *     `portproxy.log` 回推）；
 *  4. 日志框可编辑，但旧版 `AppendLog` 每次都用内部 `StringBuilder` 覆写
 *     `LogContent` —— 用户手改的内容会被下一行日志冲掉，本页保持同样行为；
 *  5. `OnToggle` 对 `IsEnabled=false` 的规则**直接 return**（按钮在 UI 上也是禁用的）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 对话框模式（旧版「添加」与「编辑」共用同一块 `DialogContent`） */
type DialogMode = 'add' | 'edit'

const state = reactive({
  rules: [] as PortProxyRuleDto[],
  dialogVisible: false,
  dialogMode: 'add' as DialogMode,
  /** 对话框里的表单（对应旧版 VM 的 `Model`） */
  form: {
    id: 0,
    localPort: '',
    remoteHost: '',
    remotePort: '',
    remark: '',
    isEnabled: true,
  },
  /** 日志框内容（可编辑；重演旧版「内部缓冲覆写」行为） */
  logContent: '',
  /** 正在启停的规则 ID（防重复点击） */
  togglingId: null as number | null,
})

/**
 * 日志的内部缓冲。
 *
 * 旧版是 `StringBuilder _logBuilder` + `LogContent` 两套：每次追加都用缓冲
 * 覆写显示文本，因此用户的手工编辑会被下一行日志冲掉。这里保持同样行为。
 */
let logBuffer = ''

/** 日志框 DOM 引用（`el-input` 的 textarea 需要经组件的 `textarea` 拿） */
const logBox = ref<{ textarea?: HTMLTextAreaElement } | null>(null)

/** 消息订阅的解绑函数（不解绑会导致重进页面时同一条消息被投递多次） */
let unsubscribeLog: (() => void) | null = null

/** 旧版 `AppendLog`：`[HH:mm:ss.fff] [{id}] {message}` + 换行 */
function appendLog(id: number, message: string): void {
  logBuffer += `[${timestamp()}] [${id}] ${message}\n`
  state.logContent = logBuffer
  void nextTick(() => {
    // 旧版 `OnTextChanged` 里 `ScrollToEnd()`
    const box = logBox.value?.textarea
    if (box) box.scrollTop = box.scrollHeight
  })
}

/** `HH:mm:ss.fff`（旧版 `DateTime.Now:HH:mm:ss.fff`） */
function timestamp(): string {
  const now = new Date()
  const pad = (value: number, width = 2): string => String(value).padStart(width, '0')
  return (
    `${pad(now.getHours())}:${pad(now.getMinutes())}:${pad(now.getSeconds())}` +
    `.${pad(now.getMilliseconds(), 3)}`
  )
}

/** 旧版 `OnReload`：取全部规则（运行态由宿主给出） */
async function reload(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const result = await hostApi.portProxy.list()
    state.rules = result.rules ?? []
  } catch (cause: unknown) {
    ElMessage.error(`加载转发规则失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 旧版 `OnClearLogs` */
function clearLogs(): void {
  logBuffer = ''
  state.logContent = ''
}

onMounted(async () => {
  unsubscribeLog = onHostEvent<PortProxyLogPayload>(HostMessageNames.PortProxyLog, (payload) => {
    if (payload) {
      appendLog(payload.id, payload.message)
    }
  })
  await reload()
})

onBeforeUnmount(() => {
  unsubscribeLog?.()
  unsubscribeLog = null
  // 只回收规则库句柄；**不停转发**（旧版离开页面后转发继续跑）
  if (nativeBridgeAvailable) void hostApi.portProxy.reset()
})

// ---------------------------------------------------------------------------
// 状态与按钮文案（旧版 XAML 的 DataTrigger）
// ---------------------------------------------------------------------------

/** 状态列文案：已禁用 / 运行中 / 已停止 */
function statusText(row: PortProxyRuleDto): string {
  if (!row.isEnabled) return '已禁用'
  return row.running ? '运行中' : '已停止'
}

/** 状态列颜色（旧版 Gray / Green / Red） */
function statusClass(row: PortProxyRuleDto): string {
  if (!row.isEnabled) return 'status-disabled'
  return row.running ? 'status-running' : 'status-stopped'
}

/** 启停按钮文案 */
function toggleText(row: PortProxyRuleDto): string {
  if (!row.isEnabled) return '已禁用'
  return row.running ? '停止' : '启动'
}

// ---------------------------------------------------------------------------
// 增删改
// ---------------------------------------------------------------------------

/** 旧版 `OnAdd`：先 `Model = new PortProxyItem()` 再弹框 */
function openAdd(): void {
  state.dialogMode = 'add'
  state.form = { id: 0, localPort: '', remoteHost: '', remotePort: '', remark: '', isEnabled: true }
  state.dialogVisible = true
}

/** 旧版 `OnEdit` */
function openEdit(row: PortProxyRuleDto): void {
  state.dialogMode = 'edit'
  state.form = {
    id: row.id,
    localPort: row.localPort,
    remoteHost: row.remoteHost,
    remotePort: row.remotePort,
    remark: row.remark ?? '',
    isEnabled: row.isEnabled,
  }
  state.dialogVisible = true
}

/**
 * 保存对话框。
 *
 * 校验由宿主做（旧版在 VM 里），失败回错误码；话术在此复述。
 * 差异：旧版校验失败时对话框已经关掉了，用户只能重开；本页**保持对话框打开**，
 * 便于就地修改（见 README §6.46 差异表）。
 */
async function submitDialog(): Promise<void> {
  const { form } = state
  try {
    if (state.dialogMode === 'add') {
      await hostApi.portProxy.add(
        form.localPort,
        form.remoteHost,
        form.remotePort,
        form.remark,
        form.isEnabled,
      )
      ElMessage.success('添加成功')
    } else {
      await hostApi.portProxy.save(
        form.id,
        form.localPort,
        form.remoteHost,
        form.remotePort,
        form.remark,
        form.isEnabled,
      )
      ElMessage.success('编辑成功')
    }

    state.dialogVisible = false
    await reload()
  } catch (cause: unknown) {
    ElMessage.warning(validateMessage(cause, form.localPort))
  }
}

/** 旧版 `ValidatePortProxyItem` 的四种提示 + 兜底 */
function validateMessage(cause: unknown, localPort: string): string {
  if (cause instanceof HostCallError) {
    const text = (cause as HostCallError).message
    switch (cause.code as PortProxyValidateCode) {
      case 'InvalidLocalPort':
        return '本地端口必须是1-65535之间的数字'
      case 'InvalidRemotePort':
        return '远程端口必须是1-65535之间的数字'
      case 'EmptyRemoteHost':
        return '远程主机不能为空'
      case 'DuplicateLocalPort':
        return `本地端口 ${localPort} 已被使用`
      case 'LocalPortInUse':
        return `本地端口 ${localPort} 已被其他程序占用`
      default:
        return text || '保存失败'
    }
  }
  return cause instanceof Error ? cause.message : String(cause)
}

/** 旧版 `OnRemove` */
async function removeRule(row: PortProxyRuleDto): Promise<void> {
  try {
    await ElMessageBox.confirm('确定要删除吗？', '删除提示', {
      confirmButtonText: '确定',
      cancelButtonText: '取消',
      type: 'warning',
    })
  } catch {
    return
  }

  try {
    await hostApi.portProxy.remove(row.id)
    await reload()
    ElMessage.success('删除成功')
  } catch (cause: unknown) {
    ElMessage.error(`删除失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 旧版 `OnToggle`：`IsEnabled=false` 直接返回；否则按当前运行态启停 */
async function toggle(row: PortProxyRuleDto): Promise<void> {
  if (!row.isEnabled) return
  if (state.togglingId === row.id) return

  state.togglingId = row.id
  try {
    if (row.running) {
      await hostApi.portProxy.stop(row.id)
      row.running = false
      appendLog(row.id, `${row.id}已停止`)
    } else {
      const result = await hostApi.portProxy.start(row.id)
      // 差异：旧版先写「已启动」再火忘式启动，端口被占时界面仍显示运行中；
      // 新版按宿主的真实结果定状态（失败原因已由宿主写进日志）。
      row.running = result.started
      appendLog(row.id, `${row.id}${result.started ? '已启动' : '启动失败'}`)
    }
  } catch (cause: unknown) {
    ElMessage.error(`操作失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    state.togglingId = null
  }
}

/** 操作列下拉：把 3 个按钮（启停/编辑/删除）收进一个「操作」菜单 */
function onRowCommand(command: string, row: PortProxyRuleDto): void {
  switch (command) {
    case 'toggle':
      void toggle(row)
      break
    case 'edit':
      openEdit(row)
      break
    case 'delete':
      void removeRule(row)
      break
  }
}
</script>

<template>
  <div class="port-proxy-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      title="宿主桥接不可用：端口转发需在桌面宿主中运行"
    />

    <!-- 第 1 行：工具栏 -->
    <div class="toolbar">
      <el-button type="primary" @click="openAdd">添加</el-button>
      <el-button type="warning" @click="reload">刷新</el-button>
    </div>

    <!-- 第 2 行：规则表格 -->
    <el-table class="rule-table" :data="state.rules" size="small" border height="100%">
      <el-table-column label="本地端口" prop="localPort" width="100" />
      <el-table-column label="远程主机" prop="remoteHost" min-width="180" show-overflow-tooltip />
      <el-table-column label="远程端口" prop="remotePort" width="100" />
      <el-table-column label="备注" prop="remark" min-width="160" show-overflow-tooltip />
      <el-table-column label="状态" width="100">
        <template #default="{ row }">
          <span :class="['status-text', statusClass(row)]">{{ statusText(row) }}</span>
        </template>
      </el-table-column>
      <el-table-column label="操作" width="110" fixed="right">
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              { command: 'toggle', label: toggleText(row), icon: row.running ? VideoPause : VideoPlay, disabled: !row.isEnabled },
              { command: 'edit', label: '编辑', icon: Edit },
              { command: 'delete', label: '删除', icon: Delete, danger: true, divided: true },
            ]"
            @command="(c: string) => onRowCommand(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <!-- 第 3 行：连接日志 -->
    <el-card class="log-card" shadow="never">
      <template #header>
        <div class="log-header">
          <span>连接日志</span>
          <el-button type="warning" size="small" @click="clearLogs">清除</el-button>
        </div>
      </template>
      <el-input
        ref="logBox"
        v-model="state.logContent"
        class="log-box"
        type="textarea"
        :rows="7"
        resize="none"
        spellcheck="false"
      />
    </el-card>

    <!-- 添加 / 编辑对话框（字段与旧版 DialogContent 同序） -->
    <el-dialog
      v-model="state.dialogVisible"
      :title="state.dialogMode === 'add' ? '添加端口转发' : '编辑端口转发'"
      width="460px"
    >
      <el-form label-width="80px" label-position="left">
        <el-form-item label="本地端口">
          <el-input v-model="state.form.localPort" class="local-port-input" />
        </el-form-item>
        <el-form-item label="远程主机">
          <el-input v-model="state.form.remoteHost" class="remote-host-input" />
        </el-form-item>
        <el-form-item label="远程端口">
          <el-input v-model="state.form.remotePort" class="remote-port-input" />
        </el-form-item>
        <el-form-item label="备注">
          <el-input
            v-model="state.form.remark"
            type="textarea"
            :rows="4"
            resize="none"
            class="remark-box remark-input"
          />
        </el-form-item>
        <el-form-item label="启用">
          <el-checkbox v-model="state.form.isEnabled" class="enable-checkbox" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="state.dialogVisible = false">取消</el-button>
        <el-button type="primary" @click="submitDialog">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.port-proxy-page {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.bridge-warning {
  flex: none;
}

.toolbar {
  display: flex;
  flex: none;
  align-items: center;
  gap: 10px;
}

.toolbar :deep(.el-button + .el-button) {
  margin-left: 0;
}

.rule-table {
  flex: 1;
  min-height: 0;
}

.rule-table :deep(.el-button + .el-button) {
  margin-left: 6px;
}

/* 状态列配色（对齐旧版 Gray / Green / Red） */
.status-text {
  font-weight: 600;
}

.status-disabled {
  color: var(--el-text-color-disabled);
}

.status-running {
  color: var(--el-color-success);
}

.status-stopped {
  color: var(--el-color-danger);
}

.log-card {
  flex: none;
}

.log-card :deep(.el-card__header) {
  padding: 8px 12px;
}

.log-card :deep(.el-card__body) {
  padding: 12px;
}

.log-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.log-box :deep(textarea) {
  font-family: Consolas, 'Courier New', monospace;
  font-size: 12px;
  line-height: 1.5;
}

.remark-box :deep(textarea) {
  font-family: Consolas, 'Courier New', monospace;
}
</style>
