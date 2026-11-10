<!--
  工具：字幕转语音（菜单：多媒体）/ 路由 /mediaing/subtitle-tts
  前后端链路：本页 → hostApi.subtitleTts.start → invokeDomain → NativeBridge.SubtitleTts.cs
  → Yuandl.Services/SubtitleTts（SrtParser + EdgeTTSService + ffmpeg 拼接编码）；
  进度/终态经 subtitletts.progress / subtitletts.done 回推。
-->
<template>
  <div v-loading="pageLoading" class="subtts">
    <section class="toolbar">
      <div class="tool-row">
        <span class="tool-label">{{ t("pages.subtitleTts.labelOutput") }}</span>
        <el-input
          v-model="outputFolder"
          readonly
          class="path-input"
          :placeholder="t('pages.subtitleTts.btnPickOutputTitle')"
        />
        <el-button :icon="FolderOpened" @click="onPickOutput">
          {{ t("pages.subtitleTts.btnChangeOutput") }}
        </el-button>

        <div class="tool-actions">
          <el-button
            type="primary"
            :icon="VideoPlay"
            :disabled="!canStart || running"
            @click="onStart"
          >
            {{ t("pages.subtitleTts.btnStart") }}
          </el-button>
          <el-button
            type="danger"
            :icon="VideoPause"
            :disabled="!running"
            @click="onStop"
          >
            {{ t("pages.subtitleTts.btnStop") }}
          </el-button>
        </div>
      </div>
    </section>

    <div class="workbench">
      <section class="panel-form">
        <div class="panel-head">
          <span class="panel-title">{{ t("pages.subtitleTts.sectionSource") }}</span>
        </div>
        <div class="panel-body">
          <div class="source-row">
            <el-input
              v-model="srtPath"
              readonly
              :placeholder="t('pages.subtitleTts.srtPlaceholder')"
            />
            <el-button @click="onPickSrt">
              {{ t("pages.subtitleTts.btnPickSrt") }}
            </el-button>
          </div>
          <p v-if="srtCueCount > 0" class="srt-info">
            {{
              t("pages.subtitleTts.srtInfo", {
                count: srtCueCount,
                duration: formatDuration(srtLastEnd),
              })
            }}
          </p>

          <div class="section-title">{{ t("pages.subtitleTts.sectionVoice") }}</div>
          <div class="field-grid">
            <label class="field">
              <span class="field-label">{{ t("pages.subtitleTts.labelVoice") }}</span>
              <el-select
                v-model="locale"
                filterable
                :loading="voicesLoading"
                :placeholder="t('pages.subtitleTts.loadingVoices')"
                @change="onLocaleChange"
              >
                <el-option
                  v-for="item in localeOptions"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
            </label>
            <label class="field">
              <span class="field-label">&nbsp;</span>
              <el-select v-model="shortName" filterable>
                <el-option
                  v-for="item in voiceOptions"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
            </label>
            <label class="field">
              <span class="field-label">{{ t("pages.subtitleTts.labelRate") }}</span>
              <el-input-number
                v-model="rate"
                :min="-50"
                :max="100"
                :step="5"
                controls-position="right"
              />
            </label>
            <label class="field">
              <span class="field-label">{{ t("pages.subtitleTts.labelVolume") }}</span>
              <el-input-number
                v-model="volume"
                :min="1"
                :max="100"
                :step="5"
                controls-position="right"
              />
            </label>
          </div>

          <div class="section-title">{{ t("pages.subtitleTts.sectionFit") }}</div>
          <div class="field-grid">
            <label class="field">
              <span class="field-label">{{ t("pages.subtitleTts.labelMaxSpeed") }}</span>
              <el-input-number
                v-model="maxSpeed"
                :min="1"
                :max="2"
                :step="0.05"
                :precision="2"
                controls-position="right"
              />
              <span class="field-hint">{{ t("pages.subtitleTts.maxSpeedHint") }}</span>
            </label>
          </div>

          <div class="section-title">{{ t("pages.subtitleTts.sectionOutput") }}</div>
          <div class="field-grid">
            <label class="field">
              <span class="field-label">{{ t("pages.subtitleTts.labelFormat") }}</span>
              <el-select v-model="format">
                <el-option value="mp3" label="MP3" />
                <el-option value="m4a" label="M4A" />
                <el-option value="wav" label="WAV" />
              </el-select>
            </label>
          </div>

          <p class="pipeline-hint">{{ t("pages.subtitleTts.pipelineHint") }}</p>
        </div>
      </section>

      <section class="panel-progress">
        <div class="panel-head">
          <span class="panel-title">{{ t("pages.subtitleTts.title") }}</span>
          <el-tag
            v-if="statusTag.visible"
            :type="statusTag.type"
            size="small"
            disable-transitions
          >
            {{ statusTag.label }}
          </el-tag>
        </div>
        <div class="panel-body">
          <el-empty
            v-if="!result && !running && progressLines.length === 0"
            :description="t('pages.subtitleTts.emptySrt')"
            :image-size="80"
          />
          <template v-else>
            <div v-if="running" class="live-block">
              <el-progress
                :percentage="Math.min(100, Math.round(progressPercent))"
                :stroke-width="10"
              />
              <p class="phase-text">{{ phaseText }}</p>
            </div>

            <el-alert
              v-if="result?.status === 'Completed'"
              type="success"
              :closable="false"
              show-icon
              :title="
                t('pages.subtitleTts.doneSummary', {
                  cues: result.cueCount,
                  adjusted: result.speedAdjusted,
                  seconds: formatDuration(result.audioSeconds),
                })
              "
            />
            <el-alert
              v-else-if="result?.status === 'Failed'"
              type="error"
              :closable="false"
              show-icon
              :title="result.error || t('pages.subtitleTts.errors.parseFailed', { detail: '' })"
            />

            <div v-if="result?.status === 'Completed'" class="result-actions">
              <el-button type="primary" :icon="Headset" @click="onPlayResult">
                {{ t("pages.subtitleTts.actionOpen") }}
              </el-button>
              <el-button :icon="FolderOpened" @click="onLocateResult">
                {{ t("pages.subtitleTts.actionLocate") }}
              </el-button>
            </div>

            <div v-if="progressLines.length > 0" class="log-box">
              <p v-for="(line, index) in progressLines" :key="index" class="log-line">
                {{ line }}
              </p>
            </div>
          </template>
        </div>
      </section>
    </div>
  </div>
</template>

<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import {
  FolderOpened,
  Headset,
  VideoPause,
  VideoPlay,
} from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { HostMessageNames } from "@/api/messages";
import { formatHostError, HostCallError, onHostEvent } from "@/api/bridge";
import type {
  SubtitleTtsDonePayload,
  SubtitleTtsProgressPayload,
  TtsVoicePayload,
} from "@/api/messages";
import type { SubtitleTtsStartInput } from "@/types/host";
import { usePageLoading } from "@/composables/usePageLoading";

const { t } = useI18n();
const nativeBridgeAvailable = isDomainAvailable("native");
const { pageLoading, markLoaded } = usePageLoading();

/** 表单：来源 */
const srtPath = ref("");
const srtCueCount = ref(0);
const srtLastEnd = ref(0);

/** 表单：音色 */
const voices = ref<TtsVoicePayload[]>([]);
const voicesLoading = ref(false);
const locale = ref("zh-CN");
const shortName = ref("zh-CN-XiaoxiaoNeural");

/** 表单：合成参数 */
const rate = ref(0);
const volume = ref(100);

/** 表单：超长句变速上限 */
const maxSpeed = ref(1.35);

/** 表单：输出 */
const outputFolder = ref("");
const format = ref<"mp3" | "m4a" | "wav">("mp3");

/** 运行态 */
const running = ref(false);
const progressPercent = ref(0);
const phaseText = ref("");
const progressLines = ref<string[]>([]);
const result = ref<SubtitleTtsDonePayload | null>(null);

/** 是否满足开始条件（桥接可用 + 已选 SRT + 已选音色 + 有输出目录） */
const canStart = computed(
  () =>
    nativeBridgeAvailable &&
    srtPath.value.length > 0 &&
    shortName.value.length > 0 &&
    outputFolder.value.length > 0 &&
    srtCueCount.value > 0,
);

/** 结果卡右上角的状态标签 */
const statusTag = computed<{ visible: boolean; type: "info" | "success" | "danger" | "warning"; label: string }>(() => {
  if (running.value) {
    return { visible: true, type: "warning", label: t("pages.subtitleTts.btnStart") };
  }
  if (!result.value) {
    return { visible: false, type: "info", label: "" };
  }
  if (result.value.status === "Completed") {
    return { visible: true, type: "success", label: t("pages.subtitleTts.actionOpen") };
  }
  if (result.value.status === "Canceled") {
    return { visible: true, type: "info", label: t("pages.subtitleTts.btnStop") };
  }
  return { visible: true, type: "danger", label: "Failed" };
});

/**
 * 语言选项（去重排序，中文排前面）。
 */
const localeOptions = computed(() => {
  const seen = new Map<string, string>();
  for (const voice of voices.value) {
    if (!seen.has(voice.locale)) {
      seen.set(voice.locale, voice.locale);
    }
  }
  const all = [...seen.keys()].sort((a, b) => {
    const zhFirst = (code: string): number =>
      code.startsWith("zh") ? 0 : code.startsWith("en") ? 1 : 2;
    return zhFirst(a) - zhFirst(b) || a.localeCompare(b);
  });
  return all.map((value) => ({ value, label: value }));
});

/**
 * 当前语言下的音色选项（性别 + 短名）。
 */
const voiceOptions = computed(() =>
  voices.value
    .filter((voice) => voice.locale === locale.value)
    .map((voice) => ({
      value: voice.shortName,
      label: `${voice.gender === "Female" ? "♀" : "♂"} ${voice.shortName}`,
    })),
);

/**
 * 把秒数格式成 mm:ss / h:mm:ss。
 *
 * @param seconds 秒数
 * @returns 可读时长
 */
function formatDuration(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const mm = String(m).padStart(2, "0");
  const ss = String(s).padStart(2, "0");
  return h > 0 ? `${h}:${mm}:${ss}` : `${mm}:${ss}`;
}

/**
 * 轻量统计 SRT 的句数与时间轴长度（只数时间轴行，不解析全文）。
 *
 * @param path SRT 路径
 */
function summarizeSrt(path: string): void {
  srtCueCount.value = 0;
  srtLastEnd.value = 0;
  void hostApi.file
    .readText(path)
    .then((file) => {
      const content = file.text;
      const lines = content.split(/\r?\n/);
      for (const line of lines) {
        const match = /-->/.exec(line);
        if (!match) continue;
        srtCueCount.value++;
        const end = line.split("-->")[1]?.trim() ?? "";
        const parts = end.replace(",", ".").split(":");
        if (parts.length >= 2) {
          const seconds =
            parts.length === 3
              ? Number(parts[0]) * 3600 + Number(parts[1]) * 60 + Number(parts[2])
              : Number(parts[0]) * 60 + Number(parts[1]);
          if (Number.isFinite(seconds)) {
            srtLastEnd.value = Math.max(srtLastEnd.value, seconds);
          }
        }
      }
    })
    .catch(() => undefined);
}

/**
 * 把异常转成可读文案。
 *
 * @param cause 任意异常
 * @returns 错误文案
 */
function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message;
  return formatHostError(cause);
}

/**
 * 选择 SRT 字幕文件。
 */
async function onPickSrt(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.subtitleTts.btnPickSrt"),
      filter: "SRT 字幕 (*.srt)|*.srt|所有文件 (*.*)|*.*",
    });
    if (picked.canceled || picked.paths.length === 0) return;
    srtPath.value = picked.paths[0];
    summarizeSrt(picked.paths[0]);
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 选择输出目录（取消时静默返回）。
 */
async function onPickOutput(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title: t("pages.subtitleTts.btnPickOutputTitle"),
    });
    if (picked.canceled || !picked.path) return;
    outputFolder.value = picked.path;
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 语言切换后把音色重置到该语言第一项。
 */
function onLocaleChange(): void {
  shortName.value = voiceOptions.value[0]?.value ?? "";
}

/**
 * 启动转换。
 */
async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.htmlVideo.msgBridgeUnavailable"));
    return;
  }

  const input: SubtitleTtsStartInput = {
    srtPath: srtPath.value,
    shortName: shortName.value,
    rate: rate.value,
    volume: volume.value,
    maxSpeed: maxSpeed.value,
    format: format.value,
    outputFolder: outputFolder.value,
  };

  running.value = true;
  result.value = null;
  progressPercent.value = 0;
  phaseText.value = "";
  progressLines.value = [];
  try {
    await hostApi.subtitleTts.start(input);
  } catch (cause) {
    running.value = false;
    ElMessage.error(describeError(cause));
  }
}

/**
 * 停止当前转换（幂等）。
 */
async function onStop(): Promise<void> {
  try {
    await hostApi.subtitleTts.cancel();
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 播放成品音频（交给系统默认播放器）。
 */
async function onPlayResult(): Promise<void> {
  if (!result.value?.outputPath) return;
  try {
    await hostApi.native.openPath(result.value.outputPath);
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 在资源管理器中定位成品。
 */
async function onLocateResult(): Promise<void> {
  if (!result.value?.outputPath) return;
  try {
    await hostApi.native.revealInExplorer(result.value.outputPath);
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/** 取消订阅函数集合（卸载时统一释放） */
const disposers: (() => void)[] = [];

onMounted(async () => {
  try {
    if (!nativeBridgeAvailable) return;

    disposers.push(
      onHostEvent<SubtitleTtsProgressPayload>(
        HostMessageNames.SubtitleTtsProgress,
        (payload) => {
          progressPercent.value = payload.progress;
          if (payload.phase === "synth") {
            phaseText.value = t("pages.subtitleTts.phaseSynth", {
              current: payload.currentIndex,
              total: payload.total,
            });
          } else if (payload.phase === "fit") {
            phaseText.value = t("pages.subtitleTts.phaseFit", {
              current: payload.currentIndex,
              total: payload.total,
            });
          } else {
            phaseText.value = t("pages.subtitleTts.phaseEncode");
          }
          if (payload.detail) {
            progressLines.value.push(payload.detail);
          }
        },
      ),
    );

    disposers.push(
      onHostEvent<SubtitleTtsDonePayload>(
        HostMessageNames.SubtitleTtsDone,
        (payload) => {
          result.value = payload;
          running.value = false;
          progressPercent.value = payload.status === "Completed" ? 100 : progressPercent.value;
        },
      ),
    );

    // 加载音色清单（复用 tts 域的内嵌 322 条清单）
    voicesLoading.value = true;
    try {
      voices.value = await hostApi.tts.getVoices();
      if (!voices.value.some((voice) => voice.shortName === shortName.value)) {
        shortName.value = voiceOptions.value[0]?.value ?? "";
      }
    } catch {
      // 音色加载失败不阻塞页面（开始按钮会因 shortName 为空而禁用）
    } finally {
      voicesLoading.value = false;
    }
  } finally {
    markLoaded();
  }
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();
  disposers.length = 0;
  void hostApi.subtitleTts.cancel().catch(() => undefined);
});
</script>

<style scoped lang="scss">
.subtts {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-gap);
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex: 0 0 auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: var(--ydl-pad);
  border: 1px solid var(--ydl-surface-border);
  border-radius: 8px;
  background: var(--ydl-surface);
}

.tool-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.tool-label {
  flex: 0 0 auto;
  color: var(--el-text-color-regular);
  font-size: var(--ydl-font-xs);
}

.path-input {
  flex: 1 1 220px;
  min-width: 160px;
}

.tool-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.workbench {
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr);
  gap: var(--ydl-gap);
  flex: 1 1 auto;
  min-height: 0;
}

.panel-form,
.panel-progress {
  display: flex;
  flex-direction: column;
  min-height: 0;
  border: 1px solid var(--ydl-surface-border);
  border-radius: 8px;
  background: var(--ydl-surface);
  overflow: hidden;
}

.panel-head {
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 12px;
  border-bottom: 1px solid var(--ydl-surface-border);
}

.panel-title {
  font-size: var(--ydl-font-md);
  font-weight: 500;
  color: var(--el-text-color-primary);
}

.panel-body {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 12px;
}

.source-row {
  display: flex;
  gap: 6px;
}

.srt-info {
  margin: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.section-title {
  margin-top: 2px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.field-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.field-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.field-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-placeholder);
}

.pipeline-hint {
  margin: 0;
  font-size: var(--ydl-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-placeholder);
}

.live-block {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.phase-text {
  margin: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.result-actions {
  display: flex;
  gap: 8px;
}

.log-box {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  padding: 8px 10px;
  border-radius: 6px;
  background: var(--el-fill-color-light);
}

.log-line {
  margin: 0;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-regular);
  word-break: break-all;
}
</style>
