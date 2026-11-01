<!--
  工具：SVG 精灵图（菜单：多媒体）
  路由：/mediaing/svg-sprite
  前后端链路：@/api/web
-->

<script setup lang="ts">
/**
 * SVG 精灵图生成（#59）—— 解析与合成全在 `utils/svgSprite.ts`，本页只管导入与展示。
 *
 * 导入有两条通道：
 * 1. 「选择文件」走宿主文件对话框（WebView2 里最稳，能多选）；
 * 2. 拖放走浏览器 `DataTransfer`，WebView2 支持，但个别环境会因权限被拦，
 *    因此只作为补充通道，失败时给出提示而不是静默无反应。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { buildSprite } from '@/utils/svgSprite'
import type { SvgIconError, SvgIconInput } from '@/utils/svgSprite'
import { CopyDocument, Delete, DocumentChecked, FolderOpened } from '@element-plus/icons-vue'
import { pickOpen, pickSave, readText, writeText, copyText } from '@/api/web'

defineOptions({ name: 'mediaing-svg-sprite' })

const { t } = useI18n()

/** 已导入的源文件（只增不减的顺序即展示顺序） */
const inputs = ref<SvgIconInput[]>([])
/** symbol id 前缀 */
const prefix = ref('icon-')
/** 是否移除硬编码颜色 */
const stripColor = ref(true)
/** 当前输出格式 */
const format = ref<'html' | 'vue'>('html')
/** 导入中（宿主读文件是异步的，避免重复点击） */
const importing = ref(false)
/** 拖放高亮 */
const dragging = ref(false)

/** 生成结果（参数一变就重算，纯函数 + computed 足够） */
const result = computed(() => buildSprite(inputs.value, { prefix: prefix.value, stripColor: stripColor.value }))

/** 当前输出内容 */
const output = computed(() => (format.value === 'html' ? result.value.html : result.value.vue))

/** 列表行：成功 / 重复 / 失败三类合一，按文件名排序便于对照 */
type RowKind = 'ok' | 'duplicate' | 'error'

interface Row {
  /** 行主键：`ok:<id>` / `dup:<下标>:<文件名>` / `err:<下标>:<文件名>`，保证三类混排也不撞 key */
  key: string
  /** 源文件名（排序与展示用） */
  name: string
  /** 生成的 symbol id（`error` 行没有 id，为空串） */
  id: string
  /** 原图 viewBox（`error` 行为空串） */
  viewBox: string
  /** 原始字节数（`error` 行为 0） */
  size: number
  /** 处理结果类型：成功 / 重复（同内容已被前一个占用）/ 失败 */
  kind: RowKind
  /** 失败原因码（仅 `kind === 'error'`，页面据此查词条） */
  reason?: SvgIconError['reason']
  /** 与之内容重复的前一个 symbol id（仅 `kind === 'duplicate'`） */
  duplicateOf?: string
}

const rows = computed<Row[]>(() => {
  const merged: Row[] = [
    ...result.value.icons.map((icon) => ({
      key: `ok:${icon.id}`,
      name: icon.name,
      id: icon.id,
      viewBox: icon.viewBox,
      size: icon.bytes,
      kind: 'ok' as RowKind,
    })),
    ...result.value.duplicates.map((icon, index) => ({
      key: `dup:${index}:${icon.name}`,
      name: icon.name,
      id: icon.id,
      viewBox: icon.viewBox,
      size: icon.bytes,
      kind: 'duplicate' as RowKind,
      duplicateOf: icon.duplicateOf,
    })),
    ...result.value.errors.map((error, index) => ({
      key: `err:${index}:${error.name}`,
      name: error.name,
      id: '',
      viewBox: '',
      size: 0,
      kind: 'error' as RowKind,
      reason: error.reason,
    })),
  ]

  return merged.sort((left, right) => left.name.localeCompare(right.name))
})

/** 字节数展示 */
function formatSize(bytes: number): string {
  if (bytes <= 0) {
    return '—'
  }
  if (bytes < 1024) {
    return `${bytes} B`
  }
  return `${(bytes / 1024).toFixed(1)} KB`
}

/** 状态文案 */
function statusText(row: Row): string {
  if (row.kind === 'ok') {
    return t('pages.svgSprite.statusOk')
  }
  if (row.kind === 'duplicate') {
    return t('pages.svgSprite.statusDuplicate')
  }
  return t('pages.svgSprite.statusError')
}

/** 状态颜色：重复是提示、失败是警告 */
function statusType(row: Row): 'success' | 'info' | 'danger' {
  if (row.kind === 'ok') {
    return 'success'
  }
  if (row.kind === 'duplicate') {
    return 'info'
  }
  return 'danger'
}

/** 失败原因文案 */
function reasonText(reason: SvgIconError['reason'] | undefined): string {
  switch (reason) {
    case 'empty':
      return t('pages.svgSprite.reasonEmpty')
    case 'notSvg':
      return t('pages.svgSprite.reasonNotSvg')
    case 'unsafe':
      return t('pages.svgSprite.reasonUnsafe')
    case 'noViewBox':
      return t('pages.svgSprite.reasonNoViewBox')
    default:
      return ''
  }
}

/** 统计串 */
const statLine = computed(() => {
  const size = result.value.icons.reduce((sum, icon) => sum + icon.bytes, 0)
  return t('pages.svgSprite.statLine', {
    icons: result.value.icons.length,
    duplicates: result.value.duplicates.length,
    errors: result.value.errors.length,
    size: formatSize(size),
  })
})

/** 追加一批输入（同名同内容的重复交给 buildSprite 去重，这里不做判重） */
function appendInputs(items: SvgIconInput[]): void {
  if (items.length === 0) {
    return
  }
  inputs.value = [...inputs.value, ...items]
}

/** 通过宿主对话框选文件（WebView2 里最可靠的多选通道） */
async function chooseFiles(): Promise<void> {
  importing.value = true
  try {
    const picked = await pickOpen({
      title: t('pages.svgSprite.addFiles'),
      filter: t('pages.svgSprite.filterSvg'),
      multiselect: true,
    })

    const items: SvgIconInput[] = []
    for (const item of picked?.items ?? []) {
      const name = item.path.split(/[\\/]/).pop() ?? item.path
      try {
        const file = await readText(item)
        items.push({ name, source: file.text })
      } catch (error) {
        ElMessage.error(`${name}: ${error instanceof Error ? error.message : String(error)}`)
      }
    }
    appendInputs(items)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    importing.value = false
  }
}

/** 拖放导入 */
async function onDrop(event: DragEvent): Promise<void> {
  dragging.value = false
  const files = Array.from(event.dataTransfer?.files ?? []).filter((file) =>
    file.name.toLowerCase().endsWith('.svg'),
  )
  if (files.length === 0) {
    return
  }

  const items: SvgIconInput[] = []
  for (const file of files) {
    try {
      items.push({ name: file.name, source: await file.text() })
    } catch (error) {
      ElMessage.error(`${file.name}: ${error instanceof Error ? error.message : String(error)}`)
    }
  }
  appendInputs(items)
}

/** 清空列表 */
function clearAll(): void {
  inputs.value = []
}

/** 复制输出 */
async function copyOutput(): Promise<void> {
  if (result.value.icons.length === 0) {
    return
  }
  try {
    await copyText(output.value)
    ElMessage.success(t('pages.svgSprite.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.svgSprite.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 保存输出到文件 */
async function saveOutput(): Promise<void> {
  const isVue = format.value === 'vue'
  try {
    const picked = await pickSave({
      title: t('pages.svgSprite.saveTitle'),
      fileName: isVue ? 'SpriteIcon.vue' : 'sprite.html',
      filter: isVue ? t('pages.svgSprite.filterVue') : t('pages.svgSprite.filterHtml'),
    })
    if (!picked?.item) {
      return
    }

    await writeText(picked.item, output.value)
    ElMessage.success(t('pages.svgSprite.saved', { path: picked.item.path }))
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}
</script>

<template>
  <div class="sprite-page">
    <el-card shadow="never" class="panel">
      <div class="bar">
        <el-input v-model="prefix" class="prefix-input" :placeholder="t('pages.svgSprite.prefix')">
          <template #prepend>{{ t('pages.svgSprite.prefix') }}</template>
        </el-input>

        <div class="option">
          <el-switch v-model="stripColor" />
          <span class="option-label">{{ t('pages.svgSprite.stripColor') }}</span>
        </div>

        <div class="bar-actions">
          <el-button :loading="importing" :icon="FolderOpened" @click="chooseFiles">{{ t('pages.svgSprite.addFiles') }}</el-button>
          <el-button :disabled="inputs.length === 0" :icon="Delete" @click="clearAll">{{ t('pages.svgSprite.clearAll') }}</el-button>
        </div>
      </div>
      <div class="option-hint">
        {{ t('pages.svgSprite.stripColorHint') }} · {{ t('pages.svgSprite.prefixHint') }}
      </div>
    </el-card>

    <div class="split">
      <el-card shadow="never" class="panel list-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.svgSprite.filesTitle', { count: inputs.length }) }}</span>
            <el-tag v-if="inputs.length > 0" size="small" effect="plain">{{ statLine }}</el-tag>
          </div>
        </template>

        <div
          class="dropzone"
          :class="{ 'is-dragging': dragging }"
          @dragover.prevent="dragging = true"
          @dragleave.prevent="dragging = false"
          @drop.prevent="onDrop"
        >
          <span class="dropzone-icon">+</span>
          <span class="dropzone-text">{{ t('pages.svgSprite.dropHint') }}</span>
          <el-button size="small" text type="primary" :icon="FolderOpened" @click="chooseFiles">
            {{ t('pages.svgSprite.addFiles') }}
          </el-button>
        </div>

        <div class="table-wrap">
          <el-table :data="rows" height="100%" stripe empty-text=" ">
            <el-table-column prop="name" :label="t('pages.svgSprite.colName')" min-width="140" show-overflow-tooltip />
            <el-table-column prop="id" :label="t('pages.svgSprite.colId')" min-width="130" show-overflow-tooltip />
            <el-table-column prop="viewBox" :label="t('pages.svgSprite.colViewBox')" width="120" />
            <el-table-column :label="t('pages.svgSprite.colSize')" width="86">
              <template #default="{ row }">{{ formatSize(row.size) }}</template>
            </el-table-column>
            <el-table-column :label="t('pages.svgSprite.colStatus')" min-width="150">
              <template #default="{ row }">
                <el-tag :type="statusType(row)" size="small" effect="plain">{{ statusText(row) }}</el-tag>
                <span v-if="row.kind === 'duplicate'" class="row-note">
                  {{ t('pages.svgSprite.duplicateOf', { id: row.duplicateOf }) }}
                </span>
                <span v-else-if="row.kind === 'error'" class="row-note">{{ reasonText(row.reason) }}</span>
              </template>
            </el-table-column>
          </el-table>
        </div>
      </el-card>

      <el-card shadow="never" class="panel output-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.svgSprite.outputTitle') }}</span>
            <div class="output-actions">
              <el-radio-group v-model="format">
                <el-radio-button value="html">{{ t('pages.svgSprite.formatHtml') }}</el-radio-button>
                <el-radio-button value="vue">{{ t('pages.svgSprite.formatVue') }}</el-radio-button>
              </el-radio-group>
              <el-button size="small" text :disabled="result.icons.length === 0" :icon="CopyDocument" @click="copyOutput">
                {{ t('pages.svgSprite.copy') }}
              </el-button>
              <el-button size="small" text :disabled="result.icons.length === 0" :icon="DocumentChecked" @click="saveOutput">
                {{ t('pages.svgSprite.save') }}
              </el-button>
            </div>
          </div>
        </template>

        <div class="editor">
          <CodeEditor
            :model-value="output"
            language="xml"
            readonly
            :placeholder="t('pages.svgSprite.emptyOutput')"
          />
        </div>
      </el-card>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.svgSprite.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.svgSprite.noteSymbol') }}</li>
        <li>{{ t('pages.svgSprite.noteColor') }}</li>
        <li>{{ t('pages.svgSprite.noteDedup') }}</li>
        <li>{{ t('pages.svgSprite.noteSecurity') }}</li>
        <li>{{ t('pages.svgSprite.noteOptimize') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.sprite-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.bar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px 16px;
}

.prefix-input {
  width: 240px;
}

.option {
  display: flex;
  align-items: center;
  gap: 8px;
}

.option-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
}

.option-hint {
  margin-top: 8px;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.split {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.list-panel,
.output-panel {
  display: flex;
  flex-direction: column;
  min-height: 0;
  min-width: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  min-height: 24px;
}

.panel-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.output-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.dropzone {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  padding: 14px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--ydl-surface);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  transition: border-color 0.15s;
}

.dropzone.is-dragging {
  border-color: var(--el-color-primary);
}

.dropzone-icon {
  font-size: var(--ydl-font-md);
  color: var(--el-text-color-placeholder);
}

.table-wrap {
  flex: 1;
  min-height: 0;
}

.row-note {
  margin-left: 8px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.editor {
  flex: 1;
  min-height: 0;
  min-width: 0;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
