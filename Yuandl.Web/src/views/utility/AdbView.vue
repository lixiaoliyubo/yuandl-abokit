<!--
  工具：ADB 工具（菜单：其他工具）
  路由：/utility/adb
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、hostApi.adb、@/api/bridge、@/api/messages

  页面结构（单设备工作台）：
    左栏 = 连接方式 / 设备列表 / ADB 服务入口
    右栏 = 设备头（返回/名称/序列号/刷新）+ 5 个标签页
           设备信息 / 屏幕控制 / 文件管理 / 应用管理 / Shell 命令
-->
<script setup lang="ts">
import { computed, onMounted, reactive, ref } from "vue";
import { useRouter } from "vue-router";
import {
  ArrowLeft,
  Box,
  Cellphone,
  ChatDotSquare,
  Connection,
  FolderOpened,
  Monitor,
  Refresh,
} from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge";
import { HostMessageNames } from "@/api/messages";
import type {
  AdbApkPayload,
  AdbAppsPayload,
  AdbDevicePayload,
  AdbEnvCheckPayload,
  AdbLogEntryPayload,
} from "@/api/messages";
import { useFirstLoad } from "@/composables/useFirstLoad";
import PageSkeleton from "@/components/PageSkeleton.vue";
import AdbConnectionRail from "./adb/AdbConnectionRail.vue";
import AdbDeviceInfoPanel from "./adb/AdbDeviceInfoPanel.vue";
import AdbScreenPanel from "./adb/AdbScreenPanel.vue";
import AdbFilePanel from "./adb/AdbFilePanel.vue";
import AdbAppsPanel from "./adb/AdbAppsPanel.vue";
import AdbShellPanel from "./adb/AdbShellPanel.vue";

defineOptions({ name: "utility-adb" });

const { t, te } = useI18n();
const router = useRouter();

/** 宿主桥接是否可用 */
const nativeBridgeAvailable = isDomainAvailable("native");

/** 页面状态（宿主推送/快照回填） */
const state = reactive({
  adbPath: "",
  isOperationInProgress: false,
  isOpenLog: false,
  installRunning: false,
  /** 正在录屏的设备序列号（空串表示没有录屏） */
  screenRecordDeviceId: "",
  devices: [] as AdbDevicePayload[],
});

/** 当前选中的设备 ID */
const selectedDeviceId = ref("");
/** 已安装应用（应用管理页持有并回写） */
const installedApps = ref<AdbApkPayload[]>([]);
/** 是否显示系统应用 */
const showSystemApps = ref(false);
/** logcat 内容 */
const logContent = ref("");
/** 输出日志（宿主只回词条键/参数或原文） */
const logEntries = ref<AdbLogEntryPayload[]>([]);

/** 当前标签页 */
const activeTab = ref<"info" | "screen" | "files" | "apps" | "shell">("info");

/** ADB 设置 / 帮助诊断弹窗 */
const settingsVisible = ref(false);
const diagnosticsVisible = ref(false);
/** 最近一次环境检查结果 */
const envCheck = ref<AdbEnvCheckPayload | null>(null);
/** 是否正在检查环境 */
const envChecking = ref(false);

/** 首屏加载态 */
const { firstLoad, markLoaded } = useFirstLoad();

/** 标签页定义 */
const tabs = [
  { key: "info", label: "pages.adb.layout.tabs.info", icon: Cellphone },
  { key: "screen", label: "pages.adb.layout.tabs.screen", icon: Monitor },
  { key: "files", label: "pages.adb.layout.tabs.files", icon: FolderOpened },
  { key: "apps", label: "pages.adb.layout.tabs.apps", icon: Box },
  { key: "shell", label: "pages.adb.layout.tabs.shell", icon: ChatDotSquare },
] as const;

/** 当前选中的设备对象 */
const currentDevice = computed(
  () => state.devices.find((d) => d.id === selectedDeviceId.value) ?? null,
);

/** ADB 服务是否可用（检测到 adb 路径或有设备） */
const serviceReady = computed(() => !!state.adbPath || state.devices.length > 0);

/** 当前设备是否正在录屏（只认「本机」的录屏，避免切换设备串台） */
const isRecordingCurrent = computed(
  () => !!currentDevice.value && state.screenRecordDeviceId === currentDevice.value.id,
);

/**
 * 渲染后的输出日志整段文本。
 * 宿主只给 `messageKey + messageParams`（或外部工具原文 `detail`），
 * 这里按当前语言逐行渲染，切换语言时整段自动跟着变。
 */
const outputLog = computed(() =>
  logEntries.value
    .map((entry) => {
      const body = entry.messageKey
        ? te(entry.messageKey)
          ? t(entry.messageKey, entry.messageParams ?? {})
          : entry.messageKey
        : (entry.detail ?? "");
      return body ? `[${entry.time}] ${body}` : "";
    })
    .filter(Boolean)
    .join("\n"),
);

/** 统一错误提示 */
function showError(cause: unknown): void {
  ElMessage.warning(formatHostError(cause));
}

/** 设备状态文案 */
function stateText(device: AdbDevicePayload): string {
  // C# DeviceState：0 未知 / 1 离线 / 2 在线 / 3 未授权 / 4 启动中
  const keys = [
    "pages.adb.deviceStates.unknown",
    "pages.adb.deviceStates.offline",
    "pages.adb.deviceStates.online",
    "pages.adb.deviceStates.unauthorized",
    "pages.adb.deviceStates.starting",
  ];
  const key = keys[device.state];
  return key ? t(key) : t("pages.adb.deviceStates.unknown");
}

/** 设备状态标签颜色 */
function stateTagType(
  device: AdbDevicePayload,
): "success" | "info" | "danger" | "warning" {
  if (device.state === 2) return "success";
  if (device.state === 3) return "danger";
  if (device.state === 4) return "warning";
  return "info";
}

/** 选中设备（切换设备时清空上一台设备的应用缓存） */
function selectDevice(deviceId: string): void {
  applySelection(deviceId);
}

/**
 * 应用选中项：只有真正切换设备时才清空应用列表，
 * 避免刷新设备列表时把已加载的应用清掉。
 * @param deviceId 目标设备 ID
 */
function applySelection(deviceId: string): void {
  if (deviceId === selectedDeviceId.value) return;
  selectedDeviceId.value = deviceId;
  installedApps.value = [];
}

/**
 * 设备列表更新后，保证选中项始终有效：
 * 1) 当前选中仍在列表中则保留；
 * 2) 否则优先选第一台在线设备；
 * 3) 再退化为第一台设备。
 */
function syncSelection(): void {
  if (state.devices.some((d) => d.id === selectedDeviceId.value)) return;
  const online = state.devices.find((d) => d.state === 2);
  applySelection(online?.id ?? state.devices[0]?.id ?? "");
}

/** 刷新设备列表 */
async function refreshDevices(): Promise<void> {
  if (state.isOperationInProgress) return;
  state.isOperationInProgress = true;
  try {
    const result = await hostApi.adb.refreshDevices();
    state.devices = result.devices;
    syncSelection();
  } catch (cause) {
    showError(cause);
  } finally {
    state.isOperationInProgress = false;
  }
}

/** 连接/断开当前设备 */
async function toggleConnect(): Promise<void> {
  if (!currentDevice.value) return;
  try {
    await hostApi.adb.connect(currentDevice.value.id);
    await refreshDevices();
  } catch (cause) {
    showError(cause);
  }
}

/** 检查 ADB 环境 */
async function checkEnvironment(): Promise<void> {
  if (envChecking.value) return;
  envChecking.value = true;
  try {
    envCheck.value = await hostApi.adb.checkEnvironment();
    const pass =
      envCheck.value.hasJava &&
      envCheck.value.hasPlatformTools &&
      envCheck.value.hasEmulator &&
      envCheck.value.hasSystemImages &&
      envCheck.value.hasAvdHome &&
      envCheck.value.hasSimulator;
    pass
      ? ElMessage.success(t("pages.adb.msg.envCheckPassed"))
      : ElMessage.warning(t("pages.adb.msg.envCheckFailed"));
  } catch (cause) {
    showError(cause);
  } finally {
    envChecking.value = false;
  }
}

/** 安装/取消安装 ADB 环境 */
async function toggleInstallEnvironment(): Promise<void> {
  try {
    await hostApi.adb.installEnvironment();
  } catch (cause) {
    showError(cause);
  }
}

/** 返回上一页 */
function goBack(): void {
  router.back();
}

/** 应用列表刷新完成 */
function onAppsUpdated(apps: AdbApkPayload[]): void {
  installedApps.value = apps;
}

/**
 * 录屏状态变化（开始/停止后由屏幕面板回调）。
 * @param recording 是否正在录屏
 */
function onRecordingChange(recording: boolean): void {
  state.screenRecordDeviceId = recording ? (currentDevice.value?.id ?? "") : "";
}

/** ADB 状态推送 */
function onAdbState(payload: unknown): void {
  const p = payload as {
    isOperationInProgress: boolean;
    isOpenLog: boolean;
    installRunning: boolean;
    adbPath: string;
    isScreenRecording?: boolean;
    screenRecordDeviceId?: string;
    devices?: AdbDevicePayload[];
  };
  state.isOperationInProgress = p.isOperationInProgress;
  state.isOpenLog = p.isOpenLog;
  state.installRunning = p.installRunning;
  state.adbPath = p.adbPath;
  state.screenRecordDeviceId = p.screenRecordDeviceId ?? "";
  if (p.devices) {
    state.devices = p.devices;
    syncSelection();
  }
}

/** 输出日志推送 */
function onAdbOutput(payload: unknown): void {
  logEntries.value =
    (payload as { entries: AdbLogEntryPayload[] }).entries ?? [];
}

/** logcat 推送 */
function onAdbLogcat(payload: unknown): void {
  logContent.value = (payload as { content: string }).content;
}

/** 应用信息后台补全推送（整段列表替换） */
function onAdbApps(payload: unknown): void {
  installedApps.value = (payload as AdbAppsPayload).apps ?? [];
}

// 初始化
onMounted(async () => {
  // 宿主不可用时也要结束骨架屏，否则页面永远卡在加载态
  if (!nativeBridgeAvailable) {
    markLoaded();
    return;
  }

  onHostEvent("adb.state", onAdbState);
  onHostEvent("adb.output", onAdbOutput);
  onHostEvent("adb.logcat", onAdbLogcat);
  onHostEvent(HostMessageNames.AdbApps, onAdbApps);

  try {
    const snapshot = await hostApi.adb.getSnapshot();
    state.adbPath = snapshot.adbPath;
    state.isOperationInProgress = snapshot.isOperationInProgress;
    state.isOpenLog = snapshot.isOpenLog;
    state.installRunning = snapshot.installRunning;
    state.screenRecordDeviceId = snapshot.screenRecordDeviceId ?? "";
    state.devices = snapshot.devices;
    // 先同步选中设备（可能清空旧列表），再灌入快照里的应用，避免刚加载就被清空
    syncSelection();
    installedApps.value = snapshot.installedApps;
    logEntries.value = snapshot.logEntries ?? [];
    logContent.value = snapshot.logContent;
  } catch (cause) {
    showError(cause);
  } finally {
    markLoaded();
  }

  // 进入页面自动刷新一次设备，避免插着手机进来看到空列表
  void refreshDevices();
});
</script>

<template>
  <div class="adb-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.adb.bridgeTitle')"
    />

    <PageSkeleton v-else-if="firstLoad" />

    <div v-else class="adb-shell">
      <!-- 左侧连接栏 -->
      <AdbConnectionRail
        :devices="state.devices"
        :selected-id="selectedDeviceId"
        :service-ready="serviceReady"
        :adb-path="state.adbPath"
        :install-running="state.installRunning"
        @select="selectDevice"
        @refresh="refreshDevices"
        @check-environment="checkEnvironment"
        @install-environment="toggleInstallEnvironment"
        @open-settings="settingsVisible = true"
        @open-diagnostics="diagnosticsVisible = true"
      />

      <!-- 右侧主区 -->
      <section class="adb-main">
        <header class="dev-head">
          <el-button text circle :icon="ArrowLeft" @click="goBack" />
          <div class="dev-head__icon">
            <el-icon><Cellphone /></el-icon>
          </div>
          <div class="dev-head__meta">
            <div class="dev-head__name">
              {{ currentDevice?.displayName || currentDevice?.name || "ADB Link" }}
            </div>
            <div class="dev-head__serial adb-mono">
              {{ currentDevice?.serialNumber || currentDevice?.id || t("pages.adb.layout.noDevices") }}
            </div>
          </div>

          <el-tag
            v-if="currentDevice"
            :type="stateTagType(currentDevice)"
            size="small"
            effect="light"
          >
            {{ stateText(currentDevice) }}
          </el-tag>

          <div class="dev-head__actions">
            <el-button
              v-if="currentDevice && !currentDevice.isEmulator"
              size="small"
              :icon="Connection"
              @click="toggleConnect"
            >
              {{ currentDevice.state === 2 ? t("pages.adb.menuDisconnect") : t("pages.adb.menuConnect") }}
            </el-button>
            <el-button
              size="small"
              type="primary"
              :icon="Refresh"
              :loading="state.isOperationInProgress"
              @click="refreshDevices"
            >
              {{ t("pages.adb.layout.refresh") }}
            </el-button>
          </div>
        </header>

        <!-- 标签页 -->
        <nav class="dev-tabs">
          <button
            v-for="tab in tabs"
            :key="tab.key"
            class="dev-tabs__item"
            :class="{ 'dev-tabs__item--active': activeTab === tab.key }"
            type="button"
            @click="activeTab = tab.key"
          >
            <el-icon><component :is="tab.icon" /></el-icon>
            <span>{{ t(tab.label) }}</span>
          </button>
        </nav>

        <!-- 内容区 -->
        <div class="adb-body">
          <AdbDeviceInfoPanel
            v-if="activeTab === 'info'"
            :device="currentDevice"
          />
          <AdbScreenPanel
            v-else-if="activeTab === 'screen'"
            :device="currentDevice"
            :log-content="logContent"
            :is-open-log="state.isOpenLog"
            :is-recording="isRecordingCurrent"
            @recording-change="onRecordingChange"
          />
          <AdbFilePanel
            v-else-if="activeTab === 'files'"
            :device="currentDevice"
          />
          <AdbAppsPanel
            v-else-if="activeTab === 'apps'"
            v-model:show-system-apps="showSystemApps"
            :device="currentDevice"
            :apps="installedApps"
            :install-running="state.installRunning"
            @update:apps="onAppsUpdated"
          />
          <AdbShellPanel
            v-else
            :device="currentDevice"
            :output="outputLog"
            :adb-path="state.adbPath"
          />
        </div>
      </section>
    </div>

    <!-- ADB 设置 -->
    <el-dialog v-model="settingsVisible" width="520px" :title="t('pages.adb.layout.adbSettings')">
      <div class="dialog-block">
        <div class="dialog-label">ADB 路径</div>
        <el-input :model-value="state.adbPath || 'adb'" readonly class="adb-mono" />
      </div>
      <div class="adb-toolbar dialog-actions">
        <el-button :loading="envChecking" @click="checkEnvironment">
          {{ t("pages.adb.btnCheckEnvironment") }}
        </el-button>
        <el-button type="primary" @click="toggleInstallEnvironment">
          {{ state.installRunning ? t("pages.adb.btnCancelInstall") : t("pages.adb.btnInstallEnvironment") }}
        </el-button>
      </div>
    </el-dialog>

    <!-- 帮助与诊断 -->
    <el-dialog
      v-model="diagnosticsVisible"
      width="560px"
      :title="t('pages.adb.layout.helpDiagnostics')"
    >
      <div v-if="!envCheck" class="adb-empty">{{ t("pages.adb.msg.envCheckFailed") }}</div>
      <div v-else class="diag-grid">
        <div class="diag-row">
          <span>Java</span>
          <el-tag :type="envCheck.hasJava ? 'success' : 'danger'" size="small">
            {{ envCheck.hasJava ? "OK" : "—" }}
          </el-tag>
        </div>
        <div class="diag-row">
          <span>Platform Tools</span>
          <el-tag :type="envCheck.hasPlatformTools ? 'success' : 'danger'" size="small">
            {{ envCheck.hasPlatformTools ? "OK" : "—" }}
          </el-tag>
        </div>
        <div class="diag-row">
          <span>Emulator</span>
          <el-tag :type="envCheck.hasEmulator ? 'success' : 'danger'" size="small">
            {{ envCheck.hasEmulator ? "OK" : "—" }}
          </el-tag>
        </div>
        <div class="diag-row">
          <span>System Images</span>
          <el-tag :type="envCheck.hasSystemImages ? 'success' : 'danger'" size="small">
            {{ envCheck.hasSystemImages ? "OK" : "—" }}
          </el-tag>
        </div>
        <div class="diag-row">
          <span>ANDROID_AVD_HOME</span>
          <el-tag :type="envCheck.hasAvdHome ? 'success' : 'danger'" size="small">
            {{ envCheck.hasAvdHome ? "OK" : "—" }}
          </el-tag>
        </div>
        <div class="diag-row">
          <span>模拟器 / 第三方模拟器</span>
          <el-tag :type="envCheck.hasSimulator ? 'success' : 'danger'" size="small">
            {{ envCheck.hasSimulator ? "OK" : "—" }}
          </el-tag>
        </div>
      </div>
      <template #footer>
        <el-button :loading="envChecking" @click="checkEnvironment">
          {{ t("pages.adb.btnCheckEnvironment") }}
        </el-button>
        <el-button @click="diagnosticsVisible = false">
          {{ t("pages.adb.btnClose") }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style lang="scss" scoped>
.adb-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.adb-shell {
  display: flex;
  flex: 1;
  min-height: 0;
  background: var(--el-bg-color);
  border: 1px solid var(--ydl-surface-border);
  border-radius: var(--ydl-radius-xl);
  overflow: hidden;
}

.adb-main {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
}

.dev-head {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-3);
  padding: var(--ydl-space-3) var(--ydl-space-4);
  border-bottom: 1px solid var(--ydl-surface-border);
  flex: none;
}

.dev-head__icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 36px;
  height: 36px;
  flex: none;
  border-radius: var(--ydl-radius-lg);
  background: var(--el-color-primary-light-9);
  color: var(--el-color-primary);
  font-size: 18px;
}

.dev-head__meta {
  min-width: 0;
  flex: 1;
}

.dev-head__name {
  font-size: 15px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dev-head__serial {
  font-size: 11px;
  color: var(--ydl-text-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.dev-head__actions {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  flex: none;
}

.dev-head__actions :deep(.el-button) {
  margin-left: 0;
}

.dev-tabs {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-1);
  padding: 0 var(--ydl-space-4);
  border-bottom: 1px solid var(--ydl-surface-border);
  flex: none;
  overflow-x: auto;
}

.dev-tabs__item {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: var(--ydl-space-3) var(--ydl-space-3) calc(var(--ydl-space-3) - 1px);
  border: none;
  border-bottom: 2px solid transparent;
  background: transparent;
  color: var(--ydl-text-secondary);
  font-size: 13px;
  cursor: pointer;
  white-space: nowrap;
  transition: color 0.15s ease, border-color 0.15s ease;
}

.dev-tabs__item:hover {
  color: var(--ydl-text-primary);
}

.dev-tabs__item--active {
  color: var(--el-color-primary);
  border-bottom-color: var(--el-color-primary);
  font-weight: 600;
}

.adb-body {
  flex: 1;
  min-height: 0;
  padding: var(--ydl-space-4);
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.adb-body > * {
  flex: 1;
  min-height: 0;
}

// 全局样式把 .el-button--small 统一放大到 32px（可读性规则），
// ADB 工作台内容区需要真正的紧凑尺寸，这里用更高特异性恢复 EP 原生 24px。
// 字号保持全局下限不变，只压缩高度与横向内边距。
.adb-page .adb-body :deep(.el-button--small) {
  height: 24px;
  padding: 0 8px;
}

.adb-page .adb-body :deep(.el-button--small.is-circle) {
  width: 24px;
  padding: 0;
}

.dialog-block {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.dialog-label {
  font-size: 12px;
  color: var(--ydl-text-secondary);
}

.dialog-actions {
  margin-top: var(--ydl-space-4);
}

.dialog-actions :deep(.el-button) {
  margin-left: 0;
}

.diag-grid {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.diag-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border-radius: var(--ydl-radius-md);
  background: var(--ydl-surface-sunken);
  font-size: 13px;
  color: var(--ydl-text-regular);
}

@media (max-width: 900px) {
  .adb-shell {
    flex-direction: column;
  }

  .adb-shell :deep(.rail) {
    width: auto;
    border-right: none;
    border-bottom: 1px solid var(--ydl-surface-border);
    max-height: 220px;
  }
}
</style>
