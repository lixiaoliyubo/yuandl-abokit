<script setup lang="ts">
/**
 * 页面级骨架屏。
 * 路由 chunk 加载 / 页面首屏请求期间替代空白，避免"白屏 → 内容"的突兀跳变。
 *
 * 🔴 variant 必须与目标页面的**真实布局同构**（映射表见 router/skeletons.ts）：
 * 骨架 → 内容切换时布局不变，才不会有「骨架是一种版式、内容是另一种」的跳变。
 */
withDefaults(
  defineProps<{
    /** 骨架行数（列表类页面用） */
    rows?: number;
    /** 形态：card=卡片/表单（默认）｜ list=纯文本行 ｜ editor=单编辑器 ｜ table=表格 ｜ split=双栏编辑器 */
    variant?: "card" | "list" | "editor" | "table" | "split";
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
        <template v-else-if="variant === 'table'">
          <el-skeleton-item
            v-for="i in Math.min(rows, 8)"
            :key="i"
            variant="text"
            class="page-skeleton__trow"
          />
          <el-skeleton-item variant="rect" class="page-skeleton__table" />
        </template>
        <div v-else-if="variant === 'split'" class="page-skeleton__columns">
          <el-skeleton-item variant="rect" class="page-skeleton__pane" />
          <el-skeleton-item variant="rect" class="page-skeleton__pane" />
        </div>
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

  /* 表格形态：先几行表头/行占位，再一块随高度撑满的表体 */
  &__trow {
    height: 16px;
  }

  &__table {
    flex: 1;
    min-height: 120px;
    border-radius: var(--el-border-radius-base);
  }

  /* 双栏形态：左右两块等宽编辑区，与转换工具的真实两栏一致 */
  &__columns {
    flex: 1;
    min-height: 0;
    display: grid;
    grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
    gap: 12px;
  }

  &__pane {
    height: 100%;
    min-height: 160px;
    border-radius: var(--el-border-radius-base);
  }

  &__editor {
    flex: 1;
    min-height: 0;
    border-radius: var(--el-border-radius-base);
  }
}
</style>
