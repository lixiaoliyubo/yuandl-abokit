<script setup lang="ts">
/**
 * 页面级骨架屏。
 * 路由 chunk 加载 / 页面首屏请求期间替代空白，避免"白屏 → 内容"的突兀跳变。
 */
withDefaults(
  defineProps<{
    /** 骨架行数（列表类页面用） */
    rows?: number;
    /** 形态：卡片（默认）/ 列表 / 编辑器 */
    variant?: "card" | "list" | "editor";
  }>(),
  { rows: 6, variant: "card" },
);
</script>

<template>
  <div class="page-skeleton" :class="`page-skeleton--${variant}`">
    <el-skeleton animated>
      <template #template>
        <el-skeleton-item variant="rect" class="page-skeleton__toolbar" />
        <div v-if="variant === 'card'" class="page-skeleton__cards">
          <el-skeleton-item
            v-for="i in rows"
            :key="i"
            variant="rect"
            class="page-skeleton__card"
          />
        </div>
        <!-- 🔴 v-for 不能与 v-else-if 写在同一元素上（v-if 优先级更高，会先求值 i）
             —— 必须用 template 包一层，否则编译期报错 -->
        <template v-else-if="variant === 'list'">
          <el-skeleton-item
            v-for="i in rows"
            :key="i"
            variant="text"
            class="page-skeleton__line"
          />
        </template>
        <el-skeleton-item v-else variant="rect" class="page-skeleton__editor" />
      </template>
    </el-skeleton>
  </div>
</template>

<style scoped lang="scss">
.page-skeleton {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  padding: 16px;

  &__toolbar {
    height: 40px;
    border-radius: var(--el-border-radius-base);
  }

  &__cards {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
    gap: 12px;
  }

  &__card {
    height: 96px;
    border-radius: var(--el-border-radius-base);
  }

  &__line {
    height: 18px;
  }

  &__editor {
    flex: 1;
    min-height: 0;
    border-radius: var(--el-border-radius-base);
  }
}
</style>
