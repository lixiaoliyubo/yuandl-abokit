<script setup lang="ts">
/**
 * 依赖许可证清单（#32）。
 *
 * 宿主扫描（native.LicenseListScan）自动识别两种形态：
 * - node_modules：读每个包的 package.json license 字段；
 * - packages.lock.json：从全局 NuGet 缓存的 .nuspec 读 license 表达式 / URL。
 *
 * 风险分类是**保守黑名单**：GPL/AGPL → 高；LGPL/MPL/CC-BY-SA → 需关注；
 * 未声明 → 需人工确认；其余 → 宽松。绝不做「白名单放行」——法律判断留给用户。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import type { LicenseEntryDto } from '@/types/host'
import { Download, FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'files-license-list' })

const { t } = useI18n()

/* ---- 数据 ---- */
const scanning = ref(false)
const scannedFolder = ref('')
const totalCount = ref(0)
const items = ref<LicenseEntryDto[]>([])
const filterText = ref('')

/* ---- 风险分类 ---- */
type RiskLevel = 'high' | 'medium' | 'unknown' | 'low'

const HIGH_PATTERNS = ['agpl', 'gpl-3', 'gpl3', 'gpl-2', 'gpl2', '(gpl)']
const MEDIUM_PATTERNS = ['lgpl', 'mpl', 'cc-by-sa']

/**
 * 许可证表达式 → 风险等级。OR 表达式只要含一项高风险就整条判高风险（用户可能选中最严的那个）；
 * 只有 LICENSE 文件而无表达式时判「未知」，交人工归档。
 */
function classify(license: string, source: string): RiskLevel {
  if (!license || source === 'unknown') {
    return 'unknown'
  }

  const normalized = license.toLowerCase().replace(/\s+/g, '')
  // OR 表达式只要含高风险就标高风险（用其中一个就中招）
  if (HIGH_PATTERNS.some((pattern) => normalized.includes(pattern))) {
    return 'high'
  }

  if (MEDIUM_PATTERNS.some((pattern) => normalized.includes(pattern))) {
    return 'medium'
  }

  if (license === 'LicenseFile') {
    // 只有 LICENSE 文件没写表达式：能确认有许可证文本但需人工归档
    return 'unknown'
  }

  return 'low'
}

/** 风险 → 标签色 */
function riskTagType(risk: RiskLevel): 'danger' | 'warning' | 'info' | 'success' {
  return risk === 'high' ? 'danger' : risk === 'medium' ? 'warning' : risk === 'unknown' ? 'info' : 'success'
}

const filtered = computed(() => {
  const keyword = filterText.value.trim().toLowerCase()
  if (!keyword) {
    return items.value
  }

  return items.value.filter(
    (item) => item.name.toLowerCase().includes(keyword) || item.license.toLowerCase().includes(keyword),
  )
})

/** 风险分组统计（按全量，不受过滤影响） */
const riskCounts = computed(() => {
  const counts: Record<RiskLevel, number> = { high: 0, medium: 0, unknown: 0, low: 0 }
  for (const item of items.value) {
    counts[classify(item.license, item.source)] += 1
  }

  return counts
})

/** 许可证信息来源 → 界面文案（清单文件 / LICENSE 文件 / nuspec / nuspec 链接，其余归「未知」）。 */
function sourceLabel(source: string): string {
  switch (source) {
    case 'manifest':
      return t('pages.licenseList.sourceManifest')
    case 'licenseFile':
      return t('pages.licenseList.sourceLicenseFile')
    case 'nuspec':
      return t('pages.licenseList.sourceNuspec')
    case 'nuspecUrl':
      return t('pages.licenseList.sourceNuspecUrl')
    default:
      return t('pages.licenseList.sourceUnknown')
  }
}

/* ---- 动作 ---- */

async function pickFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder()
    if (!picked?.path) {
      return
    }

    scanning.value = true
    const result = await hostApi.native.licenseListScan(picked.path)
    items.value = result.items
    totalCount.value = result.totalCount
    scannedFolder.value = result.folder
  } catch (error) {
    ElMessage.error(t('pages.licenseList.scanFailed', { msg: error instanceof Error ? error.message : String(error) }))
  } finally {
    scanning.value = false
  }
}

/** 生成 CSV 文本：全量条目（不受过滤影响），单元格统一用双引号包裹并把内部引号翻倍转义。 */
function buildCsv(): string {
  const lines = ['name,version,license,source,risk,path']
  for (const item of items.value) {
    const risk = classify(item.license, item.source)
    const cells = [item.name, item.version, item.license, item.source, risk, item.path].map(
      (cell) => `"${String(cell).replaceAll('"', '""')}"`,
    )
    lines.push(cells.join(','))
  }

  return lines.join('\r\n')
}

/** 另存 CSV（默认 `licenses.csv`），写的是 `buildCsv()` 的结果。 */
async function exportCsv(): Promise<void> {
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.licenseList.saveTitle'),
      fileName: 'licenses.csv',
      filter: 'CSV (*.csv)|*.csv|所有文件 (*.*)|*.*',
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, buildCsv())
    ElMessage.success(picked.path)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}
</script>

<template>
  <div v-loading="scanning" class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          <span class="panel-title">{{ t('pages.licenseList.title') }}</span>
          <el-button type="primary" size="small" :icon="FolderOpened" @click="pickFolder">
            {{ t('pages.licenseList.pickFolder') }}
          </el-button>
          <el-button size="small" :disabled="items.length === 0" :icon="Download" @click="exportCsv">
            {{ t('pages.licenseList.exportCsv') }}
          </el-button>
          <span class="stat">{{ t('pages.licenseList.totalLabel') }}: {{ totalCount }}</span>
        </div>
      </template>

      <div v-if="items.length === 0" class="empty-line">{{ t('pages.licenseList.empty') }}</div>
      <template v-else>
        <div class="risk-row">
          <el-tag type="danger" size="small">
            {{ t('pages.licenseList.riskHigh') }}: {{ riskCounts.high }}
          </el-tag>
          <el-tag type="warning" size="small">
            {{ t('pages.licenseList.riskMedium') }}: {{ riskCounts.medium }}
          </el-tag>
          <el-tag type="info" size="small">
            {{ t('pages.licenseList.riskUnknown') }}: {{ riskCounts.unknown }}
          </el-tag>
          <el-tag type="success" size="small">
            {{ t('pages.licenseList.riskLow') }}: {{ riskCounts.low }}
          </el-tag>
          <el-input
            v-model="filterText"
            size="small"
            clearable
            class="filter-input"
            :placeholder="t('pages.licenseList.filterPlaceholder')"
          />
        </div>
        <div class="folder-label">{{ scannedFolder }}</div>

        <el-table :data="filtered" size="small" stripe max-height="520">
          <el-table-column :label="t('pages.licenseList.colName')" min-width="220" show-overflow-tooltip />
          <el-table-column :label="t('pages.licenseList.colVersion')" width="120" show-overflow-tooltip />
          <el-table-column :label="t('pages.licenseList.colLicense')" min-width="200" show-overflow-tooltip>
            <template #default="{ row }">
              <span v-if="row.license" class="mono">{{ row.license }}</span>
              <span v-else class="unknown">—</span>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.licenseList.colSource')" width="130">
            <template #default="{ row }">{{ sourceLabel(row.source) }}</template>
          </el-table-column>
          <el-table-column :label="t('pages.licenseList.colRisk')" width="100">
            <template #default="{ row }">
              <el-tag :type="riskTagType(classify(row.license, row.source))" size="small" disable-transitions>
                {{ classify(row.license, row.source) }}
              </el-tag>
            </template>
          </el-table-column>
          <el-table-column label="Path" min-width="240" show-overflow-tooltip>
            <template #default="{ row }">
              <span class="mono path">{{ row.path }}</span>
            </template>
          </el-table-column>
        </el-table>
      </template>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;
  flex: 1;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    min-height: 0;
    flex: 1;
    overflow: auto;
  }
}

.panel-title {
  font-weight: 600;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-3);
  flex-wrap: wrap;
}

.stat {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-sm);
}

.risk-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
  margin-bottom: var(--yd-space-2);
}

.filter-input {
  margin-left: auto;
  width: 240px;
}

.folder-label {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  margin-bottom: var(--yd-space-2);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.empty-line {
  margin: auto;
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
}

.path {
  color: var(--el-text-color-secondary);
}

.unknown {
  color: var(--el-text-color-placeholder);
}
</style>
