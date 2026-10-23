<script setup lang="ts">

import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { diffJson, countDiffs, type DiffKind, type DiffNode } from '@/utils/jsonDiff'
defineOptions({ name: "dataformat-json-diff" });

/**
 * JSON 结构化差异对比
 * ----------------------------------------------------------------------------
 * 两栏粘贴 → 按键路径深比较（对象按键、数组按索引），差异树形展示：
 * 新增(绿) / 删除(红) / 修改(橙) / 类型变化(紫)。逻辑在 utils/jsonDiff.ts。
 */

const oldText = ref('')
const newText = ref('')

const oldError = ref('')
const newError = ref('')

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
      newError.value = cause instanceof Error ? cause.message : String(cause)
      return []
    }
  } catch (cause: unknown) {
    oldError.value = cause instanceof Error ? cause.message : String(cause)
    return []
  }
})

const counts = computed(() => countDiffs(diffs.value))
const hasDiffs = computed(() => diffs.value.length > 0)

/** el-table 树形数据：叶子 children 置空避免展开箭头 */
const tableData = computed(() => toTable(diffs.value))

function toTable(nodes: DiffNode[]): (DiffNode & { hasChildren: boolean })[] {
  return nodes.map((node) => ({
    ...node,
    hasChildren: node.children.length > 0,
    children: node.children.length ? toTable(node.children) : undefined,
  })) as (DiffNode & { hasChildren: boolean })[]
}

const KIND_META: Record<DiffKind, { label: string; type: 'success' | 'danger' | 'warning' | 'primary' }> = {
  added: { label: '新增', type: 'success' },
  removed: { label: '删除', type: 'danger' },
  changed: { label: '修改', type: 'warning' },
  typechanged: { label: '类型变化', type: 'primary' },
}

function loadDemo(): void {
  oldText.value = DEMO_OLD
  newText.value = DEMO_NEW
  ElMessage.success('演示数据已加载')
}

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
            <span class="editor-title">旧版本</span>
            <el-tag v-if="oldError" type="danger" size="small" effect="plain">JSON 无效</el-tag>
          </div>
          <el-input v-model="oldText" type="textarea" :rows="12" class="mono" placeholder="粘贴旧版本 JSON" spellcheck="false" />
        </div>
        <div class="editor-col">
          <div class="editor-header">
            <span class="editor-title">新版本</span>
            <el-tag v-if="newError" type="danger" size="small" effect="plain">JSON 无效</el-tag>
          </div>
          <el-input v-model="newText" type="textarea" :rows="12" class="mono" placeholder="粘贴新版本 JSON" spellcheck="false" />
        </div>
      </div>
      <div class="toolbar">
        <el-button size="small" text @click="loadDemo">示例</el-button>
        <el-button size="small" text :disabled="!oldText && !newText" @click="clearAll">清空</el-button>
      </div>
    </el-card>

    <el-empty v-if="!hasDiffs && !oldError && !newError && (oldText.trim() || newText.trim())" description="两个版本结构一致 🎉" :image-size="64" />

    <el-card v-if="hasDiffs" shadow="never" class="diff-card">
      <template #header>
        <div class="diff-header">
          <span class="diff-title">差异（{{ counts.added + counts.removed + counts.changed + counts.typechanged }} 处）</span>
          <span class="diff-legend">
            <el-tag size="small" type="success" effect="plain">新增 {{ counts.added }}</el-tag>
            <el-tag size="small" type="danger" effect="plain">删除 {{ counts.removed }}</el-tag>
            <el-tag size="small" type="warning" effect="plain">修改 {{ counts.changed }}</el-tag>
            <el-tag size="small" type="primary" effect="plain">类型变化 {{ counts.typechanged }}</el-tag>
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
        <el-table-column label="键路径" min-width="260">
          <template #default="{ row }">
            <span class="path mono" :class="`path-${row.kind}`">{{ row.path }}</span>
          </template>
        </el-table-column>
        <el-table-column label="类型" width="90">
          <template #default="{ row }">
            <el-tag size="small" :type="KIND_META[row.kind as DiffKind].type" effect="plain">
              {{ KIND_META[row.kind as DiffKind].label }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="旧值" min-width="240">
          <template #default="{ row }">
            <span v-if="row.oldPreview !== undefined" class="value mono value-old">{{ row.oldPreview }}</span>
          </template>
        </el-table-column>
        <el-table-column label="新值" min-width="240">
          <template #default="{ row }">
            <span v-if="row.newPreview !== undefined" class="value mono value-new">{{ row.newPreview }}</span>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.json-diff {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.editors {
  flex-shrink: 0;
}

.editor-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
}

.editor-header {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 6px;
}

.editor-title {
  font-weight: 600;
  font-size: 13px;
}

.toolbar {
  display: flex;
  justify-content: flex-end;
  margin-top: 8px;
}

.mono {
  :deep(textarea),
  :deep(.mono-text) {
    font-family: Consolas, monospace;
  }
}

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
  font-size: 12.5px;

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
  font-size: 12px;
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
