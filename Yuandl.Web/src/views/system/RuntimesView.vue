<script setup lang="ts">
/**
 * .NET / Node 运行时版本管理器（#42）。
 *
 * 数据全部来自宿主 `native.RuntimesCollect`：
 * - 版本号以 `dotnet --list-sdks` / `node -v` 的输出为准（PATH 实际生效的那份）；
 * - 注册表只用来补"装在哪儿"，两者对不上正是需要提示的 PATH 冲突场景。
 *
 * 生成 `global.json` / `.nvmrc` 只是拼文本 + 走 `file` 域落盘，不做任何环境改动。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type {
  RuntimeSharedDto,
  RuntimesCollectResultDto,
} from '@/types/host'
import { CopyDocument, MagicStick, Refresh } from '@element-plus/icons-vue'

defineOptions({ name: 'system-runtimes' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const loading = ref(false)
const data = ref<RuntimesCollectResultDto | null>(null)

/** rollForward 可选值（.NET SDK 官方支持的滚动策略） */
const ROLL_FORWARD_OPTIONS = ['latestPatch', 'latestFeature', 'latestMinor', 'latestMajor', 'disable'] as const
const rollForward = ref<string>('latestFeature')
const sdkVersion = ref('')
const nvmrcVersion = ref('')

/** 共享运行时按运行时名分组（NETCore / AspNetCore / WindowsDesktop） */
const sharedGroups = computed(() => {
  const groups = new Map<string, RuntimeSharedDto[]>()
  for (const item of data.value?.sharedRuntimes ?? []) {
    const list = groups.get(item.name) ?? []
    list.push(item)
    groups.set(item.name, list)
  }

  return [...groups.entries()]
})

/** 生成的 global.json 文本 */
const globalJsonContent = computed(() => {
  if (!sdkVersion.value) {
    return ''
  }

  return `${JSON.stringify({ sdk: { version: sdkVersion.value, rollForward: rollForward.value } }, null, 2)}\n`
})

/** 生成的 .nvmrc 文本 */
const nvmrcContent = computed(() => (nvmrcVersion.value ? `${nvmrcVersion.value}\n` : ''))

/** 采集 */
async function refresh(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.runtimes.hostUnavailable'))
    return
  }

  loading.value = true
  try {
    const result = await hostApi.native.runtimesCollect()
    data.value = result
    // 默认选中最高版本（宿主已按目录名倒序，这里再取一次最大值更稳）
    sdkVersion.value = pickLatest(result.sdks.map((item) => item.version))
    nvmrcVersion.value = pickLatest(result.nvmVersions) || result.node.version
  } catch (error) {
    ElMessage.error(t('pages.runtimes.loadFailed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
  }
}

/** 取最大版本号（按数值段比较） */
function pickLatest(versions: string[]): string {
  let best = ''
  for (const version of versions) {
    if (!best) {
      best = version
      continue
    }

    const left = version.split('.').map(Number)
    const right = best.split('.').map(Number)
    for (let i = 0; i < Math.max(left.length, right.length); i += 1) {
      const a = left[i] ?? 0
      const b = right[i] ?? 0
      if (a !== b) {
        if (a > b) {
          best = version
        }

        break
      }
    }
  }

  return best
}

/** 保存文本文件 */
async function saveText(content: string, fileName: string, title: string, filter: string): Promise<void> {
  if (!content) {
    return
  }

  try {
    const picked = await hostApi.file.pickSave({ title, fileName, filter })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, content)
    ElMessage.success(t('pages.runtimes.saved', { path: picked.path }))
  } catch (error) {
    ElMessage.error(t('pages.runtimes.saveFailed', { msg: formatHostError(error) }))
  }
}

/** 复制内容 */
async function copyContent(content: string): Promise<void> {
  if (!content) {
    return
  }

  try {
    if (hostAvailable.value) {
      await hostApi.native.copyText(content)
    } else {
      await navigator.clipboard.writeText(content)
    }

    ElMessage.success(t('pages.runtimes.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

onMounted(() => {
  void refresh()
})
</script>

<template>
  <div v-loading="loading" class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.runtimes.title') }}</span>
        <span class="subtitle">{{ t('pages.runtimes.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-button type="primary" size="small" :loading="loading" :icon="Refresh" @click="refresh">
            {{ loading ? t('pages.runtimes.refreshing') : t('pages.runtimes.refresh') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="scroll">
      <div class="grid">
        <!-- .NET -->
        <el-card shadow="never" class="panel dotnet-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.runtimes.dotnetCard') }}</span>
              <el-tag v-if="data?.dotnet.found" size="small" type="success" disable-transitions>
                {{ data.dotnet.version || t('pages.runtimes.none') }}
              </el-tag>
              <el-tag v-else size="small" type="danger" disable-transitions>{{ t('pages.runtimes.notFound') }}</el-tag>
            </div>
          </template>

          <div class="kv">
            <span class="k">{{ t('pages.runtimes.path') }}</span>
            <span class="v mono">{{ data?.dotnet.path || t('pages.runtimes.none') }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.runtimes.installRoot') }}</span>
            <span class="v mono">{{ data?.dotnetInstallRoot || t('pages.runtimes.none') }}</span>
          </div>

          <div class="inner-grid">
            <div class="inner">
              <div class="inner-title">{{ t('pages.runtimes.sdkTitle') }}</div>
              <div v-if="!data || data.sdks.length === 0" class="empty-line">{{ t('pages.runtimes.sdkEmpty') }}</div>
              <el-table v-else :data="data.sdks" size="small" stripe max-height="220">
                <el-table-column prop="version" :label="t('pages.runtimes.colVersion')" width="110" />
                <el-table-column prop="basePath" :label="t('pages.runtimes.colBasePath')" show-overflow-tooltip>
                  <template #default="{ row }">
                    <span class="mono">{{ row.basePath }}</span>
                  </template>
                </el-table-column>
              </el-table>
            </div>

            <div class="inner">
              <div class="inner-title">{{ t('pages.runtimes.sharedTitle') }}</div>
              <div v-if="sharedGroups.length === 0" class="empty-line">{{ t('pages.runtimes.sharedEmpty') }}</div>
              <div v-for="[name, list] in sharedGroups" :key="name" class="runtime-group">
                <div class="runtime-name mono">{{ name }}</div>
                <div class="runtime-versions">
                  <el-tag v-for="item in list" :key="item.version" size="small" type="info" disable-transitions>
                    {{ item.version }}
                  </el-tag>
                </div>
              </div>
            </div>
          </div>
        </el-card>

        <!-- Node -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.runtimes.nodeCard') }}</span>
              <el-tag v-if="data?.node.found" size="small" type="success" disable-transitions>
                {{ data.node.version || t('pages.runtimes.none') }}
              </el-tag>
              <el-tag v-else size="small" type="danger" disable-transitions>{{ t('pages.runtimes.notFound') }}</el-tag>
            </div>
          </template>

          <div class="kv">
            <span class="k">{{ t('pages.runtimes.path') }}</span>
            <span class="v mono">{{ data?.node.path || t('pages.runtimes.none') }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.runtimes.npmVersion') }}</span>
            <span class="v mono">{{ data?.npmVersion || t('pages.runtimes.none') }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.runtimes.nodeInstallRoot') }}</span>
            <span class="v mono">
              {{ data && data.nodeInstallRoots.length > 0 ? data.nodeInstallRoots.join(' ; ') : t('pages.runtimes.none') }}
            </span>
          </div>

          <div class="inner-title">{{ t('pages.runtimes.nvmTitle') }}</div>
          <div v-if="!data || data.nvmVersions.length === 0" class="empty-line">{{ t('pages.runtimes.nvmEmpty') }}</div>
          <div v-else class="runtime-versions">
            <el-tag v-for="version in data.nvmVersions" :key="version" size="small" disable-transitions>
              {{ version }}
            </el-tag>
          </div>
        </el-card>

        <!-- PATH -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.runtimes.pathCard') }}</span>
            </div>
          </template>
          <div class="hint">{{ t('pages.runtimes.pathHint') }}</div>

          <div v-if="!data || data.pathHits.length === 0" class="empty-line">{{ t('pages.runtimes.none') }}</div>
          <el-table v-else :data="data.pathHits" size="small" stripe max-height="200">
            <el-table-column :label="t('pages.runtimes.colKind')" width="90">
              <template #default="{ row }">
                <span class="mono">{{ row.kind }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.runtimes.colDirectory')" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono">{{ row.directory }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.runtimes.colActive')" width="100">
              <template #default="{ row }">
                <el-tag :type="row.active ? 'success' : 'info'" size="small" disable-transitions>
                  {{ row.active ? t('pages.runtimes.activeYes') : t('pages.runtimes.activeNo') }}
                </el-tag>
              </template>
            </el-table-column>
          </el-table>
        </el-card>

        <!-- 冲突 + 环境变量 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.runtimes.conflictCard') }}</span>
            </div>
          </template>

          <div v-if="!data || data.conflicts.length === 0" class="ok-line">{{ t('pages.runtimes.noConflict') }}</div>
          <div v-for="conflict in data?.conflicts ?? []" :key="conflict.kind" class="conflict">
            {{ t('pages.runtimes.conflictMultiple', { kind: conflict.kind, count: conflict.paths.length, winner: conflict.winner }) }}
            <div v-for="path in conflict.paths" :key="path" class="conflict-path mono">· {{ path }}</div>
          </div>

          <div class="inner-title">{{ t('pages.runtimes.envCard') }}</div>
          <div v-if="!data || data.envVars.length === 0" class="empty-line">{{ t('pages.runtimes.envEmpty') }}</div>
          <div v-for="item in data?.envVars ?? []" :key="item.name" class="kv">
            <span class="k mono">{{ item.name }}</span>
            <span class="v mono">{{ item.value }}</span>
          </div>
        </el-card>

        <!-- 生成锁定文件 -->
        <el-card shadow="never" class="panel generate-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.runtimes.generateCard') }}</span>
            </div>
          </template>
          <div class="hint">{{ t('pages.runtimes.generateHint') }}</div>

          <div class="gen-row">
            <span class="k">{{ t('pages.runtimes.globalJsonSdk') }}</span>
            <el-select v-model="sdkVersion" size="small" class="gen-select" :placeholder="t('pages.runtimes.noSdk')">
              <el-option v-for="sdk in data?.sdks ?? []" :key="sdk.version" :label="sdk.version" :value="sdk.version" />
            </el-select>
            <el-select v-model="rollForward" size="small" class="gen-select">
              <el-option v-for="option in ROLL_FORWARD_OPTIONS" :key="option" :label="option" :value="option" />
            </el-select>
            <el-button size="small" :disabled="!globalJsonContent" :icon="MagicStick" @click="saveText(globalJsonContent, 'global.json', t('pages.runtimes.saveGlobalJsonTitle'), 'JSON (*.json)|*.json|所有文件 (*.*)|*.*')">
              {{ t('pages.runtimes.generateGlobalJson') }}
            </el-button>
            <el-button size="small" text :disabled="!globalJsonContent" :icon="CopyDocument" @click="copyContent(globalJsonContent)">
              {{ t('pages.runtimes.copyContent') }}
            </el-button>
          </div>

          <div class="gen-row">
            <span class="k">{{ t('pages.runtimes.nvmrcVersion') }}</span>
            <el-input v-model="nvmrcVersion" size="small" class="gen-select" placeholder="20.11.1" />
            <el-button size="small" :disabled="!nvmrcContent" :icon="MagicStick" @click="saveText(nvmrcContent, '.nvmrc', t('pages.runtimes.saveNvmrcTitle'), '所有文件 (*.*)|*.*')">
              {{ t('pages.runtimes.generateNvmrc') }}
            </el-button>
            <el-button size="small" text :disabled="!nvmrcContent" :icon="CopyDocument" @click="copyContent(nvmrcContent)">
              {{ t('pages.runtimes.copyContent') }}
            </el-button>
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
}

.scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--yd-space-3);
  align-items: start;
}

.dotnet-card {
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

.inner-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--yd-space-3);
  margin-top: var(--yd-space-1);
}

.inner-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
  margin-top: var(--yd-space-1);
}

.inner {
  min-width: 0;
}

.kv {
  display: flex;
  gap: var(--yd-space-2);
  font-size: var(--yd-font-xs);
  align-items: baseline;
}

.k {
  color: var(--el-text-color-secondary);
  white-space: nowrap;
  flex: none;
}

.v {
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.runtime-group {
  margin-bottom: var(--yd-space-2);
}

.runtime-name {
  color: var(--el-text-color-secondary);
  margin-bottom: 4px;
}

.runtime-versions {
  display: flex;
  flex-wrap: wrap;
  gap: var(--yd-space-1);
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.ok-line {
  font-size: var(--yd-font-xs);
  color: var(--el-color-success);
}

.conflict {
  font-size: var(--yd-font-xs);
  color: var(--el-color-warning);
}

.conflict-path {
  color: var(--el-text-color-secondary);
  margin-left: var(--yd-space-2);
}

.generate-card {
  grid-column: 1 / -1;
}

.gen-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.gen-select {
  width: 160px;
}

@media (max-width: 1180px) {
  .grid,
  .inner-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
