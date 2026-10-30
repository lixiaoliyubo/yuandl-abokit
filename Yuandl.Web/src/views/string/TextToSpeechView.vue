<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import { hostApi } from "@/api/host";
import {
  HostMessageNames,
  type TtsStatePayload,
  type TtsVoicePayload,
} from "@/api/messages";
import { HostCallError, onHostEvent, formatHostError } from "@/api/bridge";
import { useLocalSpeech } from "@/composables/useLocalSpeech";
import { usePageLoading } from '@/composables/usePageLoading'
import { DocumentCopy, Download, FolderOpened, Select, VideoPause } from '@element-plus/icons-vue'
defineOptions({ name: "string-texttospeech" });

/**
 * 文本转语音（Edge TTS 在线合成）
 * ----------------------------------------------------------------------------
 * 分工：合成（WebSocket + SSML）、音频播放（NAudio）、批量编排全在宿主
 * `Services/Speech/TextToSpeechSession`（音频设备与长任务都是进程级能力）；
 * 前端只做 性别→语言→人物 三级联动 + 发命令 + 收 `tts.state` 推送。
 *
 * 行为要点：
 * - 以 locale='zh-CN' 初始化联动，首屏即有音色可选。
 * - 「播放」「停止」与「开始执行」「停止执行」按钮状态机由 `tts.state` 推送驱动。
 * - 「打开文件」对话框过滤器含 `|*.txt` 模式段。
 * - 🔴 在线握手失败时**显式报错**（根因是微软按 User-Agent 的浏览器大版本校验来源，
 *   宿主侧补发握手身份后可正常工作）；
 *   万一仍不可用，**试听**自动降级到本机语音（`useLocalSpeech`，Windows 系统语音，
 *   离线可发声），并弹提示说明；「下载 / 批量」不降级（本机语音无法产出文件）。
 */

/* ---- 数据 ---- */
const { t, locale } = useI18n();

/** 示例文本：英文态给英文样例（否则朗读的是另一种语言） */
const sampleText = computed(() =>
  locale.value === "en-US"
    ? t("pages.textToSpeech.sampleTextEn")
    : t("pages.textToSpeech.sampleText"),
);

const inputValue = ref(sampleText.value);
const gender = ref<"Female" | "Male">("Female");
const voiceLocale = ref("");
const shortName = ref("");
const volume = ref(80);
const rate = ref(0);
const savePath = ref("");
const batchDirPath = ref("");

const voices = ref<TtsVoicePayload[]>([]);
const state = ref<TtsStatePayload>({
  playing: false,
  batchRunning: false,
});

/** 批量进度文案：宿主只回 messageKey 后缀 + 参数，文案归前端词条。 */
const progressText = computed(() =>
  state.value.progressKey
    ? t(
        `pages.textToSpeech.batchProgress.${state.value.progressKey}`,
        state.value.progressParams ?? {},
      )
    : "",
);

/* ---- 本机语音兜底（仅「试听」；下载/批量不降级） ---- */
const localSpeech = useLocalSpeech();
const localSpeaking = ref(false);

/** 播放按钮的「是否正在出声」：在线合成与本机兜底共用一个状态（用户不必知道走的是哪条路）。 */
const playing = computed(() => state.value.playing || localSpeaking.value);

/* ---- 三级联动（旧 Gender/Locale setter 的等价物） ---- */
/** 音色所在地的括号：中文用全角，英文用半角 */
const countryParen = computed(() => (locale.value === "en-US" ? " (" : "（"));
const countryParenEnd = computed(() => (locale.value === "en-US" ? ")" : "）"));

const localeOptions = computed(() => {
  const seen = new Set<string>();
  return voices.value
    .filter((v) => v.gender === gender.value)
    .filter((v) => {
      if (seen.has(v.locale)) return false;
      seen.add(v.locale);
      return true;
    })
    .map((v) => ({
      value: v.locale,
      text: `${v.country}${countryParen.value}${v.locale}${countryParenEnd.value}`,
    }));
});

const voiceOptions = computed(() => {
  const seen = new Set<string>();
  return voices.value
    .filter((v) => v.gender === gender.value && v.locale === voiceLocale.value)
    .filter((v) => {
      if (seen.has(v.shortName)) return false;
      seen.add(v.shortName);
      return true;
    })
    .map((v) => ({ value: v.shortName, text: v.shortName }));
});

/** 响应性别改变事件。 */
function onGenderChange(): void {
  // 旧 Gender setter：Locales.Clear() 并重建（不重置 locale/voice，交给用户重选）
  if (!localeOptions.value.some((o) => o.value === voiceLocale.value)) {
    voiceLocale.value = "";
    shortName.value = "";
  }
}

/** 响应语言改变事件。 */
function onLocaleChange(): void {
  // 旧 Locale setter：重建 VoiceComboBox 并自动选中第一项
  voiceOptions.value; // 触发重算
  shortName.value = voiceOptions.value[0]?.value ?? "";
}

/* ---- 文件对话框过滤器（`|` 由页面拼，词条里不存竖线） ---- */
const openFileFilter = computed(() =>
  [
    t("pages.textToSpeech.pickFilterText"),
    t("pages.textToSpeech.pickFilterTextPattern"),
    t("pages.textToSpeech.pickFilterAll"),
    t("pages.textToSpeech.pickFilterAllPattern"),
  ].join("|"),
);

const saveAudioFilter = computed(() =>
  [
    t("pages.textToSpeech.pickFilterAudioAll"),
    t("pages.textToSpeech.pickFilterAudioAllPattern"),
    t("pages.textToSpeech.pickFilterMp3"),
    t("pages.textToSpeech.pickFilterMp3Pattern"),
    t("pages.textToSpeech.pickFilterWav"),
    t("pages.textToSpeech.pickFilterWavPattern"),
    t("pages.textToSpeech.pickFilterFlac"),
    t("pages.textToSpeech.pickFilterFlacPattern"),
    t("pages.textToSpeech.pickFilterAac"),
    t("pages.textToSpeech.pickFilterAacPattern"),
    t("pages.textToSpeech.pickFilterOgg"),
    t("pages.textToSpeech.pickFilterOggPattern"),
  ].join("|"),
);

/** 🔴 标签列宽随语言变（英文标签更长） */
const labelWidth = computed(() => (locale.value === "en-US" ? "96px" : "70px"));

/* ---- 命令 ---- */
async function onPlay(): Promise<void> {
  if (playing.value) {
    // 在线与兜底共用同一个「停止」入口；用户按停止时两条路都打断（各自幂等）
    localSpeech.stop();
    localSpeaking.value = false;
    if (state.value.playing) state.value = await hostApi.tts.stop();
    return;
  }
  if (!voiceLocale.value || !shortName.value) {
    // 旧提示逐字
    ElMessage.warning(t("pages.textToSpeech.selectVoiceFirst"));
    return;
  }
  try {
    state.value = await hostApi.tts.play({
      text: inputValue.value,
      shortName: shortName.value,
      rate: rate.value,
      volume: volume.value,
      savePath: savePath.value.trim() || undefined,
    });
  } catch (err) {
    // 在线合成不可用 → 本机语音兜底；兜底也接不下就原样报错（不再「点了没反应」）
    if (!(await tryLocalFallback(err))) ElMessage.error(describeError(err));
  }
}

/**
 * 在线合成不可用时的本机语音兜底 —— **只接管「试听」**。
 * 下载与批量必须产出音频文件，而本机语音拿不到字节流，故那两条路照旧报错。
 * @returns 是否已接管本次朗读（true 时调用方不再重复报错）
 */
async function tryLocalFallback(err: unknown): Promise<boolean> {
  // 只有「服务不可用」这一类才降级；参数非法、磁盘写失败等应让用户看到真实原因
  if (!(err instanceof HostCallError) || err.code !== "TtsSynthesisUnavailable")
    return false;
  if (!localSpeech.supported) return false;

  // 桥接回传的 gender 是宽松 string，这里收窄成联合类型（取不到就当未指定，交由 pickVoice 择优）
  const raw = voices.value.find((v) => v.shortName === shortName.value)?.gender;
  const gender = raw === "Female" || raw === "Male" ? raw : undefined;
  const voice = await localSpeech.pickVoice(voiceLocale.value, gender);
  if (!voice) return false;

  ElMessage.warning(
    t("pages.textToSpeech.localFallbackWarn", { voice: voice.name }),
  );
  localSpeaking.value = true;
  try {
    const result = await localSpeech.speak(
      inputValue.value,
      {
        locale: voiceLocale.value,
        gender,
        rate: rate.value,
        volume: volume.value,
      },
      voice,
    );
    if (result === "error")
      ElMessage.error(t("pages.textToSpeech.localSpeakFailed"));
  } finally {
    localSpeaking.value = false;
  }
  return true;
}

/** 响应批量事件。 */
async function onBatch(): Promise<void> {
  if (state.value.batchRunning) {
    state.value = await hostApi.tts.batchStop();
    return;
  }
  if (!voiceLocale.value || !shortName.value) {
    ElMessage.warning(t("pages.textToSpeech.selectVoiceFirst"));
    return;
  }
  if (!batchDirPath.value.trim()) {
    ElMessage.warning(t("pages.textToSpeech.selectBatchDir"));
    return;
  }
  try {
    state.value = await hostApi.tts.batchStart({
      dir: batchDirPath.value.trim(),
      shortName: shortName.value,
      rate: rate.value,
      volume: volume.value,
    });
  } catch (err) {
    ElMessage.error(describeError(err));
  }
}

/** 响应粘贴事件。 */
async function onPaste(): Promise<void> {
  try {
    const r = await hostApi.native.readClipboardText();
    if (r.text) inputValue.value = r.text;
  } catch (err) {
    ElMessage.error(describeError(err));
  }
}

/** 响应打开文件事件。 */
async function onOpenFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.textToSpeech.openFileTitle"),
      filter: openFileFilter.value,
    });
    if (picked.canceled || picked.paths.length === 0) return;
    const content = await hostApi.file.readText(picked.paths[0]);
    inputValue.value = content.text;
  } catch (err) {
    ElMessage.error(
      t("pages.textToSpeech.readFileError", { msg: describeError(err) }),
    );
  }
}

/** 响应下载事件。 */
async function onDownload(): Promise<void> {
  try {
    const picked = await hostApi.file.pickSave({
      title: t("pages.textToSpeech.saveAudioTitle"),
      filter: saveAudioFilter.value,
    });
    if (picked.canceled || !picked.path) return;
    await hostApi.tts.downloadAudio(picked.path);
    ElMessage.success(t("pages.textToSpeech.saved"));
  } catch (err) {
    ElMessage.warning(describeError(err));
  }
}

/** 响应选择目录事件。 */
async function onSelectDir(which: "save" | "batch"): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title:
        which === "save"
          ? t("pages.textToSpeech.pickSaveDirTitle")
          : t("pages.textToSpeech.pickBatchDirTitle"),
    });
    if (picked.canceled || !picked.path) return;
    if (which === "save") savePath.value = picked.path;
    else batchDirPath.value = picked.path;
  } catch (err) {
    ElMessage.error(describeError(err));
  }
}

/** 描述错误。 */
function describeError(err: unknown): string {
  return formatHostError(err);
}

/* ---- 生命周期 ---- */
const disposers: Array<() => void> = [];

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    disposers.push(
      onHostEvent<TtsStatePayload>(
        HostMessageNames.TtsState,
        (s) => (state.value = s),
      ),
    );
    try {
      voices.value = await hostApi.tts.getVoices();
      voiceLocale.value = "zh-CN";
      onLocaleChange();
    } catch (err) {
      ElMessage.error(describeError(err));
    }
  } finally {
    markLoaded()
  }
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();
  // 离开页面时打断本机兜底朗读，避免声音跟着用户跑到别的页
  localSpeech.stop();
});
</script>

<template>
  <div v-loading="pageLoading" class="tts-page">
    <div class="tts-columns" :style="{ '--tts-label-w': labelWidth }">
      <!-- 左栏：基本设置 + 批量操作 -->
      <div class="tts-left">
        <el-card shadow="never" class="tts-card">
          <template #header>{{
            t("pages.textToSpeech.basicSettings")
          }}</template>
          <div class="form-row">
            <span class="form-label">{{ t("pages.textToSpeech.gender") }}</span>
            <el-radio-group v-model="gender" @change="onGenderChange">
              <el-radio-button value="Female">{{
                t("pages.textToSpeech.female")
              }}</el-radio-button>
              <el-radio-button value="Male">{{
                t("pages.textToSpeech.male")
              }}</el-radio-button>
            </el-radio-group>
          </div>
          <div class="form-row">
            <span class="form-label">{{
              t("pages.textToSpeech.language")
            }}</span>
            <el-select
              v-model="voiceLocale"
              filterable
              :placeholder="t('pages.textToSpeech.voiceTypePlaceholder')"
              class="form-control"
              @change="onLocaleChange"
            >
              <el-option
                v-for="o in localeOptions"
                :key="o.value"
                :value="o.value"
                :label="o.text"
              />
            </el-select>
          </div>
          <div class="form-row">
            <span class="form-label">{{
              t("pages.textToSpeech.character")
            }}</span>
            <el-select
              v-model="shortName"
              filterable
              :placeholder="t('pages.textToSpeech.voiceTypePlaceholder')"
              class="form-control"
            >
              <el-option
                v-for="o in voiceOptions"
                :key="o.value"
                :value="o.value"
                :label="o.text"
              />
            </el-select>
          </div>
          <div class="form-row">
            <span class="form-label">{{ t("pages.textToSpeech.volume") }}</span>
            <el-slider
              v-model="volume"
              :min="1"
              :max="100"
              class="form-slider"
            />
            <span class="slider-value">{{ volume }}</span>
          </div>
          <div class="form-row">
            <span class="form-label">{{ t("pages.textToSpeech.speed") }}</span>
            <el-slider
              v-model="rate"
              :min="-50"
              :max="50"
              class="form-slider"
            />
            <span class="slider-value">{{ rate }}</span>
          </div>
          <div class="form-row form-row-top">
            <span class="form-label">{{
              t("pages.textToSpeech.saveLocation")
            }}</span>
            <div class="path-row">
              <el-input
                v-model="savePath"
                clearable
                :placeholder="t('pages.textToSpeech.saveLocationPlaceholder')"
              />
              <el-button :icon="Select" @click="onSelectDir('save')">{{
                t("pages.textToSpeech.select")
              }}</el-button>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="tts-card">
          <template #header>{{ t("pages.textToSpeech.batch") }}</template>
          <div class="form-row form-row-top">
            <span class="form-label">{{ t("pages.textToSpeech.folder") }}</span>
            <div class="path-row">
              <el-input v-model="batchDirPath" clearable />
              <el-button type="warning" plain :icon="Select" @click="onSelectDir('batch')">{{
                t("pages.textToSpeech.select")
              }}</el-button>
            </div>
          </div>
          <el-button
            class="batch-run"
            :type="state.batchRunning ? 'danger' : 'primary'"
            :icon="VideoPause"
            @click="onBatch"
          >
            {{
              state.batchRunning
                ? t("pages.textToSpeech.stopRun")
                : t("pages.textToSpeech.startRun")
            }}
          </el-button>
          <div class="form-row">
            <span class="form-label">{{
              t("pages.textToSpeech.progress")
            }}</span>
            <span class="progress-text">{{ progressText }}</span>
          </div>
          <div class="batch-tip">
            {{ t("pages.textToSpeech.batchTip") }}
          </div>
        </el-card>
      </div>

      <!-- 右栏：输入 -->
      <el-card shadow="never" class="tts-right">
        <div class="input-header">
          <span class="input-title">{{ t("pages.textToSpeech.input") }}</span>
          <span class="input-actions">
            <el-button :type="playing ? 'danger' : 'primary'" :icon="VideoPause" @click="onPlay">
              {{
                playing
                  ? t("pages.textToSpeech.stop")
                  : t("pages.textToSpeech.play")
              }}
            </el-button>
            <el-button :icon="DocumentCopy" @click="onPaste">{{
              t("pages.textToSpeech.paste")
            }}</el-button>
            <el-button :icon="FolderOpened" @click="onOpenFile">{{
              t("pages.textToSpeech.openFile")
            }}</el-button>
            <el-button :icon="Download" @click="onDownload">{{
              t("pages.textToSpeech.download")
            }}</el-button>
          </span>
        </div>
        <el-input
          v-model="inputValue"
          type="textarea"
          :rows="20"
          class="tts-input"
          :placeholder="t('pages.textToSpeech.inputPlaceholder')"
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.tts-page {
  height: 100%;
}

.tts-columns {
  display: flex;
  gap: 12px;
  align-items: flex-start;
  height: 100%;
}

.tts-left {
  display: flex;
  flex-direction: column;
  gap: 12px;
  flex-shrink: 0;
  width: 360px;
}

.tts-right {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.form-row {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 12px;

  &.form-row-top {
    align-items: flex-start;
  }
}

.form-label {
  flex-shrink: 0;
  width: var(--tts-label-w, 70px);
  text-align: right;
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.form-control {
  flex: 1;
  min-width: 0;
}

.form-slider {
  flex: 1;
}

.slider-value {
  flex-shrink: 0;
  width: 34px;
  text-align: center;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.path-row {
  display: flex;
  flex: 1;
  gap: 8px;
  min-width: 0;
}

.batch-run {
  width: 100%;
  margin-bottom: 12px;
}

.progress-text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.batch-tip {
  color: var(--el-color-warning);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}

.input-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 10px;
}

.input-title {
  font-size: var(--yd-font-base);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.tts-input {
  :deep(textarea) {
    font-family: inherit;
    line-height: 1.7;
  }
}
</style>

