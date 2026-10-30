<script setup lang="ts">

/**
 * Windows 服务 / 计划任务管理 —— 服务走宿主 ServiceController（native.ServiceList/ServiceAction），
 * 计划任务走 schtasks CSV（native.TaskList/TaskAction）
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/winServices.ts`
 *    的 `winServices` 命名空间下。
 */
import { ref, computed, onMounted, reactive } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { useRoute } from 'vue-router'
import { CaretRight, Check, CircleClose, Delete, Edit, Plus, Refresh, RefreshRight, Setting, SwitchButton, TurnOff, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { winServices, hostApi } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import PageSkeleton from '@/components/PageSkeleton.vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { useFirstLoad } from '@/composables/useFirstLoad'
import type { WinServiceItem, WinTaskItem, WinServiceStartMode } from '@/types/host'
defineOptions({ name: "management-win-services" });

const { t } = useI18n()

/** 首屏加载态：初次进入显示骨架屏，内部刷新保留表格遮罩。 */
const { firstLoad, markLoaded } = useFirstLoad()

const route = useRoute()
const tab = ref<'services' | 'tasks'>('services')
const loading = ref(false)
const keyword = ref('')

/* ---------- 服务 ---------- */
const services = ref<WinServiceItem[]>([])
const filteredServices = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return services.value
  return services.value.filter(
    (s) => s.name.toLowerCase().includes(k) || s.displayName.toLowerCase().includes(k),
  )
})

const statusTag = (s: string): 'success' | 'info' | 'danger' | 'warning' =>
  s === 'Running' ? 'success' : s === 'Stopped' ? 'info' : s === 'Paused' ? 'warning' : 'danger'

/**
 * 服务状态文案。
 *
 * 🔴 宿主给的是原始枚举值（Running / Stopped / …），中文态与英文态各有一套说法，
 *    映射表的取值走 `t()` —— 切语言时表格里的状态标签会跟着刷新。
 */
const statusText = (s: string): string =>
  ({
    Running: t('pages.winServices.statusRunning'),
    Stopped: t('pages.winServices.statusStopped'),
    Paused: t('pages.winServices.statusPaused'),
    StartPending: t('pages.winServices.statusStarting'),
    StopPending: t('pages.winServices.statusStopping'),
  })[s] ?? s

/** 启动模式的四档（宿主归一化后的值）。 */
const START_MODES: WinServiceStartMode[] = ['auto', 'delayed-auto', 'manual', 'disabled']

/**
 * 启动模式文案。
 *
 * 🔴 用 `computed` 而不是模块级常量：`t()` 只在 setup 求值一次，
 *    写成常量会导致运行时切语言后表格里的启动类型还停在旧语言。
 */
const startModeText = computed<Record<string, string>>(() => ({
  auto: t('pages.winServices.startModeAuto'),
  'delayed-auto': t('pages.winServices.startModeDelayedAuto'),
  manual: t('pages.winServices.startModeManual'),
  disabled: t('pages.winServices.startModeDisabled'),
}))

/** 把宿主给的启动模式翻成文案（未知模式回落到 startType 原始枚举）。 */
function startModeLabel(row: WinServiceItem): string {
  return startModeText.value[row.startMode] ?? row.startType ?? t('pages.winServices.startModeUnknown')
}

/** 加载服务。 */
async function loadServices(): Promise<void> {
  loading.value = true
  try {
    services.value = (await winServices.list()).services
    // 只有成功才标记「已加载」：失败时保留可重试（再次切回该 tab 会重查）
    servicesLoaded.value = true
  } catch (e) {
    ElMessage.error(t('pages.winServices.loadServicesFailed', { msg: formatHostError(e) }))
  } finally {
    loading.value = false
    markLoaded()
  }
}

/** 服务动作的动词（确认框 / 提示语里用） */
const SERVICE_VERBS = {
  start: 'pages.winServices.actionStart',
  stop: 'pages.winServices.actionStop',
  restart: 'pages.winServices.actionRestart',
} as const

/** 返回服务动作。 */
async function svcAction(row: WinServiceItem, action: keyof typeof SERVICE_VERBS): Promise<void> {
  const verb = t(SERVICE_VERBS[action])
  try {
    await ElMessageBox.confirm(
      t('pages.winServices.confirmService', { verb, name: row.displayName, id: row.name }),
      t('pages.winServices.confirmTitle'),
      { type: 'warning' },
    )
  } catch {
    return
  }
  try {
    const r = await winServices.action(row.name, action)
    ElMessage.success(t('pages.winServices.serviceOk', { verb, status: statusText(r.status ?? '') }))
    await loadServices()
  } catch (e) {
    ElMessage.error(t('pages.winServices.serviceFailed', { verb, msg: formatHostError(e) }))
  }
}

/* ---------- 新建 / 修改服务 ---------- */

/** 新建服务弹窗的可见性。 */
const createVisible = ref(false)
/** 修改启动类型弹窗的可见性。 */
const startModeVisible = ref(false)
/** 修改服务弹窗的可见性。 */
const editVisible = ref(false)
/** 弹窗提交中的忙碌态。 */
const submitting = ref(false)

/** 新建服务表单。 */
const createForm = reactive({
  name: '',
  displayName: '',
  binPath: '',
  startMode: 'manual' as WinServiceStartMode,
  description: '',
})

/** 修改启动类型：目标服务 + 选中的模式。 */
const startModeTarget = ref<WinServiceItem | null>(null)
const startModeValue = ref<WinServiceStartMode>('manual')

/** 修改服务：目标服务 + 表单。 */
const editTarget = ref<WinServiceItem | null>(null)
const editForm = reactive({
  displayName: '',
  description: '',
  startMode: 'manual' as WinServiceStartMode,
})

/** 服务名的合法性（与服务控制管理器一致：仅字母数字与 _ . -）。 */
const SERVICE_NAME_PATTERN = /^[A-Za-z0-9_.\-]{1,256}$/

/** 打开「新建服务」弹窗。 */
function openCreate(): void {
  createForm.name = ''
  createForm.displayName = ''
  createForm.binPath = ''
  createForm.startMode = 'manual'
  createForm.description = ''
  createVisible.value = true
}

/**
 * 打开「修改启动类型」弹窗。
 *
 * @param row 目标服务
 */
function openStartMode(row: WinServiceItem): void {
  startModeTarget.value = row
  startModeValue.value = START_MODES.includes(row.startMode) ? row.startMode : 'manual'
  startModeVisible.value = true
}

/**
 * 打开「修改服务」弹窗。
 *
 * @param row 目标服务
 */
function openEdit(row: WinServiceItem): void {
  editTarget.value = row
  editForm.displayName = row.displayName
  editForm.description = ''
  editForm.startMode = START_MODES.includes(row.startMode) ? row.startMode : 'manual'
  editVisible.value = true
}

/** 弹出系统「选择可执行文件」对话框。 */
async function browseBinPath(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.winServices.labelBinPath'),
      // 🔴 原生 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的复数分隔符
      //    → 词条里拆成不含 `|` 的短句，这里再拼回去。
      filter: [
        t('pages.winServices.filter.exeDesc'),
        t('pages.winServices.filter.exePattern'),
      ].join('|'),
    })
    if (!picked.canceled && picked.paths.length > 0) {
      createForm.binPath = picked.paths[0]
    }
  } catch (e) {
    ElMessage.error(formatHostError(e))
  }
}

/** 校验新建服务表单；不合法时直接返回 false（不发请求）。 */
function validateCreateForm(): boolean {
  const name = createForm.name.trim()
  if (!name) {
    ElMessage.warning(t('pages.winServices.validateServiceNameRequired'))
    return false
  }
  if (!SERVICE_NAME_PATTERN.test(name)) {
    ElMessage.warning(t('pages.winServices.validateServiceNamePattern'))
    return false
  }
  const binPath = createForm.binPath.trim()
  if (!binPath) {
    ElMessage.warning(t('pages.winServices.validateBinPathRequired'))
    return false
  }
  if (!binPath.toLowerCase().endsWith('.exe')) {
    ElMessage.warning(t('pages.winServices.validateBinPathNotExe'))
    return false
  }
  return true
}

/** 提交「新建服务」。 */
async function submitCreate(): Promise<void> {
  if (!validateCreateForm()) return
  submitting.value = true
  try {
    const r = await winServices.create({
      name: createForm.name.trim(),
      displayName: createForm.displayName.trim() || undefined,
      binPath: createForm.binPath.trim(),
      startMode: createForm.startMode,
      description: createForm.description.trim() || undefined,
    })
    createVisible.value = false
    ElMessage.success(t('pages.winServices.createOk', { name: r.name ?? createForm.name.trim() }))
    await loadServices()
  } catch (e) {
    ElMessage.error(formatHostError(e))
  } finally {
    submitting.value = false
  }
}

/** 提交「修改启动类型」。 */
async function submitStartMode(): Promise<void> {
  const row = startModeTarget.value
  if (!row) return
  submitting.value = true
  try {
    await winServices.setStartMode(row.name, startModeValue.value)
    startModeVisible.value = false
    ElMessage.success(t('pages.winServices.setStartModeOk', { mode: startModeText.value[startModeValue.value] }))
    await loadServices()
  } catch (e) {
    ElMessage.error(formatHostError(e))
  } finally {
    submitting.value = false
  }
}

/** 提交「修改服务」。 */
async function submitEdit(): Promise<void> {
  const row = editTarget.value
  if (!row) return
  submitting.value = true
  try {
    await winServices.update({
      name: row.name,
      displayName: editForm.displayName.trim(),
      description: editForm.description.trim(),
      startMode: editForm.startMode,
    })
    editVisible.value = false
    ElMessage.success(t('pages.winServices.setStartModeOk', { mode: startModeText.value[editForm.startMode] }))
    await loadServices()
  } catch (e) {
    ElMessage.error(formatHostError(e))
  } finally {
    submitting.value = false
  }
}

/**
 * 删除服务 —— 危险动作，必须输入服务名二次确认。
 *
 * @param row 目标服务
 */
async function deleteService(row: WinServiceItem): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t('pages.winServices.confirmDeleteService', { name: row.displayName }),
      t('pages.winServices.confirmTitle'),
      { type: 'warning' },
    )
  } catch {
    return
  }

  try {
    const { value } = await ElMessageBox.prompt(
      t('pages.winServices.confirmDeleteServiceInput', { name: row.name }),
      t('pages.winServices.confirmTitle'),
      {
        type: 'warning',
        confirmButtonText: t('pages.winServices.btnConfirm'),
        cancelButtonText: t('pages.winServices.btnCancel'),
        inputValidator: (input: string) =>
          input?.trim() === row.name ? true : t('pages.winServices.confirmDeleteServiceInput', { name: row.name }),
      },
    )
    if (value?.trim() !== row.name) return
  } catch {
    return
  }

  try {
    await winServices.remove(row.name)
    ElMessage.success(t('pages.winServices.deleteOk', { name: row.displayName }))
    await loadServices()
  } catch (e) {
    ElMessage.error(formatHostError(e))
  }
}

/**
 * 分发服务行的操作命令。
 *
 * 🔴 `el-dropdown` 的 command 是**字符串**，必须在这里转回具体动作。
 *
 * @param command 下拉项的命令标识
 * @param row 目标服务
 */
function onServiceCommand(command: string, row: WinServiceItem): void {
  switch (command) {
    case 'start':
    case 'stop':
    case 'restart':
      void svcAction(row, command);
      break;
    case 'startMode':
      openStartMode(row);
      break;
    case 'edit':
      openEdit(row);
      break;
    case 'delete':
      void deleteService(row);
      break;
    default:
      break;
  }
}

/* ---------- 计划任务 ---------- */
const tasks = ref<WinTaskItem[]>([])
const filteredTasks = computed(() => {
  const k = keyword.value.trim().toLowerCase()
  if (!k) return tasks.value
  // 任务名与位置都参与搜索：用户经常按文件夹（如 Microsoft\Windows）筛
  return tasks.value.filter(
    (task) => task.name.toLowerCase().includes(k) || task.location.toLowerCase().includes(k),
  )
})

/**
 * 触发器稳定标识 → 界面文案。
 *
 * 宿主回的是 `Daily,Logon` 这种逗号分隔的标识串（见 `TriggerTypeText`），
 * 这里逐项查词条，未知标识原样显示（宿主加了新类型也不至于显示空白）。
 */
const triggerText = (raw: string): string => {
  if (!raw) return '—'
  return raw
    .split(',')
    .filter(Boolean)
    .map((id) => {
      const key = `pages.winServices.taskTrigger.${id.charAt(0).toLowerCase()}${id.slice(1)}`
      const text = t(key)
      return text === key ? id : text
    })
    .join('、')
}

/**
 * 任务全路径（位置 + 任务名）。
 *
 * 宿主执行 `schtasks /tn` 需要完整路径；根目录任务的 location 是 `\`，
 * 不能再拼一个反斜杠（否则变成 `\\任务名`）。
 */
const taskFullPath = (row: WinTaskItem): string =>
  row.location === '\\' ? `\\${row.name}` : `${row.location}\\${row.name}`

/** 加载任务。 */
async function loadTasks(): Promise<void> {
  loading.value = true
  try {
    tasks.value = (await winServices.taskList()).tasks
    // 只有成功才标记「已加载」：失败时保留可重试（再次切回该 tab 会重查）
    tasksLoaded.value = true
  } catch (e) {
    ElMessage.error(t('pages.winServices.loadTasksFailed', { msg: formatHostError(e) }))
  } finally {
    loading.value = false
    markLoaded()
  }
}

/**
 * 计划任务状态 → 标签类型。
 *
 * 🔴 宿主现在走 Task Scheduler COM，状态是**稳定英文标识**
 *    （Ready / Running / Disabled / Queued / Unknown），不再随系统语言变化。
 *    旧版 schtasks 文本的中文「就绪/禁用」匹配保留，兼容宿主旧版本。
 *    这些是**系统状态标识**，不是界面文案，不该进词条表。
 */
const taskStatusTag = (s: string): 'success' | 'info' | 'danger' => {
  if (/^(Ready|Running)$/i.test(s) || /\u5c31\u7eea/.test(s)) return 'success' // 就绪
  if (/^Disabled$/i.test(s) || /\u7981\u7528/.test(s)) return 'danger' // 禁用
  return 'info'
}

/** 计划任务状态 → 界面文案（未知/空值回落到「未知」）。 */
const taskStatusLabel = (s: string): string => {
  const map: Record<string, string> = {
    ready: t('pages.winServices.taskStateReady'),
    running: t('pages.winServices.taskStateRunning'),
    disabled: t('pages.winServices.taskStateDisabled'),
    queued: t('pages.winServices.taskStateQueued'),
  }
  return map[s.toLowerCase()] ?? t('pages.winServices.taskStateUnknown')
}

/** 计划任务动作的动词（确认框 / 提示语里用） */
const TASK_VERBS = {
  run: 'pages.winServices.actionRun',
  end: 'pages.winServices.actionEnd',
  enable: 'pages.winServices.actionEnable',
  disable: 'pages.winServices.actionDisable',
  delete: 'pages.winServices.actionDelete',
} as const

/** 返回任务动作。 */
async function taskAction(row: WinTaskItem, action: keyof typeof TASK_VERBS): Promise<void> {
  const verb = t(TASK_VERBS[action])
  if (action === 'delete' || action === 'run') {
    try {
      await ElMessageBox.confirm(
        t('pages.winServices.confirmTask', { name: taskFullPath(row), verb }),
        t('pages.winServices.confirmTitle'),
        { type: 'warning' },
      )
    } catch {
      return
    }
  }
  try {
    await winServices.taskAction(taskFullPath(row), action)
    ElMessage.success(t('pages.winServices.taskOk', { verb }))
    if (action !== 'run') await loadTasks()
  } catch (e) {
    ElMessage.error(t('pages.winServices.serviceFailed', { verb, msg: formatHostError(e) }))
  }
}

/**
 * 各 tab 是否已加载过数据。
 *
 * 🔴 切 tab 不重新查询 —— `schtasks /query` 要枚举全量任务（含 \Microsoft\Windows
 *    下几百个），一次好几秒；每次切换都查会让页面在 tab 之间来回卡住。
 *    已加载过的 tab 切回去直接用缓存，需要新数据点右上角「刷新」。
 */
const servicesLoaded = ref(false)
const tasksLoaded = ref(false)

/** 加载内容；`force` 为 true 时无视缓存强制重新查询（刷新按钮用）。 */
function load(force = false): void {
  if (tab.value === 'services') {
    if (force || !servicesLoaded.value) void loadServices()
  } else if (force || !tasksLoaded.value) {
    void loadTasks()
  }
}

onMounted(() => {
  // 支持 ?tab=tasks 直接落到「计划任务」——自启动页的「去管理」跳转走这里，
  // 否则用户跳过来还停在服务列表，等于没跳到地方。
  if (route.query.tab === 'tasks') {
    tab.value = 'tasks'
  }
  load()
})

/** 切换标签页。 */
function switchTab(name: string | number): void {
  tab.value = name as 'services' | 'tasks'
  keyword.value = ''
  load()
}
</script>

<template>
  <div class="svc-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs :model-value="tab" @tab-change="switchTab">
            <el-tab-pane :label="t('pages.winServices.tabServices')" name="services" />
            <el-tab-pane :label="t('pages.winServices.tabTasks')" name="tasks" />
          </el-tabs>
          <div class="tools">
            <el-input v-model="keyword" :placeholder="t('pages.winServices.searchPlaceholder')" clearable style="width: 200px" />
            <el-button
              v-if="tab === 'services'"
              type="primary"
              :icon="Plus"
              @click="openCreate"
            >
              {{ t('pages.winServices.actionCreateService') }}
            </el-button>
            <el-button :icon="Refresh" :loading="loading" @click="load(true)">{{ t('pages.winServices.refresh') }}</el-button>
          </div>
        </div>
      </template>

      <!-- 🔴 首屏用骨架屏占位（页面原本是空的）；内部刷新保留表格遮罩，不清空结构 -->
      <PageSkeleton v-if="firstLoad" variant="list" :rows="8" />

      <el-table v-else-if="tab === 'services'" v-loading="loading" :data="filteredServices" size="small" height="100%">
        <el-table-column :label="t('pages.winServices.colDisplayName')" min-width="220" show-overflow-tooltip>
          <template #default="{ row }">{{ row.displayName }}</template>
        </el-table-column>
        <el-table-column prop="name" :label="t('pages.winServices.colServiceName')" min-width="180" show-overflow-tooltip />
        <el-table-column :label="t('pages.winServices.colStatus')" width="90">
          <template #default="{ row }">
            <el-tag :type="statusTag(row.status)" size="small">{{ statusText(row.status) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colStartType')" width="110">
          <template #default="{ row }">{{ startModeLabel(row) }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colActions')" width="110" align="center" fixed="right">
          <template #default="{ row }">
            <RowActionMenu
              :items="[
                { command: 'start', label: t('pages.winServices.actionStart'), icon: VideoPlay, disabled: row.status === 'Running' },
                { command: 'stop', label: t('pages.winServices.actionStop'), icon: VideoPause, disabled: !row.canStop },
                { command: 'restart', label: t('pages.winServices.actionRestart'), icon: RefreshRight, disabled: row.status !== 'Running' || !row.canStop },
                { command: 'startMode', label: t('pages.winServices.actionSetStartMode'), icon: Setting },
                { command: 'edit', label: t('pages.winServices.actionEdit'), icon: Edit },
                { command: 'delete', label: t('pages.winServices.actionDeleteService'), icon: Delete, danger: true, divided: true },
              ]"
              @command="(c: string) => onServiceCommand(c, row)"
            />
          </template>
        </el-table-column>

        <!--
          空表引导：表格按 100% 高度撑满卡片，空数据时下方会留出大片空白。
          用 #empty 插槽把这片空白变成可操作区（说明 + 下一步），
          而不是只显示一行"暂无数据"（用户无法判断是没数据还是加载失败）。
        -->
        <template #empty>
          <div class="table-empty">
            <p class="table-empty__text">{{ t('pages.winServices.emptyServices') }}</p>
            <div class="table-empty__actions">
              <el-button v-if="keyword" :icon="Delete" @click="keyword = ''">{{
                t('pages.winServices.clearKeyword')
              }}</el-button>
              <el-button v-else type="primary" plain :icon="Plus" @click="openCreate">{{
                t('pages.winServices.actionCreateService')
              }}</el-button>
            </div>
          </div>
        </template>
      </el-table>

      <el-table v-else v-loading="loading" :data="filteredTasks" size="small" height="100%">
        <!-- 🔴 任务名只显示叶子名（如 DouyinGuard），悬停给出完整路径 + 任务自带描述，
             否则用户看不出这条任务到底是干什么的（用户已就此反馈过一次）。 -->
        <el-table-column :label="t('pages.winServices.colTaskName')" min-width="240">
          <template #default="{ row }">
            <el-tooltip placement="top-start" :show-after="250" popper-class="svc-task-tip">
              <template #content>
                <div class="svc-task-tip__line">
                  <span class="svc-task-tip__label">{{ t('pages.winServices.tipFullPath') }}</span>
                  <span>{{ taskFullPath(row) }}</span>
                </div>
                <div class="svc-task-tip__line">
                  <span class="svc-task-tip__label">{{ t('pages.winServices.tipDescription') }}</span>
                  <span :class="{ 'svc-task-tip__muted': !row.description }">
                    {{ row.description || t('pages.winServices.tipNoDescription') }}
                  </span>
                </div>
              </template>
              <span class="task-name">{{ row.name }}</span>
            </el-tooltip>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colNextRun')" width="160">
          <template #default="{ row }">
            <span :class="{ 'cell-empty': !row.nextRun }">{{ row.nextRun || '—' }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colTriggers')" min-width="160">
          <template #default="{ row }">
            <span :class="{ 'cell-empty': !row.triggers }">{{ triggerText(row.triggers) }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colLocation')" min-width="200" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="mono location">{{ row.location }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colStatus')" width="100">
          <template #default="{ row }">
            <el-tag :type="taskStatusTag(row.status)" size="small">{{ taskStatusLabel(row.status) }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.winServices.colActions')" width="110" align="center" fixed="right">
          <template #default="{ row }">
            <RowActionMenu
              :items="[
                { command: 'run', label: t('pages.winServices.actionRun'), icon: CaretRight },
                { command: 'end', label: t('pages.winServices.actionEnd'), icon: CircleClose },
                { command: 'enable', label: t('pages.winServices.actionEnable'), icon: SwitchButton },
                { command: 'disable', label: t('pages.winServices.actionDisable'), icon: TurnOff },
                { command: 'delete', label: t('pages.winServices.actionDelete'), icon: Delete, danger: true, divided: true },
              ]"
              @command="(c: string) => taskAction(row, c as 'run' | 'end' | 'enable' | 'disable' | 'delete')"
            />
          </template>
        </el-table-column>

        <!-- 空表引导：同服务列表，用说明 + 下一步动作填满空白区 -->
        <template #empty>
          <div class="table-empty">
            <p class="table-empty__text">{{ t('pages.winServices.emptyTasks') }}</p>
            <div class="table-empty__actions">
              <el-button v-if="keyword" :icon="Delete" @click="keyword = ''">{{
                t('pages.winServices.clearKeyword')
              }}</el-button>
              <el-button v-else :icon="Refresh" :loading="loading" @click="load(true)">{{
                t('pages.winServices.refresh')
              }}</el-button>
            </div>
          </div>
        </template>
      </el-table>
    </el-card>

    <!-- 新建服务 -->
    <el-dialog
      v-model="createVisible"
      :title="t('pages.winServices.dialogCreateTitle')"
      width="520px"
      :close-on-click-modal="false"
    >
      <el-form label-width="96px" label-position="left">
        <el-form-item :label="t('pages.winServices.labelServiceName')" required>
          <el-input v-model="createForm.name" :placeholder="t('pages.winServices.labelServiceName')" clearable />
          <div class="field-hint">{{ t('pages.winServices.hintServiceName') }}</div>
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelDisplayName')">
          <el-input v-model="createForm.displayName" :placeholder="t('pages.winServices.labelDisplayName')" clearable />
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelBinPath')" required>
          <div class="field-inline">
            <el-input v-model="createForm.binPath" :placeholder="t('pages.winServices.labelBinPath')" clearable />
            <el-button :icon="Setting" @click="browseBinPath">{{ t('pages.winServices.btnBrowse') }}</el-button>
          </div>
          <div class="field-hint">{{ t('pages.winServices.hintBinPath') }}</div>
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelStartMode')">
          <el-radio-group v-model="createForm.startMode">
            <el-radio value="auto">{{ t('pages.winServices.startModeAuto') }}</el-radio>
            <el-radio value="delayed-auto">{{ t('pages.winServices.startModeDelayedAuto') }}</el-radio>
            <el-radio value="manual">{{ t('pages.winServices.startModeManual') }}</el-radio>
            <el-radio value="disabled">{{ t('pages.winServices.startModeDisabled') }}</el-radio>
          </el-radio-group>
          <div v-if="createForm.startMode === 'delayed-auto'" class="field-hint">
            {{ t('pages.winServices.hintDelayedAuto') }}
          </div>
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelDescription')">
          <el-input v-model="createForm.description" type="textarea" :rows="3" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="createVisible = false">{{ t('pages.winServices.btnCancel') }}</el-button>
        <el-button type="primary" :loading="submitting" :icon="Check" @click="submitCreate">
          {{ t('pages.winServices.btnConfirm') }}
        </el-button>
      </template>
    </el-dialog>

    <!-- 修改启动类型 -->
    <el-dialog
      v-model="startModeVisible"
      :title="t('pages.winServices.dialogSetStartModeTitle')"
      width="420px"
    >
      <el-radio-group v-model="startModeValue" class="mode-group">
        <el-radio value="auto">{{ t('pages.winServices.startModeAuto') }}</el-radio>
        <el-radio value="delayed-auto">{{ t('pages.winServices.startModeDelayedAuto') }}</el-radio>
        <el-radio value="manual">{{ t('pages.winServices.startModeManual') }}</el-radio>
        <el-radio value="disabled">{{ t('pages.winServices.startModeDisabled') }}</el-radio>
      </el-radio-group>
      <div v-if="startModeValue === 'delayed-auto'" class="field-hint">
        {{ t('pages.winServices.hintDelayedAuto') }}
      </div>
      <template #footer>
        <el-button @click="startModeVisible = false">{{ t('pages.winServices.btnCancel') }}</el-button>
        <el-button type="primary" :loading="submitting" :icon="Check" @click="submitStartMode">
          {{ t('pages.winServices.btnConfirm') }}
        </el-button>
      </template>
    </el-dialog>

    <!-- 修改服务 -->
    <el-dialog
      v-model="editVisible"
      :title="t('pages.winServices.dialogEditTitle')"
      width="480px"
    >
      <el-form label-width="96px" label-position="left">
        <el-form-item :label="t('pages.winServices.labelServiceName')">
          <el-input :model-value="editTarget?.name" disabled />
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelDisplayName')">
          <el-input v-model="editForm.displayName" clearable />
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelStartMode')">
          <el-radio-group v-model="editForm.startMode">
            <el-radio value="auto">{{ t('pages.winServices.startModeAuto') }}</el-radio>
            <el-radio value="delayed-auto">{{ t('pages.winServices.startModeDelayedAuto') }}</el-radio>
            <el-radio value="manual">{{ t('pages.winServices.startModeManual') }}</el-radio>
            <el-radio value="disabled">{{ t('pages.winServices.startModeDisabled') }}</el-radio>
          </el-radio-group>
          <div v-if="editForm.startMode === 'delayed-auto'" class="field-hint">
            {{ t('pages.winServices.hintDelayedAuto') }}
          </div>
        </el-form-item>
        <el-form-item :label="t('pages.winServices.labelDescription')">
          <el-input v-model="editForm.description" type="textarea" :rows="3" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="editVisible = false">{{ t('pages.winServices.btnCancel') }}</el-button>
        <el-button type="primary" :loading="submitting" :icon="Check" @click="submitEdit">
          {{ t('pages.winServices.btnConfirm') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.svc-page {
  height: 100%;
  display: flex;
  min-height: 0;

  .main-card {
    flex: 1;
    min-width: 0;
    /* 🔴 flex 子项默认 min-height:auto → 表格内容会把卡片撑破，页面出现纵向滚动 */
    min-height: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
    }
  }
}

/* 空表引导：表格 height=100% 撑满卡片，空数据时下方是大片空白 ——
   用「说明 + 下一步动作」把它变成可操作区域，而不是只有一行"暂无数据" */
.table-empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--yd-space-3);
  padding: var(--yd-space-6) 0;
}

.table-empty__text {
  margin: 0;
  font-size: var(--yd-font-sm);
  color: var(--yd-text-secondary);
}

.table-empty__actions {
  display: flex;
  gap: var(--yd-space-2);
}

.head {
  display: flex;
  align-items: center;
  gap: 16px;

  :deep(.el-tabs) {
    flex: 1;

    .el-tabs__header {
      margin-bottom: 0;
    }
  }

  .tools {
    display: flex;
    gap: 8px;
  }
}

/* 表单里的「输入框 + 浏览按钮」并排 */
.field-inline {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;

  .el-input {
    flex: 1;
    min-width: 0;
  }
}

/* 字段下方的灰色说明文字 */
.field-hint {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
  line-height: 1.4;
  margin-top: 2px;
}

/* 启动类型单选组：竖排排列，避免四档横排把弹窗撑宽 */
.mode-group {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 8px;
}

/* 任务名稍微加重，位置用等宽字体（一眼能分出「哪个任务」「在哪个文件夹」） */
.task-name {
  display: block;
  font-weight: 500;
  cursor: help;
  /* 超长任务名省略：不加这条会把列撑宽并挤掉后面几列 */
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.location {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

/* 空值占位（从不触发 / 触发器未知）弱化成次要色，避免看起来像加载失败 */
.cell-empty {
  color: var(--el-text-color-placeholder);
}
</style>

<!-- 任务名悬停气泡：EP 把 popper 挂到 body 上，scoped 样式选不中，只能写全局。
     只调排版，不改底色 —— EP 默认气泡深浅主题都有对比度。 -->
<style lang="scss">
.svc-task-tip.el-popper {
  max-width: 460px;
  padding: 8px 10px;
  font-size: var(--yd-font-sm);
  line-height: 1.6;

  .svc-task-tip__line + .svc-task-tip__line {
    margin-top: 2px;
  }

  .svc-task-tip__line {
    /* 任务路径可能很长，没有断点时必须能强制折行，否则气泡被撑出屏幕 */
    overflow-wrap: anywhere;
  }

  .svc-task-tip__label {
    margin-right: 4px;
    /* 气泡底色由 EP 按主题决定，不能用文字色变量（深浅不定），用透明度弱化 */
    opacity: 0.65;
  }

  .svc-task-tip__muted {
    opacity: 0.45;
  }
}
</style>
