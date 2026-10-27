<script setup lang="ts">
import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  reactive,
  ref,
} from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import {
  ArrowDown,
  Delete,
  Document,
  Link,
  List,
  Monitor,
  Moon,
  Picture,
  Refresh,
  RefreshRight,
  Sunny,
  VideoPause,
  VideoPlay,
} from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge";
import type {
  AdbApkPayload,
  AdbDevicePayload,
  AdbEnvCheckPayload,
  AdbLogEntryPayload,
} from "@/api/messages";
defineOptions({ name: "utility-adb" });

/**
 * ADB 工具
 * ----------------------------------------------------------------------------
 * 业务编排全部在宿主 `AdbSession`，本页只负责表单态与展示：
 *
 *   顶栏   = 检查环境 / 安装环境(↔取消安装) / 刷新设备 + 平板启动 / 显示系统应用
 *   左栏   = APK管理(ADB路径+选择ADB / APK文件+选择APK / 覆盖安装+安装APK)
 *            文件传输(PC路径+选择 / 手机路径 / 推送到手机 / 从手机拉取)
 *            ADB服务管理(获取版本 / 启动服务 / 关闭服务)
 *            Shell命令(输入+执行)
 *   右上   = 设备表格（ID/名称/类型/状态/管理下拉）
 *   右下   = 应用列表（图标/名称/包名/版本/管理下拉）⇄ 查看日志时切换为 logcat 面板
 *   底部   = 进度条(刷新中) + 输出日志（深底等宽字体，自动滚到底）
 *
 * 行为要点：
 *  1. 「友情提示」类拦截在宿主以 `AdbWarning` 失败码返回 → ElMessage.warning；
 *     其余结果走 `adb.output` 推送的输出日志，两条通道语义正交；
 *  2. 菜单项可见性：启动/停止仅模拟器可见；
 *     重启到Recovery/连接/截屏/投屏/点亮/熄屏仅物理设备可见；
 *  3. 应用图标是**本地临时文件路径**（aapt 解析时落盘），前端经 `file.ReadBase64` 转 dataUrl；
 *  4. 卸载日志打的是"所选 APK 文件名"（历史怪癖，忠实保留）；
 *  5. 输出日志/logcat 都是**整段**推送（每次整串赋值），非增量。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t, te } = useI18n();

// ---------------------------------------------------------------- 状态
const state = reactive({
  adbPath: "",
  isOperationInProgress: false,
  isOpenLog: false,
  installRunning: false,
  connectButtonAppearance: "Primary",
  devices: [] as AdbDevicePayload[],
  installedApps: [] as AdbApkPayload[],
});

/** 表单态（PcFilePath/PhoneFilePath/ShellCommand/SelectApkFile 等，由前端持有） */
const form = reactive({
  isTablet: false,
  showSystemApps: false,
  selectApkFile: "",
  isReinstall: false,
  pcFilePath: "",
  phoneFilePath: "",
  shellCommand: "",
});

/** 输出日志（宿主只回词条键/参数或原始输出，句子由前端按当前语言渲染） */
const logEntries = ref<AdbLogEntryPayload[]>([]);

/**
 * 渲染后的输出日志整段文本。
 *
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
const logContent = ref("");

/** 选中的设备 / 应用（旧 VM 的 SelectedDevice / SelectedApk） */
const selectedDeviceId = ref("");
const selectedApk = ref<AdbApkPayload | null>(null);

/** 应用图标缓存：packageName → dataUrl（icon 字段是本地路径，需转 base64） */
const iconCache = reactive<Record<string, string>>({});

/** 截屏结果（PNG base64） */
const screenshotBase64 = ref("");

/** 设备详情对话框（旧 DeviceDetailWindow 的等价物）/ 应用详情（旧 DialogContent） */
const deviceDetailVisible = ref(false);
const deviceDetail = ref<AdbDevicePayload | null>(null);
const apkDetailVisible = ref(false);

/**
 * 把字节数格式化成人类可读文本（B/KB/MB/GB/TB）。
 * 🔴 宿主只回原始字节数，单位与组合文案由前端渲染，避免宿主拼中文。
 */
function formatDeviceSize(bytes: number): string {
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = Number.isFinite(bytes) && bytes > 0 ? bytes : 0;
  let order = 0;
  while (value >= 1024 && order < units.length - 1) {
    value /= 1024;
    order += 1;
  }
  return `${value.toFixed(order === 0 ? 0 : 2)} ${units[order]}`;
}

/** 设备内存显示文本：总量（可用 X）。 */
const deviceMemoryText = computed(() =>
  deviceDetail.value
    ? t("pages.adb.detail.memoryValue", {
        total: formatDeviceSize(deviceDetail.value.totalMemory),
        available: formatDeviceSize(deviceDetail.value.availableMemory),
      })
    : "",
);

/** 设备存储显示文本：总量（可用 X）。 */
const deviceStorageText = computed(() =>
  deviceDetail.value
    ? t("pages.adb.detail.storageValue", {
        total: formatDeviceSize(deviceDetail.value.totalStorage),
        available: formatDeviceSize(deviceDetail.value.availableStorage),
      })
    : "",
);

/** 设备 CPU 显示文本：型号（N 核）。 */
const deviceCpuText = computed(() =>
  deviceDetail.value
    ? t("pages.adb.detail.cpuValue", {
        model: deviceDetail.value.cpuModel || "—",
        cores: deviceDetail.value.cpuCores,
      })
    : "",
);

const outputArea = ref<HTMLTextAreaElement | null>(null);

// ---------------------------------------------------------------- 工具
function showError(cause: unknown): void {
  const message = formatHostError(cause);
  ElMessage.warning(message);
}

/** 返回类型文本。 */
function typeText(type: number): string {
  // C# DeviceType：0 未知 / 1 模拟器 / 2 手机 / 3 平板 / 4 电视 / 5 穿戴
  const keys = [
    "pages.adb.deviceTypes.unknown",
    "pages.adb.deviceTypes.emulator",
    "pages.adb.deviceTypes.phone",
    "pages.adb.deviceTypes.tablet",
    "pages.adb.deviceTypes.tv",
    "pages.adb.deviceTypes.wearable",
  ];
  const key = keys[type];
  return key ? t(key) : t("pages.adb.deviceTypes.unknown");
}

/** 返回状态标签类型。 */
function stateTagType(
  d: AdbDevicePayload,
): "success" | "info" | "danger" | "warning" {
  // 在线 success / 离线 info / 未授权 danger / 启动中 warning
  if (d.state === 2) return "success";
  if (d.state === 3) return "danger";
  if (d.state === 4) return "warning";
  return "info";
}

/** 返回状态文本。 */
function stateText(d: AdbDevicePayload): string {
  // C# DeviceState：0 未知 / 1 离线 / 2 在线 / 3 未授权 / 4 启动中
  const keys = [
    "pages.adb.deviceStates.unknown",
    "pages.adb.deviceStates.offline",
    "pages.adb.deviceStates.online",
    "pages.adb.deviceStates.unauthorized",
    "pages.adb.deviceStates.starting",
  ];
  const key = keys[d.state];
  return key ? t(key) : t("pages.adb.deviceStates.unknown");
}

/**
 * 连接按钮文案。
 *
 * 宿主只回设备状态（`state`），文案 100% 归前端词条，随语言切换
 * （宿主 `ConnectAsync` 的判定也是「在线则断开，否则连接」，语义一致）。
 */
function connectButtonText(d: AdbDevicePayload): string {
  return d.state === 2
    ? t("pages.adb.menuDisconnect")
    : t("pages.adb.menuConnect");
}

/** 返回图标源地址。 */
function iconSrc(app: AdbApkPayload): string {
  const cached = iconCache[app.packageName];
  if (cached) return cached;
  void loadIcon(app);
  return "";
}

/** 加载图标。 */
async function loadIcon(app: AdbApkPayload): Promise<void> {
  if (!app.icon || iconCache[app.packageName]) return;
  try {
    const res = await hostApi.file.readBase64(app.icon);
    iconCache[app.packageName] = `data:${res.mimeType};base64,${res.base64}`;
  } catch {
    // 兜底图（android.png）也读不到就留空，不弹错
  }
}

/** 输出日志自动滚到底（旧 VM 的 TextChanged → ScrollToEnd） */
async function scrollOutputToEnd(): Promise<void> {
  await nextTick();
  const el = outputArea.value;
  if (el) el.scrollTop = el.scrollHeight;
}

// ---------------------------------------------------------------- 事件订阅
function onAdbState(payload: unknown): void {
  const p = payload as {
    isOperationInProgress: boolean;
    isOpenLog: boolean;
    installRunning: boolean;
    adbPath: string;
    connectButtonText: string;
    connectButtonAppearance: string;
    devices?: AdbDevicePayload[];
  };
  state.isOperationInProgress = p.isOperationInProgress;
  state.isOpenLog = p.isOpenLog;
  state.installRunning = p.installRunning;
  state.adbPath = p.adbPath;
  state.connectButtonAppearance = p.connectButtonAppearance;
  if (p.devices) state.devices = p.devices;
}

/** 响应 ADB 输出事件。 */
function onAdbOutput(payload: unknown): void {
  logEntries.value =
    (payload as { entries: AdbLogEntryPayload[] }).entries ?? [];
  void scrollOutputToEnd();
}

/** 响应 ADB logcat 事件。 */
function onAdbLogcat(payload: unknown): void {
  logContent.value = (payload as { content: string }).content;
}

// ---------------------------------------------------------------- 初始化
onMounted(async () => {
  if (!nativeBridgeAvailable) return;
  onHostEvent("adb.state", onAdbState);
  onHostEvent("adb.output", onAdbOutput);
  onHostEvent("adb.logcat", onAdbLogcat);
  try {
    const snapshot = await hostApi.adb.getSnapshot();
    state.adbPath = snapshot.adbPath;
    state.isOperationInProgress = snapshot.isOperationInProgress;
    state.isOpenLog = snapshot.isOpenLog;
    state.installRunning = snapshot.installRunning;
    state.connectButtonAppearance = snapshot.connectButtonAppearance;
    state.devices = snapshot.devices;
    state.installedApps = snapshot.installedApps;
    logEntries.value = snapshot.logEntries ?? [];
    logContent.value = snapshot.logContent;
    void scrollOutputToEnd();
  } catch (cause) {
    showError(cause);
  }

  // 🔴 进入页面自动刷一次设备（否则用户插着手机进来看到的是空表格，误以为"设备没显示"）
  void onRefreshDevices();
});

onBeforeUnmount(() => {
  /* 推送订阅随页面销毁自动解除；logcat 进程由宿主持有（导航离开时不停止） */
});

// ---------------------------------------------------------------- 顶栏
async function onCheckEnvironment(): Promise<void> {
  try {
    const result: AdbEnvCheckPayload = await hostApi.adb.checkEnvironment();
    // 结果各布尔位在输出日志里已有"环境检查通过/未通过"；此处补一条可视提示
    const pass =
      result.hasJava &&
      result.hasPlatformTools &&
      result.hasEmulator &&
      result.hasSystemImages &&
      result.hasAvdHome &&
      result.hasSimulator;
    pass
      ? ElMessage.success(t("pages.adb.msg.envCheckPassed"))
      : ElMessage.warning(t("pages.adb.msg.envCheckFailed"));
  } catch (cause) {
    showError(cause);
  }
}

/** 响应安装环境事件。 */
async function onInstallEnvironment(): Promise<void> {
  try {
    const result = await hostApi.adb.installEnvironment();
    if (result.canceled) {
      ElMessage.info(t("pages.adb.msg.installCancelRequested"));
    }
    // installing → 按钮态随 adb.state 推送翻转
  } catch (cause) {
    showError(cause);
  }
}

/** 响应刷新设备事件。 */
async function onRefreshDevices(): Promise<void> {
  try {
    const res = await hostApi.adb.refreshDevices();
    state.devices = res.devices;
  } catch (cause) {
    showError(cause);
  }
}

// ---------------------------------------------------------------- 设备表格
function onDeviceRowClick(row: AdbDevicePayload): void {
  selectedDeviceId.value = row.id;
}

/** 响应设备行双击事件。 */
function onDeviceRowDblclick(row: AdbDevicePayload): void {
  deviceDetail.value = row;
  deviceDetailVisible.value = true;
}

/** 查找设备。 */
function findDevice(deviceId: string): AdbDevicePayload | undefined {
  return state.devices.find((d) => d.id === deviceId);
}

/** 守护设备。 */
async function guardDevice(): Promise<AdbDevicePayload | null> {
  const device = findDevice(selectedDeviceId.value);
  if (!device) {
    ElMessage.warning(t("pages.adb.msg.selectDevice"));
    return null;
  }
  return device;
}

/** 响应启动设备事件。 */
async function onStartDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.startDevice(device.id, form.isTablet);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应停止设备事件。 */
async function onStopDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.stopDevice(device.id);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应刷新应用事件。 */
async function onRefreshApps(device?: AdbDevicePayload): Promise<void> {
  try {
    const target = device ?? (await guardDevice());
    if (!target) return;
    const res = await hostApi.adb.refreshApps(target.id, form.showSystemApps);
    state.installedApps = res.apps;
  } catch (cause) {
    showError(cause);
  }
}

/** 响应重启转换恢复模式事件。 */
async function onRebootToRecovery(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.rebootRecovery(device.id);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应重启设备事件。 */
async function onRebootDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.reboot(device.id);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应连接设备事件。 */
async function onConnectDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.connect(device.id);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应切换记录事件。 */
async function onToggleLog(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.toggleLog(device.id);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应截取屏幕事件。 */
async function onCaptureScreen(device: AdbDevicePayload): Promise<void> {
  try {
    const res = await hostApi.adb.captureScreen(device.id);
    screenshotBase64.value = `data:image/png;base64,${res.base64}`;
    ElMessage.success(t("pages.adb.msg.screenshotDone"));
  } catch (cause) {
    showError(cause);
  }
}

/** 响应 scrcpy 事件。 */
async function onScrcpy(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.scrcpy(device.id);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应输入锁屏键事件。 */
async function onInputKeyguard(
  device: AdbDevicePayload,
  on: boolean,
): Promise<void> {
  try {
    await hostApi.adb.inputKeyguard(device.id, on);
  } catch (cause) {
    showError(cause);
  }
}

// ---------------------------------------------------------------- 左栏
async function onSelectAdbPath(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.adb.dialog.pickAdbTitle"),
      // 🔴 原生 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的复数分隔符
      //    → 词条里拆成不含 `|` 的短句，这里再拼回去。
      filter: [
        t("pages.adb.filter.adbDesc"),
        t("pages.adb.filter.adbPattern"),
        t("pages.adb.filter.allDesc"),
        t("pages.adb.filter.allPattern"),
      ].join("|"),
    });
    if (!picked.canceled && picked.paths.length > 0) {
      state.adbPath = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

/** 响应选择 APK 文件事件。 */
async function onSelectApkFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.adb.dialog.pickApkTitle"),
      filter: [
        t("pages.adb.filter.apkDesc"),
        t("pages.adb.filter.apkPattern"),
        t("pages.adb.filter.allDesc"),
        t("pages.adb.filter.allPattern"),
      ].join("|"),
    });
    if (!picked.canceled && picked.paths.length > 0) {
      form.selectApkFile = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

/** 响应安装 APK 事件。 */
async function onInstallApk(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  if (!form.selectApkFile) {
    ElMessage.warning(t("pages.adb.msg.selectDeviceAndApk"));
    return;
  }
  try {
    await hostApi.adb.installApk(
      device.id,
      form.selectApkFile,
      form.isReinstall,
    );
  } catch (cause) {
    showError(cause);
  }
}

/** 响应选择 PC 文件事件。 */
async function onSelectPcFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.adb.dialog.pickTransferTitle"),
      filter: [
        t("pages.adb.filter.allDesc"),
        t("pages.adb.filter.allPattern"),
      ].join("|"),
    });
    if (!picked.canceled && picked.paths.length > 0) {
      form.pcFilePath = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

/** 响应推送文件事件。 */
async function onPushFile(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    await hostApi.adb.push(device.id, form.pcFilePath, form.phoneFilePath);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应拉取文件事件。 */
async function onPullFile(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    await hostApi.adb.pull(device.id, form.pcFilePath, form.phoneFilePath);
  } catch (cause) {
    showError(cause);
  }
}

/** 响应获取 ADB 版本事件。 */
async function onGetAdbVersion(): Promise<void> {
  try {
    await hostApi.adb.getVersion();
  } catch (cause) {
    showError(cause);
  }
}

/** 响应启动服务事件。 */
async function onStartServer(): Promise<void> {
  try {
    await hostApi.adb.startServer();
  } catch (cause) {
    showError(cause);
  }
}

/** 响应终止服务事件。 */
async function onKillServer(): Promise<void> {
  try {
    await hostApi.adb.killServer();
  } catch (cause) {
    showError(cause);
  }
}

/** 响应执行 Shell 事件。 */
async function onExecuteShell(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    await hostApi.adb.executeShell(device.id, form.shellCommand);
  } catch (cause) {
    showError(cause);
  }
}

// ---------------------------------------------------------------- 应用列表
function onApkRowClick(row: AdbApkPayload): void {
  selectedApk.value = row;
}

/** 响应 APK 行双击事件。 */
function onApkRowDblclick(row: AdbApkPayload): void {
  selectedApk.value = row;
  apkDetailVisible.value = true;
}

/** 响应卸载 APK 事件。 */
async function onUninstallApk(app: AdbApkPayload): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    // 旧 VM 怪癖：卸载日志打的是"所选 APK 文件名"
    const apkFileName = form.selectApkFile
      ? (form.selectApkFile.split("\\").pop() ?? "")
      : "";
    await hostApi.adb.uninstallApk(device.id, app.packageName, apkFileName);
    state.installedApps = state.installedApps.filter(
      (a) => a.packageName !== app.packageName,
    );
  } catch (cause) {
    showError(cause);
  }
}

/** 响应应用动作事件。 */
async function onAppAction(
  app: AdbApkPayload,
  action: "start" | "stop" | "clear",
): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    await hostApi.adb.appAction(device.id, app.packageName, action);
  } catch (cause) {
    showError(cause);
  }
}
</script>

<template>
  <div class="adb-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.adb.bridgeTitle')"
    />

    <!-- 顶部工具栏 -->
    <div class="toolbar">
      <el-button type="success" :loading="false" @click="onCheckEnvironment">{{
        t("pages.adb.btnCheckEnvironment")
      }}</el-button>
      <el-button
        :type="state.installRunning ? 'danger' : 'primary'"
        @click="onInstallEnvironment"
      >
        {{
          state.installRunning
            ? t("pages.adb.btnCancelInstall")
            : t("pages.adb.btnInstallEnvironment")
        }}
      </el-button>
      <el-button
        type="warning"
        :loading="state.isOperationInProgress"
        @click="onRefreshDevices"
        >{{ t("pages.adb.btnRefreshDevices") }}</el-button
      >
      <el-checkbox v-model="form.isTablet" class="toolbar-check">{{
        t("pages.adb.optTablet")
      }}</el-checkbox>
      <el-checkbox v-model="form.showSystemApps" class="toolbar-check">{{
        t("pages.adb.optSystemApps")
      }}</el-checkbox>
    </div>

    <!-- 主要内容区域 -->
    <div class="main-area">
      <!-- 左侧功能区 -->
      <div class="left-panel">
        <div class="panel-box">
          <div class="panel-title">{{ t("pages.adb.panelApk") }}</div>
          <div class="row">
            <el-input
              v-model="state.adbPath"
              :placeholder="t('pages.adb.placeholderAdbPath')"
              size="small"
            />
            <el-button size="small" @click="onSelectAdbPath">{{
              t("pages.adb.btnSelectAdb")
            }}</el-button>
          </div>
          <div class="row">
            <el-input
              v-model="form.selectApkFile"
              :placeholder="t('pages.adb.placeholderApkPath')"
              size="small"
            />
            <el-button size="small" @click="onSelectApkFile">{{
              t("pages.adb.btnSelectApk")
            }}</el-button>
          </div>
          <div class="row">
            <el-checkbox v-model="form.isReinstall">{{
              t("pages.adb.optReinstall")
            }}</el-checkbox>
            <el-button size="small" type="primary" @click="onInstallApk">{{
              t("pages.adb.btnInstallApk")
            }}</el-button>
          </div>
        </div>

        <div class="panel-box">
          <div class="panel-title">{{ t("pages.adb.panelTransfer") }}</div>
          <div class="field-label">{{ t("pages.adb.labelPcFilePath") }}</div>
          <div class="row">
            <el-input v-model="form.pcFilePath" size="small" />
            <el-button size="small" @click="onSelectPcFile">{{
              t("pages.adb.btnChoose")
            }}</el-button>
          </div>
          <div class="field-label">{{ t("pages.adb.labelPhoneFilePath") }}</div>
          <el-input v-model="form.phoneFilePath" size="small" />
          <div class="row">
            <el-button size="small" @click="onPushFile">{{
              t("pages.adb.btnPush")
            }}</el-button>
            <el-button size="small" @click="onPullFile">{{
              t("pages.adb.btnPull")
            }}</el-button>
          </div>
        </div>

        <div class="panel-box">
          <div class="panel-title">{{ t("pages.adb.panelServer") }}</div>
          <div class="wrap-row">
            <el-button size="small" @click="onGetAdbVersion">{{
              t("pages.adb.btnGetVersion")
            }}</el-button>
            <el-button size="small" @click="onStartServer">{{
              t("pages.adb.btnStartServer")
            }}</el-button>
            <el-button size="small" @click="onKillServer">{{
              t("pages.adb.btnKillServer")
            }}</el-button>
          </div>
        </div>

        <div class="panel-box">
          <div class="panel-title">{{ t("pages.adb.panelShell") }}</div>
          <el-input
            v-model="form.shellCommand"
            size="small"
            @keyup.enter="onExecuteShell"
          />
          <div class="row">
            <el-button size="small" type="primary" @click="onExecuteShell">{{
              t("pages.adb.btnExecute")
            }}</el-button>
          </div>
        </div>
      </div>

      <!-- 右侧显示区域 -->
      <div class="right-panel">
        <el-table
          class="device-table"
          :data="state.devices"
          size="small"
          height="100%"
          highlight-current-row
          @row-click="onDeviceRowClick"
          @row-dblclick="onDeviceRowDblclick"
        >
          <el-table-column
            prop="id"
            :label="t('pages.adb.colDeviceId')"
            min-width="140"
            show-overflow-tooltip
          />
          <el-table-column
            prop="name"
            :label="t('pages.adb.colDeviceName')"
            min-width="120"
            show-overflow-tooltip
          />
          <el-table-column :label="t('pages.adb.colDeviceType')" width="90">
            <template #default="{ row }">{{ typeText(row.type) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.adb.colState')" width="80">
            <template #default="{ row }">
              <el-tag
                size="small"
                :type="stateTagType(row)"
                disable-transitions
                >{{ stateText(row) }}</el-tag
              >
            </template>
          </el-table-column>
          <el-table-column
            :label="t('pages.adb.colActions')"
            min-width="110"
            fixed="right"
          >
            <template #default="{ row }">
              <el-dropdown trigger="click">
                <el-button size="small" type="primary">
                  {{ t("pages.adb.btnManage")
                  }}<el-icon class="el-icon--right"><ArrowDown /></el-icon>
                </el-button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item
                      v-if="!row.isConnectDev"
                      @click="onStartDevice(row)"
                      ><el-icon><VideoPlay /></el-icon
                      >{{ t("pages.adb.menuStart") }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="!row.isConnectDev"
                      @click="onStopDevice(row)"
                      ><el-icon><VideoPause /></el-icon
                      >{{ t("pages.adb.menuStop") }}</el-dropdown-item
                    >
                    <el-dropdown-item @click="onRefreshApps(row)"
                      ><el-icon><List /></el-icon
                      >{{ t("pages.adb.menuViewApps") }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onRebootToRecovery(row)"
                      ><el-icon><RefreshRight /></el-icon
                      >{{ t("pages.adb.menuRebootRecovery") }}</el-dropdown-item
                    >
                    <el-dropdown-item @click="onRebootDevice(row)"
                      ><el-icon><Refresh /></el-icon
                      >{{ t("pages.adb.menuRebootDevice") }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onConnectDevice(row)"
                      ><el-icon><Link /></el-icon
                      >{{ connectButtonText(row) }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onCaptureScreen(row)"
                      ><el-icon><Picture /></el-icon
                      >{{ t("pages.adb.menuCaptureScreen") }}</el-dropdown-item
                    >
                    <el-dropdown-item @click="onToggleLog(row)"
                      ><el-icon><Document /></el-icon
                      >{{
                        row.isOpenLog
                          ? t("pages.adb.menuStopLog")
                          : t("pages.adb.menuViewLog")
                      }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onScrcpy(row)"
                      ><el-icon><Monitor /></el-icon
                      >{{ t("pages.adb.menuScrcpy") }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onInputKeyguard(row, true)"
                      ><el-icon><Sunny /></el-icon
                      >{{ t("pages.adb.menuScreenOn") }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onInputKeyguard(row, false)"
                      ><el-icon><Moon /></el-icon
                      >{{ t("pages.adb.menuScreenOff") }}</el-dropdown-item
                    >
                  </el-dropdown-menu>
                </template>
              </el-dropdown>
            </template>
          </el-table-column>
        </el-table>

        <!-- 截屏预览 -->
        <div v-if="screenshotBase64" class="screenshot-box">
          <div class="screenshot-head">
            <span>{{ t("pages.adb.altScreenshot") }}</span>
            <el-button size="small" text @click="screenshotBase64 = ''">{{
              t("pages.adb.btnClose")
            }}</el-button>
          </div>
          <img
            class="screenshot-img"
            :src="screenshotBase64"
            :alt="t('pages.adb.altScreenshot')"
          />
        </div>

        <!-- 应用列表（查看日志时切换为 logcat 面板，与旧 XAML 的 Visibility 互斥一致） -->
        <template v-if="!state.isOpenLog">
          <el-table
            :data="state.installedApps"
            size="small"
            height="100%"
            highlight-current-row
            @row-click="onApkRowClick"
            @row-dblclick="onApkRowDblclick"
          >
            <el-table-column :label="t('pages.adb.colIcon')" width="50">
              <template #default="{ row }">
                <img
                  v-if="iconSrc(row)"
                  class="apk-icon"
                  :src="iconSrc(row)"
                  alt=""
                />
              </template>
            </el-table-column>
            <el-table-column
              prop="appName"
              :label="t('pages.adb.colAppName')"
              min-width="120"
              show-overflow-tooltip
            />
            <el-table-column
              prop="packageName"
              :label="t('pages.adb.colPackageName')"
              min-width="180"
              show-overflow-tooltip
            />
            <el-table-column
              prop="versionName"
              :label="t('pages.adb.colVersion')"
              min-width="80"
              show-overflow-tooltip
            />
            <el-table-column
              :label="t('pages.adb.colActions')"
              width="110"
              fixed="right"
            >
              <template #default="{ row }">
                <el-dropdown trigger="click">
                  <el-button size="small" type="primary">
                    {{ t("pages.adb.btnManage")
                    }}<el-icon class="el-icon--right"><ArrowDown /></el-icon>
                  </el-button>
                  <template #dropdown>
                    <el-dropdown-menu>
                      <el-dropdown-item @click="onAppAction(row, 'start')"
                        ><el-icon><VideoPlay /></el-icon
                        >{{ t("pages.adb.menuStart") }}</el-dropdown-item
                      >
                      <el-dropdown-item @click="onAppAction(row, 'stop')"
                        ><el-icon><VideoPause /></el-icon
                        >{{ t("pages.adb.menuStop") }}</el-dropdown-item
                      >
                      <el-dropdown-item @click="onAppAction(row, 'clear')"
                        ><el-icon><Delete /></el-icon
                        >{{ t("pages.adb.menuClearData") }}</el-dropdown-item
                      >
                      <el-dropdown-item @click="onUninstallApk(row)" divided
                        ><el-icon><Delete /></el-icon
                        >{{ t("pages.adb.menuUninstall") }}</el-dropdown-item
                      >
                    </el-dropdown-menu>
                  </template>
                </el-dropdown>
              </template>
            </el-table-column>
          </el-table>
        </template>
        <div v-else class="logcat-box">
          <pre class="logcat-text">{{ logContent }}</pre>
        </div>
      </div>
    </div>

    <!-- 进度条 -->
    <el-progress
      v-if="state.isOperationInProgress"
      :percentage="50"
      :show-text="false"
      :indeterminate="true"
      :duration="2"
      class="progress-bar"
    />

    <!-- 输出日志 -->
    <div class="output-box">
      <div class="panel-title">{{ t("pages.adb.outputTitle") }}</div>
      <textarea
        ref="outputArea"
        class="output-text"
        :value="outputLog"
        readonly
        spellcheck="false"
      ></textarea>
    </div>

    <!-- 设备详情（旧 DeviceDetailWindow 的等价对话框） -->
    <el-dialog
      v-model="deviceDetailVisible"
      :title="t('pages.adb.deviceDialogTitle')"
      width="560px"
    >
      <template v-if="deviceDetail">
        <div class="detail-grid">
          <span class="detail-label">{{ t("pages.adb.detail.deviceId") }}</span
          ><span>{{ deviceDetail.id }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.deviceName")
          }}</span
          ><span>{{ deviceDetail.name }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.displayName")
          }}</span
          ><span>{{ deviceDetail.displayName }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.manufacturer")
          }}</span
          ><span>{{ deviceDetail.manufacturer }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.model") }}</span
          ><span>{{ deviceDetail.model }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.androidVersion")
          }}</span
          ><span>{{
            deviceDetail.androidVersion || deviceDetail.version
          }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.type") }}</span
          ><span>{{ typeText(deviceDetail.type) }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.state") }}</span
          ><span>{{ stateText(deviceDetail) }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.serialNumber")
          }}</span
          ><span>{{ deviceDetail.serialNumber }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.ipAddress") }}</span
          ><span>{{ deviceDetail.ipAddress || "—" }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.macAddress")
          }}</span
          ><span>{{ deviceDetail.macAddress || "—" }}</span>
          <span class="detail-label">{{
            t("pages.adb.detail.resolution")
          }}</span
          ><span
            >{{ deviceDetail.resolution || "—"
            }}<template v-if="deviceDetail.density">{{
              t("pages.adb.detail.resolutionDensity", {
                density: deviceDetail.density,
              })
            }}</template></span
          >
          <span class="detail-label">{{ t("pages.adb.detail.memory") }}</span
          ><span>{{ deviceMemoryText }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.storage") }}</span
          ><span>{{ deviceStorageText }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.cpu") }}</span
          ><span>{{ deviceCpuText }}</span>
          <span class="detail-label">{{ t("pages.adb.detail.avdPath") }}</span
          ><span class="detail-break">{{ deviceDetail.avdPath || "—" }}</span>
        </div>
        <div
          v-if="
            deviceDetail.properties &&
            Object.keys(deviceDetail.properties).length
          "
          class="props-box"
        >
          <div class="panel-title">{{ t("pages.adb.propsTitle") }}</div>
          <pre class="props-text">{{
            Object.entries(deviceDetail.properties)
              .map(([k, v]) => `${k}: ${v}`)
              .join("\n")
          }}</pre>
        </div>
      </template>
    </el-dialog>

    <!-- 应用详情（旧 DialogContent 同序） -->
    <el-dialog
      v-model="apkDetailVisible"
      :title="t('pages.adb.apkDialogTitle')"
      width="480px"
    >
      <template v-if="selectedApk">
        <div class="apk-detail">
          <div class="apk-detail-icon">
            <img
              v-if="iconSrc(selectedApk)"
              class="apk-icon-large"
              :src="iconSrc(selectedApk)"
              alt=""
            />
          </div>
          <div class="detail-grid">
            <span class="detail-label">{{ t("pages.adb.detail.icon") }}</span
            ><span>{{
              selectedApk.icon
                ? t("pages.adb.detail.iconExtracted")
                : t("pages.adb.detail.iconNone")
            }}</span>
            <span class="detail-label">{{
              t("pages.adb.detail.filePath")
            }}</span
            ><span class="detail-break">{{ selectedApk.filePath || "—" }}</span>
            <span class="detail-label">{{ t("pages.adb.detail.appName") }}</span
            ><span>{{ selectedApk.appName || "—" }}</span>
            <span class="detail-label">{{
              t("pages.adb.detail.packageName")
            }}</span
            ><span>{{ selectedApk.packageName }}</span>
            <span class="detail-label">{{ t("pages.adb.detail.version") }}</span
            ><span
              >{{ selectedApk.versionName
              }}<template v-if="selectedApk.versionCode">{{
                t("pages.adb.detail.versionCode", {
                  code: selectedApk.versionCode,
                })
              }}</template></span
            >
            <span class="detail-label">{{
              t("pages.adb.detail.sdkVersion")
            }}</span
            ><span
              >{{
                t("pages.adb.detail.sdkMin", {
                  value: selectedApk.minSdkVersion,
                })
              }}<template v-if="selectedApk.targetSdkVersion">
                {{
                  t("pages.adb.detail.sdkTarget", {
                    value: selectedApk.targetSdkVersion,
                  })
                }}</template
              ></span
            >
            <span class="detail-label">{{
              t("pages.adb.detail.fileSize")
            }}</span
            ><span>{{ selectedApk.fileSize || "—" }}</span>
            <span class="detail-label">{{
              t("pages.adb.detail.isSystem")
            }}</span
            ><span>{{
              selectedApk.isSystem
                ? t("pages.adb.detail.systemApp")
                : t("pages.adb.detail.userApp")
            }}</span>
          </div>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.adb-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  gap: 10px;
  box-sizing: border-box;
  overflow: auto;
}
.bridge-warning {
  flex-shrink: 0;
}
.toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;

  .toolbar-check {
    margin-left: 8px;
  }
}
.main-area {
  display: flex;
  gap: 12px;
  flex: 1;
  min-height: 320px;
}
.left-panel {
  width: 300px;
  flex-shrink: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 10px;
}
.panel-box {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: 10px;
  background: var(--el-fill-color-blank);
}
.panel-title {
  font-weight: 600;
  font-size: var(--yd-font-xs);
  margin-bottom: 8px;
  color: var(--el-text-color-primary);
}
.row {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 8px;

  .el-input {
    flex: 1;
  }
  .el-button {
    flex-shrink: 0;
  }
}
.wrap-row {
  display: flex;
  flex-wrap: wrap;
  gap: 8px 10px;
}
.field-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  margin: 4px 0;
}
.right-panel {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 10px;

  .el-table {
    flex: 1;
    min-height: 0;

    // 设备表通常只有几行，固定小比例；应用列表才是大头
  }
  .el-table.device-table {
    flex: 0 0 32%;
  }
}
.screenshot-box {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: 8px;
  flex-shrink: 0;
  max-height: 320px;
  display: flex;
  flex-direction: column;

  .screenshot-head {
    display: flex;
    justify-content: space-between;
    align-items: center;
    font-size: var(--yd-font-xs);
    font-weight: 600;
    margin-bottom: 6px;
  }
  .screenshot-img {
    max-height: 260px;
    object-fit: contain;
    align-self: center;
  }
}
.apk-icon {
  width: 24px;
  height: 24px;
  display: block;
}
.logcat-box {
  flex: 1;
  min-height: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-light);
  overflow: auto;

  .logcat-text {
    margin: 0;
    padding: 10px;
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    white-space: pre-wrap;
    word-break: break-all;
    color: var(--el-text-color-regular);
  }
}
.progress-bar {
  flex-shrink: 0;
}
.output-box {
  height: 200px;
  flex-shrink: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: 8px;
  display: flex;
  flex-direction: column;

  .output-text {
    flex: 1;
    resize: none;
    border: none;
    outline: none;
    background: var(--yd-term-bg);
    color: var(--yd-term-text);
    font-family: var(--yd-font-mono);
    font-size: var(--yd-font-xs);
    padding: 6px;
    border-radius: 4px;
  }
}
.detail-grid {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 6px 8px;
  font-size: var(--yd-font-xs);
  align-items: start;

  .detail-label {
    color: var(--el-text-color-secondary);
    white-space: nowrap;
  }
}
.detail-break {
  word-break: break-all;
}
.props-box {
  margin-top: 12px;

  .props-text {
    margin: 0;
    max-height: 200px;
    overflow: auto;
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    white-space: pre-wrap;
    word-break: break-all;
    background: var(--el-fill-color-light);
    border-radius: 4px;
    padding: 8px;
  }
}
.apk-detail {
  display: flex;
  gap: 12px;
  align-items: flex-start;

  .apk-detail-icon {
    flex-shrink: 0;
  }
}
.apk-icon-large {
  width: 50px;
  height: 50px;
  display: block;
}
</style>
