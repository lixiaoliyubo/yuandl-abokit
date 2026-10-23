<script setup lang="ts">

import { nextTick, onBeforeUnmount, onMounted, reactive, ref } from "vue";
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
import { onHostEvent } from "@/api/bridge";
import type {
  AdbApkPayload,
  AdbDevicePayload,
  AdbEnvCheckPayload,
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

// ---------------------------------------------------------------- 状态
const state = reactive({
  adbPath: "",
  isOperationInProgress: false,
  isOpenLog: false,
  installRunning: false,
  connectButtonText: "连接设备",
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

/** 输出日志（整段）与 logcat（整段） */
const outputLog = ref("");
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

const outputArea = ref<HTMLTextAreaElement | null>(null);

// ---------------------------------------------------------------- 工具
function showError(cause: unknown): void {
  const message = cause instanceof Error ? cause.message : String(cause);
  ElMessage.warning(message);
}

function typeText(type: number): string {
  // C# DeviceType：0 未知 / 1 模拟器 / 2 手机 / 3 平板 / 4 电视 / 5 穿戴
  return ["未知", "模拟器", "手机", "平板", "电视", "穿戴"][type] ?? "未知";
}

function stateTagType(
  d: AdbDevicePayload,
): "success" | "info" | "danger" | "warning" {
  // 在线 success / 离线 info / 未授权 danger / 启动中 warning
  if (d.state === 2) return "success";
  if (d.state === 3) return "danger";
  if (d.state === 4) return "warning";
  return "info";
}

function stateText(d: AdbDevicePayload): string {
  return ["未知", "离线", "在线", "未授权", "启动中"][d.state] ?? "未知";
}

function iconSrc(app: AdbApkPayload): string {
  const cached = iconCache[app.packageName];
  if (cached) return cached;
  void loadIcon(app);
  return "";
}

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
  state.connectButtonText = p.connectButtonText;
  state.connectButtonAppearance = p.connectButtonAppearance;
  if (p.devices) state.devices = p.devices;
}

function onAdbOutput(payload: unknown): void {
  outputLog.value = (payload as { output: string }).output;
  void scrollOutputToEnd();
}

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
    state.connectButtonText = snapshot.connectButtonText;
    state.connectButtonAppearance = snapshot.connectButtonAppearance;
    state.devices = snapshot.devices;
    state.installedApps = snapshot.installedApps;
    outputLog.value = snapshot.outputLog;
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
      ? ElMessage.success("环境检查通过")
      : ElMessage.warning("环境检查未通过，详见输出日志");
  } catch (cause) {
    showError(cause);
  }
}

async function onInstallEnvironment(): Promise<void> {
  try {
    const result = await hostApi.adb.installEnvironment();
    if (result.canceled) {
      ElMessage.info("已请求取消安装");
    }
    // installing → 按钮态随 adb.state 推送翻转
  } catch (cause) {
    showError(cause);
  }
}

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

function onDeviceRowDblclick(row: AdbDevicePayload): void {
  deviceDetail.value = row;
  deviceDetailVisible.value = true;
}

function findDevice(deviceId: string): AdbDevicePayload | undefined {
  return state.devices.find((d) => d.id === deviceId);
}

async function guardDevice(): Promise<AdbDevicePayload | null> {
  const device = findDevice(selectedDeviceId.value);
  if (!device) {
    ElMessage.warning("请选择设备");
    return null;
  }
  return device;
}

async function onStartDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.startDevice(device.id, form.isTablet);
  } catch (cause) {
    showError(cause);
  }
}

async function onStopDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.stopDevice(device.id);
  } catch (cause) {
    showError(cause);
  }
}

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

async function onRebootToRecovery(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.rebootRecovery(device.id);
  } catch (cause) {
    showError(cause);
  }
}

async function onRebootDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.reboot(device.id);
  } catch (cause) {
    showError(cause);
  }
}

async function onConnectDevice(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.connect(device.id);
  } catch (cause) {
    showError(cause);
  }
}

async function onToggleLog(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.toggleLog(device.id);
  } catch (cause) {
    showError(cause);
  }
}

async function onCaptureScreen(device: AdbDevicePayload): Promise<void> {
  try {
    const res = await hostApi.adb.captureScreen(device.id);
    screenshotBase64.value = `data:image/png;base64,${res.base64}`;
    ElMessage.success("截图完成");
  } catch (cause) {
    showError(cause);
  }
}

async function onScrcpy(device: AdbDevicePayload): Promise<void> {
  try {
    await hostApi.adb.scrcpy(device.id);
  } catch (cause) {
    showError(cause);
  }
}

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
      title: "选择ADB程序",
      filter: "ADB程序|adb.exe|所有文件|*.*",
    });
    if (!picked.canceled && picked.paths.length > 0) {
      state.adbPath = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

async function onSelectApkFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: "选择APK文件",
      filter: "APK文件|*.apk|所有文件|*.*",
    });
    if (!picked.canceled && picked.paths.length > 0) {
      form.selectApkFile = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

async function onInstallApk(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  if (!form.selectApkFile) {
    ElMessage.warning("请选择设备和APK文件...");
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

async function onSelectPcFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: "选择要传输的文件",
      filter: "所有文件|*.*",
    });
    if (!picked.canceled && picked.paths.length > 0) {
      form.pcFilePath = picked.paths[0];
    }
  } catch (cause) {
    showError(cause);
  }
}

async function onPushFile(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    await hostApi.adb.push(device.id, form.pcFilePath, form.phoneFilePath);
  } catch (cause) {
    showError(cause);
  }
}

async function onPullFile(): Promise<void> {
  const device = await guardDevice();
  if (!device) return;
  try {
    await hostApi.adb.pull(device.id, form.pcFilePath, form.phoneFilePath);
  } catch (cause) {
    showError(cause);
  }
}

async function onGetAdbVersion(): Promise<void> {
  try {
    await hostApi.adb.getVersion();
  } catch (cause) {
    showError(cause);
  }
}

async function onStartServer(): Promise<void> {
  try {
    await hostApi.adb.startServer();
  } catch (cause) {
    showError(cause);
  }
}

async function onKillServer(): Promise<void> {
  try {
    await hostApi.adb.killServer();
  } catch (cause) {
    showError(cause);
  }
}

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

function onApkRowDblclick(row: AdbApkPayload): void {
  selectedApk.value = row;
  apkDetailVisible.value = true;
}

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
      title="宿主桥接不可用：当前在纯浏览器环境打开，ADB 功能需要 WorkBuddy 桌面宿主"
    />

    <!-- 顶部工具栏 -->
    <div class="toolbar">
      <el-button type="success" :loading="false" @click="onCheckEnvironment"
        >检查环境</el-button
      >
      <el-button
        :type="state.installRunning ? 'danger' : 'primary'"
        @click="onInstallEnvironment"
      >
        {{ state.installRunning ? "取消安装" : "安装环境" }}
      </el-button>
      <el-button
        type="warning"
        :loading="state.isOperationInProgress"
        @click="onRefreshDevices"
        >刷新设备</el-button
      >
      <el-checkbox v-model="form.isTablet" class="toolbar-check"
        >平板启动</el-checkbox
      >
      <el-checkbox v-model="form.showSystemApps" class="toolbar-check"
        >显示系统应用</el-checkbox
      >
    </div>

    <!-- 主要内容区域 -->
    <div class="main-area">
      <!-- 左侧功能区 -->
      <div class="left-panel">
        <div class="panel-box">
          <div class="panel-title">APK管理</div>
          <div class="row">
            <el-input
              v-model="state.adbPath"
              placeholder="ADB路径"
              size="small"
            />
            <el-button size="small" @click="onSelectAdbPath">选择ADB</el-button>
          </div>
          <div class="row">
            <el-input
              v-model="form.selectApkFile"
              placeholder="APK 文件路径"
              size="small"
            />
            <el-button size="small" @click="onSelectApkFile">选择APK</el-button>
          </div>
          <div class="row">
            <el-checkbox v-model="form.isReinstall">覆盖安装</el-checkbox>
            <el-button size="small" type="primary" @click="onInstallApk"
              >安装APK</el-button
            >
          </div>
        </div>

        <div class="panel-box">
          <div class="panel-title">文件传输</div>
          <div class="field-label">PC文件路径:</div>
          <div class="row">
            <el-input v-model="form.pcFilePath" size="small" />
            <el-button size="small" @click="onSelectPcFile">选择</el-button>
          </div>
          <div class="field-label">手机文件路径:</div>
          <el-input v-model="form.phoneFilePath" size="small" />
          <div class="row">
            <el-button size="small" @click="onPushFile">推送到手机</el-button>
            <el-button size="small" @click="onPullFile">从手机拉取</el-button>
          </div>
        </div>

        <div class="panel-box">
          <div class="panel-title">ADB服务管理</div>
          <div class="wrap-row">
            <el-button size="small" @click="onGetAdbVersion"
              >获取ADB版本</el-button
            >
            <el-button size="small" @click="onStartServer"
              >启动ADB服务</el-button
            >
            <el-button size="small" @click="onKillServer"
              >关闭ADB服务</el-button
            >
          </div>
        </div>

        <div class="panel-box">
          <div class="panel-title">Shell命令</div>
          <el-input
            v-model="form.shellCommand"
            size="small"
            @keyup.enter="onExecuteShell"
          />
          <div class="row">
            <el-button size="small" type="primary" @click="onExecuteShell"
              >执行</el-button
            >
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
            label="设备ID"
            min-width="140"
            show-overflow-tooltip
          />
          <el-table-column
            prop="name"
            label="设备名称"
            min-width="120"
            show-overflow-tooltip
          />
          <el-table-column label="设备类型" width="90">
            <template #default="{ row }">{{ typeText(row.type) }}</template>
          </el-table-column>
          <el-table-column label="状态" width="80">
            <template #default="{ row }">
              <el-tag
                size="small"
                :type="stateTagType(row)"
                disable-transitions
                >{{ stateText(row) }}</el-tag
              >
            </template>
          </el-table-column>
          <el-table-column label="操作" min-width="110" fixed="right">
            <template #default="{ row }">
              <el-dropdown trigger="click">
                <el-button size="small" type="primary">
                  管理<el-icon class="el-icon--right"><ArrowDown /></el-icon>
                </el-button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item
                      v-if="!row.isConnectDev"
                      @click="onStartDevice(row)"
                      ><el-icon><VideoPlay /></el-icon>启动</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="!row.isConnectDev"
                      @click="onStopDevice(row)"
                      ><el-icon><VideoPause /></el-icon>停止</el-dropdown-item
                    >
                    <el-dropdown-item @click="onRefreshApps(row)"
                      ><el-icon><List /></el-icon>查看应用</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onRebootToRecovery(row)"
                      ><el-icon><RefreshRight /></el-icon
                      >重启到Recovery</el-dropdown-item
                    >
                    <el-dropdown-item @click="onRebootDevice(row)"
                      ><el-icon><Refresh /></el-icon>重启设备</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onConnectDevice(row)"
                      ><el-icon><Link /></el-icon
                      >{{ state.connectButtonText }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onCaptureScreen(row)"
                      ><el-icon><Picture /></el-icon>截取屏幕</el-dropdown-item
                    >
                    <el-dropdown-item @click="onToggleLog(row)"
                      ><el-icon><Document /></el-icon
                      >{{
                        row.isOpenLog ? "停止查看日志" : "查看日志"
                      }}</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onScrcpy(row)"
                      ><el-icon><Monitor /></el-icon>启动投屏</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onInputKeyguard(row, true)"
                      ><el-icon><Sunny /></el-icon>点亮屏幕</el-dropdown-item
                    >
                    <el-dropdown-item
                      v-if="row.isConnectDev"
                      @click="onInputKeyguard(row, false)"
                      ><el-icon><Moon /></el-icon>熄屏</el-dropdown-item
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
            <span>设备截图</span>
            <el-button size="small" text @click="screenshotBase64 = ''"
              >关闭</el-button
            >
          </div>
          <img class="screenshot-img" :src="screenshotBase64" alt="设备截图" />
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
            <el-table-column label="图标" width="50">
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
              label="应用名称"
              min-width="120"
              show-overflow-tooltip
            />
            <el-table-column
              prop="packageName"
              label="包名"
              min-width="180"
              show-overflow-tooltip
            />
            <el-table-column
              prop="versionName"
              label="版本"
              min-width="80"
              show-overflow-tooltip
            />
            <el-table-column label="操作" width="110" fixed="right">
              <template #default="{ row }">
                <el-dropdown trigger="click">
                  <el-button size="small" type="primary">
                    管理<el-icon class="el-icon--right"><ArrowDown /></el-icon>
                  </el-button>
                  <template #dropdown>
                    <el-dropdown-menu>
                      <el-dropdown-item @click="onAppAction(row, 'start')"
                        ><el-icon><VideoPlay /></el-icon>启动</el-dropdown-item
                      >
                      <el-dropdown-item @click="onAppAction(row, 'stop')"
                        ><el-icon><VideoPause /></el-icon>停止</el-dropdown-item
                      >
                      <el-dropdown-item @click="onAppAction(row, 'clear')"
                        ><el-icon><Delete /></el-icon>清除数据</el-dropdown-item
                      >
                      <el-dropdown-item @click="onUninstallApk(row)" divided
                        ><el-icon><Delete /></el-icon>卸载</el-dropdown-item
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
      <div class="panel-title">输出日志</div>
      <textarea
        ref="outputArea"
        class="output-text"
        :value="outputLog"
        readonly
        spellcheck="false"
      ></textarea>
    </div>

    <!-- 设备详情（旧 DeviceDetailWindow 的等价对话框） -->
    <el-dialog v-model="deviceDetailVisible" title="设备详情" width="560px">
      <template v-if="deviceDetail">
        <div class="detail-grid">
          <span class="detail-label">设备ID：</span
          ><span>{{ deviceDetail.id }}</span>
          <span class="detail-label">设备名称：</span
          ><span>{{ deviceDetail.name }}</span>
          <span class="detail-label">显示名称：</span
          ><span>{{ deviceDetail.displayName }}</span>
          <span class="detail-label">制造商：</span
          ><span>{{ deviceDetail.manufacturer }}</span>
          <span class="detail-label">型号：</span
          ><span>{{ deviceDetail.model }}</span>
          <span class="detail-label">Android版本：</span
          ><span>{{
            deviceDetail.androidVersion || deviceDetail.version
          }}</span>
          <span class="detail-label">类型：</span
          ><span>{{ typeText(deviceDetail.type) }}</span>
          <span class="detail-label">状态：</span
          ><span>{{ stateText(deviceDetail) }}</span>
          <span class="detail-label">序列号：</span
          ><span>{{ deviceDetail.serialNumber }}</span>
          <span class="detail-label">IP地址：</span
          ><span>{{ deviceDetail.ipAddress || "—" }}</span>
          <span class="detail-label">MAC地址：</span
          ><span>{{ deviceDetail.macAddress || "—" }}</span>
          <span class="detail-label">分辨率：</span
          ><span
            >{{ deviceDetail.resolution || "—"
            }}<template v-if="deviceDetail.density"
              >（{{ deviceDetail.density }} DPI）</template
            ></span
          >
          <span class="detail-label">内存：</span
          ><span>{{ deviceDetail.memoryInfo }}</span>
          <span class="detail-label">存储：</span
          ><span>{{ deviceDetail.storageInfo }}</span>
          <span class="detail-label">CPU：</span
          ><span>{{ deviceDetail.cpuInfo }}</span>
          <span class="detail-label">AVD路径：</span
          ><span class="detail-break">{{ deviceDetail.avdPath || "—" }}</span>
        </div>
        <div
          v-if="
            deviceDetail.properties &&
            Object.keys(deviceDetail.properties).length
          "
          class="props-box"
        >
          <div class="panel-title">系统属性（adb shell getprop）</div>
          <pre class="props-text">{{
            Object.entries(deviceDetail.properties)
              .map(([k, v]) => `${k}: ${v}`)
              .join("\n")
          }}</pre>
        </div>
      </template>
    </el-dialog>

    <!-- 应用详情（旧 DialogContent 同序） -->
    <el-dialog v-model="apkDetailVisible" title="系统信息" width="480px">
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
            <span class="detail-label">图标：</span
            ><span>{{ selectedApk.icon ? "已提取" : "无" }}</span>
            <span class="detail-label">文件路径：</span
            ><span class="detail-break">{{ selectedApk.filePath || "—" }}</span>
            <span class="detail-label">应用名称：</span
            ><span>{{ selectedApk.appName || "—" }}</span>
            <span class="detail-label">包名：</span
            ><span>{{ selectedApk.packageName }}</span>
            <span class="detail-label">版本：</span
            ><span
              >{{ selectedApk.versionName
              }}<template v-if="selectedApk.versionCode"
                >（{{ selectedApk.versionCode }}）</template
              ></span
            >
            <span class="detail-label">SDK版本：</span
            ><span
              >最小: {{ selectedApk.minSdkVersion
              }}<template v-if="selectedApk.targetSdkVersion">
                / 目标: {{ selectedApk.targetSdkVersion }}</template
              ></span
            >
            <span class="detail-label">文件大小：</span
            ><span>{{ selectedApk.fileSize || "—" }}</span>
            <span class="detail-label">是否为系统应用：</span
            ><span>{{ selectedApk.isSystem ? "系统应用" : "用户应用" }}</span>
          </div>
        </div>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="sass">
.adb-page
  display: flex
  flex-direction: column
  height: 100%
  gap: 10px
  box-sizing: border-box
  overflow: auto

.bridge-warning
  flex-shrink: 0

.toolbar
  display: flex
  align-items: center
  gap: 8px
  flex-shrink: 0

  .toolbar-check
    margin-left: 8px

.main-area
  display: flex
  gap: 12px
  flex: 1
  min-height: 320px

.left-panel
  width: 300px
  flex-shrink: 0
  overflow-y: auto
  display: flex
  flex-direction: column
  gap: 10px

.panel-box
  border: 1px solid var(--el-border-color-lighter)
  border-radius: 6px
  padding: 10px
  background: var(--el-fill-color-blank)

.panel-title
  font-weight: 600
  font-size: 13px
  margin-bottom: 8px
  color: var(--el-text-color-primary)

.row
  display: flex
  align-items: center
  gap: 8px
  margin-bottom: 8px

  .el-input
    flex: 1

  .el-button
    flex-shrink: 0

.wrap-row
  display: flex
  flex-wrap: wrap
  gap: 8px 10px

.field-label
  font-size: 12px
  color: var(--el-text-color-secondary)
  margin: 4px 0

.right-panel
  flex: 1
  min-width: 0
  display: flex
  flex-direction: column
  gap: 10px

  .el-table
    flex: 1
    min-height: 0

  // 设备表通常只有几行，固定小比例；应用列表才是大头
  .el-table.device-table
    flex: 0 0 32%

.screenshot-box
  border: 1px solid var(--el-border-color-lighter)
  border-radius: 6px
  padding: 8px
  flex-shrink: 0
  max-height: 320px
  display: flex
  flex-direction: column

  .screenshot-head
    display: flex
    justify-content: space-between
    align-items: center
    font-size: 13px
    font-weight: 600
    margin-bottom: 6px

  .screenshot-img
    max-height: 260px
    object-fit: contain
    align-self: center

.apk-icon
  width: 24px
  height: 24px
  display: block

.logcat-box
  flex: 1
  min-height: 0
  border: 1px solid var(--el-border-color-lighter)
  border-radius: 6px
  background: var(--el-fill-color-light)
  overflow: auto

  .logcat-text
    margin: 0
    padding: 10px
    font-family: Consolas, monospace
    font-size: 12px
    white-space: pre-wrap
    word-break: break-all
    color: var(--el-text-color-regular)

.progress-bar
  flex-shrink: 0

.output-box
  height: 200px
  flex-shrink: 0
  border: 1px solid var(--el-border-color-lighter)
  border-radius: 6px
  padding: 8px
  display: flex
  flex-direction: column

  .output-text
    flex: 1
    resize: none
    border: none
    outline: none
    background: var(--yd-term-bg)
    color: var(--yd-term-text)
    font-family: var(--yd-font-mono)
    font-size: 12px
    padding: 6px
    border-radius: 4px

.detail-grid
  display: grid
  grid-template-columns: auto 1fr
  gap: 6px 8px
  font-size: 13px
  align-items: start

  .detail-label
    color: var(--el-text-color-secondary)
    white-space: nowrap

.detail-break
  word-break: break-all

.props-box
  margin-top: 12px

  .props-text
    margin: 0
    max-height: 200px
    overflow: auto
    font-family: Consolas, monospace
    font-size: 12px
    white-space: pre-wrap
    word-break: break-all
    background: var(--el-fill-color-light)
    border-radius: 4px
    padding: 8px

.apk-detail
  display: flex
  gap: 12px
  align-items: flex-start

  .apk-detail-icon
    flex-shrink: 0

.apk-icon-large
  width: 50px
  height: 50px
  display: block
</style>
