<script setup lang="ts">
/**
 * 取色工具的调色板编辑器
 * ----------------------------------------------------------------------------
 * 布局是一条 **50px 宽的竖条**，从上到下：相近色 ×2、当前色（点开细节浮层）、相近色 ×2。
 * 细节浮层里有 H/S/V 三条渐变滑块 + RGB 三个数字框 + HEX 输入框 + "选择"按钮；
 * 关闭浮层（不点"选择"）回滚到打开前的颜色。
 *
 * ## 事件防级联
 * `ignoreHex` / `ignoreRGB` 两个标志挡住「程序赋值 → TextChanged/ValueChanged 再进来」的
 * 事件级联（Vue 里程序改 ref 不会触发 `@input`，级联主要来自用户输入回写）。
 *
 * ## 行为说明
 * 1. 数字框按"该框文本的最近一次合法解析"即时提交（不要求回车/失焦）——
 *    连续输入再操作其它框不会拿到过期值，且无回跳。
 * 2. 展示色滞后滑块一个增量事件（1/289 量级，不可感知），逐行转录保留。
 * 3. Flyout（Placement=Top）→ `el-popover`（placement=right-start）：宿主窗口左缘
 *    放不下向上弹的 340px 浮层，属容器适配。
 */

import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'

import {
  HEX_INPUT_PATTERN,
  colorToHex,
  colorToHexKeepingHash,
  colorVariations,
  convertToHSV,
  formatHexColorString,
  parseColorConverterHex,
  readByteFromInput,
  rgbFromHSV,
  hueSpectrum,
  type Rgb,
} from '@/utils/colorFormats'
import { Select } from '@element-plus/icons-vue'

/**
 * 🔴 本组件只被 `ColorPickerView` 使用，文案走同一份词条
 *    （`locales/pages/colorPicker.ts` 的 `colorPicker` 命名空间）。
 */
const { t } = useI18n()

/** 三条滑块的最大值（原样保留的 289，约 17²，疑似为像素对齐） */
const SLIDER_MAX = 289

const props = defineProps<{ color: Rgb }>()
const emit = defineEmits<{ (e: 'confirm', color: Rgb): void }>()

/* -------------------------------------------------------------------------- */
/* 状态字段                                                                    */
/* -------------------------------------------------------------------------- */

/** 当前 HSV 状态（初值 360/1/1） */
const currH = ref(360)
const currS = ref(1)
const currV = ref(1)

/** 三条滑块的位置 */
const huePos = ref(0)
const satPos = ref(0)
const valPos = ref(0)

/** 浮层内文本框（旧 `HexCode` / `R/G/BNumberBox` 的 Text 与"已提交值"） */
const hexText = ref('')
const rText = ref('0')
const gText = ref('0')
const bText = ref('0')
const rValid = ref(0)
const gValid = ref(0)
const bValid = ref(0)

let ignoreHex = false
let ignoreRGB = false

/** 打开浮层前的颜色（旧 `_originalColor`）与浮层内探索中的颜色（旧 `_currentColor`） */
const originalColor = ref<Rgb>({ a: 255, r: 0, g: 0, b: 0 })
const currentColor = ref<Rgb>({ a: 255, r: 0, g: 0, b: 0 })

/** 细节浮层（旧 `DetailsFlyout`）；打开期间当前色按钮禁用（旧 `CurrentColorButton.IsEnabled`） */
const detailsOpen = ref(false)

/** 4 个相近色色块（旧由 `SetColorVariationsForCurrentColor` 写按钮背景） */
const variations = ref<[Rgb, Rgb, Rgb, Rgb]>([
  { a: 255, r: 0, g: 0, b: 0 },
  { a: 255, r: 0, g: 0, b: 0 },
  { a: 255, r: 0, g: 0, b: 0 },
  { a: 255, r: 0, g: 0, b: 0 },
])

/* -------------------------------------------------------------------------- */
/* 渐变（CSS 化的旧 LinearGradientBrush）                                       */
/* -------------------------------------------------------------------------- */

/** 色相彩虹：`UpdateHueGradient` 的 7 个色标，位置 `i * 0.16`（末档 96%，余下由末色延伸） */
const hueRainbowCss = computed(() => {
  const stops = hueSpectrum(currS.value, currV.value)
  return stops
    .map((c, i) => `rgb(${c[0]},${c[1]},${c[2]}) ${(i * 16).toFixed(0)}%`)
    .join(', ')
})

/** 饱和度滑块背景：`SaturationStart/StopColor` —— 由 `UpdateHueColorGradient` / `UpdateValueColorGradient` 维护 */
const satGradientCss = computed(() => {
  const start = rgbFromHSV(currH.value, 0, currV.value)
  const stop = rgbFromHSV(currH.value, 1, currV.value)
  return `linear-gradient(to right, rgb(${start.join(',')}), rgb(${stop.join(',')}))`
})

/** 明度滑块背景：`ValueStart/StopColor` —— 由 `UpdateHueColorGradient` / `UpdateSaturationColorGradient` 维护 */
const valGradientCss = computed(() => {
  const start = rgbFromHSV(currH.value, currS.value, 0)
  const stop = rgbFromHSV(currH.value, currS.value, 1)
  return `linear-gradient(to right, rgb(${start.join(',')}), rgb(${stop.join(',')}))`
})

/* -------------------------------------------------------------------------- */
/* 旧私有方法的转录                                                            */
/* -------------------------------------------------------------------------- */

/** `UpdateHueColorGradient(posX)`：只写色相状态与另外两条滑块的渐变色（不刷新彩虹） */
function updateHueColorGradient(posX: number): void {
  huePos.value = posX
  currH.value = (posX / SLIDER_MAX) * 360

  // 饱和度/明度渐变色由 computed 依 currH/currS/currV 推导，终态一致
}

/** `UpdateSaturationColorGradient(posX)`：`_currS = posX / HueGradientSlider.Maximum`（旧引用的是色相滑块的 Maximum，同为 289） */
function updateSaturationColorGradient(posX: number): void {
  satPos.value = posX
  currS.value = posX / SLIDER_MAX
  // 彩虹渐变由 computed 依 currS/currV 推导
}

/** `UpdateValueColorGradient(posX)` */
function updateValueColorGradient(posX: number): void {
  valPos.value = posX
  currV.value = posX / SLIDER_MAX
}

/** `UpdateTextBoxesAndCurrentColor(color)` */
function updateTextBoxesAndCurrentColor(color: Rgb): void {
  if (!ignoreHex) {
    // 第二参用于保留用户手敲的 `#`
    hexText.value = colorToHexKeepingHash(color, hexText.value)
  }
  if (!ignoreRGB) {
    rText.value = String(color.r)
    gText.value = String(color.g)
    bText.value = String(color.b)
    rValid.value = color.r
    gValid.value = color.g
    bValid.value = color.b
  }
  currentColor.value = color
}

/**
 * `SetColorFromTextBoxes(color)`：从颜色反推三条滑块位置 + 刷新文本。
 * 注意传入的 color 走 `FromArgb(R,G,B)`，alpha 恒 255。
 */
function setColorFromTextBoxes(color: Rgb): void {
  const [hue, saturation, value] = convertToHSV(color)
  updateHueColorGradient((hue / 360) * SLIDER_MAX)
  updateSaturationColorGradient(saturation * SLIDER_MAX)
  updateValueColorGradient(value * SLIDER_MAX)
  updateTextBoxesAndCurrentColor({ a: 255, r: color.r, g: color.g, b: color.b })
}

/* -------------------------------------------------------------------------- */
/* 滑块 / 文本框事件                                                            */
/* -------------------------------------------------------------------------- */

/**
 * 滑块拖动（旧 `*_ValueChanged`）。
 * 🔴 色值在更新 `curr*` **之前**计算 —— 展示色滞后一个增量事件（见文件头差异 #2）。
 */
function onHueSliderInput(pos: number): void {
  const rgb = rgbFromHSV(currH.value, currS.value, currV.value)
  const color: Rgb = { a: 255, r: rgb[0], g: rgb[1], b: rgb[2] }
  updateHueColorGradient(pos)
  updateTextBoxesAndCurrentColor(color)
  variations.value = colorVariations(color)
}

/** 响应饱和度滑块输入事件。 */
function onSaturationSliderInput(pos: number): void {
  const rgb = rgbFromHSV(currH.value, currS.value, currV.value)
  const color: Rgb = { a: 255, r: rgb[0], g: rgb[1], b: rgb[2] }
  updateSaturationColorGradient(pos)
  updateTextBoxesAndCurrentColor(color)
  variations.value = colorVariations(color)
}

/** 响应值滑块输入事件。 */
function onValueSliderInput(pos: number): void {
  const rgb = rgbFromHSV(currH.value, currS.value, currV.value)
  const color: Rgb = { a: 255, r: rgb[0], g: rgb[1], b: rgb[2] }
  updateValueColorGradient(pos)
  updateTextBoxesAndCurrentColor(color)
  variations.value = colorVariations(color)
}

/**
 * RGB 输入（旧 `RGBNumberBox_TextChanged`）：被改的那框用文本即时解析，另两框用已提交值。
 * 解析失败 → 回退该框上一有效值（`readByteFromInput` 内部处理）。
 */
function onRgbInput(changed: 'r' | 'g' | 'b'): void {
  const r = changed === 'r' ? readByteFromInput(rText.value, rValid.value) : rValid.value
  const g = changed === 'g' ? readByteFromInput(gText.value, gValid.value) : gValid.value
  const b = changed === 'b' ? readByteFromInput(bText.value, bValid.value) : bValid.value
  // 数字框即时提交（不要求回车/失焦）
  rValid.value = r
  gValid.value = g
  bValid.value = b
  // 用 ignoreRGB 包住（挡住回写覆盖正在输入的文本）
  ignoreRGB = true
  setColorFromTextBoxes({ a: 255, r, g, b })
  ignoreRGB = false
}

/**
 * HEX 输入（旧 `HexCode_TextChanged`）：先过 3/6 位正则，再经 `FormatHexColorString`
 * 补 `#` 展开，最后走 `ColorConverter` 语义解析；非法直接 return（不动颜色）。
 */
function onHexInput(): void {
  if (ignoreHex) return
  if (!HEX_INPUT_PATTERN.test(hexText.value)) return

  const color = parseColorConverterHex(formatHexColorString(hexText.value))
  if (color !== null) {
    ignoreHex = true
    setColorFromTextBoxes(color)
    ignoreHex = false
  }
}

/** 旧 `HexCode_GotKeyboardFocus`：获焦全选 */
function onHexFocus(event: FocusEvent): void {
  ;(event.target as HTMLInputElement | null)?.select()
}

/* -------------------------------------------------------------------------- */
/* 浮层与相近色                                                                 */
/* -------------------------------------------------------------------------- */

/** 旧 `ShowDetails`：打开浮层并禁用当前色按钮 */
function openDetails(): void {
  if (!detailsOpen.value) {
    detailsOpen.value = true
  }
}

/** 旧 `OKButton_Click`：确认浮层内颜色 */
function confirmDetails(): void {
  emit('confirm', { ...currentColor.value })
  detailsOpen.value = false
}

/** 旧 `DetailsFlyout_Closed`：回滚按钮背景与 HEX 文本到原色（RGB/滑块**不**回滚，照旧） */
function onDetailsHide(): void {
  detailsOpen.value = false
  const original = originalColor.value
  hexText.value = colorToHex(original)
}

/** 旧 `ColorVariationButton_Click`：点相近色 = 直接确认该色 */
function pickVariation(color: Rgb): void {
  emit('confirm', { ...color })
}

/* -------------------------------------------------------------------------- */
/* 外部颜色 → 内部同步（旧 `SelectedColorPropertyChanged`）                     */
/* -------------------------------------------------------------------------- */

watch(
  () => props.color,
  (newColor) => {
    originalColor.value = { ...newColor }
    // 按钮背景用原色（含 alpha，旧 `new SolidColorBrush(newColor)`）；探索色固定 A=255
    currentColor.value = { a: 255, r: newColor.r, g: newColor.g, b: newColor.b }

    ignoreHex = true
    ignoreRGB = true
    hexText.value = colorToHex(newColor)
    rText.value = String(newColor.r)
    gText.value = String(newColor.g)
    bText.value = String(newColor.b)
    rValid.value = newColor.r
    gValid.value = newColor.g
    bValid.value = newColor.b
    setColorFromTextBoxes({ a: 255, r: newColor.r, g: newColor.g, b: newColor.b })
    ignoreRGB = false
    ignoreHex = false

    variations.value = colorVariations({ a: 255, r: newColor.r, g: newColor.g, b: newColor.b })
  },
  { immediate: true },
)

/** 返回 CSS 颜色。 */
function cssColor(c: Rgb): string {
  return `rgba(${c.r}, ${c.g}, ${c.b}, ${(c.a / 255).toFixed(3)})`
}

/** 返回 CSS RGB。 */
function cssRgb(c: Rgb): string {
  return `rgb(${c.r}, ${c.g}, ${c.b})`
}
</script>

<template>
  <div class="palette-editor">
    <button
      class="shade shade-top"
      :style="{ background: cssRgb(variations[0]) }"
      :title="t('pages.colorPicker.selectColor')"
      @click="pickVariation(variations[0])"
    />
    <button
      class="shade"
      :style="{ background: cssRgb(variations[1]) }"
      :title="t('pages.colorPicker.selectColor')"
      @click="pickVariation(variations[1])"
    />
    <el-popover
      v-model:visible="detailsOpen"
      placement="right-start"
      :width="340"
      trigger="manual"
      popper-class="palette-details-popper"
      @hide="onDetailsHide"
    >
      <template #reference>
        <button
          class="shade shade-current"
          :style="{ background: cssColor(props.color) }"
          :title="t('pages.colorPicker.adjustColor')"
          :disabled="detailsOpen"
          @click="openDetails"
        />
      </template>

      <div class="details">
        <div class="row">
          <span class="caption">H</span>
          <el-slider
            :model-value="huePos"
            :min="0"
            :max="SLIDER_MAX"
            :step="1"
            class="grad-slider hue-slider"
            :style="{ '--slider-bg': `linear-gradient(to right, ${hueRainbowCss})` }"
            @input="onHueSliderInput"
          />
        </div>
        <div class="row">
          <span class="caption">S</span>
          <el-slider
            :model-value="satPos"
            :min="0"
            :max="SLIDER_MAX"
            :step="1"
            class="grad-slider sat-slider"
            :style="{ '--slider-bg': satGradientCss }"
            @input="onSaturationSliderInput"
          />
        </div>
        <div class="row">
          <span class="caption">V</span>
          <el-slider
            :model-value="valPos"
            :min="0"
            :max="SLIDER_MAX"
            :step="1"
            class="grad-slider val-slider"
            :style="{ '--slider-bg': valGradientCss }"
            @input="onValueSliderInput"
          />
        </div>

        <div class="row">
          <span class="caption">RGB</span>
          <el-input
            v-model="rText"
            class="rgb-input"
            @input="onRgbInput('r')"
          />
          <el-input
            v-model="gText"
            class="rgb-input"
            @input="onRgbInput('g')"
          />
          <el-input
            v-model="bText"
            class="rgb-input"
            @input="onRgbInput('b')"
          />
        </div>

        <div class="row">
          <span class="caption">HEX</span>
          <el-input
            v-model="hexText"
            class="hex-input"
            maxlength="7"
            @input="onHexInput"
            @focus="onHexFocus"
          />
        </div>

        <el-button type="primary" class="ok-button" :icon="Select" @click="confirmDetails">{{ t('pages.colorPicker.select') }}</el-button>
      </div>
    </el-popover>
    <button
      class="shade"
      :style="{ background: cssRgb(variations[2]) }"
      :title="t('pages.colorPicker.selectColor')"
      @click="pickVariation(variations[2])"
    />
    <button
      class="shade shade-bottom"
      :style="{ background: cssRgb(variations[3]) }"
      :title="t('pages.colorPicker.selectColor')"
      @click="pickVariation(variations[3])"
    />
  </div>
</template>

<style scoped lang="scss">
.palette-editor {
  display: flex;
  flex-direction: column;
  width: 50px;
  min-height: 320px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  overflow: hidden;
  box-shadow: var(--el-box-shadow-light);
}

.shade {
  flex: 1 1 0;
  min-height: 0;
  padding: 0;
  border: 0;
  cursor: pointer;
  background-clip: padding-box;
}

.shade:hover {
  filter: brightness(1.08);
}

.shade-current {
  cursor: pointer;
}

.details {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 4px 2px 0;
}

.row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.caption {
  width: 34px;
  flex: none;
  text-align: center;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.rgb-input {
  width: 0;
  flex: 1 1 0;
}

.hex-input {
  flex: 1 1 auto;
}

.hex-input :deep(.el-input__inner) {
  text-transform: lowercase;
}

.ok-button {
  width: 100%;
  margin-top: 22px;
}

.grad-slider {
  flex: 1 1 auto;
}

/* 三条滑块：把渐变画进跑道 */
.grad-slider :deep(.el-slider__runway) {
  background: var(--slider-bg);
}

.hue-slider :deep(.el-slider__bar),
.sat-slider :deep(.el-slider__bar),
.val-slider :deep(.el-slider__bar) {
  background: transparent;
}
</style>
