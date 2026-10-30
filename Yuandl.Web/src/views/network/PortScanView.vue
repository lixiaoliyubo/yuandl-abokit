<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import { useI18n } from "vue-i18n";
import { hostApi, isDomainAvailable } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { PortScanHitDto, PortScanProgress } from "@/types/host";
import { CopyDocument, Delete, Expand, Position, VideoPause } from '@element-plus/icons-vue';
import { copyText } from '@/api/web'
import { usePageTask } from '@/composables/usePageTask'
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
async function copyWithToast(text: string, label?: string): Promise<void> {
  if (!text) {
    return;
  }
  try {
    await copyText(text)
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

/**
 * 停止扫描。
 * @param silent 关闭标签页时的静默停止（不再弹「已停止扫描」）
 */
async function stopScan(silent = false): Promise<void> {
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
  if (!silent) ElMessage.info(t("pages.portScan.scanStopped"));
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

/**
 * 扫描在跑 → 登记为页面任务：关闭标签页前会确认并立即停掉宿主侧 socket。
 */
usePageTask({
  id: "port-scan",
  label: "pages.portScan.taskScanning",
  active: computed(() => scanning.value),
  stop: () => stopScan(true),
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

/* -------------------------------------------------------------------------- */
/* 进程信息与操作（仅本机目标有进程画像；复用端口管理页的桥接能力）             */
/* -------------------------------------------------------------------------- */

/** 目标是否本机 —— 只有本机目标的命中才带进程画像 */
const isLocalTarget = computed(() => progress.value?.isLocalTarget === true);

/** 双击行打开的详情抽屉 */
const detailVisible = ref(false);

/** 扫描配置展开/收起：收起时只露目标地址与开始扫描（UX 反馈 #4）。 */
const configExpanded = ref(false);
const detailHit = ref<PortScanHitDto | null>(null);

/** 打开详情抽屉（双击行或点「详情」）。 */
function openDetail(hit: PortScanHitDto): void {
  detailHit.value = hit;
  detailVisible.value = true;
}

/**
 * 结束占用进程（复用端口管理页的 `portManager.stopProcess`）。
 *
 * 🔴 二次确认必须说清后果：终止的是谁、可能影响什么。
 * 系统关键进程（System/svchost 等）一律禁用 —— Kill 必失败甚至致系统不稳。
 */
async function killProcess(hit: PortScanHitDto): Promise<void> {
  const pid = hit.processId ?? 0;
  if (pid <= 0) {
    return;
  }
  try {
    await ElMessageBox.confirm(
      t("pages.portScan.killConfirmText", {
        pid,
        name: hit.processName || `PID ${pid}`,
        port: hit.port,
      }),
      t("pages.portScan.killConfirmTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.portScan.killConfirmYes"),
        cancelButtonText: t("pages.portScan.killConfirmNo"),
        confirmButtonClass: "el-button--danger",
      },
    );
  } catch {
    return; // 用户取消
  }
  try {
    const result = await hostApi.portManager.stopProcess(pid);
    if (result.stopped) {
      ElMessage.success(
        t("pages.portScan.killDone", { name: hit.processName || `PID ${pid}` }),
      );
      // 进程已退出：把该行从当前快照里移除（下次轮询/扫描会以宿主数据为准）
      if (progress.value?.openPorts) {
        progress.value.openPorts = progress.value.openPorts.filter(
          (item) => item.port !== hit.port,
        );
      }
    } else {
      ElMessage.warning(t("pages.portScan.killFailedDefault"));
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portScan.killFailed", { msg: toMessage(cause) }),
    );
  }
}

/** 结束进程按钮是否禁用（系统进程 / 拿不到 PID / 非本机目标）。 */
function killDisabled(hit: PortScanHitDto): boolean {
  return !isLocalTarget.value || !(hit.processId && hit.processId > 0) || hit.isSystemProcess === true;
}

/** 结束进程按钮禁用原因（tooltip 文案）。 */
function killDisabledReason(hit: PortScanHitDto): string {
  if (!isLocalTarget.value) {
    return t("pages.portScan.killDisabledRemote");
  }
  if (!(hit.processId && hit.processId > 0)) {
    return t("pages.portScan.killDisabledNoProcess");
  }
  if (hit.isSystemProcess) {
    return t("pages.portScan.killDisabledSystem");
  }
  return "";
}

/** 打开可执行文件所在目录（复用端口管理页的定位能力）。 */
async function openLocation(hit: PortScanHitDto): Promise<void> {
  if (!hit.processPath) {
    return;
  }
  try {
    await hostApi.portManager.revealInExplorer(hit.processPath);
  } catch (cause: unknown) {
    ElMessage.error(t("pages.portScan.openLocationFailed", { msg: toMessage(cause) }));
  }
}

/** 工作集内存转人类可读单位。 */
function formatMemory(bytes: number | undefined): string {
  if (!bytes) {
    return "—";
  }
  const units = ["B", "KB", "MB", "GB"];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }
  return `${value.toFixed(value >= 100 || index === 0 ? 0 : 1)} ${units[index]}`;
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
            <el-button link type="primary" size="small" :icon="Expand" @click="configExpanded = !configExpanded">
              {{ configExpanded ? t("pages.portScan.configCollapse") : t("pages.portScan.configExpand") }}
            </el-button>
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

      <!-- 详细参数：默认收起，点「展开配置」出现 -->
      <template v-if="configExpanded">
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
      </template>

      <div class="config-row actions-row">
        <!-- 🔴 开始/停止二选一：同一按钮二态 —— 空闲主色「开始扫描」，扫描中红色「停止」 -->
        <el-button
          :type="scanning ? 'danger' : 'primary'"
          :disabled="!nativeBridgeAvailable"
          :icon="VideoPause"
          @click="scanning ? stopScan() : runScan()"
        >
          {{
            scanning
              ? t("pages.portScan.stop")
              : t("pages.portScan.startScan")
          }}
        </el-button>
        <el-button :disabled="scanning" :icon="Delete" @click="clearResult">{{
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
              :icon="CopyDocument"
              @click="copyWithToast(portsText, t('pages.portScan.portListLabel'))"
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
        <div
          class="port-row port-row--head"
          :class="{ 'port-row--local': isLocalTarget }"
        >
          <span>{{ t("pages.portScan.colPort") }}</span>
          <span>{{ t("pages.portScan.colService") }}</span>
          <span>{{ t("pages.portScan.colState") }}</span>
          <span v-if="isLocalTarget">{{
            t("pages.portScan.colProcess")
          }}</span>
          <span>{{ t("pages.portScan.colElapsed") }}</span>
          <span>{{ t("pages.portScan.colBanner") }}</span>
          <span class="col-actions">{{
            t("pages.portScan.colActions")
          }}</span>
        </div>
        <div
          v-for="hit in visiblePorts"
          :key="hit.port"
          class="port-row"
          :class="{ 'port-row--local': isLocalTarget }"
          :title="t('pages.portScan.rowHint', { port: hit.port })"
          @click="
            copyWithToast(
              String(hit.port),
              t('pages.portScan.portLabel', { port: hit.port }),
            )
          "
          @dblclick="openDetail(hit)"
        >
          <span class="port-num mono">
            {{ hit.port }}
            <el-tag size="small" effect="plain" class="proto-tag">{{
              hit.protocol || "TCP"
            }}</el-tag>
          </span>
          <el-tag size="small" :type="portTone(hit)" effect="plain">
            {{ portService(hit.port) || t("pages.portScan.unknownService") }}
          </el-tag>
          <el-tag
            size="small"
            :type="hit.state === 'LISTEN' ? 'success' : 'info'"
            effect="plain"
          >
            {{ hit.state || "LISTEN" }}
          </el-tag>
          <span v-if="isLocalTarget" class="port-process">
            <template v-if="hit.processName">
              {{ hit.processName
              }}<span v-if="hit.processId" class="mono process-pid">
                ({{ hit.processId }})</span
              >
            </template>
            <template v-else>
              <span class="need-admin">{{
                t("pages.portScan.processNeedAdmin")
              }}</span>
            </template>
          </span>
          <span class="port-ms mono">{{ hit.elapsedMs }} ms</span>
          <span class="port-banner mono">{{ hit.banner || "—" }}</span>
          <span class="col-actions port-actions">
            <el-tooltip
              :disabled="!killDisabled(hit)"
              :content="killDisabledReason(hit)"
              placement="top"
            >
              <span>
                <el-button
                  size="small"
                  type="danger"
                  link
                  :disabled="killDisabled(hit)"
                  @click.stop="killProcess(hit)"
                >
                  {{ t("pages.portScan.killProcess") }}
                </el-button>
              </span>
            </el-tooltip>
            <el-button
              size="small"
              link
              @click.stop="openDetail(hit)"
            >
              {{ t("pages.portScan.detail") }}
            </el-button>
          </span>
        </div>
      </div>
    </el-card>

    <!-- 双击行 / 点「详情」：进程画像抽屉（结构复用端口管理页详情） -->
    <el-dialog
      v-model="detailVisible"
      :title="t('pages.portScan.detailTitle', { port: detailHit?.port ?? '' })"
      width="560px"
    >
      <el-descriptions v-if="detailHit" :column="1" border size="small" class="detail-desc">
        <el-descriptions-item :label="t('pages.portScan.colPort')">
          {{ detailHit.port }} / {{ detailHit.protocol || "TCP" }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.colState')">
          {{ detailHit.state || "LISTEN" }}
        </el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.portScan.detailProcessId')"
        >
          {{ detailHit.processId || "—" }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailProcessName')">
          {{ detailHit.processName || "—" }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailServiceType')">
          {{ detailHit.serviceType || "—" }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailProcessPath')">
          <span class="wrap-text">{{ detailHit.processPath || "—" }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailWorkingDir')">
          <span class="wrap-text">{{ detailHit.workingDirectory || "—" }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailCommandLine')">
          <span class="wrap-text">{{ detailHit.commandLine || "—" }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailStartTime')">
          {{ detailHit.startTime || "—" }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.detailMemory')">
          {{ formatMemory(detailHit.memoryUsage) }}
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portScan.colBanner')">
          <span class="wrap-text mono">{{ detailHit.banner || "—" }}</span>
        </el-descriptions-item>
      </el-descriptions>
      <template #footer>
        <el-button
          :disabled="!detailHit?.processPath"
          :icon="Position"
          @click="detailHit && openLocation(detailHit)"
        >
          {{ t("pages.portScan.openLocation") }}
        </el-button>
        <el-tooltip
          :disabled="!detailHit || !killDisabled(detailHit)"
          :content="detailHit ? killDisabledReason(detailHit) : ''"
          placement="top"
        >
          <span>
            <el-button
              type="danger"
              :disabled="!detailHit || killDisabled(detailHit)"
              @click="detailHit && killProcess(detailHit)"
            >
              {{ t("pages.portScan.killProcess") }}
            </el-button>
          </span>
        </el-tooltip>
      </template>
    </el-dialog>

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
  /* 🔴 结果列表限高自适应：全端口 65535 个命中时不能把页面无限撑大 */
  max-height: 46vh;
  overflow-y: auto;
}

.port-row {
  display: grid;
  /* 非本机目标：无进程列（6 列），见 .port-row--local */
  grid-template-columns:
    110px 110px 76px 72px minmax(0, 1fr)
    132px;
  gap: 12px;
  align-items: center;
  padding: 6px 12px;
  font-size: var(--yd-font-xs);
  cursor: pointer;
}

/* 本机目标：多一列「占用进程」（7 列） */
.port-row--local {
  grid-template-columns:
    110px 110px 76px minmax(120px, 0.9fr) 72px minmax(0, 1fr)
    132px;
}

.col-actions {
  text-align: right;
  white-space: nowrap;
}

.port-actions {
  display: inline-flex;
  align-items: center;
  gap: 2px;
  justify-content: flex-end;
}

.proto-tag {
  margin-left: 4px;
}

.port-process {
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.process-pid {
  color: var(--el-text-color-secondary);
}

.need-admin {
  color: var(--el-text-color-secondary);
  font-style: italic;
}

.wrap-text {
  word-break: break-all;
  white-space: normal;
  line-height: 1.5;
}

.port-row--head {
  font-weight: 600;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  background-color: var(--el-fill-color-light);
  cursor: default;
  /* 列表限高滚动时表头吸顶 */
  position: sticky;
  top: 0;
  z-index: 1;
}

/* 详情弹窗：左侧 label 固定宽，右侧内容再长也不把 label 挤变形 */
.detail-desc {
  :deep(.el-descriptions__label) {
    width: 110px;
    min-width: 110px;
  }

  :deep(.el-descriptions__content) {
    word-break: break-all;
  }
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

