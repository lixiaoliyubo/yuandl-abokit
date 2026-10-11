<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi } from '@/api/host'
import { HostMessageNames, type TtsStatePayload, type TtsVoicePayload } from '@/api/messages'
import { HostCallError, onHostEvent } from '@/api/bridge'
import { useLocalSpeech } from '@/composables/useLocalSpeech'

/**
 * 文本转语音（Edge TTS 在线合成）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/String/TextToSpeechPage`（XAML 103 行 + cs 24 行 + VM 420 行）。
 *
 * 分工：合成（WebSocket + SSML）、音频播放（NAudio）、批量编排全在宿主
 * `Services/Speech/TextToSpeechSession`（音频设备与长任务都是进程级能力）；
 * 前端只做 性别→语言→人物 三级联动 + 发命令 + 收 `tts.state` 推送。
 *
 * 与旧实现的差异（已登记 README）：
 * - 修掉旧"构造顺序缺陷"（首次填充时 Locale 还是 null → 音色列表为空）：
 *   前端直接以 locale='zh-CN' 初始化联动，首屏即有音色可选。
 * - 「播放」「停止」与「开始执行」「停止执行」按钮状态机由 `tts.state` 推送驱动
 *   （旧版用 Button.Tag + 任务内递归复位）。
 * - 「打开文件」对话框补上旧版缺失的 `|*.txt` 模式段（旧版只有"文本文件 (*.txt)"描述）。
 * - 🔴 修掉旧版「点播放没声音就停了」：旧实现在线握手失败时**静默返回**（异常只进日志），
 *   前端只看到「播放中」瞬间复位。现分两层处理 ——
 *   ① 宿主侧补发握手身份并让失败显式抛出（根因是微软改为按 User-Agent 的浏览器大版本
 *      校验来源，旧实现不带 UA 必被 403，详见 README §6.57）；
 *   ② 万一仍不可用，**试听**自动降级到本机语音（`useLocalSpeech`，Windows 系统语音，
 *      离线可发声），并弹提示说明；「下载 / 批量」不降级（本机语音无法产出文件）。
 */

/* ---- 数据（旧 VM 的对应物） ---- */
const DEFAULT_TEXT =
  '在一片宁静的森林里，住着一只毛茸茸的小白兔，它浑身雪白，就像冬日里最纯净的雪花，两只长长的耳朵总是竖着，红宝石般的眼睛闪烁着好奇与灵动的光芒。每天，小白兔都会在森林里玩耍，它最爱去森林深处的那片草地，那里有五颜六色的花朵，像一个个小太阳，散发着迷人的香气，吸引着蝴蝶和蜜蜂在花丛中翩翩起舞。小白兔会在草地上欢快地奔跑，和小动物们一起分享快乐。有一天，森林里突然传来一阵可怕的消息：一场凶猛的暴风雨即将来临。小动物们都陷入了恐慌，它们纷纷躲进自己的小窝里，不敢出门。小白兔却没有躲起来，它想起森林边缘住着一位行动不便的兔奶奶。兔奶奶年纪大了，家里的储备可能不够应对这场暴风雨。小白兔决定去帮助兔奶奶。它 topping呼呼作响的大风，艰难地向兔奶奶家走去。豆大的雨点 噼里啪啦 地砸下来，打在小白兔身上，疼得它直哆嗦。但小白兔没有退缩，它努力睁大眼睛，在雨中辨认着道路。终于，小白兔来到了兔奶奶家。它帮兔奶奶把窗户关好，用木板挡住门口，防止雨水灌进去。然后，小白兔又拿出自己带来的食物，和兔奶奶一起分享。暴风雨过去了，阳光重新洒在森林里。小动物们都走出家门，看到小白兔帮助了兔奶奶，大家都对它竖起了大拇指。从那以后，小白兔成了森林里的小英雄，它的勇敢和善良被大家铭记，也激励着森林里的每一个小动物，在别人需要帮助的时候，勇敢地伸出援手。'

const inputValue = ref(DEFAULT_TEXT)
const gender = ref<'Female' | 'Male'>('Female')
const locale = ref('')
const shortName = ref('')
const volume = ref(80)
const rate = ref(0)
const savePath = ref('')
const batchDirPath = ref('')

const voices = ref<TtsVoicePayload[]>([])
const state = ref<TtsStatePayload>({ playing: false, batchRunning: false, progress: '' })

/* ---- 本机语音兜底（仅「试听」；下载/批量不降级） ---- */
const localSpeech = useLocalSpeech()
const localSpeaking = ref(false)

/** 播放按钮的「是否正在出声」：在线合成与本机兜底共用一个状态（用户不必知道走的是哪条路）。 */
const playing = computed(() => state.value.playing || localSpeaking.value)

/* ---- 三级联动（旧 Gender/Locale setter 的等价物） ---- */
const localeOptions = computed(() => {
  const seen = new Set<string>()
  return voices.value
    .filter((v) => v.gender === gender.value)
    .filter((v) => {
      if (seen.has(v.locale)) return false
      seen.add(v.locale)
      return true
    })
    .map((v) => ({ value: v.locale, text: `${v.country}（${v.locale}）` }))
})

const voiceOptions = computed(() => {
  const seen = new Set<string>()
  return voices.value
    .filter((v) => v.gender === gender.value && v.locale === locale.value)
    .filter((v) => {
      if (seen.has(v.shortName)) return false
      seen.add(v.shortName)
      return true
    })
    .map((v) => ({ value: v.shortName, text: v.shortName }))
})

function onGenderChange(): void {
  // 旧 Gender setter：Locales.Clear() 并重建（不重置 locale/voice，交给用户重选）
  if (!localeOptions.value.some((o) => o.value === locale.value)) {
    locale.value = ''
    shortName.value = ''
  }
}

function onLocaleChange(): void {
  // 旧 Locale setter：重建 VoiceComboBox 并自动选中第一项
  voiceOptions.value // 触发重算
  shortName.value = voiceOptions.value[0]?.value ?? ''
}

/* ---- 命令 ---- */
async function onPlay(): Promise<void> {
  if (playing.value) {
    // 在线与兜底共用同一个「停止」入口；用户按停止时两条路都打断（各自幂等）
    localSpeech.stop()
    localSpeaking.value = false
    if (state.value.playing) state.value = await hostApi.tts.stop()
    return
  }
  if (!locale.value || !shortName.value) {
    // 旧提示逐字
    ElMessage.warning('请先选择语言、人物')
    return
  }
  try {
    state.value = await hostApi.tts.play({
      text: inputValue.value,
      shortName: shortName.value,
      rate: rate.value,
      volume: volume.value,
      savePath: savePath.value.trim() || undefined,
    })
  } catch (err) {
    // 在线合成不可用 → 本机语音兜底；兜底也接不下就原样报错（不再「点了没反应」）
    if (!(await tryLocalFallback(err))) ElMessage.error(describeError(err))
  }
}

/**
 * 在线合成不可用时的本机语音兜底 —— **只接管「试听」**。
 * 下载与批量必须产出音频文件，而本机语音拿不到字节流，故那两条路照旧报错。
 * @returns 是否已接管本次朗读（true 时调用方不再重复报错）
 */
async function tryLocalFallback(err: unknown): Promise<boolean> {
  // 只有「服务不可用」这一类才降级；参数非法、磁盘写失败等应让用户看到真实原因
  if (!(err instanceof HostCallError) || err.code !== 'TtsSynthesisUnavailable') return false
  if (!localSpeech.supported) return false

  // 桥接回传的 gender 是宽松 string，这里收窄成联合类型（取不到就当未指定，交由 pickVoice 择优）
  const raw = voices.value.find((v) => v.shortName === shortName.value)?.gender
  const gender = raw === 'Female' || raw === 'Male' ? raw : undefined
  const voice = await localSpeech.pickVoice(locale.value, gender)
  if (!voice) return false

  ElMessage.warning(
    `在线语音服务不可用，已改用本机语音「${voice.name}」朗读。` +
      '注意：本机语音仅用于试听，不能保存为音频文件。',
  )
  localSpeaking.value = true
  try {
    const result = await localSpeech.speak(
      inputValue.value,
      { locale: locale.value, gender, rate: rate.value, volume: volume.value },
      voice,
    )
    if (result === 'error') ElMessage.error('本机语音朗读失败')
  } finally {
    localSpeaking.value = false
  }
  return true
}

async function onBatch(): Promise<void> {
  if (state.value.batchRunning) {
    state.value = await hostApi.tts.batchStop()
    return
  }
  if (!locale.value || !shortName.value) {
    ElMessage.warning('请先选择语言、人物')
    return
  }
  if (!batchDirPath.value.trim()) {
    ElMessage.warning('请选择批量处理的文件夹')
    return
  }
  try {
    state.value = await hostApi.tts.batchStart({
      dir: batchDirPath.value.trim(),
      shortName: shortName.value,
      rate: rate.value,
      volume: volume.value,
    })
  } catch (err) {
    ElMessage.error(describeError(err))
  }
}

async function onPaste(): Promise<void> {
  try {
    const r = await hostApi.native.readClipboardText()
    if (r.text) inputValue.value = r.text
  } catch (err) {
    ElMessage.error(describeError(err))
  }
}

async function onOpenFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '打开文本文件',
      // 旧版 Filter="文本文件 (*.txt)" 缺模式段（怪癖，已修正为可用过滤器）
      filter: '文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) return
    const content = await hostApi.file.readText(picked.paths[0])
    inputValue.value = content.text
  } catch (err) {
    // 旧提示逐字："读取文件时出错: {msg}"
    ElMessage.error(`读取文件时出错: ${describeError(err)}`)
  }
}

async function onDownload(): Promise<void> {
  try {
    const picked = await hostApi.file.pickSave({
      title: '保存音频文件',
      filter:
        'All Audio Files|*.mp3;*.wav;*.flac;*.aac;*.ogg|MP3 Files (*.mp3)|*.mp3|WAV Files (*.wav)|*.wav|FLAC Files (*.flac)|*.flac|AAC Files (*.aac)|*.aac|OGG Files (*.ogg)|*.ogg',
    })
    if (picked.canceled || !picked.path) return
    await hostApi.tts.downloadAudio(picked.path)
    ElMessage.success('保存成功')
  } catch (err) {
    // 旧提示逐字（TtsDownloadAudio 失败时 message 即此文案，此处兜底）
    ElMessage.warning(describeError(err))
  }
}

async function onSelectDir(which: 'save' | 'batch'): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title: which === 'save' ? '选择保存文件位置' : '批量处理文件夹位置',
    })
    if (picked.canceled || !picked.path) return
    if (which === 'save') savePath.value = picked.path
    else batchDirPath.value = picked.path
  } catch (err) {
    ElMessage.error(describeError(err))
  }
}

function describeError(err: unknown): string {
  return err instanceof Error ? err.message : String(err)
}

/* ---- 生命周期 ---- */
const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<TtsStatePayload>(HostMessageNames.TtsState, (s) => (state.value = s)))
  try {
    voices.value = await hostApi.tts.getVoices()
    // 修正旧构造顺序缺陷：直接以 zh-CN 初始化（旧版首屏音色列表为空，要手动切一次语言）
    locale.value = 'zh-CN'
    onLocaleChange()
  } catch (err) {
    ElMessage.error(describeError(err))
  }
})

onUnmounted(() => {
  for (const dispose of disposers) dispose()
  // 离开页面时打断本机兜底朗读，避免声音跟着用户跑到别的页
  localSpeech.stop()
})
</script>

<template>
  <div class="tts-page">
    <div class="tts-columns">
      <!-- 左栏：基本设置 + 批量操作 -->
      <div class="tts-left">
        <el-card shadow="never" class="tts-card">
          <template #header>基本设置</template>
          <div class="form-row">
            <span class="form-label">性别：</span>
            <el-radio-group v-model="gender" @change="onGenderChange">
              <el-radio-button value="Female">女性</el-radio-button>
              <el-radio-button value="Male">男性</el-radio-button>
            </el-radio-group>
          </div>
          <div class="form-row">
            <span class="form-label">语言：</span>
            <el-select v-model="locale" filterable placeholder="声音类型" class="form-control" @change="onLocaleChange">
              <el-option v-for="o in localeOptions" :key="o.value" :value="o.value" :label="o.text" />
            </el-select>
          </div>
          <div class="form-row">
            <span class="form-label">人物：</span>
            <el-select v-model="shortName" filterable placeholder="声音类型" class="form-control">
              <el-option v-for="o in voiceOptions" :key="o.value" :value="o.value" :label="o.text" />
            </el-select>
          </div>
          <div class="form-row">
            <span class="form-label">音量：</span>
            <el-slider v-model="volume" :min="1" :max="100" class="form-slider" />
            <span class="slider-value">{{ volume }}</span>
          </div>
          <div class="form-row">
            <span class="form-label">语速：</span>
            <el-slider v-model="rate" :min="-50" :max="50" class="form-slider" />
            <span class="slider-value">{{ rate }}</span>
          </div>
          <div class="form-row form-row-top">
            <span class="form-label">保存位置：</span>
            <div class="path-row">
              <el-input v-model="savePath" clearable placeholder="留空则只试听" />
              <el-button @click="onSelectDir('save')">选择</el-button>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="tts-card">
          <template #header>批量操作</template>
          <div class="form-row form-row-top">
            <span class="form-label">文件夹：</span>
            <div class="path-row">
              <el-input v-model="batchDirPath" clearable />
              <el-button type="warning" plain @click="onSelectDir('batch')">选择</el-button>
            </div>
          </div>
          <el-button
            class="batch-run"
            :type="state.batchRunning ? 'danger' : 'primary'"
            @click="onBatch"
          >
            {{ state.batchRunning ? '停止执行' : '开始执行' }}
          </el-button>
          <div class="form-row">
            <span class="form-label">执行进度：</span>
            <span class="progress-text">{{ state.progress }}</span>
          </div>
          <!-- 旧文案逐字（含"本文"错别字，登记备查） -->
          <div class="batch-tip">
            说明：将需处理的本文放在一个文件夹，系统会根据文件夹下的本文转换为语音文件，音频文件名称会根据本文名称命名
          </div>
        </el-card>
      </div>

      <!-- 右栏：输入 -->
      <el-card shadow="never" class="tts-right">
        <div class="input-header">
          <span class="input-title">输入</span>
          <span class="input-actions">
            <el-button :type="playing ? 'danger' : 'primary'" @click="onPlay">
              {{ playing ? '停止' : '播放' }}
            </el-button>
            <el-button @click="onPaste">粘贴</el-button>
            <el-button @click="onOpenFile">打开文件</el-button>
            <el-button @click="onDownload">下载</el-button>
          </span>
        </div>
        <el-input
          v-model="inputValue"
          type="textarea"
          :rows="20"
          class="tts-input"
          placeholder="输入要转换为语音的文本…"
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
  width: 70px;
  text-align: right;
  color: var(--el-text-color-regular);
  font-size: 13px;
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
  font-size: 12px;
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
  font-size: 13px;
  color: var(--el-text-color-regular);
}

.batch-tip {
  color: var(--el-color-warning);
  font-size: 12px;
  line-height: 1.6;
}

.input-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 10px;
}

.input-title {
  font-size: 14px;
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
