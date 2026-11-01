/**
 * Tailwind ↔ CSS 双向映射 —— 纯逻辑，零依赖、零文案。
 * ---------------------------------------------------------------------------
 * 正向（类名 → CSS）：内置 Tailwind v3 默认标度（间距 / 字号 / 颜色 / 圆角 /
 * 阴影）与常用工具类，支持任意值 `w-[13px]` 与变体前缀 `hover:` / `md:`。
 *
 * 反向（CSS → Tailwind）：先用「声明 → 类名」逆查表做精确匹配 —— 命中标准档位
 * 就给标准类（`padding: 1rem` → `p-4`）；未命中标准档位但该属性支持任意值时
 * 退化为任意值类（`width: 13px` → `w-[13px]`）；两者都不行才判为无法转换。
 * 🔴 刻意**不做「最接近但不等价」的猜测**：类名和声明只要差一点，用户拿去用
 *    就会得到与预期不同的布局，比"没转换"更糟。
 *
 * 🔴 下面的 HEX 是 Tailwind 官方默认调色板的**字典数据**（与 utils/colorData.ts
 *    同性质），不是界面配色，因此不进 --ydl-* 主题 token。
 */

/** Tailwind 默认调色板的档位顺序（与 PALETTE 的数组下标一一对应） */
const SHADES = ['50', '100', '200', '300', '400', '500', '600', '700', '800', '900', '950'] as const

/** Tailwind v3 默认调色板：22 个色系 × 11 档 */
const PALETTE: Record<string, readonly string[]> = {
  slate: ['#f8fafc', '#f1f5f9', '#e2e8f0', '#cbd5e1', '#94a3b8', '#64748b', '#475569', '#334155', '#1e293b', '#0f172a', '#020617'],
  gray: ['#f9fafb', '#f3f4f6', '#e5e7eb', '#d1d5db', '#9ca3af', '#6b7280', '#4b5563', '#374151', '#1f2937', '#111827', '#030712'],
  zinc: ['#fafafa', '#f4f4f5', '#e4e4e7', '#d4d4d8', '#a1a1aa', '#71717a', '#52525b', '#3f3f46', '#27272a', '#18181b', '#09090b'],
  neutral: ['#fafafa', '#f5f5f5', '#e5e5e5', '#d4d4d4', '#a3a3a3', '#737373', '#525252', '#404040', '#262626', '#171717', '#0a0a0a'],
  stone: ['#fafaf9', '#f5f5f4', '#e7e5e4', '#d6d3d1', '#a8a29e', '#78716c', '#57534e', '#44403c', '#292524', '#1c1917', '#0c0a09'],
  red: ['#fef2f2', '#fee2e2', '#fecaca', '#fca5a5', '#f87171', '#ef4444', '#dc2626', '#b91c1c', '#991b1b', '#7f1d1d', '#450a0a'],
  orange: ['#fff7ed', '#ffedd5', '#fed7aa', '#fdba74', '#fb923c', '#f97316', '#ea580c', '#c2410c', '#9a3412', '#7c2d12', '#431407'],
  amber: ['#fffbeb', '#fef3c7', '#fde68a', '#fcd34d', '#fbbf24', '#f59e0b', '#d97706', '#b45309', '#92400e', '#78350f', '#451a03'],
  yellow: ['#fefce8', '#fef9c3', '#fef08a', '#fde047', '#facc15', '#eab308', '#ca8a04', '#a16207', '#854d0e', '#713f12', '#422006'],
  lime: ['#f7fee7', '#ecfccb', '#d9f99d', '#bef264', '#a3e635', '#84cc16', '#65a30d', '#4d7c0f', '#3f6212', '#365314', '#1a2e05'],
  green: ['#f0fdf4', '#dcfce7', '#bbf7d0', '#86efac', '#4ade80', '#22c55e', '#16a34a', '#15803d', '#166534', '#14532d', '#052e16'],
  emerald: ['#ecfdf5', '#d1fae5', '#a7f3d0', '#6ee7b7', '#34d399', '#10b981', '#059669', '#047857', '#065f46', '#064e3b', '#022c22'],
  teal: ['#f0fdfa', '#ccfbf1', '#99f6e4', '#5eead4', '#2dd4bf', '#14b8a6', '#0d9488', '#0f766e', '#115e59', '#134e4a', '#042f2e'],
  cyan: ['#ecfeff', '#cffafe', '#a5f3fc', '#67e8f9', '#22d3ee', '#06b6d4', '#0891b2', '#0e7490', '#155e75', '#164e63', '#083344'],
  sky: ['#f0f9ff', '#e0f2fe', '#bae6fd', '#7dd3fc', '#38bdf8', '#0ea5e9', '#0284c7', '#0369a1', '#075985', '#0c4a6e', '#082f49'],
  blue: ['#eff6ff', '#dbeafe', '#bfdbfe', '#93c5fd', '#60a5fa', '#3b82f6', '#2563eb', '#1d4ed8', '#1e40af', '#1e3a8a', '#172554'],
  indigo: ['#eef2ff', '#e0e7ff', '#c7d2fe', '#a5b4fc', '#818cf8', '#6366f1', '#4f46e5', '#4338ca', '#3730a3', '#312e81', '#1e1b4b'],
  violet: ['#f5f3ff', '#ede9fe', '#ddd6fe', '#c4b5fd', '#a78bfa', '#8b5cf6', '#7c3aed', '#6d28d9', '#5b21b6', '#4c1d95', '#2e1065'],
  purple: ['#faf5ff', '#f3e8ff', '#e9d5ff', '#d8b4fe', '#c084fc', '#a855f7', '#9333ea', '#7e22ce', '#6b21a8', '#581c87', '#3b0764'],
  fuchsia: ['#fdf4ff', '#fae8ff', '#f5d0fe', '#f0abfc', '#e879f9', '#d946ef', '#c026d3', '#a21caf', '#86198f', '#701a75', '#4a044e'],
  pink: ['#fdf2f8', '#fce7f3', '#fbcfe8', '#f9a8d4', '#f472b6', '#ec4899', '#db2777', '#be185d', '#9d174d', '#831843', '#500724'],
  rose: ['#fff1f2', '#ffe4e6', '#fecdd3', '#fda4af', '#fb7185', '#f43f5e', '#e11d48', '#be123c', '#9f1239', '#881337', '#4c0519'],
}

/** 间距标度（rem）—— padding / margin / gap / inset / 宽高 共用 */
const SPACING: Record<string, string> = {
  '0': '0px',
  'px': '1px',
  '0.5': '0.125rem',
  '1': '0.25rem',
  '1.5': '0.375rem',
  '2': '0.5rem',
  '2.5': '0.625rem',
  '3': '0.75rem',
  '3.5': '0.875rem',
  '4': '1rem',
  '5': '1.25rem',
  '6': '1.5rem',
  '7': '1.75rem',
  '8': '2rem',
  '9': '2.25rem',
  '10': '2.5rem',
  '11': '2.75rem',
  '12': '3rem',
  '14': '3.5rem',
  '16': '4rem',
  '20': '5rem',
  '24': '6rem',
  '28': '7rem',
  '32': '8rem',
  '36': '9rem',
  '40': '10rem',
  '44': '11rem',
  '48': '12rem',
  '52': '13rem',
  '56': '14rem',
  '60': '15rem',
  '64': '16rem',
  '72': '18rem',
  '80': '20rem',
  '96': '24rem',
}

/** 宽度标度（= 间距 + 百分比与关键字） */
const WIDTH_SCALE: Record<string, string> = {
  ...SPACING,
  'auto': 'auto',
  'full': '100%',
  'screen': '100vw',
  'svw': '100svw',
  'dvw': '100dvw',
  'min': 'min-content',
  'max': 'max-content',
  'fit': 'fit-content',
  '1/2': '50%',
  '1/3': '33.333333%',
  '2/3': '66.666667%',
  '1/4': '25%',
  '3/4': '75%',
  '1/5': '20%',
  '2/5': '40%',
  '3/5': '60%',
  '4/5': '80%',
}

/** 高度标度（= 间距 + 百分比与关键字，`screen` 是 100vh） */
const HEIGHT_SCALE: Record<string, string> = {
  ...SPACING,
  'auto': 'auto',
  'full': '100%',
  'screen': '100vh',
  'svh': '100svh',
  'dvh': '100dvh',
  'min': 'min-content',
  'max': 'max-content',
  'fit': 'fit-content',
  '1/2': '50%',
  '1/3': '33.333333%',
  '2/3': '66.666667%',
  '1/4': '25%',
  '3/4': '75%',
  '1/5': '20%',
  '2/5': '40%',
  '3/5': '60%',
  '4/5': '80%',
}

/** 字号标度：类名 → [font-size, line-height] */
const FONT_SIZE: Record<string, readonly [string, string]> = {
  'xs': ['0.75rem', '1rem'],
  'sm': ['0.875rem', '1.25rem'],
  'base': ['1rem', '1.5rem'],
  'lg': ['1.125rem', '1.75rem'],
  'xl': ['1.25rem', '1.75rem'],
  '2xl': ['1.5rem', '2rem'],
  '3xl': ['1.875rem', '2.25rem'],
  '4xl': ['2.25rem', '2.5rem'],
  '5xl': ['3rem', '1'],
  '6xl': ['3.75rem', '1'],
  '7xl': ['4.5rem', '1'],
  '8xl': ['6rem', '1'],
  '9xl': ['8rem', '1'],
}

/** 字重标度 */
const FONT_WEIGHT: Record<string, string> = {
  thin: '100',
  extralight: '200',
  light: '300',
  normal: '400',
  medium: '500',
  semibold: '600',
  bold: '700',
  extrabold: '800',
  black: '900',
}

/** 行高标度 */
const LEADING: Record<string, string> = {
  '3': '.75rem',
  '4': '1rem',
  '5': '1.25rem',
  '6': '1.5rem',
  '7': '1.75rem',
  '8': '2rem',
  '9': '2.25rem',
  '10': '2.5rem',
  'none': '1',
  'tight': '1.25',
  'snug': '1.375',
  'normal': '1.5',
  'relaxed': '1.625',
  'loose': '2',
}

/** 字距标度 */
const TRACKING: Record<string, string> = {
  tighter: '-0.05em',
  tight: '-0.025em',
  normal: '0em',
  wide: '0.025em',
  wider: '0.05em',
  widest: '0.1em',
}

/** 圆角标度（`''` 表示无后缀的 `rounded`） */
const RADIUS: Record<string, string> = {
  '': '0.25rem',
  'none': '0px',
  'sm': '0.125rem',
  'md': '0.375rem',
  'lg': '0.5rem',
  'xl': '0.75rem',
  '2xl': '1rem',
  '3xl': '1.5rem',
  'full': '9999px',
}

/** 阴影标度（`''` 表示无后缀的 `shadow`） */
const SHADOW: Record<string, string> = {
  '': '0 1px 3px 0 rgb(0 0 0 / 0.1), 0 1px 2px -1px rgb(0 0 0 / 0.1)',
  'sm': '0 1px 2px 0 rgb(0 0 0 / 0.05)',
  'md': '0 4px 6px -1px rgb(0 0 0 / 0.1), 0 2px 4px -2px rgb(0 0 0 / 0.1)',
  'lg': '0 10px 15px -3px rgb(0 0 0 / 0.1), 0 4px 6px -4px rgb(0 0 0 / 0.1)',
  'xl': '0 20px 25px -5px rgb(0 0 0 / 0.1), 0 8px 10px -6px rgb(0 0 0 / 0.1)',
  '2xl': '0 25px 50px -12px rgb(0 0 0 / 0.25)',
  'inner': 'inset 0 2px 4px 0 rgb(0 0 0 / 0.05)',
  'none': '0 0 #0000',
}

/** 不透明度标度（0–100，步长 5 的常用档） */
const OPACITY = ['0', '5', '10', '15', '20', '25', '30', '35', '40', '45', '50', '55', '60', '65', '70', '75', '80', '85', '90', '95', '100']

/** z-index 标度 */
const Z_INDEX = ['0', '10', '20', '30', '40', '50', 'auto']

/** 边框宽度标度（无后缀的 `border` 是 1px） */
const BORDER_WIDTH: Record<string, string> = { '': '1px', '0': '0px', '2': '2px', '4': '4px', '8': '8px' }

/** 断点（`md:` 之类变体）→ min-width */
const BREAKPOINTS: Record<string, string> = {
  sm: '640px',
  md: '768px',
  lg: '1024px',
  xl: '1280px',
  '2xl': '1536px',
}

/** 伪类变体 → 包裹选择器（`&` 代指当前元素） */
const PSEUDO_VARIANTS: Record<string, string> = {
  hover: '&:hover',
  focus: '&:focus',
  'focus-visible': '&:focus-visible',
  'focus-within': '&:focus-within',
  active: '&:active',
  visited: '&:visited',
  disabled: '&:disabled',
  checked: '&:checked',
  'first': '&:first-child',
  'last': '&:last-child',
  'odd': '&:nth-child(odd)',
  'even': '&:nth-child(even)',
  'group-hover': '.group:hover &',
  'group-focus': '.group:focus &',
  'peer-checked': '.peer:checked ~ &',
}

/** 单值工具类：类名 → 声明列表（不含变体的裸工具名） */
const KEYWORDS: Record<string, ReadonlyArray<readonly [string, string]>> = {
  // display
  block: [['display', 'block']],
  'inline-block': [['display', 'inline-block']],
  inline: [['display', 'inline']],
  flex: [['display', 'flex']],
  'inline-flex': [['display', 'inline-flex']],
  table: [['display', 'table']],
  grid: [['display', 'grid']],
  'inline-grid': [['display', 'inline-grid']],
  contents: [['display', 'contents']],
  'flow-root': [['display', 'flow-root']],
  hidden: [['display', 'none']],
  // position
  static: [['position', 'static']],
  fixed: [['position', 'fixed']],
  absolute: [['position', 'absolute']],
  relative: [['position', 'relative']],
  sticky: [['position', 'sticky']],
  // visibility / pointer
  visible: [['visibility', 'visible']],
  invisible: [['visibility', 'hidden']],
  collapse: [['visibility', 'collapse']],
  'pointer-events-none': [['pointer-events', 'none']],
  'pointer-events-auto': [['pointer-events', 'auto']],
  // overflow
  'overflow-auto': [['overflow', 'auto']],
  'overflow-hidden': [['overflow', 'hidden']],
  'overflow-clip': [['overflow', 'clip']],
  'overflow-visible': [['overflow', 'visible']],
  'overflow-scroll': [['overflow', 'scroll']],
  'overflow-x-auto': [['overflow-x', 'auto']],
  'overflow-x-hidden': [['overflow-x', 'hidden']],
  'overflow-x-scroll': [['overflow-x', 'scroll']],
  'overflow-y-auto': [['overflow-y', 'auto']],
  'overflow-y-hidden': [['overflow-y', 'hidden']],
  'overflow-y-scroll': [['overflow-y', 'scroll']],
  // flex / grid
  'flex-row': [['flex-direction', 'row']],
  'flex-row-reverse': [['flex-direction', 'row-reverse']],
  'flex-col': [['flex-direction', 'column']],
  'flex-col-reverse': [['flex-direction', 'column-reverse']],
  'flex-wrap': [['flex-wrap', 'wrap']],
  'flex-wrap-reverse': [['flex-wrap', 'wrap-reverse']],
  'flex-nowrap': [['flex-wrap', 'nowrap']],
  'flex-1': [['flex', '1 1 0%']],
  'flex-auto': [['flex', '1 1 auto']],
  'flex-initial': [['flex', '0 1 auto']],
  'flex-none': [['flex', 'none']],
  grow: [['flex-grow', '1']],
  'grow-0': [['flex-grow', '0']],
  shrink: [['flex-shrink', '1']],
  'shrink-0': [['flex-shrink', '0']],
  'items-start': [['align-items', 'flex-start']],
  'items-end': [['align-items', 'flex-end']],
  'items-center': [['align-items', 'center']],
  'items-baseline': [['align-items', 'baseline']],
  'items-stretch': [['align-items', 'stretch']],
  'justify-start': [['justify-content', 'flex-start']],
  'justify-end': [['justify-content', 'flex-end']],
  'justify-center': [['justify-content', 'center']],
  'justify-between': [['justify-content', 'space-between']],
  'justify-around': [['justify-content', 'space-around']],
  'justify-evenly': [['justify-content', 'space-evenly']],
  'content-start': [['align-content', 'flex-start']],
  'content-end': [['align-content', 'flex-end']],
  'content-center': [['align-content', 'center']],
  'content-between': [['align-content', 'space-between']],
  'content-around': [['align-content', 'space-around']],
  'content-stretch': [['align-content', 'stretch']],
  'self-auto': [['align-self', 'auto']],
  'self-start': [['align-self', 'flex-start']],
  'self-end': [['align-self', 'flex-end']],
  'self-center': [['align-self', 'center']],
  'self-stretch': [['align-self', 'stretch']],
  // 排版
  'text-left': [['text-align', 'left']],
  'text-center': [['text-align', 'center']],
  'text-right': [['text-align', 'right']],
  'text-justify': [['text-align', 'justify']],
  'text-start': [['text-align', 'start']],
  'text-end': [['text-align', 'end']],
  uppercase: [['text-transform', 'uppercase']],
  lowercase: [['text-transform', 'lowercase']],
  capitalize: [['text-transform', 'capitalize']],
  'normal-case': [['text-transform', 'none']],
  underline: [['text-decoration-line', 'underline']],
  overline: [['text-decoration-line', 'overline']],
  'line-through': [['text-decoration-line', 'line-through']],
  'no-underline': [['text-decoration-line', 'none']],
  italic: [['font-style', 'italic']],
  'not-italic': [['font-style', 'normal']],
  'whitespace-normal': [['white-space', 'normal']],
  'whitespace-nowrap': [['white-space', 'nowrap']],
  'whitespace-pre': [['white-space', 'pre']],
  'whitespace-pre-line': [['white-space', 'pre-line']],
  'whitespace-pre-wrap': [['white-space', 'pre-wrap']],
  'whitespace-break-spaces': [['white-space', 'break-spaces']],
  'break-normal': [['overflow-wrap', 'normal'], ['word-break', 'normal']],
  'break-words': [['overflow-wrap', 'break-word']],
  'break-all': [['word-break', 'break-all']],
  'break-keep': [['word-break', 'keep-all']],
  truncate: [['overflow', 'hidden'], ['text-overflow', 'ellipsis'], ['white-space', 'nowrap']],
  // 背景 / 边框样式
  'bg-none': [['background-image', 'none']],
  'bg-cover': [['background-size', 'cover']],
  'bg-contain': [['background-size', 'contain']],
  'bg-auto': [['background-size', 'auto']],
  'bg-center': [['background-position', 'center']],
  'bg-top': [['background-position', 'top']],
  'bg-bottom': [['background-position', 'bottom']],
  'bg-left': [['background-position', 'left']],
  'bg-right': [['background-position', 'right']],
  'bg-fixed': [['background-attachment', 'fixed']],
  'bg-local': [['background-attachment', 'local']],
  'bg-scroll': [['background-attachment', 'scroll']],
  'bg-repeat': [['background-repeat', 'repeat']],
  'bg-no-repeat': [['background-repeat', 'no-repeat']],
  'bg-repeat-x': [['background-repeat', 'repeat-x']],
  'bg-repeat-y': [['background-repeat', 'repeat-y']],
  'border-solid': [['border-style', 'solid']],
  'border-dashed': [['border-style', 'dashed']],
  'border-dotted': [['border-style', 'dotted']],
  'border-double': [['border-style', 'double']],
  'border-none': [['border-style', 'none']],
  border: [['border-width', '1px']],
  'border-t': [['border-top-width', '1px']],
  'border-r': [['border-right-width', '1px']],
  'border-b': [['border-bottom-width', '1px']],
  'border-l': [['border-left-width', '1px']],
  rounded: [['border-radius', RADIUS['']]],
  // 效果 / 交互
  'shadow': [['box-shadow', SHADOW['']]],
  'shadow-none': [['box-shadow', SHADOW['none']]],
  'box-border': [['box-sizing', 'border-box']],
  'box-content': [['box-sizing', 'content-box']],
  'cursor-auto': [['cursor', 'auto']],
  'cursor-default': [['cursor', 'default']],
  'cursor-pointer': [['cursor', 'pointer']],
  'cursor-wait': [['cursor', 'wait']],
  'cursor-text': [['cursor', 'text']],
  'cursor-move': [['cursor', 'move']],
  'cursor-help': [['cursor', 'help']],
  'cursor-not-allowed': [['cursor', 'not-allowed']],
  'cursor-none': [['cursor', 'none']],
  'cursor-grab': [['cursor', 'grab']],
  'cursor-grabbing': [['cursor', 'grabbing']],
  'select-none': [['user-select', 'none']],
  'select-text': [['user-select', 'text']],
  'select-all': [['user-select', 'all']],
  'select-auto': [['user-select', 'auto']],
  'resize-none': [['resize', 'none']],
  'resize-y': [['resize', 'vertical']],
  'resize-x': [['resize', 'horizontal']],
  'resize': [['resize', 'both']],
  'appearance-none': [['appearance', 'none']],
  'object-contain': [['object-fit', 'contain']],
  'object-cover': [['object-fit', 'cover']],
  'object-fill': [['object-fit', 'fill']],
  'object-none': [['object-fit', 'none']],
  'object-scale-down': [['object-fit', 'scale-down']],
  'object-center': [['object-position', 'center']],
  'object-top': [['object-position', 'top']],
  'object-bottom': [['object-position', 'bottom']],
  'object-left': [['object-position', 'left']],
  'object-right': [['object-position', 'right']],
  transition: [
    ['transition-property', 'color, background-color, border-color, text-decoration-color, fill, stroke, opacity, box-shadow, transform, filter, backdrop-filter'],
    ['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)'],
    ['transition-duration', '150ms'],
  ],
  'transition-none': [['transition-property', 'none']],
  'transition-all': [['transition-property', 'all'], ['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)'], ['transition-duration', '150ms']],
  'transition-colors': [
    ['transition-property', 'color, background-color, border-color, text-decoration-color, fill, stroke'],
    ['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)'],
    ['transition-duration', '150ms'],
  ],
  'transition-opacity': [['transition-property', 'opacity'], ['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)'], ['transition-duration', '150ms']],
  'transition-shadow': [['transition-property', 'box-shadow'], ['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)'], ['transition-duration', '150ms']],
  'transition-transform': [['transition-property', 'transform'], ['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)'], ['transition-duration', '150ms']],
  'ease-linear': [['transition-timing-function', 'linear']],
  'ease-in': [['transition-timing-function', 'cubic-bezier(0.4, 0, 1, 1)']],
  'ease-out': [['transition-timing-function', 'cubic-bezier(0, 0, 0.2, 1)']],
  'ease-in-out': [['transition-timing-function', 'cubic-bezier(0.4, 0, 0.2, 1)']],
  // 其它
  'aspect-auto': [['aspect-ratio', 'auto']],
  'aspect-square': [['aspect-ratio', '1 / 1']],
  'aspect-video': [['aspect-ratio', '16 / 9']],
  'float-right': [['float', 'right']],
  'float-left': [['float', 'left']],
  'float-none': [['float', 'none']],
  'clear-left': [['clear', 'left']],
  'clear-right': [['clear', 'right']],
  'clear-both': [['clear', 'both']],
  'clear-none': [['clear', 'none']],
  'isolate': [['isolation', 'isolate']],
  'isolation-auto': [['isolation', 'auto']],
  'list-none': [['list-style-type', 'none']],
  'list-disc': [['list-style-type', 'disc']],
  'list-decimal': [['list-style-type', 'decimal']],
  'list-inside': [['list-style-position', 'inside']],
  'list-outside': [['list-style-position', 'outside']],
  'align-baseline': [['vertical-align', 'baseline']],
  'align-top': [['vertical-align', 'top']],
  'align-middle': [['vertical-align', 'middle']],
  'align-bottom': [['vertical-align', 'bottom']],
  'sr-only': [
    ['position', 'absolute'],
    ['width', '1px'],
    ['height', '1px'],
    ['padding', '0'],
    ['margin', '-1px'],
    ['overflow', 'hidden'],
    ['clip', 'rect(0, 0, 0, 0)'],
    ['white-space', 'nowrap'],
    ['border-width', '0'],
  ],
}

/** 盒模型方向的属性展开：`px` → 左右两条 */
const BOX_PROPS: Record<string, readonly string[]> = {
  p: ['padding'],
  px: ['padding-left', 'padding-right'],
  py: ['padding-top', 'padding-bottom'],
  pt: ['padding-top'],
  pr: ['padding-right'],
  pb: ['padding-bottom'],
  pl: ['padding-left'],
  m: ['margin'],
  mx: ['margin-left', 'margin-right'],
  my: ['margin-top', 'margin-bottom'],
  mt: ['margin-top'],
  mr: ['margin-right'],
  mb: ['margin-bottom'],
  ml: ['margin-left'],
  gap: ['gap'],
  'gap-x': ['column-gap'],
  'gap-y': ['row-gap'],
  space: ['margin'],
  'space-x': ['margin-left'],
  'space-y': ['margin-top'],
  inset: ['inset'],
  'inset-x': ['left', 'right'],
  'inset-y': ['top', 'bottom'],
  top: ['top'],
  right: ['right'],
  bottom: ['bottom'],
  left: ['left'],
  w: ['width'],
  h: ['height'],
  'min-w': ['min-width'],
  'min-h': ['min-height'],
  'max-w': ['max-width'],
  'max-h': ['max-height'],
  basis: ['flex-basis'],
  'size': ['width', 'height'],
  'z': ['z-index'],
  'opacity': ['opacity'],
  'leading': ['line-height'],
  'tracking': ['letter-spacing'],
  'duration': ['transition-duration'],
  'delay': ['transition-delay'],
  'font': ['font-weight'],
  'border': ['border-width'],
  'border-t': ['border-top-width'],
  'border-r': ['border-right-width'],
  'border-b': ['border-bottom-width'],
  'border-l': ['border-left-width'],
}

/** 反向索引里参与注册的盒模型方向：只用精确方向，避免简写抢注 */
const REVERSE_BOX_DIRS = [
  'p',
  'pt',
  'pr',
  'pb',
  'pl',
  'm',
  'mt',
  'mr',
  'mb',
  'ml',
  'gap',
  'gap-x',
  'gap-y',
  'inset',
  'top',
  'right',
  'bottom',
  'left',
] as const

/** 值型工具类规则：按顺序尝试，`scale` 查不到值就交给下一条 */
interface ValueRule {
  /** 匹配裸工具名的正则（第 1 组是类名里的值部分） */
  re: RegExp
  /** 要写入的 CSS 属性（多条 = 同一值写给多个属性） */
  props: readonly string[]
  /** 取值来源 */
  scale: 'spacing' | 'width' | 'height' | 'fontSize' | 'fontWeight' | 'leading' | 'tracking' | 'radius' | 'shadow' | 'color' | 'opacity' | 'z' | 'borderWidth' | 'duration' | 'gridCols'
  /** 允许负值前缀（`-mt-2`） */
  negative?: boolean
}

/** 值型规则表（顺序即优先级） */
const VALUE_RULES: readonly ValueRule[] = [
  // 盒模型
  { re: /^(p|px|py|pt|pr|pb|pl)-(.*)$/, props: BOX_PROPS['p'], scale: 'spacing' },
  { re: /^(m|mx|my|mt|mr|mb|ml)-(.*)$/, props: BOX_PROPS['m'], scale: 'spacing', negative: true },
  { re: /^(gap|gap-x|gap-y)-(.*)$/, props: BOX_PROPS['gap'], scale: 'spacing' },
  { re: /^(inset|inset-x|inset-y|top|right|bottom|left)-(.*)$/, props: BOX_PROPS['inset'], scale: 'spacing', negative: true },
  // 尺寸
  { re: /^w-(.*)$/, props: ['width'], scale: 'width' },
  { re: /^h-(.*)$/, props: ['height'], scale: 'height' },
  { re: /^min-w-(.*)$/, props: ['min-width'], scale: 'width' },
  { re: /^min-h-(.*)$/, props: ['min-height'], scale: 'height' },
  { re: /^max-w-(.*)$/, props: ['max-width'], scale: 'width' },
  { re: /^max-h-(.*)$/, props: ['max-height'], scale: 'height' },
  { re: /^basis-(.*)$/, props: ['flex-basis'], scale: 'width' },
  { re: /^size-(.*)$/, props: ['width', 'height'], scale: 'width' },
  // 排版：字号优先于文字颜色，配色优先于对齐关键字（关键字已在 KEYWORDS 里）
  { re: /^text-(.*)$/, props: ['font-size', 'line-height'], scale: 'fontSize' },
  { re: /^font-(.*)$/, props: ['font-weight'], scale: 'fontWeight' },
  { re: /^leading-(.*)$/, props: ['line-height'], scale: 'leading' },
  { re: /^tracking-(.*)$/, props: ['letter-spacing'], scale: 'tracking' },
  // 颜色
  { re: /^text-(.*)$/, props: ['color'], scale: 'color' },
  { re: /^bg-(.*)$/, props: ['background-color'], scale: 'color' },
  { re: /^border-(.*)$/, props: ['border-color'], scale: 'color' },
  { re: /^border-([trbl])-(.*)$/, props: ['border-color'], scale: 'color' },
  // 边框宽度（无颜色命中时才走这里）
  { re: /^border-(.*)$/, props: ['border-width'], scale: 'borderWidth' },
  { re: /^border-([trbl])-(.*)$/, props: ['border-width'], scale: 'borderWidth' },
  // 圆角
  { re: /^rounded-(.*)$/, props: ['border-radius'], scale: 'radius' },
  { re: /^rounded-([trbl])-(.*)$/, props: ['border-radius'], scale: 'radius' },
  { re: /^rounded-([trbl]{2})-(.*)$/, props: ['border-radius'], scale: 'radius' },
  // 效果
  { re: /^shadow-(.*)$/, props: ['box-shadow'], scale: 'shadow' },
  { re: /^opacity-(.*)$/, props: ['opacity'], scale: 'opacity' },
  { re: /^z-(.*)$/, props: ['z-index'], scale: 'z' },
  { re: /^duration-(.*)$/, props: ['transition-duration'], scale: 'duration' },
  // 网格
  { re: /^grid-cols-(.*)$/, props: ['grid-template-columns'], scale: 'gridCols' },
  { re: /^grid-rows-(.*)$/, props: ['grid-template-rows'], scale: 'gridCols' },
]

/** 反向「声明 → 类名」索引（模块级懒构建，只建一次） */
let reverseIndex: Map<string, string> | null = null

/** 一条无法转换的声明（用于给用户看原文） */
export interface UnmatchedDeclaration {
  /** CSS 属性 */
  prop: string
  /** CSS 值 */
  value: string
}

/** 正向转换结果 */
export interface TailwindToCssResult {
  /** 生成的 SCSS 兼容声明块（不含选择器） */
  css: string
  /** 无法识别的类名（去重、保序） */
  unknown: string[]
  /** 结构化声明，供调用方统计 */
  declarations: Array<{ prop: string; value: string; variants: string[] }>
}

/** 反向转换结果：按类别分组的类名 + 无法转换的声明 */
export interface CssToTailwindResult {
  /** 分组后的类名（组名是稳定的英文标识，文案由页面翻译） */
  groups: Array<{ group: string; classes: string[] }>
  /** 无法转换的声明（原样） */
  unmatched: UnmatchedDeclaration[]
}

/** 归一化色值：小写并把三位 HEX 展开成六位 */
function normalizeHex(value: string): string {
  const lower = value.trim().toLowerCase()
  const short = /^#([0-9a-f])([0-9a-f])([0-9a-f])$/.exec(lower)
  return short ? `#${short[1]}${short[1]}${short[2]}${short[2]}${short[3]}${short[3]}` : lower
}

/** 归一化任意 CSS 值：折叠空白、去尾分号、`0px` 统一成 `0` */
function normalizeValue(value: string): string {
  const collapsed = value.trim().replace(/\s+/g, ' ').replace(/\s*!important$/i, '')
  return collapsed.replace(/\b0(?:px|rem|em|%)\b/g, '0')
}

/** 从 `[12px]` 形式里取出值；非任意值返回 null */
function parseArbitrary(token: string): string | null {
  const m = /^\[(.+)\]$/.exec(token)
  if (!m) return null
  // Tailwind 任意值用下划线代替空格
  return m[1].replace(/_/g, ' ')
}

/** 判断任意值内容是不是颜色（HEX / rgb / hsl / 颜色关键字） */
function isColorLiteral(value: string): boolean {
  return /^#|^rgba?\(|^hsla?\(|^oklch\(|^color\(|^(?:transparent|currentColor|black|white)$/i.test(value)
}

/** 查颜色类名：`red-500` / `white` / `[#123456]` → 色值 */
function colorValue(token: string): string | null {
  if (token === 'transparent' || token === 'current') return token === 'current' ? 'currentColor' : 'transparent'
  if (token === 'black') return '#000000'
  if (token === 'white') return '#ffffff'
  const arbitrary = parseArbitrary(token)
  if (arbitrary) return isColorLiteral(arbitrary) ? arbitrary : null
  const m = /^([a-z]+)-(\d{2,3})$/.exec(token)
  if (!m) return null
  const shades = PALETTE[m[1]]
  const idx = SHADES.indexOf(m[2] as (typeof SHADES)[number])
  if (!shades || idx < 0) return null
  return shades[idx]
}

/** 按标度把类名值翻译成 CSS 值；查不到返回 null（交给下一条规则） */
function scaleValue(scale: ValueRule['scale'], token: string): string | null {
  const arbitrary = parseArbitrary(token)
  if (arbitrary) {
    // 🔴 颜色标度的任意值必须真的是颜色：`bg-[url(...)]` 是背景图，不是背景色；
    //    不校验就会生成一条非法的 `background-color: url(...)`。
    if (scale === 'color') return isColorLiteral(arbitrary) ? arbitrary : null
    return arbitrary
  }
  switch (scale) {
    case 'spacing':
      return SPACING[token] ?? null
    case 'width':
      return WIDTH_SCALE[token] ?? null
    case 'height':
      return HEIGHT_SCALE[token] ?? null
    case 'fontSize':
      return FONT_SIZE[token]?.[0] ?? null
    case 'fontWeight':
      return FONT_WEIGHT[token] ?? null
    case 'leading':
      return LEADING[token] ?? null
    case 'tracking':
      return TRACKING[token] ?? null
    case 'radius':
      return RADIUS[token] ?? null
    case 'shadow':
      return SHADOW[token] ?? null
    case 'color':
      return colorValue(token)
    case 'opacity':
      return OPACITY.includes(token) ? `${Number(token) / 100}` : null
    case 'z':
      return Z_INDEX.includes(token) ? token : null
    case 'borderWidth':
      return BORDER_WIDTH[token] ?? null
    case 'duration':
      return /^\d+$/.test(token) ? `${token}ms` : null
    case 'gridCols':
      return /^\d+$/.test(token) ? `repeat(${token}, minmax(0, 1fr))` : null
    default:
      return null
  }
}

/** 按变体链把声明块包进伪类 / 媒体查询，返回可读的 SCSS 片段 */
function wrapVariants(variants: string[], body: string): string {
  let text = body
  for (const variant of [...variants].reverse()) {
    const breakpoint = BREAKPOINTS[variant]
    if (breakpoint) {
      text = `@media (min-width: ${breakpoint}) {\n${indentBlock(text)}\n}`
      continue
    }
    const selector = PSEUDO_VARIANTS[variant]
    if (selector) {
      text = `${selector} {\n${indentBlock(text)}\n}`
    }
  }
  return text
}

/** 每行缩进两格（包变体时用） */
function indentBlock(text: string): string {
  return text
    .split('\n')
    .map((line) => (line ? `  ${line}` : line))
    .join('\n')
}

/** 解析单个裸工具名 → 声明列表；无法识别返回 null */
function resolveUtility(base: string): Array<[string, string]> | null {
  const keyword = KEYWORDS[base]
  if (keyword) return keyword.map(([prop, value]) => [prop, value] as [string, string])

  // 负值前缀：`-mt-2` → `mt-2` 且值取负
  const negative = base.startsWith('-')
  const stripped = negative ? base.slice(1) : base

  for (const rule of VALUE_RULES) {
    const m = rule.re.exec(stripped)
    if (!m) continue
    // 正则第 1 组是方向（如 border-t-2 的 `t`），最后一组才是值
    const groups = m.slice(1)
    const token = groups[groups.length - 1] ?? ''
    if (negative && !rule.negative) continue
    const value = scaleValue(rule.scale, token)
    if (value === null) continue

    // 方向前缀（px / border-t / rounded-tl）需要按方向展开属性
    const propToken = groups.length > 1 ? groups.slice(0, -1).join('-') : ''
    const props = propToken ? directionProps(rule.scale, propToken, rule.props) : rule.props
    if (!props) continue

    const finalValue = negative ? negate(value) : value
    const declarations: Array<[string, string]> = props.map((prop) => [prop, finalValue] as [string, string])
    // 字号类同时给行高
    if (rule.scale === 'fontSize' && !negative && !propToken) {
      const lineHeight = FONT_SIZE[token]?.[1]
      if (lineHeight) declarations.push(['line-height', lineHeight])
    }
    return declarations
  }
  return null
}

/** 按方向前缀（`px` / `t` / `tl`）展开目标属性；未知方向返回 null */
function directionProps(scale: ValueRule['scale'], dir: string, fallback: readonly string[]): readonly string[] | null {
  if (scale === 'spacing') return BOX_PROPS[dir] ?? null
  if (scale === 'radius') {
    const corners: Record<string, readonly string[]> = {
      t: ['border-top-left-radius', 'border-top-right-radius'],
      r: ['border-top-right-radius', 'border-bottom-right-radius'],
      b: ['border-bottom-right-radius', 'border-bottom-left-radius'],
      l: ['border-top-left-radius', 'border-bottom-left-radius'],
      tl: ['border-top-left-radius'],
      tr: ['border-top-right-radius'],
      br: ['border-bottom-right-radius'],
      bl: ['border-bottom-left-radius'],
    }
    return corners[dir] ?? null
  }
  if (scale === 'borderWidth') {
    const sides: Record<string, readonly string[]> = {
      t: ['border-top-width'],
      r: ['border-right-width'],
      b: ['border-bottom-width'],
      l: ['border-left-width'],
    }
    return sides[dir] ?? null
  }
  if (scale === 'color') {
    const sides: Record<string, readonly string[]> = {
      t: ['border-top-color'],
      r: ['border-right-color'],
      b: ['border-bottom-color'],
      l: ['border-left-color'],
    }
    return sides[dir] ?? null
  }
  return fallback
}

/** 取负：`1rem` → `-1rem`，`0` 保持 `0` */
function negate(value: string): string {
  return value === '0' || value === '0px' ? value : `-${value}`
}

/** 拆分变体前缀：`md:hover:p-4` → { variants: ['md','hover'], base: 'p-4' } */
function splitVariants(token: string): { variants: string[]; base: string } {
  const variants: string[] = []
  let rest = token
  let depth = 0
  let cut = -1
  // 从前往后找顶层冒号（跳过任意值方括号里的冒号，如 bg-[url(https://…)]）
  for (let i = 0; i < rest.length; i++) {
    const ch = rest[i]
    if (ch === '[') depth++
    else if (ch === ']') depth--
    else if (ch === ':' && depth === 0) {
      cut = i
      break
    }
  }
  while (cut > 0) {
    variants.push(rest.slice(0, cut))
    rest = rest.slice(cut + 1)
    depth = 0
    cut = -1
    for (let i = 0; i < rest.length; i++) {
      const ch = rest[i]
      if (ch === '[') depth++
      else if (ch === ']') depth--
      else if (ch === ':' && depth === 0) {
        cut = i
        break
      }
    }
  }
  return { variants, base: rest }
}

/** 类名串 → CSS 声明块（正向转换主入口） */
export function tailwindToCss(input: string): TailwindToCssResult {
  const tokens = input
    .replace(/["'`]/g, ' ')
    .split(/\s+/)
    .filter(Boolean)

  const declarations: TailwindToCssResult['declarations'] = []
  const unknown: string[] = []
  const baseLines: string[] = []
  /** 变体分组（保持首次出现顺序） */
  const variantBlocks = new Map<string, string[]>()

  for (const token of tokens) {
    const { variants, base } = splitVariants(token)
    // `[&>*]:p-2` 这类任意变体不在支持范围，直接归入未识别
    const declarated = variants.every((v) => BREAKPOINTS[v] || PSEUDO_VARIANTS[v]) ? resolveUtility(base) : null
    if (!declarated) {
      if (!unknown.includes(token)) unknown.push(token)
      continue
    }
    for (const [prop, value] of declarated) {
      declarations.push({ prop, value, variants })
      const line = `${prop}: ${value};`
      if (variants.length === 0) {
        baseLines.push(line)
        continue
      }
      const key = variants.join(':')
      const bucket = variantBlocks.get(key) ?? []
      bucket.push(line)
      variantBlocks.set(key, bucket)
    }
  }

  const parts: string[] = []
  if (baseLines.length) parts.push(baseLines.join('\n'))
  for (const [key, lines] of variantBlocks) {
    const body = lines.join('\n')
    parts.push(wrapVariants(key.split(':'), body))
  }

  return { css: parts.join('\n\n'), unknown, declarations }
}

/** 声明 → 类名索引（懒构建：标度 × 前缀全量展开） */
function buildReverseIndex(): Map<string, string> {
  const map = new Map<string, string>()
  /** 写入一条索引（先到先得：短类名优先，如 `p-4` 在 `px-4` 之前注册） */
  const put = (prop: string, value: string, className: string): void => {
    const key = `${prop}:${normalizeValue(value)}`
    if (!map.has(key)) map.set(key, className)
  }

  // 盒模型：**只注册精确方向**（pl / pr / pt / pb / ml …），不注册 px / mx 这类
  // 简写 —— 否则 `padding-left: 1rem` 会被抢注成 `px-4`，凭空改了右内边距。
  for (const [token, value] of Object.entries(SPACING)) {
    for (const dir of REVERSE_BOX_DIRS) {
      for (const prop of BOX_PROPS[dir]) put(prop, value, `${dir}-${token}`)
    }
  }
  for (const [token, value] of Object.entries(WIDTH_SCALE)) {
    put('width', value, `w-${token}`)
    put('min-width', value, `min-w-${token}`)
    put('max-width', value, `max-w-${token}`)
    put('flex-basis', value, `basis-${token}`)
  }
  for (const [token, value] of Object.entries(HEIGHT_SCALE)) {
    put('height', value, `h-${token}`)
    put('min-height', value, `min-h-${token}`)
    put('max-height', value, `max-h-${token}`)
  }
  for (const [token, [size]] of Object.entries(FONT_SIZE)) {
    // 只把 font-size 映射回 `text-*`；line-height 交给 `leading-*`，
    // 否则「只有 line-height」的声明会被错误地翻成同时改字号的 `text-base`
    put('font-size', size, `text-${token}`)
  }
  for (const [token, value] of Object.entries(FONT_WEIGHT)) put('font-weight', value, `font-${token}`)
  for (const [token, value] of Object.entries(LEADING)) put('line-height', value, `leading-${token}`)
  for (const [token, value] of Object.entries(TRACKING)) put('letter-spacing', value, `tracking-${token}`)
  for (const [token, value] of Object.entries(RADIUS)) {
    put('border-radius', value, `rounded${token ? `-${token}` : ''}`)
  }
  for (const [token, value] of Object.entries(SHADOW)) {
    put('box-shadow', value, `shadow${token ? `-${token}` : ''}`)
  }
  for (const [token, value] of Object.entries(BORDER_WIDTH)) {
    put('border-width', value, `border${token ? `-${token}` : ''}`)
  }
  for (const [series, shades] of Object.entries(PALETTE)) {
    shades.forEach((hex, idx) => {
      const shade = SHADES[idx]
      put('background-color', hex, `bg-${series}-${shade}`)
      put('color', hex, `text-${series}-${shade}`)
      put('border-color', hex, `border-${series}-${shade}`)
    })
  }
  put('background-color', '#000000', 'bg-black')
  put('background-color', '#ffffff', 'bg-white')
  put('color', '#000000', 'text-black')
  put('color', '#ffffff', 'text-white')
  put('border-color', '#000000', 'border-black')
  put('border-color', '#ffffff', 'border-white')
  // 关键字类（display / position / flex 等）
  for (const [name, list] of Object.entries(KEYWORDS)) {
    // 只收单声明类名，多声明类（truncate / sr-only）反向会由组合判定处理
    if (list.length !== 1) continue
    put(list[0][0], list[0][1], name)
  }
  return map
}

/** 属性 → 任意值类名前缀（`width` → `w`），无对应返回 null */
const ARBITRARY_PREFIX: Record<string, string> = {
  'padding': 'p',
  'padding-top': 'pt',
  'padding-right': 'pr',
  'padding-bottom': 'pb',
  'padding-left': 'pl',
  'margin': 'm',
  'margin-top': 'mt',
  'margin-right': 'mr',
  'margin-bottom': 'mb',
  'margin-left': 'ml',
  'gap': 'gap',
  'column-gap': 'gap-x',
  'row-gap': 'gap-y',
  'width': 'w',
  'height': 'h',
  'min-width': 'min-w',
  'min-height': 'min-h',
  'max-width': 'max-w',
  'max-height': 'max-h',
  'color': 'text',
  'background-color': 'bg',
  'border-color': 'border',
  'border-radius': 'rounded',
  'font-size': 'text',
  'font-weight': 'font',
  'line-height': 'leading',
  'letter-spacing': 'tracking',
  'box-shadow': 'shadow',
  'opacity': 'opacity',
  'top': 'top',
  'right': 'right',
  'bottom': 'bottom',
  'left': 'left',
  'inset': 'inset',
  'z-index': 'z',
  'grid-template-columns': 'grid-cols',
  'grid-template-rows': 'grid-rows',
}

/** 反向解析时把简写属性当成等价的长写（仅限「值本身就是颜色」的安全场景） */
const SHORTHAND_ALIAS: Record<string, string> = {
  background: 'background-color',
}

/** 拆解 border 简写为宽度 / 样式 / 颜色三条声明（顺序任意、允许缺项） */
function splitBorderShorthand(value: string): Array<[string, string]> {
  const out: Array<[string, string]> = []
  const styles = new Set(['solid', 'dashed', 'dotted', 'double', 'none', 'hidden'])
  let width: string | null = null
  let style: string | null = null
  let color: string | null = null
  for (const token of value.split(/\s+/).filter(Boolean)) {
    if (width === null && /^\d+(?:\.\d+)?(?:px|rem|em)$/.test(token)) {
      width = token
      continue
    }
    if (style === null && styles.has(token)) {
      style = token
      continue
    }
    if (color === null && isColorLiteral(token)) {
      color = token
      continue
    }
  }
  if (width) out.push(['border-width', width])
  if (style) out.push(['border-style', style])
  if (color) out.push(['border-color', color])
  return out
}

/** 解析 CSS 声明（容忍整段样式表：选择器与外层花括号会被剥掉） */
function parseCssStatements(input: string): Array<{ prop: string; value: string }> {
  const cleaned = input
    .replace(/\/\*[\s\S]*?\*\//g, '')
    // 去掉「选择器 {」，只留声明块
    .replace(/[^{}]*\{/g, ';')
    .replace(/}/g, ';')
  const out: Array<{ prop: string; value: string }> = []
  for (const chunk of cleaned.split(';')) {
    const idx = chunk.indexOf(':')
    if (idx < 0) continue
    const prop = chunk.slice(0, idx).trim().toLowerCase()
    const value = normalizeValue(chunk.slice(idx + 1))
    if (!prop || !value || prop.includes(':')) continue
    out.push({ prop, value })
  }
  return out
}

/** 属性归类（用于分组输出；未知属性归 other） */
function groupOf(prop: string): string {
  if (/^(display|position|top|right|bottom|left|inset|z-index|overflow|visibility|float|clear|isolation)/.test(prop)) {
    return 'layout'
  }
  if (/^(flex|align-|justify-|gap|grid-|row-gap|column-gap|order)/.test(prop)) return 'flex-grid'
  if (/^(padding|margin)/.test(prop)) return 'spacing'
  if (/^(width|height|min-|max-|aspect-ratio|box-sizing)/.test(prop)) return 'sizing'
  if (/^(font|color|text-|line-height|letter-spacing|white-space|word-break|overflow-wrap|vertical-align|list-style)/.test(prop)) {
    return 'typography'
  }
  if (/^(background|border)/.test(prop)) return 'background-border'
  if (/^(box-shadow|opacity|transition|cursor|user-select|resize|appearance|object-|pointer-events|filter)/.test(prop)) {
    return 'effects'
  }
  return 'other'
}

/** CSS 声明块 → Tailwind 类名（反向转换主入口） */
export function cssToTailwind(input: string): CssToTailwindResult {
  if (reverseIndex === null) reverseIndex = buildReverseIndex()
  const index = reverseIndex
  const statements = parseCssStatements(input)

  /** 每条属性产出的类名（同属性多条声明按顺序覆盖，后者胜） */
  const byProp = new Map<string, string>()
  const unmatched: UnmatchedDeclaration[] = []

  for (const { prop, value } of statements) {
    // `border: 1px solid #ccc` 这类简写先拆成三条长写，再各自查表 —— 这是
    // CSS→Tailwind 最常见的输入之一，不拆就整条进 unmatched，太浪费
    if (prop === 'border') {
      const parts = splitBorderShorthand(value)
      if (parts.length > 1) {
        for (const [partProp, partValue] of parts) {
          const partHit = index.get(`${partProp}:${partValue}`) ?? index.get(`${partProp}:${normalizeHex(partValue)}`)
          if (partHit) byProp.set(partProp, partHit)
          else unmatched.push({ prop: partProp, value: partValue })
        }
        continue
      }
    }
    // `background: #fff` 是常见写法，值是纯颜色时等价于 background-color
    const alias = SHORTHAND_ALIAS[prop]
    const effective = alias && isColorLiteral(value) ? alias : prop
    const hit = index.get(`${effective}:${value}`) ?? index.get(`${effective}:${normalizeHex(value)}`)
    if (hit) {
      byProp.set(effective, hit)
      continue
    }
    const prefix = ARBITRARY_PREFIX[effective]
    if (prefix) {
      // 任意值形式：空格用下划线（Tailwind 语法）
      byProp.set(effective, `${prefix}-[${value.replace(/\s+/g, '_')}]`)
      continue
    }
    unmatched.push({ prop, value })
  }

  /** 按分组归集类名（保持分组固定顺序，组内按类名首次出现顺序） */
  const groups: Array<{ group: string; classes: string[] }> = []
  const order = ['layout', 'flex-grid', 'spacing', 'sizing', 'typography', 'background-border', 'effects', 'other']
  const buckets = new Map<string, string[]>()
  for (const [prop, className] of byProp) {
    const group = groupOf(prop)
    const bucket = buckets.get(group) ?? []
    if (!bucket.includes(className)) bucket.push(className)
    buckets.set(group, bucket)
  }
  for (const group of order) {
    const classes = buckets.get(group)
    if (classes && classes.length) groups.push({ group, classes })
  }

  return { groups, unmatched }
}

/** 判断某个类名属于哪个展示分组（页面统计/着色用） */
export function classGroup(className: string): string {
  if (/^(p|px|py|pt|pr|pb|pl|m|mx|my|mt|mr|mb|ml|gap|space|inset|top|right|bottom|left)-/.test(className)) {
    return 'spacing'
  }
  if (/^(w|h|min-w|min-h|max-w|max-h|size|basis|aspect)-/.test(className)) return 'sizing'
  if (/^(text|font|leading|tracking|whitespace|break|truncate|uppercase|lowercase|capitalize|normal-case|underline|overline|line-through|no-underline|italic|not-italic|list|align-(?:baseline|top|middle|bottom))/.test(className)) {
    return 'typography'
  }
  if (/^(bg|border|rounded|shadow|divide)-/.test(className) || /^border$/.test(className) || /^rounded$/.test(className) || /^shadow$/.test(className)) {
    return 'background-border'
  }
  if (/^(flex|grid|items|justify|content|self|grow|shrink|order|col|row|inline)/.test(className)) return 'flex-grid'
  if (/^(block|hidden|relative|absolute|fixed|sticky|static|overflow|visible|invisible|z|isolate|float|clear|table|contents|flow-root)/.test(className)) {
    return 'layout'
  }
  if (/^(transition|duration|ease|cursor|select|resize|object|opacity|pointer-events|appearance|box)-/.test(className)) {
    return 'effects'
  }
  return 'other'
}
