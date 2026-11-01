<!--
  工具：MQTT 测试（菜单：网络与调试）
  路由：/debugging/mqtt
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.mqtt、@/api/bridge、@/api/messages
-->

<script setup lang="ts">

import { hostApi, isDomainAvailable } from "@/api/host";
import { formatHostError, onHostEvent } from "@/api/bridge";
import {
  HostMessageNames,
  type DebugLogPayload,
  type MqttClientStatePayload,
  type MqttServerClientsPayload,
  type MqttServerStatePayload,
} from "@/api/messages";
import DebugConsole from "@/components/DebugConsole.vue";
import { hasMessage } from "@/locales";
import { usePageLoading } from '@/composables/usePageLoading'
import { usePageTask } from "@/composables/usePageTask";
import { Connection, Refresh, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-mqtt" });

/**
 * MQTT 测试
 * 内置 broker + 客户端。宿主侧用 `Yuandl.Extensions/Helpers/MQTTHelper`（MQTTnet 4.3.7.1207）。
 *
 * 三点设计说明：
 *  1. 客户端改为同页页签，按 **MQTTX 形态**
 *     组织（左侧连接/订阅，右侧消息流 + 发布区）。
 *  2. broker 与客户端**共享同一份连接配置**：
 *     IP / 端口 / 用户名 / 密码 / 校验开关 / 主题在本页是**共享字段** —— 保留该语义，
 *     "本机自建 broker + 自连自测"才能一次填好。
 *  3. MQTTHelper 的成败结果**只经日志回调**回来（subscribe/unsubscribe 甚至是 `async void`），
 *     故订阅、退订、重连这些动作只保证"已发出"，成败看控制台日志。
 */

interface ConsoleLine {
  /** 日志时间（本地 `HH:mm:ss` 文本，直接用宿主侧给的时间或前端格式化结果） */
  time: string;
  /** 日志级别：`error` 用于订阅/连接失败等高亮行，其余为 `info` */
  level: "info" | "error";
  /** 日志正文，来自宿主 `MQTTHelper` 的日志回调 */
  message: string;
}

/** 控制台保留的行数上限 */
const MAX_LINES = 500;

const nativeBridgeAvailable = isDomainAvailable("native");

const { t } = useI18n();

const activeTab = ref<"server" | "client">("server");

/** 共享连接配置 */
const config = reactive({
  ip: "127.0.0.1",
  port: "1605",
  userName: "admin",
  password: "admin888",
  /** 是否校验用户名/密码 */
  isValidator: false,
  /** 订阅/发布共用的主题 */
  topic: "TestTopic",
  /** 发布内容 */
  message: "client sends message",
  /** 是否保留消息 */
  retained: true,
});

/** Broker 面板 */
const broker = reactive({
  /** 是否保持会话 */
  persistentSessions: true,
  running: false,
  clients: [] as Array<{ clientId: string; endpoint: string }>,
});

/** 客户端面板 */
const client = reactive({
  running: false,
});

/**
 * 按钮文案按**运行状态**派生 —— 宿主只回 `running`，文案 100% 归前端词条，
 * 语言切换只在前端生效。
 */
const brokerButtonText = computed(() =>
  broker.running
    ? t("pages.mqttDebug.btnStopListening")
    : t("pages.mqttDebug.btnStartListening"),
);

/** 客户端按钮恒为「启动/停止」（宿主从不改它的文案） */
const clientButtonText = computed(() => t("pages.mqttDebug.btnStartStop"));

const serverLines = ref<ConsoleLine[]>([]);
const clientLines = ref<ConsoleLine[]>([]);

let unsubscribers: Array<() => void> = [];

/** 返回当前时间时间。 */
function nowTime(): string {
  const date = new Date();
  const pad = (value: number): string => String(value).padStart(2, "0");
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

/** 追加行。 */
function appendLine(
  target: typeof serverLines,
  level: "info" | "error",
  message: string,
): void {
  const next = [...target.value, { time: nowTime(), level, message }];
  target.value =
    next.length > MAX_LINES ? next.slice(next.length - MAX_LINES) : next;
}

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    unsubscribers = [
      onHostEvent<DebugLogPayload>(HostMessageNames.MqttLog, (payload) => {
        if (!payload) {
          return;
        }
        appendLine(
          payload.source === "client" ? clientLines : serverLines,
          payload.level,
          renderLogLine(payload),
        );
      }),
      onHostEvent<MqttServerStatePayload>(
        HostMessageNames.MqttServerState,
        (payload) => {
          if (payload) {
            broker.running = payload.running;
          }
        },
      ),
      onHostEvent<MqttServerClientsPayload>(
        HostMessageNames.MqttServerClients,
        (payload) => {
          broker.clients = payload?.clients ?? [];
        },
      ),
      onHostEvent<MqttClientStatePayload>(
        HostMessageNames.MqttClientState,
        (payload) => {
          if (payload) {
            client.running = payload.running;
          }
        },
      ),
    ];

    if (!nativeBridgeAvailable) {
      return;
    }

    try {
      const [serverState, clientState] = await Promise.all([
        hostApi.mqtt.serverState(),
        hostApi.mqtt.clientState(),
      ]);
      // 只在确实处于开启态时改写状态，避免首屏把按钮文案覆写掉
      if (serverState.running) {
        broker.running = true;
      }
      client.running = clientState.running;
    } catch {
      // 对齐失败不阻塞页面
    }
  } finally {
    markLoaded()
  }
});

onBeforeUnmount(() => {
  for (const unsubscribe of unsubscribers) {
    unsubscribe();
  }
  unsubscribers = [];

  // 卸载时：重置 broker 并断开所有客户端
  if (nativeBridgeAvailable) {
    void hostApi.mqtt.reset().catch(() => undefined);
  }
});

/**
 * 释放本页的 MQTT 资源（broker 监听 + 客户端连接），幂等且静默。
 */
async function releaseMqtt(): Promise<void> {
  broker.running = false;
  broker.clients = [];
  client.running = false;
  if (!nativeBridgeAvailable) return;
  try {
    await hostApi.mqtt.reset();
  } catch {
    /* 重置失败不影响关闭流程：宿主侧连接会随进程退出回收 */
  }
}

/**
 * broker 在监听或客户端已连接 → 登记为页面任务（端口 / 长连接由宿主持有）。
 */
usePageTask({
  id: "mqtt-debug",
  label: "pages.mqttDebug.taskRunning",
  active: computed(() => broker.running || client.running),
  stop: releaseMqtt,
});

/**
 * 把宿主日志转成一行。
 * 有 messageKey 且词条存在 → 按当前语言渲染（参数来自宿主 messageParams）；
 * 否则原样输出宿主 message —— 自由文本（异常原文/路径等）按约定不翻译。
 */
function renderLogLine(payload: DebugLogPayload): string {
  const key = payload.messageKey
    ? `pages.mqttDebug.log.${payload.messageKey}`
    : "";
  if (!key || !hasMessage(key)) return payload.message;
  return t(key, (payload.messageParams ?? {}) as Record<string, unknown>);
}

/** 错误提示 */
function notify(message: string): void {
  ElMessage.error(t("pages.mqttDebug.friendlyTip", { msg: message }));
}

/** Broker：开启 / 停止监听 */
async function onToggleBroker(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.mqttDebug.bridgeUnavailable"));
    return;
  }

  serverLines.value = [];

  if (broker.running) {
    try {
      const result = await hostApi.mqtt.stopServer();
      broker.running = result.running;
      broker.clients = [];
    } catch (cause: unknown) {
      ElMessage.error(
        t("pages.mqttDebug.stopServerFailed", { msg: formatHostError(cause) }),
      );
    }
    return;
  }

  try {
    const result = await hostApi.mqtt.startServer(
      config.ip,
      config.port,
      broker.persistentSessions,
    );
    broker.running = result.running;
  } catch (cause: unknown) {
    // 失败时回退到「开始监听」
    broker.running = false;
    ElMessage.error(
      t("pages.mqttDebug.startServerFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** Broker：刷新已连接客户端列表 */
async function onRefreshClients(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }
  try {
    const result = await hostApi.mqtt.serverClients();
    broker.clients = result.clients;
  } catch {
    // 忽略
  }
}

/** 客户端：启动 / 停止 */
async function onToggleClient(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.mqttDebug.bridgeUnavailable"));
    return;
  }

  clientLines.value = [];

  if (client.running) {
    try {
      const result = await hostApi.mqtt.stopClient();
      client.running = result.running;
    } catch (cause: unknown) {
      ElMessage.error(
        t("pages.mqttDebug.stopClientFailed", { msg: formatHostError(cause) }),
      );
    }
    return;
  }

  try {
    const result = await hostApi.mqtt.startClient(
      config.ip,
      config.port,
      config.userName,
      config.password,
      config.isValidator,
    );
    client.running = result.running;
  } catch (cause: unknown) {
    // 用户名/密码校验失败与连接失败都经同一出口回来
    notify(formatHostError(cause));
  }
}

/** 客户端：重连（成败看日志） */
async function onReconnect(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }
  try {
    const result = await hostApi.mqtt.reconnect();
    client.running = result.running;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.mqttDebug.reconnectFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 客户端：订阅主题 */
async function onSubscribe(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }
  try {
    await hostApi.mqtt.subscribe(config.topic);
  } catch (cause: unknown) {
    notify(formatHostError(cause));
  }
}

/** 客户端：退订主题 */
async function onUnsubscribe(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }
  try {
    await hostApi.mqtt.unsubscribe(config.topic);
  } catch (cause: unknown) {
    notify(formatHostError(cause));
  }
}

/** 客户端：发布消息 */
async function onPublish(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.mqttDebug.bridgeUnavailable"));
    return;
  }
  if (!config.message) {
    // 此处只写一行红色日志
    appendLine(clientLines, "error", t("pages.mqttDebug.publishEmpty"));
    return;
  }

  try {
    await hostApi.mqtt.publish(config.topic, config.message, config.retained);
  } catch (cause: unknown) {
    notify(formatHostError(cause));
  }
}
</script>

<template>
  <div v-loading="pageLoading" class="mqtt-debug">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      show-icon
      :closable="false"
      :title="t('pages.mqttDebug.bridgeUnavailableTitle')"
    />

    <el-tabs v-model="activeTab" class="tabs">
      <el-tab-pane name="server">
        <template #label>
          <span class="tab-label">{{ t("pages.mqttDebug.tabServer") }}</span>
        </template>

        <div class="pane">
          <el-card shadow="never" class="config">
            <div class="row">
              <span class="label">{{ t("pages.mqttDebug.labelIpColon") }}</span>
              <el-input
                v-model="config.ip"
                class="ip"
                :disabled="broker.running"
              />
              <span class="label">{{
                t("pages.mqttDebug.labelPortColon")
              }}</span>
              <el-input
                v-model="config.port"
                class="port"
                :disabled="broker.running"
              />
              <el-button type="primary" @click="onToggleBroker">{{
                brokerButtonText
              }}</el-button>
              <el-button :icon="VideoPlay" @click="activeTab = 'client'">{{
                t("pages.mqttDebug.btnStartClient")
              }}</el-button>
              <span class="state">
                <i class="dot" :class="{ on: broker.running }" />
                {{
                  broker.running
                    ? t("pages.mqttDebug.runningWithClients", {
                        count: broker.clients.length,
                      })
                    : t("pages.mqttDebug.notRunning")
                }}
              </span>
            </div>
            <div class="row hint">
              <el-checkbox
                v-model="broker.persistentSessions"
                :disabled="broker.running"
              >
                {{ t("pages.mqttDebug.keepSession") }}
              </el-checkbox>
              <el-button link type="primary" :icon="Refresh" @click="onRefreshClients">{{
                t("pages.mqttDebug.btnRefreshClients")
              }}</el-button>
              <span class="tip">{{ t("pages.mqttDebug.tipSession") }}</span>
            </div>
          </el-card>

          <div class="body">
            <el-card shadow="never" class="clients">
              <template #header>
                <div class="card-title">
                  <span>{{ t("pages.mqttDebug.connectedClientsTitle") }}</span>
                  <span class="count">{{ broker.clients.length }}</span>
                </div>
              </template>
              <div v-if="broker.clients.length === 0" class="empty">
                {{ t("pages.mqttDebug.noClients") }}
              </div>
              <ul v-else class="client-list">
                <li
                  v-for="item in broker.clients"
                  :key="item.clientId"
                  class="client-row"
                >
                  <span class="conn-id">{{ item.clientId }}</span>
                  <span class="addr">{{ item.endpoint }}</span>
                </li>
              </ul>
            </el-card>

            <el-card shadow="never" class="console-card">
              <DebugConsole
                :lines="serverLines"
                :placeholder="t('pages.mqttDebug.placeholderServer')"
              />
            </el-card>
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane name="client">
        <template #label>
          <span class="tab-label">{{ t("pages.mqttDebug.tabClient") }}</span>
        </template>

        <div class="mqttx">
          <div class="side">
            <el-card shadow="never" class="side-card">
              <template #header>
                <div class="card-title">
                  <span>{{ t("pages.mqttDebug.cardConnection") }}</span>
                  <span class="state">
                    <i class="dot" :class="{ on: client.running }" />
                    {{
                      client.running
                        ? t("pages.mqttDebug.connected")
                        : t("pages.mqttDebug.notConnected")
                    }}
                  </span>
                </div>
              </template>

              <div class="field">
                <span class="label">{{ t("pages.mqttDebug.labelIp") }}</span>
                <el-input
                  v-model="config.ip"
                  class="ip"
                  :disabled="client.running"
                />
              </div>
              <div class="field">
                <span class="label">{{ t("pages.mqttDebug.labelPort") }}</span>
                <el-input
                  v-model="config.port"
                  class="port"
                  :disabled="client.running"
                />
              </div>
              <div class="field">
                <span class="label">{{
                  t("pages.mqttDebug.labelUserName")
                }}</span>
                <el-input
                  v-model="config.userName"
                  class="username"
                  :disabled="client.running"
                />
              </div>
              <div class="field">
                <span class="label">{{
                  t("pages.mqttDebug.labelPassword")
                }}</span>
                <el-input
                  v-model="config.password"
                  class="password"
                  type="password"
                  show-password
                  :disabled="client.running"
                />
              </div>
              <el-checkbox v-model="config.isValidator" class="validator">
                {{ t("pages.mqttDebug.optValidator") }}
              </el-checkbox>

              <div class="actions">
                <el-button type="primary" @click="onToggleClient">{{
                  clientButtonText
                }}</el-button>
                <el-button :disabled="!client.running" :icon="Connection" @click="onReconnect">{{
                  t("pages.mqttDebug.btnReconnect")
                }}</el-button>
              </div>
            </el-card>

            <el-card shadow="never" class="side-card">
              <template #header>
                <span>{{ t("pages.mqttDebug.cardTopic") }}</span>
              </template>

              <el-input v-model="config.topic" placeholder="TestTopic" />
              <div class="actions">
                <el-button type="warning" @click="onSubscribe">{{
                  t("pages.mqttDebug.btnSubscribe")
                }}</el-button>
                <el-button type="danger" @click="onUnsubscribe">{{
                  t("pages.mqttDebug.btnUnsubscribe")
                }}</el-button>
              </div>
              <p class="tip">{{ t("pages.mqttDebug.tipSubscribe") }}</p>
            </el-card>
          </div>

          <div class="main">
            <el-card shadow="never" class="console-card">
              <DebugConsole
                :lines="clientLines"
                :placeholder="t('pages.mqttDebug.placeholderClient')"
              />
            </el-card>

            <el-card shadow="never" class="publish">
              <div class="row">
                <span class="label">{{
                  t("pages.mqttDebug.labelTopicColon")
                }}</span>
                <el-input v-model="config.topic" class="topic" />
                <el-checkbox v-model="config.retained">{{
                  t("pages.mqttDebug.optRetained")
                }}</el-checkbox>
                <el-button type="primary" @click="onPublish">{{
                  t("pages.mqttDebug.btnPublish")
                }}</el-button>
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

<style scoped lang="scss">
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
  font-size: var(--ydl-font-xs);
}

.label {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
}

.empty {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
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
  font-family: Consolas, "Courier New", monospace;
}
</style>

