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
 * 这里补上桌面应用该有的能力：
 *
 * · **文本动作**：剪切 / 复制 / 粘贴 / 全选 —— 只对「内容区」（输入框、代码、
 *   命令输出、表格单元格）出现，且无选区时复制/剪切置灰。
 * · **页面动作**：刷新页面（F5）/ 开发者工具（F12）—— 任何位置都出现，
 *   包括侧栏、页头、空白处。排查问题时最需要刷新，兜底菜单就该处处可用。
 *
 * ⚠️ **开发期「全功能开放」**：`isContextMenuFullAccess()` 返回 true（默认）时，
 *    上面的裁剪与置灰全部跳过 —— 六项恒显示、恒可点，右键处元素一律当作动作
 *    落点。项目稳定后把 `yd-context-menu-full` 置为 `'off'` 即回到成品行为。
 *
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

/** 响应选择事件。 */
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
        :class="{
          'is-divided': item.dividerBefore,
          'is-muted': item.muted,
        }"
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

// 分组分隔线：用伪元素画，避免破坏 flex 布局与 hover 区域
.app-context-menu__item.is-divided {
  margin-top: 5px;
  position: relative;

  &::before {
    position: absolute;
    top: -3px;
    right: 4px;
    left: 4px;
    height: 1px;
    content: '';
    background: var(--el-border-color-lighter);
  }
}

// 开发者工具属调试入口，压一档颜色，不与常用文本动作争视线
.app-context-menu__item.is-muted .app-context-menu__label {
  color: var(--el-text-color-secondary);
}

.app-context-menu__item.is-muted:hover:not(:disabled) .app-context-menu__label {
  color: var(--el-color-primary);
}

.app-context-menu__shortcut {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.app-context-menu__item:disabled .app-context-menu__shortcut {
  color: var(--el-text-color-disabled);
}
</style>
