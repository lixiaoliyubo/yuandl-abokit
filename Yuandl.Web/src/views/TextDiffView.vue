<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { diffText, toUnifiedDiff, type DiffLine, type DiffRange } from '@/utils/textDiff'
defineOptions({ name: "string-text-diff" });

/**
 * 文本差异对比
 * ----------------------------------------------------------------------------
 * 两种视图：
 *   · **并排**（默认）—— 左右两列各自按原文件的行序渲染，行内差异用高亮片段标出；
 *     这是"看清改了什么"最直观的方式；
 *   · **统一**—— 标准 unified diff（`@@` 段落 + `+/-/±` 前缀），可直接复制给
 *     `git apply` / 代码评审评论。
 *
 * 为什么不用 CodeMirror 做双编辑器：差异视图需要**左右行严格对齐**（同一行高的
 * 空行补齐），CodeMirror 每侧独立滚动、独立行高，做不到"对齐"这件事。
 * 这里用两个 `<pre>` 逐行渲染，行高固定，天然对齐；代价是没有语法高亮 ——
 * 对比场景下"哪一行变了"比"这行是什么颜色"更重要。
 */

const leftText = ref('')
const rightText = ref('')

const ignoreTrailing = ref(true)
const ignoreCase = ref(false)
const viewMode = ref<'side' | 'unified'>('side')
const onlyDiff = ref(false)

const result = computed(() =>
  diffText(leftText.value, rightText.value, {
    ignoreTrailingWhitespace: ignoreTrailing.value,
    ignoreCase: ignoreCase.value,
  }),
)

const stats = computed(() => result.value.stats)
const hasAnyInput = computed(() => leftText.value.length > 0 || rightText.value.length > 0)

/** 只显示差异时，同等行合并（多的部分用省略提示） */
const visibleLines = computed<DiffLine[]>(() => {
  if (!onlyDiff.value) {
    return result.value.lines
  }
  return result.value.lines.filter((line) => line.kind !== 'equal')
})

const unifiedText = computed(() => toUnifiedDiff(result.value))
const diffCount = computed(() => stats.value.delete + stats.value.insert + stats.value.modify)

/** 行内差异切片：把一行按 ranges 切成 [普通, 高亮, 普通…] */
function segments(text: string, ranges: DiffRange[]): { text: string; hit: boolean }[] {
  if (!ranges.length) {
    return [{ text, hit: false }]
  }
  const out: { text: string; hit: boolean }[] = []
  let cursor = 0
  for (const range of ranges) {
    if (range.from > cursor) {
      out.push({ text: text.slice(cursor, range.from), hit: false })
    }
    out.push({ text: text.slice(range.from, range.to), hit: true })
    cursor = range.to
  }
  if (cursor < text.length) {
    out.push({ text: text.slice(cursor), hit: false })
  }
  return out
}

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function pasteInto(side: 'left' | 'right'): Promise<void> {
  try {
    const text = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
    if (side === 'left') {
      leftText.value = text
    } else {
      rightText.value = text
    }
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function openInto(side: 'left' | 'right'): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({ title: '选择文本文件', filter: '所有文件 (*.*)|*.*' })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    if (side === 'left') {
      leftText.value = file.text
    } else {
      rightText.value = file.text
    }
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function swap(): void {
  const temp = leftText.value
  leftText.value = rightText.value
  rightText.value = temp
}

function clearAll(): void {
  leftText.value = ''
  rightText.value = ''
}

/** 拖入：左侧优先，左侧已有内容时填右侧（避免"拖到哪去了"的困惑） */
const dropLoad: DropLoadOptions = {
  exts: ['.txt', '.json', '.md', '.sql', '.css', '.js', '.ts', '.xml', '.yaml', '.yml', '.log', '.cs'],
  hint: '松开载入到左侧',
  onLoad: (content) => {
    if (!leftText.value) {
      leftText.value = content
      return
    }
    if (!rightText.value) {
      rightText.value = content
      return
    }
    leftText.value = content
  },
}

// 输入变化时滚回顶部，避免停留在上一份对比的滚动位置
watch([leftText, rightText], () => {
  requestAnimationFrame(() => {
    document.querySelectorAll('.diff-scroll').forEach((el) => {
      el.scrollTop = 0
    })
  })
})
</script>

<template>
  <div class="diff" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">视图</span>
        <el-radio-group v-model="viewMode">
          <el-radio-button value="side">并排对比</el-radio-button>
          <el-radio-button value="unified">统一 diff</el-radio-button>
        </el-radio-group>

        <el-checkbox v-model="onlyDiff">只看差异</el-checkbox>
        <el-checkbox v-model="ignoreTrailing">忽略行尾空白</el-checkbox>
        <el-checkbox v-model="ignoreCase">忽略大小写</el-checkbox>

        <el-tag v-if="hasAnyInput" size="small" effect="plain" :type="stats.identical ? 'info' : 'warning'">
          {{ stats.identical ? '完全一致' : `${diffCount} 处差异` }}
        </el-tag>

        <div class="option-actions">
          <el-button :disabled="!hasAnyInput" @click="swap">左右互换</el-button>
          <el-button :disabled="!diffCount" @click="copyText(unifiedText, 'diff')">复制 diff</el-button>
          <el-button :disabled="!hasAnyInput" @click="clearAll">清空</el-button>
        </div>
      </div>

      <div v-if="hasAnyInput" class="stat-row">
        <span class="stat stat--add">+{{ stats.insert }}</span>
        <span class="stat stat--del">-{{ stats.delete }}</span>
        <span class="stat stat--mod">±{{ stats.modify }}</span>
        <span class="stat stat--same">={{ stats.equal }}</span>
        <span class="stat-hint">左 {{ stats.leftLines }} 行 / 右 {{ stats.rightLines }} 行</span>
        <span v-if="stats.degraded" class="stat-hint stat-hint--warn">
          内容过大，已按整块替换处理（未做行内细化）
        </span>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">原文本</span>
            <span class="pane-actions">
              <el-button size="small" text @click="pasteInto('left')">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openInto('left')">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="leftText"
          class="editor"
          type="textarea"
          resize="none"
          spellcheck="false"
          placeholder="粘贴原始文本 / 旧版本 / 拖入文件"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">新文本</span>
            <span class="pane-actions">
              <el-button size="small" text @click="pasteInto('right')">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openInto('right')">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="rightText"
          class="editor"
          type="textarea"
          resize="none"
          spellcheck="false"
          placeholder="粘贴新文本 / 新版本 / 拖入文件"
        />
      </el-card>
    </div>

    <el-card shadow="never" class="result">
      <template #header>
        <div class="pane-header">
          <span class="pane-title">
            差异结果
            <span v-if="onlyDiff && diffCount" class="muted">（只显示差异行）</span>
          </span>
        </div>
      </template>

      <el-empty v-if="!hasAnyInput" description="在上方粘贴两段文本即可对比" :image-size="60" />

      <el-empty v-else-if="!visibleLines.length" description="没有差异" :image-size="60" />

      <pre v-else-if="viewMode === 'unified'" class="unified diff-scroll">{{ unifiedText }}</pre>

      <div v-else :class="['side', 'diff-scroll', { 'is-only-diff': onlyDiff }]">
        <div
          v-for="(line, index) in visibleLines"
          :key="index"
          class="side-row"
          :class="`is-${line.kind}`"
        >
          <span class="ln">{{ line.leftNo ?? '' }}</span>
          <span class="code">
            <template v-if="line.kind === 'insert'"></template>
            <template v-else-if="line.kind === 'modify' || line.kind === 'delete'">
              <span
                v-for="(seg, segIndex) in segments(line.left, line.leftRanges)"
                :key="segIndex"
                :class="{ 'seg-hit': seg.hit }"
                >{{ seg.text }}</span
              >
            </template>
            <template v-else>{{ line.left }}</template>
          </span>

          <span class="divider"></span>

          <span class="ln">{{ line.rightNo ?? '' }}</span>
          <span class="code">
            <template v-if="line.kind === 'delete'"></template>
            <template v-else-if="line.kind === 'modify' || line.kind === 'insert'">
              <span
                v-for="(seg, segIndex) in segments(line.right, line.rightRanges)"
                :key="segIndex"
                :class="{ 'seg-hit': seg.hit }"
                >{{ seg.text }}</span
              >
            </template>
            <template v-else>{{ line.right }}</template>
          </span>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.diff {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.option-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.stat-row {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 12px;
}

.stat {
  font-family: var(--yd-font-mono);
  font-weight: 600;
}

.stat--add {
  color: var(--el-color-success);
}

.stat--del {
  color: var(--el-color-danger);
}

.stat--mod {
  color: var(--el-color-warning);
}

.stat--same {
  color: var(--el-text-color-placeholder);
}

.stat-hint {
  color: var(--el-text-color-secondary);
}

.stat-hint--warn {
  color: var(--el-color-warning);
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  flex: 0 0 30%;
  min-height: 120px;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
  white-space: nowrap;
}

.pane-actions {
  display: flex;
  gap: 4px;
}

.muted {
  font-size: 12px;
  font-weight: 400;
  color: var(--el-text-color-secondary);
}

.editor {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
    font-family: var(--yd-font-mono);
    font-size: 12px;
    line-height: 1.6;
  }
}

.result {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
    padding: 0;
  }
}

.diff-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.unified {
  margin: 0;
  padding: 8px 12px;
  font-family: var(--yd-font-mono);
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-primary);
  white-space: pre;
}

.side {
  font-family: var(--yd-font-mono);
  font-size: 12px;
  line-height: 1.6;
}

.side-row {
  display: grid;
  grid-template-columns: 46px minmax(0, 1fr) 1px 46px minmax(0, 1fr);
  align-items: stretch;
  white-space: pre;

  &.is-delete {
    background: var(--el-color-danger-light-9);
  }

  &.is-insert {
    background: var(--el-color-success-light-9);
  }

  &.is-modify {
    background: var(--el-color-warning-light-9);
  }
}

.ln {
  padding: 0 6px;
  font-size: 11px;
  color: var(--el-text-color-placeholder);
  text-align: right;
  background: var(--el-fill-color-lighter);
  user-select: none;
}

.code {
  min-width: 0;
  padding: 0 8px;
  overflow-x: auto;
  white-space: pre;
}

.divider {
  background: var(--el-border-color-lighter);
}

.seg-hit {
  background: var(--el-color-warning-light-5);
  border-radius: 2px;
}

.side-row.is-delete .seg-hit {
  background: var(--el-color-danger-light-5);
}

.side-row.is-insert .seg-hit {
  background: var(--el-color-success-light-5);
}
</style>
