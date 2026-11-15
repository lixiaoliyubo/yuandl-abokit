<!--
  工具：录屏（菜单：多媒体）
  路由：/mediaing/recorder
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.recorder、hostApi.file、hostApi.native、@/api/messages、@/api/bridge、@/api/web
-->

<script setup lang="ts">

import { CopyDocument, FolderOpened, VideoCamera, VideoPlay } from "@element-plus/icons-vue";

import { hostApi, isDomainAvailable } from "@/api/host";
import {
  HostMessageNames,
  type RecorderAudioDevicePayload,
  type RecorderCameraPayload,
  type RecorderDefaultsPayload,
  type RecorderDevicesPayload,
  type RecorderDonePayload,
  type RecorderStatePayload,
} from "@/api/messages";
import { onHostEvent, formatHostError } from "@/api/bridge";
import type { RecorderPhaseName } from "@/types/host";
import { copyText } from '@/api/web'
defineOptions({ name: "mediaing-recorder" });

/**
 * 屏幕录制（录屏）
 * 🔴 **链路分工**：屏幕捕获、多屏置顶覆盖层、选区拖拽、H264/MP4 编码**全部在宿主**
 * （`Services/Recorder`，引擎是 ScreenRecorderLib → Windows Media Foundation）。
 * 浏览器碰不到屏幕、也做不到"盖在所有程序之上"，产物又是本地 mp4。
 * 本页只做三件事 —— 配置 25 项参数、发起会话、把成品显示出来。
 *
 * 🔴 **本页不画选区**：选区覆盖层是原生窗口（每屏一个，会盖住所有程序），故不归 Vue。
 * 这符合"外壳归原生、内容归 Vue"的分界（同 GIF 录制 §6.55 / 截图 §6.61）。
 *
 * 实现要点：
 *   · 设备枚举按需调用；
 *   · 默认保存路径仍是 `%TEMP%\ScreenRecorder\yyyyMMddHHmmss.mp4`，但页面可改目录；
 *   · 会话是**应用级**的：页面卸载/切走不影响录制；
 *   · 工具条做了贴边翻转。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t, te } = useI18n();

/**
 * 把宿主回的错误转成当前语言。
 *
 * 🔴 宿主对**受控失败**只回标识符（如 `fileExists` / `sessionBusy`），
 *    由这里查 `pages.recorder.errCodes.*` 渲染；系统异常原文属数据，原样显示。
 */
function recorderErrorText(code: string | null | undefined): string {
  if (!code) {
    return "";
  }
  const key = `pages.recorder.errCodes.${code}`;
  return te(key) ? t(key) : code;
}

/**
 * 表单模型。
 *
 * 🔴 与 `RecorderStartOptions` 的区别：那边字段**全可选**（桥接契约允许多传少传），
 * 这边**必填** —— 页面自己保证每一项都有值，这样模板里的 `v-model` 与数值比较
 * 不用到处写 `?? 0`（也避免 `possibly undefined` 的连锁告警）。
 */
interface RecorderForm {
  /** 录制文件落盘绝对路径，由宿主下发默认目录 + 文件名拼成 */
  saveFilePath: string;
  /** 日志文件路径，宿主侧按此写诊断日志 */
  logFilePath: string;
  /** 音频输入设备名（WASAPI deviceName），undefined 表示用系统默认 */
  audioInputDevice: string | undefined;
  /** 音频输出设备名（回环录音用），undefined 表示用系统默认 */
  audioOutputDevice: string | undefined;
  /** 是否使用分片 MP4（录制中断也不丢已写内容） */
  isFragmentedMp4Enabled: boolean;
  /** 帧率，取值范围 1–240 fps，与宿主侧校验一致 */
  framerate: number;
  /** 是否锁帧（false 时按屏幕刷新率动态出帧） */
  isFixedFramerate: boolean;
  /** 输出是否强制 1920×1080；false 时按主屏原始分辨率输出 */
  isOutScreen1080P: boolean;
  /** 视频码率，单位 kbps（宿主写进引擎时 ×1024 转 bps），范围 100–200000 */
  bitrate: number;
  /** 是否录制系统音频 */
  isAudioEnabled: boolean;
  /** 是否录制麦克风（输入设备）声音 */
  isInputDeviceEnabled: boolean;
  /** 是否录制扬声器（输出设备）声音 */
  isOutputDeviceEnabled: boolean;
  /** 是否在视频里叠加鼠标点击特效 */
  isMouseClicksDetected: boolean;
  /** 是否写运行日志 */
  isLogEnabled: boolean;
  /** 是否同时开启摄像头画中画 */
  isCaptureCam: boolean;
  /** 摄像头画中画的锚点，取旧 `Anchor` 枚举的整数值（0 = 默认左上） */
  anchorPoint: number;
  /** 左键点击特效颜色，`#AARRGGBB` 串（高位是 alpha） */
  mouseLeftClickDetectionColor: string;
  /** 右键点击特效颜色，`#AARRGGBB` 串（高位是 alpha） */
  mouseRightClickDetectionColor: string;
  /** 麦克风录音音量，0–1 的浮点（透传给宿主后直接当增益乘） */
  inputVolume: number;
  /** 系统声音录音音量，0–1 的浮点 */
  outputVolume: number;
}

/** 25 项配置 —— 初值在 `onMounted` 由宿主下发的 `defaults` 覆盖。 */
const config = reactive<RecorderForm>({
  saveFilePath: "",
  logFilePath: "./data/log/recorder.log",
  audioInputDevice: undefined,
  audioOutputDevice: undefined,
  isFragmentedMp4Enabled: false,
  framerate: 60,
  isFixedFramerate: false,
  isOutScreen1080P: false,
  bitrate: 5000,
  isAudioEnabled: true,
  isInputDeviceEnabled: false,
  isOutputDeviceEnabled: true,
  isMouseClicksDetected: true,
  isLogEnabled: false,
  isCaptureCam: false,
  anchorPoint: 0,
  mouseLeftClickDetectionColor: "#FFFFFF00",
  mouseRightClickDetectionColor: "#FFFFFF00",
  inputVolume: 1,
  outputVolume: 1,
});

/** 设备清单（宿主下发） */
const audioInputDevices = ref<RecorderAudioDevicePayload[]>([]);
const audioOutputDevices = ref<RecorderAudioDevicePayload[]>([]);
const cameras = ref<RecorderCameraPayload[]>([]);

/** 初始是否已经在录（页面重挂时对齐） */
const devicesLoaded = ref(false);

/** 宿主下发的会话状态 */
const phase = ref<RecorderPhaseName>("idle");
const elapsedSeconds = ref(0);
const regionWidth = ref(0);
const regionHeight = ref(0);
const displayIndex = ref(-1);

/** 最近一次的收尾结果 */
const result = ref<RecorderDonePayload | null>(null);

/** 单次发起请求在飞（防连点） */
const startPending = ref(false);

/** 帧率 / 比特率的可调范围（与宿主侧校验一致，见 NativeBridge.Recorder.cs） */
const FRAMERATE_MIN = 1;
const FRAMERATE_MAX = 240;
const BITRATE_MIN = 100;
const BITRATE_MAX = 200000;

/** 会话是否还没收尾 */
const sessionActive = computed(() =>
  ["selecting", "starting", "recording", "paused", "stopping"].includes(
    phase.value,
  ),
);

/** 是否正在录（暂停/恢复/完成才有意义） */
const recording = computed(() => phase.value === "recording");
const paused = computed(() => phase.value === "paused");

/** 是否已开录（工具条上的"完成"是否可用） */
const started = computed(() => recording.value || paused.value);

const phaseText = computed(() => {
  switch (phase.value) {
    case "selecting":
      return t("pages.recorder.phase.selecting");
    case "starting":
      return t("pages.recorder.phase.starting");
    case "recording":
      return t("pages.recorder.phase.recording");
    case "paused":
      return t("pages.recorder.phase.paused");
    case "stopping":
      return t("pages.recorder.phase.stopping");
    case "stopped":
      return t("pages.recorder.phase.stopped");
    default:
      return t("pages.recorder.phase.idle");
  }
});

const phaseTagType = computed(() => {
  switch (phase.value) {
    case "recording":
      return "danger";
    case "paused":
      return "warning";
    case "selecting":
    case "starting":
      return "primary";
    case "stopping":
      return "info";
    default:
      return "info";
  }
});

const timerText = computed(() => {
  const total = Math.max(0, Math.floor(elapsedSeconds.value));
  const minutes = String(Math.floor(total / 60)).padStart(2, "0");
  const seconds = String(total % 60).padStart(2, "0");
  return `${minutes}:${seconds}`;
});

const regionText = computed(() =>
  regionWidth.value > 0 ? `${regionWidth.value} × ${regionHeight.value}` : "—",
);

const displayText = computed(() =>
  displayIndex.value >= 0
    ? t("pages.recorder.displayText", { index: displayIndex.value + 1 })
    : "—",
);

const saveFileName = computed(() => {
  const path = config.saveFilePath || "";
  const idx = Math.max(path.lastIndexOf("\\"), path.lastIndexOf("/"));
  return idx >= 0 ? path.slice(idx + 1) : path;
});

const saveDirectory = computed(() => {
  const path = config.saveFilePath || "";
  const idx = Math.max(path.lastIndexOf("\\"), path.lastIndexOf("/"));
  return idx > 0 ? path.slice(0, idx) : path;
});

/** `#AARRGGBB` 转 CSS 的 `#RRGGBB`（Element Plus 的 ColorPicker 不支持 alpha） */
function toCssColor(argb: string | undefined): string {
  if (!argb) return "#ffff00";
  const value = argb.replace("#", "");
  return value.length === 8 ? `#${value.slice(2)}` : `#${value}`;
}

/** CSS 的 `#RRGGBB` 转回 `#AARRGGBB`（alpha 补 FF） */
function fromCssColor(css: string): string {
  const value = (css || "").replace("#", "");
  return value.length === 6 ? `#FF${value.toUpperCase()}` : `#FFFFFF00`;
}

/**
 * 把宿主下发的 defaults 灌进表单。
 *
 * 🔴 只覆盖**表单里有对应控件**的项：其余（`logFilePath` 等）由 `RecorderStartOptions`
 * 的初值兜住，避免宿主某天少回一个键就把表单刷成 undefined。
 */
function applyDefaults(defaults: RecorderDefaultsPayload): void {
  config.saveFilePath = defaults.saveFilePath ?? "";
  config.logFilePath = defaults.logFilePath ?? config.logFilePath;
  config.framerate = defaults.framerate ?? config.framerate;
  config.bitrate = defaults.bitrate ?? config.bitrate;
  config.isFragmentedMp4Enabled = defaults.isFragmentedMp4Enabled;
  config.isFixedFramerate = defaults.isFixedFramerate;
  config.isOutScreen1080P = defaults.isOutScreen1080P;
  config.isAudioEnabled = defaults.isAudioEnabled;
  config.isInputDeviceEnabled = defaults.isInputDeviceEnabled;
  config.isOutputDeviceEnabled = defaults.isOutputDeviceEnabled;
  config.isMouseClicksDetected = defaults.isMouseClicksDetected;
  config.isLogEnabled = defaults.isLogEnabled;
  config.isCaptureCam = defaults.isCaptureCam;
  config.anchorPoint = defaults.anchorPoint ?? 0;
  config.mouseLeftClickDetectionColor =
    defaults.mouseLeftClickDetectionColor ?? "#FFFFFF00";
  config.mouseRightClickDetectionColor =
    defaults.mouseRightClickDetectionColor ?? "#FFFFFF00";
  config.inputVolume = defaults.inputVolume ?? 1;
  config.outputVolume = defaults.outputVolume ?? 1;
}

/** 应用设备。 */
function applyDevices(payload: RecorderDevicesPayload): void {
  applyDefaults(payload.defaults);
  audioInputDevices.value = payload.audioInputDevices ?? [];
  audioOutputDevices.value = payload.audioOutputDevices ?? [];
  cameras.value = payload.cameras ?? [];
  config.audioInputDevice = payload.defaultAudioInputDevice ?? undefined;
  config.audioOutputDevice = payload.defaultAudioOutputDevice ?? undefined;
  devicesLoaded.value = true;
}

// 宿主消息

function applyState(payload: RecorderStatePayload): void {
  phase.value = payload.phase;
  elapsedSeconds.value = payload.elapsedSeconds;
  regionWidth.value = payload.regionWidth;
  regionHeight.value = payload.regionHeight;
  displayIndex.value = payload.displayIndex;
}

/** 响应 Done 事件。 */
async function onDone(payload: RecorderDonePayload): Promise<void> {
  result.value = payload;
  phase.value = "stopped";

  if (payload.error) {
    ElMessage.error(
      t("pages.recorder.errRecordFailed", {
        msg: recorderErrorText(payload.error),
      }),
    );
    return;
  }

  if (payload.canceled || !payload.savedPath) {
    ElMessage.info(t("pages.recorder.infoCanceled"));
    return;
  }

  // 原版行为：录完顺手把成品路径放进剪贴板（"复制成功"提示），
  // 宿主那边「完成」还会用资源管理器打开所在目录。
  try {
    await copyText(payload.savedPath);
    ElMessage.success(
      t("pages.recorder.msgRecordDoneCopied", { path: payload.savedPath }),
    );
    return;
  } catch {
    // 剪贴板被别的程序占用时不该把"录制成功"变成"失败"
  }

  ElMessage.success(
    t("pages.recorder.msgRecordDone", { path: payload.savedPath }),
  );
}

// 动作

async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.recorder.msgNoBridge"));
    return;
  }

  if (!config.saveFilePath) {
    ElMessage.warning(t("pages.recorder.msgNoSavePath"));
    return;
  }

  if (config.framerate < FRAMERATE_MIN || config.framerate > FRAMERATE_MAX) {
    ElMessage.warning(
      t("pages.recorder.msgFramerateRange", {
        min: FRAMERATE_MIN,
        max: FRAMERATE_MAX,
      }),
    );
    return;
  }

  if (config.bitrate < BITRATE_MIN || config.bitrate > BITRATE_MAX) {
    ElMessage.warning(
      t("pages.recorder.msgBitrateRange", {
        min: BITRATE_MIN,
        max: BITRATE_MAX,
      }),
    );
    return;
  }

  startPending.value = true;
  result.value = null;
  elapsedSeconds.value = 0;
  regionWidth.value = 0;
  regionHeight.value = 0;
  displayIndex.value = -1;

  try {
    await hostApi.recorder.start({ ...config });
    phase.value = "selecting";
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  } finally {
    startPending.value = false;
  }
}

/** 响应控件事件。 */
async function onControl(action: "pause" | "resume" | "stop"): Promise<void> {
  try {
    await hostApi.recorder.control(action);
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应取消事件。 */
async function onCancel(): Promise<void> {
  try {
    await hostApi.recorder.cancel();
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应选取目录事件。 */
async function onPickDirectory(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title: t("pages.recorder.pickDirTitle"),
    });
    if (picked.canceled || !picked.path) return;

    // 只换目录、保留文件名
    const fileName = saveFileName.value || `${timestampName()}.mp4`;
    config.saveFilePath = `${picked.path}\\${fileName}`;
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 返回时间戳名称。 */
function timestampName(): string {
  const now = new Date();
  const pad = (n: number) => String(n).padStart(2, "0");
  return (
    `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}` +
    `${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`
  );
}

/** 响应打开文件事件。 */
async function onOpenFile(): Promise<void> {
  if (!result.value?.savedPath) return;
  try {
    await hostApi.native.openPath(result.value.savedPath);
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应打开位置事件。 */
async function onOpenLocation(): Promise<void> {
  if (!result.value?.savedPath) return;
  try {
    await hostApi.native.revealInExplorer(result.value.savedPath);
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应复制路径事件。 */
async function onCopyPath(): Promise<void> {
  if (!result.value?.savedPath) return;
  try {
    await copyText(result.value.savedPath);
    ElMessage.success(t("pages.recorder.msgPathCopied"));
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

// 生命周期

const disposers: Array<() => void> = [];

onMounted(async () => {
  disposers.push(
    onHostEvent<RecorderStatePayload>(
      HostMessageNames.RecorderState,
      applyState,
    ),
  );
  disposers.push(
    onHostEvent<RecorderDonePayload>(HostMessageNames.RecorderDone, onDone),
  );

  if (!nativeBridgeAvailable) return;

  try {
    applyDevices(await hostApi.recorder.devices());
  } catch (cause) {
    ElMessage.error(
      t("pages.recorder.errReadDevices", { msg: formatHostError(cause) }),
    );
  }

  try {
    // 页面重挂时对齐：过程通知是"尽力而为"的，挂载前的推送已经丢了
    applyState(await hostApi.recorder.state());
  } catch {
    // 会话查询失败不影响本页可用性，静默按 idle 处理
  }
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();

  // ⚠️ 与 GIF 不同：这里**不**在卸载时取消会话 —— 录屏可能正在进行（用户去别的窗口制造画面），
  //    取消会白白丢掉已录内容。终态照样经 `recorder.done` 推给（可能已重挂的）页面。
  //    要取消请显式点「取消录制」或在覆盖层上按 Esc。
});
</script>

<template>
  <div class="recorder">
    <el-card shadow="never" class="settings">
      <template #header>
        <div class="card-header">
          <span>{{ t("pages.recorder.cardSettings") }}</span>
          <el-tag :type="phaseTagType" size="small" effect="dark">{{
            phaseText
          }}</el-tag>
        </div>
      </template>

      <el-scrollbar class="settings-body">
        <div class="field">
          <div class="field-label">{{ t("pages.recorder.labelSaveFile") }}</div>
          <el-input
            :model-value="saveDirectory || t('pages.recorder.tempDir')"
            readonly
          >
            <template #append>
              <el-button :disabled="sessionActive" :icon="FolderOpened" @click="onPickDirectory">{{
                t("pages.recorder.btnPick")
              }}</el-button>
            </template>
          </el-input>
          <div class="muted">
            {{ t("pages.recorder.fileNameLabel") }}{{ saveFileName || "—" }}
          </div>
        </div>

        <div class="field-row">
          <div class="field grow">
            <div class="field-label">
              {{
                t("pages.recorder.labelFramerate", {
                  min: FRAMERATE_MIN,
                  max: FRAMERATE_MAX,
                })
              }}
            </div>
            <el-input-number
              v-model="config.framerate"
              :min="FRAMERATE_MIN"
              :max="FRAMERATE_MAX"
              :step="5"
              :disabled="sessionActive"
              controls-position="right"
              class="fill"
            />
          </div>
          <div class="field grow">
            <div class="field-label">
              {{ t("pages.recorder.labelBitrate") }}
            </div>
            <el-input-number
              v-model="config.bitrate"
              :min="BITRATE_MIN"
              :max="BITRATE_MAX"
              :step="500"
              :disabled="sessionActive"
              controls-position="right"
              class="fill"
            />
          </div>
        </div>

        <div class="field">
          <div class="field-label">
            {{ t("pages.recorder.labelAudioInput") }}
          </div>
          <el-select
            v-model="config.audioInputDevice"
            :disabled="sessionActive"
            clearable
            :placeholder="t('pages.recorder.placeholderNoInput')"
            class="fill"
          >
            <el-option
              v-for="device in audioInputDevices"
              :key="device.deviceName"
              :label="device.friendlyName"
              :value="device.deviceName"
            />
          </el-select>
        </div>

        <div class="field">
          <div class="field-label">
            {{ t("pages.recorder.labelAudioOutput") }}
          </div>
          <el-select
            v-model="config.audioOutputDevice"
            :disabled="sessionActive"
            clearable
            :placeholder="t('pages.recorder.placeholderNoOutput')"
            class="fill"
          >
            <el-option
              v-for="device in audioOutputDevices"
              :key="device.deviceName"
              :label="device.friendlyName"
              :value="device.deviceName"
            />
          </el-select>
        </div>

        <el-divider content-position="left">{{
          t("pages.recorder.dividerAudio")
        }}</el-divider>

        <div class="check-grid">
          <el-checkbox
            v-model="config.isAudioEnabled"
            :disabled="sessionActive"
            >{{ t("pages.recorder.chkRecordAudio") }}</el-checkbox
          >
          <el-checkbox
            v-model="config.isInputDeviceEnabled"
            :disabled="sessionActive"
          >
            {{ t("pages.recorder.chkEnableInput") }}
          </el-checkbox>
          <el-checkbox
            v-model="config.isOutputDeviceEnabled"
            :disabled="sessionActive"
          >
            {{ t("pages.recorder.chkEnableOutput") }}
          </el-checkbox>
        </div>

        <div class="field-row">
          <div class="field grow">
            <div class="field-label">
              {{ t("pages.recorder.labelInputVolume") }}
            </div>
            <el-slider
              v-model="config.inputVolume"
              :min="0"
              :max="1"
              :step="0.05"
              :disabled="sessionActive || !config.isInputDeviceEnabled"
            />
          </div>
          <div class="field grow">
            <div class="field-label">
              {{ t("pages.recorder.labelOutputVolume") }}
            </div>
            <el-slider
              v-model="config.outputVolume"
              :min="0"
              :max="1"
              :step="0.05"
              :disabled="sessionActive || !config.isOutputDeviceEnabled"
            />
          </div>
        </div>

        <el-divider content-position="left">{{
          t("pages.recorder.dividerVideo")
        }}</el-divider>

        <div class="check-grid">
          <el-checkbox
            v-model="config.isFragmentedMp4Enabled"
            :disabled="sessionActive"
          >
            {{ t("pages.recorder.chkFragmentedMp4") }}
          </el-checkbox>
          <el-checkbox
            v-model="config.isFixedFramerate"
            :disabled="sessionActive"
            >{{ t("pages.recorder.chkFixedFramerate") }}</el-checkbox
          >
          <el-checkbox
            v-model="config.isOutScreen1080P"
            :disabled="sessionActive"
          >
            {{ t("pages.recorder.chk1080P") }}
          </el-checkbox>
          <el-checkbox
            v-model="config.isCaptureCam"
            :disabled="sessionActive || cameras.length === 0"
          >
            {{ t("pages.recorder.chkCaptureCam") }}
          </el-checkbox>
          <el-checkbox
            v-model="config.isMouseClicksDetected"
            :disabled="sessionActive"
          >
            {{ t("pages.recorder.chkMouseClicks") }}
          </el-checkbox>
          <el-checkbox
            v-model="config.isLogEnabled"
            :disabled="sessionActive"
            >{{ t("pages.recorder.chkLog") }}</el-checkbox
          >
        </div>

        <template v-if="config.isCaptureCam">
          <el-alert
            v-if="cameras.length === 0"
            type="warning"
            :closable="false"
            show-icon
            class="inline-alert"
            :title="t('pages.recorder.alertNoCamera')"
          />
          <div v-else class="muted inline-alert">
            {{
              t("pages.recorder.camFirst", {
                name: cameras[0]?.friendlyName ?? "",
              })
            }}
          </div>
        </template>

        <template v-if="config.isMouseClicksDetected">
          <div class="field-row">
            <div class="field grow">
              <div class="field-label">
                {{ t("pages.recorder.labelLeftClickColor") }}
              </div>
              <el-color-picker
                :model-value="toCssColor(config.mouseLeftClickDetectionColor)"
                :disabled="sessionActive"
                @update:model-value="
                  (value: string | null) =>
                    (config.mouseLeftClickDetectionColor = fromCssColor(
                      value ?? '#ffff00',
                    ))
                "
              />
            </div>
            <div class="field grow">
              <div class="field-label">
                {{ t("pages.recorder.labelRightClickColor") }}
              </div>
              <el-color-picker
                :model-value="toCssColor(config.mouseRightClickDetectionColor)"
                :disabled="sessionActive"
                @update:model-value="
                  (value: string | null) =>
                    (config.mouseRightClickDetectionColor = fromCssColor(
                      value ?? '#ffff00',
                    ))
                "
              />
            </div>
            <div class="field grow">
              <div class="field-label">
                {{ t("pages.recorder.labelAnchorPoint") }}
              </div>
              <el-input-number
                v-model="config.anchorPoint"
                :min="0"
                :max="100"
                :disabled="sessionActive"
                controls-position="right"
                class="fill"
              />
            </div>
          </div>
        </template>

        <div class="actions">
          <el-button
            type="primary"
            :loading="startPending"
            :disabled="sessionActive || !nativeBridgeAvailable"
            :icon="VideoPlay"
            @click="onStart"
          >
            {{ t("pages.recorder.btnStart") }}
          </el-button>
          <el-button v-if="recording" @click="onControl('pause')">{{
            t("pages.recorder.btnPause")
          }}</el-button>
          <el-button v-if="paused" @click="onControl('resume')">{{
            t("pages.recorder.btnResume")
          }}</el-button>
          <el-button v-if="started" type="success" @click="onControl('stop')">{{
            t("pages.recorder.btnFinish")
          }}</el-button>
          <el-button
            v-if="sessionActive"
            type="danger"
            plain
            @click="onCancel"
            >{{ t("pages.recorder.btnCancel") }}</el-button
          >
        </div>

        <el-descriptions :column="2" border size="small" class="stats">
          <el-descriptions-item :label="t('pages.recorder.statTimer')">{{
            timerText
          }}</el-descriptions-item>
          <el-descriptions-item :label="t('pages.recorder.statPhase')">{{
            phaseText
          }}</el-descriptions-item>
          <el-descriptions-item
            :label="t('pages.recorder.labelResultRegion')"
            >{{ regionText }}</el-descriptions-item
          >
          <el-descriptions-item :label="t('pages.recorder.statDisplay')">{{
            displayText
          }}</el-descriptions-item>
        </el-descriptions>

        <el-alert
          v-if="phase === 'selecting'"
          type="primary"
          :closable="false"
          show-icon
          class="hint"
        >
          <template #title>{{
            t("pages.recorder.hintSelectingTitle")
          }}</template>
          {{ t("pages.recorder.hintSelectingBody") }}
        </el-alert>

        <el-alert
          v-else-if="recording || paused"
          type="warning"
          :closable="false"
          show-icon
          class="hint"
        >
          <template #title>{{
            t("pages.recorder.hintRecordingTitle")
          }}</template>
          {{ t("pages.recorder.hintRecordingBody") }}
        </el-alert>

        <el-alert
          v-else-if="phase === 'stopping'"
          type="info"
          :closable="false"
          show-icon
          class="hint"
        >
          <template #title>{{
            t("pages.recorder.hintStoppingTitle")
          }}</template>
          {{ t("pages.recorder.hintStoppingBody") }}
        </el-alert>

        <el-alert v-else type="info" :closable="false" show-icon class="hint">
          <template #title>{{ t("pages.recorder.hintAboutTitle") }}</template>
          {{ t("pages.recorder.hintAboutBody") }}
        </el-alert>
      </el-scrollbar>
    </el-card>

    <el-card shadow="never" class="preview">
      <template #header>
        <div class="card-header">
          <span>{{ t("pages.recorder.cardResult") }}</span>
          <div
            v-if="result && !result.canceled && result.savedPath"
            class="header-actions"
          >
            <el-button link type="primary" @click="onOpenFile">{{
              t("pages.recorder.btnPlay")
            }}</el-button>
            <el-button link type="primary" :icon="FolderOpened" @click="onOpenLocation">{{
              t("pages.recorder.btnOpenFolder")
            }}</el-button>
            <el-button link type="primary" :icon="CopyDocument" @click="onCopyPath">{{
              t("pages.recorder.btnCopyPath")
            }}</el-button>
          </div>
        </div>
      </template>

      <div class="preview-body">
        <el-empty v-if="!result" :description="t('pages.recorder.emptyResult')">
          <template #description>
            <p>{{ t("pages.recorder.emptyResult") }}</p>
            <p class="muted">{{ t("pages.recorder.emptyResultHint") }}</p>
          </template>
        </el-empty>

        <el-empty
          v-else-if="result.canceled"
          :description="
            recorderErrorText(result.error) || t('pages.recorder.emptyCanceled')
          "
        />

        <el-result
          v-else-if="result.error"
          icon="error"
          :title="t('pages.recorder.resultFailedTitle')"
          :sub-title="recorderErrorText(result.error)"
        />

        <template v-else>
          <div class="video-stage">
            <el-icon class="done-icon" :size="56"><VideoCamera /></el-icon>
            <p class="done-title">{{ t("pages.recorder.resultSavedTitle") }}</p>
            <p class="muted">
              {{ t("pages.recorder.resultSavedBody") }}
            </p>
            <el-button type="primary" :icon="FolderOpened" @click="onOpenFile">{{
              t("pages.recorder.btnOpenWithPlayer")
            }}</el-button>
          </div>

          <el-descriptions :column="1" border size="small" class="result-meta">
            <el-descriptions-item :label="t('pages.recorder.labelSavedPath')">
              <span class="path" :title="result.savedPath">{{
                result.savedPath
              }}</span>
            </el-descriptions-item>
            <el-descriptions-item
              :label="t('pages.recorder.labelResultRegion')"
            >
              {{
                t("pages.recorder.regionWithDisplay", {
                  width: result.region.width,
                  height: result.region.height,
                  display: result.displayIndex + 1,
                })
              }}
            </el-descriptions-item>
          </el-descriptions>
        </template>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.recorder {
  display: flex;
  gap: 12px;
  height: 100%;
  align-items: stretch;
}

.settings {
  width: 420px;
  flex: 0 0 420px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.settings :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  padding: 0;
}

.settings-body {
  height: 100%;
  padding: 16px;
  box-sizing: border-box;
}

.preview {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.preview :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.header-actions {
  display: flex;
  gap: 4px;
}

.field {
  margin-bottom: 14px;
}

.field-row {
  display: flex;
  gap: 12px;
  margin-bottom: 14px;
}

.field.grow {
  flex: 1;
  min-width: 0;
  margin-bottom: 0;
}

.field-label {
  margin-bottom: 6px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.fill {
  width: 100%;
}

.check-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 4px 12px;
  margin-bottom: 14px;
}

.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin: 4px 0 14px;
}

.stats {
  margin-bottom: 12px;
}

.hint,
.inline-alert {
  margin-top: 8px;
}

.preview-body {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.video-stage {
  flex: 1;
  min-height: 160px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 12px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.done-icon {
  color: var(--el-color-success);
}

.done-title {
  margin: 0;
  font-size: var(--ydl-font-base);
  font-weight: 600;
}

.result-meta {
  flex: 0 0 auto;
}

.path {
  word-break: break-all;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
}
</style>

