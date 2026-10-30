<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive } from "vue";
import { ElMessage } from "element-plus";
import { useI18n } from "vue-i18n";
import { HostCallError, hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge";
import PageSkeleton from "@/components/PageSkeleton.vue";
import { useFirstLoad } from "@/composables/useFirstLoad";
import { usePageTask } from "@/composables/usePageTask";
import {
  HostMessageNames,
  type DbSyncCompletedPayload,
  type DbSyncProgressPayload,
} from "@/api/messages";
import type {
  ColumnDifferenceDto,
  ComparisonResultDto,
  DatabaseConnectionConfigDto,
  DatabaseSyncConfigDto,
  DatabaseTypeValue,
  DifferenceSummaryDto,
  SyncContentValue,
  SyncModeValue,
  SyncStatusValue,
  TableDifferenceDto,
} from "@/types/host";
import { CircleCheck, Delete, DocumentChecked, DocumentCopy, Plus, Refresh, VideoPause } from '@element-plus/icons-vue';
defineOptions({ name: "debugging-database-sync" });

const { t, te } = useI18n();

/**
 * 数据库同步
 * ----------------------------------------------------------------------------
 *
 * 布局：左 300px = 任务列表（添加/删除/刷新 + 列表项
 * 「名称 / 描述 / 上次同步」），右侧滚动区 = 三个 Expander
 * （基本信息 / 数据库配置 / 同步进度），外加「差异对比」对话框。
 *
 * 几处必须记住的事实（详见 README §6.45 差异表）：
 *  1. 任务清单落 SQLite（`myDatabase.db`），增删改查全在宿主侧 —— 本页只持镜像；
 *  2. 「停止同步」把任务状态写成 **Completed**（注释却写「已取消」），照留；
 *  3. `dbsync.completed` 每轮同步推一次（`isComple=false`）、整个任务退出再推一次
 *     （`isComple=true`，状态恒为 Completed、消息恒为「任务完成」）—— 两次都会覆写状态栏；
 *  4. 状态栏文案由本页拼（宿主只回事实）：连接测试三分支、「正在备份源数据库到：…」、
 *     「已启动定时同步，间隔 N 分钟」、「同步完成：{名称},时间：{yyyy-MM-dd HH:mm:ss}」。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

/** 首屏加载态：初次拉取同步任务列表期间显示骨架屏。 */
const { firstLoad, markLoaded } = useFirstLoad();
const fileBridgeAvailable = isDomainAvailable("file");

/** 数据库类型（数值与 C# `DatabaseTypeEnum` 严格对应） */
const DB_TYPE_OPTIONS: Array<{ label: string; value: DatabaseTypeValue }> = [
  { label: "MySQL", value: 0 },
  { label: "SQLServer", value: 1 },
  { label: "Oracle", value: 2 },
  { label: "PostgreSQL", value: 3 },
  { label: "SQLite", value: 4 },
  { label: "Access", value: 5 },
];

const SYNC_MODE_OPTIONS = computed<
  Array<{ label: string; value: SyncModeValue }>
>(() => [
  { label: t("pages.databaseSync.modeOnce"), value: 0 },
  { label: t("pages.databaseSync.modeScheduled"), value: 1 },
]);

const SYNC_CONTENT_OPTIONS = computed<
  Array<{ label: string; value: SyncContentValue }>
>(() => [
  { label: t("pages.databaseSync.contentSchemaOnly"), value: 0 },
  { label: t("pages.databaseSync.contentDataOnly"), value: 1 },
  { label: t("pages.databaseSync.contentSchemaAndData"), value: 2 },
]);

/** `SyncStatusEnum` 数值（宿主把枚举写成数字） */
const STATUS_WAITING = 0;
const STATUS_SYNCING = 1;
const STATUS_COMPLETED = 2;

/**
 * 还原对话框的文件过滤器。
 *
 * 🔴 `|` 是 vue-i18n 的复数分隔符 —— 不能写在词条里（会被截断）。
 *    所以拆成「描述 / 匹配式」四条无竖线词条，这里再 `join('|')` 拼回。
 */
const RESTORE_FILTER = computed(() =>
  [
    t("pages.databaseSync.filterDbBackupDesc"),
    t("pages.databaseSync.filterDbBackupPattern"),
    t("pages.databaseSync.filterAllDesc"),
    t("pages.databaseSync.filterAllPattern"),
  ].join("|"),
);

/** 「源 / 目标」两栏（数据驱动） */
interface DbColumn {
  key: "source" | "target";
  title: string;
  config: DatabaseConnectionConfigDto;
}

/** 差异对比对话框状态（纯前端：宿主每次对比回一份完整结果） */
interface CompareState {
  visible: boolean;
  sourceDatabaseInfo: string;
  targetDatabaseInfo: string;
  /** 差异统计（宿主只回计数，句子由前端按语言拼） */
  differenceSummary: DifferenceSummaryDto;
  /** el-tree 需要的 `{ label, children }` 形态，另带渲染用的明细字段 */
  tree: unknown[];
}

/** 空统计（宿主返回缺字段时的兜底，避免模板取到 undefined）。 */
function emptyDiffSummary(): DifferenceSummaryDto {
  return {
    addedTables: 0,
    removedTables: 0,
    modifiedTables: 0,
    addedColumns: 0,
    removedColumns: 0,
    modifiedColumns: 0,
  };
}

const state = reactive({
  tasks: [] as DatabaseSyncConfigDto[],
  selectedTask: null as DatabaseSyncConfigDto | null,
  /** 状态栏文案（空串表示「就绪」，见 `statusText`） */
  statusMessage: "",
  /** 状态栏是否已被写过（没写过时显示「就绪」） */
  statusTouched: false,
  overallProgress: 0,
  totalTables: 0,
  completedTables: 0,
  totalRows: 0,
  syncedRows: 0,
  currentTableName: "",
  /** 测试期间禁用「测试连接」，防重复提交 */
  isTestingConnection: false,
  /**
   * 宿主启动同步时分配的任务 ID（`dbsync.*` 回推里带的就是它）。
   *
   * 宿主在**配置副本**上赋值，前端持有的主键不受污染，
   * 故这里单独记一份，供「停止同步」以及把回推映射回列表项使用。
   */
  runningTaskId: null as number | null,
  /** 正在运行的同步任务对应的数据库主键 */
  runningTaskDbId: null as number | null,
  compare: {
    visible: false,
    sourceDatabaseInfo: "",
    targetDatabaseInfo: "",
    differenceSummary: emptyDiffSummary(),
    tree: [],
  } as CompareState,
});

let unsubscribers: Array<() => void> = [];

const isSyncing = computed(() => state.selectedTask?.status === STATUS_SYNCING);
/** 状态栏文案（还没写过任何状态时显示「就绪」） */
const statusText = computed(() =>
  state.statusTouched
    ? state.statusMessage
    : t("pages.databaseSync.statusReady"),
);
/** 差异统计文案：宿主只回计数，句子在这里按当前语言拼 */
const differenceSummaryText = computed(() =>
  t("pages.databaseSync.diffSummaryText", {
    ...state.compare.differenceSummary,
  }),
);
const canDelete = computed(
  () => !!state.selectedTask && state.selectedTask.id > 0,
);
/** 有选中任务即可保存（名称允许为空，列表/提示会回退到默认占位文案） */
const canSave = computed(() => !!state.selectedTask);
const canTestConnection = computed(
  () => !state.isTestingConnection && !!state.selectedTask,
);

const dbColumns = computed<DbColumn[]>(() => {
  const task = state.selectedTask;
  if (!task) {
    return [];
  }

  return [
    {
      key: "source",
      title: t("pages.databaseSync.colSource"),
      config: task.sourceDatabase,
    },
    {
      key: "target",
      title: t("pages.databaseSync.colTarget"),
      config: task.targetDatabase,
    },
  ];
});

// ---------------------------------------------------------------------------
// 小工具
// ---------------------------------------------------------------------------

function pad2(value: number): string {
  return String(value).padStart(2, "0");
}

/** `yyyy-MM-dd HH:mm:ss`（宿主回推的是 ISO 串，按本地时区渲染） */
function formatDateTime(value?: string | null): string {
  if (!value) {
    return "";
  }

  const date = new Date(value);
  if (Number.isNaN(date.getTime())) {
    return value;
  }

  return (
    `${date.getFullYear()}-${pad2(date.getMonth() + 1)}-${pad2(date.getDate())}` +
    ` ${pad2(date.getHours())}:${pad2(date.getMinutes())}:${pad2(date.getSeconds())}`
  );
}

/** 当前时间的 `yyyy-MM-dd HH:mm:ss` */
function formatNow(): string {
  return formatDateTime(new Date().toISOString());
}

/** 返回错误文本。 */
function errorText(cause: unknown): string {
  return formatHostError(cause);
}

/** 取路径文件名 */
function fileName(path: string): string {
  const parts = path.split(/[\\/]/);
  return parts[parts.length - 1] || path;
}

/** 写状态栏（同时标记「已写过」，未写时状态栏显示「就绪」） */
function setStatus(text: string): void {
  state.statusMessage = text;
  state.statusTouched = true;
}

/** 返回解析结果文档文件夹。 */
async function resolveDocumentsFolder(): Promise<string> {
  try {
    const folder = await hostApi.file.getSpecialFolder("documents");
    return folder.path;
  } catch {
    // 目录取不到时对话框照常弹出，不阻断流程
    return "";
  }
}

// ---------------------------------------------------------------------------
// 任务清单
// ---------------------------------------------------------------------------

function selectTask(task: DatabaseSyncConfigDto): void {
  state.selectedTask = task;
}

/**
 * 重新拉取任务清单。
 *
 * 刷新后「优先恢复 `preferredId` → 否则沿用当前选中项 → 否则取第一项」，
 * 避免「保存 / 删除」后选中项丢失导致右侧整块变空。
 */
async function loadTasks(preferredId?: number): Promise<void> {
  // 🔴 宿主不可用时直接返回 —— 但必须结束首屏骨架，否则页面永远停在骨架屏
  if (!nativeBridgeAvailable) {
    markLoaded();
    return;
  }

  try {
    const result = await hostApi.dbSync.listTasks();
    state.tasks = result.tasks ?? [];

    let next: DatabaseSyncConfigDto | null = null;
    if (preferredId !== undefined) {
      next = state.tasks.find((task) => task.id === preferredId) ?? null;
    }
    if (!next && state.selectedTask) {
      const currentId = state.selectedTask.id;
      next = state.tasks.find((task) => task.id === currentId) ?? null;
    }

    state.selectedTask = next ?? state.tasks[0] ?? null;
  } catch (cause) {
    // 失败时额外弹一次提示（界面不能无反馈）
    ElMessage.error(
      t("pages.databaseSync.msgLoadFail", { msg: errorText(cause) }),
    );
  } finally {
    markLoaded();
  }
}

/** 添加任务。 */
async function addTask(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.databaseSync.msgBridgeUnavailable"));
    return;
  }

  try {
    const result = await hostApi.dbSync.addTask();
    // 插入成功即入列表并选中（不重新加载）
    state.tasks.push(result.task);
    state.selectedTask = result.task;
  } catch (cause) {
    ElMessage.error(
      t("pages.databaseSync.msgAddFail", { msg: errorText(cause) }),
    );
  }
}

/** 删除任务。 */
async function deleteTask(): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || !canDelete.value) {
    return;
  }

  try {
    const result = await hostApi.dbSync.deleteTask(task.id);
    if (result.removed > 0) {
      state.tasks = state.tasks.filter((item) => item.id !== task.id);
      state.selectedTask = state.tasks[0] ?? null;
    }
    await loadTasks();
  } catch (cause) {
    ElMessage.error(
      t("pages.databaseSync.msgDeleteFail", { msg: errorText(cause) }),
    );
  }
}

/** 保存任务。 */
async function saveTask(): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || !canSave.value) {
    return;
  }

  try {
    const result = await hostApi.dbSync.saveTask(task);
    setStatus(t("pages.databaseSync.msgSaveOk"));
    await loadTasks(result.id);
  } catch (cause) {
    // 只改状态栏文案（不弹窗）
    setStatus(t("pages.databaseSync.msgSaveFail", { msg: errorText(cause) }));
  }
}

// ---------------------------------------------------------------------------
// 连接测试 / 连接字符串解析
// ---------------------------------------------------------------------------

/** 「源数据库 / 目标数据库」（状态栏话术里用） */
function dbName(which: "source" | "target"): string {
  return which === "source"
    ? t("pages.databaseSync.colSource")
    : t("pages.databaseSync.colTarget");
}

/** 选取配置。 */
function pickConfig(
  task: DatabaseSyncConfigDto,
  which: "source" | "target",
): DatabaseConnectionConfigDto {
  return which === "source" ? task.sourceDatabase : task.targetDatabase;
}

/** 测试连接。 */
async function testConnection(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || !canTestConnection.value) {
    return;
  }

  const config = pickConfig(task, which);
  const db = dbName(which);

  state.isTestingConnection = true;
  setStatus(t("pages.databaseSync.msgTesting", { db }));

  try {
    const result = await hostApi.dbSync.testConnection(config);
    if (result.ok) {
      setStatus(t("pages.databaseSync.msgConnectOk", { db }));
    } else if (result.timedOut) {
      // 宿主只回超时秒数，话术由本页拼
      setStatus(
        t("pages.databaseSync.msgConnectTimeout", {
          db,
          seconds: result.timeoutSeconds.toFixed(0),
        }),
      );
    } else {
      setStatus(t("pages.databaseSync.msgConnectFail", { db }));
    }
  } catch (cause) {
    setStatus(
      t("pages.databaseSync.msgConnectFailDetail", {
        db,
        msg: errorText(cause),
      }),
    );
  } finally {
    state.isTestingConnection = false;
  }
}

/** 粘贴 Sql。 */
async function pasteSql(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task) {
    return;
  }

  try {
    // 走 native 域读剪贴板
    const clipboard = await hostApi.native.readClipboardText();
    if (!clipboard.text) {
      // 剪贴板为空时静默跳过
      return;
    }

    const parsed = await hostApi.dbSync.parseConnectionString(clipboard.text);
    const config = pickConfig(task, which);
    const source = parsed.config;
    config.server = source.server;
    config.port = source.port;
    config.username = source.username;
    config.database = source.database;
    config.password = source.password;
    config.charset = source.charset ?? "";
    config.options = source.options ?? {};
    config.databaseType = source.databaseType;
    config.originalConnectionString = source.originalConnectionString ?? "";
    config.connectionTimeout = source.connectionTimeout ?? null;
    config.integratedSecurity = source.integratedSecurity ?? null;
    config.connectionString = source.connectionString;

    setStatus(t("pages.databaseSync.msgParseOk"));
  } catch (cause) {
    setStatus(t("pages.databaseSync.msgParseFail", { msg: errorText(cause) }));
  }
}

// ---------------------------------------------------------------------------
// 备份 / 还原
// ---------------------------------------------------------------------------

async function backupDatabase(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!task) {
    setStatus(t("pages.databaseSync.msgNoTaskSelected"));
    return;
  }

  if (!nativeBridgeAvailable || !fileBridgeAvailable) {
    ElMessage.warning(t("pages.databaseSync.msgBridgeUnavailable"));
    return;
  }

  const db = dbName(which);

  try {
    // 初始目录取「文档」
    const picked = await hostApi.file.pickFolder({
      title: t("pages.databaseSync.pickBackupDirTitle"),
      initialDirectory: await resolveDocumentsFolder(),
    });
    if (picked.canceled || !picked.path) {
      setStatus(t("pages.databaseSync.msgBackupCanceled"));
      return;
    }

    setStatus(t("pages.databaseSync.msgBackingUp", { db, path: picked.path }));
    const result = await hostApi.dbSync.backup(
      pickConfig(task, which),
      picked.path,
    );
    setStatus(
      t("pages.databaseSync.msgBackupOk", { db, path: result.filePath }),
    );
  } catch (cause) {
    setStatus(
      t("pages.databaseSync.msgBackupFail", { db, msg: errorText(cause) }),
    );
  }
}

/** 恢复数据库。 */
async function restoreDatabase(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!task) {
    setStatus(t("pages.databaseSync.msgNoTaskSelected"));
    return;
  }

  if (!nativeBridgeAvailable || !fileBridgeAvailable) {
    ElMessage.warning(t("pages.databaseSync.msgBridgeUnavailable"));
    return;
  }

  const db = dbName(which);

  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.databaseSync.pickBackupFileTitle"),
      filter: RESTORE_FILTER.value,
    });
    if (picked.canceled || picked.paths.length === 0) {
      setStatus(t("pages.databaseSync.msgRestoreCanceled"));
      return;
    }

    const backupFilePath = picked.paths[0];
    setStatus(
      t("pages.databaseSync.msgRestoring", {
        db,
        file: fileName(backupFilePath),
      }),
    );
    await hostApi.dbSync.restore(pickConfig(task, which), backupFilePath);
    setStatus(t("pages.databaseSync.msgRestoreOk", { db }));
  } catch (cause) {
    setStatus(
      t("pages.databaseSync.msgRestoreFail", { db, msg: errorText(cause) }),
    );
  }
}

// ---------------------------------------------------------------------------
// 差异对比
// ---------------------------------------------------------------------------

/** 差异状态 → 本地化文案（宿主只回 added / removed / modified / same 标识） */
function statusLabel(status: string): string {
  const key = `pages.databaseSync.compareStatus.${status}`;
  return status && te(key) ? t(key) : status;
}

/**
 * 差异明细 → 本地化文案。
 *
 * - `targetMissing` / `sourceMissing`：固定句（"目标/源库中不存在"）；
 * - `changed`：按属性逐条渲染「标签: 源 → 目标」，源/目标值都是数据。
 */
function diffText(node: {
  detailKind?: string;
  detailFields?: Array<{
    key: string;
    source?: string | null;
    target?: string | null;
  }>;
}): string {
  const kind = node.detailKind ?? "";
  if (kind === "targetMissing" || kind === "sourceMissing") {
    const key = `pages.databaseSync.compareDetail.${kind}`;
    return te(key) ? t(key) : "";
  }
  if (kind !== "changed") {
    return "";
  }
  return (node.detailFields ?? [])
    .map((field) => {
      const key = `pages.databaseSync.compareField.${field.key}`;
      return te(key)
        ? t(key, { source: field.source ?? "", target: field.target ?? "" })
        : field.key;
    })
    .join("; ");
}

/**
 * 表/列差异 → el-tree 数据。
 *
 * 表节点展开后挂各列差异，列节点前缀「└─ 」。
 */
function toTreeData(tables: TableDifferenceDto[]): unknown[] {
  return tables.map((table, tableIndex) => ({
    key: `t-${tableIndex}-${table.tableName}`,
    kind: "table",
    tableName: table.tableName,
    status: table.status,
    detailKind: table.detailKind,
    detailFields: table.detailFields ?? [],
    children: (table.columnDifferences ?? []).map(
      (column: ColumnDifferenceDto, columnIndex: number) => ({
        key: `c-${tableIndex}-${columnIndex}-${column.columnName}`,
        kind: "column",
        columnName: column.columnName,
        status: column.status,
        detailKind: column.detailKind,
        detailFields: column.detailFields ?? [],
        sourceType: column.sourceType,
        targetType: column.targetType,
      }),
    ),
  }));
}

/** 应用 Comparison。 */
function applyComparison(result: ComparisonResultDto): void {
  state.compare.sourceDatabaseInfo = result.sourceDatabaseInfo;
  state.compare.targetDatabaseInfo = result.targetDatabaseInfo;
  state.compare.differenceSummary =
    result.differenceSummary ?? emptyDiffSummary();
  state.compare.tree = toTreeData(result.tableDifferences ?? []);
}

/** 比较 Databases。 */
async function compareDatabases(): Promise<void> {
  const task = state.selectedTask;
  if (!task) {
    setStatus(t("pages.databaseSync.msgNoTaskSelected"));
    return;
  }

  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.databaseSync.msgBridgeUnavailable"));
    return;
  }

  setStatus(t("pages.databaseSync.msgComparing"));
  state.compare.tree = [];

  try {
    const result = await hostApi.dbSync.compare(
      task.sourceDatabase,
      task.targetDatabase,
    );
    applyComparison(result);
    state.compare.visible = true;
    setStatus(t("pages.databaseSync.msgCompareDone"));
  } catch (cause) {
    // 宿主把两种连接失败拆成不同错误码
    if (cause instanceof HostCallError && cause.code === "SourceUnreachable") {
      setStatus(t("pages.databaseSync.msgSourceUnreachable"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "TargetUnreachable"
    ) {
      setStatus(t("pages.databaseSync.msgTargetUnreachable"));
    } else {
      setStatus(
        t("pages.databaseSync.msgCompareFail", { msg: errorText(cause) }),
      );
    }
  }
}

// ---------------------------------------------------------------------------
// 同步
// ---------------------------------------------------------------------------

async function startSync(): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || task.status === STATUS_SYNCING) {
    return;
  }

  task.status = STATUS_SYNCING;
  state.overallProgress = 0;
  state.totalTables = 0;
  state.completedTables = 0;
  state.totalRows = 0;
  state.syncedRows = 0;
  state.currentTableName = "";

  // 直接取最终状态文案
  setStatus(
    task.syncMode === 1
      ? t("pages.databaseSync.msgScheduledStarted", {
          minutes: task.intervalMinutes,
        })
      : t("pages.databaseSync.msgSyncing"),
  );

  try {
    const result = await hostApi.dbSync.startSync(task);
    state.runningTaskId = result.taskId;
    state.runningTaskDbId = task.id;
  } catch (cause) {
    // 失败时回滚状态并提示
    task.status = STATUS_WAITING;
    const message = t("pages.databaseSync.msgStartFail", {
      msg: errorText(cause),
    });
    setStatus(message);
    ElMessage.error(message);
  }
}

/** 停止同步。 */
async function stopSync(): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || state.runningTaskId === null) {
    return;
  }

  try {
    await hostApi.dbSync.stopSync(state.runningTaskId);
  } catch (cause) {
    ElMessage.error(
      t("pages.databaseSync.msgStopFail", { msg: errorText(cause) }),
    );
    return;
  }

  // 停止后的状态写成 `Completed`
  task.status = STATUS_COMPLETED;
  setStatus(
    task.syncMode === 1
      ? t("pages.databaseSync.msgScheduledStopped")
      : t("pages.databaseSync.msgSyncStopped"),
  );
}

/** 响应同步按钮事件。 */
function onSyncButton(): void {
  void (isSyncing.value ? stopSync() : startSync());
}

/**
 * 进度回推。
 *
 * **不区分任务**：任何在跑的任务的进度都直接刷到界面上。
 */
function onProgress(payload: DbSyncProgressPayload): void {
  // 宿主已做 0/100 夹取，这里再兜一层：NaN / Infinity / 负数都不能进进度条
  const raw = Number(payload.overallProgress);
  state.overallProgress = Number.isFinite(raw) ? Math.min(100, Math.max(0, raw)) : 0;
  state.totalTables = payload.totalTables;
  state.completedTables = payload.completedTables;
  state.totalRows = payload.totalRows;
  state.syncedRows = payload.syncedRows;
  state.currentTableName = payload.currentTableName ?? "";
  setStatus(
    renderHostText(payload.messageKey, payload.messageParams, payload.message),
  );
}

/**
 * 渲染宿主回推的文案。
 *
 * 宿主只回 `messageKey + 参数`（文案归前端）；没有 key 时 `message`
 * 是异常原文（属数据，原样显示不翻译）。
 */
function renderHostText(
  messageKey?: string | null,
  params?: Record<string, string> | null,
  message?: string | null,
): string {
  if (messageKey && te(messageKey)) {
    return t(messageKey, params ?? {});
  }
  return message ?? "";
}

/**
 * 任务结束回推（每轮一次 + 整个任务退出一次，共两次）。
 *
 * 回推带的是**宿主分配的任务 ID**，需映射回数据库主键才能命中列表项。
 */
function onCompleted(payload: DbSyncCompletedPayload): void {
  const dbId =
    payload.taskId === state.runningTaskId
      ? state.runningTaskDbId
      : payload.taskId;
  const model =
    dbId === null ? undefined : state.tasks.find((task) => task.id === dbId);

  if (model) {
    if (payload.isComple) {
      model.status = payload.status as SyncStatusValue;
    }

    // 写的是 `SelectedTask.LastSyncTime`（而非命中的 model）
    if (payload.status === STATUS_COMPLETED && state.selectedTask) {
      state.selectedTask.lastSyncTime = new Date().toISOString();
    }

    setStatus(
      payload.status === STATUS_COMPLETED
        ? t("pages.databaseSync.msgCompleted", {
            name: payload.taskName || t("pages.databaseSync.defaultTaskName"),
            time: formatNow(),
          })
        : t("pages.databaseSync.msgFailed", {
            msg: renderHostText(
              payload.messageKey,
              payload.messageParams,
              payload.message,
            ),
            time: formatNow(),
          }),
    );
  }

  if (payload.isComple) {
    state.runningTaskId = null;
    state.runningTaskDbId = null;
  }
}

// ---------------------------------------------------------------------------
// 生命周期
// ---------------------------------------------------------------------------

onMounted(async () => {
  unsubscribers = [
    onHostEvent<DbSyncProgressPayload>(
      HostMessageNames.DbSyncProgress,
      (payload) => {
        if (payload) {
          onProgress(payload);
        }
      },
    ),
    onHostEvent<DbSyncCompletedPayload>(
      HostMessageNames.DbSyncCompleted,
      (payload) => {
        if (payload) {
          onCompleted(payload);
        }
      },
    ),
  ];

  await loadTasks();
});

onBeforeUnmount(() => {
  unsubscribers.forEach((unsubscribe) => unsubscribe());
  unsubscribers = [];

  if (nativeBridgeAvailable) {
    // 不释放的话，每次进页面都会累积一个 SQLite 连接池与定时同步循环
    void hostApi.dbSync.reset().catch(() => undefined);
  }
});

/**
 * 同步在跑 → 登记为页面任务：关闭标签页前确认，并先停掉同步再释放连接池。
 *
 * 🔴 顺序不能反：先 reset 再停任务，宿主侧可能已经在拆连接池，停止指令会落空。
 */
usePageTask({
  id: "db-sync",
  label: "pages.databaseSync.taskRunning",
  active: computed(() => state.runningTaskId !== null),
  stop: stopSync,
});
</script>

<template>
  <div class="dbsync-page">
    <!-- 🔴 首屏拉取同步任务列表期间显示骨架屏 -->
    <PageSkeleton v-if="firstLoad" variant="list" :rows="8" />

    <template v-else>
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      :title="t('pages.databaseSync.alertNoHost')"
    />

    <div class="layout">
      <!-- 左列：任务列表 -->
      <aside class="task-pane">
        <div class="toolbar">
          <el-button type="success" size="small" :icon="Plus" @click="addTask">
            {{ t("pages.databaseSync.btnAddTask") }}
          </el-button>
          <el-button
            type="danger"
            size="small"
            :disabled="!canDelete"
            :icon="Delete"
            @click="deleteTask"
          >
            {{ t("pages.databaseSync.btnDelete") }}
          </el-button>
          <el-button type="warning" size="small" :icon="Refresh" @click="loadTasks()">
            {{ t("pages.databaseSync.btnRefresh") }}
          </el-button>
        </div>

        <ul class="task-list yd-zebra">
          <li
            v-for="task in state.tasks"
            :key="task.id"
            class="task-item"
            :class="{ 'is-active': task.id === state.selectedTask?.id }"
            @click="selectTask(task)"
          >
            <div class="task-name">
              {{ task.name || t("pages.databaseSync.defaultTaskName") }}
            </div>
            <div class="task-desc">
              {{ task.description || t("pages.databaseSync.defaultTaskDesc") }}
            </div>
            <div class="task-time">
              {{ t("pages.databaseSync.lastSync")
              }}{{ formatDateTime(task.lastSyncTime) }}
            </div>
          </li>
          <li v-if="state.tasks.length === 0" class="task-empty">
            {{ t("pages.databaseSync.noTasks") }}
          </li>
        </ul>
      </aside>

      <!-- 右列：配置区 -->
      <section class="config-pane">
        <!-- 基本信息 -->
        <el-card class="block" shadow="never">
          <template #header>
            <span class="block-title">{{
              t("pages.databaseSync.sectionBasic")
            }}</span>
          </template>

          <template v-if="state.selectedTask">
            <div class="form-row">
              <span class="form-label">{{
                t("pages.databaseSync.labelTaskName")
              }}</span>
              <el-input
                v-model="state.selectedTask.name"
                class="form-control-wide"
                :placeholder="t('pages.databaseSync.defaultTaskName')"
              />
            </div>

            <div class="form-row">
              <span class="form-label">{{
                t("pages.databaseSync.labelTaskDesc")
              }}</span>
              <el-input
                v-model="state.selectedTask.description"
                class="form-control-wide"
                :placeholder="t('pages.databaseSync.defaultTaskDesc')"
              />
            </div>

            <div class="form-row">
              <span class="form-label">{{
                t("pages.databaseSync.labelSyncMode")
              }}</span>
              <div class="form-control">
                <el-radio-group v-model="state.selectedTask.syncMode">
                  <el-radio
                    v-for="opt in SYNC_MODE_OPTIONS"
                    :key="opt.value"
                    :value="opt.value"
                  >
                    {{ opt.label }}
                  </el-radio>
                </el-radio-group>
                <template v-if="state.selectedTask.syncMode === 1">
                  <el-input-number
                    v-model="state.selectedTask.intervalMinutes"
                    class="interval-input"
                    :min="1"
                    :max="1440"
                    controls-position="right"
                  />
                  <span class="unit">{{
                    t("pages.databaseSync.unitMinutes")
                  }}</span>
                </template>
              </div>
            </div>

            <div class="form-row">
              <span class="form-label">{{
                t("pages.databaseSync.labelSyncContent")
              }}</span>
              <div class="form-control">
                <el-radio-group v-model="state.selectedTask.syncContent">
                  <el-radio
                    v-for="opt in SYNC_CONTENT_OPTIONS"
                    :key="opt.value"
                    :value="opt.value"
                  >
                    {{ opt.label }}
                  </el-radio>
                </el-radio-group>
              </div>
            </div>
          </template>
          <div v-else class="placeholder">
            {{ t("pages.databaseSync.placeholderSelectTask") }}
          </div>
        </el-card>

        <!-- 数据库配置：源 | 目标 -->
        <el-card class="block" shadow="never">
          <template #header>
            <span class="block-title">{{
              t("pages.databaseSync.sectionDbConfig")
            }}</span>
          </template>

          <div v-if="dbColumns.length" class="db-grid">
            <template v-for="(column, index) in dbColumns" :key="column.key">
              <div v-if="index > 0" class="db-divider" />

              <div class="db-column">
                <div class="db-column-title">{{ column.title }}</div>

                <div class="field-grid">
                  <span class="field-label">{{
                    t("pages.databaseSync.labelDbType")
                  }}</span>
                  <el-select
                    v-model="column.config.databaseType"
                    class="field-control"
                  >
                    <el-option
                      v-for="opt in DB_TYPE_OPTIONS"
                      :key="opt.value"
                      :label="opt.label"
                      :value="opt.value"
                    />
                  </el-select>

                  <span class="field-label">{{
                    t("pages.databaseSync.labelServer")
                  }}</span>
                  <el-input
                    v-model="column.config.server"
                    class="field-control"
                  />

                  <span class="field-label">{{
                    t("pages.databaseSync.labelPort")
                  }}</span>
                  <el-input-number
                    v-model="column.config.port"
                    class="field-control"
                    :min="1"
                    :max="65535"
                    controls-position="right"
                  />

                  <span class="field-label">{{
                    t("pages.databaseSync.labelDatabase")
                  }}</span>
                  <el-input
                    v-model="column.config.database"
                    class="field-control"
                  />

                  <span class="field-label">{{
                    t("pages.databaseSync.labelUsername")
                  }}</span>
                  <el-input
                    v-model="column.config.username"
                    class="field-control"
                  />

                  <span class="field-label">{{
                    t("pages.databaseSync.labelPassword")
                  }}</span>
                  <el-input
                    v-model="column.config.password"
                    class="field-control"
                    type="password"
                    show-password
                  />
                </div>

                <div class="db-actions">
                  <el-button
                    type="warning"
                    size="small"
                    :icon="DocumentCopy"
                    @click="pasteSql(column.key)"
                  >
                    {{ t("pages.databaseSync.btnPasteSql") }}
                  </el-button>
                  <el-button
                    type="success"
                    size="small"
                    :disabled="!canTestConnection"
                    :icon="CircleCheck"
                    @click="testConnection(column.key)"
                  >
                    {{ t("pages.databaseSync.btnTestConnection") }}
                  </el-button>
                  <el-button
                    type="primary"
                    size="small"
                    @click="backupDatabase(column.key)"
                  >
                    {{ t("pages.databaseSync.btnBackup") }}
                  </el-button>
                  <el-button
                    type="info"
                    size="small"
                    @click="restoreDatabase(column.key)"
                  >
                    {{ t("pages.databaseSync.btnRestore") }}
                  </el-button>
                </div>
              </div>
            </template>
          </div>
          <div v-else class="placeholder">
            {{ t("pages.databaseSync.placeholderSelectTask") }}
          </div>
        </el-card>

        <!-- 同步进度 -->
        <el-card class="block" shadow="never">
          <template #header>
            <span class="block-title">{{
              t("pages.databaseSync.sectionProgress")
            }}</span>
          </template>

          <div v-if="state.selectedTask" class="ops-row">
            <el-tooltip
              :content="t('pages.databaseSync.tipForceRebuild')"
              placement="top"
            >
              <el-checkbox v-model="state.selectedTask.forceRebuild">
                {{ t("pages.databaseSync.chkForceRebuild") }}
              </el-checkbox>
            </el-tooltip>

            <el-button
              :type="isSyncing ? 'danger' : 'primary'"
              :icon="VideoPause"
              @click="onSyncButton"
            >
              {{
                isSyncing
                  ? t("pages.databaseSync.btnStopSync")
                  : t("pages.databaseSync.btnStartSync")
              }}
            </el-button>
            <el-button type="info" @click="compareDatabases">
              {{ t("pages.databaseSync.btnCompare") }}
            </el-button>
            <el-button type="success" :disabled="!canSave" :icon="DocumentChecked" @click="saveTask">
              {{ t("pages.databaseSync.btnSave") }}
            </el-button>
          </div>

          <div class="status-text">{{ statusText }}</div>

          <el-progress
            class="overall-progress"
            :percentage="state.overallProgress"
            :stroke-width="25"
            :show-text="false"
          />

          <div class="progress-grid">
            <div class="progress-item">
              <span class="progress-label">{{
                t("pages.databaseSync.labelTableProgress")
              }}</span>
              <span>{{ state.completedTables }}/{{ state.totalTables }}</span>
            </div>
            <div class="progress-item">
              <span class="progress-label">{{
                t("pages.databaseSync.labelRowProgress")
              }}</span>
              <span>{{ state.syncedRows }}/{{ state.totalRows }}</span>
            </div>
            <div class="progress-item">
              <span class="progress-label">{{
                t("pages.databaseSync.labelCurrentTable")
              }}</span>
              <span>{{ state.currentTableName }}</span>
            </div>
            <div class="progress-item">
              <span class="progress-label">{{
                t("pages.databaseSync.labelOverallProgress")
              }}</span>
              <span>{{ state.overallProgress.toFixed(2) }}%</span>
            </div>
          </div>
        </el-card>
      </section>
    </div>

    <!-- 差异对比对话框 -->
    <el-dialog
      v-model="state.compare.visible"
      :title="t('pages.databaseSync.dialogCompare')"
      width="820px"
      append-to-body
    >
      <div class="compare-body">
        <div class="compare-row">
          <span class="compare-label">{{
            t("pages.databaseSync.labelSourceDb")
          }}</span>
          <span>{{ state.compare.sourceDatabaseInfo }}</span>
        </div>
        <div class="compare-row">
          <span class="compare-label">{{
            t("pages.databaseSync.labelTargetDb")
          }}</span>
          <span>{{ state.compare.targetDatabaseInfo }}</span>
        </div>
        <div class="compare-row">
          <span class="compare-label">{{
            t("pages.databaseSync.labelDiffSummary")
          }}</span>
          <span>{{ differenceSummaryText }}</span>
        </div>

        <el-divider />

        <div class="compare-subtitle">
          {{ t("pages.databaseSync.compareSubtitle") }}
        </div>
        <el-tree
          class="compare-tree"
          :data="state.compare.tree"
          node-key="key"
          default-expand-all
          :expand-on-click-node="false"
          :props="{ label: 'label', children: 'children' }"
        >
          <template #default="{ data }">
            <span v-if="data.kind === 'table'" class="tree-table-node">
              <span class="tree-strong">{{ data.tableName }}</span>
              <span
                >{{ t("pages.databaseSync.treeStatus") }}
                {{ statusLabel(data.status) }}</span
              >
              <span v-if="diffText(data)"
                >{{ t("pages.databaseSync.treeDiff") }}
                {{ diffText(data) }}</span
              >
            </span>
            <span v-else class="tree-column-node">
              <span class="tree-branch">└─</span>
              <span>{{ data.columnName }}</span>
              <span>{{ statusLabel(data.status) }}</span>
              <span>{{ data.sourceType }} → {{ data.targetType }}</span>
              <span v-if="diffText(data)">{{ diffText(data) }}</span>
            </span>
          </template>
        </el-tree>
      </div>

      <template #footer>
        <el-button @click="state.compare.visible = false">
          {{ t("pages.databaseSync.btnClose") }}
        </el-button>
      </template>
    </el-dialog>
    </template>
  </div>
</template>

<style scoped lang="scss">
.dbsync-page {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.bridge-warning {
  flex: none;
}

.layout {
  display: flex;
  flex: 1;
  gap: 10px;
  min-height: 0;
}

/* ------------------------------- 左列 ------------------------------- */

.task-pane {
  display: flex;
  flex: none;
  flex-direction: column;
  width: 300px;
  min-height: 0;
  background-color: var(--el-fill-color-blank);
  border: 1px solid var(--el-border-color-lighter);
}

.toolbar {
  display: flex;
  flex: none;
  gap: 6px;
  padding: 10px;
}

.toolbar :deep(.el-button + .el-button) {
  margin-left: 0;
}

.task-list {
  flex: 1;
  margin: 0;
  padding: 0 10px 10px 10px;
  overflow-y: auto;
  list-style: none;
}

.task-item {
  padding: 10px;
  border: 1px solid transparent;
  border-bottom-color: var(--el-border-color-lighter);
  border-radius: 4px;
  cursor: pointer;
}

.task-item:hover {
  background: var(--el-fill-color);
}

.task-item.is-active {
  border-color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

.task-name {
  margin-bottom: 5px;
  color: var(--el-text-color-primary);
  font-weight: 700;
  font-size: var(--yd-font-base);
}

.task-desc {
  margin-bottom: 5px;
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
  line-height: 1.4;
  word-break: break-all;
}

.task-time {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.task-empty {
  padding: 16px 10px;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  text-align: center;
}

/* ------------------------------- 右列 ------------------------------- */

.config-pane {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
  min-height: 0;
  overflow-y: auto;
}

.block {
  flex: none;
}

.block :deep(.el-card__body) {
  padding: 12px 14px;
}

.block-title {
  font-weight: 600;
}

.placeholder {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.form-row {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
}

.form-label {
  flex: none;
  width: 72px;
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.form-control {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.form-control-wide {
  flex: 1;
  min-width: 0;
}

.interval-input {
  width: 140px;
}

.unit {
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

/* 数据库配置：源 | 目标 */
.db-grid {
  display: flex;
  gap: 16px;
}

.db-column {
  flex: 1;
  min-width: 0;
}

.db-column-title {
  margin-bottom: 12px;
  font-weight: 700;
  font-size: var(--yd-font-md);
}

.db-divider {
  flex: none;
  width: 1px;
  background: var(--el-border-color-lighter);
}

.field-grid {
  display: grid;
  grid-template-columns: 80px minmax(0, 1fr);
  align-items: center;
  gap: 6px 10px;
}

.field-label {
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.field-control {
  width: 100%;
}

.db-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 14px;
}

.db-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

/* 同步进度 */
.ops-row {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 12px;
}

.status-text {
  margin-bottom: 12px;
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  word-break: break-all;
}

.overall-progress {
  margin-bottom: 12px;
}

.progress-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 6px 16px;
}

.progress-item {
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.progress-label {
  font-weight: 700;
}

/* 差异对比对话框 */
.compare-body {
  max-height: 560px;
  overflow-y: auto;
}

.compare-row {
  display: flex;
  gap: 10px;
  margin-bottom: 8px;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
}

.compare-label {
  flex: none;
  font-weight: 700;
}

.compare-subtitle {
  margin-bottom: 8px;
  font-weight: 600;
}

.compare-tree {
  background: transparent;
}

.tree-table-node {
  display: inline-flex;
  gap: 10px;
  font-size: var(--yd-font-xs);
}

.tree-strong {
  font-weight: 700;
}

.tree-column-node {
  display: inline-flex;
  gap: 10px;
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.tree-branch {
  color: var(--el-text-color-secondary);
}
</style>

