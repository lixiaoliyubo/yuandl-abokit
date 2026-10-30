<script setup lang="ts">
/**
 * WCAG 无障碍配色检查 —— 纯前端：算对比度、判 AA/AAA、模拟三种色觉、
 * 给出「把前景色调整到刚好达标」的建议色。
 *
 * 算法口径：WCAG 2.1 相对亮度（sRGB 先线性化，再按 0.2126/0.7152/0.0722 加权），
 * 对比度 = (L1 + 0.05) / (L2 + 0.05)，L1 为较亮的一方。
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { Check, Sort } from '@element-plus/icons-vue'

defineOptions({ name: 'debugging-a11y-color' })

const { t } = useI18n()

/** 前景 / 背景（统一以 #RRGGBB 大写存储，输入框允许用户手敲小写或省略 #） */
const fg = ref('#1F2937')
const bg = ref('#FFFFFF')
/** 输入框的临时文本：用户敲到一半（如 `#12`）不能直接写回颜色，否则会闪成黑色 */
const fgText = ref(fg.value)
const bgText = ref(bg.value)

/* -------------------------------------------------------------------------- */
/* 颜色与对比度                                                                */
/* -------------------------------------------------------------------------- */

/** #RRGGBB / #RGB → [r, g, b]（0–255）；非法输入返回 null */
function parseHex(input: string): [number, number, number] | null {
  const raw = input.trim().replace(/^#/, '')
  const hex = raw.length === 3 ? raw.split('').map((c) => c + c).join('') : raw
  if (!/^[0-9a-fA-F]{6}$/.test(hex)) {
    return null
  }
  return [
    parseInt(hex.slice(0, 2), 16),
    parseInt(hex.slice(2, 4), 16),
    parseInt(hex.slice(4, 6), 16),
  ]
}

/** [r, g, b] → #RRGGBB（大写） */
function toHex(rgb: [number, number, number]): string {
  return `#${rgb.map((v) => Math.round(Math.min(255, Math.max(0, v))).toString(16).padStart(2, '0')).join('')}`.toUpperCase()
}

/** 单通道线性化（WCAG 公式） */
function linearize(channel: number): number {
  const c = channel / 255
  return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4
}

/** 相对亮度（0–1） */
function luminance(rgb: [number, number, number]): number {
  const [r, g, b] = rgb.map(linearize)
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}

/** 两色对比度（1–21） */
function contrast(a: [number, number, number], b: [number, number, number]): number {
  const la = luminance(a)
  const lb = luminance(b)
  const light = Math.max(la, lb)
  const dark = Math.min(la, lb)
  return (light + 0.05) / (dark + 0.05)
}

/** 保留两位小数的对比度文本（模板里多处用，避免重复 toFixed） */
function ratioText(value: number): string {
  return value.toFixed(2)
}

const fgRgb = computed<[number, number, number]>(() => parseHex(fg.value) ?? [0, 0, 0])
const bgRgb = computed<[number, number, number]>(() => parseHex(bg.value) ?? [255, 255, 255])
const ratio = computed(() => contrast(fgRgb.value, bgRgb.value))

/** 三个判定项：普通文本 / 大号文本 / 界面组件 */
interface CheckRow {
  key: string
  labelKey: string
  aa: number
  aaa: number
  /** 该行是否参与 AAA 判定（界面组件只有 AA 要求） */
  withAAA: boolean
}

const ROWS: CheckRow[] = [
  { key: 'normal', labelKey: 'pages.a11yColor.normalText', aa: 4.5, aaa: 7, withAAA: true },
  { key: 'large', labelKey: 'pages.a11yColor.largeText', aa: 3, aaa: 4.5, withAAA: true },
  { key: 'ui', labelKey: 'pages.a11yColor.uiComponent', aa: 3, aaa: 0, withAAA: false },
]

/** 某一行是否达到指定等级 */
function passes(threshold: number): boolean {
  return ratio.value >= threshold
}

/* -------------------------------------------------------------------------- */
/* 色觉模拟                                                                    */
/* -------------------------------------------------------------------------- */

/**
 * 三种色觉缺失的近似矩阵（Viénot 1999 的 sRGB 简化版）。
 * 🔴 这是「大致感受」用的近似，不是医学诊断口径。
 */
const CVD_MATRICES: Record<string, number[][]> = {
  protanopia: [
    [0.567, 0.433, 0],
    [0.558, 0.442, 0],
    [0, 0.242, 0.758],
  ],
  deuteranopia: [
    [0.625, 0.375, 0],
    [0.7, 0.3, 0],
    [0, 0.3, 0.7],
  ],
  tritanopia: [
    [0.95, 0.05, 0],
    [0, 0.433, 0.567],
    [0, 0.475, 0.525],
  ],
}

/** 用指定矩阵变换颜色 */
function simulate(rgb: [number, number, number], matrix: number[][]): string {
  const out = matrix.map((row) => row[0] * rgb[0] + row[1] * rgb[1] + row[2] * rgb[2])
  return toHex([out[0], out[1], out[2]])
}

/** 四种观感（正常 + 三种缺失）下的前景/背景组合 */
const cvdViews = computed(() => {
  const list = [{ key: 'none', labelKey: 'pages.a11yColor.cvdNone', fg: fg.value, bg: bg.value }]
  for (const [key, matrix] of Object.entries(CVD_MATRICES)) {
    list.push({
      key,
      labelKey: `pages.a11yColor.cvd${key.charAt(0).toUpperCase()}${key.slice(1)}`,
      fg: simulate(fgRgb.value, matrix),
      bg: simulate(bgRgb.value, matrix),
    })
  }
  return list
})

/* -------------------------------------------------------------------------- */
/* 达标建议                                                                    */
/* -------------------------------------------------------------------------- */

/** RGB → HSL（h 0–360，s/l 0–1），用于按亮度搜索达标色 */
function rgbToHsl(rgb: [number, number, number]): [number, number, number] {
  const [r, g, b] = rgb.map((v) => v / 255)
  const max = Math.max(r, g, b)
  const min = Math.min(r, g, b)
  const l = (max + min) / 2
  if (max === min) {
    return [0, 0, l]
  }
  const d = max - min
  const s = l > 0.5 ? d / (2 - max - min) : d / (max + min)
  let h = 0
  if (max === r) {
    h = ((g - b) / d + (g < b ? 6 : 0)) / 6
  } else if (max === g) {
    h = ((b - r) / d + 2) / 6
  } else {
    h = ((r - g) / d + 4) / 6
  }
  return [h * 360, s, l]
}

/** HSL → RGB（h 0–360，s/l 0–1） */
function hslToRgb(h: number, s: number, l: number): [number, number, number] {
  const c = (1 - Math.abs(2 * l - 1)) * s
  const hp = h / 60
  const x = c * (1 - Math.abs((hp % 2) - 1))
  let rgb: [number, number, number] = [0, 0, 0]
  if (hp < 1) rgb = [c, x, 0]
  else if (hp < 2) rgb = [x, c, 0]
  else if (hp < 3) rgb = [0, c, x]
  else if (hp < 4) rgb = [0, x, c]
  else if (hp < 5) rgb = [x, 0, c]
  else rgb = [c, 0, x]
  const m = l - c / 2
  return [(rgb[0] + m) * 255, (rgb[1] + m) * 255, (rgb[2] + m) * 255]
}

/**
 * 搜索一个刚好达到 AA（4.5）的前景色：保持色相/饱和度，只调亮度。
 * 先试变暗、再试变亮（浅背景上通常变暗即可）；都找不到返回 null。
 */
function suggestForeground(): { hex: string; ratio: number } | null {
  const [h, s, l] = rgbToHsl(fgRgb.value)
  const toward = luminance(bgRgb.value) > 0.5 ? -1 : 1
  for (let step = 1; step <= 100; step++) {
    const next = Math.min(1, Math.max(0, l + (toward * step) / 100))
    const candidate = hslToRgb(h, s, next)
    const value = contrast(candidate, bgRgb.value)
    if (value >= 4.5) {
      return { hex: toHex(candidate), ratio: value }
    }
  }
  return null
}

const suggestion = computed(() => (ratio.value >= 4.5 ? null : suggestForeground()))

/** 采用建议色 */
function applySuggestion(): void {
  if (!suggestion.value) {
    return
  }
  fg.value = suggestion.value.hex
  fgText.value = suggestion.value.hex
}

/* -------------------------------------------------------------------------- */
/* 双向同步（选择器 ↔ 文本框）                                                  */
/* -------------------------------------------------------------------------- */

/** 选择器变化 → 文本框跟着变 */
watch(fg, (value) => {
  fgText.value = value
})
watch(bg, (value) => {
  bgText.value = value
})

/** 文本框输入：合法才写回颜色，非法保持原色（不打断用户输入过程） */
function commitFgText(): void {
  const parsed = parseHex(fgText.value)
  if (parsed) {
    fg.value = toHex(parsed)
  } else {
    fgText.value = fg.value
  }
}

/** 背景文本框提交 */
function commitBgText(): void {
  const parsed = parseHex(bgText.value)
  if (parsed) {
    bg.value = toHex(parsed)
  } else {
    bgText.value = bg.value
  }
}

/** 交换前景与背景 */
function swap(): void {
  const prevFg = fg.value
  fg.value = bg.value
  bg.value = prevFg
}

/** 复制结果摘要（给设计/前端沟通用） */
async function copySummary(): Promise<void> {
  const text = `${fg.value} on ${bg.value} → ${ratioText(ratio.value)}:1`
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.a11yColor.copied'))
}
</script>

<template>
  <div class="a11y-page">
    <el-card shadow="never">
      <div class="pickers">
        <div class="pick">
          <span class="lb">{{ t('pages.a11yColor.foreground') }}</span>
          <el-color-picker v-model="fg" size="small" />
          <el-input v-model="fgText" size="small" class="hex" @change="commitFgText" />
        </div>

        <el-button :icon="Sort" circle size="small" @click="swap" />

        <div class="pick">
          <span class="lb">{{ t('pages.a11yColor.background') }}</span>
          <el-color-picker v-model="bg" size="small" />
          <el-input v-model="bgText" size="small" class="hex" @change="commitBgText" />
        </div>

        <div class="ratio" @click="copySummary">
          <span class="num">{{ ratioText(ratio) }}:1</span>
          <span class="lb">{{ t('pages.a11yColor.ratio') }}</span>
        </div>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never">
        <template #header>{{ t('pages.a11yColor.previewTitle') }}</template>
        <div class="preview" :style="{ background: bg, color: fg }">
          <div class="sample-title">{{ t('pages.a11yColor.sampleTitle') }}</div>
          <div class="sample-body">{{ t('pages.a11yColor.sampleBody') }}</div>
          <div class="sample-large">{{ t('pages.a11yColor.sampleLarge') }}</div>
        </div>
        <div class="hint">{{ t('pages.a11yColor.disabledHint') }}</div>

        <div class="cvd-title">{{ t('pages.a11yColor.cvdTitle') }}</div>
        <div class="cvd-grid">
          <div v-for="v in cvdViews" :key="v.key" class="cvd-item">
            <div class="cvd-sample" :style="{ background: v.bg, color: v.fg }">
              {{ t('pages.a11yColor.cvdSample') }}
            </div>
            <span class="lb">{{ t(v.labelKey) }}</span>
          </div>
        </div>
      </el-card>

      <el-card shadow="never">
        <template #header>{{ t('pages.a11yColor.thresholdTitle') }}</template>
        <table class="check">
          <thead>
            <tr>
              <th>{{ t('pages.a11yColor.ratio') }}</th>
              <th>{{ t('pages.a11yColor.levelAA') }}</th>
              <th>{{ t('pages.a11yColor.levelAAA') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="row in ROWS" :key="row.key">
              <td>
                {{ t(row.labelKey) }}
                <span class="req">≥ {{ row.aa }}</span>
              </td>
              <td>
                <el-tag :type="passes(row.aa) ? 'success' : 'danger'" size="small">
                  {{ passes(row.aa) ? t('pages.a11yColor.pass') : t('pages.a11yColor.fail') }}
                </el-tag>
              </td>
              <td>
                <template v-if="row.withAAA">
                  <el-tag :type="passes(row.aaa) ? 'success' : 'danger'" size="small">
                    {{ passes(row.aaa) ? t('pages.a11yColor.pass') : t('pages.a11yColor.fail') }}
                  </el-tag>
                </template>
                <span v-else class="lb">—</span>
              </td>
            </tr>
          </tbody>
        </table>

        <div class="suggest">
          <div class="suggest-title">{{ t('pages.a11yColor.suggestTitle') }}</div>
          <div v-if="!suggestion" class="hint">{{ t('pages.a11yColor.suggestOk') }}</div>
          <template v-else>
            <div class="hint">
              {{ t('pages.a11yColor.suggestAction', { color: suggestion.hex, ratio: ratioText(suggestion.ratio) }) }}
            </div>
            <div class="suggest-row">
              <span class="chip" :style="{ background: suggestion.hex }" />
              <span class="mono">{{ suggestion.hex }}</span>
              <el-button link type="primary" size="small" :icon="Check" @click="applySuggestion">
                {{ t('pages.a11yColor.apply') }}
              </el-button>
            </div>
          </template>
        </div>

        <div class="tip">{{ t('pages.a11yColor.tip') }}</div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.a11y-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.pickers {
  display: flex;
  align-items: center;
  gap: 14px;
  flex-wrap: wrap;

  .pick {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .hex {
    width: 110px;

    :deep(.el-input__inner) {
      font-family: Consolas, monospace;
      text-transform: uppercase;
    }
  }

  .ratio {
    margin-left: auto;
    display: flex;
    align-items: baseline;
    gap: 6px;
    cursor: pointer;

    .num {
      font-family: Consolas, monospace;
      font-size: 20px;
      font-weight: 600;
      color: var(--el-text-color-primary);
    }
  }
}

.lb {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.main {
  display: grid;
  grid-template-columns: 1.2fr 1fr;
  gap: 12px;
  align-items: start;
}

.preview {
  padding: 18px;
  border-radius: 8px;
  border: 1px solid var(--el-border-color-lighter);

  .sample-title {
    font-size: 20px;
    font-weight: 600;
    margin-bottom: 8px;
  }

  .sample-body {
    font-size: 14px;
    line-height: 1.8;
  }

  .sample-large {
    margin-top: 10px;
    font-size: 24px;
  }
}

.hint {
  margin-top: 8px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.cvd-title {
  margin: 16px 0 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.cvd-grid {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 8px;

  .cvd-item {
    display: flex;
    flex-direction: column;
    gap: 4px;
    align-items: center;
  }

  .cvd-sample {
    width: 100%;
    padding: 10px 6px;
    text-align: center;
    font-size: 13px;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

.check {
  width: 100%;
  border-collapse: collapse;
  font-size: var(--yd-font-xs);

  th {
    text-align: left;
    font-weight: 500;
    color: var(--el-text-color-secondary);
    padding: 6px 8px;
    border-bottom: 1px solid var(--el-border-color-lighter);
  }

  td {
    padding: 8px;
    border-bottom: 1px solid var(--el-border-color-lighter);
    vertical-align: middle;
  }

  .req {
    margin-left: 6px;
    color: var(--el-text-color-placeholder);
  }
}

.suggest {
  margin-top: 16px;

  .suggest-title {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    margin-bottom: 6px;
  }

  .suggest-row {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .chip {
    width: 22px;
    height: 22px;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

.tip {
  margin-top: 14px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

@media (max-width: 1100px) {
  .main {
    grid-template-columns: 1fr;
  }
}
</style>
