<script setup lang="ts">
/**
 * 表格里的「真实文件图标」单元格（进程管理 / 软件管理 / 启动项管理共用）。
 * ----------------------------------------------------------------------------
 * 图标由宿主 `native.GetFileIcons` 提取成 data URI，取数走 `useFileIcons` 的
 * 微任务合并批量通道（几百行只发一次跨语言调用）。
 *
 * 未就绪 / 提取失败时渲染一个浅色占位块：图标是定宽方格，空着会让整行文字
 * 在图标到达的瞬间左移一下 —— 用占位块把行内布局先撑住。
 */
import { computed } from 'vue'
import { fileIcon } from '@/composables/useFileIcons'

const props = withDefaults(
  defineProps<{
    /** 图标来源路径（进程用可执行文件路径，软件用 DisplayIcon）；空串走占位块 */
    source: string
    /** 图标边长（px），与旧版 24px 档接近 */
    size?: number
  }>(),
  { size: 20 },
)

/**
 * 图标 data URI；空串 = 未就绪。
 * 这里能随图标数据自动刷新，靠的是 `fileIcon` 内部读了 `icons` 这个 ref ——
 * 换成非响应式的模块级 Map 就不会重算。
 */
const src = computed(() => fileIcon(props.source))
</script>

<template>
  <img
    v-if="src"
    class="file-icon"
    :src="src"
    :width="size"
    :height="size"
    alt=""
    draggable="false"
  />
  <span
    v-else
    class="file-icon file-icon--empty"
    :style="{ width: `${size}px`, height: `${size}px` }"
    aria-hidden="true"
  />
</template>

<style scoped>
.file-icon {
  display: inline-block;
  flex: none;
  vertical-align: middle;
  object-fit: contain;
}

/* 占位块：只用 token 的浅色差 + 小圆角，不加阴影（与全局区域区分口径一致） */
.file-icon--empty {
  background: var(--el-fill-color-lighter);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
}
</style>
