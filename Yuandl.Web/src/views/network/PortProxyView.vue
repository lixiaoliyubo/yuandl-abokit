<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import { useI18n } from "vue-i18n";
import { Delete, DocumentChecked, Edit, Plus, Refresh, VideoPause, VideoPlay } from "@element-plus/icons-vue";
import { HostCallError, hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge";
import { HostMessageNames, type PortProxyLogPayload } from "@/api/messages";
import type { PortProxyRuleDto, PortProxyValidateCode } from "@/types/host";
import RowActionMenu from "@/components/RowActionMenu.vue";
import { usePageLoading } from '@/composables/usePageLoading'
import { usePageTask } from '@/composables/usePageTask'
defineOptions({ name: "debugging-port-proxy" });

/**
 * 端口转发
 * ----------------------------------------------------------------------------
 *
 * 布局：
 *   第 1 行 = 添加 / 刷新
 *   第 2 行 = 规则表格（本地端口/远程主机/远程端口/备注/状态/操作）
 *   第 3 行 = 「连接日志」（清除按钮 + 可编辑的多行文本框，高 150）
 * 「操作」列 = 启停按钮（启动/停止/已禁用）+ 编辑 + 删除；新增与编辑共用同一个对话框。
 *
 * 几条必须记住的事实：
 *  1. 规则落宿主侧 SQLite（`mydatabase.db` 的 `PortProxy` 表），本页只持镜像；
 *  2. **离开页面不会停转发**，故卸载时只回收规则库句柄；
 *  3. 日志行由本页拼时间戳：`[HH:mm:ss.fff] [id] {正文}`（正文由宿主经
 *     `portproxy.log` 回推）；
 *  4. 日志框可编辑，但每次追加都用内部缓冲覆写
 *     显示文本 —— 用户手改的内容会被下一行日志冲掉，本页保持同样行为；
 *  5. 对 `IsEnabled=false` 的规则**直接 return**（按钮在 UI 上也是禁用的）。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t, te } = useI18n();

/** 对话框模式 */
type DialogMode = "add" | "edit";

const state = reactive({
  rules: [] as PortProxyRuleDto[],
  dialogVisible: false,
  dialogMode: "add" as DialogMode,
  /** 对话框里的表单 */
  form: {
    id: 0,
    localPort: "",
    remoteHost: "",
    remotePort: "",
    remark: "",
    isEnabled: true,
  },
  /** 日志框内容（可编辑） */
  logContent: "",
  /** 正在启停的规则 ID（防重复点击） */
  togglingId: null as number | null,
});

/**
 * 日志的内部缓冲。
 *
 * 每次追加都用缓冲覆写显示文本，因此用户的手工编辑会被下一行日志冲掉。
 */
let logBuffer = "";

/** 日志框 DOM 引用（`el-input` 的 textarea 需要经组件的 `textarea` 拿） */
const logBox = ref<{ textarea?: HTMLTextAreaElement } | null>(null);

/** 消息订阅的解绑函数（不解绑会导致重进页面时同一条消息被投递多次） */
let unsubscribeLog: (() => void) | null = null;

/** 追加日志：`[HH:mm:ss.fff] [{id}] {message}` + 换行 */
function appendLog(id: number, message: string): void {
  logBuffer += `[${timestamp()}] [${id}] ${message}\n`;
  state.logContent = logBuffer;
  void nextTick(() => {
    // 追加后滚动到底部
    const box = logBox.value?.textarea;
    if (box) box.scrollTop = box.scrollHeight;
  });
}

/** `HH:mm:ss.fff` */
function timestamp(): string {
  const now = new Date();
  const pad = (value: number, width = 2): string =>
    String(value).padStart(width, "0");
  return (
    `${pad(now.getHours())}:${pad(now.getMinutes())}:${pad(now.getSeconds())}` +
    `.${pad(now.getMilliseconds(), 3)}`
  );
}

/** 取全部规则（运行态由宿主给出） */
async function reload(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    const result = await hostApi.portProxy.list();
    state.rules = result.rules ?? [];
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portProxy.loadFailed", { msg: formatHostError(cause) }),
    );
  }
}

/** 清空日志 */
function clearLogs(): void {
  logBuffer = "";
  state.logContent = "";
}

/**
 * 把宿主日志渲染成当前语言。
 *
 * 🔴 有限模板走 `messageKey + messageParams`（宿主只回键与参数）；
 *    参数值若本身是词条键（传输方向等受控标识），一并翻译；
 *    没有词条时原样显示 `message`（异常原文属数据，不翻译）。
 */
function formatLog(payload: PortProxyLogPayload): string {
  const rawKey = payload.messageKey ?? "";
  const key = !rawKey
    ? ""
    : rawKey.startsWith("pages.")
      ? rawKey
      : `pages.portProxy.log.${rawKey}`;
  if (!key || !te(key)) {
    return payload.message;
  }

  const params: Record<string, unknown> = {};
  for (const [name, value] of Object.entries(payload.messageParams ?? {})) {
    params[name] =
      typeof value === "string" && value.startsWith("pages.") && te(value)
        ? t(value)
        : value;
  }
  return t(key, params);
}

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    unsubscribeLog = onHostEvent<PortProxyLogPayload>(
      HostMessageNames.PortProxyLog,
      (payload) => {
        if (payload) {
          appendLog(payload.id, formatLog(payload));
        }
      },
    );
    await reload();
  } finally {
    markLoaded()
  }
});

/**
 * 停止所有正在运行的转发规则（关闭标签页前调用）。
 *
 * 🔴 逐条停、单条失败继续：一条规则的目标主机不可达不应该让其余规则继续占着本地端口。
 */
async function stopAllRunning(): Promise<void> {
  for (const row of state.rules.filter((item) => item.running)) {
    try {
      await hostApi.portProxy.stop(row.id);
      row.running = false;
    } catch {
      /* 单条停止失败：宿主侧会随进程退出回收，这里不阻断其余 */
    }
  }
}

/**
 * 有规则在转发 → 登记为页面任务：关闭标签页前确认，并立即释放本地监听端口。
 */
usePageTask({
  id: "port-proxy",
  label: "pages.portProxy.taskRunning",
  active: computed(() => state.rules.some((row) => row.running)),
  stop: stopAllRunning,
});

onBeforeUnmount(() => {
  unsubscribeLog?.();
  unsubscribeLog = null;
  // 只回收规则库句柄；**不停转发**
  if (nativeBridgeAvailable) void hostApi.portProxy.reset();
});

// ---------------------------------------------------------------------------
// 状态与按钮文案
// ---------------------------------------------------------------------------

/** 状态列文案：已禁用 / 运行中 / 已停止 */
function statusText(row: PortProxyRuleDto): string {
  if (!row.isEnabled) return t("pages.portProxy.statusDisabled");
  return row.running
    ? t("pages.portProxy.statusRunning")
    : t("pages.portProxy.statusStopped");
}

/** 状态列颜色 */
function statusClass(row: PortProxyRuleDto): string {
  if (!row.isEnabled) return "status-disabled";
  return row.running ? "status-running" : "status-stopped";
}

/** 启停按钮文案 */
function toggleText(row: PortProxyRuleDto): string {
  if (!row.isEnabled) return t("pages.portProxy.statusDisabled");
  return row.running ? t("pages.portProxy.stop") : t("pages.portProxy.start");
}

// ---------------------------------------------------------------------------
// 增删改
// ---------------------------------------------------------------------------

/** 添加：重置表单再弹框 */
function openAdd(): void {
  state.dialogMode = "add";
  state.form = {
    id: 0,
    localPort: "",
    remoteHost: "",
    remotePort: "",
    remark: "",
    isEnabled: true,
  };
  state.dialogVisible = true;
}

/** 编辑 */
function openEdit(row: PortProxyRuleDto): void {
  state.dialogMode = "edit";
  state.form = {
    id: row.id,
    localPort: row.localPort,
    remoteHost: row.remoteHost,
    remotePort: row.remotePort,
    remark: row.remark ?? "",
    isEnabled: row.isEnabled,
  };
  state.dialogVisible = true;
}

/**
 * 保存对话框。
 *
 * 校验由宿主做，失败回错误码；话术在此复述。
 * 校验失败时**保持对话框打开**，
 * 便于就地修改。
 */
async function submitDialog(): Promise<void> {
  const { form } = state;
  try {
    if (state.dialogMode === "add") {
      await hostApi.portProxy.add(
        form.localPort,
        form.remoteHost,
        form.remotePort,
        form.remark,
        form.isEnabled,
      );
      ElMessage.success(t("pages.portProxy.addSuccess"));
    } else {
      await hostApi.portProxy.save(
        form.id,
        form.localPort,
        form.remoteHost,
        form.remotePort,
        form.remark,
        form.isEnabled,
      );
      ElMessage.success(t("pages.portProxy.editSuccess"));
    }

    state.dialogVisible = false;
    await reload();
  } catch (cause: unknown) {
    ElMessage.warning(validateMessage(cause, form.localPort));
  }
}

/** 校验失败的四种提示 + 兜底 */
function validateMessage(cause: unknown, localPort: string): string {
  if (cause instanceof HostCallError) {
    switch (cause.code as PortProxyValidateCode) {
      case "InvalidLocalPort":
        return t("pages.portProxy.invalidLocalPort");
      case "InvalidRemotePort":
        return t("pages.portProxy.invalidRemotePort");
      case "EmptyRemoteHost":
        return t("pages.portProxy.emptyRemoteHost");
      case "DuplicateLocalPort":
        return t("pages.portProxy.duplicateLocalPort", { port: localPort });
      case "LocalPortInUse":
        return t("pages.portProxy.localPortInUse", { port: localPort });
      default:
        return formatHostError(cause);
    }
  }
  return formatHostError(cause);
}

/** 删除规则 */
async function removeRule(row: PortProxyRuleDto): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t("pages.portProxy.deleteConfirm"),
      t("pages.portProxy.deleteTitle"),
      {
        confirmButtonText: t("pages.portProxy.confirm"),
        cancelButtonText: t("pages.portProxy.cancel"),
        type: "warning",
      },
    );
  } catch {
    return;
  }

  try {
    await hostApi.portProxy.remove(row.id);
    await reload();
    ElMessage.success(t("pages.portProxy.deleteSuccess"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portProxy.deleteFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 启停：`IsEnabled=false` 直接返回；否则按当前运行态启停 */
async function toggle(row: PortProxyRuleDto): Promise<void> {
  if (!row.isEnabled) return;
  if (state.togglingId === row.id) return;

  state.togglingId = row.id;
  try {
    if (row.running) {
      await hostApi.portProxy.stop(row.id);
      row.running = false;
      appendLog(row.id, t("pages.portProxy.logStopped", { id: row.id }));
    } else {
      const result = await hostApi.portProxy.start(row.id);
      // 按宿主的真实结果定状态（失败原因已由宿主写进日志）。
      row.running = result.started;
      appendLog(
        row.id,
        result.started
          ? t("pages.portProxy.logStarted", { id: row.id })
          : t("pages.portProxy.logStartFailed", { id: row.id }),
      );
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.portProxy.toggleFailed", {
        msg: formatHostError(cause),
      }),
    );
  } finally {
    state.togglingId = null;
  }
}

/** 操作列下拉：把 3 个按钮（启停/编辑/删除）收进一个「操作」菜单 */
function onRowCommand(command: string, row: PortProxyRuleDto): void {
  switch (command) {
    case "toggle":
      void toggle(row);
      break;
    case "edit":
      openEdit(row);
      break;
    case "delete":
      void removeRule(row);
      break;
  }
}
</script>

<template>
  <div v-loading="pageLoading" class="port-proxy-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      :title="t('pages.portProxy.bridgeUnavailable')"
    />

    <!-- 第 1 行：工具栏 -->
    <div class="toolbar">
      <el-button type="primary" :icon="Plus" @click="openAdd">{{
        t("pages.portProxy.add")
      }}</el-button>
      <el-button type="warning" :icon="Refresh" @click="reload">{{
        t("pages.portProxy.refresh")
      }}</el-button>
    </div>

    <!-- 第 2 行：规则表格 -->
    <el-table
      class="rule-table"
      :data="state.rules"
      size="small"
      border
      height="100%"
    >
      <el-table-column
        :label="t('pages.portProxy.colLocalPort')"
        prop="localPort"
        width="110"
      />
      <el-table-column
        :label="t('pages.portProxy.colRemoteHost')"
        prop="remoteHost"
        min-width="180"
        show-overflow-tooltip
      />
      <el-table-column
        :label="t('pages.portProxy.colRemotePort')"
        prop="remotePort"
        width="120"
      />
      <el-table-column
        :label="t('pages.portProxy.colRemark')"
        prop="remark"
        min-width="160"
        show-overflow-tooltip
      />
      <el-table-column :label="t('pages.portProxy.colStatus')" width="100">
        <template #default="{ row }">
          <span :class="['status-text', statusClass(row)]">{{
            statusText(row)
          }}</span>
        </template>
      </el-table-column>
      <el-table-column
        :label="t('pages.portProxy.colActions')"
        width="110"
        fixed="right"
      >
        <template #default="{ row }">
          <RowActionMenu
            :items="[
              {
                command: 'toggle',
                label: toggleText(row),
                icon: row.running ? VideoPause : VideoPlay,
                disabled: !row.isEnabled,
              },
              { command: 'edit', label: t('pages.portProxy.edit'), icon: Edit },
              {
                command: 'delete',
                label: t('pages.portProxy.delete'),
                icon: Delete,
                danger: true,
                divided: true,
              },
            ]"
            @command="(c: string) => onRowCommand(c, row)"
          />
        </template>
      </el-table-column>
    </el-table>

    <!-- 第 3 行：连接日志 -->
    <el-card class="log-card" shadow="never">
      <template #header>
        <div class="log-header">
          <span>{{ t("pages.portProxy.logTitle") }}</span>
          <el-button type="warning" size="small" :icon="Delete" @click="clearLogs">{{
            t("pages.portProxy.clearLog")
          }}</el-button>
        </div>
      </template>
      <el-input
        ref="logBox"
        v-model="state.logContent"
        class="log-box"
        type="textarea"
        :rows="7"
        resize="none"
        spellcheck="false"
      />
    </el-card>

    <!-- 添加 / 编辑对话框 -->
    <el-dialog
      v-model="state.dialogVisible"
      :title="
        state.dialogMode === 'add'
          ? t('pages.portProxy.dialogAddTitle')
          : t('pages.portProxy.dialogEditTitle')
      "
      width="460px"
    >
      <el-form label-width="100px" label-position="left">
        <el-form-item :label="t('pages.portProxy.colLocalPort')">
          <el-input v-model="state.form.localPort" class="local-port-input" />
        </el-form-item>
        <el-form-item :label="t('pages.portProxy.colRemoteHost')">
          <el-input v-model="state.form.remoteHost" class="remote-host-input" />
        </el-form-item>
        <el-form-item :label="t('pages.portProxy.colRemotePort')">
          <el-input v-model="state.form.remotePort" class="remote-port-input" />
        </el-form-item>
        <el-form-item :label="t('pages.portProxy.colRemark')">
          <el-input
            v-model="state.form.remark"
            type="textarea"
            :rows="4"
            resize="none"
            class="remark-box remark-input"
          />
        </el-form-item>
        <el-form-item :label="t('pages.portProxy.formEnabled')">
          <el-checkbox v-model="state.form.isEnabled" class="enable-checkbox" />
        </el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="state.dialogVisible = false">{{
          t("pages.portProxy.cancel")
        }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" @click="submitDialog">{{
          t("pages.portProxy.save")
        }}</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.port-proxy-page {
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
  gap: 10px;
}

.toolbar :deep(.el-button + .el-button) {
  margin-left: 0;
}

.rule-table {
  flex: 1;
  min-height: 0;
}

.rule-table :deep(.el-button + .el-button) {
  margin-left: 6px;
}

/* 状态列配色 */
.status-text {
  font-weight: 600;
}

.status-disabled {
  color: var(--el-text-color-disabled);
}

.status-running {
  color: var(--el-color-success);
}

.status-stopped {
  color: var(--el-color-danger);
}

.log-card {
  flex: none;
}

.log-card :deep(.el-card__header) {
  padding: 8px 12px;
}

.log-card :deep(.el-card__body) {
  padding: 12px;
}

.log-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.log-box :deep(textarea) {
  font-family: Consolas, "Courier New", monospace;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
}

.remark-box :deep(textarea) {
  font-family: Consolas, "Courier New", monospace;
}
</style>

