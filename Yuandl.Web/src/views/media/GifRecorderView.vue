<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";

import { HostCallError, hostApi, isDomainAvailable } from "@/api/host";
import {
  HostMessageNames,
  type GifDonePayload,
  type GifStatePayload,
} from "@/api/messages";
import { onHostEvent, formatHostError } from "@/api/bridge";
import { hasMessage } from "@/locales";
import type { GifRecorderPhaseName } from "@/types/host";
import { DocumentChecked, FolderOpened, RefreshLeft, VideoPlay, View } from '@element-plus/icons-vue';
defineOptions({ name: "mediaing-gif" });

/**
 * GIF 录制
 * ----------------------------------------------------------------------------
 *
 * 🔴 **链路分工**：屏幕捕获、全屏选区覆盖层、逐帧 GIF 编码**全部在宿主**
 * （浏览器碰不到屏幕 DC，产物又是本地文件）；本页只做三件事 ——
 * 配置参数、发起会话、把成品 GIF 显示出来。
 *
 * 🔴 **本页不画选区**：选区覆盖层是原生窗口（要盖在所有程序之上、还要能被排除出
 * 屏幕捕获），故不归 Vue。这也符合"外壳归原生、内容归 Vue"的分界。
 *
 * 行为要点：
 *   · 帧率可调（5–30）；输出目录可选（空 = 桌面）；
 *   · 覆盖层用 `WDA_EXCLUDEFROMCAPTURE` 排除出捕获，红框/工具条都不会进成品；
 *   · 录制中覆盖层打开鼠标穿透，用户可以继续操作别的程序去"制造要录的画面"；
 *   · 宿主窗口在录制结束后会还原。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t } = useI18n();

/** 输出目录（空串 = 让宿主取桌面） */
const outputDirectory = ref("");
/** 是否把鼠标指针画进每一帧（「录制鼠标」复选框，默认勾选） */
const includeCursor = ref(true);
/** 目标帧率（宿主会把越界值夹到 5–30） */
const fps = ref(20);

/** 宿主下发的会话状态 */
const phase = ref<GifRecorderPhaseName>("Idle");
const frameCount = ref(0);
const elapsedSeconds = ref(0);
const regionWidth = ref(0);
const regionHeight = ref(0);

/** 最近一次的收尾结果 */
const result = ref<GifDonePayload | null>(null);

/** 成品预览（`data:` URL）；浏览器对 GIF 是原生逐帧播放的，不需要额外的动图库 */
const previewUrl = ref("");
const previewLoading = ref(false);
/** 体积过大的成品不自动读进内存，改为用户点击后再读 */
const previewSkipped = ref(false);

/** 单次发起请求在飞（防连点） */
const beginPending = ref(false);

/** 自动预览的体积门槛：超过就等用户点（Base64 会让字符串膨胀约 1/3） */
const AUTO_PREVIEW_LIMIT = 24 * 1024 * 1024;

const fpsOptions = [
  { labelKey: "pages.gifRecorder.fps.fps5", value: 5 },
  { labelKey: "pages.gifRecorder.fps.fps10", value: 10 },
  { labelKey: "pages.gifRecorder.fps.fps15", value: 15 },
  { labelKey: "pages.gifRecorder.fps.fps20", value: 20 },
  { labelKey: "pages.gifRecorder.fps.fps25", value: 25 },
  { labelKey: "pages.gifRecorder.fps.fps30", value: 30 },
];

/** 会话是否还没收尾 */
const sessionActive = computed(
  () =>
    phase.value === "Selecting" ||
    phase.value === "Recording" ||
    phase.value === "Paused",
);

/** 是否正在录（工具条上的暂停/完成才有意义） */
const recording = computed(
  () => phase.value === "Recording" || phase.value === "Paused",
);

const phaseText = computed(() => {
  switch (phase.value) {
    case "Selecting":
      return t("pages.gifRecorder.phases.selecting");
    case "Recording":
      return t("pages.gifRecorder.phases.recording");
    case "Paused":
      return t("pages.gifRecorder.phases.paused");
    case "Finished":
      return t("pages.gifRecorder.phases.finished");
    case "Canceled":
      return t("pages.gifRecorder.phases.canceled");
    default:
      return t("pages.gifRecorder.phases.idle");
  }
});

const phaseTagType = computed(() => {
  switch (phase.value) {
    case "Recording":
      return "danger";
    case "Paused":
      return "warning";
    case "Selecting":
      return "primary";
    case "Finished":
      return "success";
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

const outputDirectoryText = computed(
  () => outputDirectory.value || t("pages.gifRecorder.defaultDirectory"),
);

/** 成品体积的可读文本 */
function formatBytes(bytes: number): string {
  if (!bytes || bytes <= 0) return "0 B";
  const units = ["B", "KB", "MB", "GB"];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit += 1;
  }
  return `${value.toFixed(unit === 0 ? 0 : 1)} ${units[unit]}`;
}

/** GIF 自身时长（各帧延迟之和，不含暂停） */
function formatGifDuration(ms: number): string {
  if (!ms || ms <= 0) return "—";
  const total = ms / 1000;
  const minutes = Math.floor(total / 60);
  const seconds = (total - minutes * 60).toFixed(1);
  return minutes > 0
    ? t("pages.gifRecorder.durationMinutes", { minutes, seconds })
    : t("pages.gifRecorder.durationSeconds", { seconds });
}

/** 描述错误。 */
function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message;
  return formatHostError(cause);
}

// ----------------------------------------------------------------------------
// 宿主消息
// ----------------------------------------------------------------------------

function applyState(payload: GifStatePayload): void {
  phase.value = payload.phase;
  frameCount.value = payload.frameCount;
  elapsedSeconds.value = payload.elapsedSeconds;
  regionWidth.value = payload.regionWidth;
  regionHeight.value = payload.regionHeight;
}

/** 响应状态事件。 */
function onState(payload: GifStatePayload): void {
  applyState(payload);
}

/** 渲染宿主失败原因：优先词条键，其次是工具/异常原文。 */
function gifErrorText(payload: GifDonePayload): string {
  if (payload.errorKey) {
    return hasMessage(payload.errorKey)
      ? t(payload.errorKey, payload.errorParams ?? {})
      : payload.errorKey;
  }
  return payload.error;
}

/** 响应 Done 事件。 */
async function onDone(payload: GifDonePayload): Promise<void> {
  phase.value = payload.canceled ? "Canceled" : "Finished";
  frameCount.value = payload.frameCount;

  result.value = payload;
  previewUrl.value = "";
  previewSkipped.value = false;

  const reason = gifErrorText(payload);
  if (reason) {
    ElMessage.error(t("pages.gifRecorder.recordFailed", { msg: reason }));
    return;
  }

  if (payload.canceled || !payload.filePath) {
    ElMessage.info(t("pages.gifRecorder.canceledNoFile"));
    return;
  }

  ElMessage.success(
    t("pages.gifRecorder.recordDone", {
      name: payload.fileName,
      frames: payload.frameCount,
      size: formatBytes(payload.sizeBytes),
    }),
  );

  if (payload.sizeBytes > AUTO_PREVIEW_LIMIT) {
    previewSkipped.value = true;
    return;
  }

  await loadPreview();
}

// ----------------------------------------------------------------------------
// 动作
// ----------------------------------------------------------------------------

async function onBegin(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.gifRecorder.bridgeUnavailable"));
    return;
  }

  beginPending.value = true;
  // 清掉上一次的成品，避免"新会话开着、旧图还挂在旁边"造成误读
  result.value = null;
  previewUrl.value = "";
  previewSkipped.value = false;
  frameCount.value = 0;
  elapsedSeconds.value = 0;

  try {
    await hostApi.gif.begin({
      includeCursor: includeCursor.value,
      fps: fps.value,
      outputDirectory: outputDirectory.value,
    });
    phase.value = "Selecting";
  } catch (cause) {
    ElMessage.error(describeError(cause));
  } finally {
    beginPending.value = false;
  }
}

/** 响应取消事件。 */
async function onCancel(): Promise<void> {
  try {
    await hostApi.gif.cancel();
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/** 响应选取目录事件。 */
async function onPickDirectory(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title: t("pages.gifRecorder.pickFolderTitle"),
    });
    if (!picked.canceled && picked.path) {
      outputDirectory.value = picked.path;
    }
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/** 响应重置目录事件。 */
function onResetDirectory(): void {
  outputDirectory.value = "";
}

/** 加载预览。 */
async function loadPreview(): Promise<void> {
  const path = result.value?.filePath;
  if (!path) return;

  previewLoading.value = true;
  try {
    const data = await hostApi.file.readBase64(path);
    previewUrl.value = `data:${data.mimeType || "image/gif"};base64,${data.base64}`;
    previewSkipped.value = false;
  } catch (cause) {
    ElMessage.error(
      t("pages.gifRecorder.loadFailed", { msg: describeError(cause) }),
    );
  } finally {
    previewLoading.value = false;
  }
}

/** 响应打开位置事件。 */
async function onOpenLocation(): Promise<void> {
  if (!result.value?.filePath) return;
  try {
    await hostApi.native.revealInExplorer(result.value.filePath);
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/** 响应打开文件事件。 */
async function onOpenFile(): Promise<void> {
  if (!result.value?.filePath) return;
  try {
    await hostApi.native.openPath(result.value.filePath);
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/** 响应保存 As 事件。 */
async function onSaveAs(): Promise<void> {
  const source = result.value;
  if (!source?.filePath) return;

  try {
    const picked = await hostApi.file.pickSave({
      title: t("pages.gifRecorder.saveAsTitle"),
      // 🔴 原生 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的复数分隔符
      //    → 词条里拆成四条不含 `|` 的短句，这里再拼回去。
      filter: [
        t("pages.gifRecorder.filterGifDesc"),
        t("pages.gifRecorder.filterGifPattern"),
        t("pages.gifRecorder.filterAllDesc"),
        t("pages.gifRecorder.filterAllPattern"),
      ].join("|"),
      fileName: source.fileName || "recording.gif",
    });

    if (picked.canceled || !picked.path) return;

    // 用户可能把扩展名删了 —— 补回 .gif，否则双击打不开
    const target = /\.gif$/i.test(picked.path)
      ? picked.path
      : `${picked.path}.gif`;
    const data = await hostApi.file.readBase64(source.filePath);
    await hostApi.file.writeBase64(target, data.base64);

    ElMessage.success(t("pages.gifRecorder.savedAs", { path: target }));
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = [];

onMounted(async () => {
  disposers.push(
    onHostEvent<GifStatePayload>(HostMessageNames.GifState, onState),
  );
  disposers.push(
    onHostEvent<GifDonePayload>(
      HostMessageNames.GifDone,
      (payload) => void onDone(payload),
    ),
  );

  if (!nativeBridgeAvailable) return;

  try {
    // 页面重挂时对齐：过程通知是"尽力而为"的，挂载前的推送已经丢了
    applyState(await hostApi.gif.state());
  } catch {
    // 会话查询失败不影响本页可用性，静默按 Idle 处理
  }
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();

  // ⚠️ 只在"还在框选"阶段放弃会话；已经在录就让它跑完（收尾结果照样会推到下次挂载的页面）
  if (sessionActive.value && nativeBridgeAvailable) {
    void hostApi.gif.reset().catch(() => {});
  }
});
</script>

<template>
  <div class="gif-recorder">
    <el-card shadow="never" class="settings">
      <template #header>
        <div class="card-header">
          <span>{{ t("pages.gifRecorder.settingsTitle") }}</span>
          <el-tag :type="phaseTagType" size="small" effect="dark">{{
            phaseText
          }}</el-tag>
        </div>
      </template>

      <div class="field">
        <div class="field-label">
          {{ t("pages.gifRecorder.labelRecordCursor") }}
        </div>
        <el-checkbox v-model="includeCursor" :disabled="sessionActive">
          {{ t("pages.gifRecorder.optRecordCursor") }}
        </el-checkbox>
      </div>

      <div class="field">
        <div class="field-label">{{ t("pages.gifRecorder.labelFps") }}</div>
        <el-select v-model="fps" :disabled="sessionActive" class="fill">
          <el-option
            v-for="item in fpsOptions"
            :key="item.value"
            :label="t(item.labelKey)"
            :value="item.value"
          />
        </el-select>
      </div>

      <div class="field">
        <div class="field-label">
          {{ t("pages.gifRecorder.labelSaveDirectory") }}
        </div>
        <el-input :model-value="outputDirectoryText" readonly>
          <template #append>
            <el-button :disabled="sessionActive" @click="onPickDirectory">{{
              t("pages.gifRecorder.btnChoose")
            }}</el-button>
          </template>
        </el-input>
        <el-button
          v-if="outputDirectory"
          link
          type="primary"
          :disabled="sessionActive"
          :icon="RefreshLeft"
          @click="onResetDirectory"
        >
          {{ t("pages.gifRecorder.btnResetDirectory") }}
        </el-button>
      </div>

      <div class="actions">
        <el-button
          type="primary"
          :loading="beginPending"
          :disabled="sessionActive"
          :icon="VideoPlay"
          @click="onBegin"
        >
          {{ t("pages.gifRecorder.btnStart") }}
        </el-button>
        <el-button v-if="sessionActive" @click="onCancel">{{
          t("pages.gifRecorder.btnCancel")
        }}</el-button>
      </div>

      <el-descriptions :column="2" border size="small" class="stats">
        <el-descriptions-item :label="t('pages.gifRecorder.labelTimer')">{{
          timerText
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.gifRecorder.labelFrameCount')">{{
          frameCount
        }}</el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.gifRecorder.labelRegion')"
          :span="2"
          >{{ regionText }}</el-descriptions-item
        >
      </el-descriptions>

      <el-alert
        v-if="phase === 'Selecting'"
        type="primary"
        :closable="false"
        show-icon
        class="hint"
      >
        <template #title>{{ t("pages.gifRecorder.hintSelectTitle") }}</template>
        {{ t("pages.gifRecorder.hintSelectBody") }}
      </el-alert>

      <el-alert
        v-else-if="recording"
        type="warning"
        :closable="false"
        show-icon
        class="hint"
      >
        <template #title>{{
          t("pages.gifRecorder.hintRecordingTitle")
        }}</template>
        {{ t("pages.gifRecorder.hintRecordingBody") }}
      </el-alert>

      <el-alert v-else type="info" :closable="false" show-icon class="hint">
        <template #title>{{ t("pages.gifRecorder.hintAboutTitle") }}</template>
        {{ t("pages.gifRecorder.hintAboutBody") }}
      </el-alert>
    </el-card>

    <el-card shadow="never" class="preview">
      <template #header>
        <div class="card-header">
          <span>{{ t("pages.gifRecorder.previewTitle") }}</span>
          <div
            v-if="result && !result.canceled && result.filePath"
            class="header-actions"
          >
            <el-button link type="primary" :icon="FolderOpened" @click="onOpenFile">{{
              t("pages.gifRecorder.btnOpen")
            }}</el-button>
            <el-button link type="primary" :icon="FolderOpened" @click="onOpenLocation">{{
              t("pages.gifRecorder.btnOpenFolder")
            }}</el-button>
            <el-button link type="primary" :icon="DocumentChecked" @click="onSaveAs">{{
              t("pages.gifRecorder.btnSaveAs")
            }}</el-button>
          </div>
        </div>
      </template>

      <div class="preview-body">
        <el-empty
          v-if="!result"
          :description="t('pages.gifRecorder.emptyTitle')"
        >
          <template #description>
            <p>{{ t("pages.gifRecorder.emptyTitle") }}</p>
            <p class="muted">{{ t("pages.gifRecorder.emptyHint") }}</p>
          </template>
        </el-empty>

        <el-empty
          v-else-if="result.canceled"
          :description="
            gifErrorText(result) || t('pages.gifRecorder.canceledTitle')
          "
        />

        <template v-else>
          <div v-if="previewUrl" class="preview-stage">
            <img :src="previewUrl" :alt="t('pages.gifRecorder.imgAlt')" />
          </div>

          <div v-else-if="previewSkipped" class="preview-stage skipped">
            <p>
              {{
                t("pages.gifRecorder.previewSkipped", {
                  size: formatBytes(result.sizeBytes),
                })
              }}
            </p>
            <el-button :loading="previewLoading" :icon="View" @click="loadPreview">{{
              t("pages.gifRecorder.btnLoadPreviewAnyway")
            }}</el-button>
          </div>

          <div v-else class="preview-stage skipped">
            <el-button :loading="previewLoading" :icon="View" @click="loadPreview">{{
              t("pages.gifRecorder.btnLoadPreview")
            }}</el-button>
          </div>

          <el-descriptions :column="3" border size="small" class="result-meta">
            <el-descriptions-item
              :label="t('pages.gifRecorder.labelFileName')"
              >{{ result.fileName }}</el-descriptions-item
            >
            <el-descriptions-item :label="t('pages.gifRecorder.labelSize')">{{
              formatBytes(result.sizeBytes)
            }}</el-descriptions-item>
            <el-descriptions-item :label="t('pages.gifRecorder.labelFrames')">{{
              result.frameCount
            }}</el-descriptions-item>
            <el-descriptions-item
              :label="t('pages.gifRecorder.labelDuration')"
              >{{ formatGifDuration(result.durationMs) }}</el-descriptions-item
            >
            <el-descriptions-item
              :label="t('pages.gifRecorder.labelDimensions')"
              >{{ result.width }} × {{ result.height }}</el-descriptions-item
            >
            <el-descriptions-item :label="t('pages.gifRecorder.labelLocation')">
              <span class="path" :title="result.filePath">{{
                result.filePath
              }}</span>
            </el-descriptions-item>
          </el-descriptions>
        </template>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.gif-recorder {
  display: flex;
  gap: 12px;
  height: 100%;
  align-items: stretch;
}

.settings {
  width: 340px;
  flex: 0 0 340px;
  overflow: auto;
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

.field-label {
  margin-bottom: 6px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.fill {
  width: 100%;
}

.actions {
  display: flex;
  gap: 8px;
  margin-bottom: 14px;
}

.stats {
  margin-bottom: 12px;
}

.hint {
  margin-top: 4px;
}

.preview-body {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.preview-stage {
  flex: 1;
  min-height: 120px;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: auto;
  padding: 12px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.preview-stage img {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
}

.preview-stage.skipped {
  flex-direction: column;
  gap: 10px;
  text-align: center;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.result-meta {
  flex: 0 0 auto;
}

.path {
  word-break: break-all;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}
</style>
