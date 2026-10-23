<script setup lang="ts">

/**
 * 网站压力测试 —— 宿主 HttpClient 并发池（浏览器 fetch 受每域 6 连接限制压不上去）
 * ----------------------------------------------------------------------------
 * 流程：填目标 → 勾选"仅压测自有服务"确认 → 启动 → 每 500ms 轮询快照 → 出最终报告。
 */
import { ref, computed, onBeforeUnmount } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { VideoPlay, VideoPause, Delete } from '@element-plus/icons-vue'
import { stressTest, isDomainAvailable } from '@/api/host'
import type { StressReport, StressSnapshot } from '@/types/host'
defineOptions({ name: "debugging-stress-test" });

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

function stopTimer(): void {
  if (timer !== undefined) {
    window.clearInterval(timer)
    timer = undefined
  }
}

async function start(): Promise<void> {
  if (!bridgeOk) {
    ElMessage.warning('宿主桥接不可用，压测必须由宿主发起')
    return
  }
  if (!acknowledged.value) {
    ElMessage.warning('请先勾选确认：仅对自有或已获授权的服务压测')
    return
  }
  if (!/^https?:\/\//i.test(url.value.trim())) {
    ElMessage.warning('URL 需以 http:// 或 https:// 开头')
    return
  }
  try {
    await ElMessageBox.confirm(
      `目标：${url.value}\n并发 ${concurrency.value} · 持续 ${duration.value}s\n对非自有服务压测可能违法，请确认你拥有该服务的压测授权。`,
      '确认开始压测',
      { confirmButtonText: '开始', cancelButtonText: '取消', type: 'warning' },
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
        ElMessage.info('压测已停止')
      } else {
        ElMessage.success(`压测完成：${r.report.totalRequests} 请求 · ${r.report.qps} QPS`)
      }
    }
  } catch (e) {
    stopTimer()
    running.value = false
    errorMsg.value = (e as Error).message
  }
}

async function stop(): Promise<void> {
  if (!taskId.value) return
  try {
    await stressTest.stop(taskId.value)
    ElMessage.info('正在停止…')
  } catch (e) {
    ElMessage.error((e as Error).message)
  }
}

function reset(): void {
  stopTimer()
  running.value = false
  taskId.value = ''
  snapshot.value = null
  report.value = null
  errorMsg.value = ''
  elapsedText.value = '0.0s'
}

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

function bucketLabel(from: number, to: number): string {
  if (to < 0) return `${from}+`
  return `${from}-${to}`
}

onBeforeUnmount(() => {
  stopTimer()
  // 页面卸载时若还在跑，顺手停掉，避免宿主后台一直打请求
  if (running.value && taskId.value) void stressTest.stop(taskId.value)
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
        <el-button v-if="!running" type="primary" :icon="VideoPlay" :disabled="!bridgeOk" @click="start">开始压测</el-button>
        <el-button v-else type="danger" :icon="VideoPause" @click="stop">停止</el-button>
        <el-button :icon="Delete" :disabled="running" @click="reset">清空结果</el-button>
      </div>

      <div class="row-line mt">
        <span class="lbl">并发</span>
        <el-input-number v-model="concurrency" :min="1" :max="500" :step="10" controls-position="right" style="width: 120px" />
        <span class="lbl">持续</span>
        <el-input-number v-model="duration" :min="1" :max="600" :step="5" controls-position="right" style="width: 120px" />
        <span class="unit">秒</span>
        <span class="lbl">超时</span>
        <el-input-number v-model="timeoutMs" :min="500" :max="120000" :step="1000" controls-position="right" style="width: 130px" />
        <span class="unit">毫秒</span>
      </div>

      <el-collapse class="mt">
        <el-collapse-item title="自定义请求头 / 请求体（POST 起生效）" name="adv">
          <div class="adv">
            <div class="adv-col">
              <div class="lbl">请求头（每行 Key: Value）</div>
              <el-input v-model="headers" type="textarea" :rows="4" placeholder="Content-Type: application/json&#10;Authorization: Bearer xxx" />
            </div>
            <div class="adv-col">
              <div class="lbl">请求体（JSON / 纯文本）</div>
              <el-input v-model="body" type="textarea" :rows="4" placeholder='{"ping": true}' />
            </div>
          </div>
        </el-collapse-item>
      </el-collapse>

      <el-checkbox v-model="acknowledged" class="mt ack">
        我确认仅对<b>自有或已获授权</b>的服务压测，并自行承担由此产生的全部后果
      </el-checkbox>

      <el-alert v-if="!bridgeOk" type="error" :closable="false" class="mt" title="宿主桥接不可用：浏览器内无法突破每域 6 连接限制，压测必须由宿主发起" />
      <el-alert v-if="errorMsg" type="error" :closable="false" :title="errorMsg" class="mt" />
    </el-card>

    <!-- 运行中 -->
    <el-card v-if="running" shadow="never">
      <template #header>实时进度 · {{ elapsedText }} / {{ duration }}s</template>
      <el-progress :percentage="progress" :stroke-width="14" :text-inside="true" />
      <div class="live">
        <div class="stat">
          <div class="k">累计请求</div>
          <div class="v">{{ snapshot?.totalRequests ?? 0 }}</div>
        </div>
        <div class="stat">
          <div class="k">成功 / 失败</div>
          <div class="v">
            <span class="ok">{{ snapshot?.successCount ?? 0 }}</span>
            / <span class="bad">{{ snapshot?.failCount ?? 0 }}</span>
          </div>
        </div>
        <div class="stat">
          <div class="k">实时 QPS</div>
          <div class="v">{{ snapshot?.qps ?? 0 }}</div>
        </div>
        <div class="stat">
          <div class="k">平均延迟</div>
          <div class="v">{{ snapshot?.avgMs ?? 0 }} ms</div>
        </div>
        <div class="stat">
          <div class="k">已传数据</div>
          <div class="v">{{ formatBytes(snapshot?.totalBytes ?? 0) }}</div>
        </div>
      </div>
    </el-card>

    <!-- 结果 -->
    <template v-if="report && !running">
      <el-card shadow="never">
        <template #header>
          <div class="hdr">
            <span>压测报告 · {{ report.method }} {{ report.url }}</span>
            <span class="dim">并发 {{ report.concurrency }} · 目标时长 {{ report.durationSeconds }}s</span>
          </div>
        </template>

        <div class="grid">
          <div class="cell">
            <div class="k">总请求数</div>
            <div class="v big">{{ report.totalRequests }}</div>
          </div>
          <div class="cell">
            <div class="k">QPS</div>
            <div class="v big primary">{{ report.qps }}</div>
          </div>
          <div class="cell">
            <div class="k">成功率</div>
            <div class="v big" :class="report.successCount === report.totalRequests ? 'ok' : 'warn'">{{ successRate }}</div>
          </div>
          <div class="cell">
            <div class="k">失败数</div>
            <div class="v big" :class="report.failCount > 0 ? 'bad' : ''">{{ report.failCount }}</div>
          </div>
          <div class="cell">
            <div class="k">平均延迟</div>
            <div class="v big">{{ report.avgMs }} <em>ms</em></div>
          </div>
          <div class="cell">
            <div class="k">传输总量</div>
            <div class="v big">{{ formatBytes(report.totalBytes) }}</div>
          </div>
        </div>

        <el-divider content-position="left">延迟分位</el-divider>
        <div class="pcts">
          <div class="pct"><span class="k">P50</span><span class="v">{{ report.p50Ms }} ms</span></div>
          <div class="pct"><span class="k">P90</span><span class="v">{{ report.p90Ms }} ms</span></div>
          <div class="pct"><span class="k">P99</span><span class="v">{{ report.p99Ms }} ms</span></div>
          <div class="pct"><span class="k">最小</span><span class="v">{{ report.minMs }} ms</span></div>
          <div class="pct"><span class="k">最大</span><span class="v">{{ report.maxMs }} ms</span></div>
        </div>

        <el-divider content-position="left">延迟分布</el-divider>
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
          <template #header>状态码分布</template>
          <el-table :data="statusList" size="small">
            <el-table-column prop="code" label="状态码" width="100">
              <template #default="{ row }">
                <span class="mono" :class="row.danger ? 'bad' : 'ok'">{{ row.code }}</span>
              </template>
            </el-table-column>
            <el-table-column prop="count" label="次数" />
            <el-table-column label="占比">
              <template #default="{ row }">
                {{ report.totalRequests ? ((row.count / report.totalRequests) * 100).toFixed(1) : 0 }}%
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <el-card shadow="never">
          <template #header>错误类型</template>
          <el-table v-if="errorList.length > 0" :data="errorList" size="small">
            <el-table-column prop="kind" label="类型" min-width="160">
              <template #default="{ row }"><span class="mono">{{ row.kind }}</span></template>
            </el-table-column>
            <el-table-column prop="count" label="次数" width="100" />
          </el-table>
          <div v-else class="ok-text">没有错误</div>
        </el-card>
      </div>
    </template>

    <el-card v-if="!report && !running" shadow="never">
      <div class="tips">
        <p><b>说明</b></p>
        <ul>
          <li>压测由<b>宿主</b>发起：浏览器 fetch 受每域 6 条连接与 CORS 限制，压不出真实并发</li>
          <li>不自动跟随重定向、不携带 Cookie，只发你指定的方法与请求头</li>
          <li>QPS 按总耗时计算；延迟分位来自最多 20 万个样本（超出后按 1/16 抽样，P99 仍有统计意义）</li>
          <li>压测只读地发请求，但对目标服务是真实负载 —— 请只对自己拥有或已获授权的服务使用</li>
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
    font-size: 13px;
    color: var(--el-text-color-regular);
  }

  .unit {
    font-size: 12px;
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
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.ack {
  font-size: 13px;
}

.live {
  display: flex;
  gap: 28px;
  flex-wrap: wrap;
  margin-top: 16px;
}

.stat {
  .k {
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }

  .v {
    font-size: 22px;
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
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }

  .v.big {
    margin-top: 4px;
    font-size: 24px;
    font-weight: 600;
    font-variant-numeric: tabular-nums;

    em {
      font-style: normal;
      font-size: 13px;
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
      font-size: 12px;
      color: var(--el-text-color-secondary);
    }

    .v {
      font-size: 16px;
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
    font-size: 12px;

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
  font-size: 13px;
}

.dim {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: Consolas, monospace;
  font-size: 12px;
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
  font-size: 13px;
  color: var(--el-color-success);
}

.mt {
  margin-top: 12px;
}

.tips {
  font-size: 13px;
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
