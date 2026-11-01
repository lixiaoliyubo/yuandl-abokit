<!--
  工具：text-shadow 生成器（菜单：数据格式）
  路由：/dataformat/text-shadow
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * 文字阴影生成器 —— 纯前端。
 *
 * 与 BoxShadowView（#58）同构：多层列表 + 预设 + 预览与产物同源。
 * 区别：text-shadow 没有内阴影与扩展半径，且阴影跟随文字轮廓。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, Delete, Plus, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-text-shadow' })

const { t } = useI18n()

/** 单层文字阴影 */
interface TextShadowLayer {
  /** 稳定 key（增删层时输入框状态不能串位） */
  id: number
  /** 水平偏移 */
  x: number
  /** 垂直偏移 */
  y: number
  /** 模糊半径 */
  blur: number
  /** 颜色（支持 alpha） */
  color: string
}

/** 自增 id（只用于列表 key） */
let nextLayerId = 2

/** 默认阴影色：写进产物的初值，不是页面配色 */
const DEFAULT_COLOR = 'rgba(0, 0, 0, 0.35)'

/** 阴影层列表（默认一层柔和投影） */
const layers = ref<TextShadowLayer[]>([{ id: 1, x: 0, y: 2, blur: 4, color: DEFAULT_COLOR }])

/** 预览文字内容 */
const text = ref('预览文字')
/** 字号 */
const fontSize = ref(32)
/** 字重 */
const bold = ref(true)
/** 文字颜色（空串 = 跟随主题） */
const textColor = ref('')
/** 预览背景色（空串 = 跟随主题的浅底） */
const stageBg = ref('')

/** 单层 CSS 片段 */
function layerCss(layer: TextShadowLayer): string {
  return [`${layer.x}px`, `${layer.y}px`, `${layer.blur}px`, layer.color].join(' ')
}

/** 整条 text-shadow 值 */
const shadowValue = computed(() => layers.value.map(layerCss).join(', '))

/** 预览容器样式 */
const stageStyle = computed(() => ({
  background: stageBg.value || 'var(--el-fill-color-lighter)',
}))

/** 预览文字样式（与产物同源） */
const textStyle = computed(() => ({
  textShadow: shadowValue.value,
  fontSize: `${fontSize.value}px`,
  fontWeight: bold.value ? '600' : '400',
  color: textColor.value || 'var(--el-text-color-primary)',
}))

/**
 * 产物 CSS 块。
 *
 * 🔴 必须带上 `color`：浮雕 / 镂空 / 荧光这类效果**依赖「文字颜色 = 背景颜色」**，
 *    只给 text-shadow 是复现不出来的（这是之前预设"看着不像"的根因）。
 *    背景单独给一条规则，因为背景属于容器而不是文字本身。
 */
const cssBlock = computed(() => {
  const lines = ['.preview-text {']
  if (textColor.value) lines.push(`  color: ${textColor.value};`)
  lines.push(`  text-shadow: ${shadowValue.value};`)
  lines.push('}')
  if (stageBg.value) {
    lines.push('')
    lines.push('/* 效果依赖这个底色，容器背景不能省 */')
    lines.push('.preview-stage {')
    lines.push(`  background: ${stageBg.value};`)
    lines.push('}')
  }
  return lines.join('\n')
})

/** 新增一层：沿用上一层的颜色，偏移错开一点方便辨认 */
function addLayer(): void {
  const last = layers.value[layers.value.length - 1]
  layers.value.push({
    id: nextLayerId,
    x: last ? last.x + 2 : 2,
    y: last ? last.y + 2 : 2,
    blur: last ? last.blur : 4,
    color: last?.color ?? DEFAULT_COLOR,
  })
  nextLayerId += 1
}

/** 删除指定层 */
function removeLayer(id: number): void {
  layers.value = layers.value.filter((layer) => layer.id !== id)
}

/**
 * 常用预设（38 种）。名字是界面文案走词条（key 即词条后缀，pages.textShadow.<key>），
 * 阴影层数据不翻译。id 由 applyPreset 统一分配。
 */
interface TextShadowPreset {
  /** 预设名词条后缀，页面拼成 `pages.textShadow.<key>` 显示 */
  key: string
  /** 该预设的阴影层（偏移/模糊单位为 px，`color` 为 CSS 颜色串） */
  layers: Array<{ x: number; y: number; blur: number; color: string }>
  /**
   * 预设自带的文字颜色 / 背景色。
   * 发光、浮雕、镂空这类效果**必须**配合特定底色才成立，只给 text-shadow 复现不出来。
   */
  textColor?: string
  /** 预设需要的背景色（CSS 颜色串）；不填表示沿用页面当前背景 */
  bg?: string
}

const PRESETS: TextShadowPreset[] = [
  // —— 基础投影（2D）——
  { key: 'presetSoft', layers: [{ x: 0, y: 2, blur: 4, color: 'rgba(0, 0, 0, 0.35)' }] },
  { key: 'presetHard', layers: [{ x: 4, y: 4, blur: 0, color: 'rgba(0, 0, 0, 0.85)' }] },
  { key: 'presetRetro', layers: [
    { x: 4, y: 4, blur: 0, color: 'rgba(255, 64, 129, 0.9)' },
    { x: 8, y: 8, blur: 0, color: 'rgba(64, 158, 255, 0.55)' },
  ] },
  // —— 描边 / 长阴影 ——
  { key: 'presetStroke', layers: [
    { x: 2, y: 0, blur: 0, color: 'rgba(0, 0, 0, 0.9)' },
    { x: -2, y: 0, blur: 0, color: 'rgba(0, 0, 0, 0.9)' },
    { x: 0, y: 2, blur: 0, color: 'rgba(0, 0, 0, 0.9)' },
    { x: 0, y: -2, blur: 0, color: 'rgba(0, 0, 0, 0.9)' },
  ] },
  { key: 'presetStrokeThick', layers: [
    { x: 3, y: 0, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: -3, y: 0, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: 0, y: 3, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: 0, y: -3, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: 2, y: 2, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: -2, y: 2, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: 2, y: -2, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: -2, y: -2, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
  ] },
  { key: 'presetLong', layers: [
    { x: 1, y: 1, blur: 0, color: 'rgba(0, 0, 0, 0.25)' },
    { x: 2, y: 2, blur: 0, color: 'rgba(0, 0, 0, 0.22)' },
    { x: 3, y: 3, blur: 0, color: 'rgba(0, 0, 0, 0.19)' },
    { x: 4, y: 4, blur: 0, color: 'rgba(0, 0, 0, 0.16)' },
    { x: 5, y: 5, blur: 0, color: 'rgba(0, 0, 0, 0.13)' },
    { x: 6, y: 6, blur: 0, color: 'rgba(0, 0, 0, 0.1)' },
  ] },
  { key: 'presetLongColor', layers: [
    { x: 1, y: 1, blur: 0, color: 'rgba(139, 92, 246, 0.9)' },
    { x: 2, y: 2, blur: 0, color: 'rgba(139, 92, 246, 0.8)' },
    { x: 3, y: 3, blur: 0, color: 'rgba(139, 92, 246, 0.7)' },
    { x: 4, y: 4, blur: 0, color: 'rgba(139, 92, 246, 0.6)' },
    { x: 5, y: 5, blur: 0, color: 'rgba(139, 92, 246, 0.5)' },
    { x: 6, y: 6, blur: 0, color: 'rgba(139, 92, 246, 0.4)' },
    { x: 7, y: 7, blur: 0, color: 'rgba(139, 92, 246, 0.3)' },
  ] },
  { key: 'presetRainbow', layers: [
    { x: 1, y: 1, blur: 0, color: 'rgba(255, 64, 64, 0.75)' },
    { x: 2, y: 2, blur: 0, color: 'rgba(255, 140, 0, 0.75)' },
    { x: 3, y: 3, blur: 0, color: 'rgba(255, 214, 0, 0.75)' },
    { x: 4, y: 4, blur: 0, color: 'rgba(0, 170, 80, 0.75)' },
    { x: 5, y: 5, blur: 0, color: 'rgba(0, 120, 255, 0.75)' },
    { x: 6, y: 6, blur: 0, color: 'rgba(140, 0, 220, 0.75)' },
  ] },
  // —— 3D / 立体 ——
  { key: 'preset3d', layers: [
    { x: 0, y: 1, blur: 0, color: 'rgba(0, 0, 0, 0.9)' },
    { x: 0, y: 2, blur: 0, color: 'rgba(0, 0, 0, 0.8)' },
    { x: 0, y: 3, blur: 0, color: 'rgba(0, 0, 0, 0.7)' },
    { x: 0, y: 4, blur: 0, color: 'rgba(0, 0, 0, 0.6)' },
    { x: 0, y: 6, blur: 8, color: 'rgba(0, 0, 0, 0.35)' },
  ] },
  { key: 'preset3dColor', layers: [
    { x: 0, y: 1, blur: 0, color: 'rgba(26, 60, 110, 0.95)' },
    { x: 0, y: 2, blur: 0, color: 'rgba(26, 60, 110, 0.85)' },
    { x: 0, y: 3, blur: 0, color: 'rgba(26, 60, 110, 0.75)' },
    { x: 0, y: 4, blur: 0, color: 'rgba(26, 60, 110, 0.65)' },
    { x: 0, y: 5, blur: 0, color: 'rgba(26, 60, 110, 0.55)' },
    { x: 0, y: 7, blur: 8, color: 'rgba(26, 60, 110, 0.35)' },
  ] },
  { key: 'presetComic', layers: [
    { x: 3, y: 3, blur: 0, color: 'rgba(0, 0, 0, 0.95)' },
    { x: 6, y: 6, blur: 0, color: 'rgba(255, 214, 0, 0.95)' },
  ] },
  // —— 霓虹 / 发光（都带深底，否则光晕在浅底上根本看不出来）——
  { key: 'presetNeon', bg: '#111827', textColor: '#ffffff', layers: [
    { x: 0, y: 0, blur: 6, color: 'rgba(255, 255, 255, 0.9)' },
    { x: 0, y: 0, blur: 18, color: 'rgba(64, 158, 255, 0.9)' },
    { x: 0, y: 0, blur: 42, color: 'rgba(64, 158, 255, 0.6)' },
  ] },
  { key: 'presetNeonPink', bg: '#14101a', textColor: '#ffffff', layers: [
    { x: 0, y: 0, blur: 3, color: 'rgba(255, 255, 255, 0.95)' },
    { x: 0, y: 0, blur: 8, color: 'rgba(255, 64, 160, 0.9)' },
    { x: 0, y: 0, blur: 22, color: 'rgba(255, 0, 128, 0.6)' },
    { x: 0, y: 0, blur: 40, color: 'rgba(255, 0, 128, 0.35)' },
  ] },
  { key: 'presetNeonPurple', bg: '#120e1c', textColor: '#ffffff', layers: [
    { x: 0, y: 0, blur: 3, color: 'rgba(255, 255, 255, 0.95)' },
    { x: 0, y: 0, blur: 10, color: 'rgba(179, 100, 255, 0.9)' },
    { x: 0, y: 0, blur: 24, color: 'rgba(120, 0, 220, 0.6)' },
    { x: 0, y: 0, blur: 44, color: 'rgba(120, 0, 220, 0.35)' },
  ] },
  { key: 'presetGlow', layers: [{ x: 0, y: 0, blur: 12, color: 'rgba(103, 194, 58, 0.85)' }] },
  { key: 'presetLightGlow', layers: [
    { x: 0, y: 0, blur: 2, color: 'rgba(255, 255, 255, 0.95)' },
    { x: 0, y: 0, blur: 10, color: 'rgba(255, 236, 170, 0.9)' },
    { x: 0, y: 0, blur: 26, color: 'rgba(255, 170, 64, 0.55)' },
  ] },
  { key: 'presetFrost', bg: '#0f2233', textColor: '#eaf6ff', layers: [
    { x: 0, y: 1, blur: 1, color: 'rgba(255, 255, 255, 0.95)' },
    { x: 0, y: 0, blur: 6, color: 'rgba(160, 220, 255, 0.8)' },
    { x: 0, y: 0, blur: 16, color: 'rgba(64, 158, 255, 0.5)' },
  ] },
  // —— 火焰 / 烟雾 ——
  { key: 'presetFlame', bg: '#140a05', textColor: '#fff1c9', layers: [
    { x: 0, y: 1, blur: 2, color: 'rgba(255, 235, 59, 0.95)' },
    { x: 0, y: 3, blur: 4, color: 'rgba(255, 160, 0, 0.85)' },
    { x: 0, y: 6, blur: 8, color: 'rgba(255, 69, 0, 0.7)' },
    { x: 0, y: 12, blur: 16, color: 'rgba(200, 32, 0, 0.5)' },
  ] },
  { key: 'presetSmoky', layers: [
    { x: 2, y: 2, blur: 6, color: 'rgba(120, 120, 120, 0.5)' },
    { x: 6, y: 6, blur: 18, color: 'rgba(90, 90, 90, 0.35)' },
    { x: 12, y: 12, blur: 32, color: 'rgba(60, 60, 60, 0.2)' },
  ] },
  // —— 压印 / 浮雕 / 重影 ——
  { key: 'presetLetterpress', layers: [
    { x: 0, y: 1, blur: 0, color: 'rgba(255, 255, 255, 0.7)' },
    { x: 0, y: -1, blur: 1, color: 'rgba(0, 0, 0, 0.5)' },
  ] },
  { key: 'presetEmboss', layers: [
    { x: -1, y: -1, blur: 0, color: 'rgba(255, 255, 255, 0.85)' },
    { x: 1, y: 1, blur: 0, color: 'rgba(0, 0, 0, 0.6)' },
  ] },
  { key: 'presetCyberpunk', bg: '#0b0f1a', textColor: '#ffffff', layers: [
    { x: -2, y: 0, blur: 0, color: 'rgba(0, 229, 255, 0.9)' },
    { x: 2, y: 0, blur: 0, color: 'rgba(255, 0, 128, 0.9)' },
    { x: 0, y: 0, blur: 8, color: 'rgba(0, 229, 255, 0.4)' },
  ] },
  { key: 'presetGhost', layers: [
    { x: 6, y: 6, blur: 10, color: 'rgba(64, 158, 255, 0.35)' },
    { x: 12, y: 12, blur: 20, color: 'rgba(64, 158, 255, 0.2)' },
  ] },
  // —— 参考社区经典合集补充（segmentfault 2480757 / cnblogs 11199631）——
  { key: 'preset3dDeep', layers: [
    { x: 0, y: 1, blur: 0, color: 'rgba(30, 41, 59, 0.95)' },
    { x: 0, y: 2, blur: 0, color: 'rgba(30, 41, 59, 0.94)' },
    { x: 0, y: 3, blur: 0, color: 'rgba(30, 41, 59, 0.93)' },
    { x: 0, y: 4, blur: 0, color: 'rgba(30, 41, 59, 0.92)' },
    { x: 0, y: 5, blur: 0, color: 'rgba(30, 41, 59, 0.91)' },
    { x: 0, y: 6, blur: 0, color: 'rgba(30, 41, 59, 0.9)' },
    { x: 0, y: 7, blur: 0, color: 'rgba(30, 41, 59, 0.89)' },
    { x: 0, y: 8, blur: 0, color: 'rgba(30, 41, 59, 0.88)' },
    { x: 0, y: 9, blur: 0, color: 'rgba(30, 41, 59, 0.87)' },
    { x: 0, y: 10, blur: 0, color: 'rgba(30, 41, 59, 0.86)' },
    { x: 0, y: 13, blur: 10, color: 'rgba(30, 41, 59, 0.4)' },
  ] },
  { key: 'presetReflection', layers: [
    { x: 0, y: 18, blur: 12, color: 'rgba(64, 158, 255, 0.35)' },
    { x: 0, y: 26, blur: 18, color: 'rgba(64, 158, 255, 0.15)' },
  ] },
  { key: 'presetNewsprint', layers: [
    { x: 3, y: 3, blur: 0, color: 'rgba(0, 0, 0, 0.85)' },
    { x: 6, y: 6, blur: 0, color: 'rgba(0, 0, 0, 0.25)' },
  ] },
  { key: 'presetEngraveDeep', layers: [
    { x: 0, y: -1, blur: 1, color: 'rgba(0, 0, 0, 0.7)' },
    { x: 0, y: 1, blur: 1, color: 'rgba(255, 255, 255, 0.85)' },
  ] },
  { key: 'presetChalk', layers: [
    { x: 0, y: 0, blur: 1, color: 'rgba(255, 255, 255, 0.9)' },
    { x: 0, y: 0, blur: 4, color: 'rgba(255, 255, 255, 0.4)' },
  ] },
  { key: 'presetGold', layers: [
    { x: 0, y: 1, blur: 1, color: 'rgba(255, 215, 0, 0.9)' },
    { x: 0, y: 2, blur: 6, color: 'rgba(255, 140, 0, 0.6)' },
    { x: 0, y: 4, blur: 14, color: 'rgba(255, 69, 0, 0.35)' },
  ] },
  { key: 'presetFadeTrail', layers: [
    { x: 4, y: 0, blur: 0, color: 'rgba(64, 158, 255, 0.5)' },
    { x: 8, y: 0, blur: 0, color: 'rgba(64, 158, 255, 0.35)' },
    { x: 12, y: 0, blur: 0, color: 'rgba(64, 158, 255, 0.22)' },
    { x: 16, y: 0, blur: 0, color: 'rgba(64, 158, 255, 0.1)' },
  ] },
  // —— 参考文章中的经典样例（segmentfault 2480757 / cnblogs 11199631）——
  // Twin shadow：白芯 + 深灰外环 + 暗红过渡，必须配深底
  { key: 'presetTwinNeon', bg: '#222222', textColor: '#ffffff', layers: [
    { x: 0, y: 0, blur: 2, color: 'rgba(255, 255, 255, 1)' },
    { x: 0, y: 0, blur: 6, color: 'rgba(255, 255, 255, 0.55)' },
    { x: 2, y: 0, blur: 3, color: 'rgba(34, 34, 34, 0.95)' },
    { x: 3, y: 0, blur: 5, color: 'rgba(153, 51, 51, 0.9)' },
    { x: 5, y: 0, blur: 10, color: 'rgba(34, 34, 34, 0.9)' },
    { x: 6, y: 0, blur: 14, color: 'rgba(85, 51, 51, 0.8)' },
  ] },
  // Rainbow：六层彩色光晕，逐层加大模糊模拟扩散
  { key: 'presetRainbowRing', bg: '#111111', textColor: '#ffffff', layers: [
    { x: 0, y: 0, blur: 2, color: 'rgba(255, 255, 0, 0.95)' },
    { x: 0, y: 0, blur: 7, color: 'rgba(255, 165, 0, 0.9)' },
    { x: 0, y: 0, blur: 12, color: 'rgba(255, 0, 0, 0.85)' },
    { x: 0, y: 0, blur: 17, color: 'rgba(0, 255, 0, 0.7)' },
    { x: 0, y: 0, blur: 22, color: 'rgba(0, 0, 255, 0.6)' },
    { x: 0, y: 0, blur: 27, color: 'rgba(238, 130, 238, 0.5)' },
  ] },
  // 经典 3D：六层阶梯 + 1px 微模糊，灰阶递进
  { key: 'preset3dClassic', bg: '#333333', textColor: '#ffffff', layers: [
    { x: 0, y: 0, blur: 1, color: 'rgba(153, 153, 153, 0.9)' },
    { x: 1, y: 1, blur: 1, color: 'rgba(136, 136, 136, 0.95)' },
    { x: 2, y: 2, blur: 1, color: 'rgba(119, 119, 119, 0.95)' },
    { x: 3, y: 3, blur: 1, color: 'rgba(102, 102, 102, 0.95)' },
    { x: 4, y: 4, blur: 1, color: 'rgba(85, 85, 85, 0.95)' },
    { x: 5, y: 5, blur: 1, color: 'rgba(68, 68, 68, 0.95)' },
  ] },
  // Retro / Vintage：白色错位 + 深灰错位两层
  { key: 'presetRetroPrint', layers: [
    { x: 2, y: 2, blur: 0, color: '#ffffff' },
    { x: 3, y: 3, blur: 0, color: '#666666' },
  ] },
  // Letter-press（深底版）：只靠一层柔和下阴影压在深灰底上
  { key: 'presetLetterpressDark', bg: '#333333', textColor: '#dcdcdc', layers: [
    { x: 0, y: 2, blur: 3, color: '#555555' },
  ] },
  // 浮雕（凸起）：文字色 = 背景色，左上白光 + 右下黑影
  { key: 'presetEmbossLight', bg: '#dddddd', textColor: '#dddddd', layers: [
    { x: -1, y: -1, blur: 1, color: 'rgba(255, 255, 255, 0.95)' },
    { x: 1, y: 1, blur: 1, color: 'rgba(0, 0, 0, 0.55)' },
  ] },
  // 镂空（凹陷）：光暗方向反过来，看起来像压在底色里
  { key: 'presetHollow', bg: '#dddddd', textColor: '#d2d2d2', layers: [
    { x: 1, y: 1, blur: 1, color: 'rgba(255, 255, 255, 0.95)' },
    { x: -1, y: -1, blur: 1, color: 'rgba(0, 0, 0, 0.5)' },
  ] },
  // 荧光：白芯 + 青绿多层光晕
  { key: 'presetFluorescent', bg: '#0d1512', textColor: '#eafff5', layers: [
    { x: 0, y: 0, blur: 2, color: 'rgba(255, 255, 255, 0.95)' },
    { x: 0, y: 0, blur: 6, color: 'rgba(124, 255, 178, 0.9)' },
    { x: 0, y: 0, blur: 14, color: 'rgba(60, 255, 160, 0.7)' },
    { x: 0, y: 0, blur: 26, color: 'rgba(0, 255, 140, 0.4)' },
  ] },
]

/** 当前选中的预设 key（el-select 的 v-model，保持显示便于滚轮连续切换） */
const presetKey = ref('')

/** 应用预设：同步设置文字颜色与背景色（预设没带的回到跟随主题） */
function applyPreset(preset: TextShadowPreset): void {
  layers.value = preset.layers.map((layer) => {
    const copy = { ...layer, id: nextLayerId }
    nextLayerId += 1
    return copy
  })
  textColor.value = preset.textColor ?? ''
  stageBg.value = preset.bg ?? ''
}

/** 下拉选中预设：应用并保持选中态显示 */
function onPresetChange(key: string): void {
  const preset = PRESETS.find((item) => item.key === key)
  if (preset) applyPreset(preset)
}

/** 滚轮在预设下拉上滚动时同步切换预设（上滚上一个 / 下滚下一个，循环） */
function onPresetWheel(event: WheelEvent): void {
  const delta = event.deltaY > 0 ? 1 : -1
  const current = PRESETS.findIndex((item) => item.key === presetKey.value)
  const next = (current + delta + PRESETS.length) % PRESETS.length
  presetKey.value = PRESETS[next].key
  applyPreset(PRESETS[next])
}

/** 恢复初始参数 */
function reset(): void {
  layers.value = [{ id: nextLayerId, x: 0, y: 2, blur: 4, color: DEFAULT_COLOR }]
  nextLayerId += 1
  text.value = '预览文字'
  fontSize.value = 32
  bold.value = true
  textColor.value = ''
  stageBg.value = ''
  presetKey.value = ''
}

/** 复制 CSS */
async function copyCss(): Promise<void> {
  try {
    await navigator.clipboard.writeText(cssBlock.value)
    ElMessage.success(t('pages.textShadow.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.textShadow.copyFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  }
}
</script>

<template>
  <div class="tshadow-page">
    <div class="workspace">
      <el-card shadow="never" class="panel preview-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.textShadow.previewTitle') }}</span>
          </div>
        </template>

        <div class="preview-stage" :style="stageStyle">
          <span class="preview-text" :style="textStyle">{{ text }}</span>
        </div>

        <div class="code-header">
          <span class="panel-title">{{ t('pages.textShadow.codeTitle') }}</span>
          <el-button size="small" text :icon="CopyDocument" @click="copyCss">{{ t('pages.textShadow.copy') }}</el-button>
        </div>
        <div class="code-body">
          <CodeEditor :model-value="cssBlock" language="css" readonly />
        </div>
      </el-card>

      <el-card shadow="never" class="panel controls-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.textShadow.shadowTitle') }}</span>
            <div class="header-actions">
              <el-button size="small" :icon="RefreshLeft" @click="reset">{{ t('pages.textShadow.reset') }}</el-button>
              <el-button size="small" :icon="Plus" @click="addLayer">{{ t('pages.textShadow.addLayer') }}</el-button>
            </div>
          </div>
        </template>

        <div class="controls-body">
          <div class="section">
            <div class="section-hint">{{ t('pages.textShadow.shadowHint') }}</div>
            <div class="preset-row">
              <span class="preset-label">{{ t('pages.textShadow.presetTitle') }}</span>
              <el-select
                v-model="presetKey"
                class="preset-select"
                filterable
                :placeholder="t('pages.textShadow.presetPick')"
                @change="onPresetChange"
                @wheel.prevent="onPresetWheel"
              >
                <el-option
                  v-for="preset in PRESETS"
                  :key="preset.key"
                  :label="t(`pages.textShadow.${preset.key}`)"
                  :value="preset.key"
                />
              </el-select>
            </div>

            <el-empty
              v-if="layers.length === 0"
              :description="t('pages.textShadow.addLayer')"
              :image-size="60"
              class="layer-empty"
            />

            <div v-for="(layer, index) in layers" :key="layer.id" class="layer">
              <div class="layer-header">
                <span class="layer-title">{{ t('pages.textShadow.layer', { index: index + 1 }) }}</span>
                <el-button
                  class="layer-remove"
                  size="small"
                  text
                  type="danger"
                  :icon="Delete"
                  @click="removeLayer(layer.id)"
                >
                  {{ t('pages.textShadow.removeLayer') }}
                </el-button>
              </div>

              <div class="layer-grid">
                <label class="field">
                  <span class="field-label">{{ t('pages.textShadow.offsetX') }}</span>
                  <el-input-number v-model="layer.x" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.textShadow.offsetY') }}</span>
                  <el-input-number v-model="layer.y" :step="1" controls-position="right" />
                </label>
                <label class="field">
                  <span class="field-label">{{ t('pages.textShadow.blur') }}</span>
                  <el-input-number v-model="layer.blur" :min="0" :step="1" controls-position="right" />
                </label>
                <label class="field field-color">
                  <span class="field-label">{{ t('pages.textShadow.color') }}</span>
                  <el-color-picker v-model="layer.color" show-alpha />
                </label>
              </div>
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.textShadow.textTitle') }}</div>
            <label class="field">
              <span class="field-label">{{ t('pages.textShadow.textContent') }}</span>
              <el-input v-model="text" :maxlength="40" />
            </label>
            <label class="field">
              <span class="field-label">{{ t('pages.textShadow.fontSize') }}</span>
              <el-slider v-model="fontSize" :min="14" :max="72" show-input />
            </label>
            <label class="field">
              <span class="field-label">{{ t('pages.textShadow.fontWeight') }}</span>
              <el-switch
                v-model="bold"
                :active-text="t('pages.textShadow.weightBold')"
                :inactive-text="t('pages.textShadow.weightNormal')"
              />
            </label>
            <label class="field">
              <span class="field-label">{{ t('pages.textShadow.textColor') }}</span>
              <el-color-picker v-model="textColor" />
            </label>
            <label class="field">
              <span class="field-label">{{ t('pages.textShadow.stageBg') }}</span>
              <el-color-picker v-model="stageBg" show-alpha />
            </label>
            <div class="field-hint">{{ t('pages.textShadow.colorHint') }}</div>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.tshadow-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.workspace {
  display: grid;
  grid-template-columns: minmax(380px, 480px) 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.panel-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.header-actions {
  display: flex;
  gap: 8px;
}

.preview-stage {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 200px;
  padding: 24px;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-lighter);
}

.preview-text {
  color: var(--el-text-color-primary);
  transition: text-shadow 0.15s ease;
}

.code-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin: 14px 0 6px;
}

.code-body {
  flex: 1;
  min-height: 120px;
  min-width: 0;
  display: flex;
}

.controls-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding-right: 4px;
}

.section {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.section-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.section-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.preset-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.preset-select {
  flex: 1;
  min-width: 0;

  // 预设下拉美化：默认高度（不用 small）、圆角、浅底 hover；
  // 焦点态去掉 EP 默认的蓝色描边框，改为中性深描边 + 浅底做轻量指示
  :deep(.el-select__wrapper) {
    border-radius: 6px;
    outline: none;
    transition: box-shadow 0.15s ease, background-color 0.15s ease;

    &:hover {
      background-color: var(--el-fill-color-lighter);
    }

    &.is-focused {
      box-shadow: 0 0 0 1px var(--el-border-color-darker) inset;
      background-color: var(--el-fill-color-light);
    }
  }
}

.preset-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.layer {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--ydl-surface);
}

.layer-header {
  display: flex;
  align-items: center;
  gap: 12px;
}

.layer-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.layer-remove {
  margin-left: auto;
}

.layer-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: 8px 16px;
}

.layer-empty {
  padding: 12px 0;
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: var(--ydl-font-xs);
}

.field-label {
  flex-shrink: 0;
  width: 66px;
  color: var(--el-text-color-secondary);
}

.field-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.field-color {
  min-width: 120px;
}

.field :deep(.el-slider) {
  flex: 1;
  min-width: 0;
}

.divider {
  margin: 6px 0;
}
</style>
