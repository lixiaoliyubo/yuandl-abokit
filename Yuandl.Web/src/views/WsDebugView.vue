<script setup lang="ts">

/**
 * WebSocket 调试客户端 —— 浏览器原生 WebSocket，无需宿主
 * 收发文本 / JSON、消息时间轴、心跳定时器、断线原因展示
 */
import { ref, onBeforeUnmount, nextTick } from 'vue'
import { ElMessage } from 'element-plus'
import { Delete, Position } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-ws-debug" });

interface WsMessage {
  id: number
  dir: 'out' | 'in' | 'sys'
  text: string
  time: string
  binary?: boolean
  size?: number
}

const url = ref('wss://echo.websocket.org')
const connected = ref(false)
const connecting = ref(false)
const messages = ref<WsMessage[]>([])
const sendText = ref('')
const hexView = ref(false)
const autoScroll = ref(true)
const history = ref<string[]>([])

// 心跳
const heartbeatEnabled = ref(false)
const heartbeatIntervalSec = ref(15)
const heartbeatText = ref('{"type":"ping"}')
let heartbeatTimer: number | null = null

let ws: WebSocket | null = null
let msgId = 0
let manualClose = false

function now() {
  return new Date().toLocaleTimeString('zh-CN', { hour12: false }) + '.' + String(Date.now() % 1000).padStart(3, '0')
}

function push(dir: WsMessage['dir'], text: string, binary = false, size?: number) {
  messages.value.push({ id: ++msgId, dir, text, time: now(), binary, size })
  if (autoScroll.value) void nextTick(() => {
    const el = document.querySelector('.msg-list .el-scrollbar__wrap')
    el?.scrollTo({ top: el.scrollHeight })
  })
}

function connect() {
  if (connected.value || connecting.value) return
  const target = url.value.trim()
  if (!/^wss?:\/\//.test(target)) {
    ElMessage.warning('地址需以 ws:// 或 wss:// 开头')
    return
  }
  connecting.value = true
  manualClose = false
  push('sys', `连接 ${target} …`)
  try {
    ws = new WebSocket(target)
  } catch (e) {
    connecting.value = false
    push('sys', `创建连接失败：${(e as Error).message}`)
    return
  }
  ws.binaryType = 'arraybuffer'

  ws.onopen = () => {
    connecting.value = false
    connected.value = true
    push('sys', '已连接')
    if (!history.value.includes(target)) history.value.unshift(target)
    history.value = history.value.slice(0, 8)
    restartHeartbeat()
  }
  ws.onmessage = (ev) => {
    if (ev.data instanceof ArrayBuffer) {
      const bytes = new Uint8Array(ev.data)
      push('in', bytesToHex(bytes), true, bytes.length)
    } else {
      push('in', String(ev.data), false, ev.data.length)
    }
  }
  ws.onerror = () => push('sys', '发生错误（详见断线原因）')
  ws.onclose = (ev) => {
    connected.value = false
    connecting.value = false
    stopHeartbeat()
    const reason = ev.reason ? `，原因：${ev.reason}` : ''
    push('sys', `已断开（code=${ev.code}${reason}）${manualClose ? '（手动关闭）' : ''}`)
  }
}

function disconnect() {
  manualClose = true
  ws?.close()
}

function send() {
  if (!connected.value || !ws) return
  const text = sendText.value
  if (!text) {
    ElMessage.warning('发送内容为空')
    return
  }
  ws.send(text)
  push('out', text, false, text.length)
}

function sendFileAsText(ev: Event) {
  const input = ev.target as HTMLInputElement
  const file = input.files?.[0]
  if (!file || !connected.value || !ws) return
  const reader = new FileReader()
  reader.onload = () => {
    const text = String(reader.result)
    ws!.send(text)
    push('out', text, false, text.length)
  }
  reader.readAsText(file)
  input.value = ''
}

function bytesToHex(bytes: Uint8Array): string {
  return Array.from(bytes.slice(0, 512))
    .map((b) => b.toString(16).padStart(2, '0').toUpperCase())
    .join(' ') + (bytes.length > 512 ? ` …（共 ${bytes.length} 字节）` : '')
}

function restartHeartbeat() {
  stopHeartbeat()
  if (!heartbeatEnabled.value || !connected.value) return
  heartbeatTimer = window.setInterval(() => {
    if (ws && ws.readyState === WebSocket.OPEN) {
      ws.send(heartbeatText.value)
      push('out', `❤ ${heartbeatText.value}`, false, heartbeatText.value.length)
    }
  }, Math.max(1, heartbeatIntervalSec.value) * 1000)
}

function stopHeartbeat() {
  if (heartbeatTimer !== null) {
    clearInterval(heartbeatTimer)
    heartbeatTimer = null
  }
}

function clearMessages() {
  messages.value = []
}

function prettySend() {
  try {
    sendText.value = JSON.stringify(JSON.parse(sendText.value), null, 2)
  } catch {
    ElMessage.warning('不是合法 JSON，保持原样')
  }
}

onBeforeUnmount(() => {
  manualClose = true
  stopHeartbeat()
  ws?.close()
})
</script>

<template>
  <div class="ws-page">
    <el-card shadow="never">
      <div class="conn-bar">
        <el-input v-model="url" placeholder="wss://example.com/path" clearable class="url-input" :disabled="connected" @keyup.enter="connect">
          <template #prepend>地址</template>
        </el-input>
        <el-button v-if="!connected" type="primary" :loading="connecting" @click="connect">连接</el-button>
        <el-button v-else type="danger" @click="disconnect">断开</el-button>
        <el-tag :type="connected ? 'success' : connecting ? 'warning' : 'info'" size="small" class="state-tag">
          {{ connected ? '已连接' : connecting ? '连接中' : '未连接' }}
        </el-tag>
      </div>
      <div class="heartbeat-bar">
        <el-checkbox v-model="heartbeatEnabled" :disabled="connected" @change="restartHeartbeat">心跳</el-checkbox>
        <el-input-number v-model="heartbeatIntervalSec" :min="1" :max="600" size="small" :disabled="connected" />
        <span>秒一次，内容：</span>
        <el-input v-model="heartbeatText" size="small" class="hb-input" />
      </div>
    </el-card>

    <el-card shadow="never" class="msg-card">
      <template #header>
        <div class="card-head">
          <span>消息时间轴（{{ messages.length }}）</span>
          <div class="head-ops">
            <el-checkbox v-model="hexView" size="small">二进制 HEX</el-checkbox>
            <el-checkbox v-model="autoScroll" size="small">自动滚动</el-checkbox>
            <el-button :icon="Delete" text size="small" @click="clearMessages">清空</el-button>
          </div>
        </div>
      </template>
      <el-scrollbar class="msg-list" always>
        <div
          v-for="m in messages"
          :key="m.id"
          class="msg-row"
          :class="{ out: m.dir === 'out', in: m.dir === 'in', sys: m.dir === 'sys' }"
        >
          <span class="msg-time">{{ m.time }}</span>
          <span class="msg-dir">{{ m.dir === 'out' ? '↑ 发' : m.dir === 'in' ? '↓ 收' : '· 系' }}</span>
          <span class="msg-text mono">{{ m.binary && !hexView ? `（二进制 ${m.size} 字节，勾选上方 HEX 查看）` : m.text }}</span>
        </div>
        <el-empty v-if="messages.length === 0" description="连接后收发的消息会记录在这里" />
      </el-scrollbar>
    </el-card>

    <el-card shadow="never">
      <el-input
        v-model="sendText"
        type="textarea"
        :rows="4"
        placeholder="要发送的文本 / JSON；连接后 Ctrl+Enter 发送"
        :disabled="!connected"
        @keydown.ctrl.enter.prevent="send"
      />
      <div class="send-bar">
        <el-button type="primary" :icon="Position" :disabled="!connected" @click="send">发送</el-button>
        <el-button :disabled="!connected" @click="prettySend">格式化 JSON</el-button>
        <el-upload :show-file-list="false" :auto-upload="false" accept=".txt,.json" @change="sendFileAsText">
          <el-button :disabled="!connected">发送文本文件</el-button>
        </el-upload>
        <span class="tip mono">Ctrl+Enter 发送</span>
      </div>
    </el-card>

    <el-card v-if="history.length" shadow="never">
      <div class="history-bar">
        <span class="history-label">最近地址：</span>
        <el-tag v-for="h in history" :key="h" size="small" class="history-tag" @click="url = h">{{ h }}</el-tag>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.ws-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .head-ops {
    display: flex;
    align-items: center;
    gap: 12px;
  }
}

.conn-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .url-input {
    flex: 1;
    min-width: 300px;
  }

  .state-tag {
    min-width: 64px;
    text-align: center;
  }
}

.heartbeat-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 12px;
  flex-wrap: wrap;

  .hb-input {
    width: 280px;
  }
}

.msg-card {
  :deep(.el-card__body) {
    padding: 0;
  }
}

.msg-list {
  height: 340px;
  padding: 8px 14px;

  .msg-row {
    display: flex;
    gap: 10px;
    padding: 4px 0;
    font-size: 13px;
    line-height: 1.55;
    border-bottom: 1px dashed var(--el-border-color-lighter);

    .msg-time {
      color: var(--el-text-color-secondary);
      flex-shrink: 0;
      font-family: Consolas, monospace;
    }

    .msg-dir {
      flex-shrink: 0;
      font-weight: 600;
    }

    .msg-text {
      word-break: break-all;
      white-space: pre-wrap;
    }

    &.out .msg-dir { color: var(--el-color-primary); }
    &.in .msg-dir { color: var(--el-color-success); }
    &.sys {
      .msg-dir { color: var(--el-text-color-secondary); }
      .msg-text { color: var(--el-text-color-secondary); font-style: italic; }
    }
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
}

.send-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-top: 10px;

  .tip {
    color: var(--el-text-color-secondary);
    font-size: 12px;
    margin-left: auto;
  }
}

.history-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;

  .history-label {
    color: var(--el-text-color-secondary);
    font-size: 13px;
  }

  .history-tag {
    cursor: pointer;
  }
}
</style>
