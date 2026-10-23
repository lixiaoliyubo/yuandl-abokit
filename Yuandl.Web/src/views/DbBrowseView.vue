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
import { ref, reactive, computed, onBeforeUnmount, nextTick } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { dbBrowse } from '@/api/host'
import type { TableBrief, ColumnBrief } from '@/types/host'
import CodeEditor from '@/components/CodeEditor.vue'
import { autocompletion } from '@codemirror/autocomplete'
import type { Extension } from '@codemirror/state'
import type { KeyBinding } from '@codemirror/view'

const nativeAvailable = true

/* ------------------------------ 连接 ------------------------------ */
const connString = ref('')
const connecting = ref(false)
const sessionId = ref('')
const dbType = ref('')
const tableCount = ref(-1)

async function doConnect() {
  if (!connString.value.trim()) {
    ElMessage.warning('请粘贴连接字符串')
    return
  }
  connecting.value = true
  try {
    const r = await dbBrowse.connect(connString.value.trim())
    sessionId.value = r.sessionId
    dbType.value = r.databaseType
    tableCount.value = r.tableCount
    ElMessage.success(`连接成功（${r.databaseType}${r.tableCount >= 0 ? `，${r.tableCount} 张表` : ''}）`)
    await loadTables()
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e))
  } finally {
    connecting.value = false
  }
}

async function doDisconnect() {
  if (!sessionId.value) return
  try {
    await dbBrowse.disconnect(sessionId.value)
  } catch {
    /* ignore */
  }
  sessionId.value = ''
  tables.value = []
  columns.value = []
  rows.value = []
  readonlyMode.value = true
  ElMessage.info('已断开')
}

onBeforeUnmount(() => {
  void doDisconnect()
})

/* ------------------------------ 表列表 ------------------------------ */
const tables = ref<TableBrief[]>([])
const tablesLoading = ref(false)
const tableFilter = ref('')
const selectedTable = ref<TableBrief | null>(null)

const filteredTables = computed(() => {
  const kw = tableFilter.value.trim().toLowerCase()
  if (!kw) return tables.value
  return tables.value.filter(
    (t) => t.name.toLowerCase().includes(kw) || t.description.toLowerCase().includes(kw),
  )
})

async function loadTables() {
  if (!sessionId.value) return
  tablesLoading.value = true
  try {
    const r = await dbBrowse.tables(sessionId.value)
    tables.value = r.tables
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e))
  } finally {
    tablesLoading.value = false
  }
}

function pickTable(t: TableBrief) {
  selectedTable.value = t
  activeTab.value = 'data'
  void previewTable(t)
}

/* ------------------------------ 数据预览 / 字段 ------------------------------ */
const activeTab = ref<'data' | 'schema' | 'query'>('data')
const columns = ref<ColumnBrief[]>([])
const rows = ref<string[][]>([])
const resultColumns = ref<string[]>([])
const previewLoading = ref(false)
const previewOffset = ref(0)
const PAGE_SIZE = 200
const previewTruncated = ref(false)
const previewTotal = ref(-1)
const previewSql = ref('')

async function previewTable(t: TableBrief, offset = 0) {
  if (!sessionId.value) return
  previewLoading.value = true
  try {
    const r = await dbBrowse.preview(sessionId.value, t.name, offset, PAGE_SIZE)
    resultColumns.value = r.result.columns
    rows.value = r.result.rows
    previewOffset.value = offset
    previewTruncated.value = r.result.truncated
    previewTotal.value = r.result.totalRows
    previewSql.value = r.sql
    columns.value = []
    if (offset === 0) void loadColumns(t)
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e))
  } finally {
    previewLoading.value = false
  }
}

async function loadColumns(t: TableBrief) {
  try {
    const r = await dbBrowse.columns(sessionId.value, t.name)
    columns.value = r.columns
    // 同时喂给 SQL 补全缓存：用户打开过哪张表，那张表的字段就能被补全
    columnCache[t.name] = r.columns
  } catch {
    columns.value = []
  }
}

/* ------------------------------ 读写模式 ------------------------------ */
/**
 * true=只读（默认），false=读写。
 *
 * 🔴 打开读写必须过二次确认：这是唯一可能改到用户真实数据的地方，
 *    一次误点就可能覆盖生产库，弹窗成本远低于事故成本。
 */
const readonlyMode = ref(true)

async function toggleReadonly(next: boolean | string | number) {
  // el-switch 的 model-value 语义：true 表示「读写模式」开启
  const wantWrite = Boolean(next)
  if (!wantWrite) {
    readonlyMode.value = true
    return
  }
  try {
    await ElMessageBox.confirm(
      `即将进入读写模式，可以对数据库执行 INSERT / UPDATE / DELETE / CREATE / ALTER。\n`
      + `DROP / TRUNCATE / GRANT / 多语句等毁灭级操作仍会被拒绝。\n\n`
      + `当前库：${dbType.value}\n请确认这不是生产环境，或已做好备份。`,
      '开启读写模式',
      { type: 'warning', confirmButtonText: '我确认，开启读写', cancelButtonText: '还是只读吧' },
    )
    readonlyMode.value = false
    ElMessage.warning('已进入读写模式，写操作会立即生效')
  } catch {
    readonlyMode.value = true
  }
}

/* ------------------------------ SQL 控制台 ------------------------------ */
const querySql = ref('')
const queryLoading = ref(false)
const queryResult = reactive<{
  columns: string[]
  rows: string[][]
  elapsedMs: number
  truncated: boolean
  totalRows: number
  returnedRows: number
  affectedRows: number
}>({
  columns: [], rows: [], elapsedMs: 0, truncated: false, totalRows: 0, returnedRows: 0, affectedRows: 0,
})
const queryMaxRows = ref(500)
const queryHistory = ref<string[]>([])

const isWriteResult = computed(() => queryResult.affectedRows > 0 || queryResult.columns.length === 1 && queryResult.columns[0] === 'affectedRows')

const currentTip = computed(() =>
  readonlyMode.value
    ? '只读模式：仅允许 SELECT / WITH / SHOW / DESCRIBE / EXPLAIN，写操作会被宿主拒绝。'
    : '⚠ 读写模式：INSERT / UPDATE / DELETE / CREATE / ALTER 会立即生效；DROP / TRUNCATE / GRANT 仍被拒绝。',
)

async function runQuery() {
  if (!sessionId.value || !querySql.value.trim()) return
  queryLoading.value = true
  try {
    const r = await dbBrowse.query(sessionId.value, querySql.value, queryMaxRows.value, !readonlyMode.value)
    queryResult.columns = r.columns ?? []
    queryResult.rows = r.rows ?? []
    queryResult.elapsedMs = r.elapsedMs ?? 0
    queryResult.truncated = r.truncated ?? false
    queryResult.totalRows = r.totalRows ?? 0
    queryResult.returnedRows = r.returnedRows ?? 0
    queryResult.affectedRows = r.affectedRows ?? 0
    if (queryHistory.value[0] !== querySql.value) {
      queryHistory.value.unshift(querySql.value)
      if (queryHistory.value.length > 20) queryHistory.value.pop()
    }
    if (queryResult.affectedRows > 0 || isWriteResult.value) {
      ElMessage.success(`执行成功，影响 ${queryResult.affectedRows} 行`)
      void loadTables()
    }
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e))
  } finally {
    queryLoading.value = false
  }
}

/* ----------------- 快捷输入提示（表名 / 字段名 / 关键字） ----------------- */
/**
 * SQL 编辑器引用：CodeEditor 暴露了 focus / getValue。
 * 执行查询用 Ctrl+Enter，走 `extraKeymap`（排在内置 keymap 之前）。
 */
const sqlEditorRef = ref<InstanceType<typeof CodeEditor> | null>(null)

/** 已知字段缓存：表名 → 字段（表第一次被点开时才去拉，避免连库就拉几百张表的结构） */
const columnCache = reactive<Record<string, ColumnBrief[]>>({})

/** 补全候选：表 + 当前表字段 + 常用关键字 */
const completionItems = computed<{ label: string; type: string; detail?: string }[]>(() => {
  const out: { label: string; type: string; detail?: string }[] = []
  for (const t of tables.value) {
    out.push({ label: t.name, type: t.isView ? 'view' : 'table', detail: t.description || undefined })
  }
  // 字段：把所有已缓存表的字段都并进来（去重），并带上所属表名便于区分同名 id
  const seen = new Set<string>()
  for (const [table, cols] of Object.entries(columnCache)) {
    for (const c of cols) {
      const key = `${table}.${c.name}`
      if (seen.has(key)) continue
      seen.add(key)
      out.push({ label: c.name, type: 'property', detail: `${table} · ${c.dataType}${c.description ? ' · ' + c.description : ''}` })
    }
  }
  return out
})

const KEYWORD_ITEMS = [
  'SELECT', 'FROM', 'WHERE', 'GROUP BY', 'ORDER BY', 'HAVING', 'LIMIT', 'OFFSET',
  'JOIN', 'LEFT JOIN', 'RIGHT JOIN', 'INNER JOIN', 'ON', 'AS', 'DISTINCT',
  'INSERT INTO', 'VALUES', 'UPDATE', 'SET', 'DELETE FROM', 'REPLACE INTO',
  'CREATE TABLE', 'ALTER TABLE', 'RENAME', 'SHOW TABLES', 'DESCRIBE',
  'COUNT', 'SUM', 'AVG', 'MAX', 'MIN', 'CASE', 'WHEN', 'THEN', 'ELSE', 'END',
  'AND', 'OR', 'NOT', 'IS NULL', 'IS NOT NULL', 'LIKE', 'IN', 'BETWEEN',
  'UNION', 'UNION ALL', 'WITH', 'EXPLAIN',
].map((k) => ({ label: k, type: 'keyword' }))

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
  const items = [...completionItems.value, ...KEYWORD_ITEMS]
  return autocompletion({
    override: [
      (ctx) => {
        const word = ctx.matchBefore(/[A-Za-z0-9_$`]+/)
        if (!word || (word.from === word.to && !ctx.explicit)) {
          // 没输入内容时不主动弹（避免一聚焦就一个长长的下拉）
          if (!ctx.explicit) return null
        }
        const from = word ? word.from : ctx.pos
        const lower = (word?.text ?? '').toLowerCase()
        const filtered = lower
          ? items.filter((it) => it.label.toLowerCase().includes(lower))
          : items
        if (filtered.length === 0) return null
        // 完全等于输入时不提示（避免「输入了 id，下拉里只剩 id」这种无意义弹层）
        const meaningful = filtered.filter((it) => it.label.toLowerCase() !== lower)
        if (meaningful.length === 0) return null
        return {
          from,
          options: meaningful.slice(0, 50),
          validFor: /^[A-Za-z0-9_$`]*$/,
        }
      },
    ],
  })
})

/** Ctrl/Cmd+Enter 执行（排在内置 keymap 之前） */
const sqlKeymap: KeyBinding[] = [
  {
    key: 'Mod-Enter',
    preventDefault: true,
    run: () => {
      void runQuery()
      return true
    },
  },
]

/* ------------------------------ CSV 导出 ------------------------------ */
function exportCsv(cols: string[], data: string[][], name: string) {
  if (cols.length === 0) {
    ElMessage.warning('没有可导出的数据')
    return
  }
  const esc = (v: string) => (/[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v)
  const lines = [cols.map(esc).join(',')]
  for (const row of data) lines.push(row.map(esc).join(','))
  // BOM：让 Excel 正确识别 UTF-8
  const blob = new Blob(['\uFEFF' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = name.endsWith('.csv') ? name : name + '.csv'
  a.click()
  URL.revokeObjectURL(a.href)
}

/** 快捷插入当前表的 SELECT 语句 */
function useTableTemplate(t: TableBrief) {
  activeTab.value = 'query'
  querySql.value = `SELECT * FROM ${t.name} LIMIT 100`
  void nextTick(() => sqlEditorRef.value?.focus())
}
</script>

<template>
  <div class="dbb-page">
    <!-- 连接卡 -->
    <el-card v-if="!sessionId" shadow="never" class="conn-card">
      <template #header>
        <div class="head">
          <span class="title">连接数据库</span>
          <span class="hint">粘贴连接字符串，自动识别 MySQL / SQL Server / PostgreSQL / Oracle / SQLite / Access</span>
        </div>
      </template>
      <el-input
        v-model="connString"
        class="mono"
        type="textarea"
        :rows="3"
        placeholder="例如：Server=localhost;Port=3306;Database=mydb;Uid=root;Pwd=***;"
        @keydown.ctrl.enter="doConnect"
      />
      <div class="conn-actions">
        <el-button type="primary" :loading="connecting" :disabled="!nativeAvailable" @click="doConnect">连接</el-button>
        <span v-if="!nativeAvailable" class="off-hint">宿主桥未就绪</span>
      </div>
      <div class="tip">默认只读：连上后仅允许查询，需要增删改请在页面顶部开启「读写模式」。</div>
    </el-card>

    <!-- 已连接 -->
    <div v-else class="workspace">
      <div class="status-bar">
        <div class="left">
          <el-tag type="success" size="small" effect="dark">{{ dbType }}</el-tag>
          <span v-if="tableCount >= 0" class="dim">共 {{ tableCount }} 张表</span>
          <el-divider direction="vertical" />
          <span class="dim">模式</span>
          <el-switch
            :model-value="!readonlyMode"
            size="small"
            inline-prompt
            active-text="读写"
            inactive-text="只读"
            :active-color="'var(--el-color-danger)'"
            @update:model-value="toggleReadonly"
          />
        </div>
        <div class="right">
          <el-button size="small" @click="loadTables">刷新表</el-button>
          <el-button size="small" type="danger" plain @click="doDisconnect">断开</el-button>
        </div>
      </div>

      <div class="split">
        <!-- 左：表列表（奇偶行淡背景） -->
        <div class="side">
          <el-input v-model="tableFilter" size="small" placeholder="筛选表名 / 注释…" clearable />
          <div v-loading="tablesLoading" class="table-list">
            <div
              v-for="(t, i) in filteredTables"
              :key="t.name"
              class="t-row"
              :class="{ active: selectedTable?.name === t.name, odd: i % 2 === 1 }"
              @click="pickTable(t)"
            >
              <div class="t-main">
                <span class="t-name mono" :title="t.name">{{ t.name }}</span>
                <span v-if="t.description" class="t-desc" :title="t.description">{{ t.description }}</span>
              </div>
              <el-tag v-if="t.isView" size="small" effect="plain" class="v-tag">视图</el-tag>
              <el-button
                class="t-sql"
                link
                size="small"
                title="生成 SELECT 语句"
                @click.stop="useTableTemplate(t)"
              >SQL</el-button>
            </div>
            <el-empty v-if="filteredTables.length === 0 && !tablesLoading" description="无表" :image-size="50" />
          </div>
        </div>

        <!-- 右：三个标签 -->
        <div class="main">
          <el-tabs v-model="activeTab" class="fill-tabs">
            <el-tab-pane label="表数据" name="data">
              <template v-if="selectedTable">
                <div class="pane-bar">
                  <span class="t-title mono">{{ selectedTable.name }}</span>
                  <span class="dim">
                    {{ previewTotal >= 0 ? `共 ${previewTotal} 行` : '' }}
                    {{ previewTruncated ? '（超上限已截断）' : '' }}
                  </span>
                  <span class="pane-desc" :title="selectedTable.description">{{ selectedTable.description }}</span>
                  <span class="grow" />
                  <el-button size="small" :disabled="previewOffset === 0" @click="previewTable(selectedTable, 0)">首页</el-button>
                  <el-button size="small" :disabled="previewOffset === 0" @click="previewTable(selectedTable, Math.max(0, previewOffset - PAGE_SIZE))">上一页</el-button>
                  <el-button size="small" :disabled="previewTruncated || rows.length < PAGE_SIZE" @click="previewTable(selectedTable, previewOffset + PAGE_SIZE)">下一页</el-button>
                  <el-button size="small" @click="exportCsv(resultColumns, rows, selectedTable.name)">导出 CSV</el-button>
                </div>
                <div class="table-fill">
                  <el-table
                    v-loading="previewLoading"
                    :data="rows.map((r) => Object.fromEntries(r.map((v, i) => [resultColumns[i], v])))"
                    size="small"
                    border
                    height="100%"
                  >
                    <el-table-column v-for="c in resultColumns" :key="c" :prop="c" :label="c" min-width="140" show-overflow-tooltip />
                  </el-table>
                </div>
                <div v-if="previewSql" class="sql-dim mono">{{ previewSql }}</div>
              </template>
              <el-empty v-else description="从左侧选择一张表" :image-size="70" />
            </el-tab-pane>

            <el-tab-pane label="字段结构" name="schema">
              <template v-if="selectedTable">
                <div class="pane-bar">
                  <span class="t-title mono">{{ selectedTable.name }}</span>
                  <span class="dim">共 {{ columns.length }} 个字段</span>
                  <span class="pane-desc" :title="selectedTable.description">{{ selectedTable.description }}</span>
                  <span class="grow" />
                  <el-button size="small" :disabled="columns.length === 0" @click="exportCsv(
                    ['字段', '类型', '长度', '主键', '可空', '说明'],
                    columns.map((c) => [c.name, c.dataType, String(c.length), c.isPrimaryKey ? '是' : '', c.isNullable ? '是' : '', c.description]),
                    selectedTable.name + '_schema',
                  )">导出 CSV</el-button>
                </div>
                <div class="table-fill">
                  <el-table :data="columns" size="small" border height="100%">
                    <el-table-column prop="name" label="字段" min-width="160">
                      <template #default="{ row }">
                        <span class="mono">{{ row.name }}</span>
                        <el-tag v-if="row.isPrimaryKey" size="small" type="warning" effect="plain" class="pk-tag">PK</el-tag>
                      </template>
                    </el-table-column>
                    <el-table-column prop="dataType" label="类型" width="130">
                      <template #default="{ row }"><span class="mono">{{ row.dataType }}</span></template>
                    </el-table-column>
                    <el-table-column prop="length" label="长度" width="80" align="right" />
                    <el-table-column label="可空" width="70" align="center">
                      <template #default="{ row }">{{ row.isNullable ? '✓' : '' }}</template>
                    </el-table-column>
                    <el-table-column prop="description" label="说明" min-width="180" show-overflow-tooltip>
                      <template #default="{ row }">
                        <span v-if="row.description">{{ row.description }}</span>
                        <span v-else class="dash">—</span>
                      </template>
                    </el-table-column>
                  </el-table>
                </div>
              </template>
              <el-empty v-else description="从左侧选择一张表" :image-size="70" />
            </el-tab-pane>

            <el-tab-pane label="SQL 控制台" name="query">
              <div class="query-pane">
                <div class="sql-wrap">
                  <CodeEditor
                    ref="sqlEditorRef"
                    v-model="querySql"
                    language="sql"
                    placeholder="SELECT * FROM ...（Ctrl+Enter 执行，输入表名 / 字段名有补全提示）"
                    :extra-extensions="sqlCompletionExt"
                    :extra-keymap="sqlKeymap"
                  />
                </div>
                <div class="query-bar">
                  <el-button type="primary" :loading="queryLoading" @click="runQuery">执行（Ctrl+Enter）</el-button>
                  <span class="dim">上限</span>
                  <el-input-number v-model="queryMaxRows" :min="10" :max="5000" :step="100" size="small" controls-position="right" style="width: 110px" />
                  <span class="grow" />
                  <el-button size="small" :disabled="queryResult.columns.length === 0" @click="exportCsv(queryResult.columns, queryResult.rows, 'query_result')">导出 CSV</el-button>
                </div>
                <div class="sql-tip" :class="{ danger: !readonlyMode }">{{ currentTip }}</div>
                <template v-if="isWriteResult">
                  <el-alert
                    :title="`执行成功，影响 ${queryResult.affectedRows} 行（${queryResult.elapsedMs} ms）`"
                    type="success"
                    :closable="false"
                    show-icon
                  />
                </template>
                <template v-else-if="queryResult.columns.length > 0">
                  <div class="query-meta dim">
                    {{ queryResult.returnedRows }} 行 / {{ queryResult.elapsedMs }} ms
                    {{ queryResult.truncated ? `（超出上限，仅显示前 ${queryResult.returnedRows} 行）` : '' }}
                  </div>
                  <div class="table-fill">
                    <el-table :data="queryResult.rows.map((r) => Object.fromEntries(r.map((v, i) => [queryResult.columns[i], v])))" size="small" border height="100%">
                      <el-table-column v-for="c in queryResult.columns" :key="c" :prop="c" :label="c" min-width="130" show-overflow-tooltip />
                    </el-table>
                  </div>
                </template>
                <div v-if="queryHistory.length > 1" class="history">
                  <span class="dim">最近：</span>
                  <el-tag
                    v-for="(h, i) in queryHistory.slice(1, 6)"
                    :key="i"
                    size="small"
                    effect="plain"
                    class="h-tag mono"
                    @click="querySql = h"
                  >{{ h.slice(0, 40) }}{{ h.length > 40 ? '…' : '' }}</el-tag>
                </div>
              </div>
            </el-tab-pane>
          </el-tabs>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.dbb-page {
  padding: 12px;
  height: 100%;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  min-height: 0;
}
.mono {
  font-family: 'Cascadia Mono', Consolas, monospace;
}
.conn-card {
  max-width: 760px;
  margin: 24px auto;
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}
.head .title {
  font-size: 15px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}
.head .hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}
.conn-actions {
  margin-top: 12px;
  display: flex;
  align-items: center;
  gap: 12px;
}
.off-hint {
  font-size: 12px;
  color: var(--el-color-danger);
}
.tip {
  margin-top: 10px;
  font-size: 12px;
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
  background: var(--el-fill-color-light);
  border-radius: 6px;
  margin-bottom: 8px;
  flex-shrink: 0;
}
.status-bar .left {
  display: flex;
  align-items: center;
  gap: 10px;
}
.dim {
  font-size: 12px;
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
  font-size: var(--el-font-size-small);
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
  font-size: 11px;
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
  font-size: 12px;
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
  font-size: 11px;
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
.sql-wrap {
  position: relative;
  flex-shrink: 0;
  height: 150px;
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
  flex-shrink: 0;
}
.sql-tip.danger {
  color: var(--el-color-danger);
}
.query-meta {
  font-size: 12px;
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
