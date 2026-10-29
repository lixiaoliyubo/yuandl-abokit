<script setup lang="ts">
/**
 * SQL IN / 参数化生成器 —— 纯前端：一列值 → `IN (...)`、命名参数、
 * MyBatis foreach、PostgreSQL ANY(ARRAY[...]) 等写法。
 *
 * 处理口径：先按分隔符切分 → 去首尾空白 → 丢空行 → 按需去重（保持原始顺序），
 * 再做类型判断（auto 模式逐项判断，纯数字不加引号），最后按所选格式拼装。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete } from '@element-plus/icons-vue'

defineOptions({ name: 'debugging-sql-in' })

const { t } = useI18n()

/** 分隔方式 */
type Separator = 'newline' | 'comma' | 'semicolon' | 'tab' | 'space' | 'custom'
/** 值类型推断 */
type ValueType = 'auto' | 'string' | 'number'
/** 输出格式 */
type Format = 'list' | 'in' | 'multiline' | 'named' | 'at' | 'mybatis' | 'pgAny'

const raw = ref(
  [
    '1001',
    '1002',
    '1003',
    '1004',
  ].join('\n'),
)
const separator = ref<Separator>('newline')
/** 自定义分隔符（允许输入 \t 这类转义写法） */
const customSeparator = ref('|')
const valueType = ref<ValueType>('auto')
const dedupe = ref(true)
const ignoreEmpty = ref(true)
const format = ref<Format>('in')
/** 列名与表名：留空则只输出值列表与 IN 子句 */
const column = ref('id')
const table = ref('orders')

/* -------------------------------------------------------------------------- */
/* 解析                                                                        */
/* -------------------------------------------------------------------------- */

/** 自定义分隔符里允许写 \t \n 这类转义，避免只能肉眼敲制表符 */
function resolveCustomSeparator(): string {
  return customSeparator.value.replace(/\\t/g, '\t').replace(/\\n/g, '\n').replace(/\\r/g, '\r')
}

/** 当前生效的分隔符 */
const activeSeparator = computed<string | RegExp>(() => {
  switch (separator.value) {
    case 'newline':
      return /\r?\n/
    case 'comma':
      return ','
    case 'semicolon':
      return ';'
    case 'tab':
      return '\t'
    case 'space':
      return /\s+/
    default:
      return resolveCustomSeparator()
  }
})

/** 清洗后的值列表（去空、去重按需） */
const values = computed<string[]>(() => {
  let list = raw.value.split(activeSeparator.value).map((item) => item.trim())
  if (ignoreEmpty.value) {
    list = list.filter((item) => item.length > 0)
  }
  if (dedupe.value) {
    list = Array.from(new Set(list))
  }
  return list
})

/** 单值是否为数字（用于 auto 模式判断是否加引号） */
function isNumeric(value: string): boolean {
  return /^-?\d+(\.\d+)?$/.test(value)
}

/** 转义单引号：SQL 里成对写两个单引号，比反斜杠更通用 */
function escapeLiteral(value: string): string {
  return value.replace(/'/g, "''")
}

/** 把一个值渲染成 SQL 字面量 */
function asLiteral(value: string): string {
  const numeric = valueType.value === 'number' || (valueType.value === 'auto' && isNumeric(value))
  if (numeric) {
    // 数字模式但值不是数字时仍按字符串处理，避免拼出无引号的非法字面量
    return isNumeric(value) ? value : `'${escapeLiteral(value)}'`
  }
  return `'${escapeLiteral(value)}'`
}

/** 值列表（逗号分隔，单行） */
const listText = computed(() => values.value.map(asLiteral).join(', '))

/** IN 子句（单行） */
const inText = computed(() =>
  column.value.trim() ? `${column.value.trim()} IN (${listText.value})` : `(${listText.value})`,
)

/** IN 子句（每行一项，便于 diff 与代码审查） */
const multilineText = computed(() => {
  if (values.value.length === 0) {
    return ''
  }
  const columnText = column.value.trim()
  const body = values.value.map((value) => `  ${asLiteral(value)}`).join(',\n')
  const clause = `(\n${body}\n)`
  return columnText ? `${columnText} IN ${clause}` : clause
})

/** 命名参数列表：:p1, :p2, … */
const namedText = computed(() =>
  values.value.map((_, index) => `:p${index + 1}`).join(', '),
)

/** 位置参数列表：@p0, @p1, …（SqlClient 从 0 开始） */
const atText = computed(() => values.value.map((_, index) => `@p${index}`).join(', '))

/** MyBatis foreach 片段：值本身由集合传入，不逐个拼字面量 */
const mybatisText = computed(() =>
  [
    `<foreach collection="${column.value.trim() || 'ids'}" item="item" open="(" separator="," close=")">`,
    '  #{item}',
    '</foreach>',
  ].join('\n'),
)

/** MyBatis mapper 里的完整 if + foreach：集合为空时整段不追加，避免拼出 `IN ()` */
const mapperText = computed(() =>
  [
    '<if test="ids != null and ids.size() > 0">',
    `  ${column.value.trim() || 'id'} IN`,
    `  ${mybatisText.value}`,
    '</if>',
  ].join('\n'),
)

/** PostgreSQL：列 = ANY (ARRAY[...])，参数化时可用 = ANY(#{ids}) */
const pgAnyText = computed(() => {
  const columnText = column.value.trim() || 'id'
  return `${columnText} = ANY (ARRAY[${listText.value}])`
})

/** 主输出（按所选格式） */
const mainText = computed(() => {
  switch (format.value) {
    case 'list':
      return listText.value
    case 'multiline':
      return multilineText.value
    case 'named':
      return namedText.value
    case 'at':
      return atText.value
    case 'mybatis':
      return mybatisText.value
    case 'pgAny':
      return pgAnyText.value
    default:
      return inText.value
  }
})

/** 完整语句：只有表名与列名都填了才有意义 */
const fullStatement = computed(() => {
  const tableText = table.value.trim()
  const columnText = column.value.trim()
  if (!tableText || !columnText || values.value.length === 0) {
    return ''
  }
  return `SELECT *\nFROM ${tableText}\nWHERE ${columnText} IN (${listText.value});\n`
})

/** 是否要显示完整语句块（参数化格式没有字面量可塞进 IN） */
const showFullStatement = computed(
  () => fullStatement.value.length > 0 && ['list', 'in', 'multiline', 'pgAny'].includes(format.value),
)

/** 去重掉了多少条 */
const droppedDuplicates = computed(() => {
  const cleaned = raw.value
    .split(activeSeparator.value)
    .map((item) => item.trim())
    .filter((item) => item.length > 0)
  return cleaned.length - new Set(cleaned).size
})

/** 是否超过 Oracle 的 IN 列表上限（1000 项） */
const overOracleLimit = computed(() => values.value.length > 1000)

/** 输出格式选项（label 走词条，value 是内部标识） */
const FORMATS: Array<{ value: Format; labelKey: string }> = [
  { value: 'list', labelKey: 'pages.sqlIn.fmtList' },
  { value: 'in', labelKey: 'pages.sqlIn.fmtIn' },
  { value: 'multiline', labelKey: 'pages.sqlIn.fmtMultiline' },
  { value: 'named', labelKey: 'pages.sqlIn.fmtNamed' },
  { value: 'at', labelKey: 'pages.sqlIn.fmtAt' },
  { value: 'mybatis', labelKey: 'pages.sqlIn.fmtMybatis' },
  { value: 'pgAny', labelKey: 'pages.sqlIn.fmtPgAny' },
]

/** 复制指定文本 */
async function copy(text: string): Promise<void> {
  if (!text) {
    return
  }
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.sqlIn.copied'))
}

/** 清空输入 */
function clearInput(): void {
  raw.value = ''
}
</script>

<template>
  <div class="sqlin-page">
    <div class="main">
      <el-card shadow="never" class="left">
        <template #header>
          <div class="head">
            <span>{{ t('pages.sqlIn.inputTitle') }}</span>
            <el-button :icon="Delete" link size="small" @click="clearInput">
              {{ t('pages.sqlIn.clear') }}
            </el-button>
          </div>
        </template>

        <el-input
          v-model="raw"
          type="textarea"
          :rows="12"
          resize="none"
          class="mono input"
          :placeholder="t('pages.sqlIn.inputPlaceholder')"
        />

        <div class="opts">
          <div class="opt-row">
            <span class="lb">{{ t('pages.sqlIn.separator') }}</span>
            <el-select v-model="separator" size="small" class="sel">
              <el-option :label="t('pages.sqlIn.sepNewline')" value="newline" />
              <el-option :label="t('pages.sqlIn.sepComma')" value="comma" />
              <el-option :label="t('pages.sqlIn.sepSemicolon')" value="semicolon" />
              <el-option :label="t('pages.sqlIn.sepTab')" value="tab" />
              <el-option :label="t('pages.sqlIn.sepSpace')" value="space" />
              <el-option :label="t('pages.sqlIn.sepCustom')" value="custom" />
            </el-select>
            <el-input
              v-if="separator === 'custom'"
              v-model="customSeparator"
              size="small"
              class="cu"
              :placeholder="t('pages.sqlIn.sepCustomPlaceholder')"
            />
          </div>

          <div class="opt-row">
            <span class="lb">{{ t('pages.sqlIn.valueType') }}</span>
            <el-radio-group v-model="valueType" size="small">
              <el-radio-button value="auto">{{ t('pages.sqlIn.typeAuto') }}</el-radio-button>
              <el-radio-button value="string">{{ t('pages.sqlIn.typeString') }}</el-radio-button>
              <el-radio-button value="number">{{ t('pages.sqlIn.typeNumber') }}</el-radio-button>
            </el-radio-group>
          </div>

          <div class="opt-row">
            <el-checkbox v-model="dedupe" size="small">{{ t('pages.sqlIn.dedupe') }}</el-checkbox>
            <el-checkbox v-model="ignoreEmpty" size="small">{{ t('pages.sqlIn.ignoreEmpty') }}</el-checkbox>
          </div>

          <div class="opt-row">
            <span class="lb">{{ t('pages.sqlIn.column') }}</span>
            <el-input v-model="column" size="small" class="col" placeholder="id" />
            <span class="lb">{{ t('pages.sqlIn.table') }}</span>
            <el-input v-model="table" size="small" class="col" :placeholder="t('pages.sqlIn.tablePlaceholder')" />
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="right">
        <template #header>
          <div class="head">
            <span>{{ t('pages.sqlIn.outputTitle') }}</span>
            <span class="count">
              {{ t('pages.sqlIn.count', { count: values.length }) }}
              <em v-if="dedupe && droppedDuplicates > 0" class="sub">
                {{ t('pages.sqlIn.droppedDup', { count: droppedDuplicates }) }}
              </em>
            </span>
          </div>
        </template>

        <div class="opt-row formats">
          <span class="lb">{{ t('pages.sqlIn.format') }}</span>
          <el-radio-group v-model="format" size="small" class="fmt-group">
            <el-radio-button v-for="item in FORMATS" :key="item.value" :value="item.value">
              {{ t(item.labelKey) }}
            </el-radio-button>
          </el-radio-group>
        </div>

        <div class="code-block main-out">
          <div class="code-head">
            <span class="lb">{{ t('pages.sqlIn.mainResult') }}</span>
            <el-button :icon="CopyDocument" link type="primary" size="small" @click="copy(mainText)">
              {{ t('pages.sqlIn.copy') }}
            </el-button>
          </div>
          <pre class="selectable">{{ mainText || t('pages.sqlIn.empty') }}</pre>
        </div>

        <div v-if="showFullStatement" class="code-block">
          <div class="code-head">
            <span class="lb">{{ t('pages.sqlIn.fullStatement') }}</span>
            <el-button :icon="CopyDocument" link type="primary" size="small" @click="copy(fullStatement)">
              {{ t('pages.sqlIn.copy') }}
            </el-button>
          </div>
          <pre class="selectable">{{ fullStatement }}</pre>
        </div>

        <div v-if="format === 'mybatis'" class="code-block">
          <div class="code-head">
            <span class="lb">{{ t('pages.sqlIn.mapperTitle') }}</span>
            <el-button :icon="CopyDocument" link type="primary" size="small" @click="copy(mapperText)">
              {{ t('pages.sqlIn.copy') }}
            </el-button>
          </div>
          <pre class="selectable">{{ mapperText }}</pre>
        </div>

        <div v-if="overOracleLimit" class="warn-box">
          {{ t('pages.sqlIn.oracleLimit') }}
        </div>

        <div class="tip">{{ t('pages.sqlIn.tip') }}</div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.sqlin-page {
  min-height: 0;
}

.main {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;

  .count {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);

    .sub {
      margin-left: 6px;
      font-style: normal;
      color: var(--el-text-color-placeholder);
    }
  }
}

.input {
  :deep(textarea) {
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.7;
  }
}

.opts {
  margin-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.opt-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 10px;

  .sel {
    width: 130px;
  }

  .cu {
    width: 90px;

    :deep(.el-input__inner) {
      font-family: Consolas, monospace;
    }
  }

  .col {
    width: 120px;

    :deep(.el-input__inner) {
      font-family: Consolas, monospace;
    }
  }
}

.formats {
  margin-bottom: 12px;

  .fmt-group {
    flex-wrap: wrap;
  }
}

.lb {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.mono {
  font-family: Consolas, monospace;
}

.code-block {
  & + & {
    margin-top: 12px;
  }

  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    border: 1px solid var(--el-border-color-lighter);
    background: var(--el-fill-color-lighter);
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.7;
    color: var(--el-text-color-primary);
    white-space: pre-wrap;
    word-break: break-all;
    max-height: 260px;
    overflow: auto;
    min-height: 52px;
  }
}

.main-out pre {
  min-height: 96px;
}

.warn-box {
  margin-top: 12px;
  padding: 8px 10px;
  border-radius: 6px;
  border: 1px solid var(--el-color-warning-light-7);
  background: var(--el-color-warning-light-9);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-color-warning);
}

.tip {
  margin-top: 12px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

@media (max-width: 1100px) {
  .main {
    grid-template-columns: 1fr;
  }
}
</style>
