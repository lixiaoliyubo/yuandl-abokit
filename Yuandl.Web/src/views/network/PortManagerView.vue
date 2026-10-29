<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage, ElMessageBox } from "element-plus";
import {
  CopyDocument,
  Delete,
  Position,
  RefreshRight,
  VideoPause,
} from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import { useRouter } from "vue-router";
import type { PortInfoDto } from "@/types/host";
import RowActionMenu from "@/components/RowActionMenu.vue";
defineOptions({ name: "debugging-port-manager" });

const router = useRouter();

/**
 * 端口管理
 * ----------------------------------------------------------------------------
 *
 * 布局：
 *   第 1 行 = 刷新按钮 + 「自动刷新」复选框（5 秒一跳）
 *   第 2 行 = 搜索框 + 服务类型下拉（宽 150）
 *   第 3 行 = 端口表格（端口/协议/服务类型/进程名称/进程 ID/工作目录/内存/操作）
 *   第 4 行 = 状态栏（左「状态: xxx」右「总计: N 个活动端口」）
 * 「操作」列是「管理」下拉菜单：停止 / 重启 / 查看位置 / 复制命令 / 释放端口；
 * 双击行打开详情对话框（12 个字段）。
 *
 * 几条必须记住的事实：
 *  1. `Protocol` 恒为 `TCP`（只枚举 TCP 监听器与连接，不采集 UDP）；
 *  2. 「总计」是**过滤后**的数量；
 *  3. 「自动刷新」是 5 秒定时器，页面卸载必须停掉；
 *  4. 改搜索词只做本地过滤，不重新枚举端口；
 *  5. `停止`/`重启`/`释放端口` 的结果由宿主按真实状态返回，本页按真实结果提示。
 */

const { t } = useI18n();

const nativeBridgeAvailable = isDomainAvailable("native");

/** 服务类型下拉项（含 `All`） */
const SERVICE_TYPES = [
  "All",
  "Node.js",
  "Python",
  ".NET",
  "Java",
  "Docker",
  "Nginx",
  "Apache",
  "IIS",
  "MySQL",
  "PostgreSQL",
  "Redis",
  "MongoDB",
  "SQL Server",
  "Browser",
  "IDE",
  "Application",
];

/** 下拉项的显示文案：只有「全部」是 UI 概念，其余是产品名（不翻译） */
function serviceTypeLabel(value: string): string {
  return value === "All" ? t("pages.portManager.serviceTypeAll") : value;
}

/** 自动刷新间隔 */
const AUTO_REFRESH_MS = 5000;

const state = reactive({
  /** 全部端口（未过滤） */
  ports: [] as PortInfoDto[],
  searchText: "",
  filterServiceType: "All",
  /** 状态栏状态（取值见 `STATUS_KINDS`） */
  statusKind: "ready" as "ready" | "refreshing" | "done" | "failed",
  /** 失败时的原始消息 */
  statusError: "",
  /** 刷新中（用于防重入并禁按钮） */
  isRefreshing: false,
  autoRefresh: false,
  /** 详情对话框 */
  detailVisible: false,
  detail: null as PortInfoDto | null,
  /**
   * 视图维度：按端口（默认，一行一个监听端口）/ 按进程（一个进程一行，聚合其全部端口）。
   * 排查「这个进程开了多少端口」用后者，看「某端口被谁占了」用前者。
   */
  viewMode: "port" as "port" | "process",
});

/**
 * 过滤后的列表。
 *
 * 匹配字段：端口号 / 进程名称 / 进程路径 / 服务类型 / 命令行。
 */
const filteredPorts = computed(() => {
  let list = state.ports;

  const keyword = state.searchText.trim().toLowerCase();
  if (keyword.length > 0) {
    list = list.filter(
      (item) =>
        String(item.port).includes(keyword) ||
        item.processName.toLowerCase().includes(keyword) ||
        item.processPath.toLowerCase().includes(keyword) ||
        item.serviceType.toLowerCase().includes(keyword) ||
        item.commandLine.toLowerCase().includes(keyword),
    );
  }

  if (state.filterServiceType !== "All") {
    list = list.filter((item) => item.serviceType === state.filterServiceType);
  }

  return list;
});

/**
 * 「按进程」视图的聚合行。
 */
interface ProcessGroup {
  /** 进程 ID（聚合键） */
  processId: number;
  processName: string;
  /** 该进程占用的端口（升序） */
  ports: number[];
  /** 涉及的服务类型（去重） */
  serviceTypes: string[];
  /** 字节 */
  memoryUsage: number;
  workingDirectory: string;
  processPath: string;
  commandLine: string;
  isSystemProcess: boolean;
  /** 代表行：停止 / 重启 / 释放端口 / 复制命令复用单端口那套实现 */
  sample: PortInfoDto;
}

/**
 * 按进程聚合。
 *
 * 🔴 只聚合**过滤后**的列表 —— 否则按服务类型筛了 Node.js，汇总行里还会
 *    混进同一个进程的数据库端口，看起来像筛选没生效。
 * 🔴 端口先升序：`1716, 5173, 8080` 比按枚举顺序读起来清楚。
 */
const processGroups = computed<ProcessGroup[]>(() => {
  const map = new Map<number, ProcessGroup>();
  for (const item of filteredPorts.value) {
    let group = map.get(item.processId);
    if (!group) {
      group = {
        processId: item.processId,
        processName: item.processName,
        ports: [],
        serviceTypes: [],
        memoryUsage: item.memoryUsage,
        workingDirectory: item.workingDirectory,
        processPath: item.processPath,
        commandLine: item.commandLine,
        isSystemProcess: item.isSystemProcess,
        sample: item,
      };
      map.set(item.processId, group);
    }
    if (!group.ports.includes(item.port)) {
      group.ports.push(item.port);
    }
    if (item.serviceType && !group.serviceTypes.includes(item.serviceType)) {
      group.serviceTypes.push(item.serviceType);
    }
  }

  return Array.from(map.values())
    .map((group) => ({ ...group, ports: [...group.ports].sort((a, b) => a - b) }))
    .sort(
      (a, b) =>
        b.ports.length - a.ports.length ||
        a.processName.localeCompare(b.processName),
    );
});

/** 聚合行里最多直接显示的端口数量（其余收进 +N 的提示里） */
const PORTS_INLINE = 6;

/** 跳到进程管理页并定位该 PID（进程页支持 `?pid=` 高亮 + 滚动） */
function openInProcessView(group: ProcessGroup): void {
  void router.push({
    path: "/management/process",
    query: { pid: String(group.processId) },
  });
}

/** 打开聚合行里某个端口的详情（复用单端口详情对话框） */
function openGroupDetail(group: ProcessGroup): void {
  openDetail(group.sample);
}

/** 状态栏右侧的「总计」（过滤后的条数） */
const totalPorts = computed(() => filteredPorts.value.length);

/** 状态栏的计数：按当前视图给不同量纲 */
const totalLabelCount = computed(() =>
  state.viewMode === "process" ? processGroups.value.length : totalPorts.value,
);

/** 状态栏文案（走词条，随语言切换） */
const statusMessage = computed(() => {
  switch (state.statusKind) {
    case "refreshing":
      return t("pages.portManager.statusRefreshing");
    case "done":
      return t("pages.portManager.statusDone", { count: totalPorts.value });
    case "failed":
      return t("pages.portManager.statusFailed", { msg: state.statusError });
    default:
      return t("pages.portManager.statusReady");
  }
});

/**
 * 内存格式化 —— 1024 进制、单位 B/KB/MB/GB、
 * 数字按 `0.##`（最多两位小数且不留尾零）。
 *
 * 宿主只回原始字节数，格式化按项目判据留在前端。
 */
function formatSize(bytes: number): string {
  const units = ["B", "KB", "MB", "GB"];
  let order = 0;
  let len = bytes;
  while (len >= 1024 && order < units.length - 1) {
    order++;
    len /= 1024;
  }
  return `${len.toFixed(2).replace(/\.?0+$/, "")} ${units[order]}`;
}

let timer: number | null = null;

/** 停止自动刷新。 */
function stopAutoRefresh(): void {
  if (timer !== null) {
    window.clearInterval(timer);
    timer = null;
  }
}

/** 自动刷新开关 */
function toggleAutoRefresh(value: boolean): void {
  state.autoRefresh = value;
  stopAutoRefresh();
  if (value) {
    timer = window.setInterval(() => {
      void refreshPorts();
    }, AUTO_REFRESH_MS);
  }
}

/** 刷新端口列表 */
async function refreshPorts(): Promise<void> {
  if (!nativeBridgeAvailable || state.isRefreshing) return;

  state.isRefreshing = true;
  state.statusKind = "refreshing";
  try {
    const result = await hostApi.portManager.listPorts();
    state.ports = result.ports ?? [];
    state.statusKind = "done";
  } catch (cause: unknown) {
    state.statusError = formatHostError(cause);
    state.statusKind = "failed";
  } finally {
    state.isRefreshing = false;
  }
}

onMounted(() => {
  void refreshPorts();
});

onBeforeUnmount(() => {
  stopAutoRefresh();
});

// ---------------------------------------------------------------------------
// 行操作
// ---------------------------------------------------------------------------

/** 查看详情（双击行） */
function openDetail(row: PortInfoDto): void {
  state.detail = row;
  state.detailVisible = true;
}

/**
 * 命令行为空时**静默返回**。
 */
async function copyCommandLine(row: PortInfoDto): Promise<void> {
  if (!row.commandLine) return;
  try {
    await navigator.clipboard.writeText(row.commandLine);
    ElMessage.success(t("pages.portManager.copiedCommand"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portManager.copyFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/**
 * 路径为空直接返回；目录不存在提示「进程文件不存在: {path}」；
 * 成功则**无提示**。
 */
async function revealInExplorer(row: PortInfoDto): Promise<void> {
  if (!row.processPath) return;
  try {
    await hostApi.portManager.revealInExplorer(row.processPath);
  } catch (cause: unknown) {
    // 宿主回 NotFound，文案在此复述
    ElMessage.warning(
      t("pages.portManager.fileNotFound", {
        path: row.processPath,
        cause: describeCause(cause),
      }),
    );
  }
}

/** 停止进程（含确认框文案） */
async function stopProcess(row: PortInfoDto): Promise<void> {
  const confirmed = await confirm(
    t("pages.portManager.confirmTitle"),
    t("pages.portManager.confirmStop", {
      port: row.port,
      name: row.processName,
      pid: row.processId,
    }),
    t("pages.portManager.confirmStopOk"),
  );
  if (!confirmed) return;

  try {
    const result = await hostApi.portManager.stopProcess(row.processId);
    if (result.stopped) {
      ElMessage.success(
        t("pages.portManager.stopped", { name: row.processName }),
      );
      await refreshPorts();
    } else {
      ElMessage.error(t("pages.portManager.stopFailed"));
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portManager.stopFailedMsg", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 重启进程（含确认框文案） */
async function restartProcess(row: PortInfoDto): Promise<void> {
  const confirmed = await confirm(
    t("pages.portManager.confirmTitle"),
    t("pages.portManager.confirmRestart", {
      name: row.processName,
      pid: row.processId,
    }),
    t("pages.portManager.confirmKillOk"),
  );
  if (!confirmed) return;

  try {
    const result = await hostApi.portManager.restartProcess(
      row.processId,
      row.commandLine,
      row.workingDirectory,
    );
    if (result.restarted) {
      ElMessage.success(
        t("pages.portManager.restarted", { name: row.processName }),
      );
      await refreshPorts();
    } else {
      ElMessage.error(t("pages.portManager.restartFailed"));
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portManager.restartFailedMsg", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 释放端口（含确认框文案） */
async function killPort(row: PortInfoDto): Promise<void> {
  const confirmed = await confirm(
    t("pages.portManager.confirmTitle"),
    t("pages.portManager.confirmKill", { port: row.port }),
    t("pages.portManager.confirmKillOk"),
  );
  if (!confirmed) return;

  try {
    const result = await hostApi.portManager.killPort(row.port);
    if (result.killed) {
      ElMessage.success(t("pages.portManager.killed", { port: row.port }));
      await refreshPorts();
    } else {
      ElMessage.error(t("pages.portManager.killFailed"));
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portManager.killFailedMsg", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 「管理」下拉的菜单点击分发 */
async function onMenu(command: string, row: PortInfoDto): Promise<void> {
  switch (command) {
    case "stop":
      await stopProcess(row);
      break;
    case "restart":
      await restartProcess(row);
      break;
    case "reveal":
      await revealInExplorer(row);
      break;
    case "copy":
      await copyCommandLine(row);
      break;
    case "kill":
      await killPort(row);
      break;
    default:
      break;
  }
}

/**
 * 「按进程」视图的行菜单分发：
 * `locate` 跳进程页，其余动作转给单端口那套实现（传聚合行的代表端口）。
 */
async function onGroupMenu(
  command: string,
  group: ProcessGroup,
): Promise<void> {
  if (command === "locate") {
    openInProcessView(group);
    return;
  }
  await onMenu(command, group.sample);
}

/** 确认框 */
async function confirm(
  title: string,
  message: string,
  confirmText: string,
): Promise<boolean> {
  try {
    await ElMessageBox.confirm(message, title, {
      confirmButtonText: confirmText,
      cancelButtonText: t("pages.portManager.cancel"),
      type: "warning",
    });
    return true;
  } catch {
    return false;
  }
}

/** 把宿主抛出的原始消息拼到提示尾部（失败原因对排障有用） */
function describeCause(cause: unknown): string {
  const text = formatHostError(cause);
  return text ? `（${text}）` : "";
}
</script>

<template>
  <div class="port-manager-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      :title="t('pages.portManager.bridgeWarning')"
    />

    <!-- 第 1 行：工具栏 -->
    <div class="toolbar">
      <el-button
        type="primary"
        :loading="state.isRefreshing"
        @click="refreshPorts"
        >{{ t("pages.portManager.refresh") }}</el-button
      >
      <el-checkbox
        :model-value="state.autoRefresh"
        @update:model-value="
          (value: string | number | boolean) =>
            toggleAutoRefresh(Boolean(value))
        "
      >
        {{ t("pages.portManager.autoRefresh") }}
      </el-checkbox>

      <el-radio-group v-model="state.viewMode" size="small" class="view-switch">
        <el-radio-button value="port">{{
          t("pages.portManager.viewPort")
        }}</el-radio-button>
        <el-radio-button value="process">{{
          t("pages.portManager.viewProcess")
        }}</el-radio-button>
      </el-radio-group>
    </div>

    <!-- 第 2 行：搜索 + 服务类型筛选 -->
    <div class="filters">
      <el-input
        v-model="state.searchText"
        class="search-input"
        clearable
        :placeholder="t('pages.portManager.searchPlaceholder')"
      >
        <template #prefix>
          <el-icon><Search /></el-icon>
        </template>
      </el-input>
      <el-select
        v-model="state.filterServiceType"
        class="type-select"
        style="width: 150px"
      >
        <el-option
          v-for="item in SERVICE_TYPES"
          :key="item"
          :label="serviceTypeLabel(item)"
          :value="item"
        />
      </el-select>
    </div>

    <!-- 第 3 行：端口表格（按端口维度） -->
    <el-table
      v-if="state.viewMode === 'port'"
      class="port-table"
      :data="filteredPorts"
      size="small"
      border
      height="100%"
      @row-dblclick="openDetail"
    >
      <el-table-column
        :label="t('pages.portManager.colPort')"
        prop="port"
        width="80"
      />
      <el-table-column
        :label="t('pages.portManager.colProtocol')"
        prop="protocol"
        width="70"
      />
      <el-table-column
        :label="t('pages.portManager.colServiceType')"
        prop="serviceType"
        width="120"
        show-overflow-tooltip
      />
      <el-table-column
        :label="t('pages.portManager.colProcessName')"
        prop="processName"
        width="120"
        show-overflow-tooltip
      />
      <el-table-column
        :label="t('pages.portManager.colProcessId')"
        prop="processId"
        width="80"
      />
      <el-table-column
        :label="t('pages.portManager.colWorkingDir')"
        prop="workingDirectory"
        min-width="180"
        show-overflow-tooltip
      />
      <el-table-column :label="t('pages.portManager.colMemory')" width="100">
        <template #default="{ row }">{{
          formatSize(row.memoryUsage)
        }}</template>
      </el-table-column>
      <el-table-column
        :label="t('pages.portManager.colActions')"
        width="110"
        fixed="right"
      >
        <template #default="{ row }">
          <RowActionMenu
            :label="t('pages.portManager.colActions')"
            :items="[
              {
                command: 'stop',
                label: t('pages.portManager.menuStop'),
                icon: VideoPause,
              },
              {
                command: 'restart',
                label: t('pages.portManager.menuRestart'),
                icon: RefreshRight,
              },
              {
                command: 'reveal',
                label: t('pages.portManager.menuReveal'),
                icon: Position,
              },
              {
                command: 'copy',
                label: t('pages.portManager.menuCopy'),
                icon: CopyDocument,
              },
              {
                command: 'kill',
                label: t('pages.portManager.menuKill'),
                icon: Delete,
                danger: true,
                divided: true,
              },
            ]"
            @command="(c: string) => onMenu(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <!-- 第 3 行：端口表格（按进程维度，一个 PID 一行） -->
    <el-table
      v-else
      class="port-table"
      :data="processGroups"
      size="small"
      border
      height="100%"
      @row-dblclick="openGroupDetail"
    >
      <!-- 进程名点一下跳到进程管理页定位该 PID（那边会高亮并滚动到行） -->
      <el-table-column
        :label="t('pages.portManager.colProcessName')"
        prop="processName"
        min-width="150"
        show-overflow-tooltip
      >
        <template #default="{ row }">
          <span class="proc-link" @click="openInProcessView(row)">{{
            row.processName
          }}</span>
        </template>
      </el-table-column>
      <el-table-column
        :label="t('pages.portManager.colProcessId')"
        prop="processId"
        width="90"
      />
      <el-table-column
        :label="t('pages.portManager.colPorts')"
        min-width="230"
      >
        <template #default="{ row }">
          <div class="port-tags">
            <el-tag
              v-for="p in row.ports.slice(0, PORTS_INLINE)"
              :key="p"
              size="small"
              effect="plain"
              class="port-tag"
              >{{ p }}</el-tag
            >
            <el-tooltip
              v-if="row.ports.length > PORTS_INLINE"
              :content="row.ports.join(', ')"
              placement="top"
            >
              <el-tag size="small" type="info" effect="plain"
                >+{{ row.ports.length - PORTS_INLINE }}</el-tag
              >
            </el-tooltip>
          </div>
        </template>
      </el-table-column>
      <el-table-column
        :label="t('pages.portManager.colPortCount')"
        width="100"
        sortable
        :sort-method="
          (a: ProcessGroup, b: ProcessGroup) => a.ports.length - b.ports.length
        "
      >
        <template #default="{ row }">{{ row.ports.length }}</template>
      </el-table-column>
      <el-table-column
        :label="t('pages.portManager.colServiceType')"
        min-width="120"
        show-overflow-tooltip
      >
        <template #default="{ row }">{{
          row.serviceTypes.join(" / ") || "—"
        }}</template>
      </el-table-column>
      <el-table-column :label="t('pages.portManager.colMemory')" width="100">
        <template #default="{ row }">{{
          formatSize(row.memoryUsage)
        }}</template>
      </el-table-column>
      <el-table-column
        :label="t('pages.portManager.colWorkingDir')"
        prop="workingDirectory"
        min-width="180"
        show-overflow-tooltip
      />
      <el-table-column
        :label="t('pages.portManager.colActions')"
        width="110"
        fixed="right"
      >
        <template #default="{ row }">
          <RowActionMenu
            :label="t('pages.portManager.colActions')"
            :items="[
              {
                command: 'locate',
                label: t('pages.portManager.menuLocate'),
                icon: Position,
              },
              {
                command: 'stop',
                label: t('pages.portManager.menuStop'),
                icon: VideoPause,
              },
              {
                command: 'restart',
                label: t('pages.portManager.menuRestart'),
                icon: RefreshRight,
              },
              {
                command: 'reveal',
                label: t('pages.portManager.menuReveal'),
                icon: Position,
              },
              {
                command: 'copy',
                label: t('pages.portManager.menuCopy'),
                icon: CopyDocument,
              },
              {
                command: 'kill',
                label: t('pages.portManager.menuKill'),
                icon: Delete,
                danger: true,
                divided: true,
              },
            ]"
            @command="(c: string) => onGroupMenu(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <!-- 第 4 行：状态栏 -->
    <div class="status-bar">
      <span class="status-message"
        >{{ t("pages.portManager.statusLabel") }}
        <b>{{ statusMessage }}</b></span
      >
      <span class="status-total">{{
        state.viewMode === "process"
          ? t("pages.portManager.totalProcessLabel", { count: totalLabelCount })
          : t("pages.portManager.totalLabel", { count: totalLabelCount })
      }}</span>
    </div>

    <!-- 双击行：详情 -->
    <el-dialog
      v-model="state.detailVisible"
      :title="t('pages.portManager.detailTitle')"
      width="560px"
    >
      <el-descriptions v-if="state.detail" :column="1" border size="small">
        <el-descriptions-item :label="t('pages.portManager.detailPort')">{{
          state.detail.port
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.portManager.detailProtocol')">{{
          state.detail.protocol
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.portManager.detailProcessId')">{{
          state.detail.processId
        }}</el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.portManager.detailProcessName')"
          >{{ state.detail.processName }}</el-descriptions-item
        >
        <el-descriptions-item :label="t('pages.portManager.detailProcessPath')">
          <span class="wrap-text">{{ state.detail.processPath }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portManager.detailWorkingDir')">
          <span class="wrap-text">{{ state.detail.workingDirectory }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portManager.detailCommandLine')">
          <span class="wrap-text">{{ state.detail.commandLine }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.portManager.detailStartTime')">{{
          state.detail.startTime
        }}</el-descriptions-item>
        <el-descriptions-item :label="t('pages.portManager.detailMemory')">
          {{ formatSize(state.detail.memoryUsage) }}
        </el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.portManager.detailServiceType')"
          >{{ state.detail.serviceType }}</el-descriptions-item
        >
        <el-descriptions-item :label="t('pages.portManager.detailIsSystem')">
          {{
            state.detail.isSystemProcess
              ? t("pages.portManager.yes")
              : t("pages.portManager.no")
          }}
        </el-descriptions-item>
        <el-descriptions-item
          :label="t('pages.portManager.detailDescription')"
          >{{ state.detail.description }}</el-descriptions-item
        >
      </el-descriptions>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.port-manager-page {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.bridge-warning {
  flex: none;
}

.toolbar {
  display: flex;
  flex: none;
  align-items: center;
  gap: 12px;
}

.filters {
  display: flex;
  flex: none;
  gap: 10px;
}

.search-input {
  flex: 1;
}

.view-switch {
  margin-left: auto;
}

/* 进程名做成链接样式：点击跳进程页定位，比再塞一个按钮省空间 */
.proc-link {
  color: var(--el-color-primary);
  cursor: pointer;

  &:hover {
    text-decoration: underline;
  }
}

/* 端口标签：等宽数字 + 小间距，扫一眼能看出这个进程开了几个端口 */
.port-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;

  .port-tag {
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
  }
}

.port-table {
  flex: 1;
  min-height: 0;
}

.status-bar {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: space-between;
  padding: 5px 10px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-light);
  font-size: var(--yd-font-xs);
}

.status-bar b {
  font-weight: 600;
}

.wrap-text {
  word-break: break-all;
  white-space: pre-wrap;
}
</style>

