<!--
  工具：垃圾清理（菜单：文件工具）
  路由：/management/junk-cleaner
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native、hostApi.cleanup、@/api/bridge、@/api/messages
-->

<script setup lang="ts">
import {
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from "vue";

import { Back, Box, ChatDotRound, CircleCheckFilled, Compass, Delete, Document, Download, Files, FolderOpened, Monitor, RefreshRight, Search, Suitcase, VideoPlay, WarningFilled } from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { formatHostError, onHostEvent } from "@/api/bridge";
import PageSkeleton from "@/components/PageSkeleton.vue";
import { useFirstLoad } from "@/composables/useFirstLoad";
import { usePageTask } from "@/composables/usePageTask";
import EnergyRing from "@/components/EnergyRing.vue";
import { hasMessage } from "@/locales";
import { formatDateTimeFull } from "@/utils/dateTime";
import {
  HostMessageNames,
  type JunkCleanerDonePayload,
  type JunkCleanerItemPayload,
  type JunkCleanerProgressPayload,
} from "@/api/messages";
import type {
  CleanupCommandItem,
  CleanupSelection,
  CleanupTab,
} from "@/types/host";
defineOptions({ name: "management-junk-cleaner" });

const { t } = useI18n();

/**
 * 垃圾清理（JunkCleaner）—— 专业清理软件式四态交互：
 * idle（选类别+一键扫描）→ scanning/cleaning（环形进度+实时动态）
 * → scanned（分组结果树+汇总栏）→ done（清理报告）。
 *
 * 扫描/清理全部由宿主侧执行（文件系统与注册表是系统边界），前端只做呈现与选择。
 *
 * **显示层差异（已登记）**：单个类别明细超过 MAX_RENDER_DETAILS 条时只渲染前若干条，
 * 勾选状态仍作用于全部明细。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

/** 首屏加载态：初次拉取清理类别清单期间显示骨架屏。 */
const { firstLoad, markLoaded } = useFirstLoad();

/** 单类别明细的最大渲染条数（超出部分仅计数展示，勾选状态不受影响） */
const MAX_RENDER_DETAILS = 500;

/** 页面状态机：`idle` 待机 / `scanning` 扫描中 / `scanned` 已扫描待清理 / `cleaning` 清理中 / `done` 已出报告 */
type Phase = "idle" | "scanning" | "cleaning" | "scanned" | "done";

const tab = ref<CleanupTab>("file");
/** 页面状态机：驱动四种完全不同的布局 */
const phase = ref<Phase>("idle");
const commands = ref<CleanupCommandItem[]>([]);
const checkedIndexes = ref<number[]>([]);

interface DetailRow {
  /** 明细显示名（真实文件名 / 目录名，属数据不翻译） */
  name: string;
  /** 名称词条键（特殊项如回收站/系统还原点；有它时优先渲染词条） */
  nameKey?: string | null;
  /** 完整绝对路径（宿主下发，用于展示与定位） */
  fullPath: string;
  /** 占用体积（字节） */
  size: number;
  /** 条目类型标识（宿主下发，原样回传给 `cleanup.openLocation` 决定定位方式） */
  itemType: string;
  /** 文件类型标识（宿主分类，如日志 / 缓存 / 临时文件，用于明细列表展示） */
  fileType: string;
}

interface CategoryResult {
  /** 类别在宿主完整清单中的下标（进度回推与勾选都靠它对齐） */
  index: number;
  /** 稳定标识（宿主下发，用于查词条） */
  key?: string;
  /** 分组标识（宿主下发，直接用于分组，不再靠名称猜） */
  group?: string;
  /** 该类别占用的总字节数 */
  size: number;
  /** 该类别的明细行（回收站条目、还原点等，由宿主下发） */
  details: DetailRow[];
  /** 与 details 平行的勾选状态 */
  checked: boolean[];
  /** 明细区是否展开（按类别记忆，重新扫描会重置） */
  expanded: boolean;
}

/** 明细显示名：特殊项走词条键，其余为真实文件名（数据不翻译）。 */
function detailName(detail: DetailRow): string {
  if (detail.nameKey) {
    return hasMessage(detail.nameKey) ? t(detail.nameKey) : detail.name;
  }
  return detail.name;
}

const results = ref<CategoryResult[]>([]);
const progressValue = ref(0);
/**
 * 状态栏文案。
 * 🔴 用「词条 key + 参数」而不是直接存字符串 —— 这样切换语言时
 *    状态栏会跟着重算，而不是停留在旧语言。
 */
const statusKey = ref("pages.junkCleaner.status.ready");
const statusParams = ref<Record<string, unknown>>({});
/** 宿主下发的当前类别（只有受控 key，文案由词条渲染） */
const statusCommand = ref<{ key?: string } | null>(null);
const statusText = computed(() => {
  // ① 有类别（进度阶段）→ 按 key 查词条，缺词条回落宿主文案
  if (statusCommand.value) return commandName(statusCommand.value);
  if (!statusKey.value) return "";
  return t(statusKey.value, statusParams.value);
});
/** 设置状态栏文案（走词条） */
function setStatus(key: string, params: Record<string, unknown> = {}): void {
  statusKey.value = key;
  statusParams.value = params;
  statusCommand.value = null;
}
/** 扫描/清理实时动态（原执行日志，改造成滚动动态流） */
const logLines = ref<string[]>([]);
const logBox = ref<HTMLElement | null>(null);

/** 清理完成报告（done 阶段渲染） */
interface CleanReport {
  /** 本次清理涉及的总体积（字节，宿主回推的 `totalSize`） */
  totalSize: number;
  /** 删除成功的明细条数 */
  successItems: number;
  /** 删除失败的明细条数 */
  failedItems: number;
  /** 是否为被取消的清理（取消时页面不进报告页，故当前恒为 false，仅作占位） */
  canceled: boolean;
  /** 实际释放的字节数（当前直接取宿主回推的 `totalSize`） */
  cleanedBytes: number;
}
const report = ref<CleanReport | null>(null);

let currentTaskId: string | null = null;
/** 完成爆闪播放窗口：done 事件后延迟切页，让 EnergyRing 的爆闪播完 */
let phaseTimer: number | undefined;
let unsubscribeProgress: (() => void) | null = null;
let unsubscribeItem: (() => void) | null = null;
let unsubscribeDone: (() => void) | null = null;

const isProcessing = computed(
  () => phase.value === "scanning" || phase.value === "cleaning",
);

// 环形进度的缓动显示（progressValue 是宿主跳变的，显示层做补间）

const displayedPct = ref(0);
let pctRaf = 0;

watch(progressValue, (target) => {
  cancelAnimationFrame(pctRaf);
  const from = displayedPct.value;
  const delta = target - from;
  if (Math.abs(delta) < 0.5) {
    displayedPct.value = target;
    return;
  }
  const start = performance.now();
  const duration = Math.min(600, 120 + Math.abs(delta) * 8);
  /** 处理步骤。 */
  const step = (now: number) => {
    const t = Math.min(1, (now - start) / duration);
    const eased = 1 - Math.pow(1 - t, 3);
    displayedPct.value = from + delta * eased;
    if (t < 1) pctRaf = requestAnimationFrame(step);
  };
  pctRaf = requestAnimationFrame(step);
});

onBeforeUnmount(() => cancelAnimationFrame(pctRaf));

/** 可清理总量（扫描结果中各类别大小之和） */
const totalSize = computed(() =>
  results.value.reduce((sum, r) => sum + r.size, 0),
);

const totalItemCount = computed(() =>
  results.value.reduce((sum, r) => sum + r.details.length, 0),
);

/** 清理范围：勾选的类别 ∩ 有扫描结果的类别 */
const cleanableResults = computed(() =>
  results.value.filter((r) => checkedIndexes.value.includes(r.index)),
);

/** 已勾选明细总数 */
const selectedDetailCount = computed(() =>
  cleanableResults.value.reduce(
    (sum, r) => sum + r.checked.filter(Boolean).length,
    0,
  ),
);

/** 已勾选明细总大小（主按钮显示"已选 x.x GB"用） */
const selectedSize = computed(() =>
  cleanableResults.value.reduce(
    (sum, r) =>
      sum + r.details.reduce((s, d, i) => (r.checked[i] ? s + d.size : s), 0),
    0,
  ),
);

// 类别分组（类别按宿主下发的 group 归组 + 搜索过滤）

interface CommandGroup {
  /** 分组稳定标识（与宿主下发的 `group` 逐字匹配，如 `browser` / `dev`） */
  key: string;
  /** 分组标题词条 key（`pages.junkCleaner.groups.<key>`） */
  labelKey: string;
  /** 分组图标组件（Element Plus 图标） */
  icon: typeof Monitor;
  /** 分组是否折叠（只记在内存里，刷新页面恢复展开） */
  collapsed: boolean;
}

/** 固定分组顺序与图标；分组归属由宿主下发的 group 决定 */
const GROUP_DEFS: CommandGroup[] = [
  {
    key: "browser",
    labelKey: "pages.junkCleaner.groups.browser",
    icon: Compass,
    collapsed: false,
  },
  {
    key: "dev",
    labelKey: "pages.junkCleaner.groups.dev",
    icon: Suitcase,
    collapsed: false,
  },
  {
    key: "app",
    labelKey: "pages.junkCleaner.groups.app",
    icon: ChatDotRound,
    collapsed: false,
  },
  {
    key: "report",
    labelKey: "pages.junkCleaner.groups.report",
    icon: Document,
    collapsed: true,
  },
  {
    key: "cache",
    labelKey: "pages.junkCleaner.groups.cache",
    icon: Monitor,
    collapsed: false,
  },
  {
    key: "misc",
    labelKey: "pages.junkCleaner.groups.misc",
    icon: Box,
    collapsed: false,
  },
  {
    key: "registry",
    labelKey: "pages.junkCleaner.groups.registry",
    icon: Files,
    collapsed: false,
  },
];

/** 稳定标识 → 词条路径（`userTemp` → `pages.junkCleaner.commands.userTemp.name`）。 */
function commandKey(key: string, field: "name" | "desc"): string {
  return `pages.junkCleaner.commands.${key}.${field}`;
}

/** 取类别的显示名：词条按 key 渲染，缺词条时回落到 key（宿主已不再下发文案）。 */
function commandName(c: { key?: string }): string {
  const key = c.key ? commandKey(c.key, "name") : "";
  return key && hasMessage(key) ? t(key) : (c.key ?? "");
}

/** 取类别的显示描述：词条按 key 渲染，缺词条时回落到 key。 */
function commandDesc(c: { key?: string }): string {
  const key = c.key ? commandKey(c.key, "desc") : "";
  return key && hasMessage(key) ? t(key) : (c.key ?? "");
}

/**
 * 把宿主进度转成一行日志。
 * - 完整路径（`pages.` 开头）直接用；历史裸 key 仍兼容拼 `pages.junkCleaner.log.` 前缀；
 * - 词条缺失时回退 `message`（宿主已不再产生文案，通常为空）。
 */
function progressLine(p: JunkCleanerProgressPayload): string {
  const key = !p.messageKey
    ? ""
    : p.messageKey.startsWith("pages.")
      ? p.messageKey
      : `pages.junkCleaner.log.${p.messageKey}`;
  // 无模板或词条缺失时回退宿主文案
  if (!key || !hasMessage(key)) return p.message;
  return t(key, {
    name: commandName({ key: p.currentKey }),
    count: p.itemCount ?? 0,
    size: formatSize(p.sizeBytes ?? 0),
    detail: p.detail ?? "",
    // 部分完成的模板需要成功/失败数（其余模板用不到，多传不影响）
    deleted: p.deletedCount ?? 0,
    failed: p.failedCount ?? 0,
  });
}

/**
 * 注册表清理的 .reg 备份目录（宿主回推；文件清理为空串）。
 * 注册表删除不可撤销，界面据此给「打开备份目录」入口。
 */
const lastBackupPath = ref("");

/** 打开注册表清理的备份目录（清理前导出的 .reg 都在这里）。 */
async function revealBackupDir(): Promise<void> {
  if (!lastBackupPath.value) return;
  try {
    await hostApi.native.revealInExplorer(lastBackupPath.value);
  } catch (cause: unknown) {
    ElMessage.error(formatHostError(cause));
  }
}

const filterKeyword = ref("");

const commandGroups = computed(() => {
  const kw = filterKeyword.value.trim().toLowerCase();
  return GROUP_DEFS.map((g) => ({
    ...g,
    items: commands.value.filter(
      (c) =>
        (c.group ?? "misc") === g.key &&
        (!kw ||
          commandName(c).toLowerCase().includes(kw) ||
          commandDesc(c).toLowerCase().includes(kw)),
    ),
  })).filter((g) => g.items.length > 0);
});

/** 分组勾选。 */
function groupChecked(g: { items: CleanupCommandItem[] }): boolean {
  return (
    g.items.length > 0 &&
    g.items.every((c) => checkedIndexes.value.includes(c.index))
  );
}

/** 分组 Indeterminate。 */
function groupIndeterminate(g: { items: CleanupCommandItem[] }): boolean {
  const some = g.items.some((c) => checkedIndexes.value.includes(c.index));
  return some && !groupChecked(g);
}

/** 切换分组。 */
function toggleGroup(g: { items: CleanupCommandItem[] }): void {
  const all = groupChecked(g);
  for (const c of g.items) {
    const at = checkedIndexes.value.indexOf(c.index);
    if (all && at >= 0) checkedIndexes.value.splice(at, 1);
    if (!all && at < 0) checkedIndexes.value.push(c.index);
  }
}

/** 扫描结果按宿主下发的 group 分组聚合 */
const resultGroups = computed(() => {
  return GROUP_DEFS.map((g) => ({
    ...g,
    results: results.value.filter((r) => (r.group ?? "misc") === g.key),
  })).filter((g) => g.results.length > 0);
});

/** 敏感类别 key（清理前给醒目提示），按宿主下发的稳定 key 判断 */
const SENSITIVE_KEYS = new Set([
  "recycleBin",
  "defenderScanHistory",
  "recentDocuments",
]);

/** 敏感类别（清理前给醒目提示） */
const sensitiveResults = computed(() =>
  results.value.filter((r) => SENSITIVE_KEYS.has(r.key ?? "")),
);

/** 与 C# `CleanupFileHelper.FormatSize`（`{len:0.##}`）对齐的格式化 */
function formatSize(bytes: number): string {
  const sizes = ["B", "KB", "MB", "GB"];
  let order = 0;
  let len = bytes;
  while (len >= 1024 && order < sizes.length - 1) {
    order++;
    len /= 1024;
  }
  const fixed = len.toFixed(2);
  const trimmed = fixed.replace(/\.00$/, "").replace(/(\.\d)0$/, "$1");
  return `${trimmed} ${sizes[order]}`;
}

/** 追加记录。 */
function appendLog(message: string): void {
  if (!message) return;
  const now = new Date();
  const hh = String(now.getHours()).padStart(2, "0");
  const mm = String(now.getMinutes()).padStart(2, "0");
  const ss = String(now.getSeconds()).padStart(2, "0");
  logLines.value.push(`[${hh}:${mm}:${ss}] ${message}`);
  if (logLines.value.length > 2000) {
    logLines.value.splice(0, logLines.value.length - 2000);
  }
  void nextTick(() => {
    if (logBox.value) {
      logBox.value.scrollTop = logBox.value.scrollHeight;
    }
  });
}

// 宿主交互（与旧版逻辑一致，仅状态机换轨）

async function loadCommands(): Promise<void> {
  // 🔴 宿主不可用时直接返回 —— 但必须结束首屏骨架，否则页面永远停在骨架屏
  if (!nativeBridgeAvailable) {
    markLoaded();
    return;
  }
  try {
    const r = await hostApi.cleanup.listCommands(tab.value);
    commands.value = r.commands;
    checkedIndexes.value = r.commands
      .filter((c) => c.selected)
      .map((c) => c.index);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.junkCleaner.msg.loadFailed", {
        msg: formatHostError(cause),
      }),
    );
  } finally {
    markLoaded();
  }
}

/** 响应标签页改变事件。 */
async function onTabChange(
  value: string | number | boolean | undefined,
): Promise<void> {
  if (isProcessing.value) {
    ElMessage.warning(t("pages.junkCleaner.msg.waitTaskEnd"));
    return;
  }
  tab.value = value as CleanupTab;
  results.value = [];
  logLines.value = [];
  progressValue.value = 0;
  report.value = null;
  setStatus("pages.junkCleaner.status.ready");
  filterKeyword.value = "";
  phase.value = "idle";
  await loadCommands();
}

/** 响应扫描事件。 */
async function onScan(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.junkCleaner.msg.bridgeUnavailable"));
    return;
  }
  if (isProcessing.value) return;
  window.clearTimeout(phaseTimer);

  if (tab.value === "file" && checkedIndexes.value.length === 0) {
    ElMessage.warning(t("pages.junkCleaner.msg.selectScanOptions"));
    return;
  }

  results.value = [];
  logLines.value = [];
  progressValue.value = 0;
  report.value = null;
  setStatus("pages.junkCleaner.status.scanning");
  phase.value = "scanning";

  try {
    const r = await hostApi.cleanup.scanStart(tab.value, checkedIndexes.value);
    currentTaskId = r.taskId;
  } catch (cause: unknown) {
    phase.value = "idle";
    ElMessage.error(
      t("pages.junkCleaner.msg.scanFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 响应干净的事件。 */
async function onClean(): Promise<void> {
  if (!nativeBridgeAvailable || isProcessing.value) return;

  const selections: CleanupSelection[] = cleanableResults.value
    .map((r) => ({
      index: r.index,
      details: r.checked
        .map((checked, i) => (checked ? i : -1))
        .filter((i) => i >= 0),
    }))
    .filter((s) => s.details.length > 0);

  if (selections.length === 0) {
    ElMessage.warning(t("pages.junkCleaner.msg.selectCleanOptions"));
    return;
  }

  try {
    await ElMessageBox.confirm(
      t("pages.junkCleaner.cleanConfirmBody", {
        categories: selections.length,
        items: selectedDetailCount.value,
        size: formatSize(selectedSize.value),
      }),
      t("pages.junkCleaner.cleanConfirmTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.junkCleaner.btnStartClean"),
        cancelButtonText: t("pages.junkCleaner.btnCancel"),
      },
    );
  } catch {
    return;
  }

  progressValue.value = 0;
  setStatus("pages.junkCleaner.status.cleaning");
  phase.value = "cleaning";

  try {
    const r = await hostApi.cleanup.cleanStart(tab.value, selections);
    currentTaskId = r.taskId;
  } catch (cause: unknown) {
    phase.value = "scanned";
    ElMessage.error(
      t("pages.junkCleaner.msg.cleanFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 响应停止事件。 */
async function onStop(): Promise<void> {
  if (currentTaskId) {
    try {
      await hostApi.cleanup.cancel(currentTaskId);
    } catch {
      /* 忽略 */
    }
  }
  setStatus("pages.junkCleaner.status.stopping");
}

/** 打开位置。 */
async function openLocation(detail: DetailRow): Promise<void> {
  try {
    await hostApi.cleanup.openLocation(detail.itemType, detail.fullPath);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.junkCleaner.msg.locateFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 切换详情。 */
function toggleDetail(category: CategoryResult, detailIndex: number): void {
  category.checked[detailIndex] = !category.checked[detailIndex];
}

/** 切换分类全部。 */
function toggleCategoryAll(category: CategoryResult): void {
  const allChecked = category.checked.every(Boolean);
  category.checked = category.checked.map(() => !allChecked);
}

/** 切换结果分组。 */
function toggleResultGroup(g: { results: CategoryResult[] }): void {
  const all = g.results.every((r) => r.checked.every(Boolean));
  for (const r of g.results) r.checked = r.checked.map(() => !all);
}

/** 返回结果 Group 勾选。 */
function resultGroupChecked(g: { results: CategoryResult[] }): boolean {
  return (
    g.results.length > 0 && g.results.every((r) => r.checked.every(Boolean))
  );
}

/** 返回结果 Group Indeterminate。 */
function resultGroupIndeterminate(g: { results: CategoryResult[] }): boolean {
  const some = g.results.some((r) => r.checked.some(Boolean));
  return some && !resultGroupChecked(g);
}

/** 响应切换选择全部事件。 */
async function onToggleSelectAll(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    const r = await hostApi.cleanup.toggleSelectAll(
      tab.value,
      checkedIndexes.value,
    );
    checkedIndexes.value = [...r.selected];
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.junkCleaner.msg.operationFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 切换全部结果。 */
function toggleAllResults(): void {
  const all = results.value.every((r) => r.checked.every(Boolean));
  for (const r of results.value) r.checked = r.checked.map(() => !all);
}

/** 导出清理报告（txt 下载，纯前端） */
function exportReport(): void {
  if (!report.value) return;
  const r = report.value;
  const lines = [
    t("pages.junkCleaner.report.title", { date: formatDateTimeFull(new Date()) }),
    t("pages.junkCleaner.report.tab", {
      tab:
        tab.value === "file"
          ? t("pages.junkCleaner.tabFile")
          : t("pages.junkCleaner.tabRegistry"),
    }),
    t("pages.junkCleaner.report.cleanedSize", {
      size: formatSize(r.cleanedBytes),
    }),
    t("pages.junkCleaner.report.summary", {
      success: r.successItems,
      failed: r.failedItems,
    }),
    "",
    t("pages.junkCleaner.report.detailsTitle"),
    ...results.value.map((c) =>
      t("pages.junkCleaner.report.categoryLine", {
        name: commandName(c),
        count: c.details.length,
        size: formatSize(c.size),
      }),
    ),
  ];
  const blob = new Blob([lines.join("\r\n")], {
    type: "text/plain;charset=utf-8",
  });
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = t("pages.junkCleaner.report.fileName", {
    timestamp: Date.now(),
  });
  a.click();
  URL.revokeObjectURL(a.href);
}

/** 确保结果。 */
function ensureResult(payload: JunkCleanerItemPayload): CategoryResult | null {
  if (payload.index < 0) return null;
  let item = results.value.find((r) => r.index === payload.index);
  if (!item) {
    item = {
      index: payload.index,
      key: payload.key,
      group: payload.group,
      size: payload.size,
      details: [],
      checked: [],
      expanded: false,
    };
    results.value.push(item);
  }
  item.key = payload.key;
  item.group = payload.group;
  item.size = payload.size;
  item.details = payload.details.map((d) => ({
    name: d.name,
    nameKey: d.nameKey,
    fullPath: d.fullPath,
    size: d.size,
    itemType: d.itemType,
    fileType: d.fileType,
  }));
  // 明细勾选默认全选
  item.checked = item.details.map(() => true);
  return item;
}

onMounted(async () => {
  unsubscribeProgress = onHostEvent<JunkCleanerProgressPayload>(
    HostMessageNames.JunkCleanerProgress,
    (payload) => {
      if (!payload || payload.taskId !== currentTaskId) return;
      if (payload.currentKey) {
        // 当前类别：只带 key，由 commandName 按当前语言渲染
        statusCommand.value = { key: payload.currentKey };
      }
      if (payload.percentage > 0) {
        progressValue.value = payload.percentage;
      }
      // 注册表清理会带回备份目录（文件清理为空），供「打开备份目录」使用
      if (payload.backupPath) {
        lastBackupPath.value = payload.backupPath;
      }
      appendLog(progressLine(payload));
    },
  );

  unsubscribeItem = onHostEvent<JunkCleanerItemPayload>(
    HostMessageNames.JunkCleanerItem,
    (payload) => {
      if (!payload || payload.taskId !== currentTaskId) return;
      const item = ensureResult(payload);
      if (item && payload.details.length === 0) {
        // 清理后该类别已无剩余明细 → 从结果树移除
        results.value = results.value.filter((r) => r.index !== payload.index);
      }
    },
  );

  unsubscribeDone = onHostEvent<JunkCleanerDonePayload>(
    HostMessageNames.JunkCleanerDone,
    (payload) => {
      if (!payload || payload.taskId !== currentTaskId) return;
      currentTaskId = null;
      window.clearTimeout(phaseTimer);
      const wasScan = payload.phase === "scan";
      progressValue.value = 100;

      if (wasScan) {
        if (payload.canceled) {
          setStatus("pages.junkCleaner.status.scanStopped");
          appendLog(statusText.value);
          phase.value = results.value.length > 0 ? "scanned" : "idle";
        } else {
          setStatus("pages.junkCleaner.status.scanDone", {
            size: formatSize(payload.totalSize),
          });
          appendLog(statusText.value);
          // 停留一小段让圆环播放完成爆闪，再切结果页
          phaseTimer = window.setTimeout(() => {
            phase.value = "scanned";
            ElMessage.success(statusText.value);
          }, 950);
        }
      } else if (payload.canceled) {
        setStatus("pages.junkCleaner.status.cleanStopped");
        appendLog(statusText.value);
        phase.value = "scanned";
      } else {
        report.value = {
          totalSize: payload.totalSize,
          successItems: payload.successItems,
          failedItems: payload.failedItems,
          canceled: false,
          cleanedBytes: payload.totalSize,
        };
        setStatus("pages.junkCleaner.status.cleanDone", {
          success: payload.successItems,
          failed: payload.failedItems,
        });
        appendLog(statusText.value);
        phaseTimer = window.setTimeout(() => {
          phase.value = "done";
          ElMessage.success(t("pages.junkCleaner.doneTitle"));
        }, 950);
      }
    },
  );

  await loadCommands();
});

onBeforeUnmount(() => {
  window.clearTimeout(phaseTimer);
  unsubscribeProgress?.();
  unsubscribeItem?.();
  unsubscribeDone?.();
});

/**
 * 扫描 / 清理进行中 → 登记为页面任务：关闭标签页前确认，并让宿主取消任务。
 */
usePageTask({
  id: "junk-cleanup",
  label: "pages.junkCleaner.taskRunning",
  active: isProcessing,
  stop: onStop,
});
</script>

<template>
  <div class="junk-cleaner">
    <!-- 🔴 首屏拉取清理类别清单期间显示骨架屏（扫描/清理阶段仍用原进度条） -->
    <PageSkeleton v-if="firstLoad" variant="list" :rows="8" />

    <template v-else>
    <!-- 顶栏：页签 + 说明 -->
    <div class="head">
      <el-radio-group
        :model-value="tab"
        :disabled="isProcessing"
        @change="onTabChange"
      >
        <el-radio-button :value="'file'">{{
          t("pages.junkCleaner.tabFile")
        }}</el-radio-button>
        <el-radio-button :value="'registry'">{{
          t("pages.junkCleaner.tabRegistry")
        }}</el-radio-button>
      </el-radio-group>
      <span class="hint">
        {{
          tab === "file"
            ? t("pages.junkCleaner.hintFile")
            : t("pages.junkCleaner.hintRegistry")
        }}
      </span>
    </div>

    <!-- ======================== idle：类别选择 + 一键扫描 ======================== -->
    <template v-if="phase === 'idle'">
      <div class="idle-grid">
        <el-card class="categories" shadow="never" body-class="category-body">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{
                t("pages.junkCleaner.categoriesTitle", {
                  selected: checkedIndexes.length,
                  total: commands.length,
                })
              }}</span>
              <el-link
                type="primary"
                underline="never"
                @click="onToggleSelectAll"
                >{{ t("pages.junkCleaner.toggleAll") }}</el-link
              >
            </div>
          </template>
          <el-input
            v-model="filterKeyword"
            :placeholder="t('pages.junkCleaner.searchPlaceholder')"
            clearable
            class="cat-search"
          >
            <template #prefix
              ><el-icon><Search /></el-icon
            ></template>
          </el-input>
          <div class="category-groups">
            <div v-for="g in commandGroups" :key="g.key" class="cat-group">
              <div class="cat-group-head" @click="g.collapsed = !g.collapsed">
                <el-icon class="cat-group-icon" :size="15"
                  ><component :is="g.icon"
                /></el-icon>
                <el-checkbox
                  :model-value="groupChecked(g)"
                  :indeterminate="groupIndeterminate(g)"
                  :disabled="isProcessing"
                  @click.stop
                  @change="() => toggleGroup(g)"
                />
                <span class="cat-group-label">{{ t(g.labelKey) }}</span>
                <span class="cat-group-count"
                  >{{
                    g.items.filter((c) => checkedIndexes.includes(c.index))
                      .length
                  }}/{{ g.items.length }}</span
                >
                <span class="cat-arrow">{{ g.collapsed ? "▸" : "▾" }}</span>
              </div>
              <div v-show="!g.collapsed" class="cat-items">
                <el-checkbox
                  v-for="item in g.items"
                  :key="item.index"
                  :model-value="checkedIndexes.includes(item.index)"
                  :disabled="isProcessing"
                  :title="commandDesc(item)"
                  class="cat-item"
                  @change="
                    () => {
                      const at = checkedIndexes.indexOf(item.index);
                      at >= 0
                        ? checkedIndexes.splice(at, 1)
                        : checkedIndexes.push(item.index);
                    }
                  "
                >
                  {{ commandName(item) }}
                </el-checkbox>
              </div>
            </div>
          </div>
        </el-card>

        <div class="hero">
          <div class="hero-ring" @click="onScan">
            <EnergyRing :percentage="0" tone="blue" :size="200">
              <span class="hero-ring-text">{{
                t("pages.junkCleaner.btnOneClickScan")
              }}</span>
            </EnergyRing>
          </div>
          <div class="hero-summary">
            <div class="hero-stat">
              <span class="hero-stat-num">{{ checkedIndexes.length }}</span>
              <span class="hero-stat-label">{{
                t("pages.junkCleaner.statSelected")
              }}</span>
            </div>
            <div class="hero-divider" />
            <div class="hero-stat">
              <span class="hero-stat-num">{{ commands.length }}</span>
              <span class="hero-stat-label">{{
                t("pages.junkCleaner.statAll")
              }}</span>
            </div>
            <div class="hero-divider" />
            <div class="hero-stat">
              <span class="hero-stat-num">{{
                tab === "file" ? commands.length : "—"
              }}</span>
              <span class="hero-stat-label">{{
                t("pages.junkCleaner.statCoverage")
              }}</span>
            </div>
          </div>
          <p class="hero-tip">
            {{ t("pages.junkCleaner.heroTip") }}
          </p>
          <el-button
            v-if="results.length > 0"
            text
            type="primary"
            @click="phase = 'scanned'"
          >
            {{
              t("pages.junkCleaner.viewLastScan", {
                count: results.length,
                size: formatSize(totalSize),
              })
            }}
          </el-button>
        </div>
      </div>
    </template>

    <!-- ======================== scanning / cleaning：环形进度 + 实时动态 ======================== -->
    <template v-else-if="isProcessing">
      <div class="run-grid">
        <el-card class="run-hero" shadow="never">
          <div
            class="run-ring"
            :class="phase === 'cleaning' ? 'is-clean' : 'is-scan'"
          >
            <EnergyRing
              :percentage="displayedPct"
              :active="true"
              :tone="phase === 'cleaning' ? 'green' : 'blue'"
              :size="200"
            >
              <span class="run-ring-pct"
                >{{ Math.min(Math.round(displayedPct), 100)
                }}<span class="run-ring-pct-sign">%</span></span
              >
              <span class="run-ring-label">
                {{
                  phase === "cleaning"
                    ? t("pages.junkCleaner.runCleaning")
                    : t("pages.junkCleaner.runScanning")
                }}<span class="run-dots"><i /><i /><i /></span>
              </span>
            </EnergyRing>
          </div>
          <div class="run-info">
            <p class="run-current">{{ statusText }}</p>
            <el-button
              v-if="lastBackupPath"
              type="primary"
              plain
              :icon="FolderOpened"
              @click="revealBackupDir"
              >{{ t("pages.junkCleaner.btnOpenBackup") }}</el-button
            >
            <el-button
              type="danger"
              plain
              :icon="RefreshRight"
              @click="onStop"
              >{{ t("pages.junkCleaner.btnStop") }}</el-button
            >
          </div>
        </el-card>

        <el-card class="run-side" shadow="never" body-class="run-side-body">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{
                phase === "cleaning"
                  ? t("pages.junkCleaner.cardCleanLog")
                  : t("pages.junkCleaner.cardScanLog")
              }}</span>
              <span class="dim">{{
                t("pages.junkCleaner.foundSummary", {
                  count: results.length,
                  size: formatSize(totalSize),
                })
              }}</span>
            </div>
          </template>
          <!-- 🔴 data-i18n-allow-zh：这里是宿主运行日志（执行环境语言），
               按约定不参与界面 i18n 验收 -->
          <div ref="logBox" class="log-box" data-i18n-allow-zh>
            <div v-if="logLines.length === 0" class="log-empty">
              {{ t("pages.junkCleaner.logWaiting") }}
            </div>
            <div v-for="(line, i) in logLines" :key="i" class="log-line">
              {{ line }}
            </div>
          </div>
        </el-card>
      </div>

      <el-card
        v-if="results.length > 0"
        class="run-found"
        shadow="never"
        body-class="run-found-body"
      >
        <div v-for="r in results" :key="r.index" class="found-row">
          <el-icon class="found-done" :size="14"><CircleCheckFilled /></el-icon>
          <span class="found-name">{{ commandName(r) }}</span>
          <span class="found-size">{{ formatSize(r.size) }}</span>
          <span class="found-count">{{
            t("pages.junkCleaner.itemCount", { count: r.details.length })
          }}</span>
        </div>
      </el-card>
    </template>

    <!-- ======================== scanned：分组结果树 + 汇总栏 ======================== -->
    <template v-else-if="phase === 'scanned'">
      <div class="result-grid">
        <el-card class="result-tree" shadow="never" body-class="tree-body">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{
                t("pages.junkCleaner.scanResultTitle", {
                  count: results.length,
                  items: totalItemCount,
                })
              }}</span>
              <div class="head-links">
                <el-link
                  type="primary"
                  underline="never"
                  @click="toggleAllResults"
                  >{{ t("pages.junkCleaner.toggleAll") }}</el-link
                >
                <el-link type="primary" underline="never" @click="onScan">{{
                  t("pages.junkCleaner.btnRescan")
                }}</el-link>
              </div>
            </div>
          </template>
          <div v-for="g in resultGroups" :key="g.key" class="res-group">
            <div class="res-group-head" @click="g.collapsed = !g.collapsed">
              <el-icon class="cat-group-icon" :size="15"
                ><component :is="g.icon"
              /></el-icon>
              <span class="res-group-label">{{ t(g.labelKey) }}</span>
              <span class="res-group-meta">
                {{
                  t("pages.junkCleaner.groupMeta", {
                    size: formatSize(g.results.reduce((s, r) => s + r.size, 0)),
                    count: g.results.length,
                  })
                }}
              </span>
              <el-checkbox
                :model-value="resultGroupChecked(g)"
                :indeterminate="resultGroupIndeterminate(g)"
                @click.stop
                @change="() => toggleResultGroup(g)"
              />
              <span class="cat-arrow">{{ g.collapsed ? "▸" : "▾" }}</span>
            </div>
            <div v-show="!g.collapsed" class="res-cats">
              <div
                v-for="category in g.results"
                :key="category.index"
                class="res-cat"
              >
                <div class="group-head">
                  <el-checkbox
                    :model-value="category.checked.every(Boolean)"
                    :indeterminate="
                      category.checked.some(Boolean) &&
                      !category.checked.every(Boolean)
                    "
                    @change="toggleCategoryAll(category)"
                  />
                  <span
                    class="group-name"
                    @click="category.expanded = !category.expanded"
                  >
                    {{ category.expanded ? "▾" : "▸" }}
                    {{ commandName(category) }}
                  </span>
                  <span class="group-size">{{
                    formatSize(category.size)
                  }}</span>
                  <span class="group-count">{{
                    t("pages.junkCleaner.itemCount", {
                      count: category.details.length,
                    })
                  }}</span>
                </div>
                <div v-show="category.expanded" class="detail-list yd-zebra">
                  <div
                    v-for="(detail, di) in category.details.slice(
                      0,
                      MAX_RENDER_DETAILS,
                    )"
                    :key="di"
                    class="detail-row"
                  >
                    <el-checkbox
                      :model-value="category.checked[di]"
                      @change="toggleDetail(category, di)"
                    />
                    <span class="detail-name" :title="detailName(detail)">{{
                      detailName(detail)
                    }}</span>
                    <span class="detail-size">{{
                      formatSize(detail.size)
                    }}</span>
                    <el-link
                      v-if="detail.fullPath"
                      class="detail-path"
                      type="primary"
                      :title="detail.fullPath"
                      @click="openLocation(detail)"
                    >
                      {{ detail.fullPath }}
                    </el-link>
                    <span v-else class="detail-path">—</span>
                  </div>
                  <div
                    v-if="category.details.length > MAX_RENDER_DETAILS"
                    class="detail-more"
                  >
                    {{
                      t("pages.junkCleaner.detailMore", {
                        shown: MAX_RENDER_DETAILS,
                        total: category.details.length,
                      })
                    }}
                  </div>
                </div>
              </div>
            </div>
          </div>
        </el-card>

        <div class="summary-rail">
          <el-card shadow="never" class="sum-card">
            <div class="sum-big">{{ formatSize(totalSize) }}</div>
            <div class="sum-label">
              {{ t("pages.junkCleaner.totalLabel", { items: totalItemCount }) }}
            </div>
            <div class="sum-bars">
              <div
                v-for="g in resultGroups"
                :key="g.key"
                class="sum-bar-row"
                :title="
                  t('pages.junkCleaner.barTitle', {
                    label: t(g.labelKey),
                    size: formatSize(g.results.reduce((s, r) => s + r.size, 0)),
                  })
                "
              >
                <span class="sum-bar-label">{{ t(g.labelKey) }}</span>
                <div class="sum-bar-track">
                  <div
                    class="sum-bar-fill"
                    :style="{
                      width: `${Math.max(4, (g.results.reduce((s, r) => s + r.size, 0) / Math.max(totalSize, 1)) * 100)}%`,
                    }"
                  />
                </div>
              </div>
            </div>
          </el-card>
          <el-alert
            v-for="r in sensitiveResults"
            :key="r.index"
            :title="
              t('pages.junkCleaner.sensitiveAlert', {
                name: commandName(r),
                size: formatSize(r.size),
              })
            "
            type="warning"
            :closable="false"
            class="sum-alert"
          />
        </div>
      </div>
    </template>

    <!-- ======================== done：清理报告 ======================== -->
    <template v-else-if="phase === 'done' && report">
      <div class="done-grid">
        <el-card class="done-hero" shadow="never">
          <el-icon class="done-icon" :size="52" color="#67c23a"
            ><CircleCheckFilled
          /></el-icon>
          <h2 class="done-title">{{ t("pages.junkCleaner.doneTitle") }}</h2>
          <p class="done-sub">
            {{
              t("pages.junkCleaner.doneSub", {
                size: formatSize(report.cleanedBytes),
                success: report.successItems,
              })
            }}
            <template v-if="report.failedItems > 0">{{
              t("pages.junkCleaner.doneSubFailed", {
                failed: report.failedItems,
              })
            }}</template>
          </p>
          <div class="done-actions">
            <el-button type="primary" :icon="VideoPlay" @click="onScan">{{
              t("pages.junkCleaner.btnScanAgain")
            }}</el-button>
            <el-button v-if="results.length > 0" @click="phase = 'scanned'">{{
              t("pages.junkCleaner.btnViewKept", { count: results.length })
            }}</el-button>
            <el-button text :icon="Download" @click="exportReport">{{
              t("pages.junkCleaner.btnExportReport")
            }}</el-button>
          </div>
        </el-card>

        <el-card
          v-if="results.length > 0"
          class="done-rest"
          shadow="never"
          body-class="run-found-body"
        >
          <template #header>
            <span class="card-title">{{
              t("pages.junkCleaner.remainingTitle", { count: results.length })
            }}</span>
          </template>
          <div v-for="r in results" :key="r.index" class="found-row">
            <el-icon class="found-warn" :size="14"><WarningFilled /></el-icon>
            <span class="found-name">{{ commandName(r) }}</span>
            <span class="found-size">{{ formatSize(r.size) }}</span>
            <span class="found-count">{{
              t("pages.junkCleaner.itemCount", { count: r.details.length })
            }}</span>
          </div>
        </el-card>
        <el-card v-else shadow="never" class="done-rest">
          <el-empty
            :description="t('pages.junkCleaner.emptyAllClean')"
            :image-size="90"
          />
        </el-card>
      </div>
    </template>

    <!-- ======================== 固定底部操作条 ======================== -->
    <div class="action-bar">
      <div v-if="isProcessing" class="bar-progress">
        <el-progress
          :percentage="Math.min(progressValue, 100)"
          :show-text="false"
          :stroke-width="6"
        />
      </div>
      <div class="bar-row">
        <span class="bar-status">{{ statusText }}</span>
        <div class="actions">
          <template v-if="phase === 'idle'">
            <el-button
              type="primary"
              size="large"
              class="shimmer-btn"
              :disabled="tab === 'file' && checkedIndexes.length === 0"
              :icon="VideoPlay"
              @click="onScan"
            >
              {{ t("pages.junkCleaner.btnScanJunk") }}
            </el-button>
          </template>
          <template v-else-if="phase === 'scanned'">
            <el-button :icon="Back" @click="phase = 'idle'">{{
              t("pages.junkCleaner.btnBack")
            }}</el-button>
            <el-button
              :disabled="results.length === 0"
              @click="toggleAllResults"
              >{{ t("pages.junkCleaner.toggleAll") }}</el-button
            >
            <el-button :disabled="results.length === 0" @click="onScan">{{
              t("pages.junkCleaner.btnRescan")
            }}</el-button>
            <el-button
              type="primary"
              size="large"
              class="shimmer-btn shimmer-fast"
              :disabled="selectedDetailCount === 0"
              :icon="Delete"
              @click="onClean"
            >
              {{
                t("pages.junkCleaner.btnStartCleanWith", {
                  size: formatSize(selectedSize),
                  items: selectedDetailCount,
                })
              }}
            </el-button>
          </template>
          <template v-else-if="phase === 'done'">
            <el-button :icon="Back" @click="phase = 'idle'">{{
              t("pages.junkCleaner.btnBack")
            }}</el-button>
            <el-button :icon="VideoPlay" @click="onScan">{{
              t("pages.junkCleaner.btnScanAgain")
            }}</el-button>
            <el-button text :icon="Download" @click="exportReport">{{
              t("pages.junkCleaner.btnExportReport")
            }}</el-button>
          </template>
        </div>
      </div>
    </div>
    </template>
  </div>
</template>

<style scoped lang="scss">
.junk-cleaner {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.head {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.head-links {
  display: flex;
  gap: 12px;
}

.card-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
}

.dim {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

/* idle */
/* 行高必须锁死为 minmax(0,1fr)：默认 auto 行会被内容撑开，
   内层 overflow:auto 永远不触发，表现为"显示不全且不能滚动" */
.idle-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.1fr) minmax(320px, 0.9fr);
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.categories {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.categories :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.cat-search {
  flex: 0 0 auto;
}

.category-groups {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.cat-group {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  margin-bottom: 8px;
  overflow: hidden;
}

.cat-group-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 10px;
  background: var(--el-fill-color-light);
  cursor: pointer;
  user-select: none;
}

.cat-group-icon {
  color: var(--el-color-primary);
}

.cat-group-label {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
}

.cat-group-count {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.cat-arrow {
  margin-left: auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.cat-items {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(180px, 1fr));
  gap: 2px 10px;
  padding: 8px 10px;
}

.cat-item {
  margin-right: 0;
}

.cat-item :deep(.el-checkbox__label) {
  font-size: var(--ydl-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.hero {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 20px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  background: var(--el-bg-color);
  padding: 24px;
}

.hero-ring {
  position: relative;
  cursor: pointer;
  transition: transform 0.2s;
}

.hero-ring:hover {
  transform: scale(1.03);
}

/* 悬停时给进度弧补一点辉光（EnergyRing 的弧） */
.hero-ring:hover :deep(.er-progress) {
  filter: drop-shadow(0 0 10px rgb(64 158 255 / 70%));
}

.hero-ring-text {
  font-size: var(--ydl-font-md);
  font-weight: 600;
  /* 白色盘面上的深色渐变文字，明暗主题都可读 */
  background: linear-gradient(
    180deg,
    var(--el-color-primary),
    var(--el-color-primary-dark-2)
  );
  background-clip: text;
  -webkit-background-clip: text;
  color: transparent;
}

.hero-summary {
  display: flex;
  align-items: center;
  gap: 24px;
}

.hero-stat {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
}

.hero-stat-num {
  font-size: calc(var(--ydl-font-base) + 8px);
  font-weight: 700;
  font-family: Consolas, monospace;
}

.hero-stat-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.hero-divider {
  width: 1px;
  height: 30px;
  background: var(--el-border-color-lighter);
}

.hero-tip {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  text-align: center;
  margin: 0;
  max-width: 380px;
}

/* scanning / cleaning */
.run-grid {
  display: grid;
  grid-template-columns: minmax(320px, 0.9fr) minmax(0, 1.1fr);
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.run-hero {
  display: flex;
  align-items: center;
  justify-content: center;
}

.run-hero :deep(.el-card__body) {
  display: flex;
  align-items: center;
  gap: 28px;
  /* 能量环外框/光晕绝对定位会外溢，裁掉防止卡片出现滚动条 */
  overflow: hidden;
  min-width: 0;
}

/* 运行中圆环：EnergyRing（细环/扫光/拖尾/粒子/爆闪） */

.run-ring {
  position: relative;
  display: flex;
}

.run-ring-pct {
  font-size: var(--ydl-font-hero);
  font-weight: 700;
  font-family: Consolas, monospace;
  line-height: 1;
  font-variant-numeric: tabular-nums;
  /* 渐变文字（能量感），明暗主题都保证可读 */
  background: linear-gradient(
    180deg,
    var(--el-color-primary-light-3),
    var(--el-color-primary-dark-2)
  );
  background-clip: text;
  -webkit-background-clip: text;
  color: transparent;
  /* 柔和投影，贴合白色立体盘面 */
  filter: drop-shadow(0 2px 3px rgb(30 90 170 / 28%));
}

.run-ring-pct-sign {
  font-size: var(--ydl-font-base);
  font-weight: 600;
  /* 白色盘面上用主色深档 */
  color: var(--el-color-primary-dark-2);
  margin-left: 2px;
}

.run-ring-label {
  font-size: var(--ydl-font-xs);
  /* 白色盘面上用主色深档保证可读 */
  color: var(--el-color-primary-dark-2);
  display: inline-flex;
  align-items: center;
}

/* 跳动的三个点 */
.run-dots {
  display: inline-flex;
  gap: 3px;
  margin-left: 4px;
}

.run-dots i {
  width: 4px;
  height: 4px;
  border-radius: 50%;
  background: currentColor;
  animation: jc-dot 1.2s ease-in-out infinite;
}

.run-dots i:nth-child(2) {
  animation-delay: 0.15s;
}

.run-dots i:nth-child(3) {
  animation-delay: 0.3s;
}

@keyframes jc-dot {
  0%,
  60%,
  100% {
    opacity: 0.25;
    transform: translateY(0);
  }
  30% {
    opacity: 1;
    transform: translateY(-3px);
  }
}

.run-info {
  display: flex;
  flex-direction: column;
  gap: 10px;
  /* 固定宽度：状态文字长度变化时按钮等元素宽度保持稳定 */
  width: 240px;
  flex: none;
}

.run-current {
  font-size: var(--ydl-font-base);
  font-weight: 600;
  margin: 0;
  word-break: break-all;
  line-height: 1.5;
  /* 最多两行，超出省略，避免文字过长把布局撑乱 */
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}

.run-side {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.run-side :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 6px 12px;
}

.run-found {
  flex: 0 0 auto;
  max-height: 200px;
  overflow: auto;
}

.run-found :deep(.run-found-body) {
  padding: 4px 12px;
  overflow: auto;
}

.found-row {
  flex-shrink: 0;
  display: grid;
  grid-template-columns: 20px 1fr 90px 70px;
  align-items: center;
  gap: 8px;
  padding: 5px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);
  font-size: var(--ydl-font-xs);
}

.found-row:last-child {
  border-bottom: none;
}

.found-done {
  color: var(--el-color-success);
}

.found-warn {
  color: var(--el-color-warning);
}

.found-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.found-size {
  text-align: right;
  font-family: Consolas, monospace;
  color: var(--el-text-color-regular);
}

.found-count {
  text-align: right;
  color: var(--el-text-color-secondary);
}

/* scanned */
.result-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 280px;
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.result-tree {
  display: flex;
  flex-direction: column;
  min-height: 0;
  overflow: hidden;
}

/* body-class 挂的元素不带本组件 scoped 属性，必须走 :deep 才能命中 */
.result-tree :deep(.tree-body) {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

/* 🔴 全局 :where(.el-card__body) 让卡片体是 flex column：
   .res-group 作为 flex 子项默认可收缩，叠加自身 overflow:hidden（最小高度归 0），
   会被压扁到正好塞满容器 —— 表现为"没有滚动条且内容被裁"。必须禁用收缩 */
.result-tree :deep(.res-group) {
  flex-shrink: 0;
}

.res-group {
  margin-bottom: 8px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.res-group-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 10px;
  background: var(--el-fill-color-light);
  cursor: pointer;
  user-select: none;
}

.res-group-label {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
}

.res-group-meta {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.res-group-head .el-checkbox {
  margin-left: auto;
}

.res-cats {
  padding: 4px 10px;
}

.res-cat {
  border-bottom: 1px dashed var(--el-border-color-lighter);
}

.res-cat:last-child {
  border-bottom: none;
}

.group-head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 5px 0;
}

.group-name {
  font-weight: 600;
  font-size: var(--ydl-font-xs);
  cursor: pointer;
}

.group-size,
.group-count {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.group-size {
  margin-left: auto;
  font-family: Consolas, monospace;
}

.detail-list {
  margin-left: 26px;
  display: flex;
  flex-direction: column;
}

.detail-row {
  display: grid;
  grid-template-columns: 22px 200px 90px 1fr;
  align-items: center;
  gap: 6px;
  font-size: var(--ydl-font-xs);
}

.detail-name,
.detail-path {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.detail-path {
  justify-content: flex-start;
  font-size: var(--ydl-font-xs);
}

.detail-more {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  padding: 4px 0;
}

.summary-rail {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 0;
  overflow: auto;
}

.sum-card :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.sum-big {
  font-size: calc(var(--ydl-font-base) + 16px);
  font-weight: 700;
  font-family: Consolas, monospace;
  color: var(--el-color-primary);
}

.sum-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.sum-bars {
  display: flex;
  flex-direction: column;
  gap: 7px;
}

.sum-bar-row {
  display: grid;
  grid-template-columns: 62px 1fr;
  align-items: center;
  gap: 8px;
}

.sum-bar-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.sum-bar-track {
  height: 8px;
  border-radius: 4px;
  background: var(--el-fill-color);
  overflow: hidden;
}

.sum-bar-fill {
  height: 100%;
  border-radius: 4px;
  background: linear-gradient(90deg, #79bbff, #409eff);
}

.sum-alert {
  flex: 0 0 auto;
}

/* done */
.done-grid {
  display: grid;
  grid-template-columns: minmax(300px, 0.9fr) minmax(0, 1.1fr);
  grid-template-rows: minmax(0, 1fr);
  gap: 10px;
  flex: 1;
  min-height: 0;
}

.done-hero {
  display: flex;
  align-items: center;
  justify-content: center;
}

.done-hero :deep(.el-card__body) {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
  text-align: center;
}

.done-title {
  margin: 0;
  font-size: calc(var(--ydl-font-base) + 8px);
}

.done-sub {
  margin: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.done-actions {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  justify-content: center;
}

.done-rest {
  display: flex;
  flex-direction: column;
  min-height: 0;
  overflow: auto;
}

/* 底部操作条 */
.action-bar {
  flex: 0 0 auto;
  border-top: 1px solid var(--el-border-color-lighter);
  background: var(--el-bg-color);
  padding: 10px 4px 2px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.bar-progress {
  margin-top: -4px;
}

.bar-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.bar-status {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

/* 流光按钮：高光斜带周期性扫过 */

.shimmer-btn {
  position: relative;
  overflow: hidden;
  border: none;
  transition:
    transform 0.2s,
    box-shadow 0.2s;
}

/* 主按钮扫流光 */
.shimmer-btn::after {
  content: "";
  position: absolute;
  top: -20%;
  bottom: -20%;
  left: -80%;
  width: 45%;
  background: linear-gradient(
    105deg,
    transparent 0%,
    rgb(255 255 255 / 18%) 35%,
    rgb(255 255 255 / 55%) 50%,
    rgb(255 255 255 / 18%) 65%,
    transparent 100%
  );
  transform: skewX(-22deg);
  animation: jc-shimmer 2.6s cubic-bezier(0.4, 0, 0.2, 1) infinite;
  pointer-events: none;
}

@keyframes jc-shimmer {
  0% {
    left: -80%;
  }
  55%,
  100% {
    left: 160%;
  }
}

.shimmer-btn:hover:not(.is-disabled) {
  transform: translateY(-2px);
  box-shadow: 0 8px 20px rgb(64 158 255 / 45%);
}

.shimmer-btn:active:not(.is-disabled) {
  transform: translateY(0);
}

/* 绿色变体（开始清理）：光带 + 阴影换成成功色 */
.shimmer-green::after {
  background: linear-gradient(
    105deg,
    transparent 0%,
    rgb(255 255 255 / 20%) 35%,
    rgb(255 255 255 / 55%) 50%,
    rgb(255 255 255 / 20%) 65%,
    transparent 100%
  );
}

.shimmer-green:hover:not(.is-disabled) {
  box-shadow: 0 8px 20px rgb(103 194 58 / 45%);
}

/* 大按钮在扫描态下流光加速 */
.shimmer-fast::after {
  animation-duration: 1.4s;
}

/* 动态日志 */
.log-box {
  height: 100%;
  overflow: auto;
  font-family: Consolas, "Courier New", monospace;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
}

.log-empty {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  padding: 4px 0;
}

.log-line {
  white-space: pre-wrap;
  word-break: break-all;
}
</style>
