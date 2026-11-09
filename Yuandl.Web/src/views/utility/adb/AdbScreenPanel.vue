<!--
  子组件：屏幕控制面板
  用途：屏幕控制标签页（实时画面 + 录屏 + 按键 + logcat）
-->
<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from "vue";
import {
  Back,
  HomeFilled,
  Menu,
  Minus,
  Monitor,
  Picture,
  Plus,
  SwitchButton,
  VideoCamera,
  VideoPause,
  View,
} from "@element-plus/icons-vue";
import { hostApi } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { AdbDevicePayload } from "@/api/messages";

defineOptions({ name: "AdbScreenPanel" });

/** 组件属性 */
const props = defineProps<{
  /** 当前设备（未选择时为 null） */
  device: AdbDevicePayload | null;
  /** logcat 内容（由父组件从 adb.logcat 推送接收） */
  logContent: string;
  /** 当前设备是否正在查看日志 */
  isOpenLog: boolean;
  /** 当前是否正在录屏 */
  isRecording: boolean;
}>();

/** 组件事件 */
const emit = defineEmits<{
  /** 录屏状态变化（开始/停止后同步给父组件） */
  (e: "recordingChange", value: boolean): void;
}>();

const { t } = useI18n();

/** 当前截图（PNG base64，不含 data: 前缀） */
const screenshotBase64 = ref("");
/** 是否正在抓取截图 */
const capturing = ref(false);
/** 是否自动刷新画面（默认开启，进入页面即开始拉取预览） */
const autoRefresh = ref(true);
/** 是否正在启动/停止录屏 */
const recordBusy = ref(false);
/** 是否正在切换日志 */
const logBusy = ref(false);

/** 自动刷新定时器 */
let refreshTimer: number | null = null;

/** 设备是否可用 */
const available = computed(() => !!props.device && props.device.state === 2);

/** 画面地址 */
const previewSrc = computed(() =>
  screenshotBase64.value ? `data:image/png;base64,${screenshotBase64.value}` : "",
);

/**
 * 抓取一次设备截图。
 * @param silent 为 true 时失败不弹提示（自动刷新场景）
 */
async function capture(silent = false): Promise<void> {
  if (!props.device || capturing.value) return;
  capturing.value = true;
  try {
    const result = await hostApi.adb.captureScreen(props.device.id);
    screenshotBase64.value = result.base64;
  } catch (cause) {
    if (!silent) {
      ElMessage.warning(formatHostError(cause));
    }
  } finally {
    capturing.value = false;
  }
}

/** 保存当前截图到电脑 */
async function savePng(): Promise<void> {
  if (!screenshotBase64.value) return;
  try {
    // 弹「另存为」，取消则不发请求
    const picked = await hostApi.file.pickSave({
      title: t("pages.adb.screen.savePngTitle"),
      filter: "PNG (*.png)|*.png",
      fileName: `screenshot_${Date.now()}.png`,
    });
    if (picked.canceled || !picked.path) {
      ElMessage.info(t("pages.adb.screen.saveCanceled"));
      return;
    }
    await hostApi.file.writeBase64(picked.path, screenshotBase64.value);
    ElMessage.success(t("pages.adb.screen.saveDone"));
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 启动 scrcpy 投屏 */
async function startScrcpy(): Promise<void> {
  if (!props.device) return;
  try {
    await hostApi.adb.scrcpy(props.device.id);
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 开始录屏 */
async function startRecording(): Promise<void> {
  if (!props.device || recordBusy.value) return;
  recordBusy.value = true;
  try {
    // 单次 180 秒上限，够用且符合 Android 限制
    await hostApi.adb.startScreenRecord(props.device.id, 180);
    emit("recordingChange", true);
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    recordBusy.value = false;
  }
}

/** 停止录屏并保存到电脑 */
async function stopRecording(): Promise<void> {
  if (!props.device || recordBusy.value) return;
  recordBusy.value = true;
  try {
    // 先让用户选保存位置；取消也仍然停止录屏，落到系统临时目录
    const picked = await hostApi.file.pickSave({
      title: t("pages.adb.screen.recordSaveTitle"),
      filter: "MP4 (*.mp4)|*.mp4",
      fileName: `record_${Date.now()}.mp4`,
    });
    const savePath = picked.canceled || !picked.path ? "" : picked.path;
    const result = await hostApi.adb.stopScreenRecord(
      props.device.id,
      savePath,
    );
    emit("recordingChange", false);
    ElMessage.success(
      t("pages.adb.screen.recordSaved", { path: result.savedPath }),
    );
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    recordBusy.value = false;
  }
}

/** 发送单个系统按键 */
async function sendKey(keyCode: string): Promise<void> {
  if (!props.device) return;
  try {
    await hostApi.adb.inputKey(props.device.id, keyCode);
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 查看/停止 logcat */
async function toggleLog(): Promise<void> {
  if (!props.device || logBusy.value) return;
  logBusy.value = true;
  try {
    await hostApi.adb.toggleLog(props.device.id);
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    logBusy.value = false;
  }
}

/** 按键定义（label 为 i18n 键，code 为 Android keyevent 名） */
const keys = [
  { label: "pages.adb.screen.keyPower", code: "KEYCODE_POWER", icon: SwitchButton },
  { label: "pages.adb.screen.keyVolDown", code: "KEYCODE_VOLUME_DOWN", icon: Minus },
  { label: "pages.adb.screen.keyVolUp", code: "KEYCODE_VOLUME_UP", icon: Plus },
  { label: "pages.adb.screen.keyBack", code: "KEYCODE_BACK", icon: Back },
  { label: "pages.adb.screen.keyHome", code: "KEYCODE_HOME", icon: HomeFilled },
  { label: "pages.adb.screen.keyRecent", code: "KEYCODE_APP_SWITCH", icon: Menu },
];

/** 停止自动刷新定时器 */
function stopAutoRefresh(): void {
  if (refreshTimer !== null) {
    window.clearInterval(refreshTimer);
    refreshTimer = null;
  }
}

/** 根据开关启停自动刷新 */
function syncAutoRefresh(): void {
  stopAutoRefresh();
  if (autoRefresh.value && available.value) {
    // 开启时立即抓一帧，避免等满一个轮询周期
    void capture(true);
    refreshTimer = window.setInterval(() => {
      void capture(true);
    }, 1500);
  }
}

// 设备切换时清空画面并重新应用自动刷新（首次挂载也执行）
watch(
  () => props.device?.id,
  () => {
    screenshotBase64.value = "";
    syncAutoRefresh();
  },
  { immediate: true },
);

// 可用性变化时同步自动刷新
watch(available, () => {
  syncAutoRefresh();
});

// 自动刷新开关变化
watch(autoRefresh, () => {
  syncAutoRefresh();
});

onBeforeUnmount(() => {
  stopAutoRefresh();
});
</script>

<template>
  <div v-if="!props.device" class="adb-panel">
    <div class="adb-card">
      <div class="adb-empty">
        <el-icon class="adb-empty__icon"><Monitor /></el-icon>
        {{ t("pages.adb.info.noDevice") }}
      </div>
    </div>
  </div>

  <div v-else class="adb-panel screen adb-scroll">
    <!-- 实时画面 -->
    <div class="adb-card">
      <div class="adb-card__head">
        <span class="adb-card__title">{{ t("pages.adb.screen.livePreview") }}</span>
        <el-tag v-if="props.isRecording" type="danger" size="small" effect="dark">
          {{ t("pages.adb.screen.recording") }}
        </el-tag>
        <span class="adb-card__spacer" />
        <el-switch
          v-model="autoRefresh"
          size="small"
          :disabled="!available"
          :active-text="t('pages.adb.screen.autoRefresh')"
        />
      </div>
      <div class="preview">
        <img v-if="previewSrc" class="preview__img" :src="previewSrc" alt="device screen" />
        <div v-else class="preview__empty">
          <el-icon class="preview__empty-icon"><Picture /></el-icon>
          <span>{{ t("pages.adb.screen.noPreview") }}</span>
        </div>
      </div>
      <div class="adb-card__body toolbar-line">
        <el-button
          type="primary"
          size="small"
          :icon="View"
          :loading="capturing"
          :disabled="!available"
          @click="capture(false)"
        >
          {{ t("pages.adb.screen.capture") }}
        </el-button>
        <el-button size="small" :icon="Picture" :disabled="!screenshotBase64" @click="savePng">
          {{ t("pages.adb.screen.savePng") }}
        </el-button>
        <el-button size="small" :icon="Monitor" :disabled="!available" @click="startScrcpy">
          {{ t("pages.adb.screen.scrcpy") }}
        </el-button>
        <el-button
          v-if="!props.isRecording"
          type="danger"
          size="small"
          plain
          :icon="VideoCamera"
          :loading="recordBusy"
          :disabled="!available"
          @click="startRecording"
        >
          {{ t("pages.adb.screen.recordStart") }}
        </el-button>
        <el-button
          v-else
          type="danger"
          size="small"
          :icon="VideoPause"
          :loading="recordBusy"
          @click="stopRecording"
        >
          {{ t("pages.adb.screen.recordStop") }}
        </el-button>
        <span v-if="props.isRecording" class="record-hint">
          {{ t("pages.adb.screen.recordingHint") }}
        </span>
      </div>
    </div>

    <!-- 按键控制（一行式操作区，不再套卡片） -->
    <div class="adb-strip">
      <span class="adb-strip__title">{{ t("pages.adb.screen.keys") }}</span>
      <el-button
        v-for="key in keys"
        :key="key.code"
        size="small"
        :icon="key.icon"
        :disabled="!available"
        @click="sendKey(key.code)"
      >
        {{ t(key.label) }}
      </el-button>
    </div>

    <!-- logcat（标题行 + 终端内容，不再套 head/body 两层） -->
    <div class="adb-section">
      <div class="adb-section__head">
        <span class="adb-strip__title">{{ t("pages.adb.screen.logcat") }}</span>
        <span class="adb-strip__spacer" />
        <el-button
          size="small"
          :loading="logBusy"
          :type="props.isOpenLog ? 'warning' : 'primary'"
          plain
          :disabled="!available"
          @click="toggleLog"
        >
          {{ props.isOpenLog ? t("pages.adb.screen.stopLog") : t("pages.adb.screen.startLog") }}
        </el-button>
      </div>
      <pre class="logcat adb-mono">{{ props.logContent || t("pages.adb.screen.noLog") }}</pre>
    </div>
  </div>
</template>

<style lang="scss" scoped>
@use "./adb-shared.scss" as *;

.preview {
  display: flex;
  align-items: center;
  justify-content: center;
  height: clamp(220px, 38vh, 420px);
  padding: var(--ydl-space-4);
  background: var(--ydl-term-bg);
  overflow: hidden;
}

.preview__img {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
  border-radius: var(--ydl-radius-md);
}

.preview__empty {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: var(--ydl-space-2);
  color: var(--ydl-term-empty);
  font-size: 13px;
}

.preview__empty-icon {
  font-size: 34px;
}

.toolbar-line {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--ydl-space-2);
  padding-top: var(--ydl-space-3);
  padding-bottom: var(--ydl-space-3);
  border-top: 1px solid var(--ydl-surface-border);
}

.toolbar-line :deep(.el-button) {
  margin-left: 0;
}

.record-hint {
  font-size: 12px;
  color: var(--el-color-danger);
}

.logcat {
  margin: 0;
  padding: var(--ydl-space-3) var(--ydl-space-4);
  min-height: 140px;
  max-height: 240px;
  overflow: auto;
  background: var(--ydl-term-bg);
  color: var(--ydl-term-text);
  font-size: 11px;
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-all;
  border: 1px solid var(--ydl-surface-border);
  border-radius: var(--ydl-radius-xl);
}
</style>
