<script setup lang="ts">
/**
 * 环境配置生成器（#62）—— 纯前端，生成逻辑全在 `utils/envConfigTemplate.ts`。
 *
 * 交互取舍：主表只放「变量名 / 默认值 / 生效环境 / 注入方式」，各环境的覆盖值收进展开行。
 * 三列覆盖值平铺会让表格横向溢出到需要滚动，而覆盖本身是少数情况。
 *
 * 🔴 校验不阻断预览：用户边填边看结果更顺手，只有保存前才按「无 error」判断。
 */
import { computed, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import {
  ENV_NAMES,
  createDefaultEnvVariables,
  createEnvVariable,
  generateDefineSnippet,
  generateEnvDts,
  generateEnvFile,
  validateEnvVariables,
} from '@/utils/envConfigTemplate'
import type { EnvInjectMode, EnvName, EnvVariable } from '@/utils/envConfigTemplate'
import { CopyDocument, Delete, DocumentChecked, Plus, RefreshLeft } from '@element-plus/icons-vue'
import { pickSave, writeText, copyText } from '@/api/web'

defineOptions({ name: 'utility-env-config' })

const { t } = useI18n()

/** 变量列表（就地编辑） */
const variables = reactive<EnvVariable[]>(normalize(createDefaultEnvVariables()))

/** 自增 id（默认示例占用了 env-1 / env-2） */
let variableSeed = 2

/** 当前预览页签 */
const activeTab = ref('dts')

/** 校验问题 */
const issues = computed(() => validateEnvVariables(variables))

/** 问题码 → 词条键 */
const ISSUE_KEYS: Record<string, string> = {
  emptyKey: 'issueEmptyKey',
  missingPrefix: 'issueMissingPrefix',
  invalidKey: 'issueInvalidKey',
  duplicateKey: 'issueDuplicateKey',
  multiline: 'issueMultiline',
  defineIdentifier: 'issueDefineIdentifier',
  noEnv: 'issueNoEnv',
}

/** 把每个变量的覆盖值补齐成三个键，避免 v-model 拿到 undefined */
function normalize(list: EnvVariable[]): EnvVariable[] {
  list.forEach((variable) => {
    ENV_NAMES.forEach((env) => {
      if (variable.overrides[env] === undefined) {
        variable.overrides[env] = ''
      }
    })
  })
  return list
}

/** 预览页签定义 */
const tabs = computed(() => [
  {
    key: 'dts',
    file: 'env.d.ts',
    hintKey: 'tabHintDts',
    code: generateEnvDts(variables),
  },
  ...ENV_NAMES.map((env) => ({
    key: env,
    file: `.env.${env}`,
    hintKey: 'tabHintEnv',
    code: generateEnvFile(variables, env),
  })),
  {
    key: 'define',
    file: 'define.snippet.ts',
    hintKey: 'tabHintDefine',
    code: generateDefineSnippet(variables),
  },
])

/** 当前页签 */
const currentTab = computed(() => tabs.value.find((tab) => tab.key === activeTab.value) ?? tabs.value[0])

/** 新增一条变量 */
function addVar(): void {
  variableSeed += 1
  variables.push(normalize([createEnvVariable(`env-new-${variableSeed}`)])[0])
}

/** 删除变量 */
function removeVar(index: number): void {
  variables.splice(index, 1)
}

/** 恢复示例 */
function reset(): void {
  variables.splice(0, variables.length, ...normalize(createDefaultEnvVariables()))
}

/** 生效环境变更（EP 的 modelValue 是宽类型，这里收回窄类型） */
function setEnvs(row: EnvVariable, value: (string | number | boolean)[]): void {
  row.envs = value as EnvName[]
}

/** 注入方式变更 */
function setMode(row: EnvVariable, value: unknown): void {
  row.mode = (value === 'define' ? 'define' : 'env') as EnvInjectMode
}

/** 覆盖值变更 */
function setOverride(row: EnvVariable, env: EnvName, value: string): void {
  row.overrides[env] = value
}

/** 问题描述（带变量名） */
function issueText(code: string, index: number): string {
  const name = variables[index]?.key?.trim()
  const message = t(`pages.envConfig.${ISSUE_KEYS[code] ?? 'issueTitle'}`)
  return name ? `${name}: ${message}` : message
}

/** 复制当前页签 */
async function copyCurrent(): Promise<void> {
  try {
    await copyText(currentTab.value.code)
    ElMessage.success(t('pages.envConfig.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.envConfig.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 保存当前页签 */
async function saveCurrent(): Promise<void> {
  if (!isHostAvailable()) {
    ElMessage.warning(t('pages.envConfig.hostUnavailable'))
    return
  }

  try {
    const picked = await pickSave({
      title: t('pages.envConfig.saveTitle'),
      fileName: currentTab.value.file,
      filter: t('pages.envConfig.filterAny'),
    })
    if (!picked?.item) {
      return
    }

    await writeText(picked.item, currentTab.value.code)
    ElMessage.success(t('pages.envConfig.saved', { path: picked.item.path }))
  } catch (error) {
    ElMessage.error(t('pages.envConfig.saveFailed', { msg: formatHostError(error) }))
  }
}
</script>

<template>
  <div class="env-page">
    <el-card shadow="never" class="panel">
      <div class="toolbar">
        <el-button size="small" type="primary" plain :icon="Plus" @click="addVar">
          {{ t('pages.envConfig.addVar') }}
        </el-button>
        <el-button size="small" text :icon="RefreshLeft" @click="reset">{{ t('pages.envConfig.reset') }}</el-button>
        <span class="count">{{ variables.length }}</span>
      </div>

      <el-alert
        v-if="issues.length > 0"
        type="warning"
        :closable="false"
        show-icon
        class="issues"
        :title="t('pages.envConfig.issueTitle')"
      >
        <ul class="issue-list">
          <li v-for="(issue, index) in issues" :key="index">{{ issueText(issue.code, issue.index) }}</li>
        </ul>
      </el-alert>

      <el-empty v-if="variables.length === 0" :description="t('pages.envConfig.emptyVars')" :image-size="72" />

      <el-table v-else :data="variables" size="small" class="var-table">
        <el-table-column type="expand">
          <template #default="{ row }">
            <div class="override-grid">
              <div v-for="env in ENV_NAMES" :key="env" class="override-item">
                <span class="override-label">{{ env }}</span>
                <el-input
                  :model-value="row.overrides[env] ?? ''"
                  size="small"
                  :placeholder="t('pages.envConfig.overrideHint')"
                  @update:model-value="(value: string) => setOverride(row, env, value)"
                />
              </div>
            </div>
          </template>
        </el-table-column>

        <el-table-column :label="t('pages.envConfig.colKey')" min-width="200">
          <template #default="{ row }">
            <el-input v-model="row.key" size="small" :placeholder="t('pages.envConfig.keyPlaceholder')" />
          </template>
        </el-table-column>

        <el-table-column :label="t('pages.envConfig.colValue')" min-width="180">
          <template #default="{ row }">
            <el-input v-model="row.value" size="small" :placeholder="t('pages.envConfig.valuePlaceholder')" />
          </template>
        </el-table-column>

        <el-table-column :label="t('pages.envConfig.colEnvs')" width="230">
          <template #default="{ row }">
            <el-select
              :model-value="row.envs"
              multiple
              collapse-tags
              collapse-tags-tooltip
              size="small"
              class="env-select"
              @update:model-value="(value: (string | number | boolean)[]) => setEnvs(row, value)"
            >
              <el-option v-for="env in ENV_NAMES" :key="env" :label="env" :value="env" />
            </el-select>
          </template>
        </el-table-column>

        <el-table-column :label="t('pages.envConfig.colMode')" width="140">
          <template #default="{ row }">
            <el-select :model-value="row.mode" size="small" @update:model-value="(value: string) => setMode(row, value)">
              <el-option :label="t('pages.envConfig.modeEnv')" value="env" />
              <el-option :label="t('pages.envConfig.modeDefine')" value="define" />
            </el-select>
          </template>
        </el-table-column>

        <el-table-column :label="t('pages.envConfig.colActions')" width="80" align="right">
          <template #default="{ $index }">
            <el-button link type="danger" size="small" :icon="Delete" @click="removeVar($index)">
              {{ t('pages.envConfig.removeVar') }}
            </el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card shadow="never" class="out-card">
      <el-tabs v-model="activeTab" class="out-tabs">
        <el-tab-pane v-for="tab in tabs" :key="tab.key" :name="tab.key">
          <template #label>
            <span class="tab-label">{{ tab.file }}</span>
          </template>

          <div class="code-head">
            <span class="note">{{ t(`pages.envConfig.${tab.hintKey}`) }}</span>
            <div class="code-actions">
              <el-button size="small" :icon="CopyDocument" @click="copyCurrent">{{ t('pages.envConfig.copy') }}</el-button>
              <el-button size="small" type="primary" :icon="DocumentChecked" @click="saveCurrent">
                {{ t('pages.envConfig.save') }}
              </el-button>
            </div>
          </div>

          <pre class="code">{{ tab.code }}</pre>
        </el-tab-pane>
      </el-tabs>
    </el-card>

    <div class="note-block">
      <span class="note-title">{{ t('pages.envConfig.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.envConfig.notePrefix') }}</li>
        <li>{{ t('pages.envConfig.noteQuote') }}</li>
        <li>{{ t('pages.envConfig.noteDts') }}</li>
        <li>{{ t('pages.envConfig.noteDefine') }}</li>
        <li>{{ t('pages.envConfig.noteEnvFile') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.env-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;
  max-height: 46vh;
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
    padding: 10px 16px;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
}

.count {
  margin-left: auto;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.issues {
  margin-bottom: 8px;
}

.issue-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.var-table {
  width: 100%;

  :deep(.el-table__cell) {
    padding: 4px 0;
  }
}

.override-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: 8px 16px;
  padding: 6px 12px 10px 48px;
}

.override-item {
  display: flex;
  align-items: center;
  gap: 8px;
}

.override-label {
  width: 84px;
  flex-shrink: 0;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.env-select {
  width: 100%;
}

.out-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 0 16px 12px;
  }
}

.out-tabs {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-tabs__content) {
    flex: 1;
    min-height: 0;
  }

  :deep(.el-tab-pane) {
    height: 100%;
    display: flex;
    flex-direction: column;
    min-height: 0;
  }
}

.tab-label {
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
}

.code-head {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 6px;
}

.note {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.code-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.code {
  flex: 1;
  min-height: 0;
  margin: 0;
  padding: 12px 14px;
  border-radius: 8px;
  border: 1px solid var(--el-border-color-lighter);
  background: var(--el-fill-color-lighter);
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-primary);
  white-space: pre;
  overflow: auto;
}

.note-block {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
