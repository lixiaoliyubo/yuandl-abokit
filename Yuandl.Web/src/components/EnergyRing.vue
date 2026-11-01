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

/** 返回 pos。 */
function pos(deg: number): { x: number; y: number } {
  const rad = (deg * Math.PI) / 180
  return { x: 100 + R * Math.cos(rad), y: 100 + R * Math.sin(rad) }
}

const headPos = computed(() => pos(headDeg.value))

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

/** 循环。 */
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

/** 启动循环。 */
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

/** 停止循环。 */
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

/**
 * keep-alive 停靠：页面切走（deactivated）时 rAF 循环仍会每帧空转，
 * 是「切页偶发卡顿」的隐性来源之一 —— 停掉，激活时按 active 恢复。
 */
onDeactivated(() => stopLoop())

onActivated(() => {
  if (props.active) startLoop()
})

// ---------------------------------------------------------------------------
// 完成爆闪：percentage 穿越到 100，或外部调 flash()
// ---------------------------------------------------------------------------

const shocks = ref<number[]>([])
let sid = 0

/** 处理闪屏。 */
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
        <!-- 🔴 渐变色标不能写 var() 进 attribute（SVG 表现属性不解析 CSS 变量），
             必须用 class + CSS 的 stop-color 属性才吃得到主题 token -->
        <linearGradient :id="`${uid}-g`" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" class="er-stop-hi" />
          <stop offset="100%" class="er-stop-lo" />
        </linearGradient>
        <linearGradient :id="`${uid}-t`" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0%" class="er-stop-trail-a" />
          <stop offset="50%" class="er-stop-trail-b" />
          <stop offset="100%" class="er-stop-trail-a" />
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
        <circle cx="100" cy="100" :r="R" class="er-sweep-arc" :stroke-dasharray="`${C * 0.055} ${C}`" transform="rotate(-90 100 100)" />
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

<style scoped lang="scss">
.energy-ring {
  position: relative;
  display: inline-flex;
  /* 统一色调变量：外框/内盘/辉光/进度共用 —— 全部走 EP token，深浅主题自动协调。
     blue=主色（扫描）/ green=成功色（清理），由 is-* 类切换 */
  --er-main: var(--el-color-primary);
  --er-hi: var(--el-color-primary-light-5);
  --er-lo: var(--el-color-primary-dark-2);
}

.energy-ring.is-green {
  --er-main: var(--el-color-success);
  --er-hi: var(--el-color-success-light-5);
  --er-lo: var(--el-color-success-dark-2);
}

/* SVG 渐变色标：stop-color 只能由 CSS 提供（attribute 不解析 var()） */
.er-stop-hi {
  stop-color: var(--er-hi);
}

.er-stop-lo {
  stop-color: var(--er-lo);
}

.er-stop-trail-a {
  stop-color: color-mix(in srgb, var(--er-main) 6%, transparent);
}

.er-stop-trail-b {
  stop-color: color-mix(in srgb, var(--er-main) 60%, transparent);
}

/* 外层光圈：单一彗星流光环（辉光呼吸 + 旋转亮弧合一），贴近进度环成整体 */
.er-frame {
  position: absolute;
  inset: -7px;
  border-radius: 50%;
  pointer-events: none;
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
    box-shadow: 0 0 6px color-mix(in srgb, var(--er-main) 20%, transparent);
  }
  50% {
    box-shadow: 0 0 20px color-mix(in srgb, var(--er-main) 60%, transparent);
  }
}

/* 内圆：盘面跟随主题（浅色=白盘，深色=深盘），与全站卡片同底色 */
.er-inner {
  position: absolute;
  inset: 10%;
  border-radius: 50%;
  pointer-events: none;
  background: radial-gradient(
    circle at 32% 26%,
    var(--el-bg-color) 0%,
    var(--el-bg-color) 46%,
    var(--el-fill-color-light) 78%,
    var(--el-fill-color) 100%
  );
  box-shadow:
    0 10px 24px color-mix(in srgb, var(--er-main) 18%, rgb(0 0 0 / 20%)),
    inset 0 -9px 20px color-mix(in srgb, var(--el-border-color) 35%, transparent),
    inset 0 3px 8px color-mix(in srgb, var(--el-text-color-primary) 6%, transparent);
}

.er-svg {
  width: 100%;
  height: 100%;
  display: block;
}

.er-glow {
  position: absolute;
  inset: 2%;
  border-radius: 50%;
  pointer-events: none;
  background: radial-gradient(
    circle,
    transparent 52%,
    color-mix(in srgb, var(--er-main) 16%, transparent) 68%,
    color-mix(in srgb, var(--er-main) 6%, transparent) 84%,
    transparent 100%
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
  stroke: color-mix(in srgb, var(--er-main) 16%, transparent);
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
  filter: drop-shadow(0 0 7px color-mix(in srgb, var(--er-main) 55%, transparent));
}

/* 扫光短弧：运行时 2.8s/圈，闲置 7s/圈 */
.er-sweep {
  transform-origin: 100px 100px;
  animation: er-rot 2.8s linear infinite;
}

.energy-ring:not(.is-active) .er-sweep {
  animation-duration: 7s;
}

.er-sweep-arc {
  fill: none;
  stroke: var(--er-hi);
  stroke-width: 10;
  stroke-linecap: round;
  opacity: 0.85;
  filter: drop-shadow(0 0 6px color-mix(in srgb, var(--er-hi) 80%, transparent));
}

@keyframes er-rot {
  to {
    transform: rotate(360deg);
  }
}

/* 能量头 */
.er-head {
  fill: var(--el-bg-color);
  filter: drop-shadow(0 0 8px color-mix(in srgb, var(--er-main) 95%, transparent));
}

/* 粒子：沿轨迹的小发光点 */
.er-particle {
  pointer-events: none;
  fill: color-mix(in srgb, var(--er-main) 90%, transparent);
  filter: drop-shadow(0 0 5px color-mix(in srgb, var(--er-hi) 90%, transparent));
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
  border: 2px solid color-mix(in srgb, var(--er-hi) 90%, transparent);
  animation: er-shock 0.9s ease-out forwards;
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
