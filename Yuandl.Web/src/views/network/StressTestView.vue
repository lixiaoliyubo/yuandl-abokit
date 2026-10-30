<script setup lang="ts">

/**
 * 网站压力测试 —— 宿主 HttpClient 并发池（浏览器 fetch 受每域 6 连接限制压不上去）
 * ----------------------------------------------------------------------------
 * 流程：填目标 → 勾选"仅压测自有服务"确认 → 启动 → 每 500ms 轮询快照 → 出最终报告。
 */
import { ref, computed, onBeforeUnmount } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { VideoPlay, VideoPause, Delete } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'
import { stressTest, isDomainAvailable } from '@/api/host'
import { usePageTask } from '@/composables/usePageTask'
import type { StressReport, StressSnapshot } from '@/types/host'
defineOptions({ name: "debugging-stress-test" });

const { t } = useI18n()

const bridgeOk = isDomainAvailable('native')

const url = ref('http://127.0.0.1:5173/')
const method = ref('GET')
const concurrency = ref(20)
const duration = ref(15)
const timeoutMs = ref(10_000)
const headers = ref('')
const body = ref('')
const acknowledged = ref(false)

const running = ref(false)
const taskId = ref('')
const snapshot = ref<StressSnapshot | null>(null)
const report = ref<StressReport | null>(null)
const errorMsg = ref('')
const elapsedText = ref('0.0s')

let timer: number | undefined

const METHODS = ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'HEAD']

const progress = computed(() => {
  if (!snapshot.value) return 0
  const total = duration.value * 1000
  return Math.min(100, Math.round((snapshot.value.elapsedMs / Math.max(1, total)) * 100))
})

const successRate = computed(() => {
  const r = report.value
  if (!r || r.totalRequests === 0) return '—'
  return `${((r.successCount / r.totalRequests) * 100).toFixed(1)}%`
})

/** 直方图最高柱（用于算宽度百分比） */
const maxBucket = computed(() => {
  const h = report.value?.histogram ?? []
  return Math.max(1, ...h.map((b) => b.count))
})

const statusList = computed(() =>
  Object.entries(report.value?.statusCodes ?? {})
    .sort((a, b) => b[1] - a[1])
    .map(([code, count]) => ({ code, count, danger: Number(code) >= 400 })),
)

const errorList = computed(() =>
  Object.entries(report.value?.errorKinds ?? {})
    .sort((a, b) => b[1] - a[1])
    .map(([kind, count]) => ({ kind, count })),
)

/** 停止定时器。 */
function stopTimer(): void {
  if (timer !== undefined) {
    window.clearInterval(timer)
    timer = undefined
  }
}

/** 启动任务。 */
async function start(): Promise<void> {
  if (!bridgeOk) {
    ElMessage.warning(t('pages.stressTest.msgBridgeUnavailable'))
    return
  }
  if (!acknowledged.value) {
    ElMessage.warning(t('pages.stressTest.msgNeedAcknowledge'))
    return
  }
  if (!/^https?:\/\//i.test(url.value.trim())) {
    ElMessage.warning(t('pages.stressTest.msgInvalidUrl'))
    return
  }
  try {
    await ElMessageBox.confirm(
      t('pages.stressTest.confirmBody', {
        url: url.value,
        concurrency: concurrency.value,
        duration: duration.value,
      }),
      t('pages.stressTest.confirmTitle'),
      {
        confirmButtonText: t('pages.stressTest.confirmOk'),
        cancelButtonText: t('pages.stressTest.confirmCancel'),
        type: 'warning',
      },
    )
  } catch {
    return
  }

  errorMsg.value = ''
  report.value = null
  snapshot.value = null
  try {
    const r = await stressTest.start({
      url: url.value.trim(),
      method: method.value,
      concurrency: concurrency.value,
      durationSeconds: duration.value,
      timeoutMs: timeoutMs.value,
      headers: headers.value,
      body: body.value,
    })
    taskId.value = r.taskId
    running.value = true
    stopTimer()
    timer = window.setInterval(poll, 500)
  } catch (e) {
    const msg = (e as Error).message
    errorMsg.value = msg
    ElMessage.error(msg)
  }
}

/** 轮询。 */
async function poll(): Promise<void> {
  if (!taskId.value) return
  try {
    const r = await stressTest.status(taskId.value)
    if (r.running && r.snapshot) {
      snapshot.value = r.snapshot
      elapsedText.value = `${(r.snapshot.elapsedMs / 1000).toFixed(1)}s`
      return
    }
    // 结束
    stopTimer()
    running.value = false
    if (r.report) {
      report.value = r.report
      elapsedText.value = `${(r.report.durationSeconds ?? duration.value).toFixed(1)}s`
      if (r.report.error) {
        errorMsg.value = r.report.error
        ElMessage.error(r.report.error)
      } else if (r.report.canceled) {
        ElMessage.info(t('pages.stressTest.msgStopped'))
      } else {
        ElMessage.success(
          t('pages.stressTest.msgCompleted', {
            total: r.report.totalRequests,
            qps: r.report.qps,
          }),
        )
      }
    }
  } catch (e) {
    stopTimer()
    running.value = false
    errorMsg.value = (e as Error).message
  }
}

/**
 * 停止任务。
 * @param silent 关闭标签页时的静默停止（不再提示「正在停止」）
 */
async function stop(silent = false): Promise<void> {
  if (!taskId.value) return
  try {
    await stressTest.stop(taskId.value)
    if (!silent) ElMessage.info(t('pages.stressTest.msgStopping'))
  } catch (e) {
    if (!silent) ElMessage.error((e as Error).message)
  }
}

/** 重置状态。 */
function reset(): void {
  stopTimer()
  running.value = false
  taskId.value = ''
  snapshot.value = null
  report.value = null
  errorMsg.value = ''
  elapsedText.value = '0.0s'
}

/** 格式化字节。 */
function formatBytes(bytes: number): string {
  if (!bytes) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB']
  let v = bytes
  let i = 0
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024
    i++
  }
  return `${i === 0 ? v : v.toFixed(1)} ${units[i]}`
}

/** 返回桶标签。 */
function bucketLabel(from: number, to: number): string {
  if (to < 0) return `${from}+`
  return `${from}-${to}`
}

onBeforeUnmount(() => {
  stopTimer()
  // 页面卸载时若还在跑，顺手停掉，避免宿主后台一直打请求
  if (running.value && taskId.value) void stressTest.stop(taskId.value)
})

/**
 * 压测在跑 → 登记为页面任务：关闭标签页前确认，并立即让宿主停止并发请求。
 */
usePageTask({
  id: 'stress-test',
  label: 'pages.stressTest.taskRunning',
  active: computed(() => running.value),
  stop: () => stop(true),
})
</script>

<template>
  <div class="st-page">
    <el-card shadow="never">
      <div class="row-line">
        <el-select v-model="method" style="width: 110px">
          <el-option v-for="m in METHODS" :key="m" :label="m" :value="m" />
        </el-select>
        <el-input v-model="url" placeholder="https://your-service.example.com/api/ping" clearable class="grow" />
        <el-button v-if="!running" type="primary" :icon="VideoPlay" :disabled="!bridgeOk" @click="start">{{ t('pages.stressTest.btnStart') }}</el-button>
        <el-button v-else type="danger" :icon="VideoPause" @click="stop">{{ t('pages.stressTest.btnStop') }}</el-button>
        <el-button :icon="Delete" :disabled="running" @click="reset">{{ t('pages.stressTest.btnReset') }}</el-button>
      </div>

      <div class="row-line mt">
        <span class="lbl">{{ t('pages.stressTest.labelConcurrency') }}</span>
        <el-input-number v-model="concurrency" :min="1" :max="500" :step="10" controls-position="right" style="width: 120px" />
        <span class="lbl">{{ t('pages.stressTest.labelDuration') }}</span>
        <el-input-number v-model="duration" :min="1" :max="600" :step="5" controls-position="right" style="width: 120px" />
        <span class="unit">{{ t('pages.stressTest.unitSeconds') }}</span>
        <span class="lbl">{{ t('pages.stressTest.labelTimeout') }}</span>
        <el-input-number v-model="timeoutMs" :min="500" :max="120000" :step="1000" controls-position="right" style="width: 130px" />
        <span class="unit">{{ t('pages.stressTest.unitMillis') }}</span>
      </div>

      <el-collapse class="mt">
        <el-collapse-item :title="t('pages.stressTest.advTitle')" name="adv">
          <div class="adv">
            <div class="adv-col">
              <div class="lbl">{{ t('pages.stressTest.advHeadersLabel') }}</div>
              <el-input v-model="headers" type="textarea" :rows="4" placeholder="Content-Type: application/json&#10;Authorization: Bearer xxx" />
            </div>
            <div class="adv-col">
              <div class="lbl">{{ t('pages.stressTest.advBodyLabel') }}</div>
              <el-input v-model="body" type="textarea" :rows="4" placeholder='{"ping": true}' />
            </div>
          </div>
        </el-collapse-item>
      </el-collapse>

      <el-checkbox v-model="acknowledged" class="mt ack">
        {{ t('pages.stressTest.ackBefore') }}<b>{{ t('pages.stressTest.ackBold') }}</b>{{ t('pages.stressTest.ackAfter') }}
      </el-checkbox>

      <el-alert v-if="!bridgeOk" type="error" :closable="false" class="mt" :title="t('pages.stressTest.alertBridgeUnavailable')" />
      <el-alert v-if="errorMsg" type="error" :closable="false" :title="errorMsg" class="mt" />
    </el-card>

    <!-- 运行中 -->
    <el-card v-if="running" shadow="never">
      <template #header>{{ t('pages.stressTest.liveHeader', { elapsed: elapsedText, duration }) }}</template>
      <el-progress :percentage="progress" :stroke-width="14" :text-inside="true" />
      <div class="live">
        <div class="stat">
          <div class="k">{{ t('pages.stressTest.statTotalRequests') }}</div>
          <div class="v">{{ snapshot?.totalRequests ?? 0 }}</div>
        </div>
        <div class="stat">
          <div class="k">{{ t('pages.stressTest.statSuccessFail') }}</div>
          <div class="v">
            <span class="ok">{{ snapshot?.successCount ?? 0 }}</span>
            / <span class="bad">{{ snapshot?.failCount ?? 0 }}</span>
          </div>
        </div>
        <div class="stat">
          <div class="k">{{ t('pages.stressTest.statQps') }}</div>
          <div class="v">{{ snapshot?.qps ?? 0 }}</div>
        </div>
        <div class="stat">
          <div class="k">{{ t('pages.stressTest.cellAvgLatency') }}</div>
          <div class="v">{{ snapshot?.avgMs ?? 0 }} ms</div>
        </div>
        <div class="stat">
          <div class="k">{{ t('pages.stressTest.statBytesSent') }}</div>
          <div class="v">{{ formatBytes(snapshot?.totalBytes ?? 0) }}</div>
        </div>
      </div>
    </el-card>

    <!-- 结果 -->
    <template v-if="report && !running">
      <el-card shadow="never">
        <template #header>
          <div class="hdr">
            <span>{{ t('pages.stressTest.reportHeader', { method: report.method, url: report.url }) }}</span>
            <span class="dim">{{ t('pages.stressTest.reportMeta', { concurrency: report.concurrency, duration: report.durationSeconds }) }}</span>
          </div>
        </template>

        <div class="grid">
          <div class="cell">
            <div class="k">{{ t('pages.stressTest.cellTotalRequests') }}</div>
            <div class="v big">{{ report.totalRequests }}</div>
          </div>
          <div class="cell">
            <div class="k">{{ t('pages.stressTest.cellQps') }}</div>
            <div class="v big primary">{{ report.qps }}</div>
          </div>
          <div class="cell">
            <div class="k">{{ t('pages.stressTest.cellSuccessRate') }}</div>
            <div class="v big" :class="report.successCount === report.totalRequests ? 'ok' : 'warn'">{{ successRate }}</div>
          </div>
          <div class="cell">
            <div class="k">{{ t('pages.stressTest.cellFailCount') }}</div>
            <div class="v big" :class="report.failCount > 0 ? 'bad' : ''">{{ report.failCount }}</div>
          </div>
          <div class="cell">
            <div class="k">{{ t('pages.stressTest.cellAvgLatency') }}</div>
            <div class="v big">{{ report.avgMs }} <em>ms</em></div>
          </div>
          <div class="cell">
            <div class="k">{{ t('pages.stressTest.cellTotalBytes') }}</div>
            <div class="v big">{{ formatBytes(report.totalBytes) }}</div>
          </div>
        </div>

        <el-divider content-position="left">{{ t('pages.stressTest.dividerPercentile') }}</el-divider>
        <div class="pcts">
          <div class="pct"><span class="k">P50</span><span class="v">{{ report.p50Ms }} ms</span></div>
          <div class="pct"><span class="k">P90</span><span class="v">{{ report.p90Ms }} ms</span></div>
          <div class="pct"><span class="k">P99</span><span class="v">{{ report.p99Ms }} ms</span></div>
          <div class="pct"><span class="k">{{ t('pages.stressTest.pctMin') }}</span><span class="v">{{ report.minMs }} ms</span></div>
          <div class="pct"><span class="k">{{ t('pages.stressTest.pctMax') }}</span><span class="v">{{ report.maxMs }} ms</span></div>
        </div>

        <el-divider content-position="left">{{ t('pages.stressTest.dividerHistogram') }}</el-divider>
        <div class="hist">
          <div v-for="b in report.histogram" :key="b.fromMs" class="hbar">
            <span class="hl">{{ bucketLabel(b.fromMs, b.toMs) }}</span>
            <div class="track">
              <div class="fill" :style="{ width: `${Math.round((b.count / maxBucket) * 100)}%` }" />
            </div>
            <span class="hc mono">{{ b.count }}</span>
          </div>
        </div>
      </el-card>

      <div class="two-col">
        <el-card shadow="never">
          <template #header>{{ t('pages.stressTest.tableStatusCodes') }}</template>
          <el-table :data="statusList" size="small">
            <el-table-column prop="code" :label="t('pages.stressTest.colStatusCode')" width="100">
              <template #default="{ row }">
                <span class="mono" :class="row.danger ? 'bad' : 'ok'">{{ row.code }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="count" :label="t('pages.stressTest.colCount')" />
            <el-table-column :label="t('pages.stressTest.colRatio')">
              <template #default="{ row }">
                {{ report.totalRequests ? ((row.count / report.totalRequests) * 100).toFixed(1) : 0 }}%
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <el-card shadow="never">
          <template #header>{{ t('pages.stressTest.tableErrorKinds') }}</template>
          <el-table v-if="errorList.length > 0" :data="errorList" size="small">
            <el-table-column prop="kind" :label="t('pages.stressTest.colKind')" min-width="160">
              <template #default="{ row }"><span class="mono">{{ row.kind }}</span></template>
            </el-table-column>
            <el-table-column prop="count" :label="t('pages.stressTest.colCount')" width="100" />
          </el-table>
          <div v-else class="ok-text">{{ t('pages.stressTest.noError') }}</div>
        </el-card>
      </div>
    </template>

    <el-card v-if="!report && !running" shadow="never">
      <div class="tips">
        <p><b>{{ t('pages.stressTest.tipsTitle') }}</b></p>
        <ul>
          <li>{{ t('pages.stressTest.tip1Before') }}<b>{{ t('pages.stressTest.tip1Bold') }}</b>{{ t('pages.stressTest.tip1After') }}</li>
          <li>{{ t('pages.stressTest.tip2') }}</li>
          <li>{{ t('pages.stressTest.tip3') }}</li>
          <li>{{ t('pages.stressTest.tip4') }}</li>
        </ul>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.st-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.row-line {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .grow {
    flex: 1;
    min-width: 260px;
  }

  .lbl {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-regular);
  }

  .unit {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    margin-left: -4px;
  }
}

.adv {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;

  .adv-col {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .lbl {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.ack {
  font-size: var(--yd-font-xs);
}

.live {
  display: flex;
  gap: 28px;
  flex-wrap: wrap;
  margin-top: 16px;
}

.stat {
  .k {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  .v {
    font-size: calc(var(--yd-font-base) + 8px);
    font-weight: 600;
    font-variant-numeric: tabular-nums;
  }
}

.grid {
  display: grid;
  grid-template-columns: repeat(6, 1fr);
  gap: 12px;
}

.cell {
  padding: 12px 14px;
  border-radius: 8px;
  background: var(--el-fill-color-lighter);

  .k {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  .v.big {
    margin-top: 4px;
    font-size: var(--yd-font-xl);
    font-weight: 600;
    font-variant-numeric: tabular-nums;

    em {
      font-style: normal;
      font-size: var(--yd-font-xs);
      font-weight: 400;
      color: var(--el-text-color-secondary);
    }

    &.primary {
      color: var(--el-color-primary);
    }
  }
}

.pcts {
  display: flex;
  gap: 24px;
  flex-wrap: wrap;

  .pct {
    display: flex;
    align-items: baseline;
    gap: 8px;

    .k {
      font-size: var(--yd-font-xs);
      color: var(--el-text-color-secondary);
    }

    .v {
      font-size: var(--yd-font-md);
      font-weight: 600;
      font-variant-numeric: tabular-nums;
    }
  }
}

.hist {
  display: flex;
  flex-direction: column;
  gap: 6px;

  .hbar {
    display: flex;
    align-items: center;
    gap: 10px;
    font-size: var(--yd-font-xs);

    .hl {
      width: 78px;
      flex-shrink: 0;
      text-align: right;
      color: var(--el-text-color-secondary);
      font-family: Consolas, monospace;
    }

    .track {
      flex: 1;
      height: 14px;
      border-radius: 3px;
      background: var(--el-fill-color);
      overflow: hidden;

      .fill {
        height: 100%;
        background: var(--el-color-primary);
        border-radius: 3px;
        transition: width 0.3s;
      }
    }

    .hc {
      width: 64px;
      text-align: right;
    }
  }
}

.two-col {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  align-items: start;
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: var(--yd-font-xs);
}

.dim {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.ok {
  color: var(--el-color-success);
}

.bad {
  color: var(--el-color-danger);
}

.warn {
  color: var(--el-color-warning);
}

.ok-text {
  font-size: var(--yd-font-xs);
  color: var(--el-color-success);
}

.mt {
  margin-top: 12px;
}

.tips {
  font-size: var(--yd-font-xs);
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  p {
    margin: 0 0 6px;
  }

  ul {
    padding-left: 18px;
    margin: 0;
  }
}
</style>
