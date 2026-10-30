<script setup lang="ts">
/**
 * Git 仓库体检（#50）。
 *
 * 全部数据来自宿主对 `.git` 的只读解析（不依赖本机装没装 Git）。
 * 大对象排行里的 sha 可直接拿去 `git rev-list --objects --all` 里定位路径。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import type { GitHealthResultDto } from '@/types/host'
import { FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'files-git-health' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))
const repoPath = ref('')
const topCount = ref(20)
const loading = ref(false)
const data = ref<GitHealthResultDto | null>(null)

/** 体积占比（百分比，用于进度条） */
const packPercent = computed(() => {
  const total = data.value?.totalBytes ?? 0
  if (total <= 0) {
    return 0
  }

  return Math.round(((data.value?.packBytes ?? 0) / total) * 100)
})

/** 松散对象占比 */
const loosePercent = computed(() => {
  const total = data.value?.totalBytes ?? 0
  if (total <= 0) {
    return 0
  }

  return Math.round(((data.value?.looseBytes ?? 0) / total) * 100)
})

/** 解析成机器可读的告警项 */
const deltaBlobs = computed(() => {
  const item = (data.value?.warnings ?? []).find((text) => text.startsWith('deltaBlobs:'))
  return item ? Number(item.split(':')[1] ?? 0) : 0
})

/** 其它告警（原样展示） */
const otherWarnings = computed(() =>
  (data.value?.warnings ?? []).filter((text) => !text.startsWith('deltaBlobs:')),
)

/** 压缩比（未压缩 / 实际） */
const compressionRatio = computed(() => {
  const actual = (data.value?.packBytes ?? 0) + (data.value?.looseBytes ?? 0)
  const raw = data.value?.uncompressedBytes ?? 0
  if (actual <= 0 || raw <= 0) {
    return '—'
  }

  return `${(raw / actual).toFixed(1)}×`
})

/** 选择仓库目录 */
async function pickRepo(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.gitHealth.pickTitle') })
    if (!picked?.path) {
      return
    }

    repoPath.value = picked.path
    await inspect()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 执行体检 */
async function inspect(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.gitHealth.hostUnavailable'))
    return
  }

  if (!repoPath.value.trim()) {
    ElMessage.warning(t('pages.gitHealth.pathRequired'))
    return
  }

  loading.value = true
  data.value = null
  try {
    data.value = await hostApi.native.gitHealthInspect(repoPath.value.trim(), topCount.value)
  } catch (error) {
    ElMessage.error(t('pages.gitHealth.failed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
  }
}

/** 复制文本 */
async function copy(text: string): Promise<void> {
  if (!text) {
    return
  }

  try {
    await hostApi.native.copyText(text)
    ElMessage.success(t('pages.gitHealth.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 字节数格式化 */
function formatSize(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return '0 B'
  }

  if (bytes < 1024) {
    return `${bytes} B`
  }

  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }

  if (bytes < 1024 * 1024 * 1024) {
    return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  }

  return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`
}

/** 时间格式化 */
function formatTime(iso: string | null | undefined): string {
  if (!iso) {
    return '—'
  }

  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }

  const pad = (value: number): string => String(value).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.gitHealth.title') }}</span>
        <span class="subtitle">{{ t('pages.gitHealth.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-input
            v-model="repoPath"
            size="small"
            class="path-input"
            :placeholder="t('pages.gitHealth.pathPlaceholder')"
            clearable
            @keyup.enter="inspect"
          />
          <el-select v-model="topCount" size="small" class="top-select">
            <el-option :label="t('pages.gitHealth.top10')" :value="10" />
            <el-option :label="t('pages.gitHealth.top20')" :value="20" />
            <el-option :label="t('pages.gitHealth.top50')" :value="50" />
          </el-select>
          <el-button size="small" :icon="FolderOpened" @click="pickRepo">{{ t('pages.gitHealth.pick') }}</el-button>
          <el-button size="small" type="primary" :loading="loading" @click="inspect">
            {{ t('pages.gitHealth.inspect') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="scroll" v-loading="loading">
      <div v-if="!data" class="placeholder">
        <span>{{ t('pages.gitHealth.placeholder') }}</span>
      </div>

      <div v-else class="grid">
        <!-- 概览 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.gitHealth.overviewCard') }}</span>
              <el-tag v-if="data.detached" size="small" type="warning" disable-transitions>
                {{ t('pages.gitHealth.detached') }}
              </el-tag>
              <el-tag v-if="data.isWorktree" size="small" type="info" disable-transitions>
                {{ t('pages.gitHealth.worktree') }}
              </el-tag>
            </div>
          </template>

          <div class="kv">
            <span class="k">{{ t('pages.gitHealth.fieldBranch') }}</span>
            <span class="v">{{ data.branch || t('pages.gitHealth.noBranch') }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.gitHealth.fieldHead') }}</span>
            <span class="v mono clickable" @click="copy(data.headSha)">{{ data.headSha || '—' }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.gitHealth.fieldRemote') }}</span>
            <span class="v mono ellipsis">{{ data.remoteUrl || '—' }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.gitHealth.fieldLastCommit') }}</span>
            <span class="v mono">{{ formatTime(data.lastCommitUtc) }}</span>
          </div>
          <div class="kv">
            <span class="k">{{ t('pages.gitHealth.fieldBranches') }}</span>
            <span class="v">{{ data.branchCount }} <span class="muted">/ tag {{ data.tagCount }}</span></span>
          </div>
          <div class="kv wide">
            <span class="k">{{ t('pages.gitHealth.fieldRepo') }}</span>
            <span class="v mono ellipsis">{{ data.gitDir }}</span>
          </div>
        </el-card>

        <!-- 体积 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.gitHealth.sizeCard') }}</span>
              <span class="head-right mono big">{{ formatSize(data.totalBytes) }}</span>
            </div>
          </template>

          <div class="bar">
            <div class="bar-pack" :style="{ width: `${packPercent}%` }" />
            <div class="bar-loose" :style="{ width: `${loosePercent}%` }" />
          </div>
          <div class="legend">
            <span class="legend-item">
              <span class="dot dot-pack" />{{ t('pages.gitHealth.pack', { size: formatSize(data.packBytes), percent: packPercent }) }}
            </span>
            <span class="legend-item">
              <span class="dot dot-loose" />{{ t('pages.gitHealth.loose', { size: formatSize(data.looseBytes), percent: loosePercent }) }}
            </span>
            <span class="legend-item">
              <span class="dot dot-other" />{{ t('pages.gitHealth.other') }}
            </span>
          </div>

          <div class="stats-grid">
            <div class="stat">
              <span class="stat-value">{{ data.objectCount.toLocaleString() }}</span>
              <span class="stat-label">{{ t('pages.gitHealth.statObjects') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ data.commitCount.toLocaleString() }}</span>
              <span class="stat-label">{{ t('pages.gitHealth.statCommits') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ data.blobCount.toLocaleString() }}</span>
              <span class="stat-label">{{ t('pages.gitHealth.statBlobs') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ data.treeCount.toLocaleString() }}</span>
              <span class="stat-label">{{ t('pages.gitHealth.statTrees') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ data.looseCount.toLocaleString() }}</span>
              <span class="stat-label">{{ t('pages.gitHealth.statLoose') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ compressionRatio }}</span>
              <span class="stat-label">{{ t('pages.gitHealth.statRatio') }}</span>
            </div>
          </div>
        </el-card>

        <!-- 大对象 -->
        <el-card shadow="never" class="panel wide-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.gitHealth.blobCard') }}</span>
              <span class="head-right hint">{{ t('pages.gitHealth.blobHint') }}</span>
            </div>
          </template>

          <div v-if="data.topBlobs.length === 0" class="empty-line">{{ t('pages.gitHealth.blobEmpty') }}</div>
          <el-table v-else :data="data.topBlobs" size="small" stripe max-height="300">
            <el-table-column type="index" width="55" :label="t('pages.gitHealth.colRank')" />
            <el-table-column :label="t('pages.gitHealth.colSha')" min-width="300">
              <template #default="{ row }">
                <span class="mono clickable" @click="copy(row.sha)">{{ row.sha }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.gitHealth.colSize')" width="120" sortable :sort-by="'size'">
              <template #default="{ row }">{{ formatSize(row.size) }}</template>
            </el-table-column>
            <el-table-column :label="t('pages.gitHealth.colSource')" width="100">
              <template #default="{ row }">
                <el-tag size="small" type="info" disable-transitions>{{ row.source }}</el-tag>
              </template>
            </el-table-column>
          </el-table>

          <div v-if="deltaBlobs > 0" class="hint">{{ t('pages.gitHealth.deltaHint', { count: deltaBlobs }) }}</div>
        </el-card>

        <!-- .git 内大文件 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.gitHealth.fileCard') }}</span>
            </div>
          </template>

          <div v-if="data.largeGitFiles.length === 0" class="empty-line">{{ t('pages.gitHealth.fileEmpty') }}</div>
          <el-table v-else :data="data.largeGitFiles" size="small" stripe max-height="260">
            <el-table-column :label="t('pages.gitHealth.colPath')" min-width="200" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono">{{ row.path }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.gitHealth.colSize')" width="110">
              <template #default="{ row }">{{ formatSize(row.size) }}</template>
            </el-table-column>
          </el-table>
        </el-card>

        <!-- 分支 / 标签 / 建议 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.gitHealth.adviceCard') }}</span>
            </div>
          </template>

          <div class="advice">{{ t('pages.gitHealth.adviceGc') }}</div>
          <div v-if="data.looseCount > 1000" class="advice warn">
            {{ t('pages.gitHealth.adviceLoose', { count: data.looseCount }) }}
          </div>
          <div v-if="data.packBytes > 200 * 1024 * 1024" class="advice warn">
            {{ t('pages.gitHealth.advicePack') }}
          </div>
          <div v-for="warning in otherWarnings" :key="warning" class="advice error mono">{{ warning }}</div>

          <div class="inner-title">{{ t('pages.gitHealth.branchList') }}</div>
          <div v-if="data.branches.length === 0" class="empty-line">{{ t('pages.gitHealth.none') }}</div>
          <div v-else class="chips">
            <el-tag v-for="branch in data.branches" :key="branch" size="small" class="chip" disable-transitions>
              {{ branch }}
            </el-tag>
          </div>

          <div class="inner-title">{{ t('pages.gitHealth.tagList') }}</div>
          <div v-if="data.tags.length === 0" class="empty-line">{{ t('pages.gitHealth.none') }}</div>
          <div v-else class="chips">
            <el-tag v-for="tag in data.tags" :key="tag" size="small" type="info" class="chip" disable-transitions>
              {{ tag }}
            </el-tag>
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
  width: 110px;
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

.big {
  font-size: var(--yd-font-lg, 16px);
  font-weight: 600;
}

.kv {
  display: flex;
  gap: var(--yd-space-2);
  font-size: var(--yd-font-xs);
  align-items: baseline;
  min-width: 0;

  &.wide {
    align-items: flex-start;
  }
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

.clickable {
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }
}

.muted {
  color: var(--el-text-color-placeholder);
}

.bar {
  display: flex;
  height: 10px;
  border-radius: 5px;
  overflow: hidden;
  background: var(--el-fill-color-light);
}

.bar-pack {
  background: var(--el-color-primary);
}

.bar-loose {
  background: var(--el-color-warning);
}

.legend {
  display: flex;
  gap: var(--yd-space-3);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  flex-wrap: wrap;
}

.legend-item {
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

.dot {
  width: 8px;
  height: 8px;
  border-radius: 50%;
  display: inline-block;
}

.dot-pack {
  background: var(--el-color-primary);
}

.dot-loose {
  background: var(--el-color-warning);
}

.dot-other {
  background: var(--el-fill-color-dark);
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
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-line {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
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

.inner-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
  margin-top: var(--yd-space-1);
}

.chips {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.chip {
  max-width: 220px;
  overflow: hidden;
  text-overflow: ellipsis;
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
