<!--
  工具：敏感信息扫描（菜单：系统管理）
  路由：/management/secret-scan
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、hostApi.native、@/api/bridge、@/api/web
-->

<script setup lang="ts">
/**
 * 敏感信息扫描（#54）。
 *
 * 提交前扫一遍工作区：各家云厂商的密钥前缀走「指纹规则」，自研密钥走「熵检测」。
 * 🔴 宿主返回的**只有掩码**（首尾各 4 位），所以这里的结果可以放心复制给别人看。
 */

import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import { SECRET_RULES, ruleMeta, severityTagType } from '@/utils/secretRules'
import type { SecretFindingDto, SecretScanResultDto } from '@/types/host'
import { CopyDocument, FolderOpened, VideoPause, VideoPlay } from '@element-plus/icons-vue'
import { copyText } from '@/api/web'
import { usePageTask } from '@/composables/usePageTask'

defineOptions({ name: 'files-secret-scan' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('native'))

const scanPath = ref('')
const recursive = ref(true)
const entropyDetect = ref(true)
const extensions = ref('')
const ignoreDirs = ref('')
const showAdvanced = ref(false)
const loading = ref(false)
/** 停止中：已点停止、宿主还没在下一个文件检查点真正打断 */
const stopping = ref(false)
const data = ref<SecretScanResultDto | null>(null)

const severityFilter = ref<'all' | 'high' | 'medium'>('all')
const keyword = ref('')

/** 命中行（带规则信息与显示名） */
const rows = computed(() => {
  const list = data.value?.findings ?? []
  return list
    .filter((item) => {
      if (severityFilter.value !== 'all' && item.severity !== severityFilter.value) {
        return false
      }

      const target = keyword.value.trim().toLowerCase()
      if (!target) {
        return true
      }

      return (
        item.file.toLowerCase().includes(target) ||
        item.ruleId.toLowerCase().includes(target) ||
        ruleName(item.ruleId).toLowerCase().includes(target)
      )
    })
    .map((item) => ({ ...item, ruleName: ruleName(item.ruleId) }))
})

/** 各严重级计数 */
const counts = computed(() => {
  const list = data.value?.findings ?? []
  return {
    high: list.filter((item) => item.severity === 'high').length,
    medium: list.filter((item) => item.severity === 'medium').length,
  }
})

/** 按规则统计（补上显示名，并按命中数降序） */
const ruleStats = computed(() => {
  const stats = data.value?.ruleStats ?? []
  return stats.map((item) => ({
    ...item,
    name: ruleName(item.ruleId),
    type: severityTagType(ruleMeta(item.ruleId).severity),
  }))
})

/** 概览数字 */
const stats = computed(() => [
  { label: t('pages.secretScan.statFiles'), value: data.value?.scannedFiles ?? 0 },
  { label: t('pages.secretScan.statFindings'), value: data.value?.findings.length ?? 0 },
  { label: t('pages.secretScan.statHigh'), value: counts.value.high, warn: counts.value.high > 0 },
  { label: t('pages.secretScan.statMedium'), value: counts.value.medium },
  { label: t('pages.secretScan.statSkipped'), value: data.value?.skippedFiles ?? 0 },
  { label: t('pages.secretScan.statBinary'), value: data.value?.binaryFiles ?? 0 },
])

/** 规则显示名 */
function ruleName(id: string): string {
  const key = `pages.secretScan.rules.${id}`
  return t(key) === key ? id : t(key)
}

/** 选择目录 */
async function pickFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.secretScan.pickTitle') })
    if (!picked?.path) {
      return
    }

    scanPath.value = picked.path
    await run()
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 开始扫描 */
async function run(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.secretScan.hostUnavailable'))
    return
  }

  if (!scanPath.value.trim()) {
    ElMessage.warning(t('pages.secretScan.pathRequired'))
    return
  }

  loading.value = true
  stopping.value = false
  data.value = null
  try {
    data.value = await hostApi.native.secretScanRun({
      path: scanPath.value.trim(),
      recursive: recursive.value,
      extensions: extensions.value.trim(),
      ignoreDirs: ignoreDirs.value.trim(),
      maxFileBytes: 0,
      maxFiles: 0,
      maxFindings: 500,
      entropyDetect: entropyDetect.value,
      entropyThreshold: 0,
    })
    if (data.value.canceled) {
      // 取消不是错误：已扫到的命中保留，明确提示结果不完整
      ElMessage.info(
        t('pages.secretScan.scanCancelledPartial', {
          count: data.value.findings.length,
        }),
      )
    }
  } catch (error) {
    ElMessage.error(t('pages.secretScan.failed', { msg: formatHostError(error) }))
  } finally {
    loading.value = false
    stopping.value = false
  }
}

/**
 * 停止当前扫描（幂等）。
 *
 * 服务层按文件检查取消令牌，取消后以 `canceled=true` 返回部分结果，
 * 已扫到的命中不清空。
 */
async function stop(): Promise<void> {
  if (stopping.value) {
    return
  }
  stopping.value = true
  try {
    await hostApi.native.secretScanStop()
  } catch {
    // 停止失败不阻断流程：扫描最终仍会自然结束
    stopping.value = false
  }
}

onBeforeUnmount(() => {
  // 🔴 关闭页面时取消扫描：不留孤儿线程与文件句柄
  if (loading.value) {
    void hostApi.native.secretScanStop().catch(() => undefined)
  }
})

/**
 * 扫描在跑 → 登记为页面任务：关闭标签页前确认，并立即让宿主取消扫描
 * （已扫到的命中会以「结果不完整」的方式保留）。
 */
usePageTask({
  id: 'secret-scan',
  label: 'pages.secretScan.taskScanning',
  active: computed(() => loading.value),
  stop: stop,
})

/** 拼一份可复制的报告（掩码版） */
function buildReport(): string {
  if (!data.value) {
    return ''
  }

  const lines: string[] = [
    `# ${t('pages.secretScan.reportTitle')}`,
    `root: ${data.value.root}`,
    `files: ${data.value.scannedFiles}  findings: ${data.value.findings.length}  high: ${counts.value.high}  medium: ${counts.value.medium}`,
    '',
  ]

  for (const item of data.value.findings) {
    lines.push(`${item.severity.toUpperCase()}\t${item.ruleId}\t${item.file}:${item.line}:${item.column}\t${item.masked}`)
  }

  return lines.join('\n')
}

/** 复制报告 */
async function copyReport(): Promise<void> {
  const report = buildReport()
  if (!report) {
    return
  }

  try {
    await copyText(report)
    ElMessage.success(t('pages.secretScan.copied'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 打开文件所在目录（用资源管理器定位） */
async function revealFile(item: SecretFindingDto): Promise<void> {
  if (!data.value) {
    return
  }

  const full = `${data.value.root.replace(/[\\/]+$/, '')}/${item.file}`
  try {
    await copyText(full)
    ElMessage.success(t('pages.secretScan.pathCopied', { path: full }))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        
        
        <div class="toolbar-actions">
          <el-input
            v-model="scanPath"
            class="path-input"
            :placeholder="t('pages.secretScan.pathPlaceholder')"
            clearable
            @keyup.enter="run"
          />
          <el-checkbox v-model="recursive">{{ t('pages.secretScan.recursive') }}</el-checkbox>
          <el-checkbox v-model="entropyDetect">{{ t('pages.secretScan.entropy') }}</el-checkbox>
          <el-button size="small" :icon="FolderOpened" @click="pickFolder">{{ t('pages.secretScan.pick') }}</el-button>
          <el-button size="small" type="primary" :loading="loading" :icon="VideoPlay" @click="run">
            {{ t('pages.secretScan.scan') }}
          </el-button>
          <el-button v-if="loading" size="small" type="danger" plain :loading="stopping" :icon="VideoPause" @click="stop">
            {{ t('pages.secretScan.stop') }}
          </el-button>
        </div>
      </div>

      <div class="advanced">
        <el-button link size="small" @click="showAdvanced = !showAdvanced">
          {{ showAdvanced ? t('pages.secretScan.hideAdvanced') : t('pages.secretScan.showAdvanced') }}
        </el-button>
        <template v-if="showAdvanced">
          <span class="adv-label">{{ t('pages.secretScan.advExtensions') }}</span>
          <el-input
            v-model="extensions"
            class="adv-input"
            :placeholder="t('pages.secretScan.advExtensionsHint')"
          />
          <span class="adv-label">{{ t('pages.secretScan.advIgnore') }}</span>
          <el-input
            v-model="ignoreDirs"
            class="adv-input"
            :placeholder="t('pages.secretScan.advIgnoreHint')"
          />
        </template>
      </div>
    </el-card>

    <div v-loading="loading" class="scroll">
      <div v-if="!data" class="placeholder">
        <span>{{ t('pages.secretScan.placeholder') }}</span>
      </div>

      <div v-else class="grid">
        <!-- 概览 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.secretScan.overviewCard') }}</span>
              <span class="head-right hint">{{ t('pages.secretScan.elapsed', { ms: data.elapsedMs }) }}</span>
            </div>
          </template>

          <div class="stats-grid">
            <div v-for="item in stats" :key="item.label" class="stat">
              <span class="stat-value" :class="{ warn: item.warn }">{{ item.value.toLocaleString() }}</span>
              <span class="stat-label">{{ item.label }}</span>
            </div>
          </div>

          <div class="kv wide">
            <span class="k">{{ t('pages.secretScan.fieldRoot') }}</span>
            <span class="v mono ellipsis">{{ data.root }}</span>
          </div>

          <div v-if="data.truncated" class="advice warn">{{ t('pages.secretScan.truncated') }}</div>
          <div v-if="data.unreadableFiles > 0" class="advice">
            {{ t('pages.secretScan.unreadable', { count: data.unreadableFiles }) }}
          </div>
          <div v-if="data.findings.length === 0" class="advice ok">
            {{ t('pages.secretScan.clean') }}
          </div>
        </el-card>

        <!-- 按规则统计 -->
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.secretScan.ruleCard') }}</span>
              <span class="head-right hint">{{ t('pages.secretScan.ruleHint', { count: SECRET_RULES.length }) }}</span>
            </div>
          </template>

          <div v-if="ruleStats.length === 0" class="empty-line">{{ t('pages.secretScan.ruleEmpty') }}</div>
          <div v-else class="rule-list yd-zebra">
            <div v-for="item in ruleStats" :key="item.ruleId" class="rule-row">
              <el-tag size="small" :type="item.type" disable-transitions class="rule-tag">{{ item.matches }}</el-tag>
              <span class="rule-name">{{ item.name }}</span>
              <span class="rule-bar">
                <span class="rule-bar-inner" :style="{ width: `${Math.min(100, (item.matches / ruleStats[0].matches) * 100)}%` }" />
              </span>
            </div>
          </div>
        </el-card>

        <!-- 命中明细 -->
        <el-card shadow="never" class="panel wide-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.secretScan.findingCard') }}</span>
              <el-radio-group v-model="severityFilter" class="sev-filter">
                <el-radio-button value="all">{{ t('pages.secretScan.filterAll') }}</el-radio-button>
                <el-radio-button value="high">{{ t('pages.secretScan.filterHigh') }}</el-radio-button>
                <el-radio-button value="medium">{{ t('pages.secretScan.filterMedium') }}</el-radio-button>
              </el-radio-group>
              <el-input
                v-model="keyword"
                class="key-input"
                :placeholder="t('pages.secretScan.keywordPlaceholder')"
                clearable
              />
              <el-button size="small" class="head-right" :disabled="data.findings.length === 0" :icon="CopyDocument" @click="copyReport">
                {{ t('pages.secretScan.copyReport') }}
              </el-button>
            </div>
          </template>

          <div v-if="rows.length === 0" class="empty-line">{{ t('pages.secretScan.findingEmpty') }}</div>
          <el-table v-else :data="rows" size="small" stripe max-height="420">
            <el-table-column :label="t('pages.secretScan.colSeverity')" width="90">
              <template #default="{ row }">
                <el-tag size="small" :type="severityTagType(row.severity)" disable-transitions>
                  {{ t(`pages.secretScan.severity.${row.severity}`) }}
                </el-tag>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.secretScan.colRule')" width="170" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="rule-cell">{{ row.ruleName }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.secretScan.colLocation')" width="220" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono clickable" @click="revealFile(row)">{{ row.file }}:{{ row.line }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.secretScan.colMasked')" width="180">
              <template #default="{ row }">
                <span class="mono">{{ row.masked }}</span>
              </template>
            </el-table-column>
            <el-table-column :label="t('pages.secretScan.colPreview')" min-width="280" show-overflow-tooltip>
              <template #default="{ row }">
                <span class="mono preview">{{ row.preview }}</span>
              </template>
            </el-table-column>
          </el-table>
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
  gap: var(--ydl-space-3);
}

.header-card {
  flex: none;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: var(--ydl-space-2);
    padding: var(--ydl-space-3) var(--el-card-padding, 16px);
  }
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
}

.path-input {
  width: 280px;
}

.advanced {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  flex-wrap: wrap;
}

.adv-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.adv-input {
  width: 240px;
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
  font-size: var(--ydl-font-xs);
}

.grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: var(--ydl-space-3);
  align-items: start;
}

.wide-card {
  grid-column: 1 / -1;
}

.panel {
  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: var(--ydl-space-2);
  }
}

.card-head {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  flex-wrap: wrap;
}

.card-title {
  font-weight: 600;
}

.head-right {
  margin-left: auto;
}

.sev-filter {
  margin-left: var(--ydl-space-2);
}

.key-input {
  width: 180px;
}

.kv {
  display: flex;
  gap: var(--ydl-space-2);
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
}

.clickable {
  cursor: pointer;

  &:hover {
    color: var(--el-color-primary);
  }
}

.stats-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--ydl-space-2);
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
    color: var(--el-color-danger);
  }
}

.stat-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.advice {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  line-height: 1.7;

  &.warn {
    color: var(--el-color-warning);
  }

  &.ok {
    color: var(--el-color-success);
  }
}

.hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.empty-line {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}

.rule-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.rule-row {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  font-size: var(--ydl-font-xs);
}

.rule-tag {
  flex: none;
  min-width: 38px;
  text-align: center;
}

.rule-name {
  flex: none;
  width: 150px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--el-text-color-regular);
}

.rule-bar {
  flex: 1;
  min-width: 0;
  height: 6px;
  border-radius: 3px;
  background: var(--el-fill-color-light);
  overflow: hidden;
}

.rule-bar-inner {
  display: block;
  height: 100%;
  background: var(--el-color-primary);
}

.rule-cell {
  color: var(--el-text-color-regular);
}

.preview {
  color: var(--el-text-color-secondary);
}

@media (max-width: 1180px) {
  .grid {
    grid-template-columns: minmax(0, 1fr);
  }

  .wide-card {
    grid-column: auto;
  }

  .path-input {
    width: 180px;
  }
}
</style>
