<script setup lang="ts">
/**
 * 依赖树与锁文件审计（#52）。
 *
 * 两个问题一次回答：**装了些什么**（重复版本 / 脏条目 / 未解析的声明），
 * 以及**某个包是谁引入的**（从 package.json 到它的最短链）。
 * 全部由宿主只读解析锁文件，不需要本机装 npm / pnpm / yarn。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { DependencyExplainResultDto, DependencyTreeResultDto } from '@/types/host'
import { CopyDocument, FolderOpened, Search } from '@element-plus/icons-vue'

defineOptions({ name: 'files-dep-tree' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const projectPath = ref('')
const maxDuplicates = ref(40)
const loading = ref(false)
const data = ref<DependencyTreeResultDto | null>(null)

const explainName = ref('')
const explaining = ref(false)
const chainResult = ref<DependencyExplainResultDto | null>(null)

/** 概览数字格 */
const stats = computed(() => [
  { label: t('pages.depTree.statNodes'), value: data.value?.nodeCount ?? 0 },
  { label: t('pages.depTree.statNames'), value: data.value?.uniqueNameCount ?? 0 },
  { label: t('pages.depTree.statDuplicates'), value: data.value?.duplicateNameCount ?? 0, warn: (data.value?.duplicateNameCount ?? 0) > 0 },
  { label: t('pages.depTree.statEdges'), value: data.value?.edgeCount ?? 0 },
  { label: t('pages.depTree.statDirect'), value: data.value?.directCount ?? 0 },
  { label: t('pages.depTree.statUnreachable'), value: data.value?.unreachableCount ?? 0, warn: (data.value?.unreachableCount ?? 0) > 0 },
])

/** 版本严重度：同名字版本越多越值得处理 */
function severityOf(versionCount: number): 'danger' | 'warning' | 'info' {
  if (versionCount >= 3) {
    return 'danger'
  }

  return versionCount === 2 ? 'warning' : 'info'
}

/** 选择项目目录 */
async function pickProject(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.depTree.pickTitle') })
    if (!picked?.path) {
      return
    }

    projectPath.value = picked.path
    await inspect()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 执行审计 */
async function inspect(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.depTree.hostUnavailable'))
    return
  }

  if (!projectPath.value.trim()) {
    ElMessage.warning(t('pages.depTree.pathRequired'))
    return
  }

  loading.value = true
  data.value = null
  chainResult.value = null
  try {
    data.value = await hostApi.native.depTreeInspect(projectPath.value.trim(), maxDuplicates.value)
  } catch (error) {
    ElMessage.error(t('pages.depTree.failed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
  }
}

/** 查阅某个包的引入链 */
async function explain(name: string): Promise<void> {
  const target = name.trim()
  if (!target) {
    ElMessage.warning(t('pages.depTree.packageRequired'))
    return
  }

  if (!hostAvailable.value || !data.value) {
    return
  }

  explainName.value = target
  explaining.value = true
  chainResult.value = null
  try {
    chainResult.value = await hostApi.native.depTreeExplain(data.value.projectDir, target)
  } catch (error) {
    ElMessage.error(t('pages.depTree.explainFailed', { msg: formatHostError(error) }))
  } finally {
    explaining.value = false
  }
}

/** 把警告条按 label 拆开（<c>label:value</c> 形式） */
const warnings = computed(() => {
  const list = data.value?.warnings ?? []
  return {
    unresolved: Number(list.find((text) => text.startsWith('unresolved:'))?.split(':')[1] ?? 0),
    links: list.filter((text) => text.startsWith('link:')).map((text) => text.slice(5)),
  }
})

/** 复制文本 */
async function copy(text: string): Promise<void> {
  if (!text) {
    return
  }

  try {
    await hostApi.native.copyText(text)
    ElMessage.success(t('pages.depTree.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.depTree.title') }}</span>
        <span class="subtitle">{{ t('pages.depTree.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-input
            v-model="projectPath"
            size="small"
            class="path-input"
            :placeholder="t('pages.depTree.pathPlaceholder')"
            clearable
            @keyup.enter="inspect"
          />
          <el-select v-model="maxDuplicates" size="small" class="top-select">
            <el-option :label="t('pages.depTree.dup20')" :value="20" />
            <el-option :label="t('pages.depTree.dup40')" :value="40" />
            <el-option :label="t('pages.depTree.dup100')" :value="100" />
          </el-select>
          <el-button size="small" :icon="FolderOpened" @click="pickProject">{{ t('pages.depTree.pick') }}</el-button>
          <el-button size="small" type="primary" :loading="loading" @click="inspect">
            {{ t('pages.depTree.inspect') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div v-loading="loading" class="scroll">
      <div v-if="!data" class="placeholder">
        <span>{{ t('pages.depTree.placeholder') }}</span>
      </div>

      <div v-else class="grid">
        <!-- 概览 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.depTree.overviewCard') }}</span>
              <el-tag size="small" type="info" disable-transitions class="head-right">
                {{ data.lockKind }} · {{ data.lockVersion }}
              </el-tag>
            </div>
          </template>

          <div class="kv">
            <span class="k">{{ t('pages.depTree.fieldProject') }}</span>
            <span class="v ellipsis">{{ data.projectName || '—' }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.depTree.fieldVersion') }}</span>
            <span class="v mono">{{ data.projectVersion || '—' }}</span>
          </div>
          <div class="kv wide">
            <span class="k">{{ t('pages.depTree.fieldLock') }}</span>
            <span class="v mono ellipsis">{{ data.lockFile }}</span>
          </div>

          <div class="stats-grid">
            <div v-for="item in stats" :key="item.label" class="stat">
              <span class="stat-value" :class="{ warn: item.warn }">{{ item.value.toLocaleString() }}</span>
              <span class="stat-label">{{ item.label }}</span>
            </div>
          </div>
        </el-card>

        <!-- 提示 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.depTree.adviceCard') }}</span>
            </div>
          </template>

          <div v-if="data.duplicateNameCount === 0 && data.missingCount === 0 && data.unreachableCount === 0" class="advice ok">
            {{ t('pages.depTree.adviceClean') }}
          </div>
          <div v-if="data.duplicateNameCount > 0" class="advice warn">
            {{ t('pages.depTree.adviceDuplicate', { count: data.duplicateNameCount }) }}
          </div>
          <div v-if="data.missingCount > 0" class="advice error">
            {{ t('pages.depTree.adviceMissing', { count: data.missingCount }) }}
          </div>
          <div v-if="data.unreachableCount > 0" class="advice warn">
            {{ t('pages.depTree.adviceUnreachable', { count: data.unreachableCount }) }}
          </div>
          <div v-if="warnings.unresolved > 0" class="advice">
            {{ t('pages.depTree.adviceUnresolved', { count: warnings.unresolved }) }}
          </div>
          <div v-if="warnings.links.length > 0" class="advice">
            {{ t('pages.depTree.adviceLinks', { count: warnings.links.length }) }}
          </div>
          <div v-if="data.unreachableSample.length > 0" class="sample mono">
            {{ data.unreachableSample.join('  ·  ') }}
          </div>
          <div class="hint">{{ t('pages.depTree.elapsed', { ms: data.elapsedMs }) }}</div>
        </el-card>

        <!-- 重复包 -->
        <el-card shadow="never" class="panel wide-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.depTree.dupCard') }}</span>
              <span class="head-right hint">{{ t('pages.depTree.dupHint') }}</span>
            </div>
          </template>

          <div v-if="data.duplicates.length === 0" class="empty-line">{{ t('pages.depTree.dupEmpty') }}</div>
          <el-table v-else :data="data.duplicates" size="small" stripe max-height="380">
            <el-table-column type="expand">
              <template #default="{ row }">
                <div class="occ-list">
                  <div v-for="occurrence in row.versions" :key="occurrence.version" class="occ">
                    <el-tag size="small" disable-transitions class="occ-version">{{ occurrence.version }}</el-tag>
                    <span class="occ-meta">{{ t('pages.depTree.occCount', { count: occurrence.count }) }}</span>
                    <span class="occ-path mono ellipsis">{{ occurrence.path }}</span>
                    <span class="occ-req">
                      <template v-if="occurrence.requiredByCount === 0">{{ t('pages.depTree.occRoot') }}</template>
                      <template v-else>
                        {{ t('pages.depTree.occRequiredBy', { count: occurrence.requiredByCount }) }}
                        {{ occurrence.requiredBySample.join(', ') }}
                      </template>
                    </span>
                  </div>
                </div>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.depTree.colName')" min-width="240">
              <template #default="{ row }">
                <span class="mono">{{ row.name }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.depTree.colVersions')" width="130">
              <template #default="{ row }">
                <el-tag size="small" :type="severityOf(row.versionCount)" disable-transitions>
                  {{ row.versionCount }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.depTree.colEntries')" width="100" prop="totalCount" />
            <el-table-column :label="t('pages.depTree.colAction')" width="120">
              <template #default="{ row }">
                <el-button link size="small" type="primary" @click="explain(row.name)">
                  {{ t('pages.depTree.explainAction') }}
                </el-button>
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <!-- 直接依赖 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.depTree.directCard') }}</span>
              <span class="head-right hint">{{ t('pages.depTree.directHint', { dev: data.devDirectCount }) }}</span>
            </div>
          </template>

          <div v-if="data.direct.length === 0" class="empty-line">{{ t('pages.depTree.directEmpty') }}</div>
          <el-table v-else :data="data.direct" size="small" stripe max-height="300">
            <el-table-column :label="t('pages.depTree.colName')" min-width="160" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono">{{ row.name }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.depTree.colRange')" width="110" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono muted">{{ row.range || '—' }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.depTree.colResolved')" width="110">
              <template #default="{ row }">
                <span v-if="row.resolvedVersion" class="mono">{{ row.resolvedVersion }}</span>
                <el-tag v-else size="small" type="danger" disable-transitions>{{ t('pages.depTree.notInstalled') }}</el-tag>
              </template>
            </el-table-column>
            <el-table-column width="80">
              <template #default="{ row }">
                <el-tag v-if="row.dev" size="small" type="info" disable-transitions>dev</el-tag>
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <!-- 引入链 -->
        <el-card shadow="never" class="panel" v-loading="explaining">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.depTree.chainCard') }}</span>
              <span class="head-right hint">{{ t('pages.depTree.chainHint') }}</span>
            </div>
          </template>

          <div class="chain-input">
            <el-input
              v-model="explainName"
              size="small"
              :placeholder="t('pages.depTree.chainPlaceholder')"
              clearable
              @keyup.enter="explain(explainName)"
            />
            <el-button size="small" type="primary" :icon="Search" @click="explain(explainName)">
              {{ t('pages.depTree.chainQuery') }}
            </el-button>
          </div>

          <div v-if="!chainResult" class="empty-line">{{ t('pages.depTree.chainEmpty') }}</div>
          <div v-else-if="chainResult.chains.length === 0" class="empty-line">
            {{ t('pages.depTree.chainNone', { name: chainResult.packageName }) }}
          </div>
          <div v-else class="chain-list">
            <div v-for="chain in chainResult.chains" :key="chain.version + chain.path" class="chain">
              <div class="chain-head">
                <el-tag size="small" disable-transitions class="occ-version">{{ chain.version }}</el-tag>
                <span class="mono ellipsis chain-path">{{ chain.path }}</span>
                <el-button link size="small" class="chain-copy" :icon="CopyDocument" @click="copy(chain.path)">
                  {{ t('pages.depTree.copyPath') }}
                </el-button>
              </div>
              <div class="chain-steps">
                <template v-for="(step, index) in chain.steps" :key="step.path + index">
                  <span v-if="index > 0" class="arrow">→</span>
                  <span class="step">
                    <span class="step-name mono">{{ step.name }}</span>
                    <span class="step-version mono">@{{ step.version }}</span>
                  </span>
                </template>
              </div>
            </div>
          </div>
        </el-card>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.header-card {
  flex: none;

  :deep(.el-card__body) {
    padding: var(--yd-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.path-input {
  width: 320px;
}

.top-select {
  width: 130px;
}

.scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.placeholder {
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
}

.grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--yd-space-3);
  align-items: start;
}

.wide-card {
  grid-column: 1 / -1;
}

.panel {
  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
  }
}

.card-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.card-title {
  font-weight: 600;
}

.head-right {
  margin-left: auto;
}

.kv {
  display: flex;
  gap: var(--yd-space-2);
  font-size: var(--yd-font-xs);
  align-items: baseline;
  min-width: 0;
}

.k {
  color: var(--el-text-color-secondary);
  white-space: nowrap;
  flex: none;
}

.v {
  color: var(--el-text-color-regular);
  min-width: 0;
}

.ellipsis {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.muted {
  color: var(--el-text-color-secondary);
}

.stats-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--yd-space-2);
}

.stat {
  display: flex;
  flex-direction: column;
}

.stat-value {
  font-size: 18px;
  font-weight: 600;
  color: var(--el-text-color-primary);

  &.warn {
    color: var(--el-color-warning);
  }
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.advice {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  line-height: 1.7;

  &.warn {
    color: var(--el-color-warning);
  }

  &.error {
    color: var(--el-color-danger);
  }
}

.sample {
  color: var(--el-text-color-secondary);
  word-break: break-all;
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.occ-list {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
  padding: var(--yd-space-2) var(--yd-space-3);
}

.occ {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  min-width: 0;
  font-size: var(--yd-font-xs);
}

.occ-version {
  flex: none;
}

.occ-meta {
  flex: none;
  color: var(--el-text-color-secondary);
}

.occ-path {
  min-width: 0;
  max-width: 46%;
  color: var(--el-text-color-regular);
}

.occ-req {
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.chain-input {
  display: flex;
  gap: var(--yd-space-2);
}

.chain-list {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.chain {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--yd-space-2);
  background: var(--el-fill-color-lighter);
}

.chain-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  min-width: 0;
}

.chain-path {
  min-width: 0;
  color: var(--el-text-color-secondary);
}

.chain-copy {
  margin-left: auto;
  flex: none;
}

.chain-steps {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px;
  margin-top: var(--yd-space-1);
}

.step-name {
  color: var(--el-text-color-primary);
}

.step-version {
  color: var(--el-color-primary);
}

.arrow {
  color: var(--el-text-color-placeholder);
  font-size: var(--yd-font-xs);
}

@media (max-width: 1180px) {
  .grid {
    grid-template-columns: minmax(0, 1fr);
  }

  .wide-card {
    grid-column: auto;
  }

  .path-input {
    width: 200px;
  }
}
</style>
