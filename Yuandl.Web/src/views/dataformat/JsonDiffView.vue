<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { diffJson, countDiffs, type DiffKind, type DiffNode } from '@/utils/jsonDiff'
import CodeEditor from '@/components/CodeEditor.vue'
import { Delete, Document } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-json-diff" });

/**
 * JSON 结构化差异对比
 * ----------------------------------------------------------------------------
 * 两栏粘贴 → 按键路径深比较（对象按键、数组按索引），差异树形展示：
 * 新增(绿) / 删除(红) / 修改(橙) / 类型变化(紫)。逻辑在 utils/jsonDiff.ts。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/jsonDiff.ts`
 *    的 `jsonDiff` 命名空间下。
 */

const { t } = useI18n()

const oldText = ref('')
const newText = ref('')

const oldError = ref('')
const newError = ref('')

/** 示例 JSON —— 是**示例数据**本身，不翻译 */
const DEMO_OLD = `{
  "name": "yuandl-tools",
  "version": "1.2.0",
  "deps": { "vue": "^3.4.0", "pinia": "^3.0.0" },
  "tags": ["dev", "tools"]
}`
const DEMO_NEW = `{
  "name": "yuandl-tools",
  "version": "1.3.0",
  "deps": { "vue": "^3.5.0", "pinia": "^3.0.0", "element-plus": "^2.14.0" },
  "tags": ["dev"],
  "private": true
}`

const diffs = computed<DiffNode[]>(() => {
  oldError.value = ''
  newError.value = ''
  if (!oldText.value.trim() && !newText.value.trim()) return []
  try {
    const oldV = oldText.value.trim() ? JSON.parse(oldText.value) : undefined
    try {
      const newV = newText.value.trim() ? JSON.parse(newText.value) : undefined
      return diffJson(oldV ?? null, newV ?? null)
    } catch (cause: unknown) {
      newError.value = formatHostError(cause)
      return []
    }
  } catch (cause: unknown) {
    oldError.value = formatHostError(cause)
    return []
  }
})

const counts = computed(() => countDiffs(diffs.value))
const hasDiffs = computed(() => diffs.value.length > 0)
const totalDiffs = computed(
  () => counts.value.added + counts.value.removed + counts.value.changed + counts.value.typechanged,
)

/** el-table 树形数据：叶子 children 置空避免展开箭头 */
const tableData = computed(() => toTable(diffs.value))

/** 转换为数据表。 */
function toTable(nodes: DiffNode[]): (DiffNode & { hasChildren: boolean })[] {
  return nodes.map((node) => ({
    ...node,
    hasChildren: node.children.length > 0,
    children: node.children.length ? toTable(node.children) : undefined,
  })) as (DiffNode & { hasChildren: boolean })[]
}

/**
 * 差异类型的展示元信息。
 *
 * 🔴 放在 `computed` 里而不是模块级常量 —— `t()` 必须在渲染时调用，
 *    否则切语言后标签不会刷新（模块级常量只算一次）。
 */
const KIND_META = computed<Record<DiffKind, { label: string; type: 'success' | 'danger' | 'warning' | 'primary' }>>(() => ({
  added: { label: t('pages.jsonDiff.kinds.added'), type: 'success' },
  removed: { label: t('pages.jsonDiff.kinds.removed'), type: 'danger' },
  changed: { label: t('pages.jsonDiff.kinds.changed'), type: 'warning' },
  typechanged: { label: t('pages.jsonDiff.kinds.typechanged'), type: 'primary' },
}))

/** 加载示例。 */
function loadDemo(): void {
  oldText.value = DEMO_OLD
  newText.value = DEMO_NEW
  ElMessage.success(t('pages.jsonDiff.demoLoaded'))
}

/** 清空全部。 */
function clearAll(): void {
  oldText.value = ''
  newText.value = ''
}
</script>

<template>
  <div class="json-diff">
    <el-card shadow="never" class="editors">
      <div class="editor-grid">
        <div class="editor-col">
          <div class="editor-header">
            <span class="editor-title">{{ t('pages.jsonDiff.oldVersion') }}</span>
            <el-tag v-if="oldError" type="danger" size="small" effect="plain">
              {{ t('pages.jsonDiff.invalidJson') }}
            </el-tag>
          </div>
          <CodeEditor
            v-model="oldText"
            class="editor"
            language="json"
            :placeholder="t('pages.jsonDiff.pasteOldPlaceholder')"
          />
        </div>
        <div class="editor-col">
          <div class="editor-header">
            <span class="editor-title">{{ t('pages.jsonDiff.newVersion') }}</span>
            <el-tag v-if="newError" type="danger" size="small" effect="plain">
              {{ t('pages.jsonDiff.invalidJson') }}
            </el-tag>
          </div>
          <CodeEditor
            v-model="newText"
            class="editor"
            language="json"
            :placeholder="t('pages.jsonDiff.pasteNewPlaceholder')"
          />
        </div>
      </div>
      <div class="toolbar">
        <el-button size="small" text :icon="Document" @click="loadDemo">{{ t('pages.jsonDiff.sample') }}</el-button>
        <el-button size="small" text :disabled="!oldText && !newText" :icon="Delete" @click="clearAll">
          {{ t('pages.jsonDiff.clear') }}
        </el-button>
      </div>
    </el-card>

    <el-empty
      v-if="!hasDiffs && !oldError && !newError && (oldText.trim() || newText.trim())"
      :description="t('pages.jsonDiff.sameStructure')"
      :image-size="64"
    />

    <el-card v-if="hasDiffs" shadow="never" class="diff-card">
      <template #header>
        <div class="diff-header">
          <span class="diff-title">{{ t('pages.jsonDiff.diffTitle', { count: totalDiffs }) }}</span>
          <span class="diff-legend">
            <el-tag size="small" type="success" effect="plain">
              {{ t('pages.jsonDiff.legend.added', { count: counts.added }) }}
            </el-tag>
            <el-tag size="small" type="danger" effect="plain">
              {{ t('pages.jsonDiff.legend.removed', { count: counts.removed }) }}
            </el-tag>
            <el-tag size="small" type="warning" effect="plain">
              {{ t('pages.jsonDiff.legend.changed', { count: counts.changed }) }}
            </el-tag>
            <el-tag size="small" type="primary" effect="plain">
              {{ t('pages.jsonDiff.legend.typechanged', { count: counts.typechanged }) }}
            </el-tag>
          </span>
        </div>
      </template>

      <el-table
        :data="tableData"
        row-key="path"
        :tree-props="{ children: 'children' }"
        default-expand-all
        size="small"
        class="diff-table"
      >
        <el-table-column :label="t('pages.jsonDiff.columns.path')" min-width="260">
          <template #default="{ row }">
            <span class="path mono" :class="`path-${row.kind}`">{{ row.path }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.jsonDiff.columns.type')" width="110">
          <template #default="{ row }">
            <el-tag size="small" :type="KIND_META[row.kind as DiffKind].type" effect="plain">
              {{ KIND_META[row.kind as DiffKind].label }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.jsonDiff.columns.oldValue')" min-width="240">
          <template #default="{ row }">
            <span v-if="row.oldPreview !== undefined" class="value mono value-old">{{ row.oldPreview }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.jsonDiff.columns.newValue')" min-width="240">
          <template #default="{ row }">
            <span v-if="row.newPreview !== undefined" class="value mono value-new">{{ row.newPreview }}</span>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → 编辑器卡片 → 双栏网格 → 单栏 → CodeEditor
   滚动只发生在 .diff-card（差异表）内部，页面本身不滚。 */
.json-diff {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

/* 编辑器卡片：占据剩余高度，卡片 body 也要参与 flex 分配 */
.editors {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    flex: 1;
    min-height: 0;
  }
}

.editor-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.editor-col {
  display: flex;
  flex-direction: column;
  min-height: 0;
  min-width: 0;
}

/* CodeEditor 撑满单栏剩余高度 */
.editor {
  flex: 1;
  min-height: 0;
  min-width: 0;
}

.editor-header {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 6px;
  flex-shrink: 0;
}

.editor-title {
  font-weight: 600;
  font-size: var(--yd-font-xs);
}

.toolbar {
  display: flex;
  justify-content: flex-end;
  margin-top: 8px;
  flex-shrink: 0;
}

/* 等宽字体由全局 `.mono`（styles/_base.scss）提供，此处不重复定义 */

.diff-card {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.diff-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}

.diff-title {
  font-weight: 600;
}

.diff-legend {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.path {
  font-size: var(--yd-font-xs);

  &.path-added {
    color: var(--el-color-success);
  }

  &.path-removed {
    color: var(--el-color-danger);
  }

  &.path-changed {
    color: var(--el-color-warning);
  }

  &.path-typechanged {
    color: var(--el-color-primary);
  }
}

.value {
  font-size: var(--yd-font-xs);
  word-break: break-all;
}

.value-old {
  color: var(--el-text-color-secondary);
  text-decoration: line-through;
}

.value-new {
  color: var(--el-text-color-primary);
}
</style>
