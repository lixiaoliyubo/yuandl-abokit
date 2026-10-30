<script setup lang="ts">
/**
 * Vite 配置生成器（#61）—— 纯前端，生成逻辑全在 `utils/viteConfigTemplate.ts`。
 *
 * 页面分三段：参数区（分区勾选）、代理规则表、输出区（可编辑 CodeEditor）。
 * 🔴 参数一改就重新生成并覆盖输出：手工改过的内容会丢，所以输出区上方常驻一句提示。
 *    反过来「参数变了但输出还是旧的」更糟 —— 用户会保存一份与参数不符的配置。
 */
import { computed, reactive, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import {
  DEFAULT_VITE_CONFIG,
  createProxyRule,
  generateViteConfig,
  validateViteConfig,
  viteConfigDependencies,
} from '@/utils/viteConfigTemplate'
import type { ViteChunkKey, ViteConfigOptions } from '@/utils/viteConfigTemplate'
import { CopyDocument, Delete, DocumentChecked, Plus, RefreshLeft } from '@element-plus/icons-vue'
import { pickSave, writeText, copyText } from '@/api/web'

defineOptions({ name: 'utility-vite-config' })

const { t } = useI18n()

/** 参数（就地编辑；恢复默认时整体覆盖） */
const options = reactive<ViteConfigOptions>(cloneDefault())

/** 代理规则自增 id */
let ruleSeed = 0

/** 分包组可选项 */
const chunkOptions: { key: ViteChunkKey; labelKey: string }[] = [
  { key: 'vue', labelKey: 'pages.viteConfig.chunkVue' },
  { key: 'elementPlus', labelKey: 'pages.viteConfig.chunkElement' },
  { key: 'vendor', labelKey: 'pages.viteConfig.chunkVendor' },
]

/** 构建目标可选项（`modules` 是 Vite 的默认语义：支持 ESM 的浏览器） */
const targetOptions = ['es2015', 'es2020', 'esnext', 'modules'] as const

/** 生成的配置文本（可被用户编辑） */
const code = ref(generateViteConfig(options))

/** 参数校验问题 */
const issues = computed(() => validateViteConfig(options))

/** 需要安装的依赖 */
const deps = computed(() => viteConfigDependencies(options))

/** 问题码 → 词条键 */
const ISSUE_KEYS: Record<string, string> = {
  port: 'issuePort',
  proxyPrefix: 'issueProxyPrefix',
  proxyTarget: 'issueProxyTarget',
  proxyDuplicate: 'issueProxyDuplicate',
  aliasDir: 'issueAliasDir',
  envPrefix: 'issueEnvPrefix',
  chunkEmpty: 'issueChunkEmpty',
}

/** 拷贝默认参数（`structuredClone` 对 reactive 代理对象不友好，走 JSON） */
function cloneDefault(): ViteConfigOptions {
  return JSON.parse(JSON.stringify(DEFAULT_VITE_CONFIG)) as ViteConfigOptions
}

// 参数变化即重算：深监听走序列化，避免逐字段写 watch
watch(
  () => JSON.stringify(options),
  () => {
    code.value = generateViteConfig(options)
  },
)

/** 添加一条代理规则 */
function addRule(): void {
  ruleSeed += 1
  options.proxy.push(createProxyRule(`rule-${ruleSeed}`))
}

/** 删除代理规则 */
function removeRule(index: number): void {
  options.proxy.splice(index, 1)
}

/** 恢复默认参数 */
function reset(): void {
  Object.assign(options, cloneDefault())
  options.proxy.splice(0, options.proxy.length, ...cloneDefault().proxy)
}

/** 复制生成结果 */
async function copy(): Promise<void> {
  try {
    await copyText(code.value)
    ElMessage.success(t('pages.viteConfig.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.viteConfig.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 保存到磁盘（桌面端走宿主另存对话框） */
async function save(): Promise<void> {
  if (!isHostAvailable()) {
    ElMessage.warning(t('pages.viteConfig.hostUnavailable'))
    return
  }

  try {
    const picked = await pickSave({
      title: t('pages.viteConfig.saveTitle'),
      fileName: 'vite.config.ts',
      filter: t('pages.viteConfig.filterTs'),
    })
    if (!picked?.item) {
      return
    }

    await writeText(picked.item, code.value)
    ElMessage.success(t('pages.viteConfig.saved', { path: picked.item.path }))
  } catch (error) {
    ElMessage.error(
      t('pages.viteConfig.saveFailed', { msg: formatHostError(error) }),
    )
  }
}
</script>

<template>
  <div class="vite-config-page">
    <el-card shadow="never" class="panel">
      <!-- 服务器 -->
      <div class="section">
        <div class="section-title">{{ t('pages.viteConfig.sectionServer') }}</div>
        <div class="field-row">
          <span class="label">{{ t('pages.viteConfig.port') }}</span>
          <el-input-number v-model="options.serverPort" :min="1" :max="65535" :step="1" controls-position="right" class="num" />
          <el-checkbox v-model="options.serverHost">{{ t('pages.viteConfig.host') }}</el-checkbox>
          <el-checkbox v-model="options.serverOpen">{{ t('pages.viteConfig.open') }}</el-checkbox>
        </div>
        <div class="hint">{{ t('pages.viteConfig.hostHint') }}</div>
      </div>

      <!-- 别名 -->
      <div class="section">
        <div class="section-title">{{ t('pages.viteConfig.sectionResolve') }}</div>
        <div class="field-row">
          <el-checkbox v-model="options.aliasAt">{{ t('pages.viteConfig.aliasAt') }}</el-checkbox>
          <span class="label">{{ t('pages.viteConfig.aliasDir') }}</span>
          <el-input v-model="options.aliasDir" :disabled="!options.aliasAt" class="dir-input" />
        </div>
        <div class="hint">{{ t('pages.viteConfig.aliasHint') }}</div>
      </div>

      <!-- 代理 -->
      <div class="section">
        <div class="section-title">
          {{ t('pages.viteConfig.sectionProxy') }}
          <el-button link type="primary" size="small" :icon="Plus" @click="addRule">
            {{ t('pages.viteConfig.proxyAdd') }}
          </el-button>
        </div>
        <div v-if="options.proxy.length === 0" class="hint">{{ t('pages.viteConfig.proxyEmpty') }}</div>
        <el-table v-else :data="options.proxy" size="small" class="proxy-table">
          <el-table-column :label="t('pages.viteConfig.proxyPrefix')" width="150">
            <template #default="{ row }">
              <el-input v-model="row.prefix" size="small" :placeholder="t('pages.viteConfig.prefixHint')" />
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.viteConfig.proxyTarget')" min-width="220">
            <template #default="{ row }">
              <el-input v-model="row.target" size="small" :placeholder="t('pages.viteConfig.targetHint')" />
            </template>
          </el-table-column>
          <el-table-column label="changeOrigin" width="130" align="center">
            <template #default="{ row }">
              <el-checkbox v-model="row.changeOrigin" />
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.viteConfig.stripPrefix')" width="150" align="center">
            <template #default="{ row }">
              <el-checkbox v-model="row.stripPrefix" />
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.viteConfig.ignoreCert')" width="150" align="center">
            <template #default="{ row }">
              <el-checkbox v-model="row.ignoreCert" />
            </template>
          </el-table-column>
          <el-table-column width="80" align="right">
            <template #default="{ $index }">
              <el-button link type="danger" size="small" :icon="Delete" @click="removeRule($index)">
                {{ t('pages.viteConfig.proxyRemove') }}
              </el-button>
            </template>
          </el-table-column>
        </el-table>
      </div>

      <!-- 构建 -->
      <div class="section">
        <div class="section-title">{{ t('pages.viteConfig.sectionBuild') }}</div>
        <div class="field-row">
          <span class="label">{{ t('pages.viteConfig.buildTarget') }}</span>
          <el-select v-model="options.buildTarget" class="sel" size="small">
            <el-option v-for="item in targetOptions" :key="item" :label="item" :value="item" />
          </el-select>
          <el-checkbox v-model="options.sourcemap">{{ t('pages.viteConfig.sourcemap') }}</el-checkbox>
          <el-checkbox v-model="options.manualChunks">{{ t('pages.viteConfig.manualChunks') }}</el-checkbox>
        </div>
        <div v-if="options.manualChunks" class="field-row">
          <span class="label">{{ t('pages.viteConfig.chunks') }}</span>
          <el-checkbox-group v-model="options.chunks" size="small">
            <el-checkbox v-for="item in chunkOptions" :key="item.key" :value="item.key">
              {{ t(item.labelKey) }}
            </el-checkbox>
          </el-checkbox-group>
        </div>
      </div>

      <!-- 插件 -->
      <div class="section">
        <div class="section-title">{{ t('pages.viteConfig.sectionPlugins') }}</div>
        <div class="field-row">
          <el-checkbox v-model="options.plugins.vue">{{ t('pages.viteConfig.pluginVue') }}</el-checkbox>
          <el-checkbox v-model="options.plugins.vueJsx">{{ t('pages.viteConfig.pluginVueJsx') }}</el-checkbox>
          <el-checkbox v-model="options.plugins.autoImport">{{ t('pages.viteConfig.pluginAutoImport') }}</el-checkbox>
          <el-checkbox v-model="options.plugins.components">{{ t('pages.viteConfig.pluginComponents') }}</el-checkbox>
        </div>
        <div class="hint">{{ t('pages.viteConfig.pluginComponentsHint') }}</div>
      </div>

      <!-- 环境变量 -->
      <div class="section">
        <div class="section-title">{{ t('pages.viteConfig.sectionEnv') }}</div>
        <div class="field-row">
          <span class="label">envPrefix</span>
          <el-input v-model="options.envPrefix" class="dir-input" placeholder="VITE_" />
        </div>
        <div class="hint">{{ t('pages.viteConfig.envPrefixHint') }}</div>
      </div>

      <el-alert
        v-if="issues.length > 0"
        type="warning"
        :closable="false"
        show-icon
        class="issues"
        :title="t('pages.viteConfig.issueTitle')"
      >
        <ul class="issue-list">
          <li v-for="(issue, index) in issues" :key="index">
            {{ t(`pages.viteConfig.${ISSUE_KEYS[issue.code] ?? 'issueTitle'}`) }}
          </li>
        </ul>
      </el-alert>
    </el-card>

    <el-card shadow="never" class="out-card">
      <template #header>
        <div class="out-head">
          <span class="out-title">{{ t('pages.viteConfig.outputTitle') }}</span>
          <span class="out-hint">{{ t('pages.viteConfig.outputHint') }}</span>
          <div class="out-actions">
            <el-button text size="small" :icon="RefreshLeft" @click="reset">{{ t('pages.viteConfig.reset') }}</el-button>
            <el-button size="small" :icon="CopyDocument" @click="copy">{{ t('pages.viteConfig.copy') }}</el-button>
            <el-button type="primary" size="small" :icon="DocumentChecked" @click="save">{{ t('pages.viteConfig.save') }}</el-button>
          </div>
        </div>
      </template>

      <div class="deps">
        <span class="deps-label">{{ t('pages.viteConfig.depsTitle') }}</span>
        <code v-if="deps.length > 0" class="deps-code">npm i -D {{ deps.join(' ') }}</code>
        <span v-else class="deps-empty">—</span>
        <span class="deps-hint">{{ t('pages.viteConfig.depsHint') }}</span>
      </div>

      <div class="editor-wrap">
        <CodeEditor v-model="code" language="typescript" />
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.viteConfig.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.viteConfig.noteAlias') }}</li>
        <li>{{ t('pages.viteConfig.noteProxy') }}</li>
        <li>{{ t('pages.viteConfig.noteSecure') }}</li>
        <li>{{ t('pages.viteConfig.noteChunks') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.vite-config-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;
  max-height: 48vh;
  overflow: auto;

  :deep(.el-card__body) {
    padding: 4px 16px 12px;
  }
}

.section {
  padding: 10px 0 6px;

  & + .section {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.section-title {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 14px;

  & + .field-row {
    margin-top: 8px;
  }
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.num {
  width: 110px;
}

.sel {
  width: 110px;
}

.dir-input {
  width: 180px;
}

.hint {
  margin-top: 4px;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.proxy-table {
  width: 100%;

  :deep(.el-table__cell) {
    padding: 4px 0;
  }
}

.issues {
  margin-top: 8px;
}

.issue-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.out-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__header) {
    padding: 8px 16px;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 10px 16px 12px;
  }
}

.out-head {
  display: flex;
  align-items: center;
  gap: 12px;
}

.out-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.out-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.out-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.deps {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  margin-bottom: 8px;
  font-size: var(--yd-font-xs);
}

.deps-label {
  color: var(--el-text-color-secondary);
}

.deps-code {
  padding: 2px 8px;
  border-radius: 4px;
  border: 1px solid var(--el-border-color-lighter);
  background: var(--el-fill-color-lighter);
  font-family: var(--yd-font-mono);
  color: var(--el-text-color-primary);
}

.deps-empty {
  color: var(--el-text-color-placeholder);
}

.deps-hint {
  color: var(--el-text-color-secondary);
}

.editor-wrap {
  flex: 1;
  min-height: 180px;
  min-width: 0;
}

.note {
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
