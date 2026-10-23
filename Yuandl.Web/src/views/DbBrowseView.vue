<script setup lang="ts">
/**
 * 数据库只读浏览
 * ----------------------------------------------------------------------------
 * 定位：**只读**。连接串粘贴即用（自动识别类型），左侧表/视图列表 +
 * 右侧「表数据预览 / 字段结构 / 自由查询」三标签。结果可导出 CSV。
 *
 * 🔴 只读边界在宿主闸门（DatabaseBrowseService.CheckReadOnly）：SELECT/WITH/SHOW/
 *   DESCRIBE/EXPLAIN 白名单 + DML/DDL 关键字黑名单 + 多语句拒绝，UI 层的提示只是镜像。
 * 🔴 结果行数宿主侧截断（默认 500、硬上限 5000），Truncated=true 时前端提示。
 */
import { ref, reactive, computed, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { dbBrowse } from '@/api/host'
import type { TableBrief, ColumnBrief } from '@/types/host'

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
  return tables.value.filter((t) => t.name.toLowerCase().includes(kw))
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
  } catch {
    columns.value = []
  }
}

/* ------------------------------ 自由查询 ------------------------------ */
const querySql = ref('')
const queryLoading = ref(false)
const queryResult = reactive<{ columns: string[]; rows: string[][]; elapsedMs: number; truncated: boolean; totalRows: number; returnedRows: number }>({
  columns: [], rows: [], elapsedMs: 0, truncated: false, totalRows: 0, returnedRows: 0,
})
const queryMaxRows = ref(500)
const queryHistory = ref<string[]>([])

async function runQuery() {
  if (!sessionId.value || !querySql.value.trim()) return
  queryLoading.value = true
  try {
    const r = await dbBrowse.query(sessionId.value, querySql.value, queryMaxRows.value)
    queryResult.columns = r.columns
    queryResult.rows = r.rows
    queryResult.elapsedMs = r.elapsedMs
    queryResult.truncated = r.truncated
    queryResult.totalRows = r.totalRows
    queryResult.returnedRows = r.returnedRows
    if (queryHistory.value[0] !== querySql.value) {
      queryHistory.value.unshift(querySql.value)
      if (queryHistory.value.length > 20) queryHistory.value.pop()
    }
  } catch (e) {
    ElMessage.error(String(e instanceof Error ? e.message : e))
  } finally {
    queryLoading.value = false
  }
}

/* ------------------------------ CSV 导出 ------------------------------ */
function exportCsv(columns: string[], data: string[][], name: string) {
  if (columns.length === 0) {
    ElMessage.warning('没有可导出的数据')
    return
  }
  const esc = (v: string) => (/[",\r\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v)
  const lines = [columns.map(esc).join(',')]
  for (const row of data) lines.push(row.map(esc).join(','))
  // BOM：让 Excel 正确识别 UTF-8
  const blob = new Blob(['\uFEFF' + lines.join('\r\n')], { type: 'text/csv;charset=utf-8' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = name.endsWith('.csv') ? name : name + '.csv'
  a.click()
  URL.revokeObjectURL(a.href)
}

const readonlyTip = '本工具为只读浏览：仅允许 SELECT / WITH / SHOW / DESCRIBE / EXPLAIN，任何写操作都会被宿主拒绝。'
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
      <div class="tip">{{ readonlyTip }}</div>
    </el-card>

    <!-- 已连接 -->
    <div v-else class="workspace">
      <div class="status-bar">
        <div class="left">
          <el-tag type="success" size="small" effect="dark">{{ dbType }}</el-tag>
          <span v-if="tableCount >= 0" class="dim">共 {{ tableCount }} 张表</span>
        </div>
        <div class="right">
          <el-button size="small" @click="loadTables">刷新表</el-button>
          <el-button size="small" type="danger" plain @click="doDisconnect">断开</el-button>
        </div>
      </div>

      <div class="split">
        <!-- 左：表列表 -->
        <div class="side">
          <el-input v-model="tableFilter" size="small" placeholder="筛选表名…" clearable />
          <div v-loading="tablesLoading" class="table-list">
            <div
              v-for="t in filteredTables"
              :key="t.name"
              class="t-row"
              :class="{ active: selectedTable?.name === t.name }"
              @click="pickTable(t)"
            >
              <span class="t-name mono" :title="t.description">{{ t.name }}</span>
              <el-tag v-if="t.isView" size="small" effect="plain" class="v-tag">视图</el-tag>
            </div>
            <el-empty v-if="filteredTables.length === 0 && !tablesLoading" description="无表" :image-size="50" />
          </div>
        </div>

        <!-- 右：三个标签 -->
        <div class="main">
          <el-tabs v-model="activeTab">
            <el-tab-pane label="表数据" name="data">
              <template v-if="selectedTable">
                <div class="pane-bar">
                  <span class="t-title mono">{{ selectedTable.name }}</span>
                  <span class="dim">
                    {{ previewTotal >= 0 ? `共 ${previewTotal} 行` : '' }}
                    {{ previewTruncated ? '（超上限已截断）' : '' }}
                  </span>
                  <span class="grow" />
                  <el-button size="small" :disabled="previewOffset === 0" @click="previewTable(selectedTable, 0)">首页</el-button>
                  <el-button size="small" :disabled="previewOffset === 0" @click="previewTable(selectedTable, Math.max(0, previewOffset - PAGE_SIZE))">上一页</el-button>
                  <el-button size="small" :disabled="previewTruncated || rows.length < PAGE_SIZE" @click="previewTable(selectedTable, previewOffset + PAGE_SIZE)">下一页</el-button>
                  <el-button size="small" @click="exportCsv(resultColumns, rows, selectedTable.name)">导出 CSV</el-button>
                </div>
                <el-table
                  v-loading="previewLoading"
                  :data="rows.map((r) => Object.fromEntries(r.map((v, i) => [resultColumns[i], v])))"
                  size="small"
                  border
                  height="calc(100vh - 330px)"
                >
                  <el-table-column v-for="c in resultColumns" :key="c" :prop="c" :label="c" min-width="140" show-overflow-tooltip />
                </el-table>
                <div v-if="previewSql" class="sql-dim mono">{{ previewSql }}</div>
              </template>
              <el-empty v-else description="从左侧选择一张表" :image-size="70" />
            </el-tab-pane>

            <el-tab-pane label="字段结构" name="schema">
              <template v-if="selectedTable">
                <div class="pane-bar">
                  <span class="t-title mono">{{ selectedTable.name }}</span>
                  <span class="dim">共 {{ columns.length }} 个字段</span>
                  <span class="grow" />
                  <el-button size="small" :disabled="columns.length === 0" @click="exportCsv(
                    ['字段', '类型', '长度', '主键', '可空', '说明'],
                    columns.map((c) => [c.name, c.dataType, String(c.length), c.isPrimaryKey ? '是' : '', c.isNullable ? '是' : '', c.description]),
                    selectedTable.name + '_schema',
                  )">导出 CSV</el-button>
                </div>
                <el-table :data="columns" size="small" border height="calc(100vh - 330px)">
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
                  <el-table-column prop="description" label="说明" min-width="180" show-overflow-tooltip />
                </el-table>
              </template>
              <el-empty v-else description="从左侧选择一张表" :image-size="70" />
            </el-tab-pane>

            <el-tab-pane label="SQL 查询" name="query">
              <div class="query-pane">
                <el-input
                  v-model="querySql"
                  class="mono"
                  type="textarea"
                  :rows="5"
                  placeholder="SELECT * FROM ...（Ctrl+Enter 执行）"
                  @keydown.ctrl.enter="runQuery"
                />
                <div class="query-bar">
                  <el-button type="primary" :loading="queryLoading" @click="runQuery">执行查询</el-button>
                  <span class="dim">上限</span>
                  <el-input-number v-model="queryMaxRows" :min="10" :max="5000" :step="100" size="small" controls-position="right" style="width: 110px" />
                  <span class="grow" />
                  <el-button size="small" :disabled="queryResult.columns.length === 0" @click="exportCsv(queryResult.columns, queryResult.rows, 'query_result')">导出 CSV</el-button>
                </div>
                <div class="sql-tip">{{ readonlyTip }}</div>
                <template v-if="queryResult.columns.length > 0">
                  <div class="query-meta dim">
                    {{ queryResult.returnedRows }} 行 / {{ queryResult.elapsedMs }} ms
                    {{ queryResult.truncated ? `（超出上限，仅显示前 ${queryResult.returnedRows} 行）` : '' }}
                  </div>
                  <el-table :data="queryResult.rows.map((r) => Object.fromEntries(r.map((v, i) => [queryResult.columns[i], v])))" size="small" border height="calc(100vh - 480px)">
                    <el-table-column v-for="c in queryResult.columns" :key="c" :prop="c" :label="c" min-width="130" show-overflow-tooltip />
                  </el-table>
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
  height: 100%;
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
  width: 260px;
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
}
.t-row {
  padding: 6px 10px;
  cursor: pointer;
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: var(--el-font-size-small);
}
.t-row:hover {
  background: var(--el-fill-color-light);
}
.t-row.active {
  background: var(--el-color-primary-light-9);
  color: var(--el-color-primary);
}
.t-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.v-tag {
  flex-shrink: 0;
}
.main {
  flex: 1;
  min-width: 0;
  min-height: 0;
}
.pane-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
  flex-wrap: wrap;
}
.t-title {
  font-weight: 600;
  color: var(--el-text-color-primary);
}
.grow {
  flex: 1;
}
.sql-dim {
  margin-top: 6px;
  font-size: 11px;
  color: var(--el-text-color-placeholder);
}
.pk-tag {
  margin-left: 6px;
}
.query-pane {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.query-bar {
  display: flex;
  align-items: center;
  gap: 10px;
}
.sql-tip {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}
.query-meta {
  font-size: 12px;
}
.history {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.h-tag {
  cursor: pointer;
  max-width: 320px;
  overflow: hidden;
  text-overflow: ellipsis;
}
</style>
