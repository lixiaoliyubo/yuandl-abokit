<script setup lang="ts">
/**
 * 快捷键按键可视化 —— 对应旧 WPF 的 `KeyVisual` 控件（`Controls/KeyVisual/KeyVisual.xaml`）。
 * ----------------------------------------------------------------------------
 * 两种尺寸，与旧控件的 `VisualType` 一一对应：
 *
 * - `small`（旧 `VisualType.Small` / 卡片右下角预览）：**无底无边框**，10px 文字，`Margin 3,0`。
 *   旧控件在 `TextOnly` 分支把矩形底色设成 Transparent → 模板里 `ContentHolder` 直接折叠，
 *   所以视觉上只剩文字。这里同形。
 * - `large`（旧 `VisualType.Large` / 设置对话框中央）：**强调色方块**，50px 高、左右 10px 内边距、
 *   4px 圆角、12px SemiBold 文字。
 *
 * 🔴 **键名换算不在这里**：`keys` 是宿主 `HotkeyCode.GetKeysList()` 的产出，
 * 已经定好了每个元素是「修饰键名字符串」还是「虚拟键码整数」（Win=92、方向键 37-40）。
 * 前端只负责把码位画出来 —— 保留第二份映射表就会与 `KeyboardValue` 漂移。
 */
withDefaults(
  defineProps<{
    /** 逐键列表：`string` = 修饰键名/键名；`number` = 虚拟键码（Win=92、方向键 37-40） */
    keys: (string | number)[]
    size?: 'small' | 'large'
  }>(),
  { size: 'small' },
)

/** Win 键在旧 `GetKeysList()` 里的占位虚拟码 */
const WIN_VK = 92

/**
 * 方向键虚拟码 → Segoe MDL2 Assets 码位。
 *
 * 旧 `KeyVisual.Update()` 对 37/38/39/40 四个码做了字形替换（E0E2/E0E4/E0E3/E0E5），
 * 其余整数按虚拟键名显示 —— 而 `GetKeysList()` 只会塞进 92 与这四个，故只需这张表。
 */
const ARROW_GLYPHS: Record<number, string> = {
  37: '\uE0E2', // Left
  38: '\uE0E4', // Up
  39: '\uE0E3', // Right
  40: '\uE0E5', // Down
}

/** 该元素是否渲染成图标字形（而非文字） */
function isGlyph(key: string | number): boolean {
  return typeof key === 'number' && key !== WIN_VK && key in ARROW_GLYPHS
}

/** 文字模式下要显示的内容 */
function textOf(key: string | number): string {
  return typeof key === 'string' ? key : ARROW_GLYPHS[key] ?? String(key)
}
</script>

<template>
  <span class="keys" :class="`keys--${size}`">
    <span v-for="(key, index) in keys" :key="`${index}-${String(key)}`" class="keys__item">
      <!-- Win 键：旧控件用四格 logo 几何图形（Segoe 字体里刻意没有 Windows logo 字形），
           这里用同比例的 2×2 色块还原（格子 : 间隙 ≈ 683 : 136） -->
      <span v-if="key === WIN_VK" class="keys__win" aria-label="Win">
        <i /><i /><i /><i />
      </span>
      <span v-else-if="isGlyph(key)" class="yd-glyph keys__glyph">{{ textOf(key) }}</span>
      <span v-else>{{ textOf(key) }}</span>
    </span>
  </span>
</template>

<style scoped lang="scss">
.keys {
  display: inline-flex;
  align-items: center;
  white-space: nowrap;

  &__item {
    display: inline-flex;
    align-items: center;
    justify-content: center;
  }

  // ---- small：卡片上的紧凑预览（无底、无框）----
  &--small {
    .keys__item {
      margin: 0 3px;
      font-size: 10px;
    }

    .keys__glyph {
      font-size: 10px;
    }

    .keys__win {
      width: 7px;
      height: 7px;
      gap: 1px;
    }
  }

  // ---- large：设置对话框中央的强调色方块 ----
  &--large {
    gap: 10px;

    .keys__item {
      min-width: 50px;
      height: 50px;
      padding: 0 10px;
      color: var(--el-color-white);
      font-weight: 600;
      font-size: 12px;
      background: var(--el-color-primary);
      border: 1px solid var(--el-border-color);
      border-radius: 4px;
    }

    .keys__glyph {
      font-size: 12px;
    }

    .keys__win {
      width: 14px;
      height: 14px;
      gap: 2px;
    }
  }
}

// Win 键的四格 logo（用 currentColor 跟随后景色）
.keys__win {
  display: inline-grid;
  grid-template-columns: 1fr 1fr;
  grid-template-rows: 1fr 1fr;
  place-items: stretch;

  i {
    background: currentcolor;
  }
}
</style>
