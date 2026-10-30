<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import {
  applyPatch,
  createPatch,
  DEMO_PATCH_SOURCE,
  DEMO_PATCH_TEXT,
  parsePatch,
  reversePatch,
  summarizePatch,
  type ApplyResult,
  type PatchProblem,
} from '@/utils/patch'
import { CopyDocument, Delete, Document, DocumentChecked, FolderOpened } from '@element-plus/icons-vue'
import { supportsFileSystemAccess, pickOpen, pickSave, readText, writeText, copyText as copyToClipboard } from '@/api/web'
defineOptions({ name: "string-patch" });

/**
 * Unified Diff 生成与应用
 * ----------------------------------------------------------------------------
 * 和「文本差异对比」页的区别：
 *   · 那页是**给人看**的（并排对齐 + 行内高亮）；
 *   · 这页处理的是**给机器吃**的标准补丁：`--- / +++` 文件头、`@@ -a,b +c,d @@`
 *     段落头、` ` `-` `+` 三前缀。产物能直接 `git apply` / `patch -p1`。
 *
 * 四个 Tab：
 *   1. **生成补丁** —— 两份文本（可拖入/从磁盘打开）→ 标准 unified diff；
 *   2. **应用补丁** —— 原文 + 补丁 → 结果文本，带模糊定位与失败原因；
 *   3. **解析补丁** —— 任意补丁文本 → 结构化 hunk 表格（看清每个 hunk 落在哪）；
 *   4. **反向补丁** —— 一键把 `+`/`-` 互换，用于撤销。
 */

type TabKey = 'create' | 'apply' | 'inspect' | 'reverse'

const { t } = useI18n()

const activeTab = ref<TabKey>('create')
const fileBridgeAvailable = computed(() => supportsFileSystemAccess())

/* -------------------------------------------------------------------------- */
/* Tab 1：生成                                                                 */
/* -------------------------------------------------------------------------- */

const leftText = ref('')
const rightText = ref('')
const contextLines = ref(3)
const oldPath = ref('a/file.txt')
const newPath = ref('b/file.txt')
const gitStyleHeader = ref(false)

const generatedPatch = computed(() => {
  if (leftText.value === '' && rightText.value === '') {
    return ''
  }
  return createPatch(leftText.value, rightText.value, {
    context: contextLines.value,
    oldPath: oldPath.value.trim() || 'a/file.txt',
    newPath: newPath.value.trim() || 'b/file.txt',
    gitHeader: gitStyleHeader.value,
    leftNoFinalNewline: leftText.value.length > 0 && !leftText.value.endsWith('\n'),
    rightNoFinalNewline: rightText.value.length > 0 && !rightText.value.endsWith('\n'),
  })
})

const generatedSummary = computed(() => (generatedPatch.value ? summarizePatch(generatedPatch.value) : null))

/** 复制文本。 */
async function copyText(text: string, labelKey: string): Promise<void> {
  if (!text) {
    ElMessage.warning(t('pages.unifiedDiff.nothingToCopy'))
    return
  }
  try {
    await copyToClipboard(text)
    ElMessage.success(t('pages.unifiedDiff.copied', { label: t(labelKey) }))
  } catch {
    ElMessage.error(t('pages.unifiedDiff.copyFailed'))
  }
}

/* -------------------------------------------------------------------------- */
/* Tab 2：应用                                                                 */
/* -------------------------------------------------------------------------- */

const applySource = ref('')
const applyPatchText = ref('')
const applyFuzz = ref(200)
const applyIgnoreTrailing = ref(true)

const applyResult = computed<ApplyResult | null>(() => {
  if (!applyPatchText.value.trim()) {
    return null
  }
  return applyPatch(applySource.value, applyPatchText.value, {
    fuzz: applyFuzz.value,
    ignoreTrailingWhitespace: applyIgnoreTrailing.value,
  })
})

/** 失败原因：utils 层只给 { key, params }，由这里渲染成文案 */
const applyErrorText = computed(() => {
  const error = applyResult.value?.error
  if (!error) {
    return ''
  }
  return t(`pages.unifiedDiff.${error.key}`, error.params ?? {})
})

/** 应用后的变化对照：新增行 + 被移除行（按行文本比对，够用于"确认结果长什么样"） */
interface ResultLineView {
  no: number | null
  text: string
  status: 'keep' | 'added' | 'removed'
}

const applyDiffView = computed<ResultLineView[]>(() => {
  const result = applyResult.value
  if (!result || !result.ok) {
    return []
  }
  const before = applySource.value.trimEnd().split('\n')
  const after = result.output.trimEnd().split('\n')
  const setBefore = new Set(before)
  const setAfter = new Set(after)

  const rows: ResultLineView[] = after.map((line, index) => ({
    no: index + 1,
    text: line,
    status: setBefore.has(line) ? 'keep' : 'added',
  }))
  before.forEach((line) => {
    if (!setAfter.has(line)) {
      rows.push({ no: null, text: line, status: 'removed' })
    }
  })
  return rows
})

/** 使用应用结果。 */
function useApplyResult(): void {
  const result = applyResult.value
  if (!result || !result.ok) {
    ElMessage.warning(t('pages.unifiedDiff.applyNotOk'))
    return
  }
  applySource.value = result.output
  ElMessage.success(t('pages.unifiedDiff.filledBack'))
}

/* -------------------------------------------------------------------------- */
/* Tab 3：解析                                                                 */
/* -------------------------------------------------------------------------- */

const inspectText = ref('')
const parsedPatch = computed(() => (inspectText.value.trim() ? parsePatch(inspectText.value) : null))
const expandedHunk = ref<string | null>(null)

/** 解析过程中的问题：utils 层给 { key, params }，这里渲染成文案 */
const parsedProblems = computed<string[]>(() => {
  const problems = parsedPatch.value?.problems ?? []
  return problems.map((problem: PatchProblem) => t(`pages.unifiedDiff.${problem.key}`, problem.params ?? {}))
})

/** 返回差异块键。 */
function hunkKey(fileIndex: number, hunkIndex: number): string {
  return `${fileIndex}-${hunkIndex}`
}

/* -------------------------------------------------------------------------- */
/* Tab 4：反向                                                                 */
/* -------------------------------------------------------------------------- */

const reverseSource = ref('')
const reversedPatch = computed(() => (reverseSource.value.trim() ? reversePatch(reverseSource.value) : ''))

/* -------------------------------------------------------------------------- */
/* 文件读写                                                                    */
/* -------------------------------------------------------------------------- */

const loading = ref(false)

/**
 * 原生文件对话框的 filter。
 * 🔴 `|` 是 vue-i18n 的复数分隔符 —— 词条里不能出现裸竖线，
 *    所以拆成「描述 / 通配符」两条无竖线词条，这里用 `join('|')` 拼回。
 */
const openFilter = computed(() =>
  [
    t('pages.unifiedDiff.filterCodeLabel'),
    t('pages.unifiedDiff.filterCodePattern'),
    t('pages.unifiedDiff.filterAllLabel'),
    t('pages.unifiedDiff.filterAllPattern'),
  ].join('|'),
)

const saveFilter = computed(() =>
  [
    t('pages.unifiedDiff.filterPatchLabel'),
    t('pages.unifiedDiff.filterPatchPattern'),
    t('pages.unifiedDiff.filterPlainLabel'),
    t('pages.unifiedDiff.filterPlainPattern'),
    t('pages.unifiedDiff.filterAllLabel'),
    t('pages.unifiedDiff.filterAllPattern'),
  ].join('|'),
)

/** 打开到目标位置。 */
async function openInto(target: 'left' | 'right' | 'source' | 'patch' | 'inspect' | 'reverse'): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.unifiedDiff.notInHost'))
    return
  }
  loading.value = true
  try {
    const picked = await pickOpen({ title: t('pages.unifiedDiff.pickTitle'), filter: openFilter.value })
    const item = picked.canceled ? null : picked.items[0]
    if (!item) {
      return
    }
    const content = await readText(item)
    if (typeof content.text !== 'string') {
      ElMessage.error(t('pages.unifiedDiff.readFailed'))
      return
    }
    if (target === 'left') leftText.value = content.text
    else if (target === 'right') rightText.value = content.text
    else if (target === 'source') applySource.value = content.text
    else if (target === 'patch') applyPatchText.value = content.text
    else if (target === 'inspect') inspectText.value = content.text
    else reverseSource.value = content.text
    ElMessage.success(t('pages.unifiedDiff.loaded', {
      file: item.path.split(/[\\/]/).pop() ?? '',
      encoding: content.encoding,
    }))
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : t('pages.unifiedDiff.readError'))
  } finally {
    loading.value = false
  }
}

/** 保存文本。 */
async function saveText(text: string, defaultName: string): Promise<void> {
  if (!text) {
    ElMessage.warning(t('pages.unifiedDiff.emptyContent'))
    return
  }
  if (!fileBridgeAvailable.value) {
    await copyText(text, 'pages.unifiedDiff.labelContent')
    return
  }
  try {
    const target = await pickSave({
      title: t('pages.unifiedDiff.saveTitle'),
      filter: saveFilter.value,
      fileName: defaultName,
    })
    if (target.canceled || !target.item) {
      return
    }
    const result = await writeText(target.item, text)
    ElMessage.success(t('pages.unifiedDiff.saved', { size: result.length }))
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : t('pages.unifiedDiff.saveFailed'))
  }
}

/* -------------------------------------------------------------------------- */
/* 拖入                                                                        */
/* -------------------------------------------------------------------------- */

interface DragTargetEvent extends DragEvent {
  __target?: string
}

const dragTarget = ref<string | null>(null)

/** 响应拖拽超出事件。 */
function onDragOver(target: string, event: DragEvent): void {
  event.preventDefault()
  dragTarget.value = target
}

/** 响应丢弃事件。 */
async function onDrop(target: 'left' | 'right' | 'source' | 'patch' | 'inspect' | 'reverse', event: DragEvent): Promise<void> {
  event.preventDefault()
  dragTarget.value = null
  const file = (event as DragTargetEvent).dataTransfer?.files?.[0]
  if (!file) {
    return
  }
  const text = await file.text()
  if (target === 'left') leftText.value = text
  else if (target === 'right') rightText.value = text
  else if (target === 'source') applySource.value = text
  else if (target === 'patch') applyPatchText.value = text
  else if (target === 'inspect') inspectText.value = text
  else reverseSource.value = text
}

/* -------------------------------------------------------------------------- */
/* 示例                                                                        */
/* -------------------------------------------------------------------------- */

function loadDemoCreate(): void {
  leftText.value = DEMO_PATCH_SOURCE
  rightText.value = applyPatch(DEMO_PATCH_SOURCE, DEMO_PATCH_TEXT).output || ''
  ElMessage.success(t('pages.unifiedDiff.demoLoaded'))
}

/** 加载示例应用。 */
function loadDemoApply(): void {
  applySource.value = DEMO_PATCH_SOURCE
  applyPatchText.value = DEMO_PATCH_TEXT
}

/** 加载示例检查。 */
function loadDemoInspect(): void {
  inspectText.value = DEMO_PATCH_TEXT
}

/** 加载示例反转。 */
function loadDemoReverse(): void {
  reverseSource.value = DEMO_PATCH_TEXT
}

/** 清空标签页。 */
function clearTab(): void {
  if (activeTab.value === 'create') {
    leftText.value = ''
    rightText.value = ''
  } else if (activeTab.value === 'apply') {
    applySource.value = ''
    applyPatchText.value = ''
  } else if (activeTab.value === 'inspect') {
    inspectText.value = ''
  } else {
    reverseSource.value = ''
  }
}

/** 切换 Tab 时清掉上一页的展开状态，避免串味 */
watch(activeTab, () => {
  expandedHunk.value = null
})

/** 偏移量带符号（+3 / -2） */
function offsetText(offset: number): string {
  return offset > 0 ? `+${offset}` : `${offset}`
}
</script>

<template>
  <div class="unified-diff">
    <el-card shadow="never" class="toolbar">
      <el-tabs v-model="activeTab" class="tool-tabs">
        <el-tab-pane :label="t('pages.unifiedDiff.tabCreate')" name="create" />
        <el-tab-pane :label="t('pages.unifiedDiff.tabApply')" name="apply" />
        <el-tab-pane :label="t('pages.unifiedDiff.tabInspect')" name="inspect" />
        <el-tab-pane :label="t('pages.unifiedDiff.labelReverse')" name="reverse" />
      </el-tabs>
      <div class="toolbar-actions">
        <el-button text size="small" :icon="Document" @click="activeTab === 'create' ? loadDemoCreate() : activeTab === 'apply' ? loadDemoApply() : activeTab === 'inspect' ? loadDemoInspect() : loadDemoReverse()">{{ t('pages.unifiedDiff.loadDemo') }}</el-button>
        <el-button text size="small" :icon="Delete" @click="clearTab">{{ t('pages.unifiedDiff.clear') }}</el-button>
      </div>
    </el-card>

    <!-- ───────────────────────── 生成补丁 ───────────────────────── -->
    <template v-if="activeTab === 'create'">
      <el-card shadow="never" class="options">
        <div class="option-row">
          <span class="field-label">{{ t('pages.unifiedDiff.oldFile') }}</span>
          <el-input v-model="oldPath" class="w-200" size="small" placeholder="a/file.txt" />
          <span class="field-label">{{ t('pages.unifiedDiff.newFile') }}</span>
          <el-input v-model="newPath" class="w-200" size="small" placeholder="b/file.txt" />
          <span class="field-label">{{ t('pages.unifiedDiff.contextLines') }}</span>
          <el-input-number v-model="contextLines" :min="0" :max="20" size="small" controls-position="right" class="w-100" />
          <el-checkbox v-model="gitStyleHeader" size="small">{{ t('pages.unifiedDiff.gitHeader') }}</el-checkbox>
        </div>
      </el-card>

      <div class="split">
        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'left' }" @dragover="onDragOver('left', $event)" @dragleave="dragTarget = null" @drop="onDrop('left', $event)">
          <template #header>
            <div class="pane-head">
              <span>{{ t('pages.unifiedDiff.originalPane') }}</span>
              <div class="pane-actions">
                <el-button text size="small" :icon="FolderOpened" @click="openInto('left')">{{ t('pages.unifiedDiff.openFile') }}</el-button>
              </div>
            </div>
          </template>
          <el-input v-model="leftText" type="textarea" :rows="16" resize="none" :placeholder="t('pages.unifiedDiff.applyPlaceholder')" class="mono" />
        </el-card>

        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'right' }" @dragover="onDragOver('right', $event)" @dragleave="dragTarget = null" @drop="onDrop('right', $event)">
          <template #header>
            <div class="pane-head">
              <span>{{ t('pages.unifiedDiff.revisedPane') }}</span>
              <div class="pane-actions">
                <el-button text size="small" :icon="FolderOpened" @click="openInto('right')">{{ t('pages.unifiedDiff.openFile') }}</el-button>
              </div>
            </div>
          </template>
          <el-input v-model="rightText" type="textarea" :rows="16" resize="none" :placeholder="t('pages.unifiedDiff.revisedPlaceholder')" class="mono" />
        </el-card>
      </div>

      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="pane-head">
            <span>{{ t('pages.unifiedDiff.standardDiff') }}</span>
            <div class="pane-actions">
              <span v-if="generatedSummary" class="stat-text">
                {{ t('pages.unifiedDiff.statsSections', { count: generatedSummary.hunks }) }} · <span class="c-add">+{{ generatedSummary.additions }}</span> / <span class="c-del">-{{ generatedSummary.deletions }}</span>
              </span>
              <el-button text size="small" :disabled="!generatedPatch" :icon="CopyDocument" @click="copyText(generatedPatch, 'pages.unifiedDiff.labelPatch')">{{ t('pages.unifiedDiff.copy') }}</el-button>
              <el-button text size="small" :disabled="!generatedPatch" :icon="DocumentChecked" @click="saveText(generatedPatch, 'change.patch')">{{ t('pages.unifiedDiff.save') }}</el-button>
            </div>
          </div>
        </template>
        <pre v-if="generatedPatch" class="patch-view">{{ generatedPatch }}</pre>
        <el-empty v-else :description="t('pages.unifiedDiff.emptyCreate')" :image-size="60" />
      </el-card>
    </template>

    <!-- ───────────────────────── 应用补丁 ───────────────────────── -->
    <template v-else-if="activeTab === 'apply'">
      <el-card shadow="never" class="options">
        <div class="option-row">
          <span class="field-label">{{ t('pages.unifiedDiff.fuzz') }}</span>
          <el-input-number v-model="applyFuzz" :min="0" :max="2000" :step="10" size="small" controls-position="right" class="w-120" />
          <span class="field-hint">{{ t('pages.unifiedDiff.fuzzHint') }}</span>
          <el-checkbox v-model="applyIgnoreTrailing" size="small">{{ t('pages.unifiedDiff.ignoreTrailing') }}</el-checkbox>
        </div>
      </el-card>

      <div class="split">
        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'source' }" @dragover="onDragOver('source', $event)" @dragleave="dragTarget = null" @drop="onDrop('source', $event)">
          <template #header>
            <div class="pane-head">
              <span>{{ t('pages.unifiedDiff.applySourcePane') }}</span>
              <el-button text size="small" :icon="FolderOpened" @click="openInto('source')">{{ t('pages.unifiedDiff.openFile') }}</el-button>
            </div>
          </template>
          <el-input v-model="applySource" type="textarea" :rows="14" resize="none" :placeholder="t('pages.unifiedDiff.applyPlaceholder')" class="mono" />
        </el-card>

        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'patch' }" @dragover="onDragOver('patch', $event)" @dragleave="dragTarget = null" @drop="onDrop('patch', $event)">
          <template #header>
            <div class="pane-head">
              <span>{{ t('pages.unifiedDiff.patchPane') }}</span>
              <el-button text size="small" :icon="FolderOpened" @click="openInto('patch')">{{ t('pages.unifiedDiff.openFile') }}</el-button>
            </div>
          </template>
          <el-input v-model="applyPatchText" type="textarea" :rows="14" resize="none" :placeholder="t('pages.unifiedDiff.patchPlaceholder')" class="mono" />
        </el-card>
      </div>

      <el-card v-if="applyResult" shadow="never" class="result-card" :class="applyResult.ok ? 'ok' : 'fail'">
        <template #header>
          <div class="pane-head">
            <div class="verdict">
              <el-icon :class="applyResult.ok ? 'c-add' : 'c-del'"><span>{{ applyResult.ok ? '✔' : '✖' }}</span></el-icon>
              <span v-if="applyResult.ok" class="verdict-text">{{ t('pages.unifiedDiff.verdictOk', { applied: applyResult.applied, total: applyResult.total }) }}</span>
              <span v-else class="verdict-text">{{ t('pages.unifiedDiff.verdictFail', { applied: applyResult.applied, total: applyResult.total }) }}</span>
            </div>
            <div class="pane-actions">
              <el-button v-if="applyResult.ok" text size="small" @click="useApplyResult">{{ t('pages.unifiedDiff.useResult') }}</el-button>
              <el-button v-if="applyResult.ok" text size="small" :icon="CopyDocument" @click="copyText(applyResult.output, 'pages.unifiedDiff.labelResult')">{{ t('pages.unifiedDiff.copyResult') }}</el-button>
              <el-button v-if="applyResult.ok" text size="small" :icon="DocumentChecked" @click="saveText(applyResult.output, 'applied.txt')">{{ t('pages.unifiedDiff.saveResult') }}</el-button>
            </div>
          </div>
        </template>

        <div v-if="!applyResult.ok" class="error-box">{{ applyErrorText }}</div>

        <template v-else>
          <div v-if="applyResult.placements.some((item) => item.offset !== 0)" class="offset-box">
            <span class="offset-title">{{ t('pages.unifiedDiff.offsetTitle') }}</span>
            <span v-for="item in applyResult.placements.filter((p) => p.offset !== 0)" :key="item.hunk" class="offset-tag">
              {{ t('pages.unifiedDiff.offsetItem', { hunk: item.hunk, expected: item.expectedLine, actual: item.actualLine, offset: offsetText(item.offset) }) }}
            </span>
          </div>
          <div class="result-view yd-zebra">
            <div v-for="(line, index) in applyDiffView" :key="index" class="result-line" :class="line.status">
              <span class="result-no">{{ line.no ?? '—' }}</span>
              <span class="result-marker">{{ line.status === 'added' ? '+' : line.status === 'removed' ? '-' : ' ' }}</span>
              <span class="result-text">{{ line.text }}</span>
            </div>
          </div>
        </template>
      </el-card>
    </template>

    <!-- ───────────────────────── 解析补丁 ───────────────────────── -->
    <template v-else-if="activeTab === 'inspect'">
      <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'inspect' }" @dragover="onDragOver('inspect', $event)" @dragleave="dragTarget = null" @drop="onDrop('inspect', $event)">
        <template #header>
          <div class="pane-head">
            <span>{{ t('pages.unifiedDiff.inspectPane') }}</span>
            <el-button text size="small" :icon="FolderOpened" @click="openInto('inspect')">{{ t('pages.unifiedDiff.openFile') }}</el-button>
          </div>
        </template>
        <el-input v-model="inspectText" type="textarea" :rows="10" resize="none" :placeholder="t('pages.unifiedDiff.inspectPlaceholder')" class="mono" />
      </el-card>

      <el-card v-if="parsedPatch" shadow="never" class="result-card">
        <template #header>
          <div class="pane-head">
            <span>
              {{ t('pages.unifiedDiff.statsFiles', { count: parsedPatch.stats.files }) }} · {{ t('pages.unifiedDiff.statsHunks', { count: parsedPatch.stats.hunks }) }} ·
              <span class="c-add">+{{ parsedPatch.stats.additions }}</span> / <span class="c-del">-{{ parsedPatch.stats.deletions }}</span>
            </span>
            <el-button text size="small" :icon="CopyDocument" @click="copyText(JSON.stringify(parsedPatch.files, null, 2), 'pages.unifiedDiff.labelStructure')">{{ t('pages.unifiedDiff.copyStructure') }}</el-button>
          </div>
        </template>

        <el-alert v-if="parsedProblems.length" type="warning" :closable="false" class="problems">
          <div v-for="(problem, index) in parsedProblems" :key="index" class="problem-line">{{ problem }}</div>
        </el-alert>

        <div v-for="(file, fileIndex) in parsedPatch.files" :key="fileIndex" class="file-block">
          <div class="file-head">
            <span class="file-old">{{ file.oldPath || t('pages.unifiedDiff.unnamed') }}</span>
            <span class="file-arrow">→</span>
            <span class="file-new">{{ file.newPath || t('pages.unifiedDiff.unnamed') }}</span>
            <span class="file-count">{{ t('pages.unifiedDiff.statsHunks', { count: file.hunks.length }) }}</span>
          </div>
          <el-collapse v-model="expandedHunk" class="hunk-collapse">
            <el-collapse-item
              v-for="(hunk, hunkIndex) in file.hunks"
              :key="hunkIndex"
              :name="hunkKey(fileIndex, hunkIndex)"
            >
              <template #title>
                <span class="hunk-title">
                  <code>@@ -{{ hunk.oldStart }},{{ hunk.oldCount }} +{{ hunk.newStart }},{{ hunk.newCount }} @@</code>
                  <span v-if="hunk.section" class="hunk-section">{{ hunk.section }}</span>
                  <span class="hunk-stats">
                    <span class="c-add">+{{ hunk.lines.filter((l) => l.kind === '+').length }}</span>
                    <span class="c-del">-{{ hunk.lines.filter((l) => l.kind === '-').length }}</span>
                  </span>
                </span>
              </template>
              <pre class="patch-view small"><span
                v-for="(line, lineIndex) in hunk.lines"
                :key="lineIndex"
                class="patch-line"
                :class="line.kind === '+' ? 'add' : line.kind === '-' ? 'del' : 'ctx'"
              >{{ line.kind }}{{ line.text }}
</span></pre>
            </el-collapse-item>
          </el-collapse>
        </div>
      </el-card>
    </template>

    <!-- ───────────────────────── 反向补丁 ───────────────────────── -->
    <template v-else>
      <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'reverse' }" @dragover="onDragOver('reverse', $event)" @dragleave="dragTarget = null" @drop="onDrop('reverse', $event)">
        <template #header>
          <div class="pane-head">
            <span>{{ t('pages.unifiedDiff.reversePane') }}</span>
            <el-button text size="small" :icon="FolderOpened" @click="openInto('reverse')">{{ t('pages.unifiedDiff.openFile') }}</el-button>
          </div>
        </template>
        <el-input v-model="reverseSource" type="textarea" :rows="10" resize="none" :placeholder="t('pages.unifiedDiff.reversePlaceholder')" class="mono" />
      </el-card>

      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="pane-head">
            <span>{{ t('pages.unifiedDiff.reverseTitle') }}</span>
            <div class="pane-actions">
              <el-button text size="small" :disabled="!reversedPatch" :icon="CopyDocument" @click="copyText(reversedPatch, 'pages.unifiedDiff.labelReverse')">{{ t('pages.unifiedDiff.copy') }}</el-button>
              <el-button text size="small" :disabled="!reversedPatch" :icon="DocumentChecked" @click="saveText(reversedPatch, 'revert.patch')">{{ t('pages.unifiedDiff.save') }}</el-button>
            </div>
          </div>
        </template>
        <pre v-if="reversedPatch" class="patch-view">{{ reversedPatch }}</pre>
        <el-empty v-else :description="t('pages.unifiedDiff.emptyReverse')" :image-size="60" />
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.unified-diff {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.toolbar {
  flex-shrink: 0;
  display: flex;
  align-items: center;

  :deep(.el-card__body) {
    display: flex;
    align-items: center;
    padding: 4px 16px;
    width: 100%;
  }
}

.tool-tabs {
  flex: 1;

  :deep(.el-tabs__header) {
    margin: 0;
  }
}

.toolbar-actions {
  display: flex;
  gap: 4px;
  flex-shrink: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.field-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.w-100 {
  width: 100px;
}

.w-120 {
  width: 120px;
}

.w-200 {
  width: 200px;
}

.split {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  min-height: 0;
}

.pane {
  min-height: 0;
  transition: border-color 0.15s;

  :deep(.el-card__header) {
    padding: 8px 14px;
  }

  :deep(.el-card__body) {
    padding: 10px 14px;
  }

  &.dragging {
    border-color: var(--el-color-primary);
    box-shadow: 0 0 0 2px var(--el-color-primary-light-7);
  }
}

.pane-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 6px;
  font-weight: 400;
}

.stat-text {
  font-size: var(--yd-font-xs);
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.mono :deep(textarea) {
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
}

.result-card {
  flex-shrink: 0;

  :deep(.el-card__header) {
    padding: 8px 14px;
  }

  :deep(.el-card__body) {
    padding: 0;
  }

  &.ok {
    border-color: var(--el-color-success-light-5);
  }

  &.fail {
    border-color: var(--el-color-danger-light-5);
  }
}

.patch-view {
  margin: 0;
  padding: 12px 16px;
  max-height: 420px;
  overflow: auto;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: var(--yd-font-xs);
  line-height: 1.65;
  white-space: pre;
  color: var(--el-text-color-regular);
  background: var(--el-fill-color-lighter);

  &.small {
    padding: 8px 12px;
    max-height: 360px;
  }
}

.patch-line {
  display: block;

  &.add {
    color: var(--el-color-success);
    background: var(--el-color-success-light-9);
  }

  &.del {
    color: var(--el-color-danger);
    background: var(--el-color-danger-light-9);
  }

  &.ctx {
    color: var(--el-text-color-secondary);
  }
}

.c-add {
  color: var(--el-color-success);
}

.c-del {
  color: var(--el-color-danger);
}

.verdict {
  display: flex;
  align-items: center;
  gap: 8px;
}

.verdict-text {
  font-size: var(--yd-font-xs);
}

.error-box {
  margin: 12px 16px;
  padding: 10px 14px;
  border-radius: 6px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-color-danger);
  background: var(--el-color-danger-light-9);
  border-left: 3px solid var(--el-color-danger);
}

.offset-box {
  margin: 10px 16px 0;
  padding: 8px 12px;
  border-radius: 6px;
  font-size: var(--yd-font-xs);
  color: var(--el-color-warning);
  background: var(--el-color-warning-light-9);
}

.offset-title {
  display: block;
  margin-bottom: 4px;
}

.offset-tag {
  display: inline-block;
  margin-right: 10px;
  font-variant-numeric: tabular-nums;
}

.result-view {
  max-height: 400px;
  overflow: auto;
  padding: 8px 0;
}

.result-line {
  display: flex;
  gap: 8px;
  padding: 1px 16px;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  white-space: pre;

  &.added {
    background: var(--el-color-success-light-9);
    color: var(--el-color-success);
  }

  &.removed {
    background: var(--el-color-danger-light-9);
    color: var(--el-color-danger);
  }
}

.result-no {
  width: 40px;
  flex-shrink: 0;
  text-align: right;
  color: var(--el-text-color-placeholder);
  font-variant-numeric: tabular-nums;
}

.result-marker {
  width: 10px;
  flex-shrink: 0;
}

.result-text {
  flex: 1;
  min-width: 0;
}

.problems {
  margin: 10px 16px;
}

.problem-line {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.file-block {
  padding: 10px 16px 14px;

  & + & {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.file-head {
  display: flex;
  align-items: center;
  gap: 8px;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: var(--yd-font-xs);
}

.file-old {
  color: var(--el-color-danger);
}

.file-new {
  color: var(--el-color-success);
}

.file-arrow {
  color: var(--el-text-color-placeholder);
}

.file-count {
  margin-left: auto;
  color: var(--el-text-color-secondary);
}

.hunk-collapse {
  margin-top: 6px;
  border-top: none;

  :deep(.el-collapse-item__header) {
    height: 32px;
    line-height: 32px;
    border-bottom: none;
  }

  :deep(.el-collapse-item__wrap) {
    border-bottom: none;
  }
}

.hunk-title {
  display: flex;
  align-items: center;
  gap: 10px;
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: var(--yd-font-xs);

  code {
    color: var(--el-color-primary);
  }
}

.hunk-section {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hunk-stats {
  display: flex;
  gap: 8px;
  margin-left: auto;
  padding-right: 10px;
  font-variant-numeric: tabular-nums;
}
</style>
