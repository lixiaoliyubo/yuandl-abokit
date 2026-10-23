<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, reactive } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { CopyDocument, Delete, Position, RefreshRight, VideoPause } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { PortInfoDto } from '@/types/host'
import RowActionMenu from '@/components/RowActionMenu.vue'
defineOptions({ name: "debugging-port-manager" });

/**
 * 端口管理
 * ----------------------------------------------------------------------------
 *
 * 布局：
 *   第 1 行 = 刷新按钮 + 「自动刷新」复选框（5 秒一跳）
 *   第 2 行 = 搜索框 + 服务类型下拉（宽 150）
 *   第 3 行 = 端口表格（端口/协议/服务类型/进程名称/进程 ID/工作目录/内存/操作）
 *   第 4 行 = 状态栏（左「状态: xxx」右「总计: N 个活动端口」）
 * 「操作」列是「管理」下拉菜单：停止 / 重启 / 查看位置 / 复制命令 / 释放端口；
 * 双击行打开详情对话框（12 个字段）。
 *
 * 几条必须记住的事实：
 *  1. `Protocol` 恒为 `TCP`（只枚举 TCP 监听器与连接，不采集 UDP）；
 *  2. 「总计」是**过滤后**的数量；
 *  3. 「自动刷新」是 5 秒定时器，页面卸载必须停掉；
 *  4. 改搜索词只做本地过滤，不重新枚举端口；
 *  5. `停止`/`重启`/`释放端口` 的结果由宿主按真实状态返回，本页按真实结果提示。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 服务类型下拉项（含 `All`） */
const SERVICE_TYPES = [
  'All',
  'Node.js',
  'Python',
  '.NET',
  'Java',
  'Docker',
  'Nginx',
  'Apache',
  'IIS',
  'MySQL',
  'PostgreSQL',
  'Redis',
  'MongoDB',
  'SQL Server',
  'Browser',
  'IDE',
  'Application',
]

/** 自动刷新间隔 */
const AUTO_REFRESH_MS = 5000

const state = reactive({
  /** 全部端口（未过滤） */
  ports: [] as PortInfoDto[],
  searchText: '',
  filterServiceType: 'All',
  /** 状态栏初始值 */
  statusMessage: '就绪',
  /** 刷新中（用于防重入并禁按钮） */
  isRefreshing: false,
  autoRefresh: false,
  /** 详情对话框 */
  detailVisible: false,
  detail: null as PortInfoDto | null,
})

/**
 * 过滤后的列表。
 *
 * 匹配字段：端口号 / 进程名称 / 进程路径 / 服务类型 / 命令行。
 */
const filteredPorts = computed(() => {
  let list = state.ports

  const keyword = state.searchText.trim().toLowerCase()
  if (keyword.length > 0) {
    list = list.filter(
      (item) =>
        String(item.port).includes(keyword) ||
        item.processName.toLowerCase().includes(keyword) ||
        item.processPath.toLowerCase().includes(keyword) ||
        item.serviceType.toLowerCase().includes(keyword) ||
        item.commandLine.toLowerCase().includes(keyword),
    )
  }

  if (state.filterServiceType !== 'All') {
    list = list.filter((item) => item.serviceType === state.filterServiceType)
  }

  return list
})

/** 状态栏右侧的「总计」（过滤后的条数） */
const totalPorts = computed(() => filteredPorts.value.length)

/**
 * 内存格式化 —— 1024 进制、单位 B/KB/MB/GB、
 * 数字按 `0.##`（最多两位小数且不留尾零）。
 *
 * 宿主只回原始字节数，格式化按项目判据留在前端。
 */
function formatSize(bytes: number): string {
  const units = ['B', 'KB', 'MB', 'GB']
  let order = 0
  let len = bytes
  while (len >= 1024 && order < units.length - 1) {
    order++
    len /= 1024
  }
  return `${len.toFixed(2).replace(/\.?0+$/, '')} ${units[order]}`
}

let timer: number | null = null

function stopAutoRefresh(): void {
  if (timer !== null) {
    window.clearInterval(timer)
    timer = null
  }
}

/** 自动刷新开关 */
function toggleAutoRefresh(value: boolean): void {
  state.autoRefresh = value
  stopAutoRefresh()
  if (value) {
    timer = window.setInterval(() => {
      void refreshPorts()
    }, AUTO_REFRESH_MS)
  }
}

/** 刷新端口列表 */
async function refreshPorts(): Promise<void> {
  if (!nativeBridgeAvailable || state.isRefreshing) return

  state.isRefreshing = true
  state.statusMessage = '正在刷新...'
  try {
    const result = await hostApi.portManager.listPorts()
    state.ports = result.ports ?? []
    state.statusMessage = `刷新完成 - 共 ${totalPorts.value} 个活动端口`
  } catch (cause: unknown) {
    state.statusMessage = `刷新失败: ${cause instanceof Error ? cause.message : String(cause)}`
  } finally {
    state.isRefreshing = false
  }
}

onMounted(() => {
  void refreshPorts()
})

onBeforeUnmount(() => {
  stopAutoRefresh()
})

// ---------------------------------------------------------------------------
// 行操作
// ---------------------------------------------------------------------------

/** 查看详情（双击行） */
function openDetail(row: PortInfoDto): void {
  state.detail = row
  state.detailVisible = true
}

/**
 * 命令行为空时**静默返回**。
 */
async function copyCommandLine(row: PortInfoDto): Promise<void> {
  if (!row.commandLine) return
  try {
    await navigator.clipboard.writeText(row.commandLine)
    ElMessage.success('命令行已复制到剪贴板')
  } catch (cause: unknown) {
    ElMessage.error(`复制命令行失败: ${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/**
 * 路径为空直接返回；目录不存在提示「进程文件不存在: {path}」；
 * 成功则**无提示**。
 */
async function revealInExplorer(row: PortInfoDto): Promise<void> {
  if (!row.processPath) return
  try {
    await hostApi.portManager.revealInExplorer(row.processPath)
  } catch (cause: unknown) {
    // 宿主回 NotFound，文案在此复述
    ElMessage.warning(`进程文件不存在: ${row.processPath}${describeCause(cause)}`)
  }
}

/** 停止进程（含确认框文案） */
async function stopProcess(row: PortInfoDto): Promise<void> {
  const confirmed = await confirm(
    '友情提示',
    `确定要停止端口 ${row.port} 上的进程 ${row.processName} (PID: ${row.processId}) 吗？`,
    '确认停止',
  )
  if (!confirmed) return

  try {
    const result = await hostApi.portManager.stopProcess(row.processId)
    if (result.stopped) {
      ElMessage.success(`已停止进程 ${row.processName}`)
      await refreshPorts()
    } else {
      ElMessage.error('停止进程失败')
    }
  } catch (cause: unknown) {
    ElMessage.error(`停止进程失败: ${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 重启进程（含确认框文案） */
async function restartProcess(row: PortInfoDto): Promise<void> {
  const confirmed = await confirm(
    '友情提示',
    `确定要重启进程 ${row.processName} (PID: ${row.processId}) 吗？`,
    '确认',
  )
  if (!confirmed) return

  try {
    const result = await hostApi.portManager.restartProcess(
      row.processId,
      row.commandLine,
      row.workingDirectory,
    )
    if (result.restarted) {
      ElMessage.success(`已重启进程 ${row.processName}`)
      await refreshPorts()
    } else {
      ElMessage.error('重启进程失败')
    }
  } catch (cause: unknown) {
    ElMessage.error(`重启进程失败: ${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 释放端口（含确认框文案） */
async function killPort(row: PortInfoDto): Promise<void> {
  const confirmed = await confirm(
    '友情提示',
    `确定要强制释放端口 ${row.port} 吗？这将杀死占用该端口的进程。`,
    '确认',
  )
  if (!confirmed) return

  try {
    const result = await hostApi.portManager.killPort(row.port)
    if (result.killed) {
      ElMessage.success(`已释放端口 ${row.port}`)
      await refreshPorts()
    } else {
      ElMessage.error('释放端口失败')
    }
  } catch (cause: unknown) {
    ElMessage.error(`释放端口失败: ${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 「管理」下拉的菜单点击分发 */
async function onMenu(command: string, row: PortInfoDto): Promise<void> {
  switch (command) {
    case 'stop':
      await stopProcess(row)
      break
    case 'restart':
      await restartProcess(row)
      break
    case 'reveal':
      await revealInExplorer(row)
      break
    case 'copy':
      await copyCommandLine(row)
      break
    case 'kill':
      await killPort(row)
      break
    default:
      break
  }
}

/** 确认框 */
async function confirm(title: string, message: string, confirmText: string): Promise<boolean> {
  try {
    await ElMessageBox.confirm(message, title, {
      confirmButtonText: confirmText,
      cancelButtonText: '关闭',
      type: 'warning',
    })
    return true
  } catch {
    return false
  }
}

/** 把宿主抛出的原始消息拼到提示尾部（失败原因对排障有用） */
function describeCause(cause: unknown): string {
  return cause instanceof Error && cause.message ? `（${cause.message}）` : ''
}
</script>

<template>
  <div class="port-manager-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      title="宿主桥接不可用：端口管理需在桌面宿主中运行"
    />

    <!-- 第 1 行：工具栏 -->
    <div class="toolbar">
      <el-button type="primary" :loading="state.isRefreshing" @click="refreshPorts">刷新</el-button>
      <el-checkbox
        :model-value="state.autoRefresh"
        @update:model-value="(value: string | number | boolean) => toggleAutoRefresh(Boolean(value))"
      >
        自动刷新
      </el-checkbox>
    </div>

    <!-- 第 2 行：搜索 + 服务类型筛选 -->
    <div class="filters">
      <el-input
        v-model="state.searchText"
        class="search-input"
        clearable
        placeholder="搜索端口、进程名称、路径或命令行..."
      >
        <template #prefix>
          <el-icon><Search /></el-icon>
        </template>
      </el-input>
      <el-select v-model="state.filterServiceType" class="type-select" style="width: 150px">
        <el-option v-for="item in SERVICE_TYPES" :key="item" :label="item" :value="item" />
      </el-select>
    </div>

    <!-- 第 3 行：端口表格 -->
    <el-table
      class="port-table"
      :data="filteredPorts"
      size="small"
      border
      height="100%"
      @row-dblclick="openDetail"
    >
      <el-table-column label="端口" prop="port" width="80" />
      <el-table-column label="协议" prop="protocol" width="70" />
      <el-table-column label="服务类型" prop="serviceType" width="120" show-overflow-tooltip />
      <el-table-column label="进程名称" prop="processName" width="120" show-overflow-tooltip />
      <el-table-column label="进程 ID" prop="processId" width="80" />
      <el-table-column label="工作目录" prop="workingDirectory" min-width="180" show-overflow-tooltip />
      <el-table-column label="内存" width="100">
        <template #default="{ row }">{{ formatSize(row.memoryUsage) }}</template>
      </el-table-column>
      <el-table-column label="操作" width="110" fixed="right">
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              { command: 'stop', label: '停止', icon: VideoPause },
              { command: 'restart', label: '重启', icon: RefreshRight },
              { command: 'reveal', label: '查看位置', icon: Position },
              { command: 'copy', label: '复制命令', icon: CopyDocument },
              { command: 'kill', label: '释放端口', icon: Delete, danger: true, divided: true },
            ]"
            @command="(c: string) => onMenu(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <!-- 第 4 行：状态栏 -->
    <div class="status-bar">
      <span class="status-message">状态: <b>{{ state.statusMessage }}</b></span>
      <span class="status-total">总计: <b>{{ totalPorts }}</b> 个活动端口</span>
    </div>

    <!-- 双击行：详情 -->
    <el-dialog v-model="state.detailVisible" title="系统信息" width="560px">
      <el-descriptions v-if="state.detail" :column="1" border size="small">
        <el-descriptions-item label="端口：">{{ state.detail.port }}</el-descriptions-item>
        <el-descriptions-item label="协议：">{{ state.detail.protocol }}</el-descriptions-item>
        <el-descriptions-item label="进程 ID：">{{ state.detail.processId }}</el-descriptions-item>
        <el-descriptions-item label="进程名称：">{{ state.detail.processName }}</el-descriptions-item>
        <el-descriptions-item label="进程路径：">
          <span class="wrap-text">{{ state.detail.processPath }}</span>
        </el-descriptions-item>
        <el-descriptions-item label="工作目录：">
          <span class="wrap-text">{{ state.detail.workingDirectory }}</span>
        </el-descriptions-item>
        <el-descriptions-item label="命令行：">
          <span class="wrap-text">{{ state.detail.commandLine }}</span>
        </el-descriptions-item>
        <el-descriptions-item label="启动时间：">{{ state.detail.startTime }}</el-descriptions-item>
        <el-descriptions-item label="内存使用：">
          {{ formatSize(state.detail.memoryUsage) }}
        </el-descriptions-item>
        <el-descriptions-item label="服务类型：">{{ state.detail.serviceType }}</el-descriptions-item>
        <el-descriptions-item label="系统进程：">
          {{ state.detail.isSystemProcess ? '是' : '否' }}
        </el-descriptions-item>
        <el-descriptions-item label="描述：">{{ state.detail.description }}</el-descriptions-item>
      </el-descriptions>
    </el-dialog>
  </div>
</template>

<style scoped>
.port-manager-page {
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
  gap: 12px;
}

.filters {
  display: flex;
  flex: none;
  gap: 10px;
}

.search-input {
  flex: 1;
}

.port-table {
  flex: 1;
  min-height: 0;
}

.status-bar {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: space-between;
  padding: 5px 10px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-light);
  font-size: 13px;
}

.status-bar b {
  font-weight: 600;
}

.wrap-text {
  word-break: break-all;
  white-space: pre-wrap;
}
</style>
