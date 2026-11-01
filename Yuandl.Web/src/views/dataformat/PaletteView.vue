<script setup lang="ts">
/**
 * 调色板生成器 —— 纯前端。
 *
 * · 从主色派生两组颜色：**明度色阶**（50–900 组件梯度，500 = 主色本身）与
 *   **和谐配色**（互补 / 类似 / 三角 / 分裂互补 / 四角）。
 * · 颜色换算全部走 HSL：改色相不影响饱和度/明度，色阶只动 L 通道。
 * · 点击色块复制 HEX；右侧产物按 CSS 变量 / SCSS / Tailwind / JSON 四种口径输出。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-palette' })

const { t } = useI18n()

/** 主色（写进产物的初值） */
const MAIN_COLOR = '#409eff'

/** 色阶编号：编号越大越深，500 固定为主色 */
const SHADE_KEYS = [50, 100, 200, 300, 400, 500, 600, 700, 800, 900] as const

/** 色阶两端允许的明度边界 */
const LIGHTNESS_MIN = 8
const LIGHTNESS_MAX = 96

/** 和谐方案 */
type Scheme = 'complement' | 'analogous' | 'triadic' | 'split' | 'tetradic'

/** 主色 */
const mainColor = ref(MAIN_COLOR)
/** 当前和谐方案 */
const scheme = ref<Scheme>('complement')
/** 输出格式 */
const outputFormat = ref<'css' | 'scss' | 'tailwind' | 'json'>('css')

/* ------------------------------- 颜色换算 ------------------------------- */

interface Hsl {
  /** 色相 0-360 */
  h: number
  /** 饱和度 0-100 */
  s: number
  /** 明度 0-100 */
  l: number
}

/** 颜色值 → RGB 三元组（支持 #hex / rgb() / rgba()，el-color-picker 开 alpha 会回 rgba 串）；非法返回 null */
function parseColor(value: string): { r: number; g: number; b: number } | null {
  const hex = /^#?([0-9a-f]{6})$/i.exec(value.trim())
  if (hex) {
    const v = Number.parseInt(hex[1], 16)
    return { r: (v >> 16) & 0xff, g: (v >> 8) & 0xff, b: v & 0xff }
  }
  const rgb = /^rgba?\(([^)]+)\)$/i.exec(value.trim())
  if (rgb) {
    const parts = rgb[1].split(/[,/\s]+/).filter(Boolean)
    if (parts.length >= 3) {
      const [r, g, b] = parts.slice(0, 3).map((item) => Number.parseFloat(item))
      if ([r, g, b].every((n) => Number.isFinite(n) && n >= 0 && n <= 255)) {
        return { r, g, b }
      }
    }
  }
  return null
}

/** HEX / rgba() → HSL（非法输入返回中性灰） */
function hexToHsl(color: string): Hsl {
  const parsed = parseColor(color)
  if (!parsed) return { h: 0, s: 0, l: 50 }
  const { r, g, b } = parsed
  const rn = r / 255
  const gn = g / 255
  const bn = b / 255
  const max = Math.max(rn, gn, bn)
  const min = Math.min(rn, gn, bn)
  const l = (max + min) / 2
  if (max === min) return { h: 0, s: 0, l: Math.round(l * 100) }
  const d = max - min
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min)
  let h: number
  if (max === rn) h = ((gn - bn) / d + (gn < bn ? 6 : 0)) / 6
  else if (max === gn) h = ((bn - rn) / d + 2) / 6
  else h = ((rn - gn) / d + 4) / 6
  return { h: Math.round(h * 360), s: Math.round(s * 100), l: Math.round(l * 100) }
}

/** HSL → HEX */
function hslToHex({ h, s, l }: Hsl): string {
  const hue = ((h % 360) + 360) % 360
  const sat = Math.min(Math.max(s, 0), 100) / 100
  const lig = Math.min(Math.max(l, 0), 100) / 100
  const c = (1 - Math.abs(2 * lig - 1)) * sat
  const x = c * (1 - Math.abs(((hue / 60) % 2) - 1))
  const m = lig - c / 2
  const segment = Math.floor(hue / 60) % 6
  const table: Array<[number, number, number]> = [
    [c, x, 0], [x, c, 0], [0, c, x], [0, x, c], [x, 0, c], [c, 0, x],
  ]
  const [r, g, b] = table[segment].map((channel) => Math.round((channel + m) * 255))
  return `#${((1 << 24) | (r << 16) | (g << 8) | b).toString(16).slice(1)}`
}

/* ------------------------------- 派生颜色 ------------------------------- */

/** 基准 HSL */
const baseHsl = computed(() => hexToHsl(mainColor.value))

/**
 * 色阶明度梯：500 锚定主色自身明度，向两侧单调展开（浅→深严格递减）。
 * 固定绝对梯子（96…20）遇到极浅 / 极深的主色会在 500 处回跳（如主色 L=83 时
 * 400 比 500 还深）。这里上半段从 LIGHTNESS_MAX 线性降到主色 L，下半段从主色
 * L 线性降到 LIGHTNESS_MIN，保证任意主色都单调。
 */
function shadeLightness(mainL: number): number[] {
  const top = Math.min(LIGHTNESS_MAX, mainL + 44)
  const bottom = Math.max(LIGHTNESS_MIN, mainL - 44)
  // 50–400：从 top 均匀降到「主色上方一档」（5 档，不含 500 自身）
  const upper = Array.from({ length: 5 }, (_, i) => top - ((top - mainL) / 5) * i)
  // 600–900：从主色下方一档均匀降到 bottom（4 档）
  const lower = Array.from({ length: 4 }, (_, i) => mainL - ((mainL - bottom) / 4) * (i + 1))
  return [...upper, mainL, ...lower].map((l) => Math.round(Math.min(LIGHTNESS_MAX, Math.max(LIGHTNESS_MIN, l))))
}

/** 色阶列表：{ index, hex, light }，500 位固定用主色本身；light = 底色偏浅（配深字） */
const shades = computed(() => {
  const ladder = shadeLightness(baseHsl.value.l)
  return SHADE_KEYS.map((index, i) => ({
    index,
    hex: index === 500 ? normalizeHex(mainColor.value) : hslToHex({ ...baseHsl.value, l: ladder[i] }),
    light: (index === 500 ? baseHsl.value.l : ladder[i]) > 60,
  }))
})

/** 和谐方案定义：相对主色的色相偏移列表 */
const SCHEME_SHIFTS: Record<Scheme, number[]> = {
  complement: [180],
  analogous: [-30, 30],
  triadic: [120, 240],
  split: [150, 210],
  tetradic: [90, 180, 270],
}

/** 和谐色列表 */
const harmony = computed(() =>
  SCHEME_SHIFTS[scheme.value].map((shift, i) => ({
    shift,
    hex: hslToHex({ ...baseHsl.value, h: baseHsl.value.h + shift }),
    /** 输出键名（complement-1 之类） */
    key: `${scheme.value}-${i + 1}`,
  })),
)

/** 规范 HEX：解析 #hex / rgba() 后统一成 6 位小写 hex（透明度丢弃，调色板不产出透明色） */
function normalizeHex(value: string): string {
  const parsed = parseColor(value)
  if (!parsed) return MAIN_COLOR
  const { r, g, b } = parsed
  return `#${((1 << 24) | (r << 16) | (g << 8) | b).toString(16).slice(1).toLowerCase()}`
}

/* ------------------------------- 产物输出 ------------------------------- */

/** 产物代码块 */
const outputCode = computed(() => {
  const shadeLines = shades.value.map((s) => `${s.index}: '${s.hex}'`)
  const harmonyLines = harmony.value.map((c) => `${c.key}: '${c.hex}'`)
  switch (outputFormat.value) {
    case 'css':
      return [
        ':root {',
        '  /* 主色色阶 */',
        ...shades.value.map((s) => `  --color-${s.index}: ${s.hex};`),
        '  /* 和谐配色 */',
        ...harmony.value.map((c) => `  --color-${c.key}: ${c.hex};`),
        '}',
      ].join('\n')
    case 'scss':
      return [
        '// 主色色阶',
        ...shades.value.map((s) => `$color-${s.index}: ${s.hex};`),
        '',
        '// 和谐配色',
        ...harmony.value.map((c) => `$color-${c.key}: ${c.hex};`),
      ].join('\n')
    case 'tailwind':
      return [
        '// tailwind.config.js',
        'theme: {',
        '  extend: {',
        '    colors: {',
        '      brand: {',
        ...shadeLines.map((line) => `        ${line},`),
        '      },',
        '      harmony: {',
        ...harmonyLines.map((line) => `        ${line},`),
        '      },',
        '    },',
        '  },',
        '}',
      ].join('\n')
    case 'json':
    default:
      return JSON.stringify(
        {
          brand: Object.fromEntries(shades.value.map((s) => [String(s.index), s.hex])),
          harmony: Object.fromEntries(harmony.value.map((c) => [c.key, c.hex])),
        },
        null,
        2,
      )
  }
})

/** 代码区语言：JSON 走 json，其余按 css 高亮 */
const outputLanguage = computed(() => (outputFormat.value === 'json' ? ('json' as const) : ('css' as const)))

/** 复制整个产物 */
async function copyOutput(): Promise<void> {
  try {
    await navigator.clipboard.writeText(outputCode.value)
    ElMessage.success(t('pages.palette.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.palette.copyFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  }
}

/** 点击色块：复制 HEX */
async function copySwatch(hex: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(hex)
    ElMessage.success(t('pages.palette.copied', { value: hex }))
  } catch (error) {
    ElMessage.error(
      t('pages.palette.copyFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  }
}

/** 恢复默认 */
function reset(): void {
  mainColor.value = MAIN_COLOR
  scheme.value = 'complement'
  outputFormat.value = 'css'
}
</script>

<template>
  <div class="palette-page">
    <div class="workspace">
      <el-card shadow="never" class="panel preview-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.palette.shadesTitle') }}</span>
            <span class="section-hint">{{ t('pages.palette.shadesHint') }}</span>
          </div>
        </template>

        <div class="shade-strip">
          <button
            v-for="shade in shades"
            :key="shade.index"
            type="button"
            class="shade-swatch"
            :class="{ 'shade-swatch-main': shade.index === 500, 'shade-swatch-light': shade.light }"
            :style="{ background: shade.hex }"
            :title="shade.hex"
            @click="copySwatch(shade.hex)"
          >
            <span class="shade-index" :class="{ 'shade-index-main': shade.index === 500 }">{{ shade.index }}</span>
            <span class="shade-hex" :class="{ 'shade-hex-main': shade.index === 500 }">{{ shade.hex }}</span>
          </button>
        </div>

        <el-divider class="divider" />

        <div class="panel-header">
          <span class="panel-title">{{ t('pages.palette.schemeTitle') }}</span>
          <el-radio-group v-model="scheme">
            <el-radio-button value="complement">{{ t('pages.palette.schemeComplement') }}</el-radio-button>
            <el-radio-button value="analogous">{{ t('pages.palette.schemeAnalogous') }}</el-radio-button>
            <el-radio-button value="triadic">{{ t('pages.palette.schemeTriadic') }}</el-radio-button>
            <el-radio-button value="split">{{ t('pages.palette.schemeSplit') }}</el-radio-button>
            <el-radio-button value="tetradic">{{ t('pages.palette.schemeTetradic') }}</el-radio-button>
          </el-radio-group>
        </div>
        <div class="section-hint">{{ t('pages.palette.schemeHint') }}</div>

        <div class="harmony-row">
          <button
            v-for="color in harmony"
            :key="color.key"
            type="button"
            class="harmony-swatch"
            :style="{ background: color.hex }"
            :title="color.hex"
            @click="copySwatch(color.hex)"
          >
            <span class="shade-hex">{{ color.hex }}</span>
          </button>
        </div>

        <div class="code-header">
          <span class="panel-title">{{ t('pages.palette.codeTitle') }}</span>
          <el-button size="small" text :icon="CopyDocument" @click="copyOutput">{{ t('pages.palette.copy') }}</el-button>
        </div>
        <div class="code-body">
          <CodeEditor :model-value="outputCode" :language="outputLanguage" readonly />
        </div>
      </el-card>

      <el-card shadow="never" class="panel controls-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.palette.mainTitle') }}</span>
            <el-button size="small" :icon="RefreshLeft" @click="reset">{{ t('pages.palette.reset') }}</el-button>
          </div>
        </template>

        <div class="controls-body">
          <div class="section">
            <label class="field">
              <span class="field-label">{{ t('pages.palette.mainTitle') }}</span>
              <!-- 不开 show-alpha：调色板产物是纯色 hex，开了会把 v-model 变成 rgba() 串 -->
              <el-color-picker v-model="mainColor" size="default" />
              <code class="color-value">{{ normalizeHex(mainColor) }}</code>
            </label>
            <div class="section-hint">{{ t('pages.palette.mainHint') }}</div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.palette.outputTitle') }}</div>
            <el-radio-group v-model="outputFormat" size="small">
              <el-radio-button value="css">{{ t('pages.palette.formatCssVars') }}</el-radio-button>
              <el-radio-button value="scss">{{ t('pages.palette.formatScss') }}</el-radio-button>
              <el-radio-button value="tailwind">{{ t('pages.palette.formatTailwind') }}</el-radio-button>
              <el-radio-button value="json">{{ t('pages.palette.formatJson') }}</el-radio-button>
            </el-radio-group>
            <div class="section-hint">{{ t('pages.palette.shadesHint') }}</div>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.palette-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.workspace {
  display: grid;
  grid-template-columns: 1fr minmax(240px, 320px);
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
  flex-wrap: wrap;
  min-height: 24px;
}

.panel-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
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

// 色阶条：从浅到深铺满一行，浅色格配深字、深色格配浅字
.shade-strip {
  display: grid;
  grid-template-columns: repeat(10, 1fr);
  border-radius: 6px;
  overflow: hidden;
  border: 1px solid var(--el-border-color-lighter);
}

.shade-swatch {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: flex-end;
  gap: 2px;
  height: 88px;
  padding: 6px 2px;
  border: none;
  cursor: pointer;
  transition: transform 0.12s ease, box-shadow 0.12s ease;

  // 选中态跟随鼠标：hover 即高亮
  &:hover {
    transform: translateY(-3px);
    box-shadow: inset 0 0 0 2px var(--el-color-primary);
  }
}

// 底色偏浅的格子用深字，其余浅字（按实际明度判断，不按位置）
.shade-swatch-light .shade-index,
.shade-swatch-light .shade-hex {
  color: rgba(0, 0, 0, 0.62);
}

.shade-swatch:not(.shade-swatch-light) .shade-index,
.shade-swatch:not(.shade-swatch-light) .shade-hex {
  color: rgba(255, 255, 255, 0.85);
}

// 500 主色格：底部一条主色描边线做静态标记（不再固定高亮，选中态交给 hover）
.shade-swatch-main {
  box-shadow: inset 0 -3px 0 0 var(--el-color-primary);

  &:hover {
    box-shadow: inset 0 -3px 0 0 var(--el-color-primary), inset 0 0 0 2px var(--el-color-primary);
  }
}

.shade-index {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
}

.shade-hex {
  font-size: 10px;
  letter-spacing: 0.02em;
}

.harmony-row {
  display: flex;
  gap: 8px;
  margin: 12px 0 4px;
  flex-wrap: wrap;
}

.harmony-swatch {
  position: relative;
  display: flex;
  align-items: flex-end;
  width: 108px;
  height: 64px;
  padding: 6px 8px;
  border: none;
  border-radius: 6px;
  cursor: pointer;
  transition: transform 0.12s ease;

  &:hover {
    transform: translateY(-3px);
  }

  .shade-hex {
    color: rgba(255, 255, 255, 0.9);
  }
}

.code-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin: 14px 0 6px;
  flex-wrap: wrap;
}

.code-body {
  flex: 1;
  min-height: 140px;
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

.color-value {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.divider {
  margin: 6px 0;
}
</style>
