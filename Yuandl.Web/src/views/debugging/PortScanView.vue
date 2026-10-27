<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import { ElMessage } from "element-plus";
import { useI18n } from "vue-i18n";
import { hostApi, isDomainAvailable } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { PortScanHitDto, PortScanProgress } from "@/types/host";
defineOptions({ name: "debugging-port-scan" });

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
const nativeBridgeAvailable = computed(() => isDomainAvailable("native"));
const { t, te } = useI18n();

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause);
}

/** 复制文本。 */
async function copyText(text: string, label?: string): Promise<void> {
  if (!text) {
    return;
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text);
    } else {
      await navigator.clipboard.writeText(text);
    }
    ElMessage.success(
      t("pages.portScan.copied", {
        label: label ?? t("pages.portScan.contentLabel"),
      }),
    );
  } catch (cause: unknown) {
    ElMessage.error(t("pages.portScan.copyFailed", { msg: toMessage(cause) }));
  }
}

/* -------------------------------------------------------------------------- */
/* 扫描参数                                                                     */
/* -------------------------------------------------------------------------- */

interface RangePreset {
  /** 词条 key（名称与说明分开存，页面用 `t()` 取值） */
  labelKey: string;
  hintKey: string;
  start: number;
  end: number;
}

const RANGE_PRESETS: readonly RangePreset[] = [
  {
    labelKey: "pages.portScan.presetCommon",
    hintKey: "pages.portScan.presetCommonHint",
    start: 1,
    end: 1024,
  },
  {
    labelKey: "pages.portScan.presetWeb",
    hintKey: "pages.portScan.presetWebHint",
    start: 80,
    end: 8888,
  },
  {
    labelKey: "pages.portScan.presetDatabase",
    hintKey: "pages.portScan.presetDatabaseHint",
    start: 1433,
    end: 27017,
  },
  {
    labelKey: "pages.portScan.presetRemote",
    hintKey: "pages.portScan.presetRemoteHint",
    start: 3306,
    end: 3390,
  },
  {
    labelKey: "pages.portScan.presetHigh",
    hintKey: "pages.portScan.presetHighHint",
    start: 8000,
    end: 9000,
  },
  {
    labelKey: "pages.portScan.presetAll",
    hintKey: "pages.portScan.presetAllHint",
    start: 1,
    end: 65535,
  },
];

const host = ref("127.0.0.1");
const startPort = ref(1);
const endPort = ref(1024);
const timeoutMs = ref(800);
const concurrency = ref(200);
const readBanner = ref(true);

const scanning = ref(false);
/** 扫描快照（轮询端口扫描状态得到，扫的过程中一直在变） */
const progress = ref<PortScanProgress | null>(null);
const errorText = ref("");

/** 轮询定时器（扫描结束/离页必须清掉，否则后台一直在打桥） */
let pollTimer: number | null = null;
let currentTaskId = "";

const portCount = computed(() =>
  Math.max(0, endPort.value - startPort.value + 1),
);

/** 预估耗时：最坏情况 = 端口数 × 超时 / 并发度 */
const estimatedSeconds = computed(() => {
  const ms =
    (portCount.value * timeoutMs.value) / Math.max(1, concurrency.value);
  return Math.round(ms / 100) / 10;
});

/** 应用预设。 */
function applyPreset(preset: RangePreset): void {
  startPort.value = preset.start;
  endPort.value = preset.end;
  if (preset.labelKey === "pages.portScan.presetAll") {
    concurrency.value = 512;
    timeoutMs.value = 300;
  }
}

/** 格式化 Ms。 */
function formatMs(ms: number): string {
  return ms >= 1000 ? `${(ms / 1000).toFixed(2)} s` : `${ms} ms`;
}

/** 停止轮询。 */
function stopPolling(): void {
  if (pollTimer !== null) {
    window.clearTimeout(pollTimer);
    pollTimer = null;
  }
}

/** 轮询一次扫描状态；running 时自动续期 */
async function pollOnce(): Promise<void> {
  if (!currentTaskId) {
    return;
  }
  try {
    const snapshot = await hostApi.native.portScanStatus(currentTaskId);
    progress.value = snapshot;
    if (snapshot.phase === "running") {
      pollTimer = window.setTimeout(() => void pollOnce(), 450);
      return;
    }
    // 结束（done / canceled / failed / none）
    stopPolling();
    scanning.value = false;
    if (snapshot.phase === "failed") {
      // 宿主只回词条键 + 参数，文案由前端词条决定；缺词条时直接显示键名便于发现漏配
      errorText.value = snapshot.errorKey
        ? te(snapshot.errorKey)
          ? t(snapshot.errorKey, snapshot.errorParams ?? {})
          : snapshot.errorKey
        : t("pages.portScan.scanFailedDefault");
      ElMessage.error(t("pages.portScan.scanFailed", { msg: errorText.value }));
    } else if (snapshot.phase === "canceled") {
      ElMessage.info(
        t("pages.portScan.stoppedWithCount", {
          count: snapshot.openCount ?? 0,
        }),
      );
    } else if ((snapshot.openCount ?? 0) === 0) {
      ElMessage.info(t("pages.portScan.scanDoneNoOpen"));
    } else {
      ElMessage.success(
        t("pages.portScan.scanDoneWithCount", { count: snapshot.openCount }),
      );
    }
  } catch (cause: unknown) {
    stopPolling();
    scanning.value = false;
    errorText.value = toMessage(cause);
    ElMessage.error(
      t("pages.portScan.readProgressFailed", { msg: errorText.value }),
    );
  }
}

/** 运行扫描。 */
async function runScan(): Promise<void> {
  if (!nativeBridgeAvailable.value) {
    ElMessage.warning(t("pages.portScan.needHost"));
    return;
  }
  if (!host.value.trim()) {
    ElMessage.warning(t("pages.portScan.needTarget"));
    return;
  }
  if (
    startPort.value < 1 ||
    endPort.value > 65535 ||
    startPort.value > endPort.value
  ) {
    ElMessage.warning(t("pages.portScan.invalidRange"));
    return;
  }

  stopPolling();
  scanning.value = true;
  errorText.value = "";
  progress.value = null;
  try {
    // 只负责启动，立刻返回 taskId —— 不再有 10s 桥超时问题
    const started = await hostApi.native.portScanStart(
      host.value.trim(),
      startPort.value,
      endPort.value,
      timeoutMs.value,
      concurrency.value,
      readBanner.value,
    );
    currentTaskId = started.taskId;
    // 立刻先取一次，避免前 450ms 界面空着
    await pollOnce();
  } catch (cause: unknown) {
    scanning.value = false;
    errorText.value = toMessage(cause);
    ElMessage.error(t("pages.portScan.startFailed", { msg: errorText.value }));
  }
}

/** 停止扫描。 */
async function stopScan(): Promise<void> {
  try {
    await hostApi.native.portScanStop();
  } catch {
    // 停止失败不影响前端收尾
  }
  stopPolling();
  if (currentTaskId) {
    // 再取最后一次，拿到停止瞬间的已发现列表
    try {
      progress.value = await hostApi.native.portScanStatus(currentTaskId);
    } catch {
      /* 读不到就沿用上一帧 */
    }
  }
  scanning.value = false;
  ElMessage.info(t("pages.portScan.scanStopped"));
}

/** 清空结果。 */
function clearResult(): void {
  progress.value = null;
  errorText.value = "";
  currentTaskId = "";
}

onBeforeUnmount(() => {
  stopPolling();
  // 离开页面时停掉后台扫描，别让 socket 一直跑
  if (scanning.value) {
    void hostApi.native.portScanStop().catch(() => undefined);
  }
});

/* -------------------------------------------------------------------------- */
/* 结果处理                                                                     */
/* -------------------------------------------------------------------------- */

/** 常见端口 → 词条键后缀（宿主只回端口号，服务名文案全在前端）。 */
const PORT_SERVICES: Record<number, string> = {
  21: "ftp",
  22: "ssh",
  23: "telnet",
  25: "smtp",
  53: "dns",
  80: "http",
  110: "pop3",
  135: "rpc",
  139: "netbios",
  143: "imap",
  443: "https",
  445: "smb",
  993: "imaps",
  995: "pop3s",
  1433: "sqlServer",
  1521: "oracle",
  3306: "mysql",
  3389: "rdp",
  5432: "postgresql",
  5672: "rabbitmq",
  6379: "redis",
  8080: "httpAlt",
  8443: "httpsAlt",
  8888: "httpAlt",
  9000: "phpFpm",
  9200: "elasticsearch",
  11211: "memcached",
  27017: "mongodb",
};

/** 端口号 → 常见服务名（按当前语言渲染；不在清单里返回空串）。 */
function portService(port: number): string {
  const slug = PORT_SERVICES[port];
  if (!slug) return "";
  const key = `pages.portScan.ports.${slug}`;
  return te(key) ? t(key) : "";
}

/** 只显示有服务名的（常见端口） */
const onlyKnown = ref(false);

const visiblePorts = computed<PortScanHitDto[]>(() => {
  const ports = progress.value?.openPorts ?? [];
  return onlyKnown.value ? ports.filter((p) => portService(p.port)) : ports;
});

const portsText = computed(() =>
  visiblePorts.value
    .map((p) => {
      const service = portService(p.port);
      return `${p.port}${service ? ` (${service})` : ""}`;
    })
    .join("\n"),
);

/** 端口号 → 常见服务（用于列表标注） */
function portTone(hit: PortScanHitDto): "success" | "info" | "warning" {
  if (portService(hit.port)) {
    return "success";
  }
  return "info";
}
</script>

<template>
  <div class="port-scan">
    <el-card shadow="never" class="config-card">
      <template #header>
        <div class="card-header">
          <span class="card-title">{{ t("pages.portScan.configTitle") }}</span>
          <span class="card-actions">
            <el-tag size="small" effect="plain">{{
              t("pages.portScan.portCount", {
                count: portCount.toLocaleString(),
              })
            }}</el-tag>
            <el-tag size="small" effect="plain">
              {{
                t("pages.portScan.estimatedTime", { seconds: estimatedSeconds })
              }}
            </el-tag>
          </span>
        </div>
      </template>

      <div class="config-row">
        <span class="field-label">{{ t("pages.portScan.targetHost") }}</span>
        <el-input
          v-model="host"
          class="host-input"
          :placeholder="t('pages.portScan.hostPlaceholder')"
          clearable
        />
      </div>

      <div class="config-row">
        <span class="field-label">{{ t("pages.portScan.portRange") }}</span>
        <el-input-number
          v-model="startPort"
          :min="1"
          :max="65535"
          :controls="false"
          class="port-input"
        />
        <span class="range-dash">—</span>
        <el-input-number
          v-model="endPort"
          :min="1"
          :max="65535"
          :controls="false"
          class="port-input"
        />
        <el-divider direction="vertical" />
        <span class="field-label">{{ t("pages.portScan.timeout") }}</span>
        <el-input-number
          v-model="timeoutMs"
          :min="100"
          :max="5000"
          :step="100"
          class="num-input"
        />
        <span class="unit">ms</span>
        <span class="field-label">{{ t("pages.portScan.concurrency") }}</span>
        <el-input-number
          v-model="concurrency"
          :min="1"
          :max="512"
          :step="50"
          class="num-input"
        />
      </div>

      <div class="config-row presets-row">
        <span class="field-label">{{ t("pages.portScan.presets") }}</span>
        <el-button
          v-for="preset in RANGE_PRESETS"
          :key="preset.labelKey"
          size="small"
          :title="t(preset.hintKey)"
          @click="applyPreset(preset)"
        >
          {{ t(preset.labelKey) }}
        </el-button>
        <el-divider direction="vertical" />
        <el-checkbox v-model="readBanner">{{
          t("pages.portScan.readBanner")
        }}</el-checkbox>
      </div>

      <div class="config-row actions-row">
        <el-button
          type="primary"
          :loading="scanning"
          :disabled="!nativeBridgeAvailable"
          @click="runScan"
        >
          {{
            scanning
              ? t("pages.portScan.scanning")
              : t("pages.portScan.startScan")
          }}
        </el-button>
        <el-button v-if="scanning" type="danger" plain @click="stopScan">{{
          t("pages.portScan.stop")
        }}</el-button>
        <el-button :disabled="scanning" @click="clearResult">{{
          t("pages.portScan.clearResult")
        }}</el-button>
        <span v-if="!nativeBridgeAvailable" class="hint">{{
          t("pages.portScan.browserHint")
        }}</span>
      </div>
    </el-card>

    <el-alert
      v-if="errorText"
      type="error"
      :closable="false"
      show-icon
      :title="errorText"
    />

    <!-- 实时进度：扫的过程中一直在动，用户能看到"扫到哪个端口、发现了几个" -->
    <el-card v-if="scanning || progress" shadow="never" class="progress-card">
      <div class="progress-head">
        <span class="progress-title">
          {{
            scanning
              ? t("pages.portScan.progressRunning")
              : progress?.phase === "canceled"
                ? t("pages.portScan.progressStopped")
                : t("pages.portScan.progressDone")
          }}
        </span>
        <span class="progress-stat">
          <b class="mono">{{ (progress?.donePorts ?? 0).toLocaleString() }}</b>
          /
          {{
            t("pages.portScan.portCount", {
              count: (progress?.totalPorts ?? portCount).toLocaleString(),
            })
          }}
          <template v-if="progress?.currentPort">
            {{ t("pages.portScan.progressCurrentPrefix")
            }}<b class="mono">{{ progress.currentPort }}</b>
          </template>
          {{ t("pages.portScan.progressFoundPrefix")
          }}<b class="mono c-ok">{{ progress?.openCount ?? 0 }}</b
          >{{ t("pages.portScan.progressFoundSuffix") }}
          <template v-if="progress?.elapsedMs">
            {{
              t("pages.portScan.progressElapsed", {
                seconds: (progress.elapsedMs / 1000).toFixed(1),
              })
            }}
          </template>
        </span>
      </div>
      <el-progress
        :percentage="progress?.percent ?? 0"
        :stroke-width="8"
        :striped="scanning"
        :striped-flow="scanning"
        :show-text="false"
      />
    </el-card>

    <el-card
      v-if="progress && progress.phase !== 'none'"
      shadow="never"
      class="result-card"
    >
      <template #header>
        <div class="card-header">
          <span class="card-title">{{ t("pages.portScan.resultTitle") }}</span>
          <span class="card-actions">
            <el-tag
              v-if="progress.resolvedAddress"
              size="small"
              effect="plain"
              class="mono"
            >
              {{ progress.resolvedAddress }}
            </el-tag>
            <el-tag size="small" type="success" effect="plain">
              {{
                t("pages.portScan.openCount", {
                  count: progress.openCount ?? 0,
                })
              }}
            </el-tag>
            <el-tag
              v-if="!scanning && progress.totalPorts"
              size="small"
              effect="plain"
            >
              {{
                t("pages.portScan.closedCount", {
                  count: (progress.totalPorts ?? 0) - (progress.openCount ?? 0),
                })
              }}
            </el-tag>
            <el-tag v-if="progress.elapsedMs" size="small" effect="plain">{{
              formatMs(progress.elapsedMs)
            }}</el-tag>
            <el-button
              size="small"
              text
              :disabled="!visiblePorts.length"
              @click="copyText(portsText, t('pages.portScan.portListLabel'))"
            >
              {{ t("pages.portScan.copyList") }}
            </el-button>
          </span>
        </div>
      </template>

      <div class="result-toolbar">
        <el-checkbox v-model="onlyKnown">{{
          t("pages.portScan.onlyKnown")
        }}</el-checkbox>
        <span class="hint">
          {{
            t("pages.portScan.scannedSummary", {
              count: (progress.totalPorts ?? 0).toLocaleString(),
              start: progress.startPort,
              end: progress.endPort,
            })
          }}
        </span>
      </div>

      <el-empty
        v-if="!visiblePorts.length"
        :description="
          scanning
            ? t('pages.portScan.emptyScanning')
            : t('pages.portScan.emptyDone')
        "
        :image-size="72"
      />
      <div v-else class="ports yd-zebra">
        <div class="port-row port-row--head">
          <span>{{ t("pages.portScan.colPort") }}</span>
          <span>{{ t("pages.portScan.colService") }}</span>
          <span>{{ t("pages.portScan.colElapsed") }}</span>
          <span>{{ t("pages.portScan.colBanner") }}</span>
        </div>
        <div
          v-for="hit in visiblePorts"
          :key="hit.port"
          class="port-row"
          :title="t('pages.portScan.clickToCopy', { port: hit.port })"
          @click="
            copyText(
              String(hit.port),
              t('pages.portScan.portLabel', { port: hit.port }),
            )
          "
        >
          <span class="port-num mono">{{ hit.port }}</span>
          <el-tag size="small" :type="portTone(hit)" effect="plain">
            {{ portService(hit.port) || t("pages.portScan.unknownService") }}
          </el-tag>
          <span class="port-ms mono">{{ hit.elapsedMs }} ms</span>
          <span class="port-banner mono">{{ hit.banner || "—" }}</span>
        </div>
      </div>
    </el-card>

    <el-card shadow="never" class="tips-card">
      <template #header>
        <span class="card-title">{{ t("pages.portScan.tipsTitle") }}</span>
      </template>
      <ul class="tips">
        <li>{{ t("pages.portScan.tipTcpConnect") }}</li>
        <li>{{ t("pages.portScan.tipClosed") }}</li>
        <li>{{ t("pages.portScan.tipAuthorize") }}</li>
        <li>{{ t("pages.portScan.tipFullScan") }}</li>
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
.tips-card,
.progress-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
}

/* 扫描实时进度 */
.progress-card {
  :deep(.el-card__body) {
    gap: 8px;
    padding: 12px 16px;
  }
}

.progress-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.progress-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.progress-stat {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);

  b {
    font-weight: 600;
    color: var(--el-text-color-primary);
    font-variant-numeric: tabular-nums;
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  cursor: pointer;
}

.port-row--head {
  font-weight: 600;
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.tips {
  margin: 0;
  padding-left: 20px;
  font-size: var(--yd-font-xs);
  line-height: 1.8;
  color: var(--el-text-color-regular);
}

.mono {
  font-family: Consolas, monospace;
}
</style>

