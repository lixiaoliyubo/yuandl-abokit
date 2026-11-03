<!--
  工具：视频文案提取（菜单：多媒体）
  路由：/mediaing/video-transcript
  形态：桌面专属（浏览器不可用：ffmpeg 抽音 + Whisper 进程内转写 + 模型落盘）
  前后端链路：hostApi.videoTranscript、hostApi.file、hostApi.native.copyText、@/api/bridge
-->

<script setup lang="ts">
import { hostApi, isDomainAvailable } from "@/api/host";
import {
  HostMessageNames,
  type VideoTranscriptDonePayload,
  type VideoTranscriptProgressPayload,
} from "@/api/messages";
import { onHostEvent, formatHostError } from "@/api/bridge";
import type { VideoTranscriptModelDto } from "@/types/host";
import {
  CopyDocument,
  Delete,
  Download,
  VideoPlay,
} from "@element-plus/icons-vue";

defineOptions({ name: "mediaing-video-transcript" });

/**
 * 视频文案提取
 *
 * 🔴 **链路分工**：抽音（ffmpeg 子进程）、转写（Whisper.net 进程内推理）、
 * 模型下载落盘（%LOCALAPPDATA%）**全部在宿主**（Services/VideoTranscript）；
 * 本页只负责选文件、选模型、展示进度、编辑分段与导出。
 *
 * 🔴 **交互形态**：发起立即返回 taskId；进度/终态走
 * `videoTranscript.progress` / `videoTranscript.done` 消息回推，
 * 模型下载复用同一对消息（taskId 为 `model:<id>`）。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t, te } = useI18n();

const inputPath = ref("");
const modelId = ref("small");
const language = ref("zh");
const ffmpegAvailable = ref(true);
const models = ref<VideoTranscriptModelDto[]>([]);
const probing = ref(true);

const running = ref(false);
const phase = ref<"extract" | "transcribe" | "download">("extract");
const percent = ref(0);
const liveText = ref("");
const currentTaskId = ref("");

/** 模型下载中的状态表（modelId → 百分比） */
const downloading = ref<Record<string, number>>({});

/** 转写结果分段（文本可编辑） */
interface EditableSegment {
  start: number;
  end: number;
  text: string;
}
const segments = ref<EditableSegment[]>([]);
/** 纯文案（done 时按分段生成；之后用户可自由编辑） */
const plainText = ref("");
const resultDuration = ref(0);

const selectedModel = computed(() =>
  models.value.find((m) => m.id === modelId.value),
);

const canStart = computed(
  () =>
    nativeBridgeAvailable &&
    ffmpegAvailable.value &&
    inputPath.value.length > 0 &&
    selectedModel.value?.available === true &&
    !running.value &&
    downloading.value[modelId.value] === undefined,
);

const phaseText = computed(() => {
  if (phase.value === "extract") return t("pages.videoTranscript.phaseExtract");
  if (phase.value === "transcribe")
    return t("pages.videoTranscript.phaseTranscribe");
  return t("pages.videoTranscript.phaseDownload");
});

const modelOptions = computed(() =>
  models.value.map((m) => ({
    id: m.id,
    label: t(`pages.videoTranscript.model${m.id.charAt(0).toUpperCase()}${m.id.slice(1)}`),
    suffix: m.available ? "" : `（${t("pages.videoTranscript.modelNotDownloaded")}）`,
  })),
);

/** 统一错误文案：宿主词条键 → 按当前语言渲染；否则显示原文。 */
function describeHostError(messageKey: string | undefined, detail: string | undefined): string {
  if (messageKey && te(messageKey)) return t(messageKey, { detail: detail ?? "" });
  return detail ?? t("pages.videoTranscript.startFailed");
}

/** 时间戳格式化（表格列）：mm:ss 或 hh:mm:ss。 */
function formatTime(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const sec = s % 60;
  const pad = (n: number) => String(n).padStart(2, "0");
  return h > 0 ? `${h}:${pad(m)}:${pad(sec)}` : `${pad(m)}:${pad(sec)}`;
}

/** SRT 时间：00:01:02,345。 */
function srtTime(seconds: number): string {
  const ms = Math.max(0, Math.round(seconds * 1000));
  const h = Math.floor(ms / 3_600_000);
  const m = Math.floor((ms % 3_600_000) / 60_000);
  const s = Math.floor((ms % 60_000) / 1000);
  const rest = ms % 1000;
  const pad = (n: number, w = 2) => String(n).padStart(w, "0");
  return `${pad(h)}:${pad(m)}:${pad(s)},${pad(rest, 3)}`;
}

/** 按分段重新生成纯文案（去时间戳连排）。 */
function rebuildPlainText(): void {
  plainText.value = segments.value.map((s) => s.text).join("");
}

/** 事件：进度（转写 + 模型下载共用，按 taskId 区分）。 */
function onProgress(payload: VideoTranscriptProgressPayload): void {
  if (payload.taskId.startsWith("model:")) {
    const id = payload.taskId.slice("model:".length);
    if (payload.phase === "download") {
      downloading.value = { ...downloading.value, [id]: payload.percent };
    }
    return;
  }
  if (payload.taskId !== currentTaskId.value) return;
  phase.value = payload.phase;
  percent.value = payload.percent;
  if (payload.phase === "transcribe" && payload.text) {
    liveText.value = payload.text;
  }
}

/** 事件：终态（转写 / 模型下载）。 */
function onDone(payload: VideoTranscriptDonePayload): void {
  if (payload.taskId.startsWith("model:")) {
    const id = payload.taskId.slice("model:".length);
    if (downloading.value[id] !== undefined) {
      const next = { ...downloading.value };
      delete next[id];
      downloading.value = next;
    }
    const def = models.value.find((m) => m.id === id);
    if (payload.status === "Completed" && def) {
      def.available = true;
      ElMessage.success(t("pages.videoTranscript.downloadDone"));
    } else if (payload.status === "Failed") {
      ElMessage.error(describeHostError(payload.messageKey, payload.error));
    }
    return;
  }

  if (payload.taskId !== currentTaskId.value) return;
  running.value = false;
  percent.value = 100;

  if (payload.status === "Completed") {
    segments.value = (payload.segments ?? []).map((s) => ({ ...s }));
    rebuildPlainText();
    resultDuration.value = payload.durationSeconds ?? 0;
    liveText.value = "";
    ElMessage.success(t("pages.videoTranscript.completed"));
  } else if (payload.status === "Canceled") {
    ElMessage.warning(t("pages.videoTranscript.canceled"));
  } else {
    ElMessage.error(describeHostError(payload.messageKey, payload.error));
  }
}

/** 响应选取媒体文件事件（宿主文件对话框，返回绝对路径）。 */
async function onPickFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.videoTranscript.pickFile"),
      filter:
        "媒体文件 (*.mp4;*.mkv;*.mov;*.avi;*.webm;*.flv;*.ts;*.m4v;*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg)|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.flv;*.ts;*.m4v;*.mp3;*.m4a;*.aac;*.wav;*.flac;*.ogg|所有文件 (*.*)|*.*",
    });
    if (picked.canceled || picked.paths.length === 0) return;
    inputPath.value = picked.paths[0] ?? "";
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应「开始提取 / 取消」事件：运行中即取消，否则发起转写。 */
async function onStart(): Promise<void> {
  if (running.value) {
    try {
      await hostApi.videoTranscript.cancel();
    } catch (cause) {
      ElMessage.error(formatHostError(cause));
    }
    return;
  }

  try {
    running.value = true;
    percent.value = 0;
    liveText.value = "";
    segments.value = [];
    plainText.value = "";
    const started = await hostApi.videoTranscript.start({
      input: inputPath.value,
      modelId: modelId.value,
      language: language.value,
    });
    currentTaskId.value = started.taskId;
  } catch (cause) {
    running.value = false;
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应「下载模型」事件：宿主后台下载（断点续传），进度走消息回推。 */
async function onDownloadModel(): Promise<void> {
  if (!modelId.value) return;
  try {
    await hostApi.videoTranscript.downloadModel(modelId.value);
    downloading.value = { ...downloading.value, [modelId.value]: 0 };
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应「删除模型」事件：删除本地 ggml 文件并刷新落盘状态。 */
async function onDeleteModel(): Promise<void> {
  if (!modelId.value) return;
  try {
    const res = await hostApi.videoTranscript.deleteModel(modelId.value);
    if (res.deleted && selectedModel.value) {
      selectedModel.value.available = false;
      ElMessage.success(t("pages.videoTranscript.modelDeleted"));
    }
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  }
}

/** 响应分段行的删除事件：同步重生成纯文案。 */
function onDeleteSegment(index: number): void {
  segments.value.splice(index, 1);
  rebuildPlainText();
}

/** 响应「复制文案」事件：走宿主剪贴板（WebView2 内 navigator.clipboard 会被 PermissionRequested 拦）。 */
async function onCopy(): Promise<void> {
  try {
    await hostApi.native.copyText(plainText.value);
    ElMessage.success(t("pages.videoTranscript.copied"));
  } catch (cause) {
    ElMessage.error(
      t("pages.videoTranscript.copyFailed", { detail: formatHostError(cause) }),
    );
  }
}

/** 导出 SRT 字幕（另存为对话框 → 宿主写盘）。 */
async function onExportSrt(): Promise<void> {
  try {
    const base = inputPath.value.replace(/\.[^.]+$/, "");
    const picked = await hostApi.file.pickSave({
      title: t("pages.videoTranscript.pickSrtTitle"),
      fileName: `${base}.srt`,
    });
    if (picked.canceled || !picked.path) {
      ElMessage.info(t("pages.videoTranscript.saveCanceled"));
      return;
    }
    const body = segments.value
      .map(
        (s, i) =>
          `${i + 1}\n${srtTime(s.start)} --> ${srtTime(s.end)}\n${s.text}\n`,
      )
      .join("\n");
    await hostApi.file.writeText(picked.path, body);
    ElMessage.success(t("pages.videoTranscript.exported", { file: picked.path }));
  } catch (cause) {
    ElMessage.error(
      t("pages.videoTranscript.exportFailed", { detail: formatHostError(cause) }),
    );
  }
}

/** 导出纯文案 TXT。 */
async function onExportTxt(): Promise<void> {
  try {
    const base = inputPath.value.replace(/\.[^.]+$/, "");
    const picked = await hostApi.file.pickSave({
      title: t("pages.videoTranscript.pickTxtTitle"),
      fileName: `${base}.txt`,
    });
    if (picked.canceled || !picked.path) {
      ElMessage.info(t("pages.videoTranscript.saveCanceled"));
      return;
    }
    await hostApi.file.writeText(picked.path, plainText.value);
    ElMessage.success(t("pages.videoTranscript.exported", { file: picked.path }));
  } catch (cause) {
    ElMessage.error(
      t("pages.videoTranscript.exportFailed", { detail: formatHostError(cause) }),
    );
  }
}

const disposers: Array<() => void> = [];

onMounted(async () => {
  disposers.push(
    onHostEvent<VideoTranscriptProgressPayload>(
      HostMessageNames.VideoTranscriptProgress,
      onProgress,
    ),
  );
  disposers.push(
    onHostEvent<VideoTranscriptDonePayload>(
      HostMessageNames.VideoTranscriptDone,
      onDone,
    ),
  );

  if (!nativeBridgeAvailable) {
    ffmpegAvailable.value = false;
    probing.value = false;
    return;
  }

  try {
    const probe = await hostApi.videoTranscript.probe();
    ffmpegAvailable.value = probe.ffmpegAvailable;
    models.value = probe.models;
  } catch (cause) {
    ElMessage.error(formatHostError(cause));
  } finally {
    probing.value = false;
  }
});

onUnmounted(() => {
  for (const off of disposers) off();
  if (nativeBridgeAvailable) void hostApi.videoTranscript.reset();
});
</script>

<template>
  <div class="video-transcript">
    <el-alert
      v-if="!nativeBridgeAvailable"
      :title="t('pages.videoTranscript.hostUnavailable')"
      type="warning"
      show-icon
      :closable="false"
      class="banner"
    />
    <el-alert
      v-else-if="!ffmpegAvailable && !probing"
      :title="t('pages.videoTranscript.ffmpegMissing')"
      type="error"
      show-icon
      :closable="false"
      class="banner"
    />

    <el-card shadow="never" class="options">
      <div class="option-row">
        <el-button
          type="primary"
          plain
          :icon="VideoPlay"
          :disabled="!nativeBridgeAvailable || !ffmpegAvailable"
          @click="onPickFile"
        >
          {{ t("pages.videoTranscript.pickFile") }}
        </el-button>
        <span class="file-path" :title="inputPath">
          {{ inputPath || t("pages.videoTranscript.noFile") }}
        </span>
      </div>

      <div class="option-row">
        <span class="field-label">{{ t("pages.videoTranscript.modelLabel") }}</span>
        <el-select
          v-model="modelId"
          class="w-280"
          :disabled="running || probing"
        >
          <el-option
            v-for="item in modelOptions"
            :key="item.id"
            :label="item.label + item.suffix"
            :value="item.id"
          />
        </el-select>
        <el-button
          v-if="selectedModel && !selectedModel.available"
          type="warning"
          plain
          :icon="Download"
          :loading="downloading[modelId] !== undefined"
          @click="onDownloadModel"
        >
          {{ t("pages.videoTranscript.btnDownloadModel") }}
        </el-button>
        <el-button
          v-else-if="selectedModel"
          link
          type="danger"
          :icon="Delete"
          :disabled="running"
          @click="onDeleteModel"
        >
          {{ t("pages.videoTranscript.btnDeleteModel") }}
        </el-button>

        <span class="field-label">{{ t("pages.videoTranscript.languageLabel") }}</span>
        <el-select v-model="language" class="w-140" :disabled="running">
          <el-option :label="t('pages.videoTranscript.langZh')" value="zh" />
          <el-option :label="t('pages.videoTranscript.langEn')" value="en" />
          <el-option :label="t('pages.videoTranscript.langAuto')" value="auto" />
        </el-select>

        <el-button
          :type="running ? 'danger' : 'primary'"
          :disabled="!running && !canStart"
          @click="onStart"
        >
          {{ running ? t("pages.videoTranscript.cancel") : t("pages.videoTranscript.start") }}
        </el-button>
      </div>

      <div v-if="downloading[modelId] !== undefined" class="download-row">
        <el-progress
          :percentage="downloading[modelId] ?? 0"
          :stroke-width="8"
          class="download-bar"
        />
        <span class="field-hint">{{ t("pages.videoTranscript.downloadTip") }}</span>
      </div>
    </el-card>

    <el-card v-if="running" shadow="never" class="progress-card">
      <div class="progress-head">
        <span class="phase">{{ phaseText }}</span>
        <span v-if="phase === 'transcribe' && liveText" class="live-text">
          {{ t("pages.videoTranscript.liveSegmentLabel") }}：{{ liveText }}
        </span>
      </div>
      <el-progress
        :percentage="percent"
        :stroke-width="10"
        class="progress-bar"
      />
    </el-card>

    <el-card v-if="segments.length > 0" shadow="never" class="result">
      <div class="result-head">
        <span class="result-title">{{ t("pages.videoTranscript.resultTitle") }}</span>
        <span class="field-hint">
          {{
            t("pages.videoTranscript.segmentsCount", { count: segments.length })
          }}
          <template v-if="resultDuration > 0">
            ·
            {{
              t("pages.videoTranscript.durationLabel", {
                duration: formatTime(resultDuration),
              })
            }}
          </template>
        </span>
        <el-button
          :icon="CopyDocument"
          size="default"
          @click="onCopy"
        >
          {{ t("pages.videoTranscript.btnCopy") }}
        </el-button>
        <el-button @click="onExportSrt">SRT</el-button>
        <el-button @click="onExportTxt">TXT</el-button>
      </div>

      <el-table :data="segments" height="360" class="seg-table" size="default">
        <el-table-column
          label="#"
          width="56"
          align="center"
        >
          <template #default="{ $index }">{{ $index + 1 }}</template>
        </el-table-column>
        <el-table-column label="" width="130">
          <template #default="{ row }">
            {{ formatTime(row.start) }} → {{ formatTime(row.end) }}
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.videoTranscript.segText')">
          <template #default="{ row }">
            <el-input v-model="row.text" @change="rebuildPlainText" />
          </template>
        </el-table-column>
        <el-table-column width="88" align="center">
          <template #default="{ $index }">
            <el-button
              link
              type="danger"
              :icon="Delete"
              @click="onDeleteSegment($index)"
            >
              {{ t("pages.videoTranscript.segDelete") }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card v-if="segments.length > 0" shadow="never" class="plain-card">
      <div class="result-head">
        <span class="result-title">{{ t("pages.videoTranscript.plainTitle") }}</span>
        <el-button link @click="rebuildPlainText">
          {{ t("pages.videoTranscript.btnRegen") }}
        </el-button>
      </div>
      <el-input
        v-model="plainText"
        type="textarea"
        :rows="8"
        resize="vertical"
      />
    </el-card>

    <el-empty
      v-if="segments.length === 0 && !running"
      :description="t('pages.videoTranscript.resultEmpty')"
    />
  </div>
</template>

<style scoped lang="scss">
.video-transcript {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--ydl-space-3);
  min-height: 0;
  padding: var(--ydl-pad);

  .banner {
    flex: 0 0 auto;
  }

  .options {
    flex: 0 0 auto;
  }

  .option-row {
    display: flex;
    align-items: center;
    gap: var(--ydl-space-2);

    & + .option-row {
      margin-top: var(--ydl-space-2);
    }
  }

  .field-label {
    color: var(--el-text-color-secondary);
    font-size: var(--ydl-font-sm);
    white-space: nowrap;
  }

  .field-hint {
    color: var(--el-text-color-tertiary);
    font-size: var(--ydl-font-xs);
  }

  .file-path {
    overflow: hidden;
    color: var(--el-text-color-secondary);
    font-size: var(--ydl-font-sm);
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .w-280 {
    width: 280px;
  }

  .w-140 {
    width: 140px;
  }

  .download-row {
    display: flex;
    flex: 0 0 auto;
    gap: var(--ydl-space-3);
    align-items: center;
    margin-top: var(--ydl-space-2);

    .download-bar {
      flex: 0 1 420px;
    }
  }

  .progress-card {
    flex: 0 0 auto;

    .progress-head {
      display: flex;
      gap: var(--ydl-space-3);
      align-items: baseline;
      margin-bottom: var(--ydl-space-2);

      .phase {
        color: var(--el-text-color-primary);
        font-size: var(--ydl-font-sm);
        font-weight: 500;
      }

      .live-text {
        overflow: hidden;
        color: var(--el-text-color-secondary);
        font-size: var(--ydl-font-xs);
        text-overflow: ellipsis;
        white-space: nowrap;
      }
    }
  }

  .result,
  .plain-card {
    flex: 0 0 auto;

    .result-head {
      display: flex;
      gap: var(--ydl-space-2);
      align-items: center;
      margin-bottom: var(--ydl-space-2);

      .result-title {
        color: var(--el-text-color-primary);
        font-size: var(--ydl-font-md);
        font-weight: 500;
      }
    }

    .seg-table {
      width: 100%;
    }
  }
}
</style>
