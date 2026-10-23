<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, reactive } from "vue";
import { ElMessage } from "element-plus";
import { HostCallError, hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent } from "@/api/bridge";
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
  SyncContentValue,
  SyncModeValue,
  SyncStatusValue,
  TableDifferenceDto,
} from "@/types/host";
defineOptions({ name: "debugging-database-sync" });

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

const SYNC_MODE_OPTIONS: Array<{ label: string; value: SyncModeValue }> = [
  { label: "只执行一次", value: 0 },
  { label: "定时同步", value: 1 },
];

const SYNC_CONTENT_OPTIONS: Array<{ label: string; value: SyncContentValue }> =
  [
    { label: "仅表结构", value: 0 },
    { label: "仅数据", value: 1 },
    { label: "表结构和数据", value: 2 },
  ];

/** `SyncStatusEnum` 数值（宿主把枚举写成数字） */
const STATUS_WAITING = 0;
const STATUS_SYNCING = 1;
const STATUS_COMPLETED = 2;

/** 还原对话框的文件过滤器 */
const RESTORE_FILTER =
  "数据库备份文件 (*.sql;*.bak;*.dump;*.db;*.mdb;*.accdb)|*.sql;*.bak;*.dump;*.db;*.mdb;*.accdb|所有文件 (*.*)|*.*";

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
  differenceSummary: string;
  /** el-tree 需要的 `{ label, children }` 形态，另带渲染用的明细字段 */
  tree: unknown[];
}

const state = reactive({
  tasks: [] as DatabaseSyncConfigDto[],
  selectedTask: null as DatabaseSyncConfigDto | null,
  /** 状态栏初始值 */
  statusMessage: "就绪",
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
    differenceSummary: "",
    tree: [],
  } as CompareState,
});

let unsubscribers: Array<() => void> = [];

const isSyncing = computed(() => state.selectedTask?.status === STATUS_SYNCING);
const canDelete = computed(
  () => !!state.selectedTask && state.selectedTask.id > 0,
);
const canSave = computed(() => !!(state.selectedTask?.name ?? "").trim());
const canTestConnection = computed(
  () => !state.isTestingConnection && !!state.selectedTask,
);

const dbColumns = computed<DbColumn[]>(() => {
  const task = state.selectedTask;
  if (!task) {
    return [];
  }

  return [
    { key: "source", title: "源数据库", config: task.sourceDatabase },
    { key: "target", title: "目标数据库", config: task.targetDatabase },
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

function errorText(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause);
}

/** 取路径文件名 */
function fileName(path: string): string {
  const parts = path.split(/[\\/]/);
  return parts[parts.length - 1] || path;
}

/** 统一把宿主失败展示出来（带的是宿主侧原始异常消息，不含本页话术） */
function showError(cause: unknown): void {
  ElMessage.error(errorText(cause));
}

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
  if (!nativeBridgeAvailable) {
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
    showError(cause);
  }
}

async function addTask(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning("宿主桥接不可用");
    return;
  }

  try {
    const result = await hostApi.dbSync.addTask();
    // 插入成功即入列表并选中（不重新加载）
    state.tasks.push(result.task);
    state.selectedTask = result.task;
  } catch (cause) {
    showError(cause);
  }
}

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
    showError(cause);
  }
}

async function saveTask(): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || !canSave.value) {
    return;
  }

  try {
    const result = await hostApi.dbSync.saveTask(task);
    state.statusMessage = "保存成功";
    await loadTasks(result.id);
  } catch (cause) {
    // 只改状态栏文案（不弹窗）
    state.statusMessage = `保存失败：${errorText(cause)}`;
  }
}

// ---------------------------------------------------------------------------
// 连接测试 / 连接字符串解析
// ---------------------------------------------------------------------------

/** 备份、还原用「源 / 目标」，测试连接用「源数据库 / 目标数据库」 */
function shortDbName(which: "source" | "target"): string {
  return which === "source" ? "源" : "目标";
}

function pickConfig(
  task: DatabaseSyncConfigDto,
  which: "source" | "target",
): DatabaseConnectionConfigDto {
  return which === "source" ? task.sourceDatabase : task.targetDatabase;
}

async function testConnection(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || !canTestConnection.value) {
    return;
  }

  const config = pickConfig(task, which);
  const dbName = `${shortDbName(which)}数据库`;

  state.isTestingConnection = true;
  state.statusMessage = `正在测试${dbName}连接...`;

  try {
    const result = await hostApi.dbSync.testConnection(config);
    if (result.ok) {
      state.statusMessage = `${dbName} 连接成功`;
    } else if (result.timedOut) {
      // 宿主只回超时秒数，话术由本页拼
      state.statusMessage = `${dbName} 连接超时（超过 ${result.timeoutSeconds.toFixed(0)} 秒），请检查地址、端口与网络`;
    } else {
      state.statusMessage = `${dbName} 连接失败`;
    }
  } catch (cause) {
    state.statusMessage = `${dbName} 连接失败：${errorText(cause)}`;
  } finally {
    state.isTestingConnection = false;
  }
}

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

    state.statusMessage = "已成功解析数据库连接字符串";
  } catch (cause) {
    state.statusMessage = `解析连接字符串失败：${errorText(cause)}`;
  }
}

// ---------------------------------------------------------------------------
// 备份 / 还原
// ---------------------------------------------------------------------------

async function backupDatabase(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!task) {
    state.statusMessage = "请先选择一个同步任务";
    return;
  }

  if (!nativeBridgeAvailable || !fileBridgeAvailable) {
    ElMessage.warning("宿主桥接不可用");
    return;
  }

  const dbName = shortDbName(which);

  try {
    // 初始目录取「文档」
    const picked = await hostApi.file.pickFolder({
      title: "选择备份文件保存目录",
      initialDirectory: await resolveDocumentsFolder(),
    });
    if (picked.canceled || !picked.path) {
      state.statusMessage = "已取消备份操作";
      return;
    }

    state.statusMessage = `正在备份${dbName}数据库到：${picked.path}`;
    const result = await hostApi.dbSync.backup(
      pickConfig(task, which),
      picked.path,
    );
    state.statusMessage = `${dbName}数据库备份成功：${result.filePath}`;
  } catch (cause) {
    state.statusMessage = `${dbName}数据库备份失败：${errorText(cause)}`;
  }
}

async function restoreDatabase(which: "source" | "target"): Promise<void> {
  const task = state.selectedTask;
  if (!task) {
    state.statusMessage = "请先选择一个同步任务";
    return;
  }

  if (!nativeBridgeAvailable || !fileBridgeAvailable) {
    ElMessage.warning("宿主桥接不可用");
    return;
  }

  const dbName = shortDbName(which);

  try {
    const picked = await hostApi.file.pickOpen({
      title: "选择数据库备份文件",
      filter: RESTORE_FILTER,
    });
    if (picked.canceled || picked.paths.length === 0) {
      state.statusMessage = "已取消还原操作";
      return;
    }

    const backupFilePath = picked.paths[0];
    state.statusMessage = `正在还原${dbName}数据库：${fileName(backupFilePath)}`;
    await hostApi.dbSync.restore(pickConfig(task, which), backupFilePath);
    state.statusMessage = `${dbName}数据库还原成功`;
  } catch (cause) {
    state.statusMessage = `${dbName}数据库还原失败：${errorText(cause)}`;
  }
}

// ---------------------------------------------------------------------------
// 差异对比
// ---------------------------------------------------------------------------

/**
 * 表/列差异 → el-tree 数据。
 *
 * 表节点展开后挂各列差异，列节点前缀「└─ 」。
 */
function toTreeData(tables: TableDifferenceDto[]): unknown[] {
  return tables.map((table, tableIndex) => ({
    key: `t-${tableIndex}-${table.tableName}`,
    kind: "table",
    label: `${table.tableName} 状态: ${table.status} 差异: ${table.differenceDetails}`,
    tableName: table.tableName,
    status: table.status,
    differenceDetails: table.differenceDetails,
    children: (table.columnDifferences ?? []).map(
      (column: ColumnDifferenceDto, columnIndex: number) => ({
        key: `c-${tableIndex}-${columnIndex}-${column.columnName}`,
        kind: "column",
        label: `${column.columnName} ${column.status} ${column.sourceType} → ${column.targetType} ${column.differenceDetails}`,
        columnName: column.columnName,
        status: column.status,
        sourceType: column.sourceType,
        targetType: column.targetType,
        differenceDetails: column.differenceDetails,
      }),
    ),
  }));
}

function applyComparison(result: ComparisonResultDto): void {
  state.compare.sourceDatabaseInfo = result.sourceDatabaseInfo;
  state.compare.targetDatabaseInfo = result.targetDatabaseInfo;
  state.compare.differenceSummary = result.differenceSummary;
  state.compare.tree = toTreeData(result.tableDifferences ?? []);
}

async function compareDatabases(): Promise<void> {
  const task = state.selectedTask;
  if (!task) {
    state.statusMessage = "请先选择一个同步任务";
    return;
  }

  if (!nativeBridgeAvailable) {
    ElMessage.warning("宿主桥接不可用");
    return;
  }

  state.statusMessage = "正在对比数据库差异...";
  state.compare.tree = [];

  try {
    const result = await hostApi.dbSync.compare(
      task.sourceDatabase,
      task.targetDatabase,
    );
    applyComparison(result);
    state.compare.visible = true;
    state.statusMessage = "数据库差异对比完成";
  } catch (cause) {
    // 宿主把两种连接失败拆成不同错误码
    if (cause instanceof HostCallError && cause.code === "SourceUnreachable") {
      state.statusMessage = "源数据库连接失败";
    } else if (
      cause instanceof HostCallError &&
      cause.code === "TargetUnreachable"
    ) {
      state.statusMessage = "目标数据库连接失败";
    } else {
      state.statusMessage = `数据库差异对比失败：${errorText(cause)}`;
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
  state.statusMessage =
    task.syncMode === 1
      ? `已启动定时同步，间隔 ${task.intervalMinutes} 分钟`
      : "正在同步...";

  try {
    const result = await hostApi.dbSync.startSync(task);
    state.runningTaskId = result.taskId;
    state.runningTaskDbId = task.id;
  } catch (cause) {
    // 失败时回滚状态并提示
    task.status = STATUS_WAITING;
    state.statusMessage = `启动同步失败：${errorText(cause)}`;
    showError(cause);
  }
}

async function stopSync(): Promise<void> {
  const task = state.selectedTask;
  if (!nativeBridgeAvailable || !task || state.runningTaskId === null) {
    return;
  }

  try {
    await hostApi.dbSync.stopSync(state.runningTaskId);
  } catch (cause) {
    showError(cause);
    return;
  }

  // 停止后的状态写成 `Completed`
  task.status = STATUS_COMPLETED;
  state.statusMessage = task.syncMode === 1 ? "定时同步已停止" : "同步已停止";
}

function onSyncButton(): void {
  void (isSyncing.value ? stopSync() : startSync());
}

/**
 * 进度回推。
 *
 * **不区分任务**：任何在跑的任务的进度都直接刷到界面上。
 */
function onProgress(payload: DbSyncProgressPayload): void {
  state.overallProgress = payload.overallProgress;
  state.totalTables = payload.totalTables;
  state.completedTables = payload.completedTables;
  state.totalRows = payload.totalRows;
  state.syncedRows = payload.syncedRows;
  state.currentTableName = payload.currentTableName ?? "";
  // `Message` 为空时直接落空串到状态栏
  state.statusMessage = payload.message ?? "";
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

    state.statusMessage =
      payload.status === STATUS_COMPLETED
        ? `同步完成：${payload.taskName},时间：${formatNow()}`
        : `同步失败：${payload.message},时间：${formatNow()}`;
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
</script>

<template>
  <div class="dbsync-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      title="宿主桥接不可用：数据库同步需在桌面宿主中运行"
    />

    <div class="layout">
      <!-- 左列：任务列表 -->
      <aside class="task-pane">
        <div class="toolbar">
          <el-button type="success" size="small" @click="addTask"
            >添加任务</el-button
          >
          <el-button
            type="danger"
            size="small"
            :disabled="!canDelete"
            @click="deleteTask"
          >
            删除
          </el-button>
          <el-button type="warning" size="small" @click="loadTasks()"
            >刷新</el-button
          >
        </div>

        <ul class="task-list yd-zebra">
          <li
            v-for="task in state.tasks"
            :key="task.id"
            class="task-item"
            :class="{ 'is-active': task.id === state.selectedTask?.id }"
            @click="selectTask(task)"
          >
            <div class="task-name">{{ task.name }}</div>
            <div class="task-desc">{{ task.description }}</div>
            <div class="task-time">
              上次同步：{{ formatDateTime(task.lastSyncTime) }}
            </div>
          </li>
          <li v-if="state.tasks.length === 0" class="task-empty">
            暂无同步任务
          </li>
        </ul>
      </aside>

      <!-- 右列：配置区 -->
      <section class="config-pane">
        <!-- 基本信息 -->
        <el-card class="block" shadow="never">
          <template #header><span class="block-title">基本信息</span></template>

          <template v-if="state.selectedTask">
            <div class="form-row">
              <span class="form-label">任务名称:</span>
              <el-input
                v-model="state.selectedTask.name"
                class="form-control-wide"
              />
            </div>

            <div class="form-row">
              <span class="form-label">任务描述:</span>
              <el-input
                v-model="state.selectedTask.description"
                class="form-control-wide"
              />
            </div>

            <div class="form-row">
              <span class="form-label">同步模式:</span>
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
                  <span class="unit">分钟</span>
                </template>
              </div>
            </div>

            <div class="form-row">
              <span class="form-label">同步内容:</span>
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
          <div v-else class="placeholder">请在左侧选择一个同步任务</div>
        </el-card>

        <!-- 数据库配置：源 | 目标 -->
        <el-card class="block" shadow="never">
          <template #header
            ><span class="block-title">数据库配置</span></template
          >

          <div v-if="dbColumns.length" class="db-grid">
            <template v-for="(column, index) in dbColumns" :key="column.key">
              <div v-if="index > 0" class="db-divider" />

              <div class="db-column">
                <div class="db-column-title">{{ column.title }}</div>

                <div class="field-grid">
                  <span class="field-label">数据库类型:</span>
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

                  <span class="field-label">服务器:</span>
                  <el-input
                    v-model="column.config.server"
                    class="field-control"
                  />

                  <span class="field-label">端口:</span>
                  <el-input-number
                    v-model="column.config.port"
                    class="field-control"
                    :min="1"
                    :max="65535"
                    controls-position="right"
                  />

                  <span class="field-label">数据库:</span>
                  <el-input
                    v-model="column.config.database"
                    class="field-control"
                  />

                  <span class="field-label">用户名:</span>
                  <el-input
                    v-model="column.config.username"
                    class="field-control"
                  />

                  <span class="field-label">密码:</span>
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
                    @click="pasteSql(column.key)"
                  >
                    粘贴 SQL
                  </el-button>
                  <el-button
                    type="success"
                    size="small"
                    :disabled="!canTestConnection"
                    @click="testConnection(column.key)"
                  >
                    测试连接
                  </el-button>
                  <el-button
                    type="primary"
                    size="small"
                    @click="backupDatabase(column.key)"
                  >
                    备份
                  </el-button>
                  <el-button
                    type="info"
                    size="small"
                    @click="restoreDatabase(column.key)"
                  >
                    还原
                  </el-button>
                </div>
              </div>
            </template>
          </div>
          <div v-else class="placeholder">请在左侧选择一个同步任务</div>
        </el-card>

        <!-- 同步进度 -->
        <el-card class="block" shadow="never">
          <template #header><span class="block-title">同步进度</span></template>

          <div v-if="state.selectedTask" class="ops-row">
            <el-tooltip content="勾选后删除目标表并重新创建" placement="top">
              <el-checkbox v-model="state.selectedTask.forceRebuild"
                >强制重建</el-checkbox
              >
            </el-tooltip>

            <el-button
              :type="isSyncing ? 'danger' : 'primary'"
              @click="onSyncButton"
            >
              {{ isSyncing ? "停止同步" : "开始同步" }}
            </el-button>
            <el-button type="info" @click="compareDatabases"
              >对比差异</el-button
            >
            <el-button type="success" :disabled="!canSave" @click="saveTask"
              >保存</el-button
            >
          </div>

          <div class="status-text">{{ state.statusMessage }}</div>

          <el-progress
            class="overall-progress"
            :percentage="state.overallProgress"
            :stroke-width="25"
            :show-text="false"
          />

          <div class="progress-grid">
            <div class="progress-item">
              <span class="progress-label">表进度：</span>
              <span>{{ state.completedTables }}/{{ state.totalTables }}</span>
            </div>
            <div class="progress-item">
              <span class="progress-label">行进度：</span>
              <span>{{ state.syncedRows }}/{{ state.totalRows }}</span>
            </div>
            <div class="progress-item">
              <span class="progress-label">当前表：</span>
              <span>{{ state.currentTableName }}</span>
            </div>
            <div class="progress-item">
              <span class="progress-label">总体进度：</span>
              <span>{{ state.overallProgress.toFixed(2) }}%</span>
            </div>
          </div>
        </el-card>
      </section>
    </div>

    <!-- 差异对比对话框 -->
    <el-dialog
      v-model="state.compare.visible"
      title="数据库差异对比"
      width="820px"
      append-to-body
    >
      <div class="compare-body">
        <div class="compare-row">
          <span class="compare-label">源数据库：</span>
          <span>{{ state.compare.sourceDatabaseInfo }}</span>
        </div>
        <div class="compare-row">
          <span class="compare-label">目标数据库：</span>
          <span>{{ state.compare.targetDatabaseInfo }}</span>
        </div>
        <div class="compare-row">
          <span class="compare-label">差异统计：</span>
          <span>{{ state.compare.differenceSummary }}</span>
        </div>

        <el-divider />

        <div class="compare-subtitle">数据库差异</div>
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
              <span>状态: {{ data.status }}</span>
              <span>差异: {{ data.differenceDetails }}</span>
            </span>
            <span v-else class="tree-column-node">
              <span class="tree-branch">└─</span>
              <span>{{ data.columnName }}</span>
              <span>{{ data.status }}</span>
              <span>{{ data.sourceType }} → {{ data.targetType }}</span>
              <span>{{ data.differenceDetails }}</span>
            </span>
          </template>
        </el-tree>
      </div>

      <template #footer>
        <el-button @click="state.compare.visible = false">关闭</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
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
  font-size: 14px;
}

.task-desc {
  margin-bottom: 5px;
  color: var(--el-text-color-regular);
  font-size: 12px;
  line-height: 1.4;
  word-break: break-all;
}

.task-time {
  color: var(--el-text-color-secondary);
  font-size: 11px;
}

.task-empty {
  padding: 16px 10px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 16px;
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 13px;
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
  font-size: 13px;
}

.tree-strong {
  font-weight: 700;
}

.tree-column-node {
  display: inline-flex;
  gap: 10px;
  color: var(--el-text-color-regular);
  font-size: 13px;
}

.tree-branch {
  color: var(--el-text-color-secondary);
}
</style>

