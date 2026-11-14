<!--
  工具：视频直链解析（菜单：多媒体）
  路由：/mediaing/video-link
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：@/api/host、@/api/bridge、@/api/web
-->

<script setup lang="ts">
/**
 * 视频直链解析。
 *
 * 宿主 `VideoLinkService` 调 yt-dlp `--dump-json` 只读元数据与直链（抖音走原生分享页解析），
 * 前端负责输入链接、依赖引导（#12）、表格展示与操作：
 * 复制直链 / 下载（宿主流式落盘，实时进度）/ 提取文案（宿主下载临时文件后本地 Whisper 转写）。
 */

import { video, hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent, formatHostError } from '@/api/bridge'
import { HostMessageNames } from '@/api/messages'
import type {
  VideoLinkDownloadDonePayload,
  VideoLinkDownloadProgressPayload,
  VideoTranscriptDonePayload,
  VideoTranscriptProgressPayload,
} from '@/api/messages'
import { ensureDependencies } from '@/composables/useDependencyGuard'
import type { VideoLinkFormatDto, VideoLinkInfoDto, VideoTranscriptModelDto, VideoTranscriptProbeResult } from '@/types/host'
import { CopyDocument, Document, DocumentCopy, Download, MagicStick, VideoPause } from '@element-plus/icons-vue'
import { copyText, readClipboardText } from '@/api/web'
import RowActionMenu from '@/components/RowActionMenu.vue'

defineOptions({ name: 'media-video-link' })

const { t } = useI18n()

/** 文案转写 API（与 VideoTranscript 页同一 hostApi 分组） */
const videoTranscript = hostApi.videoTranscript

/** 桌面宿主是否可用（文案会话相关调用全在 native 域） */
const nativeBridgeAvailable = isDomainAvailable('native')

/* 输入与状态                                                                  */

const url = ref('')
const parsing = ref(false)
const info = ref<VideoLinkInfoDto | null>(null)

/** 能否发起解析：有链接且不在解析中 */
const canParse = computed(() => url.value.trim().length > 0 && !parsing.value)

/* 粘贴识别                                                                     */

/**
 * 链接匹配：从任意文本里抠出第一个 http(s) 链接。
 *
 * 抖音等平台的分享文案形如
 * `2.35 qEu:/ … 第四集 … # 操作系统  https://v.douyin.com/U7KPdZVeJa4/ 复制此链接，打开Dou音搜索…`，
 * 链接两侧是中文标题与「复制此链接」提示，所以按「非空白 + 非中文 + 非全角标点」截断。
 */
const LINK_PATTERN = /https?:\/\/[^\s<>"'`\u3000-\u303f\u4e00-\u9fff\uff00-\uffef]+/i

/** 从剪贴板文本提取链接；找不到返回空串。 */
function extractLink(text: string): string {
  const matched = LINK_PATTERN.exec(text)
  if (!matched) {
    return ''
  }

  // 半角尾随标点（`。` 之类全角已在字符集里排除）
  return matched[0].replace(/[.,;:!?)\]}'"]+$/, '')
}

/** 一键粘贴：读剪贴板 → 提取链接 → 回填输入框（宿主优先，WebView2 下不会弹权限框） */
async function pasteFromClipboard(): Promise<void> {
  if (parsing.value) {
    return
  }

  let text: string
  try {
    text = await readClipboardText()
  } catch (error) {
    ElMessage.error(`${t('pages.videoLink.pasteFailed')}：${formatHostError(error)}`)
    return
  }

  const link = extractLink(text)
  if (!link) {
    ElMessage.warning(t('pages.videoLink.pasteNoLink'))
    return
  }

  url.value = link
  ElMessage.success(t('pages.videoLink.pasteOk'))
}

/* 解析                                                                        */

/** 抖音域名判定：抖音走宿主原生分享页解析，不依赖 yt-dlp，跳过依赖引导 */
function isDouyinLink(link: string): boolean {
  return /^https?:\/\/(?:[\w-]+\.)*(?:iesdouyin|douyin)\.com(?:[/:?#]|$)/i.test(link)
}

/** 解析直链：抖音走原生解析；其他站点自填路径时跳过依赖引导，否则先确保 yt-dlp 可用 */
async function parse(): Promise<void> {
  if (!canParse.value) {
    return
  }

  // 直接 Ctrl+V 整段分享文案也能解析：有链接就取链接，纯链接保持原样
  const extracted = extractLink(url.value)
  if (extracted.length > 0 && extracted !== url.value.trim()) {
    url.value = extracted
  }

  const link = url.value.trim()

  // yt-dlp 路径在设置页「工具路径」配置；未配置时先走 #12 依赖引导（抖音不需要）
  if (!isDouyinLink(link) && !(await ensureDependencies(['yt-dlp']))) {
    return
  }

  parsing.value = true
  info.value = null
  try {
    const result = await video.parse(link)
    if ('canceled' in result && result.canceled) {
      ElMessage.info(t('pages.videoLink.msgCanceled'))
      return
    }
    info.value = result as VideoLinkInfoDto
  } catch (error) {
    const msg = formatHostError(error)
    // 依赖缺失的错误直接引导安装（错误信息由宿主拼接，前端只做引导）
    if (msg.includes('yt-dlp')) {
      ElMessage.error(t('pages.videoLink.needYtDlp'))
    } else {
      ElMessage.error(`${t('pages.videoLink.errPrefix')}：${msg}`)
    }
  } finally {
    parsing.value = false
  }
}

/** 停止当前解析（宿主杀 yt-dlp 进程树） */
async function stop(): Promise<void> {
  if (!parsing.value) {
    return
  }

  try {
    await video.stop()
  } catch {
    /* 停止失败不弹错：解析请求本身很快会随进程终止而返回 */
  }
}

/* 展示辅助                                                                    */

/** 秒 → H:MM:SS / M:SS */
function formatDuration(seconds: number | null): string {
  if (seconds == null || seconds < 0) {
    return t('pages.videoLink.live')
  }

  const total = Math.round(seconds)
  const h = Math.floor(total / 3600)
  const m = Math.floor((total % 3600) / 60)
  const s = total % 60
  const mm = m.toString().padStart(2, '0')
  const ss = s.toString().padStart(2, '0')
  return h > 0 ? `${h}:${mm}:${ss}` : `${m}:${ss}`
}

/** 字节 → 人类可读大小 */
function formatSize(bytes: number | null | undefined): string {
  if (bytes == null || bytes <= 0) {
    return t('pages.videoLink.unknownSize')
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(0)} KB`
  }

  return `${(bytes / 1024 / 1024).toFixed(1)} MB`
}

/** 速率 → 人类可读（未知为 —） */
function formatSpeed(bytesPerSec: number): string {
  return bytesPerSec > 0 ? `${formatSize(bytesPerSec)}/s` : '—'
}

/** 清晰度标签：平台自述优先，其次高度，纯音频标注 */
function qualityLabel(row: VideoLinkFormatDto): string {
  if (row.formatNote) {
    return row.formatNote
  }

  if (row.height) {
    return `${row.height}p`
  }

  return row.vcodec === 'none' ? t('pages.videoLink.videoOnly') : '—'
}

/** 编码摘要：V/A 两侧非 none 时才展示 */
function codecSummary(row: VideoLinkFormatDto): string {
  const parts: string[] = []
  if (row.vcodec && row.vcodec !== 'none') {
    parts.push(row.vcodec.split('.')[0])
  }

  if (row.acodec && row.acodec !== 'none') {
    parts.push(row.acodec.split('.')[0])
  }

  return parts.join(' + ') || '—'
}

/** 分辨率摘要（纯音频为 —） */
function resolution(row: VideoLinkFormatDto): string {
  return row.width && row.height ? `${row.width}×${row.height}` : '—'
}

/** 复制一条直链 */
async function copyLink(row: VideoLinkFormatDto): Promise<void> {
  try {
    await copyText(row.url)
    ElMessage.success(t('pages.videoLink.copied'))
  } catch {
    ElMessage.warning(t('pages.videoLink.copyFailed'))
  }
}

/** 复制页面规范化地址 */
async function copyWebpage(): Promise<void> {
  if (!info.value) {
    return
  }

  try {
    await copyText(info.value.webpageUrl)
    ElMessage.success(t('pages.videoLink.copied'))
  } catch {
    ElMessage.warning(t('pages.videoLink.copyFailed'))
  }
}

/* 操作列分发（RowActionMenu）                                                 */

/** 操作菜单项：复制直链 / 下载 / 提取文案（下载或转写进行中时禁用对应项） */
function actionItems() {
  return [
    { command: 'copy', label: t('pages.videoLink.copyLink'), icon: CopyDocument },
    {
      command: 'download',
      label: t('pages.videoLink.actionDownload'),
      icon: Download,
      disabled: dlRunning.value,
    },
    {
      command: 'transcribe',
      label: t('pages.videoLink.actionTranscribe'),
      icon: MagicStick,
      divided: true,
      disabled: trRunning.value,
    },
  ]
}

/** 操作分发 */
function onMore(command: string, row: VideoLinkFormatDto): void {
  if (command === 'copy') {
    void copyLink(row)
  } else if (command === 'download') {
    startDownload(row)
  } else if (command === 'transcribe') {
    startTranscribe(row)
  }
}

/* 下载（宿主流式落盘 + 进度回推）                                             */

const dlVisible = ref(false)
const dlRow = ref<VideoLinkFormatDto | null>(null)
const dlRunning = ref(false)
const dlTaskId = ref('')
const dlPercent = ref(0)
const dlBytesDone = ref(0)
const dlBytesTotal = ref(-1)
const dlSpeed = ref(0)
const dlFilePath = ref('')

/** 下载模式：m3u8/DASH/纯视频轨交给 yt-dlp（自动配音轨 + ffmpeg 合并），其余直链流式 */
function downloadMode(row: VideoLinkFormatDto): 'direct' | 'ytdlp' {
  return /m3u8|dash/i.test(row.protocol) || row.acodec === 'none' ? 'ytdlp' : 'direct'
}

/** 发起下载：立即返回 taskId，进度/终态走消息回推 */
async function startDownload(row: VideoLinkFormatDto): Promise<void> {
  if (dlRunning.value || !info.value) {
    return
  }

  const mode = downloadMode(row)
  if (mode === 'ytdlp' && !info.value.webpageUrl) {
    ElMessage.error(t('pages.videoLink.dlNeedWebpage'))
    return
  }

  dlVisible.value = true
  dlRunning.value = true
  dlRow.value = row
  dlPercent.value = 0
  dlBytesDone.value = 0
  dlBytesTotal.value = row.filesize ?? row.filesizeApprox ?? -1
  dlSpeed.value = 0
  dlFilePath.value = ''
  try {
    const result = await video.download({
      url: row.url,
      ext: row.ext,
      title: info.value.title || 'video',
      formatNote: qualityLabel(row),
      webpageUrl: info.value.webpageUrl,
      formatId: row.formatId,
      mode,
    })
    dlTaskId.value = result.taskId
  } catch (cause) {
    dlRunning.value = false
    ElMessage.error(`${t('pages.videoLink.dlFailed')}：${formatHostError(cause)}`)
  }
}

/** 取消下载（.part 保留，同一直链再点会续传） */
async function cancelDownload(): Promise<void> {
  try {
    await video.downloadStop()
  } catch {
    /* 停止失败不弹错：终态消息很快会到 */
  }
}

/** 下载进度事件 */
function onDownloadProgress(payload: VideoLinkDownloadProgressPayload): void {
  if (payload.taskId !== dlTaskId.value) {
    return
  }

  dlPercent.value = payload.percent
  if (payload.bytesDone > 0) {
    dlBytesDone.value = payload.bytesDone
  }

  if (payload.bytesTotal > 0) {
    dlBytesTotal.value = payload.bytesTotal
  }

  dlSpeed.value = payload.speedBytesPerSec
}

/** 下载终态事件 */
function onDownloadDone(payload: VideoLinkDownloadDonePayload): void {
  if (payload.taskId !== dlTaskId.value) {
    return
  }

  dlRunning.value = false
  if (payload.status === 'Completed') {
    dlPercent.value = 100
    dlFilePath.value = payload.filePath ?? ''
    ElMessage.success(t('pages.videoLink.dlComplete'))
  } else if (payload.status === 'Canceled') {
    ElMessage.info(t('pages.videoLink.dlCanceled'))
  } else {
    ElMessage.error(`${t('pages.videoLink.dlFailed')}：${payload.error ?? ''}`)
  }
}

/** 在资源管理器中打开下载文件所在目录并选中该文件 */
async function openDownloadFolder(): Promise<void> {
  if (!dlFilePath.value) {
    return
  }

  try {
    await hostApi.native.revealInExplorer(dlFilePath.value)
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/* 提取文案（宿主下载临时文件 → 本地 Whisper 转写）                            */

const trVisible = ref(false)
const trRow = ref<VideoLinkFormatDto | null>(null)
const trProbe = ref<VideoTranscriptProbeResult | null>(null)
const trModelId = ref('base')
const trLanguage = ref('zh')
const trRunning = ref(false)
const trTaskId = ref('')
const trPhase = ref<'download' | 'extract' | 'transcribe'>('download')
const trPercent = ref(0)
const trLiveText = ref('')
const trSegments = ref<Array<{ start: number; end: number; text: string }>>([])
const trPlainText = ref('')
const trDuration = ref(0)
/** 保存字幕进行中（防重入） */
const trSavingSubtitle = ref(false)
/** 模型下载进度（taskId `model:<id>` → percent） */
const trModelDownloading = ref<Record<string, number>>({})

/** 当前选中模型 */
const trModel = computed<VideoTranscriptModelDto | null>(
  () => trProbe.value?.models.find((m) => m.id === trModelId.value) ?? null,
)

/** 能否开始转写：模型已落盘且不在跑 */
const canStartTranscribe = computed(() => trModel.value?.available === true && !trRunning.value)

/** 转写阶段文案 */
const trPhaseLabel = computed(() => {
  if (trPhase.value === 'download') {
    return t('pages.videoLink.trPhaseDownload')
  }

  if (trPhase.value === 'extract') {
    return t('pages.videoLink.trPhaseExtract')
  }

  return t('pages.videoLink.trPhaseTranscribe')
})

/** 打开文案弹窗：先探测 ffmpeg + 模型落盘状态（复用 VideoTranscript 的 probe） */
async function startTranscribe(row: VideoLinkFormatDto): Promise<void> {
  if (trRunning.value) {
    return
  }

  if (!trProbe.value) {
    try {
      const probe = await videoTranscript.probe()
      trProbe.value = probe
    } catch (cause) {
      ElMessage.error(formatHostError(cause))
      return
    }
  }

  const probe = trProbe.value
  if (!probe || !probe.ffmpegAvailable) {
    ElMessage.error(t('pages.videoLink.needFfmpeg'))
    return
  }

  // 默认选第一个已落盘的模型（base 优先）
  const available = probe.models.find((m) => m.available)
  if (available) {
    trModelId.value = available.id
  }

  trRow.value = row
  trSegments.value = []
  trPlainText.value = ''
  trLiveText.value = ''
  trPercent.value = 0
  trVisible.value = true
}

/** 发起「链接 → 文案」：宿主先下载临时文件（download 阶段）再抽音转写 */
async function runTranscribe(): Promise<void> {
  if (!trRow.value || !info.value || trRunning.value) {
    return
  }

  trRunning.value = true
  trPercent.value = 0
  trLiveText.value = ''
  trSegments.value = []
  trPlainText.value = ''
  try {
    const result = await videoTranscript.start({
      input: '',
      modelId: trModelId.value,
      language: trLanguage.value,
      downloadUrl: trRow.value.url,
      downloadExt: trRow.value.ext,
    })
    trTaskId.value = result.taskId
  } catch (cause) {
    trRunning.value = false
    ElMessage.error(`${t('pages.videoLink.trFailed')}：${formatHostError(cause)}`)
  }
}

/** 取消转写 */
async function cancelTranscribe(): Promise<void> {
  try {
    await videoTranscript.cancel()
  } catch {
    /* 停止失败不弹错：终态消息很快会到 */
  }
}

/** 下载选中模型（弹窗内补模型） */
async function downloadModel(): Promise<void> {
  try {
    const result = await videoTranscript.downloadModel(trModelId.value)
    if (!result.started) {
      // 已落盘（进度通道不会有消息）：直接刷新状态
      if (trModel.value) {
        trModel.value.available = true
      }
    }
  } catch (cause) {
    ElMessage.error(formatHostError(cause))
  }
}

/** 转写进度事件（download / extract / transcribe 三阶段；模型下载另行走 model: 前缀） */
function onTranscribeProgress(payload: VideoTranscriptProgressPayload): void {
  if (payload.taskId.startsWith('model:')) {
    const id = payload.taskId.slice('model:'.length)
    if (payload.phase === 'download') {
      trModelDownloading.value = { ...trModelDownloading.value, [id]: payload.percent }
    }
    return
  }

  if (payload.taskId !== trTaskId.value) {
    return
  }

  trPhase.value = payload.phase
  trPercent.value = payload.percent
  if (payload.phase === 'transcribe' && payload.text) {
    trLiveText.value = payload.text
  }
}

/** 转写终态事件 */
function onTranscribeDone(payload: VideoTranscriptDonePayload): void {
  if (payload.taskId.startsWith('model:')) {
    const id = payload.taskId.slice('model:'.length)
    if (trModelDownloading.value[id] !== undefined) {
      const next = { ...trModelDownloading.value }
      delete next[id]
      trModelDownloading.value = next
    }

    const def = trProbe.value?.models.find((m) => m.id === id)
    if (payload.status === 'Completed' && def) {
      def.available = true
      ElMessage.success(t('pages.videoLink.trModelDone'))
    } else if (payload.status === 'Failed') {
      ElMessage.error(payload.error ?? t('pages.videoLink.trFailed'))
    }
    return
  }

  if (payload.taskId !== trTaskId.value) {
    return
  }

  trRunning.value = false
  if (payload.status === 'Completed') {
    trPercent.value = 100
    trSegments.value = (payload.segments ?? []).map((s) => ({ ...s }))
    trPlainText.value = (payload.segments ?? []).map((s) => s.text).join('')
    trDuration.value = payload.durationSeconds ?? 0
    trLiveText.value = ''
    ElMessage.success(t('pages.videoLink.trComplete'))
  } else if (payload.status === 'Canceled') {
    ElMessage.info(t('pages.videoLink.trCanceled'))
  } else {
    ElMessage.error(`${t('pages.videoLink.trFailed')}：${payload.error ?? ''}`)
  }
}

/** 复制纯文案 */
async function copyTranscript(): Promise<void> {
  try {
    await copyText(trPlainText.value)
    ElMessage.success(t('pages.videoLink.copied'))
  } catch {
    ElMessage.warning(t('pages.videoLink.copyFailed'))
  }
}

/* 保存字幕                                                                    */

/** 秒 → SRT 时间戳（HH:MM:SS,mmm） */
function toSrtTime(seconds: number): string {
  const totalMs = Math.max(0, Math.round(seconds * 1000))
  const ms = totalMs % 1000
  const totalSec = Math.floor(totalMs / 1000)
  const pad = (n: number, width = 2): string => n.toString().padStart(width, '0')
  return `${pad(Math.floor(totalSec / 3600))}:${pad(Math.floor(totalSec / 60) % 60)}:${pad(totalSec % 60)},${pad(ms, 3)}`
}

/** 把转写分段拼成 SRT 文本（空文本段跳过；end 不合法时按下一段起点兜底） */
function buildSrt(): string {
  const lines: string[] = []
  let index = 0
  trSegments.value.forEach((segment, i) => {
    const text = segment.text.trim()
    if (text.length === 0) {
      return
    }

    // 结束时间缺失/倒挂时：取下一段起点，没有下一段则补 2 秒
    const nextStart = trSegments.value[i + 1]?.start
    const fallbackEnd = Math.max(segment.start + 0.3, nextStart ?? segment.start + 2)
    const end = segment.end > segment.start ? segment.end : fallbackEnd

    index += 1
    lines.push(`${index}`, `${toSrtTime(segment.start)} --> ${toSrtTime(end)}`, text, '')
  })
  return lines.join('\r\n')
}

/** 保存字幕：系统「另存为」对话框（默认 .srt）→ 宿主写 UTF-8 文本 */
async function saveSubtitle(): Promise<void> {
  if (trSegments.value.length === 0 || trSavingSubtitle.value) {
    return
  }

  const srt = buildSrt()
  if (srt.length === 0) {
    ElMessage.warning(t('pages.videoLink.trSaveEmpty'))
    return
  }

  try {
    trSavingSubtitle.value = true
    const picked = await hostApi.file.pickSave({
      title: t('pages.videoLink.trSaveSubtitle'),
      filter: '字幕文件 (*.srt)|*.srt',
      fileName: `${subtitleBaseName()}.srt`,
    })
    if (picked.canceled || !picked.path) {
      return
    }

    await hostApi.file.writeText(picked.path, srt)
    ElMessage.success(t('pages.videoLink.trSaveDone'))
  } catch (error) {
    ElMessage.error(`${t('pages.videoLink.trSaveFailed')}：${formatHostError(error)}`)
  } finally {
    trSavingSubtitle.value = false
  }
}

/** 字幕文件名：优先视频标题，去掉 Windows 非法字符 */
function subtitleBaseName(): string {
  const raw = (info.value?.title ?? '').trim() || 'subtitle'
  const cleaned = raw.replace(/[\\/:*?"<>|]/g, '_').replace(/\s+/g, ' ').trim()
  return (cleaned.slice(0, 80) || 'subtitle').replace(/[. ]+$/, '')
}

/* 生命周期                                                                    */

/** 页面级快捷键：Ctrl+Enter 解析 */
function onKeydown(e: KeyboardEvent): void {
  if (e.ctrlKey && e.key === 'Enter') {
    void parse()
  }
}

const disposers: Array<() => void> = []

onMounted(() => {
  window.addEventListener('keydown', onKeydown)
  disposers.push(onHostEvent<VideoLinkDownloadProgressPayload>(HostMessageNames.VideoLinkDownloadProgress, onDownloadProgress))
  disposers.push(onHostEvent<VideoLinkDownloadDonePayload>(HostMessageNames.VideoLinkDownloadDone, onDownloadDone))
  disposers.push(onHostEvent<VideoTranscriptProgressPayload>(HostMessageNames.VideoTranscriptProgress, onTranscribeProgress))
  disposers.push(onHostEvent<VideoTranscriptDonePayload>(HostMessageNames.VideoTranscriptDone, onTranscribeDone))
})

onBeforeUnmount(() => {
  window.removeEventListener('keydown', onKeydown)
  for (const off of disposers) {
    off()
  }

  // 文案会话是窗口级的：页面卸载时取消并丢弃（与 VideoTranscript 页同约定）
  if (nativeBridgeAvailable) {
    void videoTranscript.reset()
  }
})
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <el-alert
        :title="t('pages.videoLink.compliance')"
        type="info"
        :closable="false"
        class="notice"
      />

      <div class="row">
        <el-input
          v-model="url"
          :placeholder="t('pages.videoLink.urlPlaceholder')"
          clearable
          class="url-input"
          :disabled="parsing"
          @keyup.enter="parse"
        />
        <el-button :icon="DocumentCopy" :disabled="parsing" @click="pasteFromClipboard">
          {{ t('pages.videoLink.paste') }}
        </el-button>
        <el-button type="primary" :disabled="!canParse" :loading="parsing" :icon="MagicStick" @click="parse">
          {{ parsing ? t('pages.videoLink.parsing') : t('pages.videoLink.parse') }}
        </el-button>
        <el-button v-if="parsing" type="warning" plain :icon="VideoPause" @click="stop">
          {{ t('pages.videoLink.stop') }}
        </el-button>
      </div>

      <template v-if="info">
        <el-alert
          :title="t('pages.videoLink.expiryWarn')"
          type="warning"
          :closable="false"
          class="notice"
        />

        <div class="meta">
          <img v-if="info.thumbnail" :src="info.thumbnail" class="thumb" alt="" />
          <div class="meta-text">
            <div class="meta-title">{{ info.title || info.webpageUrl }}</div>
            <div class="meta-tags">
              <el-tag v-if="info.uploader" size="small" type="info" disable-transitions>
                {{ t('pages.videoLink.metaUploader') }}: {{ info.uploader }}
              </el-tag>
              <el-tag v-if="info.durationSeconds != null" size="small" type="info" disable-transitions>
                {{ t('pages.videoLink.metaDuration') }}: {{ formatDuration(info.durationSeconds) }}
              </el-tag>
              <el-tag v-if="info.isLive" size="small" type="danger" disable-transitions>
                {{ t('pages.videoLink.live') }}
              </el-tag>
              <el-tag size="small" disable-transitions>
                {{ t('pages.videoLink.metaSource') }}: {{ info.extractor || '—' }}
              </el-tag>
              <el-tag size="small" type="info" disable-transitions>
                {{ t('pages.videoLink.metaElapsed') }}: {{ (info.elapsedMs / 1000).toFixed(1) }}s
              </el-tag>
              <el-button link size="small" :icon="CopyDocument" @click="copyWebpage">
                {{ t('pages.videoLink.copyLink') }}
              </el-button>
            </div>
          </div>
        </div>

        <el-table :data="info.formats" stripe class="formats">
          <el-table-column :label="t('pages.videoLink.colQuality')" min-width="110">
            <template #default="{ row }">{{ qualityLabel(row) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.videoLink.colResolution')" width="110">
            <template #default="{ row }">{{ resolution(row) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.videoLink.colFps')" width="70">
            <template #default="{ row }">{{ row.fps ? row.fps.toFixed(0) : '—' }}</template>
          </el-table-column>
          <el-table-column prop="ext" :label="t('pages.videoLink.colExt')" width="80" />
          <el-table-column prop="protocol" :label="t('pages.videoLink.colProtocol')" min-width="110" />
          <el-table-column :label="t('pages.videoLink.colSize')" width="100">
            <template #default="{ row }">{{ formatSize(row.filesize ?? row.filesizeApprox) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.videoLink.colCodec')" min-width="130">
            <template #default="{ row }">{{ codecSummary(row) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.videoLink.colActions')" width="100" fixed="right">
            <template #default="{ row }">
              <RowActionMenu :items="actionItems()" @command="(c: string) => onMore(c, row)" />
            </template>
          </el-table-column>
        </el-table>
      </template>

      <div v-else-if="!parsing" class="empty">
        <span>{{ t('pages.videoLink.emptyState') }}</span>
      </div>
    </el-card>

    <el-dialog
      v-model="dlVisible"
      :title="t('pages.videoLink.dlTitle')"
      width="480px"
      :close-on-click-modal="!dlRunning"
      :close-on-press-escape="!dlRunning"
      :show-close="!dlRunning"
    >
      <div v-if="dlRow" class="dl-body">
        <div class="dl-name">{{ info?.title || dlRow.url }}</div>
        <div class="dl-meta">
          <el-tag size="small" disable-transitions>{{ qualityLabel(dlRow) }}</el-tag>
          <el-tag size="small" type="info" disable-transitions>{{ dlRow.ext }}</el-tag>
        </div>
        <el-progress
          :percentage="dlPercent"
          :indeterminate="dlRunning && dlPercent <= 0 && dlBytesTotal < 0"
          :stroke-width="10"
        />
        <div class="dl-stats">
          <span>{{ formatSize(dlBytesDone) }} / {{ formatSize(dlBytesTotal < 0 ? null : dlBytesTotal) }}</span>
          <span>{{ formatSpeed(dlSpeed) }}</span>
        </div>
        <div v-if="!dlRunning && dlFilePath" class="dl-path dl-path-link" :title="t('pages.videoLink.dlOpenFolder')"
             @click="openDownloadFolder">
          {{ dlFilePath }}
        </div>
      </div>
      <template #footer>
        <el-button v-if="dlRunning" type="danger" plain @click="cancelDownload">
          {{ t('pages.videoLink.dlCancel') }}
        </el-button>
        <template v-else>
          <el-button v-if="dlFilePath" @click="openDownloadFolder">
            {{ t('pages.videoLink.dlOpenFolder') }}
          </el-button>
          <el-button type="primary" @click="dlVisible = false">
            {{ t('pages.videoLink.dlClose') }}
          </el-button>
        </template>
      </template>
    </el-dialog>

    <el-dialog
      v-model="trVisible"
      :title="t('pages.videoLink.trTitle')"
      width="680px"
      :close-on-click-modal="!trRunning"
      :close-on-press-escape="!trRunning"
      :show-close="!trRunning"
    >
      <div class="tr-body">
        <div v-if="!trRunning && trSegments.length === 0" class="tr-config">
          <el-select v-model="trModelId" class="tr-model">
            <el-option
              v-for="m in trProbe?.models ?? []"
              :key="m.id"
              :value="m.id"
              :label="`${m.id} (${m.fileName}，${formatSize(m.sizeBytes)}${m.available ? '' : '，' + t('pages.videoLink.trModelMissing')})`"
            />
          </el-select>
          <el-select v-model="trLanguage" class="tr-lang">
            <el-option :label="t('pages.videoLink.trLangZh')" value="zh" />
            <el-option :label="t('pages.videoLink.trLangEn')" value="en" />
            <el-option :label="t('pages.videoLink.trLangAuto')" value="auto" />
          </el-select>
          <el-button
            v-if="trModel && !trModel.available"
            type="warning"
            plain
            :loading="trModelDownloading[trModelId] !== undefined"
            @click="downloadModel"
          >
            {{
              trModelDownloading[trModelId] !== undefined
                ? `${t('pages.videoLink.trDownloadingModel')} ${trModelDownloading[trModelId]}%`
                : t('pages.videoLink.trDownloadModel')
            }}
          </el-button>
          <el-button type="primary" :disabled="!canStartTranscribe" @click="runTranscribe">
            {{ t('pages.videoLink.trStart') }}
          </el-button>
        </div>

        <template v-if="trRunning">
          <div class="tr-phase">{{ trPhaseLabel }}</div>
          <el-progress :percentage="trPercent" :stroke-width="10" />
          <div v-if="trLiveText" class="tr-live">{{ trLiveText }}</div>
        </template>

        <template v-if="trSegments.length > 0">
          <div class="tr-result-head">
            <span class="tr-text-title">{{ t('pages.videoLink.trPlainText') }}</span>
            <div class="tr-result-actions">
              <el-button link type="primary" :icon="CopyDocument" @click="copyTranscript">
                {{ t('pages.videoLink.trCopyAll') }}
              </el-button>
              <el-button
                link
                type="primary"
                :icon="Document"
                :loading="trSavingSubtitle"
                @click="saveSubtitle"
              >
                {{ t('pages.videoLink.trSaveSubtitle') }}
              </el-button>
            </div>
          </div>
          <div class="tr-plain">{{ trPlainText }}</div>
          <el-table :data="trSegments" stripe max-height="320">
            <el-table-column :label="t('pages.videoLink.colTime')" width="110">
              <template #default="{ row }">{{ formatDuration(row.start) }}</template>
            </el-table-column>
            <el-table-column prop="text" min-width="300" />
          </el-table>
        </template>
      </div>
      <template #footer>
        <el-button v-if="trRunning" type="danger" plain @click="cancelTranscribe">
          {{ t('pages.videoLink.trCancel') }}
        </el-button>
        <el-button v-else type="primary" @click="trVisible = false">
          {{ t('pages.videoLink.dlClose') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.panel {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: 12px;
    overflow: auto;
  }
}

.notice {
  --el-alert-padding: 8px 12px;
}

.row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
}

.url-input {
  flex: 1;
  min-width: 0;
}

.meta {
  display: flex;
  gap: 12px;
  align-items: flex-start;
  padding: 10px;
  border-radius: var(--ydl-radius-md);
  background: var(--el-fill-color-extra-light);

  .thumb {
    width: 160px;
    height: 90px;
    object-fit: cover;
    border-radius: var(--ydl-radius-sm);
    flex-shrink: 0;
    background: var(--el-fill-color);
  }

  .meta-text {
    min-width: 0;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .meta-title {
    font-size: var(--ydl-font-md);
    font-weight: 600;
    word-break: break-all;
  }

  .meta-tags {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    align-items: center;
  }
}

.formats {
  flex-shrink: 0;
}

.empty {
  flex: 1;
  min-height: 160px;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-sm);
  border-radius: var(--ydl-radius-md);
  background: var(--el-fill-color-extra-light);
}

/* 下载弹窗 */

.dl-body {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.dl-name {
  font-size: var(--ydl-font-md);
  font-weight: 600;
  word-break: break-all;
}

.dl-meta {
  display: flex;
  gap: 6px;
}

.dl-stats {
  display: flex;
  justify-content: space-between;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.dl-path {
  word-break: break-all;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

/* 完成态的路径可点击打开所在目录 */
.dl-path-link {
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
    text-decoration: underline;
  }
}

/* 文案弹窗 */

.tr-body {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.tr-config {
  display: flex;
  gap: 8px;
  align-items: center;

  .tr-model {
    flex: 1;
    min-width: 0;
  }

  .tr-lang {
    width: 100px;
    flex-shrink: 0;
  }
}

.tr-phase {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.tr-live {
  padding: 8px 10px;
  border-radius: var(--ydl-radius-sm);
  background: var(--el-fill-color-extra-light);
  font-size: var(--ydl-font-sm);
  max-height: 120px;
  overflow: auto;
  word-break: break-all;
}

.tr-result-head {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

/* 结果区右上动作：复制全文 / 保存字幕 */
.tr-result-actions {
  display: flex;
  gap: 12px;
  align-items: center;
}

.tr-text-title {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
}

.tr-plain {
  padding: 10px 12px;
  border-radius: var(--ydl-radius-sm);
  background: var(--el-fill-color-extra-light);
  font-size: var(--ydl-font-sm);
  line-height: 1.7;
  max-height: 180px;
  overflow: auto;
  word-break: break-all;
  white-space: pre-wrap;
}
</style>
