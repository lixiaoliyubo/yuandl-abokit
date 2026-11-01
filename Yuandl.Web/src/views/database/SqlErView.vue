<!--
  工具：SQL → ER 图（菜单：数据库）
  路由：/debugging/sql-er
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.file、@/api/bridge
-->

<script setup lang="ts">
/**
 * SQL → ER 图（#41）。
 *
 * 流程：粘贴 DDL → `parseSqlToEr`（纯前端扫描）→ `toMermaidEr` → mermaid 动态渲染 →
 * 导出 SVG / PNG（走宿主 file 域落盘）。
 *
 * 为什么渲染放前端：mermaid 是纯 JS，走宿主只会多一次序列化；
 * 而"导出"必须落盘，才需要宿主。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { useThemeStore } from '@/stores/theme'
import {
  parseSqlToEr,
  toMermaidEr,
  type ErTable,
  type ErWarning,
  type SqlErParseResult,
} from '@/utils/sqlToEr'
import { CopyDocument, Delete, Document, Download, MagicStick } from '@element-plus/icons-vue'

defineOptions({ name: 'database-sql-er' })

const { t } = useI18n()

const themeStore = useThemeStore()

/** 示例 DDL：刻意覆盖复合主键、表级外键、内联外键、注释四种写法 */
const SAMPLE_SQL = `CREATE TABLE \`users\` (
  \`id\` bigint unsigned NOT NULL AUTO_INCREMENT COMMENT '用户 ID',
  \`email\` varchar(120) NOT NULL COMMENT '登录邮箱',
  \`nickname\` varchar(64) DEFAULT NULL COMMENT '昵称',
  \`created_at\` datetime NOT NULL DEFAULT CURRENT_TIMESTAMP,
  PRIMARY KEY (\`id\`),
  UNIQUE KEY \`uk_users_email\` (\`email\`)
) ENGINE=InnoDB COMMENT='用户表';

CREATE TABLE \`orders\` (
  \`id\` bigint unsigned NOT NULL AUTO_INCREMENT,
  \`user_id\` bigint unsigned NOT NULL COMMENT '下单用户',
  \`amount\` decimal(12,2) NOT NULL,
  \`status\` varchar(16) NOT NULL DEFAULT 'pending',
  PRIMARY KEY (\`id\`),
  KEY \`idx_orders_user\` (\`user_id\`),
  CONSTRAINT \`fk_orders_user\` FOREIGN KEY (\`user_id\`) REFERENCES \`users\` (\`id\`)
) ENGINE=InnoDB COMMENT='订单表';

CREATE TABLE \`order_items\` (
  \`order_id\` bigint unsigned NOT NULL,
  \`product_id\` bigint unsigned NOT NULL,
  \`quantity\` int NOT NULL DEFAULT 1,
  PRIMARY KEY (\`order_id\`, \`product_id\`),
  CONSTRAINT \`fk_items_order\` FOREIGN KEY (\`order_id\`) REFERENCES \`orders\` (\`id\`)
) ENGINE=InnoDB COMMENT='订单明细';`

const sql = ref('')
const activeTab = ref<'diagram' | 'tables'>('diagram')
const parsing = ref(false)
const exportBusy = ref(false)

const result = ref<SqlErParseResult | null>(null)
const mermaidCode = ref('')
const svgHtml = ref('')
const renderError = ref('')
const errorText = ref('')

/** 统计 */
const stats = computed(() => ({
  tables: result.value?.tables.length ?? 0,
  relations: result.value?.relations.length ?? 0,
  columns: result.value?.tables.reduce((sum, table) => sum + table.columns.length, 0) ?? 0,
}))

/** 是否有可导出的图 */
const hasDiagram = computed(() => svgHtml.value.length > 0)

/** 警告文案（词条键 + 占位符由 utils 给出） */
const warningTexts = computed(() => (result.value?.warnings ?? []).map((warning: ErWarning) => t(warning.key, warning.params)))

/** 字段约束标签 */
function columnFlags(row: ErTable['columns'][number]): string[] {
  const flags: string[] = []
  if (row.primaryKey) {
    flags.push(t('pages.sqlEr.flagPk'))
  }

  if (row.foreignKey) {
    flags.push(t('pages.sqlEr.flagFk'))
  }

  if (!row.nullable) {
    flags.push(t('pages.sqlEr.flagNotNull'))
  }

  if (row.autoIncrement) {
    flags.push(t('pages.sqlEr.flagAuto'))
  }

  return flags
}

/** 渲染令牌防竞态：连续切主题 / 连续点解析时只认最后一次的结果 */
let renderToken = 0

/**
 * 渲染 Mermaid 图。
 *
 * 🔴 mermaid 的 `initialize` 是全局的，主题只在渲染时读取一次；
 * 主题切换由下方 `watch(themeStore.resolved)` 触发重渲染，本页不依赖「重新解析」。
 */
async function renderDiagram(): Promise<void> {
  renderError.value = ''
  if (!mermaidCode.value) {
    svgHtml.value = ''
    return
  }

  const seq = renderToken + 1
  renderToken = seq

  try {
    const mermaid = (await import('mermaid')).default
    const dark = themeStore.isDark
    // 配色全部运行时读 EP 设计 token（缺省回 mermaid 默认），不写死色值；
    // 实体框/表头用主色淡底，关系线用边框色，比 default 主题的素灰更贴近全站风格
    const css = getComputedStyle(document.documentElement)
    const token = (name: string): string | undefined => css.getPropertyValue(name).trim() || undefined
    mermaid.initialize({
      startOnLoad: false,
      securityLevel: 'loose',
      theme: dark ? 'dark' : 'base',
      fontFamily: 'var(--el-font-family, sans-serif)',
      themeVariables: {
        fontSize: '13px',
        primaryColor: token('--el-color-primary-light-9'),
        primaryTextColor: token('--el-text-color-primary'),
        primaryBorderColor: token('--el-color-primary-light-5'),
        lineColor: token('--el-border-color'),
        textColor: token('--el-text-color-regular'),
        attributeBackgroundColorOdd: token('--el-fill-color-lighter'),
        attributeBackgroundColorEven: token('--el-bg-color'),
      },
      er: {
        useMaxWidth: false,
        diagramPadding: 16,
        entityPadding: 14,
        minEntityWidth: 150,
        minEntityHeight: 70,
      },
    })
    const { svg } = await mermaid.render(`sql-er-${Date.now()}`, mermaidCode.value)
    if (seq !== renderToken) return
    svgHtml.value = svg
    await nextTick()
  } catch (error) {
    if (seq !== renderToken) return
    svgHtml.value = ''
    renderError.value = t('pages.sqlEr.renderFailed', { msg: error instanceof Error ? error.message : String(error) })
  }
}

/** 主题（含同族换色，如 light↔jinqiu）切换后重渲染：mermaid 配色在渲染时读 EP token，换主题即失效 */
watch(
  () => themeStore.resolved,
  async () => {
    if (!mermaidCode.value) return
    await renderDiagram()
  },
)

/** 解析 SQL 并渲染 */
async function parseSql(): Promise<void> {
  errorText.value = ''
  renderError.value = ''
  if (!sql.value.trim()) {
    errorText.value = t('pages.sqlEr.errors.empty')
    return
  }

  parsing.value = true
  try {
    const parsed = parseSqlToEr(sql.value)
    result.value = parsed
    if (!parsed.ok) {
      errorText.value = t(parsed.error)
      mermaidCode.value = ''
      svgHtml.value = ''
      return
    }

    mermaidCode.value = toMermaidEr(parsed)
    await renderDiagram()
  } finally {
    parsing.value = false
  }
}

/** 载入示例 */
async function loadSample(): Promise<void> {
  sql.value = SAMPLE_SQL
  await parseSql()
}

/** 清空 */
function clearAll(): void {
  sql.value = ''
  result.value = null
  mermaidCode.value = ''
  svgHtml.value = ''
  errorText.value = ''
  renderError.value = ''
}

/** 取 svg 的实际宽高（导出 PNG 时按 2 倍图） */
function svgSize(svg: string): { width: number; height: number } {
  const viewBox = /viewBox="([\d.\-\s]+)"/.exec(svg)
  if (viewBox) {
    const parts = viewBox[1].trim().split(/\s+/).map(Number)
    if (parts.length === 4 && parts[2] > 0 && parts[3] > 0) {
      return { width: parts[2], height: parts[3] }
    }
  }

  return { width: 1200, height: 800 }
}

/** 导出 SVG（文本） */
async function exportSvg(): Promise<void> {
  if (!hasDiagram.value) {
    ElMessage.warning(t('pages.sqlEr.exportEmpty'))
    return
  }

  exportBusy.value = true
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.sqlEr.saveSvgTitle'),
      fileName: 'er-diagram.svg',
      filter: 'SVG (*.svg)|*.svg|所有文件 (*.*)|*.*',
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, svgHtml.value)
    ElMessage.success(t('pages.sqlEr.exportDone', { path: picked.path }))
  } catch (error) {
    ElMessage.error(t('pages.sqlEr.exportFailed', { msg: formatHostError(error) }))
  } finally {
    exportBusy.value = false
  }
}

/** 导出 PNG（svg → canvas → base64） */
async function exportPng(): Promise<void> {
  if (!hasDiagram.value) {
    ElMessage.warning(t('pages.sqlEr.exportEmpty'))
    return
  }

  exportBusy.value = true
  try {
    const { width, height } = svgSize(svgHtml.value)
    const scale = 2
    const image = new Image()
    const dataUrl = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svgHtml.value)}`

    await new Promise<void>((resolve, reject) => {
      image.onload = () => resolve()
      image.onerror = () => reject(new Error('svg decode failed'))
      image.src = dataUrl
    })

    const canvas = document.createElement('canvas')
    canvas.width = Math.round(width * scale)
    canvas.height = Math.round(height * scale)
    const context = canvas.getContext('2d')
    if (!context) {
      throw new Error('canvas 2d context unavailable')
    }

    // 底色跟随当前主题（PNG 需要不透明底）；取不到主题变量就不铺底，保持透明
    const background = getComputedStyle(document.documentElement)
      .getPropertyValue('--el-bg-color')
      .trim()
    if (background) {
      context.fillStyle = background
      context.fillRect(0, 0, canvas.width, canvas.height)
    }
    context.drawImage(image, 0, 0, canvas.width, canvas.height)

    const base64 = canvas.toDataURL('image/png').replace(/^data:image\/png;base64,/, '')
    const picked = await hostApi.file.pickSave({
      title: t('pages.sqlEr.savePngTitle'),
      fileName: 'er-diagram.png',
      filter: 'PNG (*.png)|*.png|所有文件 (*.*)|*.*',
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeBase64(picked.path, base64)
    ElMessage.success(t('pages.sqlEr.exportDone', { path: picked.path }))
  } catch (error) {
    ElMessage.error(t('pages.sqlEr.exportFailed', { msg: formatHostError(error) }))
  } finally {
    exportBusy.value = false
  }
}

/** 复制 Mermaid 文本（贴进文档 / Issue 用） */
async function copyMermaid(): Promise<void> {
  if (!mermaidCode.value) {
    return
  }

  try {
    await navigator.clipboard.writeText(mermaidCode.value)
    ElMessage.success(t('pages.sqlEr.copied'))
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          
          
          <div class="toolbar-actions">
            <el-button type="primary" size="small" :loading="parsing" :icon="MagicStick" @click="parseSql">
              {{ parsing ? t('pages.sqlEr.parsing') : t('pages.sqlEr.parse') }}
            </el-button>
            <el-button size="small" :icon="Document" @click="loadSample">{{ t('pages.sqlEr.loadSample') }}</el-button>
            <el-button size="small" :icon="Delete" @click="clearAll">{{ t('pages.sqlEr.clear') }}</el-button>
          </div>
        </div>
      </template>

      <div class="layout">
        <!-- 左：输入 -->
        <div class="pane">
          <div class="pane-head">
            <span class="pane-title">{{ t('pages.sqlEr.inputLabel') }}</span>
            <span class="stat">{{ t('pages.sqlEr.statTables') }} {{ stats.tables }} · {{ t('pages.sqlEr.statRelations') }} {{ stats.relations }} · {{ t('pages.sqlEr.statColumns') }} {{ stats.columns }}</span>
          </div>
          <div class="code-wrap">
            <CodeEditor v-model="sql" language="sql" :placeholder="t('pages.sqlEr.inputPlaceholder')" />
          </div>
          <div v-if="errorText" class="error-line">{{ errorText }}</div>
        </div>

        <!-- 右：结果 -->
        <div class="pane">
          <div class="pane-head">
            <el-radio-group v-model="activeTab">
              <el-radio-button value="diagram">{{ t('pages.sqlEr.tabDiagram') }}</el-radio-button>
              <el-radio-button value="tables">{{ t('pages.sqlEr.tabTables') }}</el-radio-button>
            </el-radio-group>
            <div class="pane-actions">
              <el-button size="small" :disabled="!mermaidCode" :icon="CopyDocument" @click="copyMermaid">
                {{ t('pages.sqlEr.copyMermaid') }}
              </el-button>
              <el-button size="small" :disabled="!hasDiagram || exportBusy" :icon="Download" @click="exportSvg">
                {{ t('pages.sqlEr.exportSvg') }}
              </el-button>
              <el-button size="small" :disabled="!hasDiagram || exportBusy" :icon="Download" @click="exportPng">
                {{ t('pages.sqlEr.exportPng') }}
              </el-button>
            </div>
          </div>

          <div v-if="activeTab === 'diagram'" class="diagram-wrap">
            <div v-if="renderError" class="error-line">{{ renderError }}</div>
            <div v-else-if="hasDiagram" class="diagram" v-html="svgHtml" />
            <div v-else class="empty">
              <el-empty :description="t('pages.sqlEr.emptyDiagram')" :image-size="88">
                <el-button type="primary" size="small" :icon="Document" @click="loadSample">
                  {{ t('pages.sqlEr.loadSample') }}
                </el-button>
              </el-empty>
            </div>
          </div>

          <div v-else class="table-wrap">
            <div v-if="!result || result.tables.length === 0" class="empty">{{ t('pages.sqlEr.emptyTables') }}</div>
            <el-table v-else :data="result.tables" size="small" stripe max-height="100%" class="tables">
              <el-table-column type="expand">
                <template #default="{ row }">
                  <el-table :data="row.columns" size="small" class="inner-table">
                    <el-table-column prop="name" :label="t('pages.sqlEr.columnName')" width="180" />
                    <el-table-column prop="type" :label="t('pages.sqlEr.columnType')" width="170" />
                    <el-table-column :label="t('pages.sqlEr.columnFlags')" width="200">
                      <template #default="scope">
                        <el-tag
                          v-for="flag in columnFlags(scope.row)"
                          :key="flag"
                          size="small"
                          type="info"
                          disable-transitions
                          class="flag-tag"
                        >
                          {{ flag }}
                        </el-tag>
                      </template>
                    </el-table-column>
                    <el-table-column prop="comment" :label="t('pages.sqlEr.columnComment')" show-overflow-tooltip />
                  </el-table>
                </template>
              </el-table-column>
              <el-table-column prop="name" :label="t('pages.sqlEr.tableName')" min-width="200" show-overflow-tooltip>
                <template #default="{ row }">
                  <span class="mono">{{ row.name }}</span>
                </template>
              </el-table-column>
              <el-table-column prop="comment" :label="t('pages.sqlEr.tableComment')" min-width="160" show-overflow-tooltip />
              <el-table-column :label="t('pages.sqlEr.columnCount')" width="100">
                <template #default="{ row }">{{ row.columns.length }}</template>
              </el-table-column>
            </el-table>
          </div>

          <div v-if="warningTexts.length > 0" class="warnings">
            <div class="warnings-title">{{ t('pages.sqlEr.warningsTitle') }}</div>
            <div v-for="(warning, index) in warningTexts" :key="index" class="warning-line">· {{ warning }}</div>
          </div>
        </div>
      </div>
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
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: var(--el-card-padding, 16px);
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
  gap: var(--ydl-space-2);
}

.layout {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: var(--ydl-space-3);
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;
  gap: var(--ydl-space-2);
}

.pane-head {
  display: flex;
  align-items: center;

  /* 🔴 EP 的 .el-radio-group 默认 flex-wrap:wrap，右栏较窄时「ER 图 / 表清单」
     会被压成上下两行（用户截图实锤）。分段切换控件禁止换行、不许被 flex 压缩。 */
  :deep(.el-radio-group) {
    flex-shrink: 0;
    flex-wrap: nowrap;
  }
  gap: var(--ydl-space-2);
  min-height: 28px;
}

.pane-title {
  font-size: var(--ydl-font-sm);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.pane-actions {
  margin-left: auto;
  display: flex;
  gap: var(--ydl-space-2);
}

.stat {
  margin-left: auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.code-wrap {
  flex: 1;
  min-height: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.diagram-wrap {
  flex: 1;
  min-height: 0;
  display: flex;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: auto;
  // 画布用极浅底色与代码区（纯白/纯黑）区分，实体框由 themeVariables 上主色淡底
  background: var(--el-bg-color);
  background-image: radial-gradient(var(--el-fill-color-lighter) 1px, transparent 1px);
  background-size: 16px 16px;
}

.diagram {
  margin: auto;
  padding: var(--ydl-space-4);
  display: flex;
  align-items: center;
  justify-content: center;

  :deep(svg) {
    // 图形本体铺一层不透明底，避免网点透到实体框里
    background: var(--el-bg-color);
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    max-width: 100%;
    height: auto;
  }
}

.table-wrap {
  flex: 1;
  min-height: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: auto;
  display: flex;
  flex-direction: column;
}

.tables {
  flex: 1;
  min-height: 0;
}

.inner-table {
  padding: 0 var(--ydl-space-3);
}

.flag-tag {
  margin-right: var(--ydl-space-1);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--ydl-font-xs);
}

.error-line {
  font-size: var(--ydl-font-xs);
  color: var(--el-color-danger);
}

.warnings {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--ydl-space-2);
  background: var(--el-fill-color-lighter);
}

.warnings-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-color-warning);
  margin-bottom: 4px;
}

.warning-line {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.6;
}

.empty {
  margin: auto;
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-sm);
}

@media (max-width: 1180px) {
  .layout {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
