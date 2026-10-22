<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import {
  contextMenuState,
  runContextMenuAction,
  type ContextMenuAction,
} from '@/composables/desktopShell'

/**
 * 桌面右键菜单
 * ----------------------------------------------------------------------------
 * 宿主已关掉 WebView2 的浏览器默认菜单（返回 / 重新加载 / 另存为 / 打印 / 检查），
 * 这里补上桌面应用该有的四项：剪切 / 复制 / 粘贴 / 全选。
 *
 * · 只对「内容区」弹出（输入框、代码、命令输出、表格单元格）；
 *   侧栏、页头、按钮上右键**什么都不弹** —— 这正是桌面程序的样子。
 * · 不能编辑的目标只给「复制 / 全选」，无选区时复制置灰。
 * · 全局只挂一个实例（App.vue），状态在 `composables/desktopShell.ts`。
 */
const menuRef = ref<HTMLElement | null>(null)
const position = ref({ left: 0, top: 0 })

/** 打开后按实际尺寸做一次边界收敛：靠近右下角时向左上翻，避免被窗口裁掉 */
watch(
  () => [contextMenuState.visible, contextMenuState.x, contextMenuState.y] as const,
  async ([visible, x, y]) => {
    if (!visible) {
      return
    }
    position.value = { left: x, top: y }
    await nextTick()
    const el = menuRef.value
    if (!el) {
      return
    }
    const rect = el.getBoundingClientRect()
    const margin = 8
    const left = Math.min(x, window.innerWidth - rect.width - margin)
    const top = Math.min(y, window.innerHeight - rect.height - margin)
    position.value = { left: Math.max(margin, left), top: Math.max(margin, top) }
  },
  { immediate: true },
)

function onSelect(action: ContextMenuAction): void {
  void runContextMenuAction(action)
}
</script>

<template>
  <Teleport to="body">
    <div
      v-if="contextMenuState.visible"
      ref="menuRef"
      class="app-context-menu"
      :style="{ left: `${position.left}px`, top: `${position.top}px` }"
      role="menu"
      tabindex="-1"
      @contextmenu.prevent
    >
      <button
        v-for="item in contextMenuState.items"
        :key="item.action"
        type="button"
        class="app-context-menu__item"
        role="menuitem"
        :disabled="item.disabled"
        @mousedown.prevent
        @click="onSelect(item.action)"
      >
        <span class="app-context-menu__label">{{ item.label }}</span>
        <span class="app-context-menu__shortcut">{{ item.shortcut }}</span>
      </button>
    </div>
  </Teleport>
</template>

<style scoped lang="scss">
// 层级要压过 EP 的 dropdown / dialog（2000+）
.app-context-menu {
  position: fixed;
  z-index: 4000;
  min-width: 168px;
  padding: var(--yd-space-1);
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: var(--yd-radius-sm);
  box-shadow: var(--yd-shadow-2);
}

.app-context-menu__item {
  display: flex;
  gap: var(--yd-space-4);
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: 6px 10px;
  font-family: var(--yd-font-sans);
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-primary);
  text-align: left;
  cursor: pointer;
  background: transparent;
  border: 0;
  border-radius: var(--yd-radius-xs);

  &:hover:not(:disabled) {
    background: var(--el-color-primary-light-9);
    color: var(--el-color-primary);
  }

  &:disabled {
    color: var(--el-text-color-disabled);
    cursor: default;
  }
}

.app-context-menu__shortcut {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.app-context-menu__item:disabled .app-context-menu__shortcut {
  color: var(--el-text-color-disabled);
}
</style>
