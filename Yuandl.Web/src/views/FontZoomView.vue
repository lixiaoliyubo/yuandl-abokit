<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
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

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 字体预览                                                                     */
/* -------------------------------------------------------------------------- */

/** 预览样张（中英混排 + 数字 + 特殊符号，暴露字体的真实覆盖面） */
const DEFAULT_SAMPLE = '我是样张 The quick brown fox 0123456789 ￥@#&'
const sample = ref(DEFAULT_SAMPLE)
const fontSize = ref(16)
const fontWeight = ref<'normal' | 'bold'>('normal')
const fontFilter = ref('')
const previewBg = ref<'light' | 'dark'>('light')

/** 浏览器降级用的候选清单（宿主环境走 InstalledFontCollection，此列表只做兜底） */
const FALLBACK_FONTS = [
  'Microsoft YaHei UI', '微软雅黑', 'SimSun', '宋体', 'SimHei', '黑体', 'KaiTi', '楷体',
  'FangSong', '仿宋', 'DengXian', '等线', 'Segoe UI', 'Segoe UI Variable', 'Arial',
  'Consolas', 'Cascadia Code', 'Cascadia Mono', 'JetBrains Mono', 'Source Code Pro',
  'Microsoft YaHei Mono', 'Times New Roman', 'Calibri', 'Cambria', 'Georgia',
  'Courier New', 'Verdana', 'Tahoma', 'Impact', 'Comic Sans MS',
] as const

const systemFonts = ref<string[]>([])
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

async function loadFonts(): Promise<void> {
  fontsLoading.value = true
  fontSource.value = 'loading'
  try {
    if (nativeBridgeAvailable.value) {
      // 宿主走 InstalledFontCollection，全量、名字与控制面板一致
      const result = await hostApi.native.listInstalledFonts()
      const names = result.fonts.map((item) => item.name)
      systemFonts.value = names.length > 0 ? names : [...FALLBACK_FONTS]
      fontSource.value = names.length > 0 ? 'host' : 'fallback'
    } else {
      // 浏览器降级：本地探测哪些候选真实可用
      systemFonts.value = FALLBACK_FONTS.filter((item) => detectFontLocally(item))
      fontSource.value = 'fallback'
    }
  } catch (cause: unknown) {
    systemFonts.value = FALLBACK_FONTS.filter((item) => detectFontLocally(item))
    fontSource.value = 'fallback'
    console.warn('读取系统字体失败，使用浏览器降级方案', toMessage(cause))
  } finally {
    fontsLoading.value = false
  }
}

const filteredFonts = computed(() => {
  const keyword = fontFilter.value.trim().toLowerCase()
  if (!keyword) {
    return systemFonts.value
  }
  return systemFonts.value.filter((name) => name.toLowerCase().includes(keyword))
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
      zoomError.value = result.error || '抓屏失败'
    }
  } catch (cause: unknown) {
    zoomError.value = toMessage(cause)
  }
  zoomTimer = window.setTimeout(pollZoom, 100)
}

function toggleZoom(): void {
  zoomEnabled.value = !zoomEnabled.value
  if (zoomEnabled.value) {
    void pollZoom()
  } else if (zoomTimer !== null) {
    window.clearTimeout(zoomTimer)
    zoomTimer = null
  }
}

function pickColor(hex: string): void {
  pickedColor.value = hex
  void copyText(hex, '颜色值')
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
        <span class="block-title">字体预览</span>
        <span class="block-actions">
          <el-tag size="small" effect="plain">
            {{ fontsLoading ? '读取中…' : `${filteredFonts.length} 种字体` }}
          </el-tag>
          <el-button size="small" text @click="loadFonts">刷新</el-button>
          <el-button size="small" text @click="copyText(filteredFonts.join('\n'), '字体列表')">复制列表</el-button>
        </span>
      </div>

      <div class="row">
        <span class="row-label">样张</span>
        <el-input v-model="sample" class="flex-1" placeholder="要预览的文字" clearable />
        <el-button size="small" @click="sample = DEFAULT_SAMPLE">还原</el-button>
      </div>

      <div class="row">
        <span class="row-label">字号</span>
        <el-slider v-model="fontSize" :min="10" :max="42" :step="1" class="slider" />
        <span class="slider-value">{{ fontSize }}px</span>
        <span class="row-label">字重</span>
        <el-radio-group v-model="fontWeight" size="small">
          <el-radio-button value="normal">常规</el-radio-button>
          <el-radio-button value="bold">加粗</el-radio-button>
        </el-radio-group>
        <span class="row-label">底色</span>
        <el-radio-group v-model="previewBg" size="small">
          <el-radio-button value="light">浅</el-radio-button>
          <el-radio-button value="dark">深</el-radio-button>
        </el-radio-group>
        <el-input v-model="fontFilter" class="w-180" size="small" placeholder="按名称筛选" clearable />
      </div>

      <div class="font-list">
        <div
          v-for="name in filteredFonts"
          :key="name"
          class="font-row"
          :class="[`is-${previewBg}`]"
          @click="copyText(name, '字体名')"
        >
          <span class="font-name">{{ name }}</span>
          <span class="font-sample" :style="{ fontFamily: fontStack(name), fontSize: `${fontSize}px`, fontWeight }">
            {{ sample }}
          </span>
        </div>
        <el-empty v-if="!fontsLoading && filteredFonts.length === 0" description="没有匹配的字体" :image-size="70" />
      </div>

      <div class="hint">
        {{ fontSource === 'host' ? '字体列表来自宿主（InstalledFontCollection），与控制面板一致。' : '当前为浏览器降级模式，仅列出探测到可用的候选字体；宿主环境下会读取系统全量字体。' }}
        单击整行复制字体名。
      </div>
    </el-card>

    <el-card shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">屏幕放大镜标尺</span>
        <span class="block-actions">
          <el-switch v-model="zoomEnabled" active-text="开启" inactive-text="关闭" @change="toggleZoom" />
          <el-tag v-if="zoomInfo" size="small" effect="plain">光标 ({{ zoomInfo.x }}, {{ zoomInfo.y }})</el-tag>
          <el-button size="small" text :disabled="!pickedColor" @click="copyText(pickedColor, '颜色值')">
            {{ pickedColor || '尚未取色' }}
          </el-button>
        </span>
      </div>

      <el-alert v-if="!nativeBridgeAvailable" type="info" :closable="false" show-icon
        title="浏览器环境无法抓取屏幕像素" description="该功能依赖宿主抓屏（native.ReadScreenZoom），在应用内打开本页即可使用。" />
      <el-alert v-else-if="zoomError" type="error" :closable="false" show-icon :title="zoomError" />
      <el-empty v-else-if="!zoomEnabled" description="打开开关后，放大镜会跟随鼠标实时显示光标附近的像素" :image-size="70" />

      <div v-else class="zoom-area">
        <img v-if="zoomImage" class="zoom-img" :src="`data:image/png;base64,${zoomImage}`" alt="屏幕放大图" />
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
        <div class="hint">
          上方是光标附近 {{ ZOOM_GRID }}×{{ ZOOM_GRID }} 像素的放大视图，格子对应单个像素；
          单击任意格子复制该像素的颜色（十六进制）。标尺用于目测横跨几个像素。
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 11px;
  color: var(--el-text-color-placeholder);
  text-align: center;
  user-select: none;
}

.ruler-tick {
  border-right: 1px solid var(--el-border-color-lighter);
}

.hint {
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
