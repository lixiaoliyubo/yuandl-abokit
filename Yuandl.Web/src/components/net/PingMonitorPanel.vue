<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import { HostMessageNames, type PingDonePayload, type PingOutputPayload } from '@/api/messages'
import { usePageTask } from '@/composables/usePageTask'
import { Download, VideoPause, VideoPlay } from '@element-plus/icons-vue'

/**
 * 持续网络监控面板（Ping 页 Tab 2）
 * ----------------------------------------------------------------------------
 * 复用宿主 `native.Ping`（count=1 循环调用），逐次解析延迟并绘制实时折线，
 * 丢包标红；统计 min/avg/max/丢包率；支持导出 CSV 与中途停止。
 */

const { t } = useI18n()

const nativeBridgeAvailable = isDomainAvailable('native')

const host = ref('www.baidu.com')
const intervalSec = ref(1)
const isRunning = ref(false)

interface Sample {
  index: number
  time: string
  /** 延迟 ms；null = 丢包 */
  latency: number | null
}

const samples = ref<Sample[]>([])
const MAX_POINTS = 240 // 图上最多画最近 240 个点

const stats = computed(() => {
  const ok = samples.value.filter((s) => s.latency !== null) as (Sample & { latency: number })[]
  const lossRate = samples.value.length ? ((samples.value.length - ok.length) / samples.value.length) * 100 : 0
  if (!ok.length) return { min: '—', avg: '—', max: '—', loss: `${lossRate.toFixed(1)}%` }
  const vals = ok.map((s) => s.latency)
  const avg = vals.reduce((a, b) => a + b, 0) / vals.length
  return {
    min: `${Math.min(...vals).toFixed(1)} ms`,
    avg: `${avg.toFixed(1)} ms`,
    max: `${Math.max(...vals).toFixed(1)} ms`,
    loss: `${lossRate.toFixed(1)}%`,
  }
})

/* ------------------------- 折线图（SVG 手绘，零依赖） ------------------------- */

const CHART_W = 860
const CHART_H = 200
const PAD = 28

const yMax = computed(() => {
  const vals = samples.value.filter((s) => s.latency !== null).map((s) => s.latency as number)
  if (!vals.length) return 100
  return Math.max(50, Math.ceil((Math.max(...vals) * 1.2) / 10) * 10)
})

/** 最近 MAX_POINTS 个点映射为折线坐标。 */
const chartPoints = computed(() => {
  const view = samples.value.slice(-MAX_POINTS)
  const n = Math.max(view.length - 1, 1)
  return view
    .map((s, i) => {
      const x = PAD + (i / n) * (CHART_W - PAD * 2)
      const y = s.latency === null ? null : PAD + (1 - s.latency / yMax.value) * (CHART_H - PAD * 2)
      return { x, y, latency: s.latency }
    })
    .filter((p) => p.y !== null)
})

const polylineD = computed(() => chartPoints.value.map((p) => `${p.x.toFixed(1)},${(p.y as number).toFixed(1)}`).join(' '))

/** 折线上的数据点（剔除丢包点，供画圆点用）。 */
const dotPoints = computed(() => chartPoints.value.filter((p) => p.y !== null) as { x: number; y: number }[])

/** 丢包点（红色叉标）——丢包点无 y，按相邻有值点的均值高度放。 */
const lossMarks = computed(() => {
  const view = samples.value.slice(-MAX_POINTS)
  const n = Math.max(view.length - 1, 1)
  return view
    .map((s, i) => ({ s, x: PAD + (i / n) * (CHART_W - PAD * 2), i }))
    .filter(({ s }) => s.latency === null)
    .map(({ x }) => ({ x, y: CHART_H / 2 }))
})

/* ------------------------- 监控循环 ------------------------- */

let stopFlag = false
let currentTaskId: string | null = null
let pendingResolve: (() => void) | null = null
let unsubOutput: (() => void) | null = null
let unsubDone: (() => void) | null = null
let outputBuf = ''

/** 解析延迟。 */
function parseLatency(text: string): number | null {
  const m = text.match(/(?:time|时间)[=<]\s*([\d.]+)\s*ms/i)
  return m ? Number(m[1]) : null
}

/** 安装监听器。 */
function installListeners(): void {
  if (unsubOutput) return
  unsubOutput = onHostEvent<PingOutputPayload>(HostMessageNames.PingOutput, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) outputBuf += payload.line + '\n'
  })
  unsubDone = onHostEvent<PingDonePayload>(HostMessageNames.PingDone, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      currentTaskId = null
      pendingResolve?.()
      pendingResolve = null
    }
  })
}

/** 卸载监听器。 */
function uninstallListeners(): void {
  unsubOutput?.()
  unsubDone?.()
  unsubOutput = null
  unsubDone = null
}

/** 返回 Ping。 */
async function pingOnce(): Promise<number | null> {
  outputBuf = ''
  const result = await hostApi.native.ping(host.value.trim(), 32, 2000, 1)
  currentTaskId = result.taskId
  await new Promise<void>((resolve) => {
    pendingResolve = resolve
    // 宿主 6 秒兜底：万一 done 事件丢失不至卡死
    setTimeout(() => {
      if (pendingResolve === resolve) {
        pendingResolve = null
        currentTaskId = null
        resolve()
      }
    }, 6000)
  })
  return parseLatency(outputBuf)
}

/** 启动监控。 */
async function startMonitor(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!host.value.trim()) {
    ElMessage.warning('请输入主机地址')
    return
  }

  stopFlag = false
  isRunning.value = true
  samples.value = []
  installListeners()

  try {
    let index = 0
    while (!stopFlag) {
      let latency: number | null = null
      try {
        latency = await pingOnce()
      } catch (cause: unknown) {
        ElMessage.error(`Ping 失败：${cause instanceof Error ? cause.message : String(cause)}`)
        break
      }
      // 被「停止」中断的那一次不计入统计：否则会凭空多出一条丢包，污染丢包率
      if (stopFlag) break
      index++
      samples.value = [
        ...samples.value,
        { index, time: new Date().toLocaleTimeString('zh-CN', { hour12: false }), latency },
      ].slice(-MAX_POINTS * 2) // 原始数据多留一倍，统计更准
      await new Promise<void>((resolve) => setTimeout(resolve, Math.max(intervalSec.value, 0.2) * 1000))
    }
  } finally {
    uninstallListeners()
    isRunning.value = false
  }
}

/**
 * 停止监控。
 *
 * 🔴 不能只置 `stopFlag`：此时可能有一次 ping.exe 正在跑（超时最长 2 秒 ×上限），
 *    要立刻杀掉它，否则「停止」点下去画面还会僵住一两秒。杀了之后手动 resolve
 *    在等的那次 ping —— done 事件因为 taskId 已清空不会再匹配。
 */
async function stopMonitor(): Promise<void> {
  stopFlag = true
  const taskId = currentTaskId
  currentTaskId = null
  pendingResolve?.()
  pendingResolve = null
  if (!taskId) return
  try {
    await hostApi.native.pingCancel(taskId)
  } catch {
    /* 已结束 */
  }
}

/** 监控在跑 → 登记为页面任务：关闭标签页前确认，确认后杀掉在飞的 ping。 */
usePageTask({
  id: 'ping-monitor',
  label: 'pages.pingMonitor.taskMonitoring',
  active: computed(() => isRunning.value),
  stop: stopMonitor,
})

/* ------------------------- 导出 CSV ------------------------- */

async function exportCsv(): Promise<void> {
  if (!samples.value.length) return
  // 🔴 CSV 的**列名**是数据格式（下游脚本按列名解析）→ 保持中文不译；
  //    但「丢包」占位值和提示消息是**文案** → 走词条。
  const lines = [
    '序号,时间,延迟(ms)',
    ...samples.value.map(
      (s) => `${s.index},${s.time},${s.latency ?? t('pages.pingMonitor.csvLoss')}`,
    ),
  ]
  const csv = '\ufeff' + lines.join('\r\n')
  try {
    await navigator.clipboard.writeText(csv)
    ElMessage.success(t('pages.pingMonitor.csvCopied'))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.pingMonitor.csvFailed', {
        msg: cause instanceof Error ? cause.message : String(cause),
      }),
    )
  }
}

onBeforeUnmount(() => {
  // 卸载即停：宿主 ping.exe 不杀会挂到自己的超时结束
  void stopMonitor()
  uninstallListeners()
})
</script>

<template>
  <div class="monitor">
    <el-card shadow="never">
      <div class="options">
        <span class="label">{{ t('pages.pingMonitor.hostLabel') }}</span>
        <el-input v-model="host" class="host" placeholder="www.baidu.com" :disabled="isRunning" />
        <span class="label">{{ t('pages.pingMonitor.intervalLabel') }}</span>
        <el-input-number v-model="intervalSec" :min="0.2" :max="30" :step="0.5" :disabled="isRunning" />
        <el-button v-if="!isRunning" type="primary" :icon="VideoPlay" @click="startMonitor">{{ t('pages.pingMonitor.start') }}</el-button>
        <el-button v-else type="danger" :icon="VideoPause" @click="stopMonitor">{{ t('pages.pingMonitor.stop') }}</el-button>
        <el-button :disabled="!samples.length" :icon="Download" @click="exportCsv">{{ t('pages.pingMonitor.exportCsv') }}</el-button>
      </div>
    </el-card>

    <div class="stats">
      <div class="stat-card">
        <span class="stat-label">{{ t('pages.pingMonitor.count') }}</span>
        <span class="stat-value mono">{{ samples.length }}</span>
      </div>
      <div class="stat-card">
        <span class="stat-label">{{ t('pages.pingMonitor.min') }}</span>
        <span class="stat-value mono">{{ stats.min }}</span>
      </div>
      <div class="stat-card">
        <span class="stat-label">{{ t('pages.pingMonitor.avg') }}</span>
        <span class="stat-value mono">{{ stats.avg }}</span>
      </div>
      <div class="stat-card">
        <span class="stat-label">{{ t('pages.pingMonitor.max') }}</span>
        <span class="stat-value mono">{{ stats.max }}</span>
      </div>
      <div class="stat-card" :class="{ 'is-loss': samples.length && stats.loss !== '0.0%' }">
        <span class="stat-label">{{ t('pages.pingMonitor.loss') }}</span>
        <span class="stat-value mono">{{ stats.loss }}</span>
      </div>
    </div>

    <el-card shadow="never">
      <template #header>
        <span class="chart-title">{{ t('pages.pingMonitor.chartTitle', { count: Math.min(samples.length, 240) }) }}</span>
      </template>
      <div v-if="!samples.length" class="chart-empty">{{ t('pages.pingMonitor.chartEmpty') }}</div>
      <svg v-else :viewBox="`0 0 ${CHART_W} ${CHART_H}`" class="chart">
        <!-- 横向参考线 -->
        <line
          v-for="i in 4"
          :key="i"
          :x1="PAD"
          :x2="CHART_W - PAD"
          :y1="PAD + ((CHART_H - PAD * 2) / 4) * (i - 1)"
          :y2="PAD + ((CHART_H - PAD * 2) / 4) * (i - 1)"
          stroke="var(--el-border-color-lighter)"
          stroke-dasharray="3 5"
        />
        <text :x="PAD - 6" :y="PAD + 4" text-anchor="end" class="axis-text">{{ yMax }}</text>
        <text :x="PAD - 6" :y="CHART_H - PAD + 4" text-anchor="end" class="axis-text">0</text>
        <!-- 丢包标记 -->
        <g v-for="(mark, i) in lossMarks" :key="`loss-${i}`" class="loss-mark">
          <line :x1="mark.x - 4" :y1="mark.y - 4" :x2="mark.x + 4" :y2="mark.y + 4" />
          <line :x1="mark.x - 4" :y1="mark.y + 4" :x2="mark.x + 4" :y2="mark.y - 4" />
        </g>
        <!-- 延迟折线 -->
        <polyline :points="polylineD" fill="none" stroke="var(--el-color-primary)" stroke-width="1.6" />
        <!-- 数据点 -->
        <circle
          v-for="(p, i) in dotPoints"
          :key="i"
          :cx="p.x"
          :cy="p.y"
          :r="1.8"
          fill="var(--el-color-primary)"
        />
      </svg>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.monitor {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.options {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.label {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.host {
  flex: 1;
  min-width: 200px;
}

.stats {
  display: grid;
  grid-template-columns: repeat(5, 1fr);
  gap: 10px;
}

.stat-card {
  display: flex;
  flex-direction: column;
  gap: 4px;
  align-items: center;
  padding: 10px 8px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--el-border-radius-base);
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.stat-value {
  font-size: var(--yd-font-md);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.stat-card.is-loss .stat-value {
  color: var(--el-color-danger);
}

.chart-title {
  font-weight: 600;
}

.chart {
  width: 100%;
  height: 200px;
}

.axis-text {
  font-size: var(--yd-font-xs);
  fill: var(--el-text-color-secondary);
}

.loss-mark line {
  stroke: var(--el-color-danger);
  stroke-width: 1.6;
}

.chart-empty {
  padding: 60px 0;
  text-align: center;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.mono {
  font-family: Consolas, monospace;
}
</style>
