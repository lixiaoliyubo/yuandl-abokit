<script setup lang="ts">
/**
 * 媒体查询断点生成器 —— 纯前端：选断点方案 / 自己改断点表，
 * 输出移动优先、桌面优先、区间三种写法的 @media 片段与 SCSS mixin。
 *
 * 断点是**数据**（名称 + 最小宽度），只按数值排序后参与计算；
 * 界面上的方案名/模式名才是文案，走词条。
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete, Plus } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-media-query' })

const { t } = useI18n()

/** 单个断点 */
interface Breakpoint {
  /** 名称（sm / md / lg…），用于注释与 SCSS 变量名 */
  name: string
  /** 最小宽度（px） */
  min: number
}

/** 输出模式 */
type Mode = 'mobile' | 'desktop' | 'range'
/** 内置方案标识 */
type Scheme = 'tailwind' | 'bootstrap' | 'element' | 'custom'

/** 内置方案：只存数据，不存文案 */
const SCHEMES: Record<Exclude<Scheme, 'custom'>, Breakpoint[]> = {
  tailwind: [
    { name: 'sm', min: 640 },
    { name: 'md', min: 768 },
    { name: 'lg', min: 1024 },
    { name: 'xl', min: 1280 },
    { name: '2xl', min: 1536 },
  ],
  bootstrap: [
    { name: 'sm', min: 576 },
    { name: 'md', min: 768 },
    { name: 'lg', min: 992 },
    { name: 'xl', min: 1200 },
    { name: 'xxl', min: 1400 },
  ],
  element: [
    { name: 'sm', min: 768 },
    { name: 'md', min: 992 },
    { name: 'lg', min: 1200 },
    { name: 'xl', min: 1920 },
  ],
}

const scheme = ref<Scheme>('tailwind')
const breakpoints = ref<Breakpoint[]>(SCHEMES.tailwind.map((b) => ({ ...b })))
const mode = ref<Mode>('mobile')
/** 预览用的模拟视口宽度 */
const viewport = ref(375)

/** 切换方案：内置方案直接覆盖断点表；自定义保留当前值 */
function onSchemeChange(value: Scheme): void {
  if (value === 'custom') {
    return
  }
  breakpoints.value = SCHEMES[value].map((b) => ({ ...b }))
}

watch(scheme, (value) => onSchemeChange(value))

/** 按最小宽度排序后的断点（输出与预览都以它为准，表里保留用户顺序） */
const sorted = computed(() => [...breakpoints.value].sort((a, b) => a.min - b.min))

/** 添加断点：默认接在最大断点后 128px */
function addBreakpoint(): void {
  const last = sorted.value[sorted.value.length - 1]
  breakpoints.value.push({ name: `bp${breakpoints.value.length + 1}`, min: (last?.min ?? 640) + 128 })
  scheme.value = 'custom'
}

/** 删除断点（至少保留一项） */
function removeBreakpoint(index: number): void {
  if (breakpoints.value.length <= 1) {
    ElMessage.warning(t('pages.mediaQuery.cannotRemove'))
    return
  }
  breakpoints.value.splice(index, 1)
  scheme.value = 'custom'
}

/** 数值输入兜底：负数/空值回落成 1 */
function normalizeMin(index: number): void {
  const value = breakpoints.value[index]?.min
  if (!Number.isFinite(value) || value <= 0) {
    breakpoints.value[index].min = 1
  }
  scheme.value = 'custom'
}

/** 生成一条媒体查询的头部（不含花括号） */
function queryHead(bp: Breakpoint, next?: Breakpoint): string {
  if (mode.value === 'mobile') {
    return `@media (min-width: ${bp.min}px)`
  }
  if (mode.value === 'desktop') {
    return `@media (max-width: ${bp.min - 0.02}px)`
  }
  // 区间：需要下一个断点才算得出上界；最后一个断点单独给开区间
  return next
    ? `@media (min-width: ${bp.min}px) and (max-width: ${next.min - 0.02}px)`
    : `@media (min-width: ${bp.min}px)`
}

/** 需要输出的断点条目（桌面优先跳过最小的那个断点：它是基础样式） */
const outputRows = computed(() => {
  const list = sorted.value
  const rows: { bp: Breakpoint; next?: Breakpoint }[] = []
  for (let i = 0; i < list.length; i++) {
    const bp = list[i]
    const next = list[i + 1]
    if (mode.value === 'desktop' && i === 0) {
      continue
    }
    if (mode.value === 'range' && !next) {
      // 区间模式的最后一项没有上界，不输出（用桌面优先兜底更直观）
      continue
    }
    rows.push({ bp, next })
  }
  return rows
})

/** 生成的 CSS 片段 */
const cssCode = computed(() => {
  if (!outputRows.value.length) {
    return ''
  }
  return outputRows.value
    .map(({ bp, next }) => `${queryHead(bp, next)} {\n  /* ${bp.name} */\n}`)
    .join('\n\n')
})

/** 生成的 SCSS 变量与 mixin（区间/桌面优先各给一份实现） */
const scssCode = computed(() => {
  const map = sorted.value.map((b) => `  ${b.name}: ${b.min}px,`).join('\n')
  const lines: string[] = [`$breakpoints: (\n${map}\n);`, '']
  if (mode.value === 'desktop') {
    lines.push(
      "/// 桌面优先：宽度小于断点时生效",
      '@mixin respond-below($name) {',
      '  @media (max-width: map-get($breakpoints, $name) - 0.02px) {',
      '    @content;',
      '  }',
      '}',
    )
  } else {
    lines.push(
      '/// 移动优先：宽度达到断点时生效',
      '@mixin respond($name) {',
      '  @media (min-width: map-get($breakpoints, $name)) {',
      '    @content;',
      '  }',
      '}',
    )
  }
  return lines.join('\n')
})

/** 当前模拟宽度命中的断点（小于最小断点 → null，表示基础样式） */
const activeBreakpoint = computed(() => {
  let hit: Breakpoint | null = null
  for (const bp of sorted.value) {
    if (viewport.value >= bp.min) {
      hit = bp
    }
  }
  return hit
})

/** 命中的区间文案（给预览条用） */
const activeRangeText = computed(() => {
  const list = sorted.value
  const index = activeBreakpoint.value ? list.findIndex((b) => b === activeBreakpoint.value) : -1
  if (index < 0) {
    return t('pages.mediaQuery.noActiveRange')
  }
  const current = list[index]
  const next = list[index + 1]
  const range = next ? `${current.name} · ${current.min}–${next.min - 1}px` : `${current.name} · ≥ ${current.min}px`
  return t('pages.mediaQuery.activeRange', { width: viewport.value, range })
})

/** 断点标记在预览尺上的百分比位置（0–1920 映射到 0–100%） */
function markerLeft(min: number): string {
  return `${Math.min(100, (min / 1920) * 100)}%`
}

/** 复制文本 */
async function copy(text: string): Promise<void> {
  if (!text) {
    return
  }
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.mediaQuery.copied'))
}
</script>

<template>
  <div class="mq-page">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <span class="lb">{{ t('pages.mediaQuery.scheme') }}</span>
        <el-select v-model="scheme" size="small" style="width: 150px">
          <el-option :label="t('pages.mediaQuery.schemeTailwind')" value="tailwind" />
          <el-option :label="t('pages.mediaQuery.schemeBootstrap')" value="bootstrap" />
          <el-option :label="t('pages.mediaQuery.schemeElement')" value="element" />
          <el-option :label="t('pages.mediaQuery.schemeCustom')" value="custom" />
        </el-select>

        <span class="lb">{{ t('pages.mediaQuery.mode') }}</span>
        <el-radio-group v-model="mode" size="small">
          <el-radio-button value="mobile">{{ t('pages.mediaQuery.modeMobileFirst') }}</el-radio-button>
          <el-radio-button value="desktop">{{ t('pages.mediaQuery.modeDesktopFirst') }}</el-radio-button>
          <el-radio-button value="range">{{ t('pages.mediaQuery.modeRange') }}</el-radio-button>
        </el-radio-group>

        <el-button :icon="Plus" size="small" class="add" @click="addBreakpoint">
          {{ t('pages.mediaQuery.add') }}
        </el-button>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never" class="left">
        <template #header>{{ t('pages.mediaQuery.breakpoints') }}</template>
        <table class="bp-table">
          <thead>
            <tr>
              <th class="w-name">{{ t('pages.mediaQuery.colName') }}</th>
              <th class="w-min">{{ t('pages.mediaQuery.colMin') }}</th>
              <th class="w-act" />
            </tr>
          </thead>
          <tbody>
            <tr v-for="(bp, index) in breakpoints" :key="index">
              <td>
                <el-input
                  v-model="bp.name"
                  size="small"
                  class="mono"
                  @change="scheme = 'custom'"
                />
              </td>
              <td>
                <el-input-number
                  v-model="bp.min"
                  size="small"
                  :min="1"
                  :max="7680"
                  :step="16"
                  controls-position="right"
                  @change="normalizeMin(index)"
                />
              </td>
              <td class="center">
                <el-button :icon="Delete" link type="danger" @click="removeBreakpoint(index)" />
              </td>
            </tr>
          </tbody>
        </table>

        <div class="ruler-block">
          <div class="ruler-head">
            <span class="lb">{{ t('pages.mediaQuery.previewTitle') }}</span>
            <span class="lb">{{ t('pages.mediaQuery.dragHint') }}</span>
          </div>
          <div class="ruler">
            <div class="active-zone" :style="{ width: `${Math.min(100, (viewport / 1920) * 100)}%` }" />
            <span
              v-for="bp in sorted"
              :key="bp.name"
              class="marker"
              :style="{ left: markerLeft(bp.min) }"
              :title="`${bp.name} ≥ ${bp.min}px`"
            >
              <span class="marker-label">{{ bp.name }}</span>
            </span>
          </div>
          <el-slider v-model="viewport" :min="240" :max="1920" :step="10" size="small" />
          <div class="range-text">{{ activeRangeText }}</div>
        </div>
      </el-card>

      <el-card shadow="never" class="right">
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.mediaQuery.cssTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(cssCode)">{{ t('pages.mediaQuery.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ cssCode }}</pre>
        </div>
        <div class="code-block">
          <div class="code-head">
            {{ t('pages.mediaQuery.scssTitle') }}
            <el-button link type="primary" :icon="CopyDocument" @click="copy(scssCode)">{{ t('pages.mediaQuery.copy') }}</el-button>
          </div>
          <pre class="selectable">{{ scssCode }}</pre>
        </div>
        <div class="tip">{{ t('pages.mediaQuery.tip') }}</div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.mq-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.lb {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.add {
  margin-left: auto;
}

.main {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  align-items: start;
}

.bp-table {
  width: 100%;
  border-collapse: collapse;
  font-size: var(--yd-font-xs);

  th {
    text-align: left;
    font-weight: 500;
    color: var(--el-text-color-secondary);
    padding: 4px 6px;
  }

  td {
    padding: 4px 6px;
  }

  .w-name {
    width: 38%;
  }

  .w-min {
    width: 44%;
  }

  .w-act {
    width: 40px;
  }

  .center {
    text-align: center;
  }

  .mono {
    :deep(.el-input__inner) {
      font-family: Consolas, monospace;
    }
  }
}

.ruler-block {
  margin-top: 16px;

  .ruler-head {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    margin-bottom: 10px;
  }
}

.ruler {
  position: relative;
  height: 26px;
  border-radius: 6px;
  background: var(--el-fill-color-light);
  overflow: hidden;

  .active-zone {
    position: absolute;
    inset: 0 auto 0 0;
    background: var(--el-color-primary-light-8);
  }

  .marker {
    position: absolute;
    top: 0;
    bottom: 0;
    width: 1px;
    background: var(--el-color-primary-light-3);

    .marker-label {
      position: absolute;
      top: 3px;
      left: 3px;
      font-size: 10px;
      color: var(--el-text-color-secondary);
      white-space: nowrap;
    }
  }
}

.range-text {
  margin-top: 2px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.code-block {
  margin-bottom: 12px;

  .code-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    margin-bottom: 4px;
  }

  pre {
    margin: 0;
    padding: 10px 12px;
    border-radius: 8px;
    background: var(--el-fill-color-light);
    font-family: Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.6;
    white-space: pre-wrap;
    word-break: break-all;
  }
}

.tip {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

@media (max-width: 1100px) {
  .main {
    grid-template-columns: 1fr;
  }
}
</style>
