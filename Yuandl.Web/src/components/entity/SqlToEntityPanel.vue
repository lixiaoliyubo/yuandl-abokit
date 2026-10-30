<script setup lang="ts">
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import {
  convertSqlToEntity,
  detectDialect,
  ENTITY_LANGUAGES,
  SqlEntityError,
  type EntityLanguage,
  type SqlDialect,
} from '@/utils/sqlToEntity'
import { CopyDocument, Document, Switch } from '@element-plus/icons-vue'

/**
 * SQL 表结构 → 实体类面板（实体类生成页 Tab 2）
 * ----------------------------------------------------------------------------
 * 粘贴 CREATE TABLE（四种方言自动识别）→ 生成 C#(SqlSugar) / Java / TypeScript / Go / Python。
 *
 * 🔴 界面文案走 vue-i18n，词条在 `src/locales/pages/jsonToCode.ts` 的
 *    `sql` 子树下（与本页共用一个命名空间，参考 Cron 页的做法）。
 *    生成的实体类代码是**产物**，不翻译。
 */

const { t } = useI18n()

const DEMO_SQL = `CREATE TABLE \`sys_user\` (
  \`id\` BIGINT NOT NULL AUTO_INCREMENT COMMENT '用户ID',
  \`user_name\` VARCHAR(64) NOT NULL COMMENT '用户名',
  \`age\` INT DEFAULT NULL COMMENT '年龄',
  \`balance\` DECIMAL(12,2) DEFAULT '0.00' COMMENT '余额',
  \`is_active\` TINYINT(1) NOT NULL DEFAULT '1' COMMENT '是否启用',
  \`birthday\` DATE DEFAULT NULL COMMENT '生日',
  \`created_at\` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
  \`avatar\` BLOB COMMENT '头像',
  PRIMARY KEY (\`id\`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='用户表'`

const input = ref('')
const output = ref('')
const language = ref<EntityLanguage>('csharp')
const className = ref('')

const OUTPUT_LANGUAGE: Record<EntityLanguage, CodeLanguage> = {
  csharp: 'csharp',
  java: 'java',
  typescript: 'typescript',
  go: 'go',
  python: 'java', // CodeEditor 无 python 高亮时借用类 C 语法（如无 python 语言项）
}

/** 执行转换。 */
function doConvert(): void {
  if (!input.value.trim()) {
    ElMessage.warning(t('pages.jsonToCode.sql.emptyInput'))
    return
  }
  try {
    output.value = convertSqlToEntity(input.value, language.value, className.value)
  } catch (cause: unknown) {
    output.value = ''
    // 工具层只给语言中立的错误码，界面话术在这里按当前语言翻译
    ElMessage.error(
      cause instanceof SqlEntityError
        ? t(`pages.jsonToCode.sql.errors.${cause.code}`)
        : cause instanceof Error
          ? cause.message
          : String(cause),
    )
  }
}

/** 加载示例。 */
function loadDemo(): void {
  input.value = DEMO_SQL
  output.value = ''
}

/** 复制输出。 */
async function copyOutput(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.jsonToCode.sql.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonToCode.sql.copyFailed', {
      msg: cause instanceof Error ? cause.message : String(cause),
    }))
  }
}

const detectedDialect = ref('')

/** 响应输入改变事件。 */
function onInputChange(): void {
  if (!input.value.trim()) {
    detectedDialect.value = ''
    return
  }
  try {
    detectedDialect.value = { mysql: 'MySQL', postgresql: 'PostgreSQL', sqlserver: 'SQL Server', oracle: 'Oracle' }[
      detectDialect(input.value) as SqlDialect
    ]
  } catch {
    detectedDialect.value = ''
  }
}
</script>

<template>
  <div class="sql-to-entity">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">{{ t('pages.jsonToCode.sql.targetLanguage') }}</span>
        <el-select v-model="language" class="w-200">
          <el-option v-for="item in ENTITY_LANGUAGES" :key="item.id" :label="item.label" :value="item.id" />
        </el-select>
        <span class="option-label">{{ t('pages.jsonToCode.sql.className') }}</span>
        <el-input
          v-model="className"
          class="w-180"
          :placeholder="t('pages.jsonToCode.sql.classNamePlaceholder')"
        />
        <el-tag v-if="detectedDialect" size="small" effect="plain">
          {{ t('pages.jsonToCode.sql.detectedDialect', { dialect: detectedDialect }) }}
        </el-tag>
        <div class="option-actions">
          <el-button type="primary" :disabled="!input.trim()" :icon="Switch" @click="doConvert">
            {{ t('pages.jsonToCode.sql.convert') }}
          </el-button>
          <el-button :icon="Document" @click="loadDemo">{{ t('pages.jsonToCode.sql.sample') }}</el-button>
          <el-button :disabled="!output" :icon="CopyDocument" @click="copyOutput">{{ t('pages.jsonToCode.sql.copy') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonToCode.sql.ddlPane') }}</span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="sql"
          :placeholder="t('pages.jsonToCode.sql.ddlPlaceholder')"
          @update:model-value="onInputChange"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.jsonToCode.sql.entityPane') }}</span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="OUTPUT_LANGUAGE[language]"
          :placeholder="t('pages.jsonToCode.sql.entityPlaceholder')"
          readonly
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.sql-to-entity {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.option-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.w-200 {
  width: 200px;
}

.w-180 {
  width: 220px;
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
}

.editor {
  flex: 1;
  min-height: 0;
}
</style>
