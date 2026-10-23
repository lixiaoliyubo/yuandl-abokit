<script setup lang="ts">

/**
 * HTTP Mock Server —— 本机回环假接口：规则 CRUD + 启停 + 访问日志轮询 + 规则导入/导出
 * 宿主 TcpListener 只绑 127.0.0.1（无 HttpListener 授权问题），前缀匹配最长优先，未命中 404
 */
import { ref, onMounted, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { Delete, Plus, CopyDocument, VideoPlay, VideoPause, Upload, Download } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
defineOptions({ name: "debugging-mock-server" });

interface MockRule {
  id: number
  method: string
  path: string
  statusCode: number
  delayMs: number
  body: string
  headers: string // "Key: Value" 每行一个
}

const nativeBridgeAvailable = isDomainAvailable('native')
const STORAGE_KEY = 'yd-mock-rules'

const rules = ref<MockRule[]>([])
const port = ref('9800')
const running = ref(false)
const actualPort = ref(0)
const logs = ref<string[]>([])
let logTimer: ReturnType<typeof setInterval> | null = null
let keySeq = 1

function loadRules(): void {
  try {
    const raw = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '[]')
    if (Array.isArray(raw)) {
      rules.value = raw.map((r: Omit<MockRule, 'id'>) => ({ ...r, id: keySeq++ }))
    }
  } catch {
    /* 忽略 */
  }
}

function persist(): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(rules.value.map(({ id: _id, ...r }) => r)))
  } catch {
    /* 忽略 */
  }
}

function addRule(): void {
  rules.value.push({
    id: keySeq++,
    method: 'GET',
    path: '/api/test',
    statusCode: 200,
    delayMs: 0,
    body: '{"ok": true}',
    headers: '',
  })
}

function deleteRule(id: number): void {
  rules.value = rules.value.filter((r) => r.id !== id)
  persist()
}

function ruleJson(): string {
  return JSON.stringify(
    rules.value.map(({ id: _id, headers, ...r }) => {
      const headerObj: Record<string, string> = {}
      for (const line of headers.split('\n')) {
        const i = line.indexOf(':')
        if (i > 0) headerObj[line.slice(0, i).trim()] = line.slice(i + 1).trim()
      }
      return { ...r, headers: headerObj }
    }),
  )
}

async function start(): Promise<void> {
  if (rules.value.length === 0) {
    ElMessage.warning('先添加至少一条规则')
    return
  }
  try {
    const r = await hostApi.native.mockServerStart(ruleJson(), port.value.trim() || '0')
    running.value = true
    actualPort.value = r.port
    ElMessage.success(`Mock Server 已启动：http://127.0.0.1:${r.port}/（${r.ruleCount} 条规则）`)
    startLogPolling()
  } catch (e) {
    ElMessage.error(`启动失败：${(e as Error).message}`)
  }
}

async function stop(): Promise<void> {
  try {
    await hostApi.native.mockServerStop()
    running.value = false
    actualPort.value = 0
    stopLogPolling()
    ElMessage.success('已停止')
  } catch (e) {
    ElMessage.error(`停止失败：${(e as Error).message}`)
  }
}

async function refreshStatus(): Promise<void> {
  try {
    const r = await hostApi.native.mockServerStatus()
    running.value = r.running
    actualPort.value = r.port
    if (r.running) startLogPolling()
  } catch {
    /* 桥不可用 */
  }
}

function startLogPolling(): void {
  if (logTimer) return
  logTimer = setInterval(async () => {
    try {
      const r = await hostApi.native.mockServerLogs()
      logs.value = r.logs ?? []
    } catch {
      /* 宿主可能已退出 */
    }
  }, 2000)
}

function stopLogPolling(): void {
  if (logTimer) {
    clearInterval(logTimer)
    logTimer = null
  }
}

async function copyBaseUrl(): Promise<void> {
  if (!actualPort.value) return
  try {
    await navigator.clipboard.writeText(`http://127.0.0.1:${actualPort.value}`)
    ElMessage.success('已复制 BaseURL')
  } catch {
    ElMessage.error('复制失败')
  }
}

function exportRules(): void {
  const blob = new Blob([JSON.stringify(rules.value.map(({ id: _id, ...r }) => r), null, 2)], { type: 'application/json' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = 'mock-rules.json'
  a.click()
  URL.revokeObjectURL(a.href)
}

function importRules(ev: Event): void {
  const f = (ev.target as HTMLInputElement).files?.[0]
  if (!f) return
  const reader = new FileReader()
  reader.onload = () => {
    try {
      const arr = JSON.parse(String(reader.result)) as Omit<MockRule, 'id'>[]
      if (!Array.isArray(arr)) throw new Error('格式需为数组')
      for (const r of arr) rules.value.push({ ...r, id: keySeq++ })
      persist()
      ElMessage.success(`已导入 ${arr.length} 条规则`)
    } catch (e) {
      ElMessage.error(`导入失败：${(e as Error).message}`)
    }
  }
  reader.readAsText(f)
  ;(ev.target as HTMLInputElement).value = ''
}

onMounted(() => {
  loadRules()
  void refreshStatus()
})
onBeforeUnmount(stopLogPolling)
</script>

<template>
  <div class="mock-page">
    <el-card shadow="never">
      <div class="ctrl-bar">
        <el-input v-model="port" :disabled="running" class="port-input mono" placeholder="9800">
          <template #prepend>端口</template>
        </el-input>
        <el-button v-if="!running" type="primary" :icon="VideoPlay" :disabled="!nativeBridgeAvailable" @click="start">启动</el-button>
        <el-button v-else type="danger" :icon="VideoPause" @click="stop">停止</el-button>
        <el-tag :type="running ? 'success' : 'info'" size="small">
          {{ running ? `运行中 · http://127.0.0.1:${actualPort}` : '未运行' }}
        </el-tag>
        <el-button v-if="running" :icon="CopyDocument" size="small" @click="copyBaseUrl">复制 BaseURL</el-button>
        <div class="spacer" />
        <el-button :icon="Plus" size="small" @click="addRule(); persist()">新增规则</el-button>
        <label class="import-btn">
          <el-button :icon="Upload" size="small">导入 JSON</el-button>
          <input type="file" accept=".json" class="file-input" @change="importRules" />
        </label>
        <el-button :icon="Download" size="small" @click="exportRules">导出 JSON</el-button>
      </div>
      <div class="tip">只绑定 127.0.0.1 回环，外部机器访问不到；路径前缀匹配、最长优先，未命中回 404；修改规则后需重启生效</div>
    </el-card>

    <el-card shadow="never">
      <el-table :data="rules" size="small">
        <el-table-column label="方法" width="110">
          <template #default="{ row }">
            <el-select v-model="row.method" size="small">
              <el-option v-for="m in ['GET', 'POST', 'PUT', 'DELETE', 'PATCH', 'HEAD']" :key="m" :label="m" :value="m" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column label="路径（前缀匹配）" min-width="180">
          <template #default="{ row }">
            <el-input v-model="row.path" size="small" class="mono" placeholder="/api/xxx" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column label="状态码" width="110">
          <template #default="{ row }">
            <el-input-number v-model="row.statusCode" size="small" :min="100" :max="599" :controls="false" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column label="延迟(ms)" width="100">
          <template #default="{ row }">
            <el-input-number v-model="row.delayMs" size="small" :min="0" :max="60000" :controls="false" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column label="响应体" min-width="200">
          <template #default="{ row }">
            <el-input v-model="row.body" size="small" type="textarea" :rows="1" class="mono" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column label="响应头（Key: Value 每行）" min-width="160">
          <template #default="{ row }">
            <el-input v-model="row.headers" size="small" type="textarea" :rows="1" class="mono" placeholder="X-Mock: 1" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column width="60" align="right">
          <template #default="{ row }">
            <el-button :icon="Delete" text size="small" type="danger" @click="deleteRule(row.id)" />
          </template>
        </el-table-column>
      </el-table>
      <el-empty v-if="!rules.length" description="新增规则开始 Mock，如 GET /api/user → 200 {&quot;id&quot;:1}" :image-size="64" />
    </el-card>

    <el-card v-if="running" shadow="never">
      <template #header><span>访问日志（2s 轮询，最近 200 条）</span></template>
      <div class="log-list mono">
        <div v-for="(l, i) in logs" :key="i" class="log-line">{{ l }}</div>
        <div v-if="!logs.length" class="dim">暂无请求；curl http://127.0.0.1:{{ actualPort }}/your-path 试一下</div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.mock-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.ctrl-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .port-input {
    width: 160px;
  }

  .spacer {
    flex: 1;
  }
}

/* 「导入 JSON」按钮 + 铺满按钮的透明 file input。
   🔴 定位会话根必须是**按钮包装体**：`.el-button` 的 position 是 static，
      把 input 绝对定位挂在它上面时 `inset: 0` 会相对最近的定位祖先解析成
      整页大小 —— 一张透明热区覆盖全屏，点任意处都弹出系统文件框。 */
.import-btn {
  position: relative;
  display: inline-flex;

  .file-input {
    position: absolute;
    inset: 0;
    width: 100%;
    height: 100%;
    opacity: 0;
    cursor: pointer;
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: 13px;
}

.tip {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.log-list {
  max-height: 260px;
  overflow: auto;
  padding: 10px 14px;
  background: var(--el-fill-color-light);
  border-radius: 6px;

  .log-line {
    line-height: 1.8;
    white-space: nowrap;
  }
}

.dim {
  color: var(--el-text-color-secondary);
}
</style>
