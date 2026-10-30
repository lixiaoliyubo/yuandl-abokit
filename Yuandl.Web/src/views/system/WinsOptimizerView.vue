<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import { useI18n } from "vue-i18n";
import { hostApi, isDomainAvailable } from "@/api/host";
import { HostCallError, formatHostError } from "@/api/bridge";
import type {
  NetworkAdapter,
  NetworkMode,
  OptimizeSetting,
  SystemInfo,
} from "@/types/host";
import { CopyDocument, Delete, DocumentChecked, FolderOpened, Refresh, Share, VideoPause, VideoPlay } from '@element-plus/icons-vue';
import { copyText } from '@/api/web'
defineOptions({ name: "management-wins-optimizer" });

/**
 * 系统优化（WinsOptimizer）
 * ----------------------------------------------------------------------------
 * 设置项读写、系统动作、系统信息、网卡配置全部由宿主侧执行（注册表 / 进程 /
 * netsh / Win32 API 都是系统边界），前端负责排版、交互与提示。
 *
 * 设计说明：
 * 1. 两个下拉（任务栏合并方式 / 搜索框样式）的选项文本放在前端常量 —— 纯展示数据；
 * 2. 「选择文件夹」用 `file.PickFolder` 桥接；
 * 3. 设置项写入后不回读注册表（界面值就地更新），写入失败则整体重读以回滚显示。
 *
 * 本次调整（用户反馈）：
 * A. 「系统信息」与「网络」改为**点击按钮弹出 el-dialog 弹层**展示：
 *    数据仍在进页面时就自动预读（打开弹层零等待），
 *    展示入口在「系统管理」卡片的按钮行里（「系统信息」/「网络」两个按钮）。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t, te } = useI18n();

/** 分组显示顺序与标题 */
const GROUP_ORDER = ["switch", "behavior", "win11"] as const;

/** 🔴 标题与选项要随语言切换刷新 —— 所以是 `computed` 而非常量 */
const GROUP_TITLES = computed<Record<string, string>>(() => ({
  switch: t("pages.winsOptimizer.groupSwitch"),
  behavior: t("pages.winsOptimizer.groupBehavior"),
  win11: t("pages.winsOptimizer.groupWin11"),
}));

/** 整型（下拉）设置项的选项（任务栏合并方式 / 搜索框样式） */
const INT_OPTIONS = computed<
  Record<string, { label: string; value: number }[]>
>(() => ({
  TaskbarGlomLevel: [
    { label: t("pages.winsOptimizer.optionTaskbarAlways"), value: 0 },
    { label: t("pages.winsOptimizer.optionTaskbarWhenFull"), value: 1 },
    { label: t("pages.winsOptimizer.optionTaskbarNever"), value: 2 },
  ],
  SearchboxTaskbarMode: [
    { label: t("pages.winsOptimizer.optionSearchHidden"), value: 0 },
    { label: t("pages.winsOptimizer.optionSearchIcon"), value: 1 },
    { label: t("pages.winsOptimizer.optionSearchBox"), value: 2 },
  ],
}));

const settings = ref<OptimizeSetting[]>([]);
const isWin11 = ref(false);
const isLoading = ref(false);
/** 是否存在可撤销的写入前快照 */
const hasSnapshot = ref(false);
/** 快照生成时间（用于按钮提示） */
const snapshotAt = ref<string | null>(null);

const computerName = ref("");
const sharingFolder = ref("");

const adapters = ref<NetworkAdapter[]>([]);
const adapterId = ref("");
const ipAddress = ref("");
const subnetMask = ref("");
const gateway = ref("");
const dnsServer = ref("");

const systemInfo = ref<SystemInfo | null>(null);
/** 系统信息是否正在读取（首屏自动加载 + 手动刷新共用） */
const isSystemInfoLoading = ref(false);
/** 系统信息读取失败的原因（弹层内展示，不再只弹一次 toast） */
const systemInfoError = ref("");
/** 「系统信息」弹层是否可见（数据仍进页面就自动预读，打开弹层即所见即所得） */
const systemInfoVisible = ref(false);
/** 「网络」弹层是否可见 */
const networkVisible = ref(false);
/** 网卡是否正在枚举 */
const isAdaptersLoading = ref(false);
const isBusy = ref(false);

/** 按分组切分设置项（保持宿主返回的原始顺序） */
const groupedSettings = computed(() =>
  GROUP_ORDER.map((group) => ({
    group,
    title: GROUP_TITLES.value[group] ?? group,
    items: settings.value.filter((s) => s.group === group),
  })).filter((g) => g.items.length > 0),
);

const selectedAdapter = computed(
  () => adapters.value.find((a) => a.id === adapterId.value) ?? null,
);

/** 返回错误文本：宿主错误走三级降级（messageKey → code 词条 → 兜底），随语言切换。 */
function errorText(cause: unknown): string {
  return formatHostError(cause);
}

// ---------------------------------------------------------------------------
// 设置项
// ---------------------------------------------------------------------------

/**
 * 设置项名称：宿主只回 `tag`，文案取前端词条。
 * 词条缺失时回退 tag（避免出现空白开关，也便于定位漏配的项）。
 */
function settingContent(tag: string): string {
  const key = `pages.winsOptimizer.setting.${tag}.content`;
  return te(key) ? t(key) : tag;
}

/** 设置项悬停说明（词条缺失返回空串 → 不显示 tooltip）。 */
function settingTooltip(tag: string): string {
  const key = `pages.winsOptimizer.setting.${tag}.tooltip`;
  return te(key) ? t(key) : "";
}

/**
 * 设置写入失败的文案。
 *
 * 宿主只回 `messageKey + 参数`；其中 `nameKey` 是设置项名称的词条键，
 * 需先翻译再套进失败模板（如「{name} 设置修改失败」）。
 */
function settingFailureText(cause: unknown): string {
  if (
    cause instanceof HostCallError &&
    cause.messageKey &&
    te(cause.messageKey)
  ) {
    const params = {
      ...((cause.messageParams ?? {}) as Record<string, unknown>),
    };
    if (typeof params.nameKey === "string") {
      params.name = te(params.nameKey) ? t(params.nameKey) : params.nameKey;
      delete params.nameKey;
    }
    return t(cause.messageKey, params);
  }
  return errorText(cause);
}

/**
 * 重新读取优化设置（进入页面 / 执行动作后刷新）。
 */
async function reloadSettings(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  isLoading.value = true;
  try {
    const r = await hostApi.optimize.readSettings();
    settings.value = r.settings;
    isWin11.value = r.isWin11;
    computerName.value = r.computerName;
    hasSnapshot.value = r.hasSnapshot;
    snapshotAt.value = r.snapshotAt;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errReadSettings", { msg: errorText(cause) }),
    );
  } finally {
    isLoading.value = false;
  }
}

/** 写入一个设置项；失败时整体重读以回滚界面显示 */
async function writeSetting(
  setting: OptimizeSetting,
  boolValue: boolean,
  intValue = 0,
): Promise<void> {
  try {
    const r = await hostApi.optimize.applySetting(
      setting.tag,
      boolValue,
      intValue,
    );
    setting.value = setting.kind === "int" ? intValue : boolValue;
    // 宿主只回 tag + 是否重启了资源管理器；提示文案由前端词条拼装
    ElMessage.success(
      r.restartedExplorer
        ? t("pages.winsOptimizer.msgAppliedRestartedExplorer", {
            content: settingContent(r.tag),
          })
        : t("pages.winsOptimizer.msgApplied", {
            content: settingContent(r.tag),
          }),
    );
    // 写入成功即产生了新的快照（写前留底），同步刷新"撤销"按钮状态
    await refreshSnapshotState();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errApplySetting", {
        msg: settingFailureText(cause),
      }),
    );
    await reloadSettings();
  }
}

/** 只刷新快照状态（不重读全部设置） */
async function refreshSnapshotState(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    const r = await hostApi.optimize.readSettings();
    hasSnapshot.value = r.hasSnapshot;
    snapshotAt.value = r.snapshotAt;
  } catch {
    // 状态刷新失败不影响主流程
  }
}

/** 撤销上一次优化（用写入前快照还原注册表） */
async function undoLastOptimize(): Promise<void> {
  if (isBusy.value) return;
  try {
    await ElMessageBox.confirm(
      snapshotAt.value
        ? t("pages.winsOptimizer.confirmUndoWithSnapshot", {
            time: snapshotAt.value,
          })
        : t("pages.winsOptimizer.confirmUndoNoSnapshot"),
      t("pages.winsOptimizer.btnUndo"),
      {
        type: "warning",
        confirmButtonText: t("pages.winsOptimizer.confirmUndoOk"),
        cancelButtonText: t("pages.winsOptimizer.confirmRestartCancel"),
      },
    );
  } catch {
    return; // 用户取消
  }

  isBusy.value = true;
  try {
    const r = await hostApi.optimize.undoLast();
    // 宿主只回还原条数，摘要文案由前端词条拼装
    if (r.failed > 0) {
      ElMessage.warning(
        t("pages.winsOptimizer.msgUndoPartial", {
          restored: r.restored,
          failed: r.failed,
        }),
      );
    } else {
      ElMessage.success(
        t("pages.winsOptimizer.msgUndoDone", { restored: r.restored }),
      );
    }
    await reloadSettings();
  } catch (cause: unknown) {
    ElMessage.warning(errorText(cause));
  } finally {
    isBusy.value = false;
  }
}

/** 响应切换事件。 */
function onToggle(
  setting: OptimizeSetting,
  value: string | number | boolean,
): void {
  void writeSetting(setting, value === true);
}

/** 响应选择事件。 */
function onSelect(setting: OptimizeSetting, value: number): void {
  void writeSetting(setting, false, value);
}

// ---------------------------------------------------------------------------
// 计算机名
// ---------------------------------------------------------------------------

async function saveComputerName(): Promise<void> {
  if (!computerName.value.trim()) {
    ElMessage.warning(t("pages.winsOptimizer.errComputerNameEmpty"));
    return;
  }
  try {
    await hostApi.optimize.setComputerName(computerName.value.trim());
    ElMessage.success(t("pages.winsOptimizer.msgComputerNameSaved"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errSetComputerName", { msg: errorText(cause) }),
    );
  }
}

// ---------------------------------------------------------------------------
// 系统管理
// ---------------------------------------------------------------------------

async function pickSharingFolder(): Promise<void> {
  try {
    const r = await hostApi.file.pickFolder({
      title: t("pages.winsOptimizer.pickSharingFolderTitle"),
    });
    if (!r.canceled && r.path) {
      sharingFolder.value = r.path;
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errPickFolder", { msg: errorText(cause) }),
    );
  }
}

/** 设置文件夹共享。 */
async function setFolderSharing(): Promise<void> {
  try {
    await hostApi.optimize.setFolderSharing(sharingFolder.value);
    ElMessage.success(
      t("pages.winsOptimizer.msgShared", { folder: sharingFolder.value }),
    );
  } catch (cause: unknown) {
    ElMessage.error(errorText(cause));
  }
}

/** 取消文件夹共享。 */
async function cancelFolderSharing(): Promise<void> {
  try {
    await hostApi.optimize.cancelFolderSharing(sharingFolder.value);
    ElMessage.success(
      t("pages.winsOptimizer.msgSharingCanceled", {
        name: sharingFolder.value,
      }),
    );
    sharingFolder.value = "";
  } catch (cause: unknown) {
    ElMessage.error(errorText(cause));
  }
}

/** 重启资源管理器。 */
async function restartExplorer(): Promise<void> {
  try {
    await hostApi.optimize.restartExplorer();
    ElMessage.success(t("pages.winsOptimizer.msgExplorerRestarted"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errRestartExplorer", { msg: errorText(cause) }),
    );
  }
}

/** 重启计算机。 */
async function restartComputer(): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t("pages.winsOptimizer.confirmRestartBody"),
      t("pages.winsOptimizer.confirmRestartTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.winsOptimizer.confirmRestartOk"),
        cancelButtonText: t("pages.winsOptimizer.confirmRestartCancel"),
      },
    );
  } catch {
    return;
  }

  try {
    await hostApi.optimize.restartComputer();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errRestartComputer", { msg: errorText(cause) }),
    );
  }
}

/** 打开系统工具。 */
async function openSystemTool(
  target: "devmgmt" | "services" | "control",
): Promise<void> {
  try {
    await hostApi.optimize.openSystemTool(target);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errOpenTool", { msg: errorText(cause) }),
    );
  }
}

/**
 * 清理步骤名称：宿主只回步骤标识，文案取前端词条。
 * 词条缺失时回退标识，避免摘要里出现空白项。
 */
function junkStepLabel(key: string): string {
  const messageKey = `pages.winsOptimizer.junkStep.${key}`;
  return te(messageKey) ? t(messageKey) : key;
}

/** 清理系统垃圾文件。 */
async function cleanSystemJunk(): Promise<void> {
  if (isBusy.value) return;
  isBusy.value = true;
  try {
    // 宿主同步执行清理并返回**逐项结果**（步骤标识 + 退出码），摘要在这里按词条拼装。
    // 旧文案"已下发（后台执行中）"是假的 —— 宿主实际是同步等待命令结束的，
    // 且当时丢弃了返回值，用户既看不到失败也看不到释放了多少。
    const r = await hostApi.optimize.cleanSystemJunk();
    const separator = t("pages.winsOptimizer.listSeparator");
    const doneList = r.doneKeys.map(junkStepLabel).join(separator);
    const failedList = r.failedSteps
      .map(
        (step) =>
          `${junkStepLabel(step.key)} (${t("pages.winsOptimizer.exitCode", {
            code: step.exitCode,
          })})`,
      )
      .join(separator);

    if (r.doneKeys.length === 0) {
      ElMessage.warning(
        t("pages.winsOptimizer.msgJunkAllFailed", { failed: failedList }),
      );
    } else if (r.failedSteps.length > 0) {
      ElMessage.warning(
        t("pages.winsOptimizer.msgJunkPartial", {
          done: r.doneKeys.length,
          doneList,
          failedCount: r.failedSteps.length,
          failedList,
        }),
      );
    } else {
      ElMessage.success(
        t("pages.winsOptimizer.msgJunkDone", {
          done: r.doneKeys.length,
          doneList,
        }),
      );
    }
  } catch (cause: unknown) {
    ElMessage.warning(errorText(cause));
  } finally {
    isBusy.value = false;
  }
}

// ---------------------------------------------------------------------------
// 系统信息
// ---------------------------------------------------------------------------

/**
 * 读取系统信息并**内联**展示。
 * @param silent 静默模式（首屏自动加载）：失败时不弹 toast，只把原因写到卡片里 ——
 *               进页面就弹一个错误框很打扰，用户还没做任何操作。
 */
async function loadSystemInfo(silent = false): Promise<void> {
  if (isSystemInfoLoading.value) return;
  isSystemInfoLoading.value = true;
  systemInfoError.value = "";
  try {
    const r = await hostApi.optimize.getSystemInfo();
    systemInfo.value = r.info;
  } catch (cause: unknown) {
    systemInfoError.value = errorText(cause);
    if (!silent) {
      ElMessage.error(
        t("pages.winsOptimizer.errReadSystemInfo", {
          msg: systemInfoError.value,
        }),
      );
    }
  } finally {
    isSystemInfoLoading.value = false;
  }
}

/**
 * 处理器摘要文本。
 *
 * 🔴 宿主只回数量 / 架构 / 型号三段数据，「处理器数量: …, 架构: …」的句子在这里拼，
 * 词条随语言切换刷新。
 */
const processorText = computed(() => {
  const info = systemInfo.value?.processor;
  if (!info) return "";
  // 三项全空 = 宿主读取失败
  if (!info.count && !info.architecture && !info.name) {
    return t("pages.winsOptimizer.unknownProcessor");
  }

  const arch = info.architecture || t("pages.winsOptimizer.unknownArch");
  const lines = [
    t("pages.winsOptimizer.processorSummary", {
      count: info.count,
      arch,
    }),
    info.name,
  ];
  return lines.filter((line) => line.length > 0).join("\r\n");
});

/** 显卡文本（列表为空 = 未识别到） */
const graphicsText = computed(() => {
  const cards = systemInfo.value?.graphicsCards ?? [];
  return cards.length > 0
    ? cards.join("\n")
    : t("pages.winsOptimizer.unknownGraphics");
});

/** 硬盘文本（每块盘按词条模板拼一行） */
const hardDiskText = computed(() => {
  const disks = systemInfo.value?.hardDisks ?? [];
  if (disks.length === 0) return t("pages.winsOptimizer.unknownDisk");
  return disks
    .map((disk) =>
      t("pages.winsOptimizer.diskLine", {
        name: disk.name,
        format: disk.format,
        total: disk.total,
        available: disk.available,
      }),
    )
    .join("\n");
});

/** 网卡文本（列表为空 = 未识别到） */
const adaptersText = computed(() => {
  const adapters = systemInfo.value?.networkAdapters ?? [];
  return adapters.length > 0
    ? adapters.join("\n")
    : t("pages.winsOptimizer.unknownAdapter");
});

const systemInfoText = computed(() => {
  const info = systemInfo.value;
  if (!info) return "";
  return (
    `\r\n${t("pages.winsOptimizer.infoProcessor")}${processorText.value}` +
    `\r\n${t("pages.winsOptimizer.infoMemory")}[${info.memory}]` +
    `\r\n${t("pages.winsOptimizer.infoGraphics")}[${graphicsText.value}]` +
    `\r\n${t("pages.winsOptimizer.infoOs")}[${info.operatingSystem}]` +
    `\r\n${t("pages.winsOptimizer.infoDisk")}[${hardDiskText.value}]` +
    `\r\n${t("pages.winsOptimizer.infoAdapters")}[${adaptersText.value}]`
  );
});

/** 复制系统信息。 */
async function copySystemInfo(): Promise<void> {
  try {
    await copyText(systemInfoText.value);
    ElMessage.success(t("pages.winsOptimizer.msgCopyOk"));
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errCopy", { msg: errorText(cause) }),
    );
  }
}

/** 「刷新数据」：重读设置项 + 系统信息 + 网卡 */
async function reloadAll(): Promise<void> {
  await Promise.all([reloadSettings(), loadSystemInfo(), loadAdapters()]);
}

// ---------------------------------------------------------------------------
// 网络
// ---------------------------------------------------------------------------

async function loadAdapters(): Promise<void> {
  if (isAdaptersLoading.value) return;
  isAdaptersLoading.value = true;
  try {
    const r = await hostApi.optimize.listNetworkAdapters();
    adapters.value = r.adapters;
    if (adapters.value.length > 0 && !adapterId.value) {
      adapterId.value = adapters.value[0]!.id;
    }
    prefillFromAdapter();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.winsOptimizer.errListAdapters", { msg: errorText(cause) }),
    );
  } finally {
    isAdaptersLoading.value = false;
  }
}

/** 网卡总览表的一行 —— 把"多值字段"拍平成单行文本，便于表格展示 */
interface AdapterRow {
  id: string;
  name: string;
  macAddress: string;
  ipAddress: string;
  subnetMask: string;
  gateway: string;
  dns: string;
}

/**
 * 全部网卡的地址信息总览。
 *
 * 🔴 之所以要有这张表：用户反馈"网卡信息也要点按钮才弹窗"。
 * 只做一个下拉框时，默认只显示**选中那一张**网卡的信息，其余网卡等于"看不到"；
 * 总览表让"进页面就能看到所有网卡的信息"成为默认视图。
 */
const adapterRows = computed<AdapterRow[]>(() =>
  adapters.value.map((a) => ({
    id: a.id,
    name: a.name,
    macAddress: a.macAddress || "—",
    ipAddress: a.ipAddresses.join(", ") || "—",
    subnetMask: a.subnetMasks.join(", ") || "—",
    gateway: a.gatewayAddresses.join(", ") || "—",
    dns: a.dnsServers.join(", ") || "—",
  })),
);

/** 切换网卡时用该网卡现有地址预填 */
function prefillFromAdapter(): void {
  const adapter = selectedAdapter.value;
  ipAddress.value = adapter?.ipAddresses[0] ?? "";
  subnetMask.value = adapter?.subnetMasks[0] ?? "";
  gateway.value = adapter?.gatewayAddresses[0] ?? "";
  dnsServer.value = adapter?.dnsServers[0] ?? "";
}

/** 点总览表的某一行即切换"当前操作网卡"，并同步下面的编辑表单 */
function selectAdapter(id: string): void {
  if (adapterId.value === id) return;
  adapterId.value = id;
  prefillFromAdapter();
}

/** 应用网络。 */
async function applyNetwork(mode: NetworkMode): Promise<void> {
  try {
    await hostApi.optimize.applyNetwork(
      selectedAdapter.value?.name ?? "",
      mode,
      ipAddress.value,
      subnetMask.value,
      gateway.value,
      dnsServer.value,
    );
    ElMessage.success(t("pages.winsOptimizer.msgNetworkApplied"));
    await loadAdapters();
  } catch (cause: unknown) {
    ElMessage.error(errorText(cause));
  }
}

onMounted(async () => {
  if (!nativeBridgeAvailable) return;
  // 三类数据（设置项 / 系统信息 / 网卡）**进页面就全部自动预读**，
  // 「系统信息」「网络」按钮弹层打开时无需等待 —— 展示走弹层，读取不靠按钮。
  await Promise.all([reloadSettings(), loadSystemInfo(true), loadAdapters()]);
});
</script>

<template>
  <div class="wins-optimizer">
    <el-alert
      v-if="!nativeBridgeAvailable"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.winsOptimizer.alertNoHost')"
    />

    <template v-else>
      <!-- 计算机名 -->
      <el-card shadow="never" body-class="inline-body">
        <template #header
          ><span class="card-title">{{
            t("pages.winsOptimizer.cardComputer")
          }}</span></template
        >
        <div class="inline-row">
          <span class="field-label">{{
            t("pages.winsOptimizer.labelComputerName")
          }}</span>
          <el-input
            v-model="computerName"
            class="field-input"
            :placeholder="t('pages.winsOptimizer.placeholderComputerName')"
          />
          <el-button type="primary" :icon="DocumentChecked" @click="saveComputerName">{{
            t("pages.winsOptimizer.btnSaveComputerName")
          }}</el-button>
          <span class="hint">{{
            t("pages.winsOptimizer.hintRestartRequired")
          }}</span>
        </div>
      </el-card>

      <!-- 网络（弹层展示：点「系统管理 → 网络」按钮打开；数据进页面已自动枚举） -->
      <el-dialog
        v-model="networkVisible"
        width="760px"
        top="5vh"
        destroy-on-close
        draggable
      >
        <template #header>
          <!-- 标题与操作按钮合并进弹层头部一行，省掉卡片头部一整行 -->
          <div class="dialog-head">
            <span class="dialog-title">{{
              t("pages.winsOptimizer.btnNetwork")
            }}</span>
            <el-button
              size="small"
              text
              :loading="isAdaptersLoading"
              @click="loadAdapters"
            >
              {{ t("pages.winsOptimizer.btnReenumerate") }}
            </el-button>
          </div>
        </template>
        <div v-loading="isAdaptersLoading">
          <!-- 网卡信息总览：进页面即可看到全部网卡的地址，无需先选网卡 -->
          <el-table
            v-if="adapterRows.length > 0"
            :data="adapterRows"
            size="small"
            class="adapter-table"
            :row-class-name="
              ({ row }: { row: AdapterRow }) =>
                row.id === adapterId ? 'adapter-row-active' : ''
            "
            @row-click="(row: AdapterRow) => selectAdapter(row.id)"
          >
            <el-table-column
              prop="name"
              :label="t('pages.winsOptimizer.colAdapter')"
              min-width="200"
              show-overflow-tooltip
            />
            <el-table-column
              prop="macAddress"
              :label="t('pages.winsOptimizer.colMac')"
              min-width="140"
            />
            <el-table-column
              prop="ipAddress"
              :label="t('pages.winsOptimizer.colIp')"
              min-width="140"
              show-overflow-tooltip
            />
            <el-table-column
              prop="subnetMask"
              :label="t('pages.winsOptimizer.colSubnet')"
              min-width="130"
              show-overflow-tooltip
            />
            <el-table-column
              prop="gateway"
              :label="t('pages.winsOptimizer.colGateway')"
              min-width="130"
              show-overflow-tooltip
            />
            <el-table-column
              prop="dns"
              :label="t('pages.winsOptimizer.colDns')"
              min-width="130"
              show-overflow-tooltip
            />
          </el-table>
          <el-empty
            v-else-if="!isAdaptersLoading"
            :description="t('pages.winsOptimizer.emptyAdapters')"
            :image-size="60"
          />

          <el-divider />

          <div class="network-grid">
            <span class="field-label">{{
              t("pages.winsOptimizer.colAdapter")
            }}</span>
            <el-select
              v-model="adapterId"
              class="field-input"
              :placeholder="t('pages.winsOptimizer.placeholderSelectAdapter')"
              filterable
              @change="prefillFromAdapter"
            >
              <el-option
                v-for="a in adapters"
                :key="a.id"
                :label="a.name"
                :value="a.id"
              />
            </el-select>

            <span class="field-label">{{
              t("pages.winsOptimizer.colMac")
            }}</span>
            <el-input
              :model-value="selectedAdapter?.macAddress ?? ''"
              class="field-input"
              readonly
            />

            <span class="field-label">{{
              t("pages.winsOptimizer.colIp")
            }}</span>
            <el-select
              v-model="ipAddress"
              class="field-input"
              placeholder="192.168.1.100"
              filterable
              allow-create
              default-first-option
            >
              <el-option
                v-for="ip in selectedAdapter?.ipAddresses ?? []"
                :key="ip"
                :label="ip"
                :value="ip"
              />
            </el-select>

            <span class="field-label">{{
              t("pages.winsOptimizer.colSubnet")
            }}</span>
            <el-select
              v-model="subnetMask"
              class="field-input"
              placeholder="255.255.255.0"
              filterable
              allow-create
              default-first-option
            >
              <el-option
                v-for="mask in selectedAdapter?.subnetMasks ?? []"
                :key="mask"
                :label="mask"
                :value="mask"
              />
            </el-select>

            <span class="field-label">{{
              t("pages.winsOptimizer.colGateway")
            }}</span>
            <el-select
              v-model="gateway"
              class="field-input"
              placeholder="192.168.1.1"
              filterable
              allow-create
              default-first-option
            >
              <el-option
                v-for="gw in selectedAdapter?.gatewayAddresses ?? []"
                :key="gw"
                :label="gw"
                :value="gw"
              />
            </el-select>

            <span class="field-label">{{
              t("pages.winsOptimizer.labelDnsServer")
            }}</span>
            <el-select
              v-model="dnsServer"
              class="field-input"
              placeholder="114.114.114.114"
              filterable
              allow-create
              default-first-option
            >
              <el-option
                v-for="item in selectedAdapter?.dnsServers ?? []"
                :key="item"
                :label="item"
                :value="item"
              />
            </el-select>
          </div>
          <div class="actions">
            <el-button type="primary" :icon="DocumentChecked" @click="applyNetwork('static')">{{
              t("pages.winsOptimizer.btnSave")
            }}</el-button>
            <el-button @click="applyNetwork('dhcp')">{{
              t("pages.winsOptimizer.btnDhcp")
            }}</el-button>
          </div>
        </div>
      </el-dialog>

      <!-- 系统管理 -->
      <el-card shadow="never" body-class="inline-body">
        <template #header
          ><span class="card-title">{{
            t("pages.winsOptimizer.cardSystem")
          }}</span></template
        >
        <div class="action-rows">
          <div class="inline-row">
            <el-input
              v-model="sharingFolder"
              class="share-input"
              :placeholder="t('pages.winsOptimizer.placeholderSharingFolder')"
            />
            <el-button type="success" plain :icon="FolderOpened" @click="pickSharingFolder">{{
              t("pages.winsOptimizer.btnPickFolder")
            }}</el-button>
            <el-button type="primary" plain :icon="Share" @click="setFolderSharing">{{
              t("pages.winsOptimizer.btnSetSharing")
            }}</el-button>
            <el-button type="warning" plain :icon="VideoPause" @click="cancelFolderSharing">{{
              t("pages.winsOptimizer.btnCancelSharing")
            }}</el-button>
          </div>
          <div class="inline-row">
            <el-button :icon="VideoPlay" @click="restartExplorer">{{
              t("pages.winsOptimizer.btnRestartExplorer")
            }}</el-button>
            <el-button type="danger" plain :icon="VideoPlay" @click="restartComputer">{{
              t("pages.winsOptimizer.btnRestartComputer")
            }}</el-button>
            <el-button
              type="primary"
              plain
              :icon="FolderOpened"
              @click="openSystemTool('devmgmt')"
              >{{ t("pages.winsOptimizer.btnOpenDeviceManager") }}</el-button
            >
            <el-button
              type="primary"
              plain
              :icon="FolderOpened"
              @click="openSystemTool('services')"
              >{{ t("pages.winsOptimizer.btnOpenServices") }}</el-button
            >
            <el-button
              type="primary"
              plain
              :icon="FolderOpened"
              @click="openSystemTool('control')"
              >{{ t("pages.winsOptimizer.btnOpenControlPanel") }}</el-button
            >
            <el-button
              type="danger"
              plain
              :loading="isBusy"
              :icon="Delete"
              @click="cleanSystemJunk"
              >{{ t("pages.winsOptimizer.btnCleanJunk") }}</el-button
            >
          </div>
          <div class="inline-row">
            <el-button type="primary" plain @click="systemInfoVisible = true">{{
              t("pages.winsOptimizer.btnSystemInfo")
            }}</el-button>
            <el-button type="primary" plain @click="networkVisible = true">{{
              t("pages.winsOptimizer.btnNetwork")
            }}</el-button>
            <el-button
              type="warning"
              plain
              :loading="isLoading"
              :icon="Refresh"
              @click="reloadAll"
              >{{ t("pages.winsOptimizer.btnReload") }}</el-button
            >
            <el-tooltip
              :content="
                hasSnapshot
                  ? t('pages.winsOptimizer.tooltipUndoWithSnapshot', {
                      time:
                        snapshotAt ?? t('pages.winsOptimizer.snapshotFallback'),
                    })
                  : t('pages.winsOptimizer.tooltipUndoNoSnapshot')
              "
              placement="top"
            >
              <el-button
                type="info"
                plain
                :disabled="!hasSnapshot"
                :loading="isBusy"
                @click="undoLastOptimize"
              >
                {{ t("pages.winsOptimizer.btnUndo") }}
              </el-button>
            </el-tooltip>
          </div>
        </div>
      </el-card>

      <!-- 系统信息（弹层展示：点「系统管理 → 系统信息」按钮打开；数据进页面已自动预读） -->
      <el-dialog v-model="systemInfoVisible" width="620px" top="6vh" draggable>
        <template #header>
          <div class="dialog-head">
            <span class="dialog-title">{{
              t("pages.winsOptimizer.btnSystemInfo")
            }}</span>
            <div class="head-actions">
              <el-button
                size="small"
                text
                :loading="isSystemInfoLoading"
                @click="loadSystemInfo()"
              >
                {{ t("pages.winsOptimizer.btnReread") }}
              </el-button>
              <el-button
                size="small"
                text
                :disabled="!systemInfo"
                :icon="CopyDocument"
                @click="copySystemInfo"
              >
                {{ t("pages.winsOptimizer.btnCopyInfo") }}
              </el-button>
            </div>
          </div>
        </template>
        <div v-loading="isSystemInfoLoading">
          <el-alert
            v-if="systemInfoError"
            type="error"
            :closable="false"
            show-icon
            :title="
              t('pages.winsOptimizer.errReadSystemInfo', {
                msg: systemInfoError,
              })
            "
          />

          <div v-else-if="systemInfo" class="info-grid">
            <span class="field-label">{{
              t("pages.winsOptimizer.labelProcessor")
            }}</span>
            <pre class="info-value">{{ processorText }}</pre>
            <span class="field-label">{{
              t("pages.winsOptimizer.labelMemory")
            }}</span>
            <pre class="info-value">{{ systemInfo.memory }}</pre>
            <span class="field-label">{{
              t("pages.winsOptimizer.labelGraphics")
            }}</span>
            <pre class="info-value">{{ graphicsText }}</pre>
            <span class="field-label">{{
              t("pages.winsOptimizer.labelOs")
            }}</span>
            <pre class="info-value">{{ systemInfo.operatingSystem }}</pre>
            <span class="field-label">{{
              t("pages.winsOptimizer.labelDisk")
            }}</span>
            <pre class="info-value">{{ hardDiskText }}</pre>
            <span class="field-label">{{
              t("pages.winsOptimizer.colAdapters")
            }}</span>
            <pre class="info-value">{{ adaptersText }}</pre>
          </div>

          <el-empty
            v-else
            :description="t('pages.winsOptimizer.emptySystemInfo')"
            :image-size="60"
          />
        </div>
      </el-dialog>

      <!-- 设置分组 -->
      <el-card
        v-for="group in groupedSettings"
        :key="group.group"
        shadow="never"
        body-class="settings-body"
      >
        <template #header>
          <div class="card-head">
            <span class="card-title">{{ group.title }}</span>
            <el-tag
              v-if="group.group === 'win11'"
              :type="isWin11 ? 'success' : 'info'"
              size="small"
            >
              {{
                isWin11
                  ? t("pages.winsOptimizer.win11Supported")
                  : t("pages.winsOptimizer.win11Unsupported")
              }}
            </el-tag>
          </div>
        </template>
        <div
          class="settings-grid"
          :class="{ disabled: group.group === 'win11' && !isWin11 }"
        >
          <el-tooltip
            v-for="item in group.items"
            :key="item.tag"
            :content="settingTooltip(item.tag)"
            :disabled="!settingTooltip(item.tag)"
            placement="top"
          >
            <div class="setting-cell">
              <template v-if="item.kind === 'bool'">
                <el-checkbox
                  :model-value="item.value === true"
                  :disabled="group.group === 'win11' && !isWin11"
                  @change="(v: string | number | boolean) => onToggle(item, v)"
                >
                  {{ settingContent(item.tag) }}
                </el-checkbox>
              </template>
              <template v-else>
                <span class="setting-label">{{
                  settingContent(item.tag)
                }}</span>
                <el-select
                  :model-value="item.value as number"
                  :disabled="group.group === 'win11' && !isWin11"
                  :placeholder="t('pages.winsOptimizer.placeholderNotSet')"
                  class="setting-select"
                  @change="
                    (v: string | number | boolean) =>
                      onSelect(item, v as number)
                  "
                >
                  <el-option
                    v-for="opt in INT_OPTIONS[item.tag] ?? []"
                    :key="opt.value"
                    :label="opt.label"
                    :value="opt.value"
                  />
                </el-select>
              </template>
            </div>
          </el-tooltip>
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.wins-optimizer {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.card-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.head-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.adapter-table {
  width: 100%;
  margin-bottom: 4px;
}

/* 表格行可点选 → 给出指针与"当前操作网卡"的高亮 */
.adapter-table :deep(.el-table__row) {
  cursor: pointer;
}

.adapter-table :deep(.adapter-row-active) {
  --el-table-tr-bg-color: var(--el-color-primary-light-9);
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.field-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  text-align: right;
  padding-right: 4px;
}

.field-input {
  width: 240px;
}

.inline-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.action-rows {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.share-input {
  width: 240px;
}

.network-grid {
  display: grid;
  grid-template-columns: 80px 240px;
  align-items: center;
  gap: 8px 4px;
  margin-bottom: 12px;
}

.actions {
  display: flex;
  gap: 8px;
}

.info-grid {
  display: grid;
  grid-template-columns: 80px 1fr;
  align-items: start;
  gap: 6px 4px;
}

.info-value {
  margin: 0;
  font-family: Consolas, "Courier New", monospace;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-all;
  color: var(--el-text-color-primary);
}

.settings-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(230px, 1fr));
  gap: 4px 12px;
}

.settings-grid.disabled {
  opacity: 0.55;
}

.setting-cell {
  display: flex;
  align-items: center;
  gap: 8px;
  min-height: 32px;
  overflow: hidden;
}

.setting-label {
  font-size: var(--yd-font-xs);
  white-space: nowrap;
}

.setting-select {
  width: 150px;
}

/* el-checkbox 自带 label 文本会撑开单元格，这里限制宽度并省略 */
.setting-cell :deep(.el-checkbox) {
  margin-right: 0;
  min-width: 0;
}

.setting-cell :deep(.el-checkbox__label) {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* ---------- 弹层（节省空间：标题/操作合并一行 + 收紧内边距） ---------- */

.dialog-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  width: 100%;
  padding-right: 12px;
}

.dialog-title {
  font-size: var(--yd-font-base);
  font-weight: 600;
}

.wins-optimizer :deep(.el-dialog__header) {
  padding-bottom: 6px;
  margin-right: 0;
}

.wins-optimizer :deep(.el-dialog__body) {
  padding-top: 8px;
  padding-bottom: 14px;
}

/* 弹层内的分隔线收紧，少占一截纵向空间 */
.wins-optimizer :deep(.el-dialog .el-divider--horizontal) {
  margin: 10px 0;
}

.wins-optimizer :deep(.el-dialog .adapter-table) {
  margin-bottom: 0;
}
</style>

