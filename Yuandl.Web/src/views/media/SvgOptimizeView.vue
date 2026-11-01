<!--
  工具：SVG 优化压缩（菜单：多媒体）
  路由：/mediaing/svg-optimize
  前后端链路：@/api/web
-->

<script setup lang="ts">
/**
 * SVG 优化压缩 —— 纯前端：svgo 浏览器构建（按需动态 import，不进首屏 chunk）。
 *
 * 🔴 `svgo` 的主入口是 Node 版（fs/路径相关），浏览器必须用 `svgo/browser`：
 *    `await import('svgo/browser')`，Vite 会把它单独切成 chunk。
 * 🔴 精度、multipass 等只影响输出结果；「移除 width/height」是显式追加插件
 *    （svgo v3+ 传入 plugins 即完全接管插件列表，所以要带上全部内置插件名）。
 * 🔴 体积占比用 `utils/treemap.ts` 的 squarify 布局画两块矩形（原始/优化后），
 *    面积即字节数占比；填充色全部走 CSS 变量（色值门禁）。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { squarify } from '@/utils/treemap'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'
import { supportsFileSystemAccess, pickSave, writeText, copyText } from '@/api/web'

defineOptions({ name: 'mediaing-svg-optimize' })

const { t } = useI18n()

const fileBridgeAvailable = computed(() => supportsFileSystemAccess())

/* 输入 */
const source = ref('')
const dropActive = ref(false)

/* 选项 */
const precision = ref(3)
const multipass = ref(true)
const pretty = ref(false)
const removeDimensions = ref(false)

/* 结果 */
const optimizing = ref(false)
const output = ref('')
const originalBytes = ref(0)
const optimizedBytes = ref(0)
const hasResult = ref(false)

/** 节省的字节数与百分比 */
const savings = computed(() => {
  if (!hasResult.value) return null
  const delta = originalBytes.value - optimizedBytes.value
  const percent = originalBytes.value > 0 ? (delta / originalBytes.value) * 100 : 0
  return { delta, percent: percent.toFixed(1) + '%' }
})

/** 体积占比（treemap 布局：原始 / 优化后两块，面积=字节数） */
interface ShareRect {
  /** 图例文案（已按当前语言渲染的「原始」/「优化后」） */
  label: string
  /** 该块代表的字节数（决定面积） */
  bytes: number
  /** 块在画布中的左上角 X（像素） */
  x: number
  /** 块在画布中的左上角 Y（像素） */
  y: number
  /** 块宽度（像素，按字节占比铺满 320） */
  width: number
  /** 块高度（像素，按字节占比铺满 64） */
  height: number
}

const SHARE_W = 320
const SHARE_H = 64

const shareRects = computed<ShareRect[]>(() => {
  if (!hasResult.value) return []
  const items = [
    { value: originalBytes.value },
    { value: optimizedBytes.value },
  ].sort((a, b) => b.value - a.value)
  const rects = squarify(items, SHARE_W, SHARE_H)
  return rects.map((rect) => ({
    label: rect.index === 0 ? t('pages.svgOptimize.shareOriginal') : t('pages.svgOptimize.shareOptimized'),
    bytes: items[rect.index].value,
    x: rect.x,
    y: rect.y,
    width: rect.width,
    height: rect.height,
  }))
})

/** 格式化字节数展示 */
function formatBytes(bytes: number): string {
  if (bytes < 1024) return t('pages.svgOptimize.bytes', { n: bytes })
  return `${(bytes / 1024).toFixed(1)} KB`
}

/** 执行优化（svgo 浏览器构建按需加载） */
async function runOptimize(): Promise<void> {
  if (!source.value.trim()) {
    ElMessage.warning(t('pages.svgOptimize.emptyInput'))
    return
  }
  optimizing.value = true
  try {
    const svgo = await import('svgo/browser')
    const before = new TextEncoder().encode(source.value).length
    // svgo v3+ 传入 plugins 即完全接管插件列表：显式带全量内置插件，
    // 「移除 width/height」是在全量之上追加，而不是替换成只剩它一个。
    const plugins = removeDimensions.value
      ? [...svgo.builtinPlugins, { name: 'removeDimensions' as const }]
      : [...svgo.builtinPlugins]
    const result = svgo.optimize(source.value, {
      multipass: multipass.value,
      floatPrecision: precision.value,
      plugins,
      js2svg: { pretty: pretty.value },
    })
    const after = new TextEncoder().encode(result.data).length
    output.value = result.data
    originalBytes.value = before
    optimizedBytes.value = after
    hasResult.value = true
  } catch (error) {
    ElMessage.error(
      t('pages.svgOptimize.optimizeFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  } finally {
    optimizing.value = false
  }
}

/* 拖入 .svg */
async function onDrop(event: DragEvent): Promise<void> {
  dropActive.value = false
  const file = event.dataTransfer?.files?.[0]
  if (!file) return
  if (!/\.svg$/i.test(file.name)) {
    ElMessage.warning(t('pages.svgOptimize.dropInvalid'))
    return
  }
  try {
    source.value = await file.text()
  } catch (error) {
    ElMessage.error(t('pages.svgOptimize.dropReadFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 复制结果 */
async function copyOutput(): Promise<void> {
  try {
    await copyText(output.value)
    ElMessage.success(t('pages.svgOptimize.copied'))
  } catch (error) {
    ElMessage.error(t('pages.svgOptimize.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 保存优化结果到本地 */
async function saveOutput(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.svgOptimize.saveUnavailable'))
    return
  }
  try {
    const picked = await pickSave({
      title: t('pages.svgOptimize.pickSaveTitle'),
      filter: [
        t('pages.svgOptimize.filterSvgDesc'),
        t('pages.svgOptimize.filterSvgPattern'),
        t('pages.svgOptimize.filterAllDesc'),
        t('pages.svgOptimize.filterAllPattern'),
      ].join('|'),
      fileName: 'optimized.svg',
    })
    if (picked.canceled || !picked.item) return
    const written = await writeText(picked.item, output.value)
    ElMessage.success(t('pages.svgOptimize.savedFile', { path: written.path }))
  } catch (error) {
    ElMessage.error(t('pages.svgOptimize.saveFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}
</script>

<template>
  <div class="svg-opt-page" @dragover.prevent="dropActive = true" @dragleave="dropActive = false" @drop.prevent="onDrop">
    <div class="columns-wrap">
      <!-- 左：输入 + 选项 -->
      <div class="col">
        <el-card shadow="never" class="panel input-panel">
          <template #header>
            <span class="panel-title">{{ t('pages.svgOptimize.input') }}</span>
          </template>
          <div class="code-wrap">
            <CodeEditor v-model="source" language="xml" :placeholder="t('pages.svgOptimize.inputPlaceholder')" />
          </div>
          <div v-if="dropActive" class="drop-mask">{{ t('pages.svgOptimize.inputPlaceholder') }}</div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.svgOptimize.options') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.svgOptimize.precision') }}</span>
              <el-input-number
                v-model="precision"
                :min="0"
                :max="5"
                :step="1"
                step-strictly
                controls-position="right"
                class="num"
              />
              <span class="hint">{{ t('pages.svgOptimize.precisionHint') }}</span>
            </div>
            <div class="row">
              <el-checkbox v-model="multipass">{{ t('pages.svgOptimize.multipass') }}</el-checkbox>
            </div>
            <div class="row">
              <el-checkbox v-model="pretty">{{ t('pages.svgOptimize.pretty') }}</el-checkbox>
            </div>
            <div class="row">
              <el-checkbox v-model="removeDimensions">{{ t('pages.svgOptimize.removeDimensions') }}</el-checkbox>
            </div>
          </div>
          <div class="optimize-bar">
            <el-button type="primary" size="small" :loading="optimizing" @click="runOptimize">
              {{ optimizing ? t('pages.svgOptimize.optimizing') : t('pages.svgOptimize.optimize') }}
            </el-button>
          </div>
        </el-card>
      </div>

      <!-- 右：结果 + 统计 -->
      <div class="col">
        <el-card shadow="never" class="panel output-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.svgOptimize.output') }}</span>
              <span v-if="hasResult" class="panel-actions">
                <el-button size="small" text :icon="CopyDocument" @click="copyOutput">{{ t('pages.svgOptimize.copy') }}</el-button>
                <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="DocumentChecked" @click="saveOutput">
                  {{ t('pages.svgOptimize.save') }}
                </el-button>
              </span>
            </div>
          </template>
          <div v-if="hasResult" class="code-wrap">
            <CodeEditor :model-value="output" language="xml" readonly />
          </div>
          <div v-else class="empty">{{ t('pages.svgOptimize.noResult') }}</div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.svgOptimize.stats') }}</span>
          </template>
          <template v-if="hasResult">
            <div class="stat-rows">
              <div class="stat-row">
                <span class="lb">{{ t('pages.svgOptimize.originalBytes') }}</span>
                <span class="val">{{ formatBytes(originalBytes) }}</span>
              </div>
              <div class="stat-row">
                <span class="lb">{{ t('pages.svgOptimize.optimizedBytes') }}</span>
                <span class="val">{{ formatBytes(optimizedBytes) }}</span>
              </div>
              <div class="stat-row">
                <span class="lb">{{ t('pages.svgOptimize.savings') }}</span>
                <span class="val val-save">
                  {{ t('pages.svgOptimize.saved', { bytes: formatBytes(savings!.delta), percent: savings!.percent }) }}
                </span>
              </div>
            </div>
            <div class="share">
              <div class="share-title">{{ t('pages.svgOptimize.shareTitle') }}</div>
              <svg :viewBox="`0 0 ${SHARE_W} ${SHARE_H}`" class="share-svg" role="img">
                <rect
                  v-for="(rect, index) in shareRects"
                  :key="rect.label"
                  class="share-rect"
                  :class="index === 0 ? 'is-original' : 'is-optimized'"
                  :x="rect.x"
                  :y="rect.y"
                  :width="rect.width"
                  :height="rect.height"
                  rx="4"
                />
              </svg>
              <div class="share-legend">
                <span v-for="(rect, index) in shareRects" :key="rect.label" class="legend-item">
                  <span class="legend-dot" :class="index === 0 ? 'is-original' : 'is-optimized'"></span>
                  {{ rect.label }} {{ formatBytes(rect.bytes) }}
                </span>
              </div>
            </div>
          </template>
          <div v-else class="empty empty-stats">{{ t('pages.svgOptimize.noResult') }}</div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.svgOptimize.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.svgOptimize.noteBrowser') }}</li>
        <li>{{ t('pages.svgOptimize.noteDefault') }}</li>
        <li>{{ t('pages.svgOptimize.noteDimensions') }}</li>
        <li>{{ t('pages.svgOptimize.noteRoundTrip') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.svg-opt-page {
  position: relative;
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-actions {
  display: flex;
  gap: 4px;
}

.panel-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.input-panel {
  :deep(.el-card__body) {
    position: relative;
  }
}

.drop-mask {
  position: absolute;
  inset: 4px;
  display: flex;
  align-items: center;
  justify-content: center;
  border: 1px dashed var(--el-color-primary);
  border-radius: 6px;
  background: var(--el-color-primary-light-9);
  font-size: var(--ydl-font-xs);
  color: var(--el-color-primary);
  pointer-events: none;
}

.code-wrap {
  height: 380px;
  min-height: 0;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 30px;
}

.lb {
  flex: 0 0 88px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.num {
  width: 130px;
}

.optimize-bar {
  margin-top: 12px;
  display: flex;
  justify-content: flex-end;
}

.output-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding-top: 0;
  }
}

.empty {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 200px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}

.empty-stats {
  min-height: 120px;
}

.stat-rows {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.stat-row {
  display: flex;
  align-items: center;
  gap: 12px;
}

.val {
  font-variant-numeric: tabular-nums;
}

.val-save {
  color: var(--el-color-success);
  font-weight: 600;
}

.share {
  margin-top: 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.share-title {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.share-svg {
  width: 100%;
  height: 64px;
  display: block;
}

.share-rect.is-original {
  fill: var(--el-fill-color-darker);
  stroke: var(--el-border-color);
}

.share-rect.is-optimized {
  fill: var(--el-color-success-light-7);
  stroke: var(--el-color-success-light-5);
}

.share-legend {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 16px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.legend-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.legend-dot {
  width: 10px;
  height: 10px;
  border-radius: 2px;

  &.is-original {
    background: var(--el-fill-color-darker);
    border: 1px solid var(--el-border-color);
  }

  &.is-optimized {
    background: var(--el-color-success-light-7);
    border: 1px solid var(--el-color-success-light-5);
  }
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
