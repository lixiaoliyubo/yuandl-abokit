<script setup lang="ts">
import { computed, onBeforeUnmount, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { SpeedTester, formatMbps, latencyGrade, type SpeedPhase, type SpeedTestResult } from '@/utils/speedTest'

/**
 * 网速测试面板（Ping 页 Tab 3）
 * ----------------------------------------------------------------------------
 * SVG 三层圆环仪表盘：外层缓慢旋转虚线环（idle 常转）、中层渐变粗进度弧
 * （延迟 0–15% → 下载 15–70% → 上传 70–100%）、内层刻度点环。
 * 点击圆盘开始/停止。历史记录 localStorage 持久化（最多 20 条）。
 */

const HISTORY_KEY = 'yd-speedtest-history'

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

function loadHistory(): HistoryRow[] {
  try {
    return JSON.parse(localStorage.getItem(HISTORY_KEY) ?? '[]') as HistoryRow[]
  } catch {
    return []
  }
}

function saveHistory(): void {
  localStorage.setItem(HISTORY_KEY, JSON.stringify(history.value.slice(0, 20)))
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

const SIZE = 340
const CENTER = SIZE / 2
const R_OUTER = 158 // 外层虚线环
const R_ARC = 136 // 中层进度弧
const R_TICK = 112 // 内层刻度点

/** 进度弧 path（270° 开口，从 135° 顺时针到 405°）。 */
const ARC_SPAN = 270
const ARC_START = 135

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
        time: new Date(r.finishedAt).toLocaleString('zh-CN', { hour12: false }),
        latency: r.latencyMs,
        download: r.downloadMbps,
        upload: r.uploadMbps,
      },
      ...history.value,
    ].slice(0, 20)
    saveHistory()
  } catch (cause: unknown) {
    ElMessage.error(`测速失败：${cause instanceof Error ? cause.message : String(cause)}`)
  } finally {
    isRunning.value = false
  }
}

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
      <div class="dial" :class="{ 'is-running': isRunning }" role="button" tabindex="0" @click="onToggle" @keydown.enter="onToggle">
        <svg :width="SIZE" :height="SIZE" :viewBox="`0 0 ${SIZE} ${SIZE}`">
          <defs>
            <linearGradient id="speed-arc-grad" x1="0%" y1="0%" x2="100%" y2="100%">
              <stop offset="0%" :stop-color="phaseColor" />
              <stop offset="100%" stop-color="#9033ff" />
            </linearGradient>
          </defs>

          <!-- 外层：缓慢旋转虚线环 -->
          <circle
            class="outer-ring"
            :cx="CENTER"
            :cy="CENTER"
            :r="R_OUTER"
            fill="none"
            stroke="var(--el-border-color)"
            stroke-width="2"
            stroke-dasharray="4 10"
          />

          <!-- 中层：底弧 + 进度弧 -->
          <path :d="fullArcPath" fill="none" stroke="var(--el-fill-color)" stroke-width="12" stroke-linecap="round" />
          <path
            v-if="totalProgress > 0.002"
            :d="arcPath"
            fill="none"
            stroke="url(#speed-arc-grad)"
            stroke-width="12"
            stroke-linecap="round"
            class="arc-glow"
          />

          <!-- 内层：刻度点环 -->
          <circle
            v-for="(tick, i) in ticks"
            :key="i"
            :cx="tick.x"
            :cy="tick.y"
            :r="i < litTickIndex ? 3.5 : 2.5"
            :fill="i < litTickIndex ? phaseColor : 'var(--el-border-color)'"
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
          <span class="history-title">历史记录（最多 20 条）</span>
          <el-button size="small" text :disabled="!history.length" @click="clearHistory">清空</el-button>
        </div>
      </template>
      <el-empty v-if="!history.length" description="暂无测速记录" :image-size="64" />
      <table v-else class="history-table">
        <thead>
          <tr>
            <th>时间</th>
            <th>延迟</th>
            <th>下载</th>
            <th>上传</th>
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
}

.dial-wrap {
  display: flex;
  justify-content: center;
  width: 100%;
}

.dial {
  position: relative;
  cursor: pointer;
  border-radius: 50%;
  transition: transform 0.2s ease;

  &:focus-visible {
    outline: 2px solid var(--el-color-primary);
    outline-offset: 4px;
  }

  &.is-running {
    transform: scale(1.015);
  }

  &:hover {
    .outer-ring {
      stroke: var(--el-color-primary-light-5);
    }
  }
}

.outer-ring {
  transform-origin: 170px 170px;
  animation: dial-spin 24s linear infinite;
}

@keyframes dial-spin {
  to {
    transform: rotate(360deg);
  }
}

.arc-glow {
  filter: drop-shadow(0 0 6px var(--el-color-primary-light-5));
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

.dial-value {
  font-size: 44px;
  font-weight: 700;
  line-height: 1.1;
  color: var(--el-text-color-primary);
  font-variant-numeric: tabular-nums;
}

.dial-unit {
  font-size: 14px;
  color: var(--el-text-color-secondary);
}

.dial-phase {
  margin-top: 6px;
  font-size: 13px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.metric-value {
  font-size: 18px;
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
  font-size: 13px;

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
