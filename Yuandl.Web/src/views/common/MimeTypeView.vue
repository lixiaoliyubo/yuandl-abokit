<script setup lang="ts">
import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { MIME_TYPES } from '@/utils/mimeType'
import { Delete } from '@element-plus/icons-vue'

const { t } = useI18n()

/**
 * MIME 类型查询
 * ----------------------------------------------------------------------------
 * 搜索只匹配扩展名与 MIME 类型（不含描述）。
 */

const searchText = ref('')

const filtered = computed(() => {
  const q = searchText.value.toLowerCase()
  if (!q) return MIME_TYPES
  return MIME_TYPES.filter((item) => item.ext.toLowerCase().includes(q) || item.mime.toLowerCase().includes(q))
})

/** 复制文本。 */
function copyText(text: string): void {
  if (!text) return
  navigator.clipboard
    .writeText(text)
    .then(() => ElMessage.success(t('pages.mimeType.copied')))
    .catch((cause: unknown) => ElMessage.error(t('pages.mimeType.copyFailed', { msg: formatHostError(cause) })))
}

/** 响应行点击事件。 */
function onRowClick(item: { ext: string; mime: string; desc: string }): void {
  const content = `${item.ext} - ${item.mime}${item.desc ? ` (${item.desc})` : ''}`
  copyText(content)
}

/** 响应清空事件。 */
function onClear(): void {
  searchText.value = ''
}
</script>

<template>
  <div class="mime-type">
    <!-- 搜索行 -->
    <div class="toolbar">
      <span class="toolbar-label">{{ $t('pages.mimeType.search') }}</span>
      <el-input
        v-model="searchText"
        clearable
        :placeholder="$t('pages.mimeType.searchPlaceholder')"
        @clear="onClear"
      />
      <el-button :disabled="!searchText" :icon="Delete" @click="onClear">{{ $t('pages.mimeType.clear') }}</el-button>
    </div>

    <div class="table-wrap">
      <el-table :data="filtered" size="small" border height="100%" highlight-current-row @row-click="onRowClick">
        <el-table-column :label="$t('pages.mimeType.extColumn')" prop="ext" width="140" />
        <el-table-column :label="$t('pages.mimeType.mimeColumn')" prop="mime" show-overflow-tooltip />
        <el-table-column :label="$t('pages.mimeType.descColumn')" prop="desc" show-overflow-tooltip />
      </el-table>
    </div>

    <div class="count">{{ $t('pages.mimeType.total', { count: filtered.length }) }}</div>
  </div>
</template>

<style scoped lang="scss">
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
}
</style>
