<script setup lang="ts">

/**
 * CSS 动画生成器 —— 纯前端：预设动效（淡入/滑入/缩放/旋转/弹跳/抖动/闪烁/翻转）
 * 参数可视化调整（时长/延迟/曲线/重复/方向/填充），实时预览 + 输出 @keyframes 与 animation 简写
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { VideoPlay, RefreshRight } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-css-anim" });

type PresetKey =
  | 'fadeIn'
  | 'slideInLeft'
  | 'slideInUp'
  | 'zoomIn'
  | 'rotateIn'
  | 'bounce'
  | 'shake'
  | 'pulse'
  | 'flipX'
  | 'blurIn'

interface Preset {
  name: string
  key: PresetKey
  keyframes: string
}

const PRESETS: Preset[] = [
  {
    name: '淡入',
    key: 'fadeIn',
    keyframes: `from { opacity: 0; }
to   { opacity: 1; }`,
  },
  {
    name: '左侧滑入',
    key: 'slideInLeft',
    keyframes: `from { opacity: 0; transform: translateX(-40px); }
to   { opacity: 1; transform: translateX(0); }`,
  },
  {
    name: '底部滑入',
    key: 'slideInUp',
    keyframes: `from { opacity: 0; transform: translateY(30px); }
to   { opacity: 1; transform: translateY(0); }`,
  },
  {
    name: '缩放进入',
    key: 'zoomIn',
    keyframes: `from { opacity: 0; transform: scale(0.8); }
to   { opacity: 1; transform: scale(1); }`,
  },
  {
    name: '旋转进入',
    key: 'rotateIn',
    keyframes: `from { opacity: 0; transform: rotate(-180deg) scale(0.6); }
to   { opacity: 1; transform: rotate(0) scale(1); }`,
  },
  {
    name: '弹跳',
    key: 'bounce',
    keyframes: `0%, 100% { transform: translateY(0); }
50%      { transform: translateY(-24px); }`,
  },
  {
    name: '抖动',
    key: 'shake',
    keyframes: `0%, 100% { transform: translateX(0); }
25%      { transform: translateX(-8px); }
75%      { transform: translateX(8px); }`,
  },
  {
    name: '脉冲',
    key: 'pulse',
    keyframes: `0%, 100% { opacity: 1; transform: scale(1); }
50%      { opacity: 0.65; transform: scale(1.06); }`,
  },
  {
    name: '水平翻转',
    key: 'flipX',
    keyframes: `from { transform: perspective(400px) rotateY(0); }
to   { transform: perspective(400px) rotateY(360deg); }`,
  },
  {
    name: '模糊聚焦',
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

function replay(): void {
  replaySeed.value++
}

async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success('已复制')
}
</script>

<template>
  <div class="anim-page">
    <!-- 动态注入 keyframes（scoped 样式无法动态生成，这里用非 scoped 的 style 标签） -->
    <component :is="'style'">{{ keyframesCode }}</component>

    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="presetKey" size="small">
          <el-radio-button v-for="p in PRESETS" :key="p.key" :value="p.key">{{ p.name }}</el-radio-button>
        </el-radio-group>
        <el-button :icon="VideoPlay" size="small" @click="replay">重播</el-button>
        <el-button :icon="RefreshRight" size="small" @click="presetKey = 'fadeIn'">重置</el-button>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never">
        <div class="stage">
          <div :key="replaySeed" class="box" :style="previewStyle">
            <span>{{ preset.name }}</span>
          </div>
        </div>
      </el-card>

      <el-card shadow="never">
        <template #header>参数</template>
        <div class="form">
          <div class="row"><span>动画名</span><el-input v-model="animName" size="small" /></div>
          <div class="row"><span>时长 (s)</span><el-slider v-model="duration" :min="0.1" :max="5" :step="0.1" show-input size="small" /></div>
          <div class="row"><span>延迟 (s)</span><el-slider v-model="delay" :min="0" :max="3" :step="0.1" show-input size="small" /></div>
          <div class="row">
            <span>曲线</span>
            <el-select v-model="timing" size="small" filterable allow-create>
              <el-option v-for="t in TIMINGS" :key="t" :label="t" :value="t" />
            </el-select>
          </div>
          <div class="row">
            <span>重复</span>
            <el-input v-model="iteration" size="small" placeholder="1 / 3 / infinite" />
            <el-select v-model="direction" size="small">
              <el-option v-for="d in DIRECTIONS" :key="d" :label="d" :value="d" />
            </el-select>
          </div>
          <div class="row">
            <span>填充</span>
            <el-select v-model="fillMode" size="small">
              <el-option v-for="f in FILLS" :key="f" :label="f" :value="f" />
            </el-select>
          </div>
        </div>
      </el-card>
    </div>

    <el-card shadow="never">
      <template #header>生成代码</template>
      <div class="code-block">
        <div class="code-head">@keyframes<el-button link type="primary" @click="copy(keyframesCode)">复制</el-button></div>
        <pre class="selectable">{{ keyframesCode }}</pre>
      </div>
      <div class="code-block">
        <div class="code-head">animation 简写<el-button link type="primary" @click="copy(shorthand)">复制</el-button></div>
        <pre class="selectable">{{ shorthand }}</pre>
      </div>
      <div class="tip">
        「弹跳/抖动/脉冲/翻转」类循环动效建议把重复设为 infinite；进入类动效配合 fill-mode: both 可避免延迟期间闪回初始态。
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
    font-size: 14px;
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
      width: 66px;
      flex-shrink: 0;
      font-size: 13px;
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
    font-size: 12px;
    color: var(--el-text-color-secondary);
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    background: var(--el-fill-color-light);
    font-family: Consolas, monospace;
    font-size: 12px;
    line-height: 1.6;
    white-space: pre-wrap;
    word-break: break-all;
  }
}

.tip {
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
