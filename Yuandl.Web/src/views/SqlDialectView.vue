<script setup lang="ts">

import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  DEFAULT_OPTIONS,
  DEMO_SQL,
  DEMO_WHERE,
  DIALECT_LABELS,
  convertSql,
  sqlWhereToMongo,
  type ConvertOptions,
  type SqlDialect,
} from '@/utils/sqlDialect'
defineOptions({ name: "dataformat-sql-dialect" });

/**
 * SQL 方言互转 + Mongo 查询
 * ----------------------------------------------------------------------------
 * 两个页签解决同一类痛点的两端：
 *   「换库 → SQL 要重写」和「MySQL 里有数据 → 想搬成 Mongo 查询」。
 *
 * 转换器在 `utils/sqlDialect.ts`，**刻意保守**：认得的才改，认不得的原样保留并
 * 在警告里点名 —— 这里把"改了什么"和"没改什么"都摊开给用户核，
 * 比给一个"看起来转换成功"的结果更负责。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

const mode = ref<'dialect' | 'mongo'>('dialect')

/** 方言互转 */
const sql = ref(DEMO_SQL)
const from = ref<SqlDialect>('mysql')
const options = ref<ConvertOptions>({ ...DEFAULT_OPTIONS })

const result = computed(() => convertSql(sql.value, from.value, options.value))

const DIALECT_OPTIONS = (Object.keys(DIALECT_LABELS) as SqlDialect[]).map((value) => ({ value, label: DIALECT_LABELS[value] }))

function swapDialect(): void {
  // 把当前输出当作输入、目标当作源 —— 最常用的操作："转过去不对，反过来试试"
  const previousTarget = options.value.target
  sql.value = result.value.output
  options.value = { ...options.value, target: from.value }
  from.value = previousTarget
}

/** Mongo */
const whereSql = ref(DEMO_WHERE)
const mongo = computed(() => sqlWhereToMongo(whereSql.value))

/* -------------------------------------------------------------------------- */

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

const dropsql: DropLoadOptions = {
  exts: ['.sql', '.txt'],
  onLoad: (content) => {
    sql.value = content
    mode.value = 'dialect'
  },
  hint: '松开载入 SQL',
}

async function openSqlFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择 SQL 文件',
      filter: 'SQL 文件 (*.sql)|*.sql|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    sql.value = read.text
    ElMessage.success(`已载入 ${picked.paths[0]}`)
  } catch (cause: unknown) {
    ElMessage.error(`打开失败：${toMessage(cause)}`)
  }
}

function resetOptions(): void {
  options.value = { ...DEFAULT_OPTIONS }
}

/** 结果写回输入（连续转换时用） */
function applyResult(): void {
  sql.value = result.value.output
  from.value = options.value.target
  ElMessage.success('已把结果设为新的输入')
}
</script>

<template>
  <div class="sql-dialect">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="mode" size="default">
          <el-radio-button value="dialect">方言互转</el-radio-button>
          <el-radio-button value="mongo">WHERE → Mongo</el-radio-button>
        </el-radio-group>

        <template v-if="mode === 'dialect'">
          <span class="field-label">源</span>
          <el-select v-model="from" class="w-140">
            <el-option v-for="item in DIALECT_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
          </el-select>
          <el-button text @click="swapDialect">⇄</el-button>
          <span class="field-label">目标</span>
          <el-select v-model="options.target" class="w-140">
            <el-option v-for="item in DIALECT_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
          </el-select>
        </template>

        <div class="toolbar-right">
          <el-button size="small" text @click="sql = DEMO_SQL; whereSql = DEMO_WHERE">示例</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openSqlFile">打开文件</el-button>
          <el-button size="small" text @click="resetOptions">恢复默认</el-button>
        </div>
      </div>

      <div v-if="mode === 'dialect'" class="option-row">
        <el-checkbox v-model="options.convertPagination">改写分页</el-checkbox>
        <el-checkbox v-model="options.convertFunctions">改写函数（NOW / CONCAT / IFNULL…）</el-checkbox>
        <el-checkbox v-model="options.uppercaseKeywords">关键字大写</el-checkbox>
        <el-checkbox v-model="options.addSemicolon">补结尾分号</el-checkbox>
        <span class="field-label">标识符大小写</span>
        <el-radio-group v-model="options.identifierCase" size="small">
          <el-radio-button value="keep">保留</el-radio-button>
          <el-radio-button value="upper">大写</el-radio-button>
          <el-radio-button value="lower">小写</el-radio-button>
        </el-radio-group>
      </div>

      <div class="hint">
        <template v-if="mode === 'dialect'">
          改不动的部分（建表里的自增、方言独有的窗口函数等）会原样保留，并在下方「警告」里点名 —— 请务必看一眼再贴进生产脚本。
        </template>
        <template v-else>
          只直译同级的 AND / OR 简单条件；LIKE 的 <code>%</code> 转正则、IN 转 <code>$in</code>。复杂嵌套会提示人工核对。
        </template>
      </div>
    </el-card>

    <div v-if="mode === 'dialect'" class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入（{{ DIALECT_LABELS[from] }}）</span>
            <el-button size="small" text @click="sql = ''">清空</el-button>
          </div>
        </template>
        <CodeEditor v-model="sql" v-drop-load="dropsql" class="editor" :language="'sql'" placeholder="粘贴 SQL，或把 .sql 文件拖进来" />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输出（{{ DIALECT_LABELS[options.target] }}）</span>
            <span class="pane-actions">
              <el-button size="small" text :disabled="!result.output" @click="applyResult">设为输入</el-button>
              <el-button size="small" text :disabled="!result.output" @click="copyText(result.output, '结果')">复制</el-button>
            </span>
          </div>
        </template>
        <CodeEditor class="editor" :model-value="result.output" :language="'sql'" readonly />
      </el-card>
    </div>

    <el-card v-if="mode === 'dialect' && (result.changes.length > 0 || result.warnings.length > 0)" shadow="never" class="notes-card">
      <div class="notes-grid">
        <div class="note-col">
          <div class="note-title">已改动（{{ result.changes.length }}）</div>
          <div v-for="(change, index) in result.changes" :key="index" class="note-item ok-item">{{ change }}</div>
          <div v-if="result.changes.length === 0" class="note-empty">没有需要改动的地方</div>
        </div>
        <div class="note-col">
          <div class="note-title">警告（{{ result.warnings.length }}）</div>
          <div v-for="(warning, index) in result.warnings" :key="index" class="note-item warn-item">{{ warning }}</div>
          <div v-if="result.warnings.length === 0" class="note-empty">没有需要人工确认的地方</div>
        </div>
      </div>
    </el-card>

    <div v-else-if="mode === 'mongo'" class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">SQL（含 WHERE）</span>
            <el-button size="small" text @click="whereSql = DEMO_WHERE">示例</el-button>
          </div>
        </template>
        <CodeEditor v-model="whereSql" class="editor" :language="'sql'" placeholder="粘贴带 WHERE 的查询" />
        <div v-if="mongo.warnings.length > 0" class="warn-block">
          <div v-for="(warning, index) in mongo.warnings" :key="index" class="warn-line">{{ warning }}</div>
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">Mongo 查询</span>
            <el-button size="small" text :disabled="!mongo.output" @click="copyText(mongo.output, 'Mongo 查询')">复制</el-button>
          </div>
        </template>
        <CodeEditor class="editor" :model-value="mongo.output" :language="'json'" readonly />
        <div class="mongo-hint">
          可用于 <code>db.users.find({...})</code>、<code>countDocuments({...})</code> 或 .NET 里的
          <code>Builders&lt;T&gt;.Filter</code> 对照。
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.sql-dialect {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.toolbar-row,
.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.toolbar-right {
  display: flex;
  gap: 4px;
  margin-left: auto;
}

.field-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.w-140 {
  width: 140px;
}

.hint {
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  flex: 1;
  min-height: 260px;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 6px;
    flex: 1;
    min-height: 0;
    padding: 10px 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: 13px;
  font-weight: 600;
}

.pane-actions {
  display: flex;
  gap: 4px;
}

.editor {
  flex: 1;
  min-height: 0;
}

.notes-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.notes-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
}

.note-title {
  margin-bottom: 4px;
  font-size: 12px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.note-item {
  font-size: 12px;
  line-height: 1.7;
}

.ok-item {
  color: var(--el-color-success);
}

.warn-item {
  color: var(--el-color-warning);
}

.note-empty {
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.warn-block {
  flex-shrink: 0;
  padding: 6px 8px;
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-color-warning);
  background: var(--el-color-warning-light-9);
  border-radius: 4px;
}

.warn-line::before {
  content: '· ';
}

.mongo-hint {
  flex-shrink: 0;
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}
</style>
