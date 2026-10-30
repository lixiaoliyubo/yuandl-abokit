<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { useI18n } from 'vue-i18n'
import { CopyDocument, FolderOpened, Refresh, RefreshLeft } from '@element-plus/icons-vue'

const { t, locale } = useI18n()
defineOptions({ name: "utility-font-zoom" });

/**
 * 字体预览 + 屏幕放大镜标尺
 * ----------------------------------------------------------------------------
 * 两个「看像素」的工具合成一页：
 *
 * **字体预览**：列出系统已安装字体（`document.fonts` 拿不到全量，走宿主
 *   `System.Drawing.Text.InstalledFontCollection`），可改样张文字 / 字号 / 字重，
 *   每种字体一行渲染同一段中英混排，直观对比「哪个字体适合做 UI 主字体」。
 *   浏览器降级方案：用固定候选列表手工核对可用性。
 *
 * **放大镜标尺**：`native.ReadScreenZoom`（宿主抓屏幕光标附近像素并放大），
 *   显示像素网格、坐标与颜色（点击复制），横向标尺量像素距离。
 *   浏览器环境拿不到屏幕像素，该区域显示降级提示。
 *
 * 两个工具都不落库、不碰文件系统，纯展示。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label = t('pages.fontZoom.content')): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.fontZoom.copiedSuffix', { p0: label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.fontZoom.copyFailed', { p0: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 字体预览                                                                     */
/* -------------------------------------------------------------------------- */

/**
 * 预览样张（中英混排 + 数字 + 特殊符号，暴露字体的真实覆盖面）。
 *
 * 🔴 用 `computed` 而非常量 —— 常量里的 `t()` 只求值一次，切语言后样张留在旧语言。
 *    （下方 `FALLBACK_FONTS` 里的中文字体名是**字体真实名称**，属数据，不翻译。）
 */
const DEFAULT_SAMPLE = computed(() => t('pages.fontZoom.sampleText'))
const sample = ref(DEFAULT_SAMPLE.value)

/** 「重置样张」按钮：取当前语言的默认样张 */
function resetSample(): void {
  sample.value = DEFAULT_SAMPLE.value
}

/**
 * 🔴 样张**只在用户没改过时**跟随语言切换。
 *
 *    样张是用户可编辑的输入框内容 —— 用户改过之后就不该被语言切换覆盖；
 *    但初始值来自词条（快照），不跟随就会留在旧语言。
 */
const sampleTouched = ref(false)
watch(sample, () => {
  sampleTouched.value = true
})
watch(locale, () => {
  if (!sampleTouched.value) {
    sample.value = DEFAULT_SAMPLE.value
  }
})
const fontSize = ref(16)
const fontWeight = ref<'normal' | 'bold'>('normal')
const fontFilter = ref('')
const previewBg = ref<'light' | 'dark'>('light')

/**
 * 浏览器降级用的候选清单（宿主环境走 InstalledFontCollection，此列表只做兜底）。
 *
 * 🔴 存 **词条 key** 而不是文案 —— 词条的中文值是「宋体」，
 *    英文值是**字体的英文真名**「SimSun」（用户在英文环境找这个字体时认的是英文名）。
 *    存文案会是快照，切语言后字体名留在旧语言。
 *    `null` 表示该字体名本身就是英文，不需要翻译。
 */
const FALLBACK_FONT_KEYS: Array<string | null> = [
  'Microsoft YaHei UI', 'pages.fontZoom.fontMicrosoftYaHei', 'SimSun', 'pages.fontZoom.fontSimSun', 'SimHei', 'pages.fontZoom.fontSimHei', 'KaiTi', 'pages.fontZoom.fontKaiTi',
  'FangSong', 'pages.fontZoom.fontFangSong', 'DengXian', 'pages.fontZoom.fontDengXian', 'Segoe UI', 'Segoe UI Variable', 'Arial',
  'Consolas', 'Cascadia Code', 'Cascadia Mono', 'JetBrains Mono', 'Source Code Pro',
  'Microsoft YaHei Mono', 'Times New Roman', 'Calibri', 'Cambria', 'Georgia',
  'Courier New', 'Verdana', 'Tahoma', 'Impact', 'Comic Sans MS',
]

/** 浏览器降级用的候选清单（当前语言） */
const FALLBACK_FONTS = computed<FontEntry[]>(() =>
  FALLBACK_FONT_KEYS.map((key) => ({ kind: 'i18n', key })),
)

/**
 * 字体条目。
 *
 * 🔴 区分两种来源：
 *   · `raw`   —— 宿主 `InstalledFontCollection` 返回的**系统真实名**（如「宋体」）。
 *                这是**数据**（用户在控制面板里看到的就是它），不翻译。
 *   · `i18n`  —— 浏览器降级候选（词条 key），显示名随语言变。
 */
type FontEntry = { kind: 'raw'; name: string } | { kind: 'i18n'; key: string | null }

/** 条目 → 当前语言的显示名 */
function fontNameOf(entry: FontEntry): string {
  return entry.kind === 'raw' ? entry.name : entry.key ? t(entry.key) : entry.key!
}

/** 条目 → CSS font-family 用的真名（与显示名一致） */
function fontFamilyOf(entry: FontEntry): string {
  return fontNameOf(entry)
}

const systemFonts = ref<FontEntry[]>([])
const fontsLoading = ref(false)
const fontSource = ref<'host' | 'fallback' | 'loading'>('loading')

/** 检测浏览器端字体是否真实可用（画同一段文字比宽度） */
function detectFontLocally(family: string): boolean {
  try {
    const canvas = document.createElement('canvas')
    const context = canvas.getContext('2d')
    if (!context) {
      return false
    }
    const probe = 'mmmmmmmmmmlliWQ@%'
    context.font = `72px "${family}", monospace`
    const width = context.measureText(probe).width
    context.font = '72px monospace'
    return Math.abs(width - context.measureText(probe).width) > 0.5
  } catch {
    return false
  }
}

/** 加载字体。 */
async function loadFonts(): Promise<void> {
  fontsLoading.value = true
  fontSource.value = 'loading'
  try {
    if (nativeBridgeAvailable.value) {
      // 宿主走 InstalledFontCollection，全量、名字与控制面板一致
      const result = await hostApi.native.listInstalledFonts()
      const names = result.fonts.map((item) => item.name)
      systemFonts.value =
        names.length > 0
          ? names.map((name) => ({ kind: 'raw', name }) as FontEntry)
          : [...FALLBACK_FONTS.value]
      fontSource.value = names.length > 0 ? 'host' : 'fallback'
    } else {
      // 浏览器降级：本地探测哪些候选真实可用
      systemFonts.value = FALLBACK_FONTS.value.filter((entry) =>
        detectFontLocally(fontFamilyOf(entry)),
      )
      fontSource.value = 'fallback'
    }
  } catch (cause: unknown) {
    systemFonts.value = FALLBACK_FONTS.value.filter((entry) =>
      detectFontLocally(fontFamilyOf(entry)),
    )
    fontSource.value = 'fallback'
    console.warn(t('pages.fontZoom.readSystemFontsFailed'), toMessage(cause))
  } finally {
    fontsLoading.value = false
  }
}

const filteredFonts = computed(() => {
  const keyword = fontFilter.value.trim().toLowerCase()
  if (!keyword) {
    return systemFonts.value
  }
  return systemFonts.value.filter((entry) =>
    fontNameOf(entry).toLowerCase().includes(keyword),
  )
})

/** 每行样张的字体栈：先指定字体，再退回微软雅黑 / 系统默认，保证不空 */
function fontStack(name: string): string {
  return `"${name}", "Microsoft YaHei UI", sans-serif`
}

/* -------------------------------------------------------------------------- */
/* 放大镜标尺                                                                   */
/* -------------------------------------------------------------------------- */

const ZOOM_GRID = 16 // 取样区 16×16 像素
const zoomEnabled = ref(false)
const zoomImage = ref('')
const zoomInfo = ref<{ x: number; y: number } | null>(null)
const zoomError = ref('')
let zoomTimer: number | null = null

/** 每格像素的颜色（宿主返回 base64 PNG + 像素色数组时渲染网格） */
interface ZoomPixel {
  x: number
  y: number
  hex: string
}
const zoomPixels = ref<ZoomPixel[]>([])
const pickedColor = ref('')

/** 轮询缩放。 */
async function pollZoom(): Promise<void> {
  if (!zoomEnabled.value) {
    return
  }
  try {
    const result = await hostApi.native.readScreenZoom(ZOOM_GRID)
    if (result.ok) {
      zoomImage.value = result.imageBase64
      zoomInfo.value = { x: result.cursorX, y: result.cursorY }
      zoomPixels.value = result.pixels
      zoomError.value = ''
    } else {
      zoomError.value = result.error || t('pages.fontZoom.captureFailed')
    }
  } catch (cause: unknown) {
    zoomError.value = toMessage(cause)
  }
  zoomTimer = window.setTimeout(pollZoom, 100)
}

/** 切换缩放。 */
function toggleZoom(): void {
  zoomEnabled.value = !zoomEnabled.value
  if (zoomEnabled.value) {
    void pollZoom()
  } else if (zoomTimer !== null) {
    window.clearTimeout(zoomTimer)
    zoomTimer = null
  }
}

/** 选取颜色。 */
function pickColor(hex: string): void {
  pickedColor.value = hex
  void copyText(hex, t('pages.fontZoom.colorValue'))
}

onMounted(() => {
  void loadFonts()
})

onBeforeUnmount(() => {
  if (zoomTimer !== null) {
    window.clearTimeout(zoomTimer)
    zoomTimer = null
  }
})
</script>

<template>
  <div class="font-zoom">
    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.fontZoom.previewTitle') }}</span>
        <span class="block-actions">
          <el-tag size="small" effect="plain">
            {{ fontsLoading ? t('pages.fontZoom.loading') : t('pages.fontZoom.fontCount', { p0: filteredFonts.length }) }}
          </el-tag>
          <el-button size="small" text :icon="Refresh" @click="loadFonts">{{ t('pages.fontZoom.refresh') }}</el-button>
          <el-button size="small" text :icon="CopyDocument" @click="copyText(filteredFonts.map(fontNameOf).join('\n'), t('pages.fontZoom.fontListLabel'))">{{ t('pages.fontZoom.copyList') }}</el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">{{ t('pages.fontZoom.sample') }}</span>
        <el-input v-model="sample" class="flex-1" :placeholder="t('pages.fontZoom.previewTextPlaceholder')" clearable />
        <el-button size="small" :icon="RefreshLeft" @click="resetSample">{{ t('pages.fontZoom.reset') }}</el-button>
      </div>

      <div class="row">
        <span class="row-label">{{ t('pages.fontZoom.fontSize') }}</span>
        <el-slider v-model="fontSize" :min="10" :max="42" :step="1" class="slider" />
        <span class="slider-value">{{ fontSize }}px</span>
        <span class="row-label">{{ t('pages.fontZoom.fontWeight') }}</span>
        <el-radio-group v-model="fontWeight" size="small">
          <el-radio-button value="normal">{{ t('pages.fontZoom.weightNormal') }}</el-radio-button>
          <el-radio-button value="bold">{{ t('pages.fontZoom.weightBold') }}</el-radio-button>
        </el-radio-group>
        <span class="row-label">{{ t('pages.fontZoom.background') }}</span>
        <el-radio-group v-model="previewBg" size="small">
          <el-radio-button value="light">{{ t('pages.fontZoom.bgLight') }}</el-radio-button>
          <el-radio-button value="dark">{{ t('pages.fontZoom.bgDark') }}</el-radio-button>
        </el-radio-group>
        <el-input v-model="fontFilter" class="w-180" size="small" :placeholder="t('pages.fontZoom.filterByName')" clearable />
      </div>

      <div class="font-list">
        <div
          v-for="entry in filteredFonts"
          :key="fontNameOf(entry)"
          class="font-row"
          :class="[`is-${previewBg}`]"
          @click="copyText(fontNameOf(entry), t('pages.fontZoom.fontNameLabel'))"
        >
          <span class="font-name">{{ fontNameOf(entry) }}</span>
          <span class="font-sample" :style="{ fontFamily: fontStack(fontFamilyOf(entry)), fontSize: `${fontSize}px`, fontWeight }">
            {{ sample }}
          </span>
        </div>
        <el-empty v-if="!fontsLoading && filteredFonts.length === 0" :description="t('pages.fontZoom.noMatchingFont')" :image-size="70" />
      </div>

      <div class="hint">
        {{ fontSource === 'host' ? t('pages.fontZoom.fontSourceHost') : t('pages.fontZoom.fontSourceBrowser') }}{{ t('pages.fontZoom.clickRowToCopy') }}
      </div>
    </el-card>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">{{ t('pages.fontZoom.zoomRuler') }}</span>
        <span class="block-actions">
          <el-switch v-model="zoomEnabled" :active-text="t('pages.fontZoom.switchOn')" :inactive-text="t('pages.fontZoom.switchOff')" @change="toggleZoom" />
          <el-tag v-if="zoomInfo" size="small" effect="plain">{{ t('pages.fontZoom.cursorAt') }}{{ zoomInfo.x }}, {{ zoomInfo.y }})</el-tag>
          <el-button size="small" text :disabled="!pickedColor" :icon="FolderOpened" @click="copyText(pickedColor, t('pages.fontZoom.colorValue'))">
            {{ pickedColor || t('pages.fontZoom.noColorPicked') }}
          </el-button>
        </span>
      </div>

      <el-alert v-if="!nativeBridgeAvailable" type="info" :closable="false" show-icon
        :title="t('pages.fontZoom.browserNoCapture')" :description="t('pages.fontZoom.hostCaptureRequired')" />
      <el-alert v-else-if="zoomError" type="error" :closable="false" show-icon :title="zoomError" />
      <el-empty v-else-if="!zoomEnabled" :description="t('pages.fontZoom.enableZoomHint')" :image-size="70" />

      <div v-else class="zoom-area">
        <img v-if="zoomImage" class="zoom-img" :src="`data:image/png;base64,${zoomImage}`" :alt="t('pages.fontZoom.zoomImage')" />
        <div class="zoom-grid">
          <div
            v-for="pixel in zoomPixels"
            :key="`${pixel.x}-${pixel.y}`"
            class="zoom-cell"
            :style="{ background: pixel.hex }"
            :title="pixel.hex"
            @click="pickColor(pixel.hex)"
          />
        </div>
        <div class="ruler">
          <span class="ruler-tick" v-for="i in ZOOM_GRID" :key="i" :style="{ width: `calc(100% / ${ZOOM_GRID})` }">
            {{ i === 1 ? '←' : i === ZOOM_GRID ? '→' : i % 4 === 0 ? '·' : '' }}
          </span>
        </div>
        <div class="hint">{{ t('pages.fontZoom.zoomAboveCursor') }} {{ ZOOM_GRID }}×{{ ZOOM_GRID }}{{ t('pages.fontZoom.zoomPixelGrid') }}{{ t('pages.fontZoom.rulerHint') }}
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.font-zoom {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.block {
  display: flex;
  flex-direction: column;
  min-height: 0;

  &:first-child {
    flex: 1;
  }

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
    flex: 1;
    min-height: 0;
    padding: 14px 16px;
  }
}

.block-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.block-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.block-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.row-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.flex-1 {
  flex: 1;
  min-width: 200px;
}

.w-180 {
  width: 180px;
}

.slider {
  width: 160px;
}

.slider-value {
  width: 46px;
  font-size: var(--yd-font-xs);
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.font-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
}

.font-row {
  display: flex;
  align-items: baseline;
  gap: 16px;
  padding: 8px 14px;
  cursor: copy;

  &.is-light {
    background: #fff;
    color: var(--el-text-color-primary);

    &:nth-child(odd) {
      background: var(--el-fill-color-lighter);
    }
  }

  &.is-dark {
    background: #1d1d1d;
    color: #e6e6e6;

    &:nth-child(odd) {
      background: #262626;
    }
  }

  &:hover {
    outline: 1px solid var(--el-color-primary-light-5);
  }
}

.font-name {
  flex-shrink: 0;
  width: 200px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.font-sample {
  flex: 1;
  min-width: 0;
  line-height: 1.5;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.zoom-area {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
  padding: 8px 0;
}

.zoom-img {
  image-rendering: pixelated;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
}

.zoom-grid {
  display: grid;
  grid-template-columns: repeat(v-bind(ZOOM_GRID), 22px);
  grid-auto-rows: 22px;
  gap: 1px;
  padding: 1px;
  background: var(--el-border-color);
  border-radius: 4px;
  overflow: hidden;
}

.zoom-cell {
  cursor: copy;

  &:hover {
    outline: 2px solid var(--el-color-primary);
    outline-offset: -2px;
  }
}

.ruler {
  display: flex;
  width: calc(22px * v-bind(ZOOM_GRID) + 5px);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  text-align: center;
  user-select: none;
}

.ruler-tick {
  border-right: 1px solid var(--el-border-color-lighter);
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
