<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { PortScanHitDto, PortScanOutcome } from '@/types/host'

/**
 * 端口扫描（TCP Connect 探测）
 * ----------------------------------------------------------------------------
 * 与「端口管理」页的分工：
 *   · 端口管理 = 看**本机**哪些端口被这个进程占着，并可以杀进程；
 *   · 端口扫描 = 探**目标主机**哪些端口有服务在听，用来排查防火墙、验证部署。
 *
 * 扫描在宿主侧跑（原生 socket），浏览器 fetch 只能打 HTTP/WS，探不到 MySQL/Redis。
 * 预设范围覆盖日常场景：常用端口、Web、数据库、远程管理、全端口。
 */
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 扫描参数                                                                     */
/* -------------------------------------------------------------------------- */

interface RangePreset {
  label: string
  start: number
  end: number
  hint: string
}

const RANGE_PRESETS: readonly RangePreset[] = [
  { label: '常用端口', start: 1, end: 1024, hint: '系统保留端口，1–1024' },
  { label: 'Web 服务', start: 80, end: 8888, hint: '含 80 / 443 / 3000 / 8080 / 8888 等' },
  { label: '数据库', start: 1433, end: 27017, hint: '跳过 3389 之前的空档，覆盖主流 DB' },
  { label: '远程管理', start: 3306, end: 3390, hint: '3306 MySQL → 3389 RDP' },
  { label: '高位端口', start: 8000, end: 9000, hint: '开发服务常用段' },
  { label: '全端口', start: 1, end: 65535, hint: '耗时较长，建议并发 512 + 超时 300ms' },
]

const host = ref('127.0.0.1')
const startPort = ref(1)
const endPort = ref(1024)
const timeoutMs = ref(800)
const concurrency = ref(200)
const readBanner = ref(true)

const scanning = ref(false)
const outcome = ref<PortScanOutcome | null>(null)
const errorText = ref('')

const portCount = computed(() => Math.max(0, endPort.value - startPort.value + 1))

/** 预估耗时：最坏情况 = 端口数 × 超时 / 并发度 */
const estimatedSeconds = computed(() => {
  const ms = (portCount.value * timeoutMs.value) / Math.max(1, concurrency.value)
  return Math.round(ms / 100) / 10
})

function applyPreset(preset: RangePreset): void {
  startPort.value = preset.start
  endPort.value = preset.end
  if (preset.label === '全端口') {
    concurrency.value = 512
    timeoutMs.value = 300
  }
}

function formatMs(ms: number): string {
  return ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${ms} ms`
}

async function runScan(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning('端口扫描需要宿主支持（原生 socket），当前不在宿主中')
    return
  }
  if (!host.value.trim()) {
    ElMessage.warning('请输入目标主机')
    return
  }
  if (startPort.value < 1 || endPort.value > 65535 || startPort.value > endPort.value) {
    ElMessage.warning('端口范围必须在 1–65535 之间，且起始不大于结束')
    return
  }

  scanning.value = true
  errorText.value = ''
  outcome.value = null
  try {
    const result = await hostApi.native.portScan(
      host.value.trim(),
      startPort.value,
      endPort.value,
      timeoutMs.value,
      concurrency.value,
      readBanner.value,
    )
    outcome.value = result
    if (result.openCount === 0) {
      ElMessage.info('扫描完成，没有发现开放端口')
    } else {
      ElMessage.success(`扫描完成，发现 ${result.openCount} 个开放端口`)
    }
  } catch (cause: unknown) {
    errorText.value = toMessage(cause)
    ElMessage.error(`扫描失败：${errorText.value}`)
  } finally {
    scanning.value = false
  }
}

function clearResult(): void {
  outcome.value = null
  errorText.value = ''
}

/* -------------------------------------------------------------------------- */
/* 结果处理                                                                     */
/* -------------------------------------------------------------------------- */

/** 只显示有服务名的（常见端口） */
const onlyKnown = ref(false)

const visiblePorts = computed<PortScanHitDto[]>(() => {
  const ports = outcome.value?.openPorts ?? []
  return onlyKnown.value ? ports.filter((p) => p.guess) : ports
})

const portsText = computed(() =>
  visiblePorts.value
    .map((p) => `${p.port}${p.guess ? ` (${p.guess})` : ''}`)
    .join('\n'),
)

/** 端口号 → 常见服务（用于列表标注） */
function portTone(hit: PortScanHitDto): 'success' | 'info' | 'warning' {
  if (hit.guess) {
    return 'success'
  }
  return 'info'
}
</script>

<template>
  <div class="port-scan">
    <el-card shadow="never" class="config-card">
      <template #header>
        <div class="card-header">
          <span class="card-title">扫描配置</span>
          <span class="card-actions">
            <el-tag size="small" effect="plain">{{ portCount.toLocaleString() }} 个端口</el-tag>
            <el-tag size="small" effect="plain">预估 ≤ {{ estimatedSeconds }} s</el-tag>
          </span>
        </div>
      </template>

      <div class="config-row">
        <span class="field-label">目标主机</span>
        <el-input
          v-model="host"
          class="host-input"
          placeholder="IP 或域名，如 192.168.1.1 / example.com"
          clearable
        />
      </div>

      <div class="config-row">
        <span class="field-label">端口范围</span>
        <el-input-number v-model="startPort" :min="1" :max="65535" :controls="false" class="port-input" />
        <span class="range-dash">—</span>
        <el-input-number v-model="endPort" :min="1" :max="65535" :controls="false" class="port-input" />
        <el-divider direction="vertical" />
        <span class="field-label">超时</span>
        <el-input-number v-model="timeoutMs" :min="100" :max="5000" :step="100" class="num-input" />
        <span class="unit">ms</span>
        <span class="field-label">并发</span>
        <el-input-number v-model="concurrency" :min="1" :max="512" :step="50" class="num-input" />
      </div>

      <div class="config-row presets-row">
        <span class="field-label">预设</span>
        <el-button
          v-for="preset in RANGE_PRESETS"
          :key="preset.label"
          size="small"
          :title="preset.hint"
          @click="applyPreset(preset)"
        >
          {{ preset.label }}
        </el-button>
        <el-divider direction="vertical" />
        <el-checkbox v-model="readBanner">读取服务 banner</el-checkbox>
      </div>

      <div class="config-row actions-row">
        <el-button type="primary" :loading="scanning" :disabled="!nativeBridgeAvailable" @click="runScan">
          {{ scanning ? '扫描中…' : '开始扫描' }}
        </el-button>
        <el-button :disabled="scanning" @click="clearResult">清空结果</el-button>
        <span v-if="!nativeBridgeAvailable" class="hint">
          需要宿主支持（原生 socket），浏览器环境无法探测非 HTTP 端口
        </span>
      </div>
    </el-card>

    <el-alert v-if="errorText" type="error" :closable="false" show-icon :title="errorText" />

    <el-card v-if="outcome" shadow="never" class="result-card">
      <template #header>
        <div class="card-header">
          <span class="card-title">扫描结果</span>
          <span class="card-actions">
            <el-tag size="small" effect="plain mono">{{ outcome.resolvedAddress }}</el-tag>
            <el-tag size="small" type="success" effect="plain">{{ outcome.openCount }} 开放</el-tag>
            <el-tag size="small" effect="plain">{{ outcome.closedCount }} 关闭/超时</el-tag>
            <el-tag size="small" effect="plain">{{ formatMs(outcome.elapsedMs) }}</el-tag>
            <el-button size="small" text :disabled="!visiblePorts.length" @click="copyText(portsText, '端口列表')">
              复制列表
            </el-button>
          </span>
        </div>
      </template>

      <div class="result-toolbar">
        <el-checkbox v-model="onlyKnown">只看已知服务端口</el-checkbox>
        <span class="hint">
          共扫描 {{ outcome.totalPorts.toLocaleString() }} 个端口（{{ outcome.startPort }}–{{ outcome.endPort }}）
        </span>
      </div>

      <el-empty
        v-if="!visiblePorts.length"
        :description="outcome.openCount === 0 ? '没有发现开放端口（目标可能全部被防火墙拦截）' : '没有已知服务端口'"
        :image-size="72"
      />
      <div v-else class="ports yd-zebra">
        <div class="port-row port-row--head">
          <span>端口</span>
          <span>服务</span>
          <span>耗时</span>
          <span>Banner</span>
        </div>
        <div
          v-for="hit in visiblePorts"
          :key="hit.port"
          class="port-row"
          :title="`点击复制 ${hit.port}`"
          @click="copyText(String(hit.port), `端口 ${hit.port}`)"
        >
          <span class="port-num mono">{{ hit.port }}</span>
          <el-tag size="small" :type="portTone(hit)" effect="plain">
            {{ hit.guess || '未知服务' }}
          </el-tag>
          <span class="port-ms mono">{{ hit.elapsedMs }} ms</span>
          <span class="port-banner mono">{{ hit.banner || '—' }}</span>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="tips-card">
      <template #header>
        <span class="card-title">说明</span>
      </template>
      <ul class="tips">
        <li>采用 TCP Connect 探测：连得上即视为开放，无需管理员权限，也不会被误判为 SYN 扫描。</li>
        <li>「关闭/超时」包含被防火墙丢弃的端口 —— 超时和真正关闭在 TCP 层无法区分。</li>
        <li>扫描公网主机前请确认你有授权；对内网设备批量扫描注意不要触发安全设备告警。</li>
        <li>全端口扫描（65535 个）建议并发 512、超时 300ms，约需 40 秒。</li>
      </ul>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.port-scan {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.config-card,
.result-card,
.tips-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  min-height: 24px;
}

.card-title {
  font-weight: 600;
}

.card-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.config-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.field-label {
  font-size: 13px;
  color: var(--el-text-color-regular);
  white-space: nowrap;
}

.host-input {
  flex: 1;
  min-width: 220px;
  max-width: 420px;
}

.port-input {
  width: 96px;
}

.num-input {
  width: 92px;
}

.range-dash {
  color: var(--el-text-color-secondary);
}

.unit {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.presets-row {
  row-gap: 8px;
}

.actions-row {
  padding-top: 4px;
}

.result-toolbar {
  display: flex;
  align-items: center;
  gap: 16px;
  flex-wrap: wrap;
}

.ports {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.port-row {
  display: grid;
  grid-template-columns: 76px 140px 80px minmax(0, 1fr);
  gap: 12px;
  align-items: center;
  padding: 6px 12px;
  font-size: 12.5px;
  cursor: pointer;
}

.port-row--head {
  font-weight: 600;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  background-color: var(--el-fill-color-light);
  cursor: default;
}

.port-num {
  font-weight: 600;
  color: var(--el-color-primary);
}

.port-ms {
  color: var(--el-text-color-secondary);
}

.port-banner {
  color: var(--el-text-color-regular);
  word-break: break-all;
  font-size: 11.5px;
}

.hint {
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.tips {
  margin: 0;
  padding-left: 20px;
  font-size: 12.5px;
  line-height: 1.8;
  color: var(--el-text-color-regular);
}

.mono {
  font-family: Consolas, monospace;
}
</style>
