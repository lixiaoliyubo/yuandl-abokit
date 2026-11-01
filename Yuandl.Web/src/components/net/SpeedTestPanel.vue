<script setup lang="ts">

import { SpeedTester, formatMbps, latencyGrade, type SpeedPhase, type SpeedTestResult } from '@/utils/speedTest'
import { formatDateTimeFull } from '@/utils/dateTime'
import { Delete } from '@element-plus/icons-vue'

/**
 * 网速测试面板（Ping 页 Tab 3）
 * ----------------------------------------------------------------------------
 * SVG 三层圆环仪表盘：外层缓慢旋转虚线环（idle 常转）、中层渐变粗进度弧
 * （延迟 0–15% → 下载 15–70% → 上传 70–100%）、内层刻度点环。
 * 点击圆盘开始/停止。历史记录 localStorage 持久化（最多 20 条）。
 */

const { t } = useI18n()

const HISTORY_KEY = 'yd-speedtest-history'
/** 历史记录最多保留多少条（写入 / 读取 / 标题三处共用同一个值） */
const HISTORY_MAX = 20

const phase = ref<SpeedPhase>('latency')
const stageProgress = ref(0)
const instantMbps = ref(0)
const isRunning = ref(false)
const result = ref<SpeedTestResult | null>(null)

const metrics = reactive({ latencyMs: 0, jitterMs: 0, downloadMbps: 0, uploadMbps: 0 })

const tester = new SpeedTester()

interface HistoryRow {
  time: string
  latency: number
  download: number
  upload: number
}
const history = ref<HistoryRow[]>(loadHistory())

/** 加载历史。 */
function loadHistory(): HistoryRow[] {
  try {
    return JSON.parse(localStorage.getItem(HISTORY_KEY) ?? '[]') as HistoryRow[]
  } catch {
    return []
  }
}

/** 保存历史。 */
function saveHistory(): void {
  localStorage.setItem(HISTORY_KEY, JSON.stringify(history.value.slice(0, HISTORY_MAX)))
}

/** 阶段权重：延迟 0–15%，下载 15–70%，上传 70–100%。 */
const totalProgress = computed(() => {
  switch (phase.value) {
    case 'latency':
      return stageProgress.value * 0.15
    case 'download':
      return 0.15 + stageProgress.value * 0.55
    case 'upload':
      return 0.7 + stageProgress.value * 0.3
    default:
      return 1
  }
})

/** 阶段主色（CSS 变量字符串，落到 .dial 的 --phase-* 变量上）：延迟主色 → 下载成功色 → 上传警告色。 */
const PHASE_COLORS: Record<SpeedPhase, string> = {
  latency: 'var(--el-color-primary)',
  download: 'var(--el-color-success)',
  upload: 'var(--el-color-warning)',
  done: 'var(--el-color-success)',
}

/** 渐变深端：与主色同族的 dark-2，避免写死紫色 */
const PHASE_DEEPS: Record<SpeedPhase, string> = {
  latency: 'var(--el-color-primary-dark-2)',
  download: 'var(--el-color-success-dark-2)',
  upload: 'var(--el-color-warning-dark-2)',
  done: 'var(--el-color-success-dark-2)',
}

const phaseColor = computed(() => PHASE_COLORS[phase.value])
const phaseDeep = computed(() => PHASE_DEEPS[phase.value])

const PHASE_LABEL_KEYS: Record<SpeedPhase, string> = {
  latency: 'pages.speedTest.phaseLatency',
  download: 'pages.speedTest.phaseDownload',
  upload: 'pages.speedTest.phaseUpload',
  done: 'pages.speedTest.phaseDone',
}
const phaseLabel = computed(() => t(PHASE_LABEL_KEYS[phase.value]))

/** 圆心数字：测速中显示瞬时速率；完成后显示下载速率。 */
const centerSpeed = computed(() => {
  const mbps = result.value ? result.value.downloadMbps : instantMbps.value
  return formatMbps(mbps)
})

/* ------------------------- SVG 几何 ------------------------- */

/**
 * 圆盘几何。
 *
 * 🔴 尺寸只有这一处可改：.dial 的 CSS 宽高 = SIZE，SVG 的 viewBox 也 = SIZE，
 * 两边必须同步（否则圆盘和弧线对不齐）。用户反馈原 288px 太大，占屏一半，
 * 按「缩小 3/10」的要求改成 ~202px，所有半径系数同比缩放。
 */
const SIZE = 202
const CENTER = SIZE / 2
const R_OUTER = 94 // 外层虚线环（原 130 × 0.724）
const R_ARC = 81 // 中层进度弧（原 112 × 0.724）
const R_TICK = 66 // 内层刻度点（原 92 × 0.724）

/** 进度弧 path（270° 开口，从 135° 顺时针到 405°）。 */
const ARC_SPAN = 270
const ARC_START = 135

/** 返回 polar。 */
function polar(angleDeg: number, radius: number): { x: number; y: number } {
  const rad = ((angleDeg - 90) * Math.PI) / 180
  return { x: CENTER + radius * Math.cos(rad), y: CENTER + radius * Math.sin(rad) }
}

const arcPath = computed(() => {
  const endAngle = ARC_START + ARC_SPAN * totalProgress.value
  const start = polar(ARC_START, R_ARC)
  const end = polar(endAngle, R_ARC)
  const largeArc = ARC_SPAN * totalProgress.value > 180 ? 1 : 0
  return `M ${start.x} ${start.y} A ${R_ARC} ${R_ARC} 0 ${largeArc} 1 ${end.x} ${end.y}`
})

const fullArcPath = (() => {
  const start = polar(ARC_START, R_ARC)
  const end = polar(ARC_START + ARC_SPAN, R_ARC)
  return `M ${start.x} ${start.y} A ${R_ARC} ${R_ARC} 0 1 1 ${end.x} ${end.y}`
})()

/** 刻度点：每 10% 一个。 */
const ticks = Array.from({ length: 10 }, (_, i) => {
  const angle = ARC_START + ARC_SPAN * ((i + 1) / 10)
  return { ...polar(angle, R_TICK), lit: 0 }
})
const litTickIndex = computed(() => Math.floor(totalProgress.value * 10))

/* ------------------------- 海浪背景 ------------------------- */

/**
 * 海浪翻涌背景：三层错速平移的正弦波，圆形裁切在底盘内，
 * 作为**内圆背景**铺到中心文字后方（波面基线在盘中央偏下，
 * 淡色不抢字）。波形以 SIZE（202px）为周期、从 x=-period 画到
 * x=SIZE+period，平移恰好 -SIZE 后与起始完全重合，无缝循环。
 * 三层不同 y / 振幅 / 时长做视差；测速运行时整体加速、水位随进度上涨。
 */
function wavePath(y: number, amp: number, period: number): string {
  let d = `M ${-period} ${y}`
  for (let x = -period; x < SIZE + period; x += period) {
    d += ` q ${period / 4} ${-amp} ${period / 2} 0 q ${period / 4} ${amp} ${period / 2} 0`
  }
  d += ` L ${SIZE + period} ${SIZE + 24} L ${-period} ${SIZE + 24} Z`
  return d
}

/** 海浪：颜色走 CSS 类（主题 token），这里只留几何与动画类名 */
const WAVES = [
  { d: wavePath(118, 10, SIZE), cls: 'wave wave-1', opacity: 0.95 },
  { d: wavePath(133, 8, SIZE), cls: 'wave wave-2', opacity: 0.85 },
  { d: wavePath(148, 7, SIZE), cls: 'wave wave-3', opacity: 0.18 },
]

/** 水位：待机时波面偏下（避开文字），随测速进度涨到最高。 */
const waveRise = computed(() => (1 - totalProgress.value) * 14)

/* ------------------------- 控制 ------------------------- */

async function onToggle(): Promise<void> {
  if (isRunning.value) {
    tester.cancel()
    return
  }
  isRunning.value = true
  result.value = null
  Object.assign(metrics, { latencyMs: 0, jitterMs: 0, downloadMbps: 0, uploadMbps: 0 })
  phase.value = 'latency'
  stageProgress.value = 0
  instantMbps.value = 0

  try {
    const r = await tester.run({
      onProgress: (p) => {
        phase.value = p.phase
        stageProgress.value = p.stageProgress
        instantMbps.value = p.instantMbps
      },
    })
    result.value = r
    Object.assign(metrics, {
      latencyMs: r.latencyMs,
      jitterMs: r.jitterMs,
      downloadMbps: r.downloadMbps,
      uploadMbps: r.uploadMbps,
    })
    phase.value = 'done'
    stageProgress.value = 1
    instantMbps.value = r.downloadMbps
    history.value = [
      {
        // 🔴 统一 yyyy-MM-dd HH:mm:ss（手写补零，不依赖 locale）
        time: formatDateTimeFull(new Date(r.finishedAt)),
        latency: r.latencyMs,
        download: r.downloadMbps,
        upload: r.uploadMbps,
      },
      ...history.value,
    ].slice(0, HISTORY_MAX)
    saveHistory()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.speedTest.failed', { msg: cause instanceof Error ? cause.message : String(cause) }))
  } finally {
    isRunning.value = false
  }
}

/** 清空历史。 */
function clearHistory(): void {
  history.value = []
  saveHistory()
}

onBeforeUnmount(() => tester.cancel())

const METRIC_CARDS = computed(() => [
  { label: t('pages.speedTest.metricLatency'), value: metrics.latencyMs ? `${metrics.latencyMs} ms` : '—', extra: metrics.latencyMs ? latencyGrade(metrics.latencyMs).label : '', tone: 'primary' },
  { label: t('pages.speedTest.metricJitter'), value: metrics.jitterMs ? `${metrics.jitterMs} ms` : '—', extra: '', tone: 'primary' },
  { label: t('pages.speedTest.metricDownload'), value: metrics.downloadMbps ? `${metrics.downloadMbps.toFixed(2)} Mbps` : '—', extra: '', tone: 'success' },
  { label: t('pages.speedTest.metricUpload'), value: metrics.uploadMbps ? `${metrics.uploadMbps.toFixed(2)} Mbps` : '—', extra: '', tone: 'warning' },
])
</script>

<template>
  <div class="speed-test">
    <div class="dial-wrap">
      <div
        class="dial"
        :class="{ 'is-running': isRunning }"
        :style="{ '--phase-color': phaseColor, '--phase-deep': phaseDeep }"
        role="button"
        tabindex="0"
        @click="onToggle"
        @keydown.enter="onToggle"
        @keydown.space.prevent="onToggle"
      >
        <span class="dial-halo" aria-hidden="true" />
        <svg :width="SIZE" :height="SIZE" :viewBox="`0 0 ${SIZE} ${SIZE}`">
          <defs>
            <!-- 🔴 SVG 渐变色标吃不到 attribute 里的 var()，颜色统一走 class + CSS -->
            <linearGradient id="speed-arc-grad" x1="0%" y1="0%" x2="100%" y2="100%">
              <stop offset="0%" class="arc-stop-a" />
              <stop offset="100%" class="arc-stop-b" />
            </linearGradient>
            <!-- 底盘：跟随主题（浅色=白盘微灰，深色=深盘） -->
            <radialGradient id="speed-dial-bg" cx="50%" cy="45%" r="62%">
              <stop offset="0%" class="dial-stop-a" />
              <stop offset="72%" class="dial-stop-b" />
              <stop offset="100%" class="dial-stop-c" />
            </radialGradient>
          </defs>

          <!-- 底盘：纯白圆。
               🔴 半径必须 ≤ CENTER（101）：早期写 R_OUTER+14=108，超出 SVG 视窗，
               底盘上下被平切一刀（这就是「网速盘显示不全」的真正根因 ——
               第一轮修 overflow 滚动没用，因为裁切发生在 SVG 内部）。 -->
          <circle :cx="CENTER" :cy="CENTER" :r="CENTER - 1" fill="url(#speed-dial-bg)" class="dial-plate" />

          <!-- 海浪翻涌背景。
               🔴 clip-path 与水位位移必须分两层：同一 <g> 上既 clip 又 transform 时，
               SVG 的裁剪区域会跟着 transform 一起位移，波浪圆与按钮内圆错位、
               顶部被平切（实机踩过）。外层只裁剪，内层只位移。 -->
          <clipPath id="speed-dial-clip">
            <circle :cx="CENTER" :cy="CENTER" :r="CENTER - 1" />
          </clipPath>
          <g clip-path="url(#speed-dial-clip)">
            <g
              :style="{ transform: `translateY(${waveRise}px)`, transition: 'transform 0.5s ease' }"
            >
              <path
                v-for="(w, i) in WAVES"
                :key="i"
                :d="w.d"
                :class="w.cls"
                :opacity="w.opacity"
              />
            </g>
          </g>

          <!-- 外层：缓慢旋转虚线环 -->
          <circle
            class="outer-ring"
            :cx="CENTER"
            :cy="CENTER"
            :r="R_OUTER"
            fill="none"
            stroke-width="2"
            stroke-dasharray="4 10"
          />

          <!-- 中层：底弧 + 进度弧 -->
          <path :d="fullArcPath" fill="none" class="base-arc" stroke-width="11" stroke-linecap="round" />
          <path
            v-if="totalProgress > 0.002"
            :d="arcPath"
            fill="none"
            stroke="url(#speed-arc-grad)"
            stroke-width="11"
            stroke-linecap="round"
            class="arc-glow"
          />

          <!-- 内层：刻度点环 -->
          <circle
            v-for="(tick, i) in ticks"
            :key="i"
            class="tick"
            :class="{ 'is-lit': i < litTickIndex }"
            :cx="tick.x"
            :cy="tick.y"
            :r="i < litTickIndex ? 2.4 : 1.7"
          />
        </svg>

        <div class="dial-center">
          <div class="dial-value mono">
            {{ centerSpeed.value }}
          </div>
          <div class="dial-unit">{{ centerSpeed.unit }}</div>
          <div class="dial-phase">{{ isRunning ? phaseLabel : result ? t('pages.speedTest.clickRestart') : t('pages.speedTest.clickStart') }}</div>
        </div>
      </div>
    </div>

    <div class="cards">
      <div v-for="card in METRIC_CARDS" :key="card.label" class="metric-card">
        <span class="metric-label">{{ card.label }}</span>
        <span class="metric-value mono" :class="`is-${card.tone}`">{{ card.value }}</span>
        <el-tag v-if="card.extra" size="small" effect="plain">{{ card.extra }}</el-tag>
      </div>
    </div>

    <el-card shadow="never" class="history-card">
      <template #header>
        <div class="history-header">
          <span class="history-title">{{ t('pages.speedTest.historyTitle', { max: HISTORY_MAX }) }}</span>
          <el-button size="small" text :disabled="!history.length" :icon="Delete" @click="clearHistory">{{ t('pages.speedTest.clear') }}</el-button>
        </div>
      </template>
      <el-empty v-if="!history.length" :description="t('pages.speedTest.empty')" :image-size="64" />
      <table v-else class="history-table">
        <thead>
          <tr>
            <th>{{ t('pages.speedTest.colTime') }}</th>
            <th>{{ t('pages.speedTest.colLatency') }}</th>
            <th>{{ t('pages.speedTest.colDownload') }}</th>
            <th>{{ t('pages.speedTest.colUpload') }}</th>
          </tr>
        </thead>
        <tbody class="yd-zebra">
          <tr v-for="(row, i) in history" :key="i">
            <td class="mono">{{ row.time }}</td>
            <td class="mono">{{ row.latency }} ms</td>
            <td class="mono">{{ row.download }} Mbps</td>
            <td class="mono">{{ row.upload }} Mbps</td>
          </tr>
        </tbody>
      </table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.speed-test {
  display: flex;
  flex-direction: column;
  gap: 14px;
  align-items: center;
  padding-top: 20px;
}

.dial-wrap {
  display: flex;
  justify-content: center;
  width: 100%;
}

.dial {
  position: relative;
  cursor: pointer;
  /* 与脚本里的 SIZE 保持一致（202px）；改一边必须改另一边 */
  width: 202px;
  height: 202px;
  border-radius: 50%;
  transition: transform 0.25s ease;
  /* 盘面跟随主题（浅色=白、深色=深），外圈柔和投影保持中性 */
  box-shadow:
    0 8px 22px rgb(15 23 42 / 18%),
    0 2px 5px rgb(15 23 42 / 8%);
  background: var(--el-bg-color);

  &:focus-visible {
    outline: 2px solid var(--el-color-primary);
    outline-offset: 6px;
  }

  &.is-running {
    transform: scale(1.012);
  }

  &:hover .dial-halo {
    opacity: 0.55;
  }

  &:hover .outer-ring {
    stroke: var(--el-color-primary-light-5);
  }
}

/* SVG 渐变色标：attribute 不解析 var()，颜色只能由 CSS 提供 */
.arc-stop-a {
  stop-color: var(--phase-color);
}

.arc-stop-b {
  stop-color: var(--phase-deep);
}

.dial-stop-a {
  stop-color: var(--el-bg-color);
}

.dial-stop-b {
  stop-color: var(--el-fill-color-light);
}

.dial-stop-c {
  stop-color: var(--el-fill-color);
}

/**
 * 发光环：独立的绝对定位圆，用 box-shadow 做<b>缓慢呼吸</b>。
 *
 * 为什么不给 <circle> 加动画：SVG 的 stroke 发光在 Chromium 里走
 * filter: drop-shadow，每帧重绘代价高（圆环直径接近 300px），
 * 测速时还有高频进度更新，两者叠加会掉帧。用一个普通 div 的
 * box-shadow 交给合成层处理，成本低且能真正做「缓慢」的 2.6s 呼吸。
 */
.dial-halo {
  position: absolute;
  inset: -6px;
  border-radius: 50%;
  pointer-events: none;
  opacity: 0;
  transition: opacity 0.3s ease;
  box-shadow:
    0 0 0 1px color-mix(in srgb, var(--el-color-primary) 35%, transparent),
    0 0 14px 2px color-mix(in srgb, var(--el-color-primary) 28%, transparent);
}

.dial.is-running .dial-halo {
  opacity: 1;
  animation: dial-breathe 2.6s ease-in-out infinite;
}

@keyframes dial-breathe {
  0%,
  100% {
    box-shadow:
      0 0 0 1px color-mix(in srgb, var(--el-color-primary) 30%, transparent),
      0 0 10px 1px color-mix(in srgb, var(--el-color-primary) 18%, transparent);
  }

  50% {
    box-shadow:
      0 0 0 3px color-mix(in srgb, var(--el-color-primary) 45%, transparent),
      0 0 26px 6px color-mix(in srgb, var(--el-color-primary) 34%, transparent);
  }
}

.outer-ring {
  stroke: var(--el-border-color-lighter);
  /* = SIZE / 2（以前写死 140px = 280/2，圆盘缩到 202 后必须同步，否则旋转会偏心） */
  transform-origin: 101px 101px;
  animation: dial-spin 24s linear infinite;
}

/* 底弧（进度轨道的静止部分） */
.base-arc {
  stroke: var(--el-border-color-extra-light);
}

/* 刻度点：未点亮走边框色，点亮走当前阶段主色 */
.tick {
  fill: var(--el-border-color-lighter);
}

.tick.is-lit {
  fill: var(--phase-color);
}

.dial.is-running .outer-ring {
  animation-duration: 6s;
}

@keyframes dial-spin {
  to {
    transform: rotate(360deg);
  }
}

.arc-glow {
  filter: drop-shadow(0 0 6px color-mix(in srgb, var(--phase-color) 55%, transparent));
}

/* ── 海浪翻涌 ── */
/* 平移一个周期（202px）即无缝循环；三层错速产生视差翻涌感 */
.wave {
  animation: wave-drift 14s linear infinite;
  will-change: transform;
}

.wave-1 {
  fill: var(--el-fill-color-light);
  animation-duration: 16s;
}

.wave-2 {
  fill: var(--el-fill-color);
  animation-duration: 11s;
  animation-direction: reverse;
}

.wave-3 {
  fill: var(--el-color-primary);
  animation-duration: 8s;
}

/* 测速运行中波流加速（保留各自的比例关系） */
.dial.is-running .wave-1 {
  animation-duration: 6s;
}

.dial.is-running .wave-2 {
  animation-duration: 4.2s;
}

.dial.is-running .wave-3 {
  animation-duration: 3s;
}

@keyframes wave-drift {
  to {
    transform: translateX(-202px);
  }
}

.dial-center {
  position: absolute;
  inset: 0;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 2px;
  pointer-events: none;
}

/* 盘面文字一律走主题 token：浅色主题下是深字、深色主题自动变浅字 */
.dial-value {
  /* 圆盘缩到 202px 后字号同比收：38 → 27，否则数字会把弧线挤满 */
  font-size: calc(var(--ydl-font-base) + 13px);
  font-weight: 700;
  line-height: 1.1;
  color: var(--el-text-color-primary);
  font-variant-numeric: tabular-nums;
}

.dial-unit {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.dial-phase {
  margin-top: 4px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: Consolas, monospace;
}

.cards {
  display: grid;
  grid-template-columns: repeat(4, minmax(120px, 150px));
  gap: 10px;
  width: 100%;
  justify-content: center;
}

.metric-card {
  display: flex;
  flex-direction: column;
  gap: 4px;
  align-items: center;
  padding: 12px 8px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--el-border-radius-base);
}

.metric-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.metric-value {
  font-size: var(--ydl-font-md);
  font-weight: 600;

  &.is-primary {
    color: var(--el-color-primary);
  }

  &.is-success {
    color: var(--el-color-success);
  }

  &.is-warning {
    color: var(--el-color-warning);
  }
}

.history-card {
  width: 100%;
}

.history-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.history-title {
  font-weight: 600;
}

.history-table {
  width: 100%;
  border-collapse: collapse;
  font-size: var(--ydl-font-xs);

  th,
  td {
    padding: 7px 12px;
    text-align: left;
  }

  th {
    color: var(--el-text-color-secondary);
    font-weight: 600;
    border-bottom: 1px solid var(--el-border-color-lighter);
  }

  td {
    color: var(--el-text-color-regular);
  }
}
</style>
