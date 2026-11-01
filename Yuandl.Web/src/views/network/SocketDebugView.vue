<!--
  工具：Socket 调试（菜单：网络与调试）
  路由：/debugging/socket
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.socket、@/api/bridge、@/api/messages
-->

<script setup lang="ts">
import { usePageTask } from "@/composables/usePageTask";

import { hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge";
import {
  HostMessageNames,
  type DebugLogPayload,
  type SocketClientStatePayload,
  type SocketServerClientsPayload,
  type SocketServerStatePayload,
} from "@/api/messages";
import DebugConsole from "@/components/DebugConsole.vue";
import { usePageLoading } from '@/composables/usePageLoading'
import { Delete, Promotion, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-socket" });

/**
 * Socket 调试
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

const { t, te } = useI18n();

interface ConsoleLine {
  /** 时间戳文本 `HH:mm:ss`（由页面本地生成，宿主不提供） */
  time: string;
  /** 行级别：`info` 普通输出 / `error` 失败与异常 */
  level: "info" | "error";
  /** 正文；词条能命中时已按当前语言渲染，否则是宿主给的原始输出 */
  message: string;
}

/** 控制台保留的行数上限 */
const MAX_LINES = 500;

const nativeBridgeAvailable = isDomainAvailable("native");

const activeTab = ref<"server" | "client">("server");

/** 服务端面板 */
const server = reactive({
  ip: "127.0.0.1",
  port: "1605",
  message: "The server sends a message",
  running: false,
  /** 兼容开关：回显不补 `\r\n` */
  compatEcho: false,
  clients: [] as Array<{ connId: string; ip: string; port: number }>,
});

/** 客户端面板 */
const client = reactive({
  ip: "127.0.0.1",
  port: "1605",
  heartbeat: "",
  message: "client sends message",
  on: false,
  connected: false,
  connId: "",
  /** 兼容开关：发送内容加 JSON 引号 */
  compatQuoted: false,
});

/**
 * 按钮文案按**运行状态**派生 —— 宿主只回 `running`，文案 100% 归前端词条，
 * 语言切换只在前端生效。
 */
const serverButtonText = computed(() =>
  server.running
    ? t("pages.socketDebug.btnStopListening")
    : t("pages.socketDebug.btnStartListening"),
);

const clientButtonText = computed(() =>
  client.on
    ? t("pages.socketDebug.btnDisconnect")
    : t("pages.socketDebug.btnStartClientConnect"),
);

const serverLines = ref<ConsoleLine[]>([]);
const clientLines = ref<ConsoleLine[]>([]);

const serverClientCount = computed(() => server.clients.length);

let unsubscribers: Array<() => void> = [];

/** 返回当前时间时间。 */
function nowTime(): string {
  const date = new Date();
  const pad = (value: number): string => String(value).padStart(2, "0");
  return `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
}

/** 追加一行本地日志（例如输入为空时） */
function appendLocal(
  target: typeof serverLines,
  level: "info" | "error",
  message: string,
): void {
  const next = [...target.value, { time: nowTime(), level, message }];
  target.value =
    next.length > MAX_LINES ? next.slice(next.length - MAX_LINES) : next;
}

/**
 * 把宿主日志渲染成一行。
 *
 * 🔴 有限模板走 `messageKey + messageParams`（宿主不再拼句子）；
 *    参数值若本身是词条键（断开原因等受控标识），一并翻译；
 *    没有词条时原样显示 `message` —— 异常原文 / 报文属数据，不翻译。
 */
function formatRemote(payload: DebugLogPayload): string {
  const rawKey = payload.messageKey ?? "";
  const key = !rawKey
    ? ""
    : rawKey.startsWith("pages.")
      ? rawKey
      : `pages.socketDebug.log.${rawKey}`;
  if (!key || !te(key)) {
    return payload.message;
  }

  const params: Record<string, unknown> = {};
  for (const [name, value] of Object.entries(payload.messageParams ?? {})) {
    params[name] =
      name === "reason" && !value
        ? t("pages.socketDebug.reason.unknown")
        : typeof value === "string" && value.startsWith("pages.") && te(value)
          ? t(value)
          : value;
  }
  return t(key, params);
}

/** 追加 Remote。 */
function appendRemote(
  target: typeof serverLines,
  payload: DebugLogPayload,
): void {
  appendLocal(target, payload.level, formatRemote(payload));
}

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    unsubscribers = [
      onHostEvent<DebugLogPayload>(HostMessageNames.SocketLog, (payload) => {
        if (!payload) {
          return;
        }
        appendRemote(
          payload.source === "client" ? clientLines : serverLines,
          payload,
        );
      }),
      onHostEvent<SocketServerStatePayload>(
        HostMessageNames.SocketServerState,
        (payload) => {
          if (payload) {
            server.running = payload.running;
          }
        },
      ),
      onHostEvent<SocketServerClientsPayload>(
        HostMessageNames.SocketServerClients,
        (payload) => {
          server.clients = payload?.clients ?? [];
        },
      ),
      onHostEvent<SocketClientStatePayload>(
        HostMessageNames.SocketClientState,
        (payload) => {
          if (payload) {
            client.on = payload.on;
            client.connected = payload.connected;
            client.connId = payload.connId ?? "";
          }
        },
      ),
    ];

    if (!nativeBridgeAvailable) {
      return;
    }

    // 与宿主对齐（热重载/切页返回时宿主可能仍有监听在跑）
    try {
      const [serverState, clientState, clients] = await Promise.all([
        hostApi.socket.serverState(),
        hostApi.socket.clientState(),
        hostApi.socket.serverClients(),
      ]);
      if (serverState.running) {
        server.running = true;
      }
      if (clientState.on) {
        client.on = clientState.on;
        client.connected = clientState.connected;
        client.connId = clientState.connId ?? "";
      }
      server.clients = clients.clients;
    } catch {
      // 对齐失败不阻塞页面（宿主不可用时页面仍可浏览）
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

  // 卸载时：重置服务端并关闭所有客户端
  if (nativeBridgeAvailable) {
    void hostApi.socket.reset().catch(() => undefined);
  }
});

/**
 * 释放本页的 socket 资源（服务端监听 + 所有客户端连接），幂等且静默。
 */
async function releaseSocket(): Promise<void> {
  server.running = false;
  client.on = false;
  client.connected = false;
  client.connId = "";
  server.clients = [];
  if (!nativeBridgeAvailable) return;
  try {
    await hostApi.socket.reset();
  } catch {
    /* 重置失败不影响关闭流程：宿主侧连接会随进程退出回收 */
  }
}

/**
 * 有服务端在监听或客户端已连接 → 登记为页面任务。
 *
 * 🔴 宿主持有真实 socket（监听端口 / 长连接），关闭标签页必须有确认 + 显式 reset，
 *    否则端口一直被占用、下次开启会撞「端口占用」。
 */
usePageTask({
  id: "socket-debug",
  label: "pages.socketDebug.taskRunning",
  active: computed(() => server.running || client.on),
  stop: releaseSocket,
});

/** 服务端：开启 / 停止监听（不论开停都先清空控制台） */
async function onToggleServer(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.socketDebug.bridgeUnavailableShort"));
    return;
  }

  if (server.running) {
    serverLines.value = [];
    try {
      const result = await hostApi.socket.stopServer();
      server.running = result.running;
    } catch (cause: unknown) {
      ElMessage.error(
        t("pages.socketDebug.stopFailed", {
          msg: formatHostError(cause),
        }),
      );
    }
    return;
  }

  serverLines.value = [];
  try {
    const result = await hostApi.socket.startServer(
      server.ip,
      server.port,
      server.compatEcho,
    );
    server.running = result.running;
    if (result.port) {
      ElMessage.success(
        t("pages.socketDebug.listening", {
          address: result.address,
          port: result.port,
        }),
      );
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.socketDebug.startFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 服务端：向全部客户端广播 */
async function onServerSend(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.socketDebug.bridgeUnavailableShort"));
    return;
  }
  if (!server.message) {
    // 此处只写一行红色日志，不弹提示
    appendLocal(serverLines, "error", t("pages.socketDebug.emptyMessage"));
    return;
  }

  try {
    await hostApi.socket.sendServer(server.message);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.socketDebug.broadcastFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 客户端：开始 / 断开连接（不论连断都先清空控制台） */
async function onToggleClient(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.socketDebug.bridgeUnavailableShort"));
    return;
  }

  if (client.on) {
    clientLines.value = [];
    try {
      const result = await hostApi.socket.stopClient();
      client.on = result.on;
      client.connected = result.connected;
    } catch (cause: unknown) {
      ElMessage.error(
        t("pages.socketDebug.disconnectFailed", {
          msg: formatHostError(cause),
        }),
      );
    }
    return;
  }

  clientLines.value = [];
  try {
    const result = await hostApi.socket.startClient(
      client.ip,
      client.port,
      client.heartbeat,
      client.compatQuoted,
    );
    client.on = result.on;
    client.connected = result.connected;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.socketDebug.connectFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 客户端：发送一条文本 */
async function onClientSend(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.socketDebug.bridgeUnavailableShort"));
    return;
  }
  if (!client.message) {
    appendLocal(clientLines, "error", t("pages.socketDebug.emptyMessage"));
    return;
  }

  try {
    await hostApi.socket.sendClient(client.message, client.compatQuoted);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.socketDebug.sendFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 客户端：心跳内容随输入即时同步到宿主 */
async function onHeartbeatChange(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }
  try {
    await hostApi.socket.setHeartbeat(client.heartbeat);
  } catch {
    // 心跳同步失败不影响连接
  }
}

/** 从服务端页签一键切到客户端页签 */
function onOpenClient(): void {
  activeTab.value = "client";
}

/** 响应清空服务记录事件。 */
function onClearServerLog(): void {
  serverLines.value = [];
}

/** 响应清空客户端记录事件。 */
function onClearClientLog(): void {
  clientLines.value = [];
}
</script>

<template>
  <div v-loading="pageLoading" class="socket-debug">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      show-icon
      :closable="false"
      :title="t('pages.socketDebug.bridgeUnavailable')"
    />

    <el-tabs v-model="activeTab" class="tabs">
      <el-tab-pane name="server">
        <template #label>
          <span class="tab-label">{{ t("pages.socketDebug.tabServer") }}</span>
        </template>

        <div class="pane">
          <el-card shadow="never" class="config">
            <div class="row">
              <span class="label">{{ t("pages.socketDebug.tcpAddress") }}</span>
              <el-input
                v-model="server.ip"
                class="ip"
                :disabled="server.running"
              />
              <el-input
                v-model="server.port"
                class="port"
                :disabled="server.running"
              />
              <el-button type="primary" @click="onToggleServer">
                {{ serverButtonText }}
              </el-button>
              <el-button :icon="VideoPlay" @click="onOpenClient">{{
                t("pages.socketDebug.btnStartClient")
              }}</el-button>
              <span class="state">
                <i class="dot" :class="{ on: server.running }" />
                {{
                  server.running
                    ? t("pages.socketDebug.stateListening", {
                        count: serverClientCount,
                      })
                    : t("pages.socketDebug.stateNotListening")
                }}
              </span>
            </div>
            <div class="row hint">
              <el-checkbox
                v-model="server.compatEcho"
                :disabled="server.running"
              >
                {{ t("pages.socketDebug.compatEcho") }}
              </el-checkbox>
              <span class="tip">
                {{ t("pages.socketDebug.compatEchoTip") }}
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
              <el-button type="primary" :icon="Promotion" @click="onServerSend">{{
                t("pages.socketDebug.send")
              }}</el-button>
              <el-button :icon="Delete" @click="onClearServerLog">{{
                t("pages.socketDebug.clearLog")
              }}</el-button>
            </div>
          </el-card>

          <div class="body">
            <el-card shadow="never" class="clients">
              <template #header>
                <div class="card-title">
                  <span>{{ t("pages.socketDebug.connectedClients") }}</span>
                  <span class="count">{{ serverClientCount }}</span>
                </div>
              </template>
              <div v-if="serverClientCount === 0" class="empty">
                {{ t("pages.socketDebug.noClients") }}
              </div>
              <ul v-else class="client-list">
                <li
                  v-for="item in server.clients"
                  :key="item.connId"
                  class="client-row"
                >
                  <span class="conn-id">{{
                    t("pages.socketDebug.clientNo", { id: item.connId })
                  }}</span>
                  <span class="addr">{{ item.ip }}:{{ item.port }}</span>
                </li>
              </ul>
            </el-card>

            <el-card shadow="never" class="console-card">
              <DebugConsole
                :lines="serverLines"
                :placeholder="t('pages.socketDebug.serverLogPlaceholder')"
              />
            </el-card>
          </div>
        </div>
      </el-tab-pane>

      <el-tab-pane name="client">
        <template #label>
          <span class="tab-label">{{ t("pages.socketDebug.tabClient") }}</span>
        </template>

        <div class="pane">
          <el-card shadow="never" class="config">
            <div class="row">
              <span class="label">{{ t("pages.socketDebug.tcpAddress") }}</span>
              <el-input v-model="client.ip" class="ip" :disabled="client.on" />
              <el-input
                v-model="client.port"
                class="port"
                :disabled="client.on"
              />
              <el-button type="primary" @click="onToggleClient">{{
                clientButtonText
              }}</el-button>
              <span class="state">
                <i class="dot" :class="{ on: client.connected }" />
                {{
                  client.connected
                    ? t("pages.socketDebug.stateConnected", {
                        conn: client.connId ? ` (connId ${client.connId})` : "",
                      })
                    : client.on
                      ? t("pages.socketDebug.stateConnecting")
                      : t("pages.socketDebug.stateNotConnected")
                }}
              </span>
            </div>
            <div class="row">
              <span class="label">{{
                t("pages.socketDebug.heartbeatLabel")
              }}</span>
              <el-input
                v-model="client.heartbeat"
                class="heartbeat"
                :placeholder="t('pages.socketDebug.heartbeatPlaceholder')"
                @change="onHeartbeatChange"
              />
              <el-checkbox v-model="client.compatQuoted">
                {{ t("pages.socketDebug.compatQuoted") }}
              </el-checkbox>
            </div>
          </el-card>

          <el-card shadow="never" class="config">
            <div class="row">
              <el-input
                v-model="client.message"
                class="msg"
                placeholder="client sends message"
              />
              <el-button type="primary" :icon="Promotion" @click="onClientSend">{{
                t("pages.socketDebug.send")
              }}</el-button>
              <el-button :icon="Delete" @click="onClearClientLog">{{
                t("pages.socketDebug.clearLog")
              }}</el-button>
            </div>
          </el-card>

          <div class="body">
            <el-card shadow="never" class="console-card">
              <DebugConsole
                :lines="clientLines"
                :placeholder="t('pages.socketDebug.clientLogPlaceholder')"
              />
            </el-card>
          </div>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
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
  align-items: center;
  justify-content: space-between;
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

