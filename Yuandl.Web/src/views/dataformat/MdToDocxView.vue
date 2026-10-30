<script setup lang="ts">
/**
 * Markdown → Word（#45）。
 *
 * 纯前端：解析 Markdown → 用 docx 生成 .docx 字节 → 走 file 域落盘。
 * 右侧不是「所见即所得预览」，而是**结构清单**：Word 里的标题层级、表格列数、
 * 代码块数量才是导出后真正要核对的东西，HTML 预览反而会让人误判。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import { buildDocx, parseMarkdown, statsOf, type MdBlock } from '@/utils/mdToDocx'
import { Delete, Document, Download, FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-md-to-docx' })

const { t } = useI18n()

const hostAvailable = computed(() => isDomainAvailable('file'))
const source = ref('')
const exporting = ref(false)
const font = ref('微软雅黑')
const fontSize = ref(11)
const titleFromHeading = ref(true)

/** 解析结果（输入变化即重算，纯函数、无副作用） */
const blocks = computed<MdBlock[]>(() => parseMarkdown(source.value))
const stats = computed(() => statsOf(blocks.value))

/** 结构清单（每块一行摘要） */
const outline = computed(() =>
  blocks.value.slice(0, 200).map((block, index) => {
    switch (block.type) {
      case 'heading':
        return { index, kind: t('pages.mdToDocx.kindHeading', { level: block.level }), text: block.text }
      case 'paragraph':
        return { index, kind: t('pages.mdToDocx.kindParagraph'), text: block.text }
      case 'list':
        return {
          index,
          kind: block.ordered ? t('pages.mdToDocx.kindOrdered') : t('pages.mdToDocx.kindUnordered'),
          text: t('pages.mdToDocx.itemCount', { count: block.items.length }),
        }
      case 'code':
        return { index, kind: t('pages.mdToDocx.kindCode', { lang: block.lang || '—' }), text: `${block.code.split('\n').length} 行` }
      case 'quote':
        return { index, kind: t('pages.mdToDocx.kindQuote'), text: block.text }
      case 'table':
        return {
          index,
          kind: t('pages.mdToDocx.kindTable'),
          text: t('pages.mdToDocx.tableSize', { rows: block.rows.length, columns: block.header.length }),
        }
      default:
        return { index, kind: t('pages.mdToDocx.kindHr'), text: '' }
    }
  }),
)

/** 载入示例 */
function loadSample(): void {
  source.value = [
    '# 接口设计说明',
    '',
    '本文说明 **用户中心** 的接口约定与错误码，供前后端联调用。',
    '',
    '## 1. 统一响应',
    '',
    '| 字段 | 类型 | 说明 |',
    '| --- | :--: | --- |',
    '| code | int | 200 表示成功 |',
    '| message | string | 错误提示 |',
    '| data | object | 业务数据 |',
    '',
    '## 2. 示例',
    '',
    '```json',
    '{',
    '  "code": 200,',
    '  "data": { "id": 1 }',
    '}',
    '```',
    '',
    '> 所有时间字段均为 ISO 8601 字符串。',
    '',
    '- 请求必须带 `Authorization`',
    '- 失败重试不超过 3 次',
    '  1. 指数退避',
    '  2. 幂等键保持不变',
    '',
    '---',
    '',
    '参考：[RFC 7231](https://www.rfc-editor.org/rfc/rfc7231)',
  ].join('\n')
}

/** 清空 */
function clearAll(): void {
  source.value = ''
}

/** 打开 Markdown 文件 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.mdToDocx.openTitle'),
      filter: t('pages.mdToDocx.filterMd'),
    })
    const path = picked?.paths?.[0]
    if (!path) {
      return
    }

    const result = await hostApi.file.readText(path)
    source.value = result.text ?? ''
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 导出 docx */
async function exportDocx(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.mdToDocx.hostUnavailable'))
    return
  }

  if (source.value.trim().length === 0) {
    ElMessage.warning(t('pages.mdToDocx.emptySource'))
    return
  }

  exporting.value = true
  try {
    const bytes = await buildDocx(blocks.value, {
      font: font.value,
      fontSize: fontSize.value,
      titleFromHeading: titleFromHeading.value,
    })

    const picked = await hostApi.file.pickSave({
      title: t('pages.mdToDocx.saveTitle'),
      fileName: 'document.docx',
      filter: t('pages.mdToDocx.filterDocx'),
    })
    if (!picked?.path) {
      return
    }

    // 大文件分块拼接会撑爆调用栈，这里一次性转 base64（docx 通常几十 KB）
    const base64 = toBase64(bytes)
    await hostApi.file.writeBase64(picked.path, base64)
    ElMessage.success(t('pages.mdToDocx.exported', { path: picked.path }))
  } catch (error) {
    ElMessage.error(t('pages.mdToDocx.failed', { msg: formatHostError(error) }))
  } finally {
    exporting.value = false
  }
}

/** 字节 → base64（分块避免 apply 参数过多） */
function toBase64(bytes: Uint8Array): string {
  const chunk = 0x8000
  let binary = ''
  for (let offset = 0; offset < bytes.length; offset += chunk) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + chunk))
  }

  return btoa(binary)
}
</script>

<template>
  <div class="page">
    <el-card shadow="never" class="header-card">
      <div class="toolbar">
        <span class="panel-title">{{ t('pages.mdToDocx.title') }}</span>
        <span class="subtitle">{{ t('pages.mdToDocx.subtitle') }}</span>
        <div class="toolbar-actions">
          <el-button size="small" text :icon="Document" @click="loadSample">{{ t('pages.mdToDocx.sample') }}</el-button>
          <el-button size="small" text :icon="FolderOpened" @click="openFile">{{ t('pages.mdToDocx.open') }}</el-button>
          <el-button size="small" text :disabled="!source" :icon="Delete" @click="clearAll">{{ t('pages.mdToDocx.clear') }}</el-button>
          <el-button size="small" type="primary" :loading="exporting" :icon="Download" @click="exportDocx">
            {{ t('pages.mdToDocx.export') }}
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="body">
      <el-card shadow="never" class="panel editor-panel">
        <template #header>
          <div class="card-head">
            <span class="card-title">{{ t('pages.mdToDocx.editorCard') }}</span>
            <span class="head-right hint">{{ t('pages.mdToDocx.editorHint') }}</span>
          </div>
        </template>
        <div class="editor-wrap">
          <CodeEditor v-model="source" :language="null" :placeholder="t('pages.mdToDocx.placeholder')" />
        </div>
      </el-card>

      <div class="side">
        <el-card shadow="never" class="panel">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.mdToDocx.optionCard') }}</span>
            </div>
          </template>
          <div class="row">
            <span class="k">{{ t('pages.mdToDocx.font') }}</span>
            <el-select v-model="font" size="small" class="font-select">
              <el-option label="微软雅黑" value="微软雅黑" />
              <el-option label="等线" value="等线" />
              <el-option label="宋体" value="宋体" />
              <el-option label="Calibri" value="Calibri" />
              <el-option label="Arial" value="Arial" />
            </el-select>
          </div>
          <div class="row">
            <span class="k">{{ t('pages.mdToDocx.fontSize') }}</span>
            <el-input-number v-model="fontSize" size="small" :min="8" :max="20" :step="1" class="size-input" />
            <span class="unit">pt</span>
          </div>
          <div class="row">
            <el-checkbox v-model="titleFromHeading" size="small">{{ t('pages.mdToDocx.titleFromHeading') }}</el-checkbox>
          </div>

          <div class="stats">
            <div class="stat">
              <span class="stat-value">{{ stats.headings }}</span>
              <span class="stat-label">{{ t('pages.mdToDocx.statHeadings') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ stats.paragraphs }}</span>
              <span class="stat-label">{{ t('pages.mdToDocx.statParagraphs') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ stats.listItems }}</span>
              <span class="stat-label">{{ t('pages.mdToDocx.statListItems') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ stats.tables }}</span>
              <span class="stat-label">{{ t('pages.mdToDocx.statTables') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ stats.codeBlocks }}</span>
              <span class="stat-label">{{ t('pages.mdToDocx.statCode') }}</span>
            </div>
            <div class="stat">
              <span class="stat-value">{{ stats.quotes }}</span>
              <span class="stat-label">{{ t('pages.mdToDocx.statQuotes') }}</span>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="panel outline-card">
          <template #header>
            <div class="card-head">
              <span class="card-title">{{ t('pages.mdToDocx.outlineCard') }}</span>
              <el-tag size="small" type="info" disable-transitions>{{ blocks.length }}</el-tag>
            </div>
          </template>

          <div v-if="outline.length === 0" class="empty">{{ t('pages.mdToDocx.outlineEmpty') }}</div>
          <div v-else class="outline-list">
            <div v-for="item in outline" :key="item.index" class="outline-item">
              <el-tag size="small" type="info" class="kind" disable-transitions>{{ item.kind }}</el-tag>
              <span class="text">{{ item.text || '—' }}</span>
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
  gap: var(--yd-space-2);
}

.body {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 380px);
  gap: var(--yd-space-3);
}

.panel {
  min-height: 0;

  :deep(.el-card__body) {
    height: 100%;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-2);
    padding: var(--yd-space-2) var(--el-card-padding, 16px);
  }
}

.editor-wrap {
  flex: 1;
  min-height: 0;
  min-width: 0;
  display: flex;
  overflow: hidden;
}

.side {
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.outline-card {
  flex: 1;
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

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.k {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  white-space: nowrap;
  width: 64px;
}

.font-select {
  width: 160px;
}

.size-input {
  width: 110px;
}

.unit {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.stats {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: var(--yd-space-2);
  margin-top: var(--yd-space-1);
}

.stat {
  display: flex;
  flex-direction: column;
}

.stat-value {
  font-size: 16px;
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.stat-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.outline-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.outline-item {
  display: flex;
  align-items: baseline;
  gap: var(--yd-space-2);
  min-width: 0;
}

.kind {
  flex: none;
  font-size: 11px;
}

.text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.empty {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  padding: var(--yd-space-3) 0;
}

@media (max-width: 1280px) {
  .body {
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: minmax(0, 1fr) minmax(0, 320px);
  }
}
</style>
