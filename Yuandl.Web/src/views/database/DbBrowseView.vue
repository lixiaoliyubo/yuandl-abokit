<script setup lang="ts">

/**
 * 数据库浏览 / SQL 控制台
 * ----------------------------------------------------------------------------
 * 定位：连接串粘贴即用（自动识别类型），左侧表/视图列表 +
 * 右侧「表数据预览 / 字段结构 / SQL 控制台」三标签。结果可导出 CSV。
 *
 * 🔴 双层安全边界：
 *   1. 默认**只读**（宿主 DatabaseBrowseService.CheckReadOnly 白名单 + 黑名单 + 多语句拒绝）；
 *   2. 需要增删改时，用户必须主动打开顶部「读写模式」并确认二次弹窗；
 *      即使打开，DROP / TRUNCATE / GRANT / REVOKE / 多语句仍被无条件拒绝。
 *   UI 上的提示只是镜像，真正的闸门在宿主，绕不过去。
 * 🔴 结果行数宿主侧截断（默认 500、硬上限 5000），truncated=true 时前端提示。
 * 🔴 SQL 补全：复用项目自带 CodeEditor（CodeMirror 6 + @codemirror/lang-sql），
 *   把已加载的表/字段元数据拼成 `SQLConfig.schema` 注入 —— CodeMirror 的 sql()
 *   原生支持 schema 补全，不需要自己写建议弹层；关键字/表名/字段名一并提示。
 *   schema 用 computed 算出、整体 reconfigure，元数据刷新后补全立刻跟上。
 */
import { ref, reactive, computed, onBeforeUnmount, nextTick } from "vue";
import { ElMessage, ElMessageBox } from "element-plus";
import { dbBrowse } from "@/api/host";
import type { TableBrief, ColumnBrief } from "@/types/host";
import CodeEditor from "@/components/CodeEditor.vue";
import { autocompletion } from "@codemirror/autocomplete";
import type { Extension } from "@codemirror/state";
import type { KeyBinding } from "@codemirror/view";
import { useI18n } from 'vue-i18n'
import { Connection, Expand, Refresh } from '@element-plus/icons-vue'

const { t } = useI18n()
defineOptions({ name: "debugging-db-browse" });

const nativeAvailable = true;

/* ------------------------------ 连接 ------------------------------ */
/** 默认本地 MySQL（用户名/密码都是 root），粘贴即用的场景之外一键连本机 */
const LOCAL_MYSQL =
  "Server=localhost;Port=3306;Database=mysql;Uid=root;Pwd=root;";
const connString = ref(LOCAL_MYSQL);
const connecting = ref(false);
const sessionId = ref("");
const dbType = ref("");
const tableCount = ref(-1);

/** 执行连接。 */
async function doConnect() {
  if (!connString.value.trim()) {
    ElMessage.warning(t('pages.dbBrowse.needConnString'));
    return;
  }
  connecting.value = true;
  try {
    const r = await dbBrowse.connect(connString.value.trim());
    sessionId.value = r.sessionId;
    dbType.value = r.databaseType;
    tableCount.value = r.tableCount;
    ElMessage.success(
      t('pages.dbBrowse.connectSuccess', {
        dbType: r.databaseType,
        tableCount:
          r.tableCount >= 0
            ? t('pages.dbBrowse.connectSuccessTables', { p0: r.tableCount })
            : '',
      }),
    );
    await loadTables();
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e));
  } finally {
    connecting.value = false;
  }
}

/** 执行断开。 */
async function doDisconnect() {
  if (!sessionId.value) return;
  try {
    await dbBrowse.disconnect(sessionId.value);
  } catch {
    /* ignore */
  }
  sessionId.value = "";
  tables.value = [];
  columns.value = [];
  rows.value = [];
  readonlyMode.value = true;
  ElMessage.info(t('pages.dbBrowse.disconnected'));
}

onBeforeUnmount(() => {
  void doDisconnect();
});

/* ------------------------------ 表列表 ------------------------------ */
const tables = ref<TableBrief[]>([]);
const tablesLoading = ref(false);
const tableFilter = ref("");
const selectedTable = ref<TableBrief | null>(null);

const filteredTables = computed(() => {
  const kw = tableFilter.value.trim().toLowerCase();
  if (!kw) return tables.value;
  return tables.value.filter(
    (tbl) =>
      tbl.name.toLowerCase().includes(kw) ||
      tbl.description.toLowerCase().includes(kw),
  );
});

/** 加载数据表。 */
async function loadTables() {
  if (!sessionId.value) return;
  tablesLoading.value = true;
  try {
    const r = await dbBrowse.tables(sessionId.value);
    tables.value = r.tables;
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e));
  } finally {
    tablesLoading.value = false;
  }
}

/** 选取数据表。 */
function pickTable(tbl: TableBrief) {
  selectedTable.value = tbl;
  activeTab.value = "data";
  void previewTable(tbl);
}

/* ------------------------------ 数据预览 / 字段 ------------------------------ */
const activeTab = ref<"data" | "schema" | "query">("data");
const columns = ref<ColumnBrief[]>([]);
const rows = ref<string[][]>([]);
const resultColumns = ref<string[]>([]);
const previewLoading = ref(false);
const previewOffset = ref(0);
const PAGE_SIZE = 200;
const previewTruncated = ref(false);
const previewTotal = ref(-1);
const previewSql = ref("");

/** 返回预览图数据表。 */
async function previewTable(tbl: TableBrief, offset = 0) {
  if (!sessionId.value) return;
  previewLoading.value = true;
  try {
    const r = await dbBrowse.preview(
      sessionId.value,
      tbl.name,
      offset,
      PAGE_SIZE,
    );
    resultColumns.value = r.result.columns;
    rows.value = r.result.rows;
    previewOffset.value = offset;
    previewTruncated.value = r.result.truncated;
    previewTotal.value = r.result.totalRows;
    previewSql.value = r.sql;
    columns.value = [];
    if (offset === 0) void loadColumns(tbl);
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e));
  } finally {
    previewLoading.value = false;
  }
}

/** 加载列。 */
async function loadColumns(tbl: TableBrief) {
  try {
    const r = await dbBrowse.columns(sessionId.value, tbl.name);
    columns.value = r.columns;
    // 同时喂给 SQL 补全缓存：用户打开过哪张表，那张表的字段就能被补全
    columnCache[tbl.name] = r.columns;
  } catch {
    columns.value = [];
  }
}

/* ------------------------------ 读写模式 ------------------------------ */
/**
 * true=只读（默认），false=读写。
 *
 * 🔴 打开读写必须过二次确认：这是唯一可能改到用户真实数据的地方，
 *    一次误点就可能覆盖生产库，弹窗成本远低于事故成本。
 */
const readonlyMode = ref(true);

/** 切换只读的。 */
async function toggleReadonly(next: boolean | string | number) {
  // el-switch 的 model-value 语义：true 表示「读写模式」开启
  const wantWrite = Boolean(next);
  if (!wantWrite) {
    readonlyMode.value = true;
    return;
  }
  try {
    await ElMessageBox.confirm(
      t('pages.dbBrowse.rwModeEntered') +
        t('pages.dbBrowse.destructiveBlocked') +
        t('pages.dbBrowse.currentDbConfirm', { p0: dbType.value }),
      t('pages.dbBrowse.enterRwModeTitle'),
      {
        type: "warning",
        confirmButtonText: t('pages.dbBrowse.confirmRwBtn'),
        cancelButtonText: t('pages.dbBrowse.keepReadOnly'),
      },
    );
    readonlyMode.value = false;
    ElMessage.warning(t('pages.dbBrowse.rwModeEntered'));
  } catch {
    readonlyMode.value = true;
  }
}

/* ------------------------------ SQL 控制台 ------------------------------ */
const querySql = ref("");
const queryLoading = ref(false);
const queryResult = reactive<{
  columns: string[];
  rows: string[][];
  elapsedMs: number;
  truncated: boolean;
  totalRows: number;
  returnedRows: number;
  affectedRows: number;
}>({
  columns: [],
  rows: [],
  elapsedMs: 0,
  truncated: false,
  totalRows: 0,
  returnedRows: 0,
  affectedRows: 0,
});
const queryMaxRows = ref(500);
const queryHistory = ref<string[]>([]);

const isWriteResult = computed(
  () =>
    queryResult.affectedRows > 0 ||
    (queryResult.columns.length === 1 &&
      queryResult.columns[0] === "affectedRows"),
);

const currentTip = computed(() =>
  readonlyMode.value
    ? t('pages.dbBrowse.readonlyNotice')
    : t('pages.dbBrowse.rwWarning'),
);

/** 运行查询参数。 */
async function runQuery() {
  if (!sessionId.value || !querySql.value.trim()) return;
  queryLoading.value = true;
  try {
    const r = await dbBrowse.query(
      sessionId.value,
      querySql.value,
      queryMaxRows.value,
      !readonlyMode.value,
    );
    queryResult.columns = r.columns ?? [];
    queryResult.rows = r.rows ?? [];
    queryResult.elapsedMs = r.elapsedMs ?? 0;
    queryResult.truncated = r.truncated ?? false;
    queryResult.totalRows = r.totalRows ?? 0;
    queryResult.returnedRows = r.returnedRows ?? 0;
    queryResult.affectedRows = r.affectedRows ?? 0;
    if (queryHistory.value[0] !== querySql.value) {
      queryHistory.value.unshift(querySql.value);
      if (queryHistory.value.length > 20) queryHistory.value.pop();
    }
    if (queryResult.affectedRows > 0 || isWriteResult.value) {
      ElMessage.success(t('pages.dbBrowse.execOkRows', { p0: queryResult.affectedRows }));
      void loadTables();
    }
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e));
  } finally {
    queryLoading.value = false;
  }
}

/* ----------------- 快捷输入提示（表名 / 字段名 / 关键字） ----------------- */
/**
 * SQL 编辑器引用：CodeEditor 暴露了 focus / getValue。
 * 执行查询用 Ctrl+Enter，走 `extraKeymap`（排在内置 keymap 之前）。
 */
const sqlEditorRef = ref<InstanceType<typeof CodeEditor> | null>(null);

/** 已知字段缓存：表名 → 字段（表第一次被点开时才去拉，避免连库就拉几百张表的结构） */
const columnCache = reactive<Record<string, ColumnBrief[]>>({});

/** 补全候选：表 + 当前表字段 + 常用关键字 */
const completionItems = computed<
  { label: string; type: string; detail?: string }[]
>(() => {
  const out: { label: string; type: string; detail?: string }[] = [];
  for (const tbl of tables.value) {
    out.push({
      label: tbl.name,
      type: tbl.isView ? "view" : "table",
      detail: tbl.description || undefined,
    });
  }
  // 字段：把所有已缓存表的字段都并进来（去重），并带上所属表名便于区分同名 id
  const seen = new Set<string>();
  for (const [table, cols] of Object.entries(columnCache)) {
    for (const c of cols) {
      const key = `${table}.${c.name}`;
      if (seen.has(key)) continue;
      seen.add(key);
      out.push({
        label: c.name,
        type: "property",
        detail: `${table} · ${c.dataType}${c.description ? " · " + c.description : ""}`,
      });
    }
  }
  return out;
});

const KEYWORD_ITEMS = [
  "SELECT",
  "FROM",
  "WHERE",
  "GROUP BY",
  "ORDER BY",
  "HAVING",
  "LIMIT",
  "OFFSET",
  "JOIN",
  "LEFT JOIN",
  "RIGHT JOIN",
  "INNER JOIN",
  "ON",
  "AS",
  "DISTINCT",
  "INSERT INTO",
  "VALUES",
  "UPDATE",
  "SET",
  "DELETE FROM",
  "REPLACE INTO",
  "CREATE TABLE",
  "ALTER TABLE",
  "RENAME",
  "SHOW TABLES",
  "DESCRIBE",
  "COUNT",
  "SUM",
  "AVG",
  "MAX",
  "MIN",
  "CASE",
  "WHEN",
  "THEN",
  "ELSE",
  "END",
  "AND",
  "OR",
  "NOT",
  "IS NULL",
  "IS NOT NULL",
  "LIKE",
  "IN",
  "BETWEEN",
  "UNION",
  "UNION ALL",
  "WITH",
  "EXPLAIN",
].map((k) => ({ label: k, type: "keyword" }));

/**
 * 补全扩展。
 *
 * 🔴 为什么不直接用 `sql({ schema })`：schema 属于**语言扩展的构造参数**，
 *    只能在 `sql()` 调用时传入；元数据是连库后才异步到手的，那时编辑器已经建好，
 *    想换 schema 就得重建整个语言扩展（会丢撤销栈和光标）。
 *    改成独立的 `autocomplete` 源 —— 与语言解耦，元数据变了只 reconfigure 这一个扩展。
 *
 * override 语义：`{ from: 光标前的词首 }`，让 CodeMirror 只替换当前这个词，
 * 否则补全会把整行都吃掉。
 */
const sqlCompletionExt = computed<Extension>(() => {
  const items = [...completionItems.value, ...KEYWORD_ITEMS];
  return autocompletion({
    override: [
      (ctx) => {
        const word = ctx.matchBefore(/[A-Za-z0-9_$`]+/);
        if (!word || (word.from === word.to && !ctx.explicit)) {
          // 没输入内容时不主动弹（避免一聚焦就一个长长的下拉）
          if (!ctx.explicit) return null;
        }
        const from = word ? word.from : ctx.pos;
        const lower = (word?.text ?? "").toLowerCase();
        const filtered = lower
          ? items.filter((it) => it.label.toLowerCase().includes(lower))
          : items;
        if (filtered.length === 0) return null;
        // 完全等于输入时不提示（避免「输入了 id，下拉里只剩 id」这种无意义弹层）
        const meaningful = filtered.filter(
          (it) => it.label.toLowerCase() !== lower,
        );
        if (meaningful.length === 0) return null;
        return {
          from,
          options: meaningful.slice(0, 50),
          validFor: /^[A-Za-z0-9_$`]*$/,
        };
      },
    ],
  });
});

/** Ctrl/Cmd+Enter 执行（排在内置 keymap 之前） */
const sqlKeymap: KeyBinding[] = [
  {
    key: "Mod-Enter",
    preventDefault: true,
    run: () => {
      void runQuery();
      return true;
    },
  },
];

/* ------------------------------ 快捷模板 ------------------------------ */
/** 快捷插入当前表的 SELECT 语句 */
function useTableTemplate(tbl: TableBrief) {
  activeTab.value = "query";
  querySql.value = `SELECT * FROM ${tbl.name} LIMIT 100`;
  void nextTick(() => sqlEditorRef.value?.focus());
}

/* ------------------------------ 侧栏折叠 ------------------------------ */
/** 左侧表列表折叠开关：小屏 / 想全宽看数据时收起 */
const sideCollapsed = ref(false);

/* ------------------------------ 右键菜单（表行） ------------------------------ */
const menuVisible = ref(false);
const menuX = ref(0);
const menuY = ref(0);
const menuTable = ref<TableBrief | null>(null);

/** 打开数据表菜单。 */
function openTableMenu(event: MouseEvent, tbl: TableBrief) {
  menuTable.value = tbl;
  menuX.value = event.clientX;
  menuY.value = event.clientY;
  menuVisible.value = true;
}
/** 关闭数据表菜单。 */
function closeTableMenu() {
  menuVisible.value = false;
}

/** 点击菜单外 / ESC 关闭 */
function onGlobalPointerDown(event: PointerEvent) {
  const el = event.target as HTMLElement | null;
  if (el?.closest(".dbb-ctx-menu")) return;
  closeTableMenu();
}
/** 响应全局按键事件。 */
function onGlobalKeydown(event: KeyboardEvent) {
  if (event.key === "Escape") closeTableMenu();
}
window.addEventListener("pointerdown", onGlobalPointerDown, true);
window.addEventListener("keydown", onGlobalKeydown);
onBeforeUnmount(() => {
  window.removeEventListener("pointerdown", onGlobalPointerDown, true);
  window.removeEventListener("keydown", onGlobalKeydown);
});

/** 复制文本。 */
async function copyText(text: string, label: string) {
  try {
    await navigator.clipboard.writeText(text);
    ElMessage.success(t('pages.dbBrowse.copiedSuffix', { p0: label }));
  } catch {
    ElMessage.error(t('pages.dbBrowse.copyFailed'));
  }
}

/** 返回菜单动作。 */
async function menuAction(key: string) {
  closeTableMenu();
  const tbl = menuTable.value;
  if (!tbl) return;
  if (key === "select") {
    pickTable(tbl);
    return;
  }
  if (key === "template") {
    useTableTemplate(tbl);
    return;
  }
  if (key === "copyName") {
    await copyText(tbl.name, t('pages.dbBrowse.tableName'));
    return;
  }
  if (key === "create") {
    // 确保字段结构已加载（右键时可能还没点开过这张表）
    let cols = columnCache[tbl.name];
    if (!cols) {
      try {
        const r = await dbBrowse.columns(sessionId.value, tbl.name);
        cols = r.columns;
        columnCache[tbl.name] = r.columns;
      } catch (e) {
        ElMessage.error(
          t('pages.dbBrowse.readSchemaFailed', { p0: e instanceof Error ? e.message : String(e) }),
        );
        return;
      }
    }
    await copyText(buildCreateTable(tbl.name, cols), t('pages.dbBrowse.createTableStmt'));
  }
}

/** 由字段元数据拼 CREATE TABLE（通用 SQL 方言，主键/可空/默认值注释齐全） */
function buildCreateTable(name: string, cols: ColumnBrief[]): string {
  const lines = cols.map((c) => {
    const parts = [`  \`${c.name}\``, c.dataType || "VARCHAR(255)"];
    if (c.isPrimaryKey) parts.push("NOT NULL PRIMARY KEY");
    else parts.push(c.isNullable ? "NULL" : "NOT NULL");
    if (c.description)
      parts.push(`COMMENT '${c.description.replace(/'/g, "''")}'`);
    return parts.join(" ");
  });
  return `CREATE TABLE \`${name}\` (\n${lines.join(",\n")}\n) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;`;
}

/* ------------------------------ 多格式导出 ------------------------------ */
type ExportFormat = "csv" | "json" | "xlsx" | "sql" | "md";

/** 下载文本。 */
function downloadText(text: string, name: string, mime: string) {
  const blob = new Blob([text], { type: mime });
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = name;
  a.click();
  URL.revokeObjectURL(a.href);
}

/** 导出数据。 */
function exportData(
  format: ExportFormat,
  cols: string[],
  data: string[][],
  baseName: string,
) {
  if (cols.length === 0 || data.length === 0) {
    ElMessage.warning(t('pages.dbBrowse.nothingToExport'));
    return;
  }
  const esc = (v: string) =>
    /[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v;
  if (format === "csv") {
    const lines = [cols.map(esc).join(",")];
    for (const row of data) lines.push(row.map(esc).join(","));
    downloadText(
      "\uFEFF" + lines.join("\r\n"),
      `${baseName}.csv`,
      "text/csv;charset=utf-8",
    );
  } else if (format === "json") {
    const arr = data.map((row) =>
      Object.fromEntries(cols.map((c, i) => [c, row[i] ?? null])),
    );
    downloadText(
      JSON.stringify(arr, null, 2),
      `${baseName}.json`,
      "application/json;charset=utf-8",
    );
  } else if (format === "xlsx") {
    // SpreadsheetML 2003：Excel/WPS 双击即开，无需第三方依赖
    const xmlEsc = (v: string) =>
      v.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
    const cell = (v: string) =>
      `<Cell><Data ss:Type="String">${xmlEsc(v)}</Data></Cell>`;
    const rowXml = (cells: string[]) =>
      `<Row>${cells.map(cell).join("")}</Row>`;
    const xml =
      `<?xml version="1.0" encoding="UTF-8"?>\n` +
      `<?mso-application progid="Excel.Sheet"?>\n` +
      `<Workbook xmlns="urn:schemas-microsoft-com:office:spreadsheet" xmlns:ss="urn:schemas-microsoft-com:office:spreadsheet">` +
      `<Worksheet ss:Name="${xmlEsc(baseName.slice(0, 28))}"><Table>` +
      rowXml(cols) +
      data.map(rowXml).join("") +
      `</Table></Worksheet></Workbook>`;
    downloadText("\uFEFF" + xml, `${baseName}.xls`, "application/vnd.ms-excel");
  } else if (format === "sql") {
    const table = baseName.includes("_schema")
      ? baseName.replace("_schema", "")
      : baseName;
    const vals = (v: string) =>
      v === null || v === undefined
        ? "NULL"
        : `'${String(v).replace(/'/g, "''")}'`;
    const insert = data
      .map(
        (row) =>
          `INSERT INTO \`${table}\` (${cols.map((c) => `\`${c}\``).join(", ")}) VALUES (${row.map(vals).join(", ")});`,
      )
      .join("\n");
    downloadText(insert, `${baseName}.sql`, "text/plain;charset=utf-8");
  } else {
    const md = [
      `| ${cols.join(" | ")} |`,
      `| ${cols.map(() => "---").join(" | ")} |`,
      ...data.map(
        (row) =>
          `| ${row.map((v) => (v ?? "").replace(/\|/g, "\\|")).join(" | ")} |`,
      ),
    ].join("\n");
    downloadText(md, `${baseName}.md`, "text/markdown;charset=utf-8");
  }
  ElMessage.success(
    t('pages.dbBrowse.exported', { p0: baseName, p1: format.toUpperCase(), p2: data.length }),
  );
}

/** 导出格式下拉（el-dropdown 的 command 带 format） */
const EXPORT_ITEMS: Array<{ format: ExportFormat; label: string }> = [
  { format: "csv", label: "CSV" },
  { format: "json", label: "JSON" },
  { format: "xlsx", label: "Excel" },
  { format: "sql", label: "SQL INSERT" },
  { format: "md", label: "Markdown" },
];

/** 表数据页导出入口（selectedTable 在模板箭头函数里收窄不了，包一层） */
function exportCurrentTable(f: ExportFormat) {
  const tbl = selectedTable.value;
  if (!tbl) return;
  exportData(f, resultColumns.value, rows.value, tbl.name);
}

/** 字段结构页导出入口 */
function exportSchema(f: ExportFormat) {
  const tbl = selectedTable.value;
  if (!tbl) return;
  exportData(
    f,
    [t('pages.dbBrowse.colField'), t('pages.dbBrowse.colType'), t('pages.dbBrowse.colLength'), t('pages.dbBrowse.primaryKey'), t('pages.dbBrowse.colNullable'), t('pages.dbBrowse.colComment')],
    columns.value.map((c) => [
      c.name,
      c.dataType,
      String(c.length),
      c.isPrimaryKey ? t('pages.dbBrowse.yes') : "",
      c.isNullable ? t('pages.dbBrowse.yes') : "",
      c.description,
    ]),
    tbl.name + "_schema",
  );
}

/** 查询结果导出入口 */
function exportQueryResult(f: ExportFormat) {
  exportData(f, queryResult.columns, queryResult.rows, "query_result");
}
</script>

<template>
  <div class="dbb-page">
    <!-- 连接卡 -->
    <el-card v-if="!sessionId" shadow="never" class="conn-card">
      <template #header>
        <div class="head">
          <span class="title">{{ t('pages.dbBrowse.connectDb') }}</span>
          <span class="hint"
            >{{ t('pages.dbBrowse.connStringHint') }}Lite / Access</span
          >
        </div>
      </template>
      <el-input
        v-model="connString"
        class="mono"
        type="textarea"
        :rows="3"
        :placeholder="t('pages.dbBrowse.connStringPlaceholder')"
        @keydown.ctrl.enter="doConnect"
      />
      <div class="conn-actions">
        <el-button
          type="primary"
          :loading="connecting"
          :disabled="!nativeAvailable"
          :icon="Connection"
          @click="doConnect"
          >{{ t('pages.dbBrowse.connect') }}</el-button
        >
        <el-button
          :loading="connecting"
          :disabled="!nativeAvailable"
          :icon="Connection"
          @click="doConnect"
          >{{ t('pages.dbBrowse.quickConnectLocalMysql') }}</el-button
        >
        <span v-if="!nativeAvailable" class="off-hint">{{ t('pages.dbBrowse.bridgeNotReady') }}</span>
      </div>
      <div class="tip">{{ t('pages.dbBrowse.readonlyDefault') }}{{ t('pages.dbBrowse.openReadWriteMode') }}
      </div>
    </el-card>

    <!-- 已连接 -->
    <div v-else class="workspace">
      <div class="status-bar">
        <div class="left">
          <el-tag type="success" size="small" effect="dark">{{
            dbType
          }}</el-tag>
          <span v-if="tableCount >= 0" class="dim"
            >{{ t('pages.dbBrowse.total') }} {{ tableCount }}{{ t('pages.dbBrowse.tableCount') }}{{ t('pages.dbBrowse.table') }}</span
          >
          <el-divider direction="vertical" />
          <span class="dim">{{ t('pages.dbBrowse.schema') }}</span>
          <el-switch
            :model-value="!readonlyMode"
            size="small"
            inline-prompt
            :active-text="t('pages.dbBrowse.readWrite')"
            :inactive-text="t('pages.dbBrowse.readOnly')"
            :active-color="'var(--el-color-danger)'"
            @update:model-value="toggleReadonly"
          />
        </div>
        <div class="right">
          <el-button size="small" :icon="Expand" @click="sideCollapsed = !sideCollapsed">{{
            sideCollapsed ? t('pages.dbBrowse.expandTableList') : t('pages.dbBrowse.collapseTableList')
          }}</el-button>
          <el-button size="small" :icon="Refresh" @click="loadTables">{{ t('pages.dbBrowse.refreshTables') }}</el-button>
          <el-button size="small" type="danger" plain @click="doDisconnect"
            >{{ t('pages.dbBrowse.disconnect') }}</el-button
          >
        </div>
      </div>

      <div class="split">
        <!-- 左：表列表（可折叠，白底+边框区域） -->
        <div v-show="!sideCollapsed" class="side">
          <el-input
            v-model="tableFilter"
            size="small"
            :placeholder="t('pages.dbBrowse.filterTablePlaceholder')"
            clearable
          />
          <div v-loading="tablesLoading" class="table-list">
            <div
              v-for="(tbl, i) in filteredTables"
              :key="tbl.name"
              class="t-row"
              :class="{
                active: selectedTable?.name === tbl.name,
                odd: i % 2 === 1,
              }"
              @click="pickTable(tbl)"
              @contextmenu.prevent="openTableMenu($event, tbl)"
            >
              <div class="t-main">
                <span class="t-name mono" :title="tbl.name">{{ tbl.name }}</span>
                <span
                  v-if="tbl.description"
                  class="t-desc"
                  :title="tbl.description"
                  >{{ tbl.description }}</span
                >
              </div>
              <el-tag v-if="tbl.isView" size="small" effect="plain" class="v-tag"
                >{{ t('pages.dbBrowse.view') }}</el-tag
              >
              <el-button
                class="t-sql"
                link
                size="small"
                :title="t('pages.dbBrowse.genSelect')"
                @click.stop="useTableTemplate(tbl)"
                >SQL</el-button
              >
            </div>
            <el-empty
              v-if="filteredTables.length === 0 && !tablesLoading"
              :description="t('pages.dbBrowse.noTables')"
              :image-size="50"
            />
          </div>
        </div>

        <!-- 右：三个标签 -->
        <div class="main">
          <el-tabs v-model="activeTab" class="fill-tabs">
            <el-tab-pane :label="t('pages.dbBrowse.tabData')" name="data">
              <template v-if="selectedTable">
                <div class="pane-bar">
                  <span class="t-title mono">{{ selectedTable.name }}</span>
                  <span class="dim">
                    {{ previewTotal >= 0 ? t('pages.dbBrowse.totalRows', { p0: previewTotal }) : "" }}
                    {{ previewTruncated ? t('pages.dbBrowse.truncatedNote') : "" }}
                  </span>
                  <span class="pane-desc" :title="selectedTable.description">{{
                    selectedTable.description
                  }}</span>
                  <span class="grow" />
                  <el-button
                    size="small"
                    :disabled="previewOffset === 0"
                    @click="previewTable(selectedTable, 0)"
                    >{{ t('pages.dbBrowse.firstPage') }}</el-button
                  >
                  <el-button
                    size="small"
                    :disabled="previewOffset === 0"
                    @click="
                      previewTable(
                        selectedTable,
                        Math.max(0, previewOffset - PAGE_SIZE),
                      )
                    "
                    >{{ t('pages.dbBrowse.prevPage') }}</el-button
                  >
                  <el-button
                    size="small"
                    :disabled="previewTruncated || rows.length < PAGE_SIZE"
                    @click="
                      previewTable(selectedTable, previewOffset + PAGE_SIZE)
                    "
                    >{{ t('pages.dbBrowse.nextPage') }}</el-button
                  >
                  <el-dropdown @command="exportCurrentTable">
                    <el-button size="small" type="primary" plain
                      >{{ t('pages.dbBrowse.exportWithArrow') }}</el-button
                    >
                    <template #dropdown>
                      <el-dropdown-menu>
                        <el-dropdown-item
                          v-for="it in EXPORT_ITEMS"
                          :key="it.format"
                          :command="it.format"
                          >{{ it.label }}</el-dropdown-item
                        >
                      </el-dropdown-menu>
                    </template>
                  </el-dropdown>
                </div>
                <div class="table-fill">
                  <el-table
                    v-loading="previewLoading"
                    :data="
                      rows.map((r) =>
                        Object.fromEntries(
                          r.map((v, i) => [resultColumns[i], v]),
                        ),
                      )
                    "
                    size="small"
                    border
                    height="100%"
                  >
                    <el-table-column
                      v-for="c in resultColumns"
                      :key="c"
                      :prop="c"
                      :label="c"
                      min-width="140"
                      show-overflow-tooltip
                    />
                  </el-table>
                </div>
                <div v-if="previewSql" class="sql-dim mono">
                  {{ previewSql }}
                </div>
              </template>
              <el-empty
                v-else
                :description="t('pages.dbBrowse.selectTableHint')"
                :image-size="70"
              />
            </el-tab-pane>

            <el-tab-pane :label="t('pages.dbBrowse.tabSchema')" name="schema">
              <template v-if="selectedTable">
                <div class="pane-bar">
                  <span class="t-title mono">{{ selectedTable.name }}</span>
                  <span class="dim">{{ t('pages.dbBrowse.total') }} {{ columns.length }}{{ t('pages.dbBrowse.fieldCount') }}{{ t('pages.dbBrowse.column') }}</span>
                  <span class="pane-desc" :title="selectedTable.description">{{
                    selectedTable.description
                  }}</span>
                  <span class="grow" />
                  <el-dropdown @command="exportSchema">
                    <el-button
                      size="small"
                      type="primary"
                      plain
                      :disabled="columns.length === 0"
                      >{{ t('pages.dbBrowse.exportWithArrow') }}</el-button
                    >
                    <template #dropdown>
                      <el-dropdown-menu>
                        <el-dropdown-item
                          v-for="it in EXPORT_ITEMS"
                          :key="it.format"
                          :command="it.format"
                          >{{ it.label }}</el-dropdown-item
                        >
                      </el-dropdown-menu>
                    </template>
                  </el-dropdown>
                </div>
                <div class="table-fill">
                  <el-table :data="columns" size="small" border height="100%">
                    <el-table-column prop="name" :label="t('pages.dbBrowse.colField')" min-width="160">
                      <template #default="{ row }">
                        <span class="mono">{{ row.name }}</span>
                        <el-tag
                          v-if="row.isPrimaryKey"
                          size="small"
                          type="warning"
                          effect="plain"
                          class="pk-tag"
                          >PK</el-tag
                        >
                      </template>
                    </el-table-column>
                    <el-table-column prop="dataType" :label="t('pages.dbBrowse.colType')" width="130">
                      <template #default="{ row }"
                        ><span class="mono">{{ row.dataType }}</span></template
                      >
                    </el-table-column>
                    <el-table-column
                      prop="length"
                      :label="t('pages.dbBrowse.colLength')"
                      width="80"
                      align="right"
                    />
                    <el-table-column :label="t('pages.dbBrowse.colNullable')" width="70" align="center">
                      <template #default="{ row }">{{
                        row.isNullable ? "✓" : ""
                      }}</template>
                    </el-table-column>
                    <el-table-column
                      prop="description"
                      :label="t('pages.dbBrowse.colComment')"
                      min-width="180"
                      show-overflow-tooltip
                    >
                      <template #default="{ row }">
                        <span v-if="row.description">{{
                          row.description
                        }}</span>
                        <span v-else class="dash">—</span>
                      </template>
                    </el-table-column>
                  </el-table>
                </div>
              </template>
              <el-empty
                v-else
                :description="t('pages.dbBrowse.selectTableHint')"
                :image-size="70"
              />
            </el-tab-pane>

            <el-tab-pane :label="t('pages.dbBrowse.tabConsole')" name="query">
              <div class="query-pane">
                <div class="sql-wrap">
                  <CodeEditor
                    ref="sqlEditorRef"
                    v-model="querySql"
                    language="sql"
                    :placeholder="t('pages.dbBrowse.sqlPlaceholder')"
                    :extra-extensions="sqlCompletionExt"
                    :extra-keymap="sqlKeymap"
                  />
                </div>
                <div class="query-bar">
                  <el-button
                    type="primary"
                    :loading="queryLoading"
                    @click="runQuery"
                    >{{ t('pages.dbBrowse.execute') }}</el-button
                  >
                  <span class="dim">{{ t('pages.dbBrowse.limit') }}</span>
                  <el-input-number
                    v-model="queryMaxRows"
                    :min="10"
                    :max="5000"
                    :step="100"
                    size="small"
                    controls-position="right"
                    style="width: 110px"
                  />
                  <span class="grow" />
                  <el-dropdown @command="exportQueryResult">
                    <el-button
                      size="small"
                      type="primary"
                      plain
                      :disabled="queryResult.columns.length === 0"
                      >{{ t('pages.dbBrowse.exportWithArrow') }}</el-button
                    >
                    <template #dropdown>
                      <el-dropdown-menu>
                        <el-dropdown-item
                          v-for="it in EXPORT_ITEMS"
                          :key="it.format"
                          :command="it.format"
                          >{{ it.label }}</el-dropdown-item
                        >
                      </el-dropdown-menu>
                    </template>
                  </el-dropdown>
                </div>
                <div class="sql-tip" :class="{ danger: !readonlyMode }">
                  {{ currentTip }}
                </div>
                <template v-if="isWriteResult">
                  <el-alert
                    :title="t('pages.dbBrowse.execOk', { p0: queryResult.affectedRows, p1: queryResult.elapsedMs })"
                    type="success"
                    :closable="false"
                    show-icon
                  />
                </template>
                <template v-else-if="queryResult.columns.length > 0">
                  <div class="query-meta dim">
                    {{ queryResult.returnedRows }}{{ t('pages.dbBrowse.rowCount') }}/
                    {{ queryResult.elapsedMs }} ms
                    {{
                      queryResult.truncated
                        ? t('pages.dbBrowse.overLimit', { p0: queryResult.returnedRows })
                        : ""
                    }}
                  </div>
                  <div class="table-fill">
                    <el-table
                      :data="
                        queryResult.rows.map((r) =>
                          Object.fromEntries(
                            r.map((v, i) => [queryResult.columns[i], v]),
                          ),
                        )
                      "
                      size="small"
                      border
                      height="100%"
                    >
                      <el-table-column
                        v-for="c in queryResult.columns"
                        :key="c"
                        :prop="c"
                        :label="c"
                        min-width="130"
                        show-overflow-tooltip
                      />
                    </el-table>
                  </div>
                </template>
                <div v-if="queryHistory.length > 1" class="history">
                  <span class="dim">{{ t('pages.dbBrowse.recent') }}</span>
                  <el-tag
                    v-for="(h, i) in queryHistory.slice(1, 6)"
                    :key="i"
                    size="small"
                    effect="plain"
                    class="h-tag mono"
                    @click="querySql = h"
                    >{{ h.slice(0, 40) }}{{ h.length > 40 ? "…" : "" }}</el-tag
                  >
                </div>
              </div>
            </el-tab-pane>
          </el-tabs>
        </div>
      </div>
    </div>

    <!-- 表行右键菜单 -->
    <teleport to="body">
      <div
        v-if="menuVisible && menuTable"
        class="dbb-ctx-menu"
        :style="{ left: `${menuX}px`, top: `${menuY}px` }"
        @contextmenu.prevent
      >
        <button type="button" class="ctx-item" @click="menuAction('select')">{{ t('pages.dbBrowse.openTableData') }}
        </button>
        <button type="button" class="ctx-item" @click="menuAction('template')">{{ t('pages.dbBrowse.genSelect') }}
        </button>
        <button type="button" class="ctx-item" @click="menuAction('create')">{{ t('pages.dbBrowse.genCreateTable') }}{{ t('pages.dbBrowse.createTableStmtPart') }}
        </button>
        <button type="button" class="ctx-item" @click="menuAction('copyName')">{{ t('pages.dbBrowse.copyTableName') }}
        </button>
      </div>
    </teleport>
  </div>
</template>

<style scoped lang="scss">
.dbb-page {
  height: 100%;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  min-height: 0;
}
.mono {
  font-family: "Cascadia Mono", Consolas, monospace;
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}
.head .title {
  font-size: var(--yd-font-base);
  font-weight: 600;
  color: var(--el-text-color-primary);
}
.head .hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.conn-actions {
  margin-top: 12px;
  display: flex;
  align-items: center;
  gap: 12px;
}
.off-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-color-danger);
}
.tip {
  margin-top: 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.workspace {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}
.status-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 8px 12px;
  background: var(--el-bg-color);
  border: 1px solid var(--el-border-color-light);
  border-radius: 8px;
  margin-bottom: 8px;
  flex-shrink: 0;
  box-sizing: border-box;
}
.status-bar .left {
  display: flex;
  align-items: center;
  gap: 10px;
}
.dim {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.split {
  flex: 1;
  min-height: 0;
  display: flex;
  gap: 12px;
}
.side {
  width: 280px;
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-height: 0;
  /* 白底 + 边框：把「表列表 / 数据区」两个区域切开 */
  padding: 8px;
  background: var(--el-bg-color);
  border: 1px solid var(--el-border-color-light);
  border-radius: 8px;
  box-sizing: border-box;
}
.table-list {
  flex: 1;
  overflow: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  min-height: 0;
}
.t-row {
  padding: 5px 10px;
  cursor: pointer;
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: var(--yd-font-xs);
}
/* 奇偶行淡背景：一屏几十个表名时，斑马纹能明显降低串行读错的概率 */
.t-row.odd {
  background: var(--el-fill-color-lighter);
}
.t-row:hover {
  background: var(--el-color-primary-light-9);
}
.t-row.active {
  background: var(--el-color-primary-light-8);
  color: var(--el-color-primary);
}
.t-main {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  line-height: 1.3;
}
.t-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.t-desc {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.t-row.active .t-desc {
  color: var(--el-color-primary-light-3);
}
.v-tag {
  flex-shrink: 0;
}
.t-sql {
  flex-shrink: 0;
  opacity: 0;
  transition: opacity 0.15s;
}
.t-row:hover .t-sql,
.t-row.active .t-sql {
  opacity: 1;
}

.main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  flex-direction: column;
  padding: 8px 10px;
  background: var(--el-bg-color);
  border: 1px solid var(--el-border-color-light);
  border-radius: 8px;
  box-sizing: border-box;
}
/* 让 el-tabs 的内容区能撑满剩余高度（el-tabs 默认是块级流式布局） */
.fill-tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}
.fill-tabs :deep(.el-tabs__content) {
  flex: 1;
  min-height: 0;
}
.fill-tabs :deep(.el-tab-pane) {
  height: 100%;
  display: flex;
  flex-direction: column;
  min-height: 0;
}
.table-fill {
  flex: 1;
  min-height: 0;
}
.pane-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
  flex-wrap: wrap;
  flex-shrink: 0;
}
.t-title {
  font-weight: 600;
  color: var(--el-text-color-primary);
}
.pane-desc {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  max-width: 340px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.grow {
  flex: 1;
}
.sql-dim {
  margin-top: 6px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  flex-shrink: 0;
}
.pk-tag {
  margin-left: 6px;
}
.dash {
  color: var(--el-text-color-placeholder);
}
.query-pane {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
}
/* SQL 编辑器：吃掉 query-pane 的剩余高度（不再固定 150px） */
.sql-wrap {
  position: relative;
  flex: 1;
  min-height: 0;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  overflow: hidden;
  display: flex;
  box-sizing: border-box;
}
.sql-wrap:focus-within {
  border-color: var(--el-color-primary);
}
.query-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-shrink: 0;
}
.sql-tip {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  flex-shrink: 0;
}
.sql-tip.danger {
  color: var(--el-color-danger);
}
.query-meta {
  font-size: var(--yd-font-xs);
  flex-shrink: 0;
}
.history {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
  flex-shrink: 0;
}
.h-tag {
  cursor: pointer;
  max-width: 320px;
  overflow: hidden;
  text-overflow: ellipsis;
}
</style>

<style lang="scss">
/* 表行右键菜单 teleport 到 body，全局样式（dbb- 前缀防冲突） */
.dbb-ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 200px;
  padding: 4px;
  border-radius: 6px;
  border: 1px solid var(--el-border-color-light);
  background: var(--el-bg-color-overlay);
  box-shadow: var(--el-box-shadow-light);
  display: flex;
  flex-direction: column;
}

.dbb-ctx-menu .ctx-item {
  appearance: none;
  border: none;
  background: transparent;
  text-align: left;
  padding: 6px 12px;
  border-radius: 4px;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-primary);
  cursor: pointer;
  white-space: nowrap;
}

.dbb-ctx-menu .ctx-item:hover {
  background: var(--el-fill-color);
  color: var(--el-color-primary);
}
</style>
