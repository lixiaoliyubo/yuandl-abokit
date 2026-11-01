<!--
  工具：WebSocket 调试（菜单：网络与调试）
  路由：/debugging/ws-debug
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * WebSocket 调试客户端 —— 浏览器原生 WebSocket，无需宿主
 * 收发文本 / JSON、消息时间轴、心跳定时器、断线原因展示
 */

import { Connection, Delete, Position, Promotion } from '@element-plus/icons-vue'
import { usePageTask } from '@/composables/usePageTask'
defineOptions({ name: "debugging-ws-debug" });

interface WsMessage {
  /** 消息序号（自增，仅用于列表 key） */
  id: number
  /** 方向：`out` 本端发出 / `in` 对端收到 / `sys` 系统提示（连接、断开、错误） */
  dir: 'out' | 'in' | 'sys'
  /** 消息正文：文本帧原样；二进制帧是十六进制的字节串 */
  text: string
  /** 时间戳文本：按当前语言格式化的 `HH:mm:ss` 再拼 3 位毫秒 */
  time: string
  /** 是否为二进制帧（true 时界面默认只显示「N 字节」提示，切十六进制视图才显示 `text`） */
  binary?: boolean
  /** 帧长度：二进制帧为字节数，文本帧为字符数（界面仅在 `binary` 时展示） */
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

const { t, locale } = useI18n()

// 心跳
const heartbeatEnabled = ref(false)
const heartbeatIntervalSec = ref(15)
const heartbeatText = ref('{"type":"ping"}')
let heartbeatTimer: number | null = null

let ws: WebSocket | null = null
let msgId = 0
let manualClose = false

/** 返回当前时间。 */
function now() {
  return new Date().toLocaleTimeString(locale.value, { hour12: false }) + '.' + String(Date.now() % 1000).padStart(3, '0')
}

/** 处理推送。 */
function push(dir: WsMessage['dir'], text: string, binary = false, size?: number) {
  messages.value.push({ id: ++msgId, dir, text, time: now(), binary, size })
  if (autoScroll.value) void nextTick(() => {
    const el = document.querySelector('.msg-list .el-scrollbar__wrap')
    el?.scrollTo({ top: el.scrollHeight })
  })
}

/** 连接连接。 */
function connect() {
  if (connected.value || connecting.value) return
  const target = url.value.trim()
  if (!/^wss?:\/\//.test(target)) {
    ElMessage.warning(t('pages.wsDebug.urlInvalid'))
    return
  }
  connecting.value = true
  manualClose = false
  push('sys', t('pages.wsDebug.sysConnecting', { target }))
  try {
    ws = new WebSocket(target)
  } catch (e) {
    connecting.value = false
    push('sys', t('pages.wsDebug.sysCreateFailed', { msg: (e as Error).message }))
    return
  }
  ws.binaryType = 'arraybuffer'

  ws.onopen = () => {
    connecting.value = false
    connected.value = true
    push('sys', t('pages.wsDebug.stateConnected'))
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
  ws.onerror = () => push('sys', t('pages.wsDebug.sysError'))
  ws.onclose = (ev) => {
    connected.value = false
    connecting.value = false
    stopHeartbeat()
    const reason = ev.reason ? t('pages.wsDebug.sysDisconnectReason', { reason: ev.reason }) : ''
    const manual = manualClose ? t('pages.wsDebug.sysManualClose') : ''
    push('sys', t('pages.wsDebug.sysDisconnected', { code: ev.code, reason, manual }))
  }
}

/** 断开连接。 */
function disconnect() {
  manualClose = true
  ws?.close()
}

/** 发送数据。 */
function send() {
  if (!connected.value || !ws) return
  const text = sendText.value
  if (!text) {
    ElMessage.warning(t('pages.wsDebug.sendEmpty'))
    return
  }
  ws.send(text)
  push('out', text, false, text.length)
}

/** 发送文件 As 文本。 */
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

/** 将字节转换为十六进制。 */
function bytesToHex(bytes: Uint8Array): string {
  return (
    Array.from(bytes.slice(0, 512))
      .map((b) => b.toString(16).padStart(2, '0').toUpperCase())
      .join(' ') +
    (bytes.length > 512 ? ` ${t('pages.wsDebug.hexTruncated', { count: bytes.length })}` : '')
  )
}

/** 重启心跳。 */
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

/** 停止心跳。 */
function stopHeartbeat() {
  if (heartbeatTimer !== null) {
    clearInterval(heartbeatTimer)
    heartbeatTimer = null
  }
}

/** 清空消息。 */
function clearMessages() {
  messages.value = []
}

/** 处理美化 Send。 */
function prettySend() {
  try {
    sendText.value = JSON.stringify(JSON.parse(sendText.value), null, 2)
  } catch {
    ElMessage.warning(t('pages.wsDebug.notJson'))
  }
}

onBeforeUnmount(() => {
  manualClose = true
  stopHeartbeat()
  ws?.close()
})

/**
 * 已连接 → 登记为页面任务：关闭标签页前确认，并立即关闭长连接（含心跳定时器）。
 */
usePageTask({
  id: 'ws-connection',
  label: 'pages.wsDebug.taskConnected',
  active: computed(() => connected.value),
  stop: () => {
    stopHeartbeat()
    disconnect()
  },
})
</script>

<template>
  <div class="ws-page">
    <el-card shadow="never">
      <div class="conn-bar">
        <el-input v-model="url" placeholder="wss://example.com/path" clearable class="url-input" :disabled="connected" @keyup.enter="connect">
          <template #prepend>{{ t('pages.wsDebug.urlLabel') }}</template>
        </el-input>
        <el-button v-if="!connected" type="primary" :loading="connecting" :icon="Connection" @click="connect">{{ t('pages.wsDebug.connect') }}</el-button>
        <el-button v-else type="danger" :icon="Connection" @click="disconnect">{{ t('pages.wsDebug.disconnect') }}</el-button>
        <el-tag :type="connected ? 'success' : connecting ? 'warning' : 'info'" size="small" class="state-tag">
          {{ connected ? t('pages.wsDebug.stateConnected') : connecting ? t('pages.wsDebug.stateConnecting') : t('pages.wsDebug.stateDisconnected') }}
        </el-tag>
      </div>
      <div class="heartbeat-bar">
        <el-checkbox v-model="heartbeatEnabled" :disabled="connected" @change="restartHeartbeat">{{ t('pages.wsDebug.heartbeat') }}</el-checkbox>
        <el-input-number v-model="heartbeatIntervalSec" :min="1" :max="600" :disabled="connected" />
        <span>{{ t('pages.wsDebug.heartbeatPayload') }}</span>
        <el-input v-model="heartbeatText" class="hb-input" />
      </div>
    </el-card>

    <el-card shadow="never" class="msg-card">
      <template #header>
        <div class="card-head">
          <span>{{ t('pages.wsDebug.timeline', { count: messages.length }) }}</span>
          <div class="head-ops">
            <el-checkbox v-model="hexView">{{ t('pages.wsDebug.hexView') }}</el-checkbox>
            <el-checkbox v-model="autoScroll">{{ t('pages.wsDebug.autoScroll') }}</el-checkbox>
            <el-button :icon="Delete" text size="small" @click="clearMessages">{{ t('pages.wsDebug.clear') }}</el-button>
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
          <span class="msg-dir">{{ m.dir === 'out' ? t('pages.wsDebug.dirOut') : m.dir === 'in' ? t('pages.wsDebug.dirIn') : t('pages.wsDebug.dirSys') }}</span>
          <span class="msg-text mono">{{ m.binary && !hexView ? t('pages.wsDebug.binaryHint', { size: m.size }) : m.text }}</span>
        </div>
        <el-empty v-if="messages.length === 0" :description="t('pages.wsDebug.emptyTimeline')" />
      </el-scrollbar>
    </el-card>

    <el-card shadow="never">
      <el-input
        v-model="sendText"
        type="textarea"
        :rows="4"
        :placeholder="t('pages.wsDebug.sendPlaceholder')"
        :disabled="!connected"
        @keydown.ctrl.enter.prevent="send"
      />
      <div class="send-bar">
        <el-button type="primary" :icon="Position" :disabled="!connected" @click="send">{{ t('pages.wsDebug.send') }}</el-button>
        <el-button :disabled="!connected" @click="prettySend">{{ t('pages.wsDebug.prettyJson') }}</el-button>
        <el-upload :show-file-list="false" :auto-upload="false" accept=".txt,.json" @change="sendFileAsText">
          <el-button :disabled="!connected" :icon="Promotion">{{ t('pages.wsDebug.sendFile') }}</el-button>
        </el-upload>
        <span class="tip mono">{{ t('pages.wsDebug.ctrlEnterTip') }}</span>
      </div>
    </el-card>

    <el-card v-if="history.length" shadow="never">
      <div class="history-bar">
        <span class="history-label">{{ t('pages.wsDebug.recentUrls') }}</span>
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
    font-size: var(--ydl-font-xs);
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
    font-size: var(--ydl-font-xs);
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
    font-size: var(--ydl-font-xs);
  }

  .history-tag {
    cursor: pointer;
  }
}
</style>
