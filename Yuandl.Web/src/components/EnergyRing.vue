<script setup lang="ts">
/**
 * EnergyRing —— 能量环形进度（细环扫光 + 进度拖尾 + 沿轨迹能量粒子 + 完成爆闪）
 * ----------------------------------------------------------------------------
 * 参考能量环设计的自绘 SVG 圆环，替代 el-progress dashboard：
 * · 细轨 + 渐变进度弧（圆头，跟随百分比平滑过渡）
 * · 进度拖尾：加宽模糊的同弧光带垫在进度弧下面
 * · 扫光：一段高亮短弧沿轨道匀速巡游（闲置时慢速、运行时快速）
 * · 能量粒子：只在**圆环轨迹上**运动 —— 从进度端点生成、沿环向后漂移淡出，
 *   绝不脱离轨道乱飞
 * · 完成爆闪：percentage 到 100 或外部调 flash() 时，中心冲击波 + 闪光
 *
 * 颜色全部走 element-plus 色板 / 内置 tone，明暗主题均可读。
 */
import { computed, onBeforeUnmount, ref, watch } from 'vue'

const props = withDefaults(
  defineProps<{
    /** 0-100；到 100 自动触发一次完成爆闪 */
    percentage?: number
    /** 运行中：粒子生成 + 扫光加速 + 能量头显示 */
    active?: boolean
    /** 配色：blue=扫描 / green=清理 */
    tone?: 'blue' | 'green'
    /** 直径（px），内部 SVG 坐标恒为 200×200 */
    size?: number
  }>(),
  { percentage: 0, active: false, tone: 'blue', size: 200 },
)

const uid = `er${Math.random().toString(36).slice(2, 8)}`
const R = 88
const C = 2 * Math.PI * R

const pct = computed(() => Math.min(100, Math.max(0, props.percentage)))
const offset = computed(() => C * (1 - pct.value / 100))
const trailDash = computed(() => `${(C * pct.value) / 100} ${C}`)
/** 能量头角度：-90°（正上方）起顺时针一整圈 */
const headDeg = computed(() => -90 + pct.value * 3.6)

function pos(deg: number): { x: number; y: number } {
  const rad = (deg * Math.PI) / 180
  return { x: 100 + R * Math.cos(rad), y: 100 + R * Math.sin(rad) }
}

const headPos = computed(() => pos(headDeg.value))

/** tone 对应色板（SVG 内不便用 CSS 变量的地方直接给值） */
const palette = computed(() =>
  props.tone === 'green'
    ? {
        hi: '#8ce09a',
        lo: '#2e9e44',
        main: '#67c23a',
        glow: 'rgba(103, 194, 58, 0.6)',
        track: 'rgba(103, 194, 58, 0.16)',
        trailA: 'rgba(103, 194, 58, 0.06)',
        trailB: 'rgba(103, 194, 58, 0.6)',
        sweep: '#b3e19d',
      }
    : {
        hi: '#53c8ff',
        lo: '#1e6fff',
        main: '#409eff',
        glow: 'rgba(64, 158, 255, 0.6)',
        track: 'rgba(64, 158, 255, 0.16)',
        trailA: 'rgba(64, 158, 255, 0.06)',
        trailB: 'rgba(64, 158, 255, 0.6)',
        sweep: '#a0d8ff',
      },
)

// ---------------------------------------------------------------------------
// 能量粒子：生成于进度端点、沿环向后漂移（角度递减），绝不脱离轨道
// ---------------------------------------------------------------------------

interface Particle {
  id: number
  angle: number
  life: number
  ttl: number
  speed: number
  size: number
}

const particles = ref<Particle[]>([])
let pid = 0
let spawnTimer: number | undefined
let loopRaf = 0
let lastTs = 0

function loop(ts: number): void {
  const dt = Math.min(50, ts - (lastTs || ts)) / 1000
  lastTs = ts
  for (const p of particles.value) {
    p.angle -= p.speed * dt
    p.life -= dt / p.ttl
  }
  particles.value = particles.value.filter((p) => p.life > 0)
  loopRaf = requestAnimationFrame(loop)
}

function startLoop(): void {
  if (spawnTimer !== undefined) return
  lastTs = 0
  loopRaf = requestAnimationFrame(loop)
  spawnTimer = window.setInterval(() => {
    particles.value.push({
      id: ++pid,
      angle: headDeg.value,
      life: 1,
      ttl: 1.2,
      speed: 65 + Math.random() * 45,
      size: 2.2 + Math.random() * 2,
    })
    if (particles.value.length > 36) {
      particles.value.splice(0, particles.value.length - 36)
    }
  }, 110)
}

function stopLoop(): void {
  if (spawnTimer !== undefined) {
    window.clearInterval(spawnTimer)
    spawnTimer = undefined
  }
  cancelAnimationFrame(loopRaf)
  particles.value = []
}

watch(
  () => props.active,
  (v) => (v ? startLoop() : stopLoop()),
  { immediate: true },
)

// ---------------------------------------------------------------------------
// 完成爆闪：percentage 穿越到 100，或外部调 flash()
// ---------------------------------------------------------------------------

const shocks = ref<number[]>([])
let sid = 0

function flash(): void {
  const id = ++sid
  shocks.value.push(id)
  window.setTimeout(() => {
    shocks.value = shocks.value.filter((s) => s !== id)
  }, 950)
}

watch(
  () => props.percentage,
  (v, ov) => {
    if ((ov ?? 0) < 100 && v >= 100) flash()
  },
)

onBeforeUnmount(() => stopLoop())

defineExpose({ flash })
</script>

<template>
  <div
    class="energy-ring"
    :class="[`is-${tone}`, { 'is-active': active }]"
    :style="{ width: `${size}px`, height: `${size}px` }"
  >
    <!-- 外层发光边框：缓慢闪烁 -->
    <span class="er-frame" />
    <!-- 背景能量光晕（呼吸，垫在白盘之下） -->
    <div class="er-glow" />

    <!-- 内圆：白色渐变盘面 -->
    <span class="er-inner" />

    <svg class="er-svg" viewBox="0 0 200 200">
      <defs>
        <linearGradient :id="`${uid}-g`" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" :stop-color="palette.hi" />
          <stop offset="100%" :stop-color="palette.lo" />
        </linearGradient>
        <linearGradient :id="`${uid}-t`" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" :stop-color="palette.trailA" />
          <stop offset="50%" :stop-color="palette.trailB" />
          <stop offset="100%" :stop-color="palette.trailA" />
        </linearGradient>
      </defs>

      <!-- 细轨道 -->
      <circle class="er-track" cx="100" cy="100" :r="R" />
      <!-- 进度拖尾（加宽模糊光带，与进度同弧） -->
      <circle
        class="er-trail"
        cx="100"
        cy="100"
        :r="R"
        :stroke="`url(#${uid}-t)`"
        :stroke-dasharray="trailDash"
        :opacity="pct > 0 ? 1 : 0"
        transform="rotate(-90 100 100)"
      />
      <!-- 主进度弧 -->
      <circle
        class="er-progress"
        cx="100"
        cy="100"
        :r="R"
        :stroke="`url(#${uid}-g)`"
        :stroke-dasharray="`${C}`"
        :stroke-dashoffset="offset"
        transform="rotate(-90 100 100)"
      />
      <!-- 扫光：短亮弧沿轨道巡游 -->
      <g class="er-sweep">
        <circle
          cx="100"
          cy="100"
          :r="R"
          :stroke="palette.sweep"
          :stroke-dasharray="`${C * 0.055} ${C}`"
          transform="rotate(-90 100 100)"
        />
      </g>
      <!-- 能量头（进度端点白点） -->
      <circle v-if="active" class="er-head" :cx="headPos.x" :cy="headPos.y" r="4.5" />
      <!-- 能量粒子：严格沿圆环轨迹运动 -->
      <circle
        v-for="p in particles"
        :key="p.id"
        class="er-particle"
        :cx="pos(p.angle).x"
        :cy="pos(p.angle).y"
        :r="Math.max(0.4, p.size * p.life)"
        :opacity="p.life * 0.85"
      />
    </svg>

    <!-- 完成爆闪：冲击波环 + 中心闪光 -->
    <div v-if="shocks.length > 0" class="er-shocks">
      <span v-for="s in shocks" :key="s" class="er-shockwave" />
      <span v-for="s in shocks" :key="'f' + s" class="er-flashlight" />
    </div>

    <!-- 圆心内容插槽 -->
    <div class="er-center">
      <slot />
    </div>
  </div>
</template>

<style scoped>
.energy-ring {
  position: relative;
  display: inline-flex;
  /* 统一色调变量：外框/内盘/辉光共用，保证内外融洽 */
  --er-main: rgb(64 158 255);
  --er-hi: #53c8ff;
}

.energy-ring.is-green {
  --er-main: rgb(103 194 58);
  --er-hi: #8ce09a;
}

/* 外层边框：细描边 + 辉光呼吸 */
.er-frame {
  position: absolute;
  inset: -10px;
  border-radius: 50%;
  pointer-events: none;
  border: 1px solid color-mix(in srgb, var(--er-main) 40%, transparent);
  animation: er-frame-flicker 2.4s ease-in-out infinite;
  filter: drop-shadow(0 0 6px color-mix(in srgb, var(--er-main) 30%, transparent));
}

/* 彗星流光环：沿外框旋转的一整圈亮弧，与内部扫光同运动语言 */
.er-frame::after {
  content: '';
  position: absolute;
  inset: -1.5px;
  border-radius: 50%;
  background: conic-gradient(
    from 0deg,
    transparent 0deg,
    transparent 240deg,
    color-mix(in srgb, var(--er-main) 65%, transparent) 300deg,
    var(--er-hi) 336deg,
    #fff 352deg,
    transparent 360deg
  );
  -webkit-mask:
    radial-gradient(
      farthest-side,
      transparent calc(100% - 4.5px),
      #000 calc(100% - 2.5px)
    );
  mask: radial-gradient(
    farthest-side,
    transparent calc(100% - 4.5px),
    #000 calc(100% - 2.5px)
  );
  animation: er-rot 5s linear infinite;
  filter: drop-shadow(0 0 5px var(--er-main));
}

.energy-ring.is-active .er-frame::after {
  animation-duration: 2.8s;
}

@keyframes er-frame-flicker {
  0%,
  100% {
    box-shadow:
      0 0 6px color-mix(in srgb, var(--er-main) 20%, transparent),
      inset 0 0 6px color-mix(in srgb, var(--er-main) 12%, transparent);
    border-color: color-mix(in srgb, var(--er-main) 35%, transparent);
  }
  50% {
    box-shadow:
      0 0 20px color-mix(in srgb, var(--er-main) 60%, transparent),
      inset 0 0 12px color-mix(in srgb, var(--er-main) 25%, transparent);
    border-color: color-mix(in srgb, var(--er-main) 75%, transparent);
  }
}

/* 内圆：柔白立体盘面 —— 左上高光、向右下淡灰过渡、底部柔和投影 */
.er-inner {
  position: absolute;
  inset: 17%;
  border-radius: 50%;
  pointer-events: none;
  background: radial-gradient(
    circle at 32% 26%,
    rgb(255 255 255 / 98%) 0%,
    rgb(252 253 255 / 94%) 46%,
    rgb(239 244 251 / 92%) 78%,
    rgb(231 238 247 / 90%) 100%
  );
  box-shadow:
    0 12px 26px color-mix(in srgb, var(--er-main) 18%, rgb(0 0 0 / 20%)),
    inset 0 -9px 20px rgb(178 198 224 / 30%),
    inset 0 3px 8px rgb(255 255 255 / 95%);
}

.er-svg {
  width: 100%;
  height: 100%;
  display: block;
}

.er-glow {
  position: absolute;
  inset: 12%;
  border-radius: 50%;
  pointer-events: none;
  background: radial-gradient(
    circle,
    color-mix(in srgb, var(--er-main) 14%, transparent) 0%,
    transparent 66%
  );
  animation: er-breathe 2.6s ease-in-out infinite;
}

@keyframes er-breathe {
  0%,
  100% {
    opacity: 0.45;
    transform: scale(0.96);
  }
  50% {
    opacity: 1;
    transform: scale(1.03);
  }
}

/* 细轨道 */
.er-track {
  fill: none;
  stroke-width: 7;
}

.is-blue .er-track {
  stroke: rgb(64 158 255 / 16%);
}

.is-green .er-track {
  stroke: rgb(103 194 58 / 16%);
}

/* 进度拖尾：加宽 + 模糊，垫在进度弧下 */
.er-trail {
  fill: none;
  stroke-width: 20;
  stroke-linecap: round;
  filter: blur(6px);
  opacity: 0.6;
  transition: stroke-dasharray 0.45s cubic-bezier(0.22, 1, 0.36, 1);
}

/* 主进度弧 */
.er-progress {
  fill: none;
  stroke-width: 10;
  stroke-linecap: round;
  transition: stroke-dashoffset 0.45s cubic-bezier(0.22, 1, 0.36, 1);
}

.is-blue .er-progress {
  filter: drop-shadow(0 0 7px rgb(64 158 255 / 55%));
}

.is-green .er-progress {
  filter: drop-shadow(0 0 7px rgb(103 194 58 / 55%));
}

/* 扫光短弧：运行时 2.8s/圈，闲置 7s/圈 */
.er-sweep {
  transform-origin: 100px 100px;
  animation: er-rot 2.8s linear infinite;
}

.energy-ring:not(.is-active) .er-sweep {
  animation-duration: 7s;
}

.er-sweep circle {
  fill: none;
  stroke-width: 10;
  stroke-linecap: round;
  opacity: 0.85;
  filter: drop-shadow(0 0 6px rgb(160 216 255 / 80%));
}

.is-green .er-sweep circle {
  filter: drop-shadow(0 0 6px rgb(179 225 157 / 80%));
}

@keyframes er-rot {
  to {
    transform: rotate(360deg);
  }
}

/* 能量头 */
.er-head {
  fill: #fff;
}

.is-blue .er-head {
  filter: drop-shadow(0 0 8px rgb(64 158 255 / 95%));
}

.is-green .er-head {
  filter: drop-shadow(0 0 8px rgb(103 194 58 / 95%));
}

/* 粒子：沿轨迹的小发光点 */
.er-particle {
  pointer-events: none;
}

.is-blue .er-particle {
  fill: rgb(64 158 255 / 90%);
  filter: drop-shadow(0 0 5px rgb(83 200 255 / 90%));
}

.is-green .er-particle {
  fill: rgb(103 194 58 / 90%);
  filter: drop-shadow(0 0 5px rgb(140 224 154 / 90%));
}

/* 完成爆闪 */
.er-shocks {
  position: absolute;
  inset: 0;
  pointer-events: none;
}

.er-shockwave {
  position: absolute;
  inset: 4%;
  border-radius: 50%;
  border: 2px solid;
  animation: er-shock 0.9s ease-out forwards;
}

.is-blue .er-shockwave {
  border-color: rgb(100 200 255 / 90%);
}

.is-green .er-shockwave {
  border-color: rgb(140 224 154 / 90%);
}

@keyframes er-shock {
  0% {
    transform: scale(0.72);
    opacity: 1;
  }
  100% {
    transform: scale(1.45);
    opacity: 0;
  }
}

.er-flashlight {
  position: absolute;
  inset: 0;
  border-radius: 50%;
  background: radial-gradient(circle, rgb(255 255 255 / 85%) 0%, transparent 70%);
  animation: er-flash 0.55s ease-out forwards;
}

@keyframes er-flash {
  0% {
    opacity: 0.9;
    transform: scale(0.6);
  }
  100% {
    opacity: 0;
    transform: scale(1.2);
  }
}

/* 圆心内容 */
.er-center {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 4px;
}
</style>
