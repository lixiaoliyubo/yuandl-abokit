<script setup lang="ts">
import { onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import {
  HostMessageNames,
  type DebugLogPayload,
  type MqttClientStatePayload,
  type MqttServerClientsPayload,
  type MqttServerStatePayload,
} from '@/api/messages'
import DebugConsole from '@/components/DebugConsole.vue'

/**
 * MQTT 测试
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Debugging/MqttPage`（内置 broker）
 * + `Controls/MqttClient`（客户端，独立 WPF 子窗口）。
 * 宿主侧复用已逐行搬运的 `Yuandl.Extensions/Helpers/MQTTHelper`（MQTTnet 4.3.7.1207）。
 *
 * 三点设计说明：
 *  1. 旧版「启动客户端」弹独立子窗口；新架构下改为同页页签，客户端页签按 **MQTTX 形态**
 *     组织（左侧连接/订阅，右侧消息流 + 发布区）。
 *  2. 旧版 broker 与客户端**共用同一个 ViewModel**（子窗口的 DataContext 就是页面 VM），
 *     因此 IP / 端口 / 用户名 / 密码 / 校验开关 / 主题在本页同样是**共享字段** —— 保留该语义，
 *     "本机自建 broker + 自连自测"才能一次填好。
 *  3. MQTTHelper 的成败结果**只经日志回调**回来（subscribe/unsubscribe 甚至是 `async void`），
 *     故订阅、退订、重连这些动作只保证"已发出"，成败看控制台日志。
 */

interface ConsoleLine {
  time: string
  level: 'info' | 'error'
  message: string
}

/** 旧版控制台保留的行数上限 */
const MAX_LINES = 500

const nativeBridgeAvailable = isDomainAvailable('native')

const activeTab = ref<'server' | 'client'>('server')

/** 共享连接配置（转录旧版 MqttPageViewModel 的字段与默认值） */
const config = reactive({
  ip: '127.0.0.1',
  port: '1605',
  userName: 'admin',
  password: 'admin888',
  /** 是否校验用户名/密码（旧版默认 false） */
  isValidator: false,
  /** 订阅/发布共用的主题（旧版两处都绑 TopicName） */
  topic: 'TestTopic',
  /** 发布内容（旧版默认 client sends message） */
  message: 'client sends message',
  /** 是否保留消息（旧版默认 true） */
  retained: true,
})

/** Broker 面板 */
const broker = reactive({
  /** 是否保持会话（旧版硬编码 true） */
  persistentSessions: true,
  running: false,
  /** 旧版按钮文案：开启监听 → 停止监听 → 开始监听 */
  buttonText: '开启监听',
  clients: [] as Array<{ clientId: string; endpoint: string }>,
})

/** 客户端面板 */
const client = reactive({
  running: false,
  /** 旧版客户端窗口按钮文案恒为「启动/停止」（旧版从不改它） */
  buttonText: '启动/停止',
})

const serverLines = ref<ConsoleLine[]>([])
const clientLines = ref<ConsoleLine[]>([])

let unsubscribers: Array<() => void> = []

function nowTime(): string {
  const date = new Date()
  const pad = (value: number): string => String(value).padStart(2, '0')
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`
}

function appendLine(target: typeof serverLines, level: 'info' | 'error', message: string): void {
  const next = [...target.value, { time: nowTime(), level, message }]
  target.value = next.length > MAX_LINES ? next.slice(next.length - MAX_LINES) : next
}

onMounted(async () => {
  unsubscribers = [
    onHostEvent<DebugLogPayload>(HostMessageNames.MqttLog, (payload) => {
      if (!payload) {
        return
      }
      appendLine(payload.source === 'client' ? clientLines : serverLines, payload.level, payload.message)
    }),
    onHostEvent<MqttServerStatePayload>(HostMessageNames.MqttServerState, (payload) => {
      if (payload) {
        broker.running = payload.running
        broker.buttonText = payload.text
      }
    }),
    onHostEvent<MqttServerClientsPayload>(HostMessageNames.MqttServerClients, (payload) => {
      broker.clients = payload?.clients ?? []
    }),
    onHostEvent<MqttClientStatePayload>(HostMessageNames.MqttClientState, (payload) => {
      if (payload) {
        client.running = payload.running
        client.buttonText = payload.text
      }
    }),
  ]

  if (!nativeBridgeAvailable) {
    return
  }

  try {
    const [serverState, clientState] = await Promise.all([
      hostApi.mqtt.serverState(),
      hostApi.mqtt.clientState(),
    ])
    // 只在确实处于开启态时改写文案，避免首屏把旧版 XAML 的「开启监听」覆写掉
    if (serverState.running) {
      broker.running = true
      broker.buttonText = serverState.text
    }
    client.running = clientState.running
  } catch {
    // 对齐失败不阻塞页面
  }
})

onBeforeUnmount(() => {
  for (const unsubscribe of unsubscribers) {
    unsubscribe()
  }
  unsubscribers = []

  // 旧版 Page_UnLoaded：关闭所有客户端窗口（其 Closing 里会 DisconnectAsync_Client）
  if (nativeBridgeAvailable) {
    void hostApi.mqtt.reset().catch(() => undefined)
  }
})

/** 旧版 `Notification.Error("友情提示", …)` 的等价提示 */
function notify(message: string): void {
  ElMessage.error(`友情提示：${message}`)
}

/** Broker：开启 / 停止监听 */
async function onToggleBroker(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  serverLines.value = []

  if (broker.running) {
    try {
      const result = await hostApi.mqtt.stopServer()
      broker.running = result.running
      broker.buttonText = result.text
      broker.clients = []
    } catch (cause: unknown) {
      ElMessage.error(`停止监听失败：${cause instanceof Error ? cause.message : String(cause)}`)
    }
    return
  }

  try {
    const result = await hostApi.mqtt.startServer(
      config.ip,
      config.port,
      broker.persistentSessions,
    )
    broker.running = result.running
    broker.buttonText = result.text
  } catch (cause: unknown) {
    // 旧版失败后按钮仍停在「停止监听」（先置位再 await），新版改为回退到「开始监听」
    broker.running = false
    broker.buttonText = '开始监听'
    ElMessage.error(`开启监听失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** Broker：刷新已连接客户端列表 */
async function onRefreshClients(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }
  try {
    const result = await hostApi.mqtt.serverClients()
    broker.clients = result.clients
  } catch {
    // 忽略
  }
}

/** 客户端：启动 / 停止 */
async function onToggleClient(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  clientLines.value = []

  if (client.running) {
    try {
      const result = await hostApi.mqtt.stopClient()
      client.running = result.running
    } catch (cause: unknown) {
      ElMessage.error(`停止失败：${cause instanceof Error ? cause.message : String(cause)}`)
    }
    return
  }

  try {
    const result = await hostApi.mqtt.startClient(
      config.ip,
      config.port,
      config.userName,
      config.password,
      config.isValidator,
    )
    client.running = result.running
  } catch (cause: unknown) {
    // 用户名/密码校验失败与连接失败都经同一出口回来
    notify(cause instanceof Error ? cause.message : String(cause))
  }
}

/** 客户端：重连（成败看日志） */
async function onReconnect(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }
  try {
    const result = await hostApi.mqtt.reconnect()
    client.running = result.running
  } catch (cause: unknown) {
    ElMessage.error(`重连失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 客户端：订阅主题 */
async function onSubscribe(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }
  try {
    await hostApi.mqtt.subscribe(config.topic)
  } catch (cause: unknown) {
    notify(cause instanceof Error ? cause.message : String(cause))
  }
}

/** 客户端：退订主题 */
async function onUnsubscribe(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }
  try {
    await hostApi.mqtt.unsubscribe(config.topic)
  } catch (cause: unknown) {
    notify(cause instanceof Error ? cause.message : String(cause))
  }
}

/** 客户端：发布消息 */
async function onPublish(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!config.message) {
    // 旧版此处只写一行红色日志
    appendLine(clientLines, 'error', '发送信息不可为空！')
    return
  }

  try {
    await hostApi.mqtt.publish(config.topic, config.message, config.retained)
  } catch (cause: unknown) {
    notify(cause instanceof Error ? cause.message : String(cause))
  }
}
</script>

<template>
  <div class="mqtt-debug">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      show-icon
      :closable="false"
      title="宿主桥接不可用：当前不在 WebView2 宿主中，MQTT 能力不可用"
    />

    <el-tabs v-model="activeTab" class="tabs">
      <el-tab-pane name="server">
        <template #label>
          <span class="tab-label">Broker 服务端</span>
        </template>

        <div class="pane">
          <el-card shadow="never" class="config">
            <div class="row">
              <span class="label">IP地址：</span>
              <el-input v-model="config.ip" class="ip" :disabled="broker.running" />
              <span class="label">端口：</span>
              <el-input v-model="config.port" class="port" :disabled="broker.running" />
              <el-button type="primary" @click="onToggleBroker">{{ broker.buttonText }}</el-button>
              <el-button @click="activeTab = 'client'">启动客户端</el-button>
              <span class="state">
                <i class="dot" :class="{ on: broker.running }" />
                {{ broker.running ? `运行中（${broker.clients.length} 个客户端）` : '未运行' }}
              </span>
            </div>
            <div class="row hint">
              <el-checkbox v-model="broker.persistentSessions" :disabled="broker.running">
                保持会话（持久会话）
              </el-checkbox>
              <el-button link type="primary" @click="onRefreshClients">刷新客户端</el-button>
              <span class="tip">旧版硬编码为保持会话；ClientId 由客户端每次连接随机生成</span>
            </div>
          </el-card>

          <div class="body">
            <el-card shadow="never" class="clients">
              <template #header>
                <div class="card-title">
                  <span>已连接客户端</span>
                  <span class="count">{{ broker.clients.length }}</span>
                </div>
              </template>
              <div v-if="broker.clients.length === 0" class="empty">暂无客户端连接</div>
              <ul v-else class="client-list">
                <li v-for="item in broker.clients" :key="item.clientId" class="client-row">
                  <span class="conn-id">{{ item.clientId }}</span>
                  <span class="addr">{{ item.endpoint }}</span>
                </li>
              </ul>
            </el-card>

            <el-card shadow="never" class="console-card">
              <DebugConsole :lines="serverLines" placeholder="Broker 日志（启停、客户端上下线、主题订阅、消息）" />
            </el-card>
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane name="client">
        <template #label>
          <span class="tab-label">客户端（MQTTX 风格）</span>
        </template>

        <div class="mqttx">
          <div class="side">
            <el-card shadow="never" class="side-card">
              <template #header>
                <div class="card-title">
                  <span>连接</span>
                  <span class="state">
                    <i class="dot" :class="{ on: client.running }" />
                    {{ client.running ? '已连接' : '未连接' }}
                  </span>
                </div>
              </template>

              <div class="field">
                <span class="label">IP地址</span>
                <el-input v-model="config.ip" class="ip" :disabled="client.running" />
              </div>
              <div class="field">
                <span class="label">端口</span>
                <el-input v-model="config.port" class="port" :disabled="client.running" />
              </div>
              <div class="field">
                <span class="label">用户名</span>
                <el-input v-model="config.userName" class="username" :disabled="client.running" />
              </div>
              <div class="field">
                <span class="label">密码</span>
                <el-input
                  v-model="config.password"
                  class="password"
                  type="password"
                  show-password
                  :disabled="client.running"
                />
              </div>
              <el-checkbox v-model="config.isValidator" class="validator">
                校验用户名/密码（旧版默认关闭）
              </el-checkbox>

              <div class="actions">
                <el-button type="primary" @click="onToggleClient">{{ client.buttonText }}</el-button>
                <el-button :disabled="!client.running" @click="onReconnect">重连</el-button>
              </div>
            </el-card>

            <el-card shadow="never" class="side-card">
              <template #header>
                <span>订阅主题</span>
              </template>

              <el-input v-model="config.topic" placeholder="TestTopic" />
              <div class="actions">
                <el-button type="warning" @click="onSubscribe">订阅</el-button>
                <el-button type="danger" @click="onUnsubscribe">退订</el-button>
              </div>
              <p class="tip">订阅/退订结果经日志返回（旧实现为 async void，无返回值）</p>
            </el-card>
          </div>

          <div class="main">
            <el-card shadow="never" class="console-card">
              <DebugConsole :lines="clientLines" placeholder="客户端日志（连接、订阅、收发的消息）" />
            </el-card>

            <el-card shadow="never" class="publish">
              <div class="row">
                <span class="label">主题：</span>
                <el-input v-model="config.topic" class="topic" />
                <el-checkbox v-model="config.retained">是否保留</el-checkbox>
                <el-button type="primary" @click="onPublish">发送</el-button>
              </div>
              <el-input
                v-model="config.message"
                type="textarea"
                :rows="3"
                class="payload"
                placeholder="client sends message"
              />
            </el-card>
          </div>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped>
.mqtt-debug {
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

.topic {
  flex: 1;
  min-width: 180px;
}

.state {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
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
  flex: 0 0 240px;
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
  flex-direction: column;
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

/* MQTTX 形态：左配置 / 右消息流 + 发布区 */
.mqttx {
  display: flex;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.side {
  flex: 0 0 300px;
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 0;
  overflow: auto;
}

.side-card :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.validator {
  margin-top: 2px;
}

.actions {
  display: flex;
  gap: 8px;
  margin-top: 4px;
}

.tip {
  margin: 0;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.main {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 0;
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

.publish :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 12px 14px;
}

.payload :deep(textarea) {
  font-family: Consolas, 'Courier New', monospace;
}
</style>
