<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { MIME_TYPES } from '@/utils/mimeType'

/**
 * MIME 类型查询
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Utility/MimeTypePage`（XAML + VM 181 行）
 * 与 `Yuandl.Common/Helper/MimeTypeHelper.cs`（623 条 MIME 字典）。
 * 搜索只匹配扩展名与 MIME 类型（不含描述，对齐旧版 `UpdateFilteredList`）。
 */

const searchText = ref('')

const filtered = computed(() => {
  const q = searchText.value.toLowerCase()
  if (!q) return MIME_TYPES
  return MIME_TYPES.filter((item) => item.ext.toLowerCase().includes(q) || item.mime.toLowerCase().includes(q))
})

function copyText(text: string): void {
  if (!text) return
  navigator.clipboard
    .writeText(text)
    .then(() => ElMessage.success('复制成功'))
    .catch((cause: unknown) => ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`))
}

function onRowClick(item: { ext: string; mime: string; desc: string }): void {
  const content = `${item.ext} - ${item.mime}${item.desc ? ` (${item.desc})` : ''}`
  copyText(content)
}

function onClear(): void {
  searchText.value = ''
}
</script>

<template>
  <div class="mime-type">
    <!-- 搜索行：对照旧版「搜索 label + 长输入框 + 清除按钮」布局 -->
    <div class="toolbar">
      <span class="toolbar-label">搜索</span>
      <el-input
        v-model="searchText"
        clearable
        placeholder="输入扩展名（如 .txt）或 MIME 类型（如 text/plain）进行搜索"
        @clear="onClear"
      />
      <el-button :disabled="!searchText" @click="onClear">清除</el-button>
    </div>

    <div class="table-wrap">
      <el-table :data="filtered" size="small" border height="100%" highlight-current-row @row-click="onRowClick">
        <el-table-column label="扩展名" prop="ext" width="140" />
        <el-table-column label="MIME 类型" prop="mime" show-overflow-tooltip />
        <el-table-column label="描述" prop="desc" show-overflow-tooltip />
      </el-table>
    </div>

    <div class="count">共 {{ filtered.length }} 项 · 点击行复制</div>
  </div>
</template>

<style scoped>
.mime-type {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

/*
 * 🔴 搜索行必须 flex-shrink:0 —— 否则 623 行的表格按内容高度参与
 *    flex 分配，会把搜索行整行挤没（表现为"上面少了搜索"）。
 */
.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-shrink: 0;
}

.toolbar-label {
  font-size: 13px;
  color: var(--el-text-color-regular);
  white-space: nowrap;
}

/* 表格占剩余全部高度，出滚动条而不是把页面撑高 */
.table-wrap {
  flex: 1;
  min-height: 0;
}

.count {
  flex-shrink: 0;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}
</style>
