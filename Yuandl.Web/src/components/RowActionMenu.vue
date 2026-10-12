<script setup lang="ts">
/**
 * 表格操作列的统一「更多」下拉菜单 —— 行级操作按钮 > 2 个时的收口。
 * ----------------------------------------------------------------------------
 * 约定（用户 UI 规范）：表格操作列的按钮超过 2 个 → 全部收进一个下拉；
 * 恰好 2 个 → 用 `el-button-group`。本组件承担前者。
 *
 * 每个下拉项统一「图标 + 文字」，危险操作可标 `danger` 红字、用 `divided` 分隔。
 * 事件统一走 `command` 字符串回抛，由页面自己分发（与 el-dropdown 原生一致）。
 */
import { ArrowDown } from '@element-plus/icons-vue'
import type { Component } from 'vue'

/** 一条下拉操作项。 */
export interface RowActionItem {
  /** 命令标识（回抛给页面的 `@command`）。 */
  command: string
  /** 显示文字。 */
  label: string
  /** 图标组件（页面传入自己的 `@element-plus/icons-vue` 图标）。 */
  icon?: Component
  /** 危险操作（红色）。 */
  danger?: boolean
  /** 项前加分隔线。 */
  divided?: boolean
  /** 禁用。 */
  disabled?: boolean
}

defineProps<{
  /** 操作项清单（顺序即显示顺序）。 */
  items: RowActionItem[]
}>()

const emit = defineEmits<{
  (e: 'command', command: string): void
}>()

function onCommand(command: string): void {
  emit('command', command)
}
</script>

<template>
  <el-dropdown trigger="click" @command="onCommand">
    <el-button size="small" type="primary" plain>
      操作<el-icon class="el-icon--right"><ArrowDown /></el-icon>
    </el-button>
    <template #dropdown>
      <el-dropdown-menu>
        <el-dropdown-item
          v-for="item in items"
          :key="item.command"
          :command="item.command"
          :divided="item.divided"
          :disabled="item.disabled"
        >
          <span class="row-action__item" :class="{ 'is-danger': item.danger }">
            <el-icon v-if="item.icon" class="row-action__icon"><component :is="item.icon" /></el-icon>
            {{ item.label }}
          </span>
        </el-dropdown-item>
      </el-dropdown-menu>
    </template>
  </el-dropdown>
</template>

<style scoped>
.row-action__item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.row-action__icon {
  font-size: 14px;
}

.row-action__item.is-danger {
  color: var(--el-color-danger);
}
</style>
