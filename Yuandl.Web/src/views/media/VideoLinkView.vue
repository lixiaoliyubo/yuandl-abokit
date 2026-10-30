<script setup lang="ts">
/**
 * 视频直链解析（#8 方案 C：只解析不下载）。
 *
 * 宿主 `VideoLinkService` 调 yt-dlp `--dump-json` 只读元数据与直链，
 * 前端负责输入链接、依赖引导（#12）、表格展示与复制。
 */
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { video, hostApi } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { ensureDependencies } from '@/composables/useDependencyGuard'
import type { VideoLinkFormatDto, VideoLinkInfoDto } from '@/types/host'

defineOptions({ name: 'media-video-link' })

const { t } = useI18n()

/* -------------------------------------------------------------------------- */
/* 输入与状态                                                                  */
/* -------------------------------------------------------------------------- */

const CUSTOM_PATH_KEY = 'yd.videolink.ytdlpPath.v1'

const url = ref('')
const customPath = ref(localStorage.getItem(CUSTOM_PATH_KEY) ?? '')
const parsing = ref(false)
const info = ref<VideoLinkInfoDto | null>(null)
const stopRequested = ref(false)

/** 持久化自定义 yt-dlp 路径（空串表示自动探测） */
function persistCustomPath(): void {
  localStorage.setItem(CUSTOM_PATH_KEY, customPath.value.trim())
}

/** 能否发起解析：有链接且不在解析中 */
const canParse = computed(() => url.value.trim().length > 0 && !parsing.value)

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

/** 解析直链：自填路径时跳过依赖引导，否则先确保 yt-dlp 可用 */
async function parse(): Promise<void> {
  if (!canParse.value) {
    return
  }

  // 有自填路径就尊重用户（可能 yt-dlp 不在探测路径里）；否则先走 #12 依赖引导
  if (!customPath.value.trim() && !(await ensureDependencies(['yt-dlp']))) {
    return
  }

  parsing.value = true
  stopRequested.value = false
  info.value = null
  try {
    const result = await video.parse(url.value.trim(), customPath.value.trim() || undefined)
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
    stopRequested.value = false
  }
}

/** 停止当前解析（宿主杀 yt-dlp 进程树） */
async function stop(): Promise<void> {
  if (!parsing.value) {
    return
  }

  stopRequested.value = true
  try {
    await video.stop()
  } catch {
    /* 停止失败不弹错：解析请求本身很快会随进程终止而返回 */
  }
}

/* -------------------------------------------------------------------------- */
/* 展示辅助                                                                    */
/* -------------------------------------------------------------------------- */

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
function formatSize(bytes: number | null): string {
  if (bytes == null || bytes <= 0) {
    return t('pages.videoLink.unknownSize')
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(0)} KB`
  }

  return `${(bytes / 1024 / 1024).toFixed(1)} MB`
}

/** 清晰度标签：平台自述优先，其次高度，纯音频标注 */
function qualityLabel(row: VideoLinkFormatDto): string {
  if (row.formatNote) {
    return row.formatNote
  }

  if (row.height) {
    return `${row.height}p`
  }

  return row.vcodec === 'none' ? t('pages.videoLink.audioOnly') : '—'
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
    await hostApi.native.copyText(row.url)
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
    await hostApi.native.copyText(info.value.webpageUrl)
    ElMessage.success(t('pages.videoLink.copied'))
  } catch {
    ElMessage.warning(t('pages.videoLink.copyFailed'))
  }
}

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                    */
/* -------------------------------------------------------------------------- */

/** 页面级快捷键：Ctrl+Enter 解析 */
function onKeydown(e: KeyboardEvent): void {
  if (e.ctrlKey && e.key === 'Enter') {
    void parse()
  }
}

onMounted(() => window.addEventListener('keydown', onKeydown))
onBeforeUnmount(() => window.removeEventListener('keydown', onKeydown))
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          <span class="panel-title">{{ t('pages.videoLink.title') }}</span>
          <span class="subtitle">{{ t('pages.videoLink.subtitle') }}</span>
        </div>
      </template>

      <el-alert
        :title="t('pages.videoLink.compliance')"
        type="info"
        :closable="false"
        class="notice"
      />

      <!-- 输入行 -->
      <div class="row">
        <el-input
          v-model="url"
          :placeholder="t('pages.videoLink.urlPlaceholder')"
          clearable
          class="url-input"
          :disabled="parsing"
          @keyup.enter="parse"
        />
        <el-button type="primary" :disabled="!canParse" :loading="parsing" @click="parse">
          {{ parsing ? t('pages.videoLink.parsing') : t('pages.videoLink.parse') }}
        </el-button>
        <el-button v-if="parsing" type="warning" plain @click="stop">
          {{ t('pages.videoLink.stop') }}
        </el-button>
      </div>

      <!-- 自定义 yt-dlp 路径 -->
      <div class="row custom-row">
        <span class="label">{{ t('pages.videoLink.customPath') }}</span>
        <el-input
          v-model="customPath"
          :placeholder="t('pages.videoLink.customPathPlaceholder')"
          clearable
          class="path-input"
          @change="persistCustomPath"
        />
      </div>

      <!-- 结果 -->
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
              <el-button link size="small" @click="copyWebpage">
                {{ t('pages.videoLink.copyLink') }}
              </el-button>
            </div>
          </div>
        </div>

        <el-table :data="info.formats" size="small" stripe class="formats">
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
          <el-table-column :label="t('pages.videoLink.colActions')" width="110" fixed="right">
            <template #default="{ row }">
              <el-button link type="primary" size="small" @click="copyLink(row)">
                {{ t('pages.videoLink.copyLink') }}
              </el-button>
            </template>
          </el-table-column>
        </el-table>
      </template>

      <!-- 空态 -->
      <div v-else-if="!parsing" class="empty">
        <span>{{ t('pages.videoLink.emptyState') }}</span>
      </div>
    </el-card>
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

.toolbar {
  display: flex;
  align-items: baseline;
  gap: 12px;
}

.panel-title {
  font-size: var(--yd-font-md);
  font-weight: 600;
}

.subtitle {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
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

.custom-row {
  gap: 8px;

  .label {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    white-space: nowrap;
  }

  .path-input {
    max-width: 460px;
  }
}

.meta {
  display: flex;
  gap: 12px;
  align-items: flex-start;
  padding: 10px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-extra-light);

  .thumb {
    width: 160px;
    height: 90px;
    object-fit: cover;
    border-radius: 4px;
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
    font-size: var(--yd-font-md);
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
  font-size: var(--yd-font-sm);
  border: 1px dashed var(--el-border-color-lighter);
  border-radius: 6px;
}
</style>
