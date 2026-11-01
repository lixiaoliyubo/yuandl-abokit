<!--
  工具：CSS 动画生成器（菜单：数据格式）
  路由：/dataformat/css-anim
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * CSS 动画生成器 —— 纯前端：预设动效（淡入/滑入/缩放/旋转/弹跳/抖动/闪烁/翻转）
 * 参数可视化调整（时长/延迟/曲线/重复/方向/填充），实时预览 + 输出 @keyframes 与 animation 简写
 */

import { CopyDocument, RefreshRight, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-css-anim" });

const { t, locale } = useI18n()

/** 预设动画的标识（与 `PRESETS` 里的 `key` 一一对应） */
type PresetKey =
  /** 淡入 */
  | 'fadeIn'
  /** 从左滑入 */
  | 'slideInLeft'
  /** 从下向上滑入 */
  | 'slideInUp'
  /** 放大进入 */
  | 'zoomIn'
  /** 旋转进入 */
  | 'rotateIn'
  /** 上下弹跳 */
  | 'bounce'
  /** 左右抖动 */
  | 'shake'
  /** 循环脉动放大 */
  | 'pulse'
  /** 绕 X 轴翻转 */
  | 'flipX'
  /** 从模糊到清晰 */
  | 'blurIn'

interface Preset {
  /** 预设名的词条 key —— 文案在 `locales/pages/cssAnim.ts` */
  nameKey: string
  /** 预设标识，切换预设、记忆选中项时作为键 */
  key: PresetKey
  /** `@keyframes` 的帧体源码（不含 `@keyframes 名字 { }` 包裹），原样输出到代码区 */
  keyframes: string
}

/**
 * 🔴 预设名走词条（`nameKey`），`keyframes` 是**被展示的 CSS 数据**，不翻译。
 */
const PRESETS: Preset[] = [
  {
    nameKey: 'pages.cssAnim.preset.fadeIn',
    key: 'fadeIn',
    keyframes: `from { opacity: 0; }
to   { opacity: 1; }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.slideInLeft',
    key: 'slideInLeft',
    keyframes: `from { opacity: 0; transform: translateX(-40px); }
to   { opacity: 1; transform: translateX(0); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.slideInUp',
    key: 'slideInUp',
    keyframes: `from { opacity: 0; transform: translateY(30px); }
to   { opacity: 1; transform: translateY(0); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.zoomIn',
    key: 'zoomIn',
    keyframes: `from { opacity: 0; transform: scale(0.8); }
to   { opacity: 1; transform: scale(1); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.rotateIn',
    key: 'rotateIn',
    keyframes: `from { opacity: 0; transform: rotate(-180deg) scale(0.6); }
to   { opacity: 1; transform: rotate(0) scale(1); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.bounce',
    key: 'bounce',
    keyframes: `0%, 100% { transform: translateY(0); }
50%      { transform: translateY(-24px); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.shake',
    key: 'shake',
    keyframes: `0%, 100% { transform: translateX(0); }
25%      { transform: translateX(-8px); }
75%      { transform: translateX(8px); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.pulse',
    key: 'pulse',
    keyframes: `0%, 100% { opacity: 1; transform: scale(1); }
50%      { opacity: 0.65; transform: scale(1.06); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.flipX',
    key: 'flipX',
    keyframes: `from { transform: perspective(400px) rotateY(0); }
to   { transform: perspective(400px) rotateY(360deg); }`,
  },
  {
    nameKey: 'pages.cssAnim.preset.blurIn',
    key: 'blurIn',
    keyframes: `from { opacity: 0; filter: blur(12px); }
to   { opacity: 1; filter: blur(0); }`,
  },
]

const presetKey = ref<PresetKey>('fadeIn')
const animName = ref('my-animation')
const duration = ref(0.6)
const delay = ref(0)
const timing = ref('ease')
const iteration = ref('1')
const direction = ref('normal')
const fillMode = ref('both')

const TIMINGS = ['linear', 'ease', 'ease-in', 'ease-out', 'ease-in-out', 'cubic-bezier(0.68, -0.55, 0.27, 1.55)']
const DIRECTIONS = ['normal', 'reverse', 'alternate', 'alternate-reverse']
const FILLS = ['none', 'forwards', 'backwards', 'both']

const preset = computed(() => PRESETS.find((p) => p.key === presetKey.value)!)

/**
 * 参数名标签列宽 —— 英文标签（"Iteration count"）比中文（"重复"）长得多，
 * 固定 66px 会把标签挤成两行、控件也挤扁。
 * 🔴 `locale` 来自 `useI18n()`，是**响应式**的 —— 切语言时宽度自动跟着变。
 */
const labelWidth = computed(() => (locale.value === 'en-US' ? '112px' : '66px'))

const keyframesCode = computed(() => `@keyframes ${animName.value || 'my-animation'} {\n${preset.value.keyframes.replace(/^/gm, '  ')}\n}`)

const shorthand = computed(
  () =>
    `animation: ${animName.value || 'my-animation'} ${duration.value}s ${timing.value} ${delay.value}s ${iteration.value} ${direction.value} ${fillMode.value};`,
)

/** 预览重放：改变任意参数都重建元素 */
const replaySeed = ref(0)
watch([presetKey, duration, delay, timing, iteration, direction, fillMode, animName], () => {
  replaySeed.value++
})

const previewStyle = computed(() => ({
  animationName: animName.value || 'my-animation',
  animationDuration: `${duration.value}s`,
  animationDelay: `${delay.value}s`,
  animationTimingFunction: timing.value,
  animationIterationCount: iteration.value,
  animationDirection: direction.value,
  animationFillMode: fillMode.value,
}))

/** 回放。 */
function replay(): void {
  replaySeed.value++
}

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.cssAnim.copied'))
}
</script>

<template>
  <div class="anim-page">
    <!-- 动态注入 keyframes（scoped 样式无法动态生成，这里用非 scoped 的 style 标签） -->
    <component :is="'style'">{{ keyframesCode }}</component>

    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="presetKey">
          <el-radio-button v-for="p in PRESETS" :key="p.key" :value="p.key">{{ t(p.nameKey) }}</el-radio-button>
        </el-radio-group>
        <el-button :icon="VideoPlay" size="small" @click="replay">{{ t('pages.cssAnim.replay') }}</el-button>
        <el-button :icon="RefreshRight" size="small" @click="presetKey = 'fadeIn'">{{ t('pages.cssAnim.reset') }}</el-button>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never">
        <div class="stage">
          <div :key="replaySeed" class="box" :style="previewStyle">
            <span>{{ t(preset.nameKey) }}</span>
          </div>
        </div>
      </el-card>

      <el-card shadow="never">
        <template #header>{{ t('pages.cssAnim.params') }}</template>
        <div class="form" :style="{ '--label-w': labelWidth }">
          <div class="row"><span>{{ t('pages.cssAnim.animName') }}</span><el-input v-model="animName" /></div>
          <div class="row"><span>{{ t('pages.cssAnim.duration') }}</span><el-slider v-model="duration" :min="0.1" :max="5" :step="0.1" show-input /></div>
          <div class="row"><span>{{ t('pages.cssAnim.delay') }}</span><el-slider v-model="delay" :min="0" :max="3" :step="0.1" show-input /></div>
          <div class="row">
            <span>{{ t('pages.cssAnim.timing') }}</span>
            <el-select v-model="timing" filterable allow-create>
              <el-option v-for="tm in TIMINGS" :key="tm" :label="tm" :value="tm" />
            </el-select>
          </div>
          <div class="row">
            <span>{{ t('pages.cssAnim.iteration') }}</span>
            <el-input v-model="iteration" placeholder="1 / 3 / infinite" />
            <el-select v-model="direction">
              <el-option v-for="d in DIRECTIONS" :key="d" :label="d" :value="d" />
            </el-select>
          </div>
          <div class="row">
            <span>{{ t('pages.cssAnim.fill') }}</span>
            <el-select v-model="fillMode">
              <el-option v-for="f in FILLS" :key="f" :label="f" :value="f" />
            </el-select>
          </div>
        </div>
      </el-card>
    </div>

    <el-card shadow="never">
      <template #header>{{ t('pages.cssAnim.genCode') }}</template>
      <div class="code-block">
        <div class="code-head">@keyframes<el-button link type="primary" :icon="CopyDocument" @click="copy(keyframesCode)">{{ t('pages.cssAnim.copy') }}</el-button></div>
        <pre class="selectable">{{ keyframesCode }}</pre>
      </div>
      <div class="code-block">
        <div class="code-head">{{ t('pages.cssAnim.shorthand') }}<el-button link type="primary" :icon="CopyDocument" @click="copy(shorthand)">{{ t('pages.cssAnim.copy') }}</el-button></div>
        <pre class="selectable">{{ shorthand }}</pre>
      </div>
      <div class="tip">
        {{ t('pages.cssAnim.tip') }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.anim-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.main {
  display: grid;
  grid-template-columns: 1.3fr 1fr;
  gap: 12px;
  align-items: start;
}

.stage {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 240px;
  border-radius: 10px;
  background: var(--el-fill-color-lighter);
  overflow: hidden;

  .box {
    width: 130px;
    height: 90px;
    border-radius: 12px;
    display: flex;
    align-items: center;
    justify-content: center;
    background: var(--el-color-primary-light-3);
    color: var(--el-color-white);
    font-size: var(--ydl-font-base);
    font-weight: 600;
  }
}

.form {
  display: flex;
  flex-direction: column;
  gap: 10px;

  .row {
    display: flex;
    align-items: center;
    gap: 10px;

    > span {
      /* 🔴 标签列宽随语言变（英文标签更长）——由组件里的 labelWidth 注入 */
      width: var(--label-w, 66px);
      flex-shrink: 0;
      font-size: var(--ydl-font-xs);
      color: var(--el-text-color-secondary);
    }
  }
}

.code-block {
  margin-bottom: 12px;

  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    background: var(--el-fill-color-light);
    font-family: Consolas, monospace;
    font-size: var(--ydl-font-xs);
    line-height: 1.6;
    white-space: pre-wrap;
    word-break: break-all;
  }
}

.tip {
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
