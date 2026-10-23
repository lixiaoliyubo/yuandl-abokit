<script setup lang="ts">

import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type {
  NetworkAdapter,
  NetworkMode,
  OptimizeSetting,
  SystemInfo,
} from '@/types/host'
defineOptions({ name: "management-wins-optimizer" });

/**
 * 系统优化（WinsOptimizer）
 * ----------------------------------------------------------------------------
 * 设置项读写、系统动作、系统信息、网卡配置全部由宿主侧执行（注册表 / 进程 /
 * netsh / Win32 API 都是系统边界），前端负责排版、交互与提示。
 *
 * 设计说明：
 * 1. 两个下拉（任务栏合并方式 / 搜索框样式）的选项文本放在前端常量 —— 纯展示数据；
 * 2. 「选择文件夹」用 `file.PickFolder` 桥接；
 * 3. 设置项写入后不回读注册表（界面值就地更新），写入失败则整体重读以回滚显示。
 *
 * 本次调整（用户反馈）：
 * A. 「系统信息」与「网络」改为**点击按钮弹出 el-dialog 弹层**展示：
 *    数据仍在进页面时就自动预读（打开弹层零等待），
 *    展示入口在「系统管理」卡片的按钮行里（「系统信息」/「网络」两个按钮）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 分组显示顺序与标题 */
const GROUP_ORDER = ['switch', 'behavior', 'win11'] as const

const GROUP_TITLES: Record<string, string> = {
  switch: '开关设置',
  behavior: '行为设置',
  win11: 'WIN11 专有',
}

/** 整型（下拉）设置项的选项（任务栏合并方式 / 搜索框样式） */
const INT_OPTIONS: Record<string, { label: string; value: number }[]> = {
  TaskbarGlomLevel: [
    { label: '始终合并', value: 0 },
    { label: '已满时合并', value: 1 },
    { label: '从不合并', value: 2 },
  ],
  SearchboxTaskbarMode: [
    { label: '隐藏', value: 0 },
    { label: '显示图标', value: 1 },
    { label: '默认显示搜索框', value: 2 },
  ],
}

const settings = ref<OptimizeSetting[]>([])
const isWin11 = ref(false)
const isLoading = ref(false)
/** 是否存在可撤销的写入前快照 */
const hasSnapshot = ref(false)
/** 快照生成时间（用于按钮提示） */
const snapshotAt = ref<string | null>(null)

const computerName = ref('')
const sharingFolder = ref('')

const adapters = ref<NetworkAdapter[]>([])
const adapterId = ref('')
const ipAddress = ref('')
const subnetMask = ref('')
const gateway = ref('')
const dnsServer = ref('')

const systemInfo = ref<SystemInfo | null>(null)
/** 系统信息是否正在读取（首屏自动加载 + 手动刷新共用） */
const isSystemInfoLoading = ref(false)
/** 系统信息读取失败的原因（弹层内展示，不再只弹一次 toast） */
const systemInfoError = ref('')
/** 「系统信息」弹层是否可见（数据仍进页面就自动预读，打开弹层即所见即所得） */
const systemInfoVisible = ref(false)
/** 「网络」弹层是否可见 */
const networkVisible = ref(false)
/** 网卡是否正在枚举 */
const isAdaptersLoading = ref(false)
const isBusy = ref(false)

/** 按分组切分设置项（保持宿主返回的原始顺序） */
const groupedSettings = computed(() =>
  GROUP_ORDER.map((group) => ({
    group,
    title: GROUP_TITLES[group] ?? group,
    items: settings.value.filter((s) => s.group === group),
  })).filter((g) => g.items.length > 0),
)

const selectedAdapter = computed(() => adapters.value.find((a) => a.id === adapterId.value) ?? null)

function errorText(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

// ---------------------------------------------------------------------------
// 设置项
// ---------------------------------------------------------------------------

async function reloadSettings(): Promise<void> {
  if (!nativeBridgeAvailable) return
  isLoading.value = true
  try {
    const r = await hostApi.optimize.readSettings()
    settings.value = r.settings
    isWin11.value = r.isWin11
    computerName.value = r.computerName
    hasSnapshot.value = r.hasSnapshot
    snapshotAt.value = r.snapshotAt
  } catch (cause: unknown) {
    ElMessage.error(`读取设置失败：${errorText(cause)}`)
  } finally {
    isLoading.value = false
  }
}

/** 写入一个设置项；失败时整体重读以回滚界面显示 */
async function writeSetting(setting: OptimizeSetting, boolValue: boolean, intValue = 0): Promise<void> {
  try {
    const r = await hostApi.optimize.applySetting(setting.tag, boolValue, intValue)
    setting.value = setting.kind === 'int' ? intValue : boolValue
    ElMessage.success(`${r.content} 已生效`)
    // 写入成功即产生了新的快照（写前留底），同步刷新"撤销"按钮状态
    await refreshSnapshotState()
  } catch (cause: unknown) {
    ElMessage.error(`设置失败：${errorText(cause)}`)
    await reloadSettings()
  }
}

/** 只刷新快照状态（不重读全部设置） */
async function refreshSnapshotState(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const r = await hostApi.optimize.readSettings()
    hasSnapshot.value = r.hasSnapshot
    snapshotAt.value = r.snapshotAt
  } catch {
    // 状态刷新失败不影响主流程
  }
}

/** 撤销上一次优化（用写入前快照还原注册表） */
async function undoLastOptimize(): Promise<void> {
  if (isBusy.value) return
  try {
    await ElMessageBox.confirm(
      snapshotAt.value
        ? `将把注册表还原到 ${snapshotAt.value}（首次修改前）的状态，确定继续？`
        : '将把注册表还原到首次修改前的状态，确定继续？',
      '撤销上一次优化',
      { type: 'warning', confirmButtonText: '还原', cancelButtonText: '取消' },
    )
  } catch {
    return // 用户取消
  }

  isBusy.value = true
  try {
    const r = await hostApi.optimize.undoLast()
    ElMessage.success(r.message || '已撤销')
    await reloadSettings()
  } catch (cause: unknown) {
    ElMessage.warning(errorText(cause))
  } finally {
    isBusy.value = false
  }
}

function onToggle(setting: OptimizeSetting, value: string | number | boolean): void {
  void writeSetting(setting, value === true)
}

function onSelect(setting: OptimizeSetting, value: number): void {
  void writeSetting(setting, false, value)
}

// ---------------------------------------------------------------------------
// 计算机名
// ---------------------------------------------------------------------------

async function saveComputerName(): Promise<void> {
  if (!computerName.value.trim()) {
    ElMessage.warning('计算机名不能为空')
    return
  }
  try {
    await hostApi.optimize.setComputerName(computerName.value.trim())
    ElMessage.success('修改计算机名称完成，请自行重启 Windows。')
  } catch (cause: unknown) {
    ElMessage.error(`修改计算机名失败：${errorText(cause)}`)
  }
}

// ---------------------------------------------------------------------------
// 系统管理
// ---------------------------------------------------------------------------

async function pickSharingFolder(): Promise<void> {
  try {
    const r = await hostApi.file.pickFolder({ title: '选择要共享的文件夹' })
    if (!r.canceled && r.path) {
      sharingFolder.value = r.path
    }
  } catch (cause: unknown) {
    ElMessage.error(`选择文件夹失败：${errorText(cause)}`)
  }
}

async function setFolderSharing(): Promise<void> {
  try {
    const r = await hostApi.optimize.setFolderSharing(sharingFolder.value)
    ElMessage.success(r.message)
  } catch (cause: unknown) {
    ElMessage.error(errorText(cause))
  }
}

async function cancelFolderSharing(): Promise<void> {
  try {
    const r = await hostApi.optimize.cancelFolderSharing(sharingFolder.value)
    ElMessage.success(r.message)
    sharingFolder.value = ''
  } catch (cause: unknown) {
    ElMessage.error(errorText(cause))
  }
}

async function restartExplorer(): Promise<void> {
  try {
    await hostApi.optimize.restartExplorer()
    ElMessage.success('资源管理器已重启')
  } catch (cause: unknown) {
    ElMessage.error(`重启资源管理器失败：${errorText(cause)}`)
  }
}

async function restartComputer(): Promise<void> {
  try {
    await ElMessageBox.confirm('确定要立即重启计算机吗？未保存的工作将丢失。', '危险操作', {
      type: 'warning',
      confirmButtonText: '立即重启',
      cancelButtonText: '取消',
    })
  } catch {
    return
  }

  try {
    await hostApi.optimize.restartComputer()
  } catch (cause: unknown) {
    ElMessage.error(`重启计算机失败：${errorText(cause)}`)
  }
}

async function openSystemTool(target: 'devmgmt' | 'services' | 'control'): Promise<void> {
  try {
    await hostApi.optimize.openSystemTool(target)
  } catch (cause: unknown) {
    ElMessage.error(`打开工具失败：${errorText(cause)}`)
  }
}

async function cleanSystemJunk(): Promise<void> {
  if (isBusy.value) return
  isBusy.value = true
  try {
    // 宿主同步执行清理并返回**逐项结果摘要**（哪些目录释放成功、失败原因、释放量）。
    // 旧文案"已下发（后台执行中）"是假的 —— 宿主实际是同步等待命令结束的，
    // 且当时丢弃了返回值，用户既看不到失败也看不到释放了多少。
    const r = await hostApi.optimize.cleanSystemJunk()
    const message = r?.message ?? ''
    if (r?.success === false) {
      ElMessage.warning(message || '清理未完全成功')
    } else {
      ElMessage.success(message || '清理完成')
    }
  } catch (cause: unknown) {
    ElMessage.warning(errorText(cause))
  } finally {
    isBusy.value = false
  }
}

// ---------------------------------------------------------------------------
// 系统信息
// ---------------------------------------------------------------------------

/**
 * 读取系统信息并**内联**展示。
 * @param silent 静默模式（首屏自动加载）：失败时不弹 toast，只把原因写到卡片里 ——
 *               进页面就弹一个错误框很打扰，用户还没做任何操作。
 */
async function loadSystemInfo(silent = false): Promise<void> {
  if (isSystemInfoLoading.value) return
  isSystemInfoLoading.value = true
  systemInfoError.value = ''
  try {
    const r = await hostApi.optimize.getSystemInfo()
    systemInfo.value = r.info
  } catch (cause: unknown) {
    systemInfoError.value = errorText(cause)
    if (!silent) {
      ElMessage.error(`读取系统信息失败：${systemInfoError.value}`)
    }
  } finally {
    isSystemInfoLoading.value = false
  }
}

const systemInfoText = computed(() => {
  const info = systemInfo.value
  if (!info) return ''
  return (
    `\r\n处理器：${info.processor}` +
    `\r\n内 存：[${info.memory}]` +
    `\r\n显 卡：[${info.graphicsCard}]` +
    `\r\n系 统：[${info.operatingSystem}]` +
    `\r\n硬 盘：[${info.hardDisk.join('|')}]` +
    `\r\n网 卡：[${info.networkAdapters.join('|')}]`
  )
})

async function copySystemInfo(): Promise<void> {
  try {
    await hostApi.native.copyText(systemInfoText.value)
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${errorText(cause)}`)
  }
}

/** 「刷新数据」：重读设置项 + 系统信息 + 网卡 */
async function reloadAll(): Promise<void> {
  await Promise.all([reloadSettings(), loadSystemInfo(), loadAdapters()])
}

// ---------------------------------------------------------------------------
// 网络
// ---------------------------------------------------------------------------

async function loadAdapters(): Promise<void> {
  if (isAdaptersLoading.value) return
  isAdaptersLoading.value = true
  try {
    const r = await hostApi.optimize.listNetworkAdapters()
    adapters.value = r.adapters
    if (adapters.value.length > 0 && !adapterId.value) {
      adapterId.value = adapters.value[0]!.id
    }
    prefillFromAdapter()
  } catch (cause: unknown) {
    ElMessage.error(`枚举网卡失败：${errorText(cause)}`)
  } finally {
    isAdaptersLoading.value = false
  }
}

/** 网卡总览表的一行 —— 把"多值字段"拍平成单行文本，便于表格展示 */
interface AdapterRow {
  id: string
  name: string
  macAddress: string
  ipAddress: string
  subnetMask: string
  gateway: string
  dns: string
}

/**
 * 全部网卡的地址信息总览。
 *
 * 🔴 之所以要有这张表：用户反馈"网卡信息也要点按钮才弹窗"。
 * 只做一个下拉框时，默认只显示**选中那一张**网卡的信息，其余网卡等于"看不到"；
 * 总览表让"进页面就能看到所有网卡的信息"成为默认视图。
 */
const adapterRows = computed<AdapterRow[]>(() =>
  adapters.value.map((a) => ({
    id: a.id,
    name: a.name,
    macAddress: a.macAddress || '—',
    ipAddress: a.ipAddresses.join(', ') || '—',
    subnetMask: a.subnetMasks.join(', ') || '—',
    gateway: a.gatewayAddresses.join(', ') || '—',
    dns: a.dnsServers.join(', ') || '—',
  })),
)

/** 切换网卡时用该网卡现有地址预填 */
function prefillFromAdapter(): void {
  const adapter = selectedAdapter.value
  ipAddress.value = adapter?.ipAddresses[0] ?? ''
  subnetMask.value = adapter?.subnetMasks[0] ?? ''
  gateway.value = adapter?.gatewayAddresses[0] ?? ''
  dnsServer.value = adapter?.dnsServers[0] ?? ''
}

/** 点总览表的某一行即切换"当前操作网卡"，并同步下面的编辑表单 */
function selectAdapter(id: string): void {
  if (adapterId.value === id) return
  adapterId.value = id
  prefillFromAdapter()
}

async function applyNetwork(mode: NetworkMode): Promise<void> {
  try {
    const r = await hostApi.optimize.applyNetwork(
      selectedAdapter.value?.name ?? '',
      mode,
      ipAddress.value,
      subnetMask.value,
      gateway.value,
      dnsServer.value,
    )
    ElMessage.success(r.message)
    await loadAdapters()
  } catch (cause: unknown) {
    ElMessage.error(errorText(cause))
  }
}

onMounted(async () => {
  if (!nativeBridgeAvailable) return
  // 三类数据（设置项 / 系统信息 / 网卡）**进页面就全部自动预读**，
  // 「系统信息」「网络」按钮弹层打开时无需等待 —— 展示走弹层，读取不靠按钮。
  await Promise.all([reloadSettings(), loadSystemInfo(true), loadAdapters()])
})
</script>

<template>
  <div class="wins-optimizer">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      :closable="false"
      show-icon
      title="当前不在桌面宿主中，系统优化功能不可用"
    />

    <template v-else>
      <!-- 计算机名 -->
      <el-card shadow="never" body-class="inline-body">
        <template #header><span class="card-title">计算机</span></template>
        <div class="inline-row">
          <span class="field-label">计算机名称</span>
          <el-input v-model="computerName" class="field-input" placeholder="输入新的计算机名" />
          <el-button type="primary" @click="saveComputerName">确定修改</el-button>
          <span class="hint">修改后需重启 Windows 生效</span>
        </div>
      </el-card>

      <!-- 网络（弹层展示：点「系统管理 → 网络」按钮打开；数据进页面已自动枚举） -->
      <el-dialog v-model="networkVisible" width="760px" top="5vh" destroy-on-close draggable>
        <template #header>
          <!-- 标题与操作按钮合并进弹层头部一行，省掉卡片头部一整行 -->
          <div class="dialog-head">
            <span class="dialog-title">网络</span>
            <el-button size="small" text :loading="isAdaptersLoading" @click="loadAdapters">
              重新枚举网卡
            </el-button>
          </div>
        </template>
        <div v-loading="isAdaptersLoading">

        <!-- 网卡信息总览：进页面即可看到全部网卡的地址，无需先选网卡 -->
        <el-table
          v-if="adapterRows.length > 0"
          :data="adapterRows"
          size="small"
          class="adapter-table"
          :row-class-name="({ row }: { row: AdapterRow }) =>
            row.id === adapterId ? 'adapter-row-active' : ''"
          @row-click="(row: AdapterRow) => selectAdapter(row.id)"
        >
          <el-table-column prop="name" label="网卡" min-width="200" show-overflow-tooltip />
          <el-table-column prop="macAddress" label="MAC 地址" min-width="140" />
          <el-table-column prop="ipAddress" label="IP 地址" min-width="140" show-overflow-tooltip />
          <el-table-column prop="subnetMask" label="子网掩码" min-width="130" show-overflow-tooltip />
          <el-table-column prop="gateway" label="默认网关" min-width="130" show-overflow-tooltip />
          <el-table-column prop="dns" label="DNS" min-width="130" show-overflow-tooltip />
        </el-table>
        <el-empty v-else-if="!isAdaptersLoading" description="未枚举到可用网卡" :image-size="60" />

        <el-divider />

        <div class="network-grid">
          <span class="field-label">网卡</span>
          <el-select
            v-model="adapterId"
            class="field-input"
            placeholder="请选择网卡"
            filterable
            @change="prefillFromAdapter"
          >
            <el-option v-for="a in adapters" :key="a.id" :label="a.name" :value="a.id" />
          </el-select>

          <span class="field-label">MAC 地址</span>
          <el-input :model-value="selectedAdapter?.macAddress ?? ''" class="field-input" readonly />

          <span class="field-label">IP 地址</span>
          <el-select
            v-model="ipAddress"
            class="field-input"
            placeholder="192.168.1.100"
            filterable
            allow-create
            default-first-option
          >
            <el-option v-for="ip in selectedAdapter?.ipAddresses ?? []" :key="ip" :label="ip" :value="ip" />
          </el-select>

          <span class="field-label">子网掩码</span>
          <el-select
            v-model="subnetMask"
            class="field-input"
            placeholder="255.255.255.0"
            filterable
            allow-create
            default-first-option
          >
            <el-option
              v-for="mask in selectedAdapter?.subnetMasks ?? []"
              :key="mask"
              :label="mask"
              :value="mask"
            />
          </el-select>

          <span class="field-label">默认网关</span>
          <el-select
            v-model="gateway"
            class="field-input"
            placeholder="192.168.1.1"
            filterable
            allow-create
            default-first-option
          >
            <el-option
              v-for="gw in selectedAdapter?.gatewayAddresses ?? []"
              :key="gw"
              :label="gw"
              :value="gw"
            />
          </el-select>

          <span class="field-label">DNS 服务器</span>
          <el-select
            v-model="dnsServer"
            class="field-input"
            placeholder="114.114.114.114"
            filterable
            allow-create
            default-first-option
          >
            <el-option
              v-for="item in selectedAdapter?.dnsServers ?? []"
              :key="item"
              :label="item"
              :value="item"
            />
          </el-select>
        </div>
        <div class="actions">
          <el-button type="primary" @click="applyNetwork('static')">保存</el-button>
          <el-button @click="applyNetwork('dhcp')">自动获取IP地址</el-button>
        </div>
        </div>
      </el-dialog>

      <!-- 系统管理 -->
      <el-card shadow="never" body-class="inline-body">
        <template #header><span class="card-title">系统管理</span></template>
        <div class="action-rows">
          <div class="inline-row">
            <el-input
              v-model="sharingFolder"
              class="share-input"
              placeholder="已选择的共享文件夹路径"
            />
            <el-button type="success" plain @click="pickSharingFolder">选择文件夹</el-button>
            <el-button type="primary" plain @click="setFolderSharing">设置共享</el-button>
            <el-button type="warning" plain @click="cancelFolderSharing">取消共享</el-button>
          </div>
          <div class="inline-row">
            <el-button @click="restartExplorer">重启资源管理器</el-button>
            <el-button type="danger" plain @click="restartComputer">重启计算机</el-button>
            <el-button type="primary" plain @click="openSystemTool('devmgmt')">打开设备管理器</el-button>
            <el-button type="primary" plain @click="openSystemTool('services')">打开服务</el-button>
            <el-button type="primary" plain @click="openSystemTool('control')">打开控制面板</el-button>
            <el-button type="danger" plain :loading="isBusy" @click="cleanSystemJunk">清理系统垃圾</el-button>
          </div>
          <div class="inline-row">
            <el-button type="primary" plain @click="systemInfoVisible = true">系统信息</el-button>
            <el-button type="primary" plain @click="networkVisible = true">网络</el-button>
            <el-button type="warning" plain :loading="isLoading" @click="reloadAll">刷新数据</el-button>
            <el-tooltip
              :content="hasSnapshot
                ? `把注册表还原到 ${snapshotAt ?? '首次修改前'} 的状态`
                : '还没有可撤销的修改记录'"
              placement="top"
            >
              <el-button
                type="info"
                plain
                :disabled="!hasSnapshot"
                :loading="isBusy"
                @click="undoLastOptimize"
              >
                撤销上一次优化
              </el-button>
            </el-tooltip>
          </div>
        </div>
      </el-card>

      <!-- 系统信息（弹层展示：点「系统管理 → 系统信息」按钮打开；数据进页面已自动预读） -->
      <el-dialog v-model="systemInfoVisible" width="620px" top="6vh" draggable>
        <template #header>
          <div class="dialog-head">
            <span class="dialog-title">系统信息</span>
            <div class="head-actions">
              <el-button size="small" text :loading="isSystemInfoLoading" @click="loadSystemInfo()">
                重新读取
              </el-button>
              <el-button size="small" text :disabled="!systemInfo" @click="copySystemInfo">
                复制信息
              </el-button>
            </div>
          </div>
        </template>
        <div v-loading="isSystemInfoLoading">

        <el-alert
          v-if="systemInfoError"
          type="error"
          :closable="false"
          show-icon
          :title="`读取系统信息失败：${systemInfoError}`"
        />

        <div v-else-if="systemInfo" class="info-grid">
          <span class="field-label">处理器</span>
          <pre class="info-value">{{ systemInfo.processor }}</pre>
          <span class="field-label">内存</span>
          <pre class="info-value">{{ systemInfo.memory }}</pre>
          <span class="field-label">显卡</span>
          <pre class="info-value">{{ systemInfo.graphicsCard }}</pre>
          <span class="field-label">操作系统</span>
          <pre class="info-value">{{ systemInfo.operatingSystem }}</pre>
          <span class="field-label">硬盘</span>
          <pre class="info-value">{{ systemInfo.hardDisk.join('\n') }}</pre>
          <span class="field-label">网卡</span>
          <pre class="info-value">{{ systemInfo.networkAdapters.join('\n') }}</pre>
        </div>

        <el-empty v-else description="正在读取系统信息…" :image-size="60" />
        </div>
      </el-dialog>

      <!-- 设置分组 -->
      <el-card
        v-for="group in groupedSettings"
        :key="group.group"
        shadow="never"
        body-class="settings-body"
      >
        <template #header>
          <div class="card-head">
            <span class="card-title">{{ group.title }}</span>
            <el-tag v-if="group.group === 'win11'" :type="isWin11 ? 'success' : 'info'" size="small">
              {{ isWin11 ? '当前系统支持' : '仅 Windows 11 可用' }}
            </el-tag>
          </div>
        </template>
        <div class="settings-grid" :class="{ disabled: group.group === 'win11' && !isWin11 }">
          <el-tooltip
            v-for="item in group.items"
            :key="item.tag"
            :content="item.tooltip"
            :disabled="!item.tooltip"
            placement="top"
          >
            <div class="setting-cell">
              <template v-if="item.kind === 'bool'">
                <el-checkbox
                  :model-value="item.value === true"
                  :disabled="group.group === 'win11' && !isWin11"
                  @change="(v: string | number | boolean) => onToggle(item, v)"
                >
                  {{ item.content }}
                </el-checkbox>
              </template>
              <template v-else>
                <span class="setting-label">{{ item.content }}</span>
                <el-select
                  :model-value="item.value as number"
                  :disabled="group.group === 'win11' && !isWin11"
                  placeholder="未设置"
                  class="setting-select"
                  @change="(v: string | number | boolean) => onSelect(item, v as number)"
                >
                  <el-option
                    v-for="opt in INT_OPTIONS[item.tag] ?? []"
                    :key="opt.value"
                    :label="opt.label"
                    :value="opt.value"
                  />
                </el-select>
              </template>
            </div>
          </el-tooltip>
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped>
.wins-optimizer {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.card-title {
  font-size: 13px;
  font-weight: 600;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.head-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.adapter-table {
  width: 100%;
  margin-bottom: 4px;
}

/* 表格行可点选 → 给出指针与"当前操作网卡"的高亮 */
.adapter-table :deep(.el-table__row) {
  cursor: pointer;
}

.adapter-table :deep(.adapter-row-active) {
  --el-table-tr-bg-color: var(--el-color-primary-light-9);
}

.hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.field-label {
  font-size: 13px;
  color: var(--el-text-color-regular);
  text-align: right;
  padding-right: 4px;
}

.field-input {
  width: 240px;
}

.inline-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.action-rows {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.share-input {
  width: 240px;
}

.network-grid {
  display: grid;
  grid-template-columns: 80px 240px;
  align-items: center;
  gap: 8px 4px;
  margin-bottom: 12px;
}

.actions {
  display: flex;
  gap: 8px;
}

.info-grid {
  display: grid;
  grid-template-columns: 80px 1fr;
  align-items: start;
  gap: 6px 4px;
}

.info-value {
  margin: 0;
  font-family: Consolas, 'Courier New', monospace;
  font-size: 12px;
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-all;
  color: var(--el-text-color-primary);
}

.settings-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(230px, 1fr));
  gap: 4px 12px;
}

.settings-grid.disabled {
  opacity: 0.55;
}

.setting-cell {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 32px;
  overflow: hidden;
}

.setting-label {
  font-size: 13px;
  white-space: nowrap;
}

.setting-select {
  width: 150px;
}

/* el-checkbox 自带 label 文本会撑开单元格，这里限制宽度并省略 */
.setting-cell :deep(.el-checkbox) {
  margin-right: 0;
  min-width: 0;
}

.setting-cell :deep(.el-checkbox__label) {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* ---------- 弹层（节省空间：标题/操作合并一行 + 收紧内边距） ---------- */

.dialog-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  width: 100%;
  padding-right: 12px;
}

.dialog-title {
  font-size: 15px;
  font-weight: 600;
}

.wins-optimizer :deep(.el-dialog__header) {
  padding-bottom: 6px;
  margin-right: 0;
}

.wins-optimizer :deep(.el-dialog__body) {
  padding-top: 8px;
  padding-bottom: 14px;
}

/* 弹层内的分隔线收紧，少占一截纵向空间 */
.wins-optimizer :deep(.el-dialog .el-divider--horizontal) {
  margin: 10px 0;
}

.wins-optimizer :deep(.el-dialog .adapter-table) {
  margin-bottom: 0;
}
</style>
