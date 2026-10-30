<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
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
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete, Document, FolderOpened, RefreshLeft } from '@element-plus/icons-vue'

const { t } = useI18n()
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

/** 处理交换方言。 */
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
  return formatHostError(cause)
}

/** 复制文本。 */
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
    ElMessage.success(t('pages.sqlDialect.copiedSuffix', { p0: label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.sqlDialect.copyFailed', { p0: toMessage(cause) }))
  }
}

const dropsql: DropLoadOptions = {
  exts: ['.sql', '.txt'],
  onLoad: (content) => {
    sql.value = content
    mode.value = 'dialect'
  },
  hintKey: 'pages.sqlDialect.dropSql',
}

/** 打开 Sql 文件。 */
async function openSqlFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.sqlDialect.selectSqlFile'),
      filter: t('pages.sqlDialect.sqlFileFilter'),
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    sql.value = read.text
    ElMessage.success(t('pages.sqlDialect.loaded', { p0: picked.paths[0] }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.sqlDialect.openFailed', { p0: toMessage(cause) }))
  }
}

/** 重置选项。 */
function resetOptions(): void {
  options.value = { ...DEFAULT_OPTIONS }
}

/** 结果写回输入（连续转换时用） */
function applyResult(): void {
  sql.value = result.value.output
  from.value = options.value.target
  ElMessage.success(t('pages.sqlDialect.resultAsInput'))
}
</script>

<template>
  <div class="sql-dialect">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="mode" size="default">
          <el-radio-button value="dialect">{{ t('pages.sqlDialect.dialectConvert') }}</el-radio-button>
          <el-radio-button value="mongo">WHERE → Mongo</el-radio-button>
        </el-radio-group>

        <template v-if="mode === 'dialect'">
          <span class="field-label">{{ t('pages.sqlDialect.source') }}</span>
          <el-select v-model="from" class="w-140">
            <el-option v-for="item in DIALECT_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
          </el-select>
          <el-button text @click="swapDialect">⇄</el-button>
          <span class="field-label">{{ t('pages.sqlDialect.target') }}</span>
          <el-select v-model="options.target" class="w-140">
            <el-option v-for="item in DIALECT_OPTIONS" :key="item.value" :label="item.label" :value="item.value" />
          </el-select>
        </template>

        <div class="toolbar-right">
          <el-button size="small" text :icon="Document" @click="sql = DEMO_SQL; whereSql = DEMO_WHERE">{{ t('pages.sqlDialect.demo') }}</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openSqlFile">{{ t('pages.sqlDialect.openFile') }}</el-button>
          <el-button size="small" text :icon="RefreshLeft" @click="resetOptions">{{ t('pages.sqlDialect.resetDefaults') }}</el-button>
        </div>
      </div>

      <div v-if="mode === 'dialect'" class="option-row">
        <el-checkbox v-model="options.convertPagination">{{ t('pages.sqlDialect.convertPagination') }}</el-checkbox>
        <el-checkbox v-model="options.convertFunctions">{{ t('pages.sqlDialect.convertFunctions') }}</el-checkbox>
        <el-checkbox v-model="options.uppercaseKeywords">{{ t('pages.sqlDialect.uppercaseKeywords') }}</el-checkbox>
        <el-checkbox v-model="options.addSemicolon">{{ t('pages.sqlDialect.addSemicolon') }}</el-checkbox>
        <span class="field-label">{{ t('pages.sqlDialect.identifierCase') }}</span>
        <el-radio-group v-model="options.identifierCase" size="small">
          <el-radio-button value="keep">{{ t('pages.sqlDialect.caseKeep') }}</el-radio-button>
          <el-radio-button value="upper">{{ t('pages.sqlDialect.caseUpper') }}</el-radio-button>
          <el-radio-button value="lower">{{ t('pages.sqlDialect.caseLower') }}</el-radio-button>
        </el-radio-group>
      </div>

      <div class="hint">
        <template v-if="mode === 'dialect'">{{ t('pages.sqlDialect.unsupportedNote') }}{{ t('pages.sqlDialect.readBeforeProd') }}
        </template>
        <template v-else>{{ t('pages.sqlDialect.simpleConditionNote') }} {{ t('pages.sqlDialect.simpleCondition') }} <code>%</code>{{ t('pages.sqlDialect.likeToRegex') }}{{ t('pages.sqlDialect.convert') }} <code>$in</code>{{ t('pages.sqlDialect.complexNote') }}
        </template>
      </div>
    </el-card>

    <div v-if="mode === 'dialect'" class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.sqlDialect.inputPane') }}{{ DIALECT_LABELS[from] }}）</span>
            <el-button size="small" text :icon="Delete" @click="sql = ''">{{ t('pages.sqlDialect.clear') }}</el-button>
          </div>
        </template>
        <CodeEditor v-model="sql" v-drop-load="dropsql" class="editor" :language="'sql'" :placeholder="t('pages.sqlDialect.sqlPlaceholder')" />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.sqlDialect.outputPane') }}{{ DIALECT_LABELS[options.target] }}）</span>
            <span class="pane-actions">
              <el-button size="small" text :disabled="!result.output" @click="applyResult">{{ t('pages.sqlDialect.useAsInput') }}</el-button>
              <el-button size="small" text :disabled="!result.output" :icon="CopyDocument" @click="copyText(result.output, t('pages.sqlDialect.resultLabel'))">{{ t('pages.sqlDialect.copy') }}</el-button>
            </span>
          </div>
        </template>
        <CodeEditor class="editor" :model-value="result.output" :language="'sql'" readonly />
      </el-card>
    </div>

    <el-card v-if="mode === 'dialect' && (result.changes.length > 0 || result.warnings.length > 0)" shadow="never" class="notes-card">
      <div class="notes-grid">
        <div class="note-col">
          <div class="note-title">{{ t('pages.sqlDialect.changesCount') }}{{ result.changes.length }}）</div>
          <div v-for="(change, index) in result.changes" :key="index" class="note-item ok-item">{{ change }}</div>
          <div v-if="result.changes.length === 0" class="note-empty">{{ t('pages.sqlDialect.noChanges') }}</div>
        </div>
        <div class="note-col">
          <div class="note-title">{{ t('pages.sqlDialect.warningsCount') }}{{ result.warnings.length }}）</div>
          <div v-for="(warning, index) in result.warnings" :key="index" class="note-item warn-item">{{ warning }}</div>
          <div v-if="result.warnings.length === 0" class="note-empty">{{ t('pages.sqlDialect.noWarnings') }}</div>
        </div>
      </div>
    </el-card>

    <div v-else-if="mode === 'mongo'" class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.sqlDialect.sqlWithWhere') }}</span>
            <el-button size="small" text :icon="Document" @click="whereSql = DEMO_WHERE">{{ t('pages.sqlDialect.demo') }}</el-button>
          </div>
        </template>
        <CodeEditor v-model="whereSql" class="editor" :language="'sql'" :placeholder="t('pages.sqlDialect.wherePlaceholder')" />
        <div v-if="mongo.warnings.length > 0" class="warn-block">
          <div v-for="(warning, index) in mongo.warnings" :key="index" class="warn-line">{{ warning }}</div>
        </div>
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.sqlDialect.mongoQuery') }}</span>
            <el-button size="small" text :disabled="!mongo.output" :icon="CopyDocument" @click="copyText(mongo.output, t('pages.sqlDialect.mongoQuery'))">{{ t('pages.sqlDialect.copy') }}</el-button>
          </div>
        </template>
        <CodeEditor class="editor" :model-value="mongo.output" :language="'json'" readonly />
        <div class="mongo-hint">{{ t('pages.sqlDialect.usableFor') }}       <code>db.users.find({...})</code>、<code>countDocuments({...})</code>{{ t('pages.sqlDialect.orDotNet') }}{{ t('pages.sqlDialect.of') }}
          <code>Builders&lt;T&gt;.Filter</code>{{ t('pages.sqlDialect.forComparison') }}。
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
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.w-140 {
  width: 140px;
}

.hint {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.note-item {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.ok-item {
  color: var(--el-color-success);
}

.warn-item {
  color: var(--el-color-warning);
}

.note-empty {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.warn-block {
  flex-shrink: 0;
  padding: 6px 8px;
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-placeholder);
}
</style>
