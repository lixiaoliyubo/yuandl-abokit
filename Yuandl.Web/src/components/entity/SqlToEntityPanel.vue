<script setup lang="ts">
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import CodeEditor from '@/components/CodeEditor.vue'
import type { CodeLanguage } from '@/utils/codeLanguages'
import { convertSqlToEntity, detectDialect, ENTITY_LANGUAGES, type EntityLanguage, type SqlDialect } from '@/utils/sqlToEntity'

/**
 * SQL 表结构 → 实体类面板（实体类生成页 Tab 2）
 * ----------------------------------------------------------------------------
 * 粘贴 CREATE TABLE（四种方言自动识别）→ 生成 C#(SqlSugar) / Java / TypeScript / Go / Python。
 */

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

function doConvert(): void {
  if (!input.value.trim()) {
    ElMessage.warning('请粘贴 CREATE TABLE 建表语句')
    return
  }
  try {
    output.value = convertSqlToEntity(input.value, language.value, className.value)
  } catch (cause: unknown) {
    output.value = ''
    ElMessage.error(cause instanceof Error ? cause.message : String(cause))
  }
}

function loadDemo(): void {
  input.value = DEMO_SQL
  output.value = ''
}

async function copyOutput(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

const detectedDialect = ref('')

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
        <span class="option-label">目标语言</span>
        <el-select v-model="language" class="w-200">
          <el-option v-for="item in ENTITY_LANGUAGES" :key="item.id" :label="item.label" :value="item.id" />
        </el-select>
        <span class="option-label">类名</span>
        <el-input v-model="className" class="w-180" placeholder="默认取表名转 Pascal" />
        <el-tag v-if="detectedDialect" size="small" effect="plain">识别方言：{{ detectedDialect }}</el-tag>
        <div class="option-actions">
          <el-button type="primary" :disabled="!input.trim()" @click="doConvert">转换</el-button>
          <el-button @click="loadDemo">示例</el-button>
          <el-button :disabled="!output" @click="copyOutput">复制</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">建表 DDL</span>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          language="sql"
          placeholder="粘贴 CREATE TABLE（MySQL / PostgreSQL / SQL Server / Oracle 自动识别）"
          @update:model-value="onInputChange"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">实体类代码</span>
          </div>
        </template>
        <CodeEditor
          class="editor"
          :model-value="output"
          :language="OUTPUT_LANGUAGE[language]"
          placeholder="点击「转换」后在此显示生成的实体类"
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
  font-size: 13px;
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
  width: 180px;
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
