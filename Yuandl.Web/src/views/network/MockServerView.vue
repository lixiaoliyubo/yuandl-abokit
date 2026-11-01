<!--
  工具：HTTP Mock 服务（菜单：网络与调试）
  路由：/debugging/mock-server
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native
-->

<script setup lang="ts">

/**
 * HTTP Mock Server —— 本机回环假接口：规则 CRUD + 启停 + 访问日志轮询 + 规则导入/导出
 * 宿主 TcpListener 只绑 127.0.0.1（无 HttpListener 授权问题），前缀匹配最长优先，未命中 404
 */

import { Delete, Plus, CopyDocument, VideoPlay, VideoPause, Upload, Download } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { usePageTask } from '@/composables/usePageTask'
defineOptions({ name: "debugging-mock-server" });

const { t } = useI18n()

interface MockRule {
  /** 前端行主键（保存到 localStorage 时会剔除，每次加载重新生成） */
  id: number
  /** 请求方法（大写，如 `GET` / `POST`；`*` 表示匹配任意方法） */
  method: string
  /** 请求路径前缀（宿主按最长前缀优先匹配，未命中返回 404） */
  path: string
  /** 命中的响应状态码（如 200 / 404） */
  statusCode: number
  /** 响应前的人为延迟（毫秒，用于模拟慢接口） */
  delayMs: number
  /** 响应体原文（原样回写，不解析） */
  body: string
  /** 响应头；每行一条 `Key: Value`（宿主按行拆分为头部字段） */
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

/** 加载规则。 */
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

/** 持久化。 */
function persist(): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(rules.value.map(({ id: _id, ...r }) => r)))
  } catch {
    /* 忽略 */
  }
}

/** 添加规则。 */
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

/** 删除规则。 */
function deleteRule(id: number): void {
  rules.value = rules.value.filter((r) => r.id !== id)
  persist()
}

/** 返回规则 JSON。 */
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

/** 启动任务。 */
async function start(): Promise<void> {
  if (rules.value.length === 0) {
    ElMessage.warning(t('pages.mockServer.needRule'))
    return
  }
  try {
    const r = await hostApi.native.mockServerStart(ruleJson(), port.value.trim() || '0')
    running.value = true
    actualPort.value = r.port
    ElMessage.success(t('pages.mockServer.started', { port: r.port, count: r.ruleCount }))
    startLogPolling()
  } catch (e) {
    ElMessage.error(t('pages.mockServer.startFailed', { msg: (e as Error).message }))
  }
}

/**
 * 停止任务。
 * @param silent 关闭标签页时的静默停止：用户已经知道自己在关页面，不必再弹「已停止」
 */
async function stop(silent = false): Promise<void> {
  try {
    await hostApi.native.mockServerStop()
    running.value = false
    actualPort.value = 0
    stopLogPolling()
    if (!silent) ElMessage.success(t('pages.mockServer.stopped'))
  } catch (e) {
    if (!silent) ElMessage.error(t('pages.mockServer.stopFailed', { msg: (e as Error).message }))
  }
}

/** 刷新状态。 */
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

/** 启动记录轮询。 */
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

/** 停止记录轮询。 */
function stopLogPolling(): void {
  if (logTimer) {
    clearInterval(logTimer)
    logTimer = null
  }
}

/** 复制基准地址。 */
async function copyBaseUrl(): Promise<void> {
  if (!actualPort.value) return
  try {
    await navigator.clipboard.writeText(`http://127.0.0.1:${actualPort.value}`)
    ElMessage.success(t('pages.mockServer.baseUrlCopied'))
  } catch {
    ElMessage.error(t('pages.mockServer.copyFailed'))
  }
}

/** 导出规则。 */
function exportRules(): void {
  const blob = new Blob([JSON.stringify(rules.value.map(({ id: _id, ...r }) => r), null, 2)], { type: 'application/json' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = 'mock-rules.json'
  a.click()
  URL.revokeObjectURL(a.href)
}

/** 导入规则。 */
function importRules(ev: Event): void {
  const f = (ev.target as HTMLInputElement).files?.[0]
  if (!f) return
  const reader = new FileReader()
  reader.onload = () => {
    try {
      const arr = JSON.parse(String(reader.result)) as Omit<MockRule, 'id'>[]
      if (!Array.isArray(arr)) throw new Error(t('pages.mockServer.importBadFormat'))
      for (const r of arr) rules.value.push({ ...r, id: keySeq++ })
      persist()
      ElMessage.success(t('pages.mockServer.imported', { count: arr.length }))
    } catch (e) {
      ElMessage.error(t('pages.mockServer.importFailed', { msg: (e as Error).message }))
    }
  }
  reader.readAsText(f)
  ;(ev.target as HTMLInputElement).value = ''
}

/**
 * 服务在跑 → 登记为页面任务。
 *
 * 🔴 Mock 服务是宿主侧的常驻监听：页面卸载不会自己停，必须由关闭链路显式释放，
 *    否则端口一直被占用、下次启动撞「端口占用」。
 */
usePageTask({
  id: 'mock-server',
  label: 'pages.mockServer.taskRunning',
  active: computed(() => running.value),
  stop: () => stop(true),
})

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
          <template #prepend>{{ t('pages.mockServer.port') }}</template>
        </el-input>
        <el-button v-if="!running" type="primary" :icon="VideoPlay" :disabled="!nativeBridgeAvailable" @click="start">
          {{ t('pages.mockServer.start') }}
        </el-button>
        <el-button v-else type="danger" :icon="VideoPause" @click="stop">{{ t('pages.mockServer.stop') }}</el-button>
        <el-tag :type="running ? 'success' : 'info'" size="small">
          {{
            running
              ? t('pages.mockServer.runningTag', { port: actualPort })
              : t('pages.mockServer.notRunning')
          }}
        </el-tag>
        <el-button v-if="running" :icon="CopyDocument" size="small" @click="copyBaseUrl">
          {{ t('pages.mockServer.copyBaseUrl') }}
        </el-button>
        <div class="spacer" />
        <el-button :icon="Plus" size="small" @click="addRule(); persist()">
          {{ t('pages.mockServer.addRule') }}
        </el-button>
        <label class="import-btn">
          <el-button :icon="Upload" size="small">{{ t('pages.mockServer.importJson') }}</el-button>
          <input type="file" accept=".json" class="file-input" @change="importRules" />
        </label>
        <el-button :icon="Download" size="small" @click="exportRules">
          {{ t('pages.mockServer.exportJson') }}
        </el-button>
      </div>
      <div class="tip">{{ t('pages.mockServer.tip') }}</div>
    </el-card>

    <el-card shadow="never">
      <el-table :data="rules" size="small">
        <el-table-column :label="t('pages.mockServer.colMethod')" width="110">
          <template #default="{ row }">
            <el-select v-model="row.method" size="small">
              <el-option v-for="m in ['GET', 'POST', 'PUT', 'DELETE', 'PATCH', 'HEAD']" :key="m" :label="m" :value="m" />
            </el-select>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.mockServer.colPath')" min-width="180">
          <template #default="{ row }">
            <el-input v-model="row.path" size="small" class="mono" placeholder="/api/xxx" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.mockServer.colStatus')" width="110">
          <template #default="{ row }">
            <el-input-number v-model="row.statusCode" size="small" :min="100" :max="599" :controls="false" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.mockServer.colDelay')" width="100">
          <template #default="{ row }">
            <el-input-number v-model="row.delayMs" size="small" :min="0" :max="60000" :controls="false" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.mockServer.colBody')" min-width="200">
          <template #default="{ row }">
            <el-input v-model="row.body" size="small" type="textarea" :rows="1" class="mono" @change="persist" />
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.mockServer.colHeaders')" min-width="200">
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
      <el-empty
        v-if="!rules.length"
        :description="t('pages.mockServer.emptyDescription')"
        :image-size="64"
      />
    </el-card>

    <el-card v-if="running" shadow="never">
      <template #header><span>{{ t('pages.mockServer.logHeader') }}</span></template>
      <div class="log-list mono">
        <div v-for="(l, i) in logs" :key="i" class="log-line">{{ l }}</div>
        <div v-if="!logs.length" class="dim">
          {{ t('pages.mockServer.logEmpty', { port: actualPort }) }}
        </div>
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
  font-size: var(--ydl-font-xs);
}

.tip {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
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
