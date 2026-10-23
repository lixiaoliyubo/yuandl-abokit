<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import {
  HostMessageNames,
  type DebugLogPayload,
  type SocketClientStatePayload,
  type SocketServerClientsPayload,
  type SocketServerStatePayload,
} from '@/api/messages'
import DebugConsole from '@/components/DebugConsole.vue'
defineOptions({ name: "debugging-socket" });

/**
 * Socket 调试
 * ----------------------------------------------------------------------------
 * 服务端（`TcpServer<string>`）+ 客户端（`TcpClient<string>`）。
 *
 * 三个必须记在这里的事实：
 *  1. 客户端改为同页两个页签（服务端 / 客户端）："外壳归原生、内容归 Vue"，
 *     点「启动客户端」即切到客户端页签。
 *  2. 服务端回显默认**补终止符**：自带的客户端适配器要等 `\r\n` 才认包，
 *     不补的话客户端永远收不到回显；勾选"兼容模式"可复现不补终止符的历史行为做对照。
 *  3. 客户端发送默认原样发送；勾选"兼容模式"则发送内容加 JSON 引号，
 *     即输入 `hello` 实际发 `"hello"`。
 */

interface ConsoleLine {
  time: string
  level: 'info' | 'error'
  message: string
}

/** 控制台保留的行数上限 */
const MAX_LINES = 500

const nativeBridgeAvailable = isDomainAvailable('native')

const activeTab = ref<'server' | 'client'>('server')

/** 服务端面板 */
const server = reactive({
  ip: '127.0.0.1',
  port: '1605',
  message: 'The server sends a message',
  running: false,
  /** 按钮文案：开启监听 → 停止监听 → 开始监听 */
  buttonText: '开启监听',
  /** 兼容开关：回显不补 `\r\n` */
  compatEcho: false,
  clients: [] as Array<{ connId: string; ip: string; port: number }>,
})

/** 客户端面板 */
const client = reactive({
  ip: '127.0.0.1',
  port: '1605',
  heartbeat: '',
  message: 'client sends message',
  on: false,
  connected: false,
  connId: '',
  /** 按钮文案：开启连接 → 断开连接 → 开始连接 */
  buttonText: '开启连接',
  /** 兼容开关：发送内容加 JSON 引号 */
  compatQuoted: false,
})

const serverLines = ref<ConsoleLine[]>([])
const clientLines = ref<ConsoleLine[]>([])

const serverClientCount = computed(() => server.clients.length)

let unsubscribers: Array<() => void> = []

function nowTime(): string {
  const date = new Date()
  const pad = (value: number): string => String(value).padStart(2, '0')
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`
}

/** 追加一行本地日志（例如输入为空时） */
function appendLocal(target: typeof serverLines, level: 'info' | 'error', message: string): void {
  const next = [...target.value, { time: nowTime(), level, message }]
  target.value = next.length > MAX_LINES ? next.slice(next.length - MAX_LINES) : next
}

function appendRemote(target: typeof serverLines, payload: DebugLogPayload): void {
  appendLocal(target, payload.level, payload.message)
}

onMounted(async () => {
  unsubscribers = [
    onHostEvent<DebugLogPayload>(HostMessageNames.SocketLog, (payload) => {
      if (!payload) {
        return
      }
      appendRemote(payload.source === 'client' ? clientLines : serverLines, payload)
    }),
    onHostEvent<SocketServerStatePayload>(HostMessageNames.SocketServerState, (payload) => {
      if (payload) {
        server.running = payload.running
        server.buttonText = payload.text
      }
    }),
    onHostEvent<SocketServerClientsPayload>(HostMessageNames.SocketServerClients, (payload) => {
      server.clients = payload?.clients ?? []
    }),
    onHostEvent<SocketClientStatePayload>(HostMessageNames.SocketClientState, (payload) => {
      if (payload) {
        client.on = payload.on
        client.connected = payload.connected
        client.connId = payload.connId ?? ''
        client.buttonText = payload.text
      }
    }),
  ]

  if (!nativeBridgeAvailable) {
    return
  }

  // 与宿主对齐（热重载/切页返回时宿主可能仍有监听在跑）
  // 注意：只在**确实处于开启态**时才改写按钮文案 —— 否则首屏会把初始文案
  // 「开启监听 / 开启连接」覆写成「开始监听 / 开始连接」。
  try {
    const [serverState, clientState, clients] = await Promise.all([
      hostApi.socket.serverState(),
      hostApi.socket.clientState(),
      hostApi.socket.serverClients(),
    ])
    if (serverState.running) {
      server.running = true
      server.buttonText = serverState.text
    }
    if (clientState.on) {
      client.on = clientState.on
      client.connected = clientState.connected
      client.connId = clientState.connId ?? ''
      client.buttonText = clientState.text
    }
    server.clients = clients.clients
  } catch {
    // 对齐失败不阻塞页面（宿主不可用时页面仍可浏览）
  }
})

onBeforeUnmount(() => {
  for (const unsubscribe of unsubscribers) {
    unsubscribe()
  }
  unsubscribers = []

  // 卸载时：重置服务端并关闭所有客户端
  if (nativeBridgeAvailable) {
    void hostApi.socket.reset().catch(() => undefined)
  }
})

/** 服务端：开启 / 停止监听（不论开停都先清空控制台） */
async function onToggleServer(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  if (server.running) {
    serverLines.value = []
    try {
      const result = await hostApi.socket.stopServer()
      server.running = result.running
      server.buttonText = result.text
    } catch (cause: unknown) {
      ElMessage.error(`停止监听失败：${cause instanceof Error ? cause.message : String(cause)}`)
    }
    return
  }

  serverLines.value = []
  try {
    const result = await hostApi.socket.startServer(server.ip, server.port, server.compatEcho)
    server.running = result.running
    server.buttonText = result.text
    if (result.port) {
      ElMessage.success(`已监听 ${result.address}:${result.port}`)
    }
  } catch (cause: unknown) {
    ElMessage.error(`开启监听失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 服务端：向全部客户端广播 */
async function onServerSend(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!server.message) {
    // 此处只写一行红色日志，不弹提示
    appendLocal(serverLines, 'error', '发送信息不可为空！')
    return
  }

  try {
    await hostApi.socket.sendServer(server.message)
  } catch (cause: unknown) {
    ElMessage.error(`广播失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 客户端：开始 / 断开连接（不论连断都先清空控制台） */
async function onToggleClient(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  if (client.on) {
    clientLines.value = []
    try {
      const result = await hostApi.socket.stopClient()
      client.on = result.on
      client.connected = result.connected
      client.buttonText = result.text
    } catch (cause: unknown) {
      ElMessage.error(`断开失败：${cause instanceof Error ? cause.message : String(cause)}`)
    }
    return
  }

  clientLines.value = []
  try {
    const result = await hostApi.socket.startClient(
      client.ip,
      client.port,
      client.heartbeat,
      client.compatQuoted,
    )
    client.on = result.on
    client.connected = result.connected
    client.buttonText = result.text
  } catch (cause: unknown) {
    ElMessage.error(`连接失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 客户端：发送一条文本 */
async function onClientSend(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!client.message) {
    appendLocal(clientLines, 'error', '发送信息不可为空！')
    return
  }

  try {
    await hostApi.socket.sendClient(client.message, client.compatQuoted)
  } catch (cause: unknown) {
    ElMessage.error(`发送失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 客户端：心跳内容随输入即时同步到宿主 */
async function onHeartbeatChange(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }
  try {
    await hostApi.socket.setHeartbeat(client.heartbeat)
  } catch {
    // 心跳同步失败不影响连接
  }
}

/** 从服务端页签一键切到客户端页签 */
function onOpenClient(): void {
  activeTab.value = 'client'
}

function onClearServerLog(): void {
  serverLines.value = []
}

function onClearClientLog(): void {
  clientLines.value = []
}
</script>

<template>
  <div class="socket-debug">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      show-icon
      :closable="false"
      title="宿主桥接不可用：当前不在 WebView2 宿主中，Socket 能力不可用"
    />

    <el-tabs v-model="activeTab" class="tabs">
      <el-tab-pane name="server">
        <template #label>
          <span class="tab-label">服务端（监听）</span>
        </template>

        <div class="pane">
          <el-card shadow="never" class="config">
            <div class="row">
              <span class="label">Tcp地址：</span>
              <el-input v-model="server.ip" class="ip" :disabled="server.running" />
              <el-input v-model="server.port" class="port" :disabled="server.running" />
              <el-button type="primary" @click="onToggleServer">
                {{ server.buttonText }}
              </el-button>
              <el-button @click="onOpenClient">启动客户端</el-button>
              <span class="state">
                <i class="dot" :class="{ on: server.running }" />
                {{ server.running ? `监听中（${serverClientCount} 个连接）` : '未监听' }}
              </span>
            </div>
            <div class="row hint">
              <el-checkbox v-model="server.compatEcho" :disabled="server.running">
                兼容旧版（回显不补 \r\n）
              </el-checkbox>
              <span class="tip">
                旧版回显不带终止符，用自带客户端永远收不到回显；默认已修正为补 \r\n
              </span>
            </div>
          </el-card>

          <el-card shadow="never" class="config">
            <div class="row">
              <el-input
                v-model="server.message"
                class="msg"
                placeholder="The server sends a message"
              />
              <el-button type="primary" @click="onServerSend">发送</el-button>
              <el-button @click="onClearServerLog">清空日志</el-button>
            </div>
          </el-card>

          <div class="body">
            <el-card shadow="never" class="clients">
              <template #header>
                <div class="card-title">
                  <span>已连接客户端</span>
                  <span class="count">{{ serverClientCount }}</span>
                </div>
              </template>
              <div v-if="serverClientCount === 0" class="empty">暂无客户端连接</div>
              <ul v-else class="client-list">
                <li v-for="item in server.clients" :key="item.connId" class="client-row">
                  <span class="conn-id">{{ item.connId }} 号</span>
                  <span class="addr">{{ item.ip }}:{{ item.port }}</span>
                </li>
              </ul>
            </el-card>

            <el-card shadow="never" class="console-card">
              <DebugConsole :lines="serverLines" placeholder="服务端日志（监听、收发、断开）" />
            </el-card>
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane name="client">
        <template #label>
          <span class="tab-label">客户端</span>
        </template>

        <div class="pane">
          <el-card shadow="never" class="config">
            <div class="row">
              <span class="label">Tcp地址：</span>
              <el-input v-model="client.ip" class="ip" :disabled="client.on" />
              <el-input v-model="client.port" class="port" :disabled="client.on" />
              <el-button type="primary" @click="onToggleClient">{{ client.buttonText }}</el-button>
              <span class="state">
                <i class="dot" :class="{ on: client.connected }" />
                {{ client.connected ? `已连接${client.connId ? `（connId ${client.connId}）` : ''}` : client.on ? '连接中…' : '未连接' }}
              </span>
            </div>
            <div class="row">
              <span class="label">心跳包数据（可选）：</span>
              <el-input
                v-model="client.heartbeat"
                class="heartbeat"
                placeholder="留空则不发心跳；心跳间隔固定 3 秒"
                @change="onHeartbeatChange"
              />
              <el-checkbox v-model="client.compatQuoted">
                兼容旧版（发送内容加 JSON 引号）
              </el-checkbox>
            </div>
          </el-card>

          <el-card shadow="never" class="config">
            <div class="row">
              <el-input v-model="client.message" class="msg" placeholder="client sends message" />
              <el-button type="primary" @click="onClientSend">发送</el-button>
              <el-button @click="onClearClientLog">清空日志</el-button>
            </div>
          </el-card>

          <div class="body">
            <el-card shadow="never" class="console-card">
              <DebugConsole :lines="clientLines" placeholder="客户端日志（连接、收发、心跳、重连）" />
            </el-card>
          </div>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped>
.socket-debug {
  display: flex;
  flex-direction: column;
  gap: 8px;
  height: 100%;
  min-height: 0;
}

.tabs {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.tabs :deep(.el-tabs__content) {
  flex: 1;
  min-height: 0;
}

.tabs :deep(.el-tab-pane) {
  height: 100%;
}

.tab-label {
  font-weight: 500;
}

.pane {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.config :deep(.el-card__body) {
  padding: 12px 14px;
}

.row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.row + .row {
  margin-top: 10px;
}

.hint .tip {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.label {
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.ip {
  width: 160px;
}

.port {
  width: 110px;
}

.msg {
  flex: 1;
  min-width: 220px;
}

.heartbeat {
  flex: 1;
  min-width: 240px;
}

.state {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: var(--el-color-info);
}

.dot.on {
  background: var(--el-color-success);
}

.body {
  display: flex;
  flex: 1;
  gap: 10px;
  min-height: 0;
}

.clients {
  flex: 0 0 220px;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.clients :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.card-title {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.count {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.empty {
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.client-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin: 0;
  padding: 0;
  list-style: none;
}

.client-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 4px 6px;
  border-radius: var(--el-border-radius-base);
  background: var(--el-fill-color-light);
  font-size: 12px;
}

.conn-id {
  color: var(--el-text-color-primary);
}

.addr {
  color: var(--el-text-color-secondary);
}

.console-card {
  flex: 1;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.console-card :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  padding: 0;
}
</style>
