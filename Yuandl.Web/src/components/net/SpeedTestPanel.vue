<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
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

/** 阶段主色：延迟蓝 → 下载绿 → 上传橙。 */
const PHASE_COLORS: Record<SpeedPhase, string> = {
  latency: '#409eff',
  download: '#67c23a',
  upload: '#e6a23c',
  done: '#67c23a',
}
const phaseColor = computed(() => PHASE_COLORS[phase.value])

const PHASE_LABELS: Record<SpeedPhase, string> = {
  latency: '测延迟中…',
  download: '下载中…',
  upload: '上传中…',
  done: '测速完成',
}
const phaseLabel = computed(() => PHASE_LABELS[phase.value])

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

const WAVES = [
  { d: wavePath(118, 10, SIZE), cls: 'wave wave-1', fill: '#e8edf4', opacity: 0.95 },
  { d: wavePath(133, 8, SIZE), cls: 'wave wave-2', fill: '#d8dee9', opacity: 0.85 },
  { d: wavePath(148, 7, SIZE), cls: 'wave wave-3', fill: '#409eff', opacity: 0.18 },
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
  { label: '延迟', value: metrics.latencyMs ? `${metrics.latencyMs} ms` : '—', extra: metrics.latencyMs ? latencyGrade(metrics.latencyMs).label : '', color: '#409eff' },
  { label: '抖动', value: metrics.jitterMs ? `${metrics.jitterMs} ms` : '—', extra: '', color: '#409eff' },
  { label: '下载', value: metrics.downloadMbps ? `${metrics.downloadMbps.toFixed(2)} Mbps` : '—', extra: '', color: '#67c23a' },
  { label: '上传', value: metrics.uploadMbps ? `${metrics.uploadMbps.toFixed(2)} Mbps` : '—', extra: '', color: '#e6a23c' },
])
</script>

<template>
  <div class="speed-test">
    <div class="dial-wrap">
      <div
        class="dial"
        :class="{ 'is-running': isRunning }"
        role="button"
        tabindex="0"
        @click="onToggle"
        @keydown.enter="onToggle"
        @keydown.space.prevent="onToggle"
      >
        <span class="dial-halo" aria-hidden="true" />
        <svg :width="SIZE" :height="SIZE" :viewBox="`0 0 ${SIZE} ${SIZE}`">
          <defs>
            <linearGradient id="speed-arc-grad" x1="0%" y1="0%" x2="100%" y2="100%">
              <stop offset="0%" :stop-color="phaseColor" />
              <stop offset="100%" stop-color="#9033ff" />
            </linearGradient>
            <!-- 白色底盘：由中心向外微微发灰，让白色圆盘在深色主题里也有边界感 -->
            <radialGradient id="speed-dial-bg" cx="50%" cy="45%" r="62%">
              <stop offset="0%" stop-color="#ffffff" />
              <stop offset="72%" stop-color="#f7f9fc" />
              <stop offset="100%" stop-color="#eef2f7" />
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
                :fill="w.fill"
                :opacity="w.opacity"
                :class="w.cls"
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
            stroke="#d8dee9"
            stroke-width="2"
            stroke-dasharray="4 10"
          />

          <!-- 中层：底弧 + 进度弧 -->
          <path :d="fullArcPath" fill="none" stroke="#e8edf4" stroke-width="11" stroke-linecap="round" />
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
            :cx="tick.x"
            :cy="tick.y"
            :r="i < litTickIndex ? 2.4 : 1.7"
            :fill="i < litTickIndex ? phaseColor : '#dde3ec'"
          />
        </svg>

        <div class="dial-center">
          <div class="dial-value mono">
            {{ centerSpeed.value }}
          </div>
          <div class="dial-unit">{{ centerSpeed.unit }}</div>
          <div class="dial-phase">{{ isRunning ? phaseLabel : result ? '点击重新测速' : '点击开始测速' }}</div>
        </div>
      </div>
    </div>

    <div class="cards">
      <div v-for="card in METRIC_CARDS" :key="card.label" class="metric-card">
        <span class="metric-label">{{ card.label }}</span>
        <span class="metric-value mono" :style="{ color: card.color }">{{ card.value }}</span>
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
  /* 白色圆盘的立体感：外圈柔和投影 + 顶部内高光 */
  box-shadow:
    0 8px 22px rgb(15 23 42 / 12%),
    0 2px 5px rgb(15 23 42 / 6%),
    inset 0 1px 0 rgb(255 255 255 / 90%);
  background: #fff;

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
    0 0 0 1px rgb(64 158 255 / 35%),
    0 0 14px 2px rgb(64 158 255 / 28%);
}

.dial.is-running .dial-halo {
  opacity: 1;
  animation: dial-breathe 2.6s ease-in-out infinite;
}

@keyframes dial-breathe {
  0%,
  100% {
    box-shadow:
      0 0 0 1px rgb(64 158 255 / 30%),
      0 0 10px 1px rgb(64 158 255 / 18%);
  }

  50% {
    box-shadow:
      0 0 0 3px rgb(64 158 255 / 45%),
      0 0 26px 6px rgb(64 158 255 / 34%);
  }
}

.outer-ring {
  /* = SIZE / 2（以前写死 140px = 280/2，圆盘缩到 202 后必须同步，否则旋转会偏心） */
  transform-origin: 101px 101px;
  animation: dial-spin 24s linear infinite;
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
  filter: drop-shadow(0 0 6px var(--el-color-primary-light-5));
}

/* ── 海浪翻涌 ── */
/* 平移一个周期（202px）即无缝循环；三层错速产生视差翻涌感 */
.wave {
  animation: wave-drift 14s linear infinite;
  will-change: transform;
}

.wave-1 {
  animation-duration: 16s;
}

.wave-2 {
  animation-duration: 11s;
  animation-direction: reverse;
}

.wave-3 {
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

/* 白底上的文字一律用深色固定值：主题变量在深色主题下会变成浅色，
   压在白色圆盘上直接看不见（这是「圆内数字消失」这类 bug 的成因）。 */
.dial-value {
  /* 圆盘缩到 202px 后字号同比收：38 → 27，否则数字会把弧线挤满 */
  font-size: calc(var(--yd-font-base) + 13px);
  font-weight: 700;
  line-height: 1.1;
  color: #1f2733;
  font-variant-numeric: tabular-nums;
}

.dial-unit {
  font-size: var(--yd-font-xs);
  color: #7a8699;
}

.dial-phase {
  margin-top: 4px;
  font-size: var(--yd-font-xs);
  color: #94a1b2;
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.metric-value {
  font-size: var(--yd-font-md);
  font-weight: 600;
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
  font-size: var(--yd-font-xs);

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
