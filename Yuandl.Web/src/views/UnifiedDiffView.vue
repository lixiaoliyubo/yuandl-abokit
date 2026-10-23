<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  applyPatch,
  createPatch,
  DEMO_PATCH_SOURCE,
  DEMO_PATCH_TEXT,
  parsePatch,
  reversePatch,
  summarizePatch,
  type ApplyResult,
} from '@/utils/patch'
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

const activeTab = ref<TabKey>('create')
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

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

async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    ElMessage.warning('没有可复制的内容')
    return
  }
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success(`已复制${label}`)
  } catch {
    ElMessage.error('复制失败，请手动选中复制')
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

function useApplyResult(): void {
  const result = applyResult.value
  if (!result || !result.ok) {
    ElMessage.warning('补丁未成功应用，无法回填')
    return
  }
  applySource.value = result.output
  ElMessage.success('已用结果覆盖原文，可继续叠加下一个补丁')
}

/* -------------------------------------------------------------------------- */
/* Tab 3：解析                                                                 */
/* -------------------------------------------------------------------------- */

const inspectText = ref('')
const parsedPatch = computed(() => (inspectText.value.trim() ? parsePatch(inspectText.value) : null))
const expandedHunk = ref<string | null>(null)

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

const TEXT_FILTER = '文本与代码|*.txt;*.md;*.json;*.js;*.ts;*.vue;*.cs;*.java;*.py;*.sql;*.yml;*.yaml;*.xml;*.html;*.css;*.scss;*.patch;*.diff;*.log|全部文件|*.*'

async function openInto(target: 'left' | 'right' | 'source' | 'patch' | 'inspect' | 'reverse'): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中运行，请直接拖入或粘贴文本')
    return
  }
  loading.value = true
  try {
    const picked = await hostApi.file.pickOpen({ title: '选择文本文件', filter: TEXT_FILTER })
    const path = picked.canceled ? null : picked.paths[0]
    if (!path) {
      return
    }
    const content = await hostApi.file.readText(path)
    if (typeof content.text !== 'string') {
      ElMessage.error('读取失败')
      return
    }
    if (target === 'left') leftText.value = content.text
    else if (target === 'right') rightText.value = content.text
    else if (target === 'source') applySource.value = content.text
    else if (target === 'patch') applyPatchText.value = content.text
    else if (target === 'inspect') inspectText.value = content.text
    else reverseSource.value = content.text
    ElMessage.success(`已载入 ${path.split(/[\\/]/).pop() ?? ''}（${content.encoding}）`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : '读取文件失败')
  } finally {
    loading.value = false
  }
}

async function saveText(text: string, defaultName: string): Promise<void> {
  if (!text) {
    ElMessage.warning('内容为空')
    return
  }
  if (!fileBridgeAvailable.value) {
    await copyText(text, '内容')
    return
  }
  try {
    const target = await hostApi.file.pickSave({
      title: '保存补丁',
      filter: '补丁文件|*.patch;*.diff|文本文件|*.txt|全部文件|*.*',
      fileName: defaultName,
    })
    if (target.canceled || !target.path) {
      return
    }
    const result = await hostApi.file.writeText(target.path, text)
    ElMessage.success(`已保存（${result.length} 字节）`)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : '保存失败')
  }
}

/* -------------------------------------------------------------------------- */
/* 拖入                                                                        */
/* -------------------------------------------------------------------------- */

interface DragTargetEvent extends DragEvent {
  __target?: string
}

const dragTarget = ref<string | null>(null)

function onDragOver(target: string, event: DragEvent): void {
  event.preventDefault()
  dragTarget.value = target
}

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
  ElMessage.success('已载入示例（右侧为补丁应用后的结果）')
}

function loadDemoApply(): void {
  applySource.value = DEMO_PATCH_SOURCE
  applyPatchText.value = DEMO_PATCH_TEXT
}

function loadDemoInspect(): void {
  inspectText.value = DEMO_PATCH_TEXT
}

function loadDemoReverse(): void {
  reverseSource.value = DEMO_PATCH_TEXT
}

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
</script>

<template>
  <div class="unified-diff">
    <el-card shadow="never" class="toolbar">
      <el-tabs v-model="activeTab" class="tool-tabs">
        <el-tab-pane label="生成补丁" name="create" />
        <el-tab-pane label="应用补丁" name="apply" />
        <el-tab-pane label="解析补丁" name="inspect" />
        <el-tab-pane label="反向补丁" name="reverse" />
      </el-tabs>
      <div class="toolbar-actions">
        <el-button text size="small" @click="activeTab === 'create' ? loadDemoCreate() : activeTab === 'apply' ? loadDemoApply() : activeTab === 'inspect' ? loadDemoInspect() : loadDemoReverse()">载入示例</el-button>
        <el-button text size="small" @click="clearTab">清空</el-button>
      </div>
    </el-card>

    <!-- ───────────────────────── 生成补丁 ───────────────────────── -->
    <template v-if="activeTab === 'create'">
      <el-card shadow="never" class="options">
        <div class="option-row">
          <span class="field-label">旧文件</span>
          <el-input v-model="oldPath" class="w-200" size="small" placeholder="a/file.txt" />
          <span class="field-label">新文件</span>
          <el-input v-model="newPath" class="w-200" size="small" placeholder="b/file.txt" />
          <span class="field-label">上下文</span>
          <el-input-number v-model="contextLines" :min="0" :max="20" size="small" controls-position="right" class="w-100" />
          <el-checkbox v-model="gitStyleHeader" size="small">加 diff --git 头</el-checkbox>
        </div>
      </el-card>

      <div class="split">
        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'left' }" @dragover="onDragOver('left', $event)" @dragleave="dragTarget = null" @drop="onDrop('left', $event)">
          <template #header>
            <div class="pane-head">
              <span>原文</span>
              <div class="pane-actions">
                <el-button text size="small" @click="openInto('left')">打开</el-button>
              </div>
            </div>
          </template>
          <el-input v-model="leftText" type="textarea" :rows="16" resize="none" placeholder="粘贴原文，或把文件拖到这里" class="mono" />
        </el-card>

        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'right' }" @dragover="onDragOver('right', $event)" @dragleave="dragTarget = null" @drop="onDrop('right', $event)">
          <template #header>
            <div class="pane-head">
              <span>新文</span>
              <div class="pane-actions">
                <el-button text size="small" @click="openInto('right')">打开</el-button>
              </div>
            </div>
          </template>
          <el-input v-model="rightText" type="textarea" :rows="16" resize="none" placeholder="粘贴修改后的文本，或把文件拖到这里" class="mono" />
        </el-card>
      </div>

      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="pane-head">
            <span>标准 unified diff</span>
            <div class="pane-actions">
              <span v-if="generatedSummary" class="stat-text">
                {{ generatedSummary.hunks }} 段 · <span class="c-add">+{{ generatedSummary.additions }}</span> / <span class="c-del">-{{ generatedSummary.deletions }}</span>
              </span>
              <el-button text size="small" :disabled="!generatedPatch" @click="copyText(generatedPatch, '补丁')">复制</el-button>
              <el-button text size="small" :disabled="!generatedPatch" @click="saveText(generatedPatch, 'change.patch')">保存</el-button>
            </div>
          </div>
        </template>
        <pre v-if="generatedPatch" class="patch-view">{{ generatedPatch }}</pre>
        <el-empty v-else description="两侧都填上内容后自动生成" :image-size="60" />
      </el-card>
    </template>

    <!-- ───────────────────────── 应用补丁 ───────────────────────── -->
    <template v-else-if="activeTab === 'apply'">
      <el-card shadow="never" class="options">
        <div class="option-row">
          <span class="field-label">模糊定位</span>
          <el-input-number v-model="applyFuzz" :min="0" :max="2000" :step="10" size="small" controls-position="right" class="w-120" />
          <span class="field-hint">行号对不上时上下搜索的最大行数，0 = 严格按行号</span>
          <el-checkbox v-model="applyIgnoreTrailing" size="small">忽略行尾空白</el-checkbox>
        </div>
      </el-card>

      <div class="split">
        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'source' }" @dragover="onDragOver('source', $event)" @dragleave="dragTarget = null" @drop="onDrop('source', $event)">
          <template #header>
            <div class="pane-head">
              <span>待打补丁的原文</span>
              <el-button text size="small" @click="openInto('source')">打开</el-button>
            </div>
          </template>
          <el-input v-model="applySource" type="textarea" :rows="14" resize="none" placeholder="粘贴原文，或把文件拖到这里" class="mono" />
        </el-card>

        <el-card shadow="never" class="pane" :class="{ dragging: dragTarget === 'patch' }" @dragover="onDragOver('patch', $event)" @dragleave="dragTarget = null" @drop="onDrop('patch', $event)">
          <template #header>
            <div class="pane-head">
              <span>补丁内容</span>
              <el-button text size="small" @click="openInto('patch')">打开</el-button>
            </div>
          </template>
          <el-input v-model="applyPatchText" type="textarea" :rows="14" resize="none" placeholder="粘贴 unified diff（含 @@ 段落头），或把 .patch 文件拖到这里" class="mono" />
        </el-card>
      </div>

      <el-card v-if="applyResult" shadow="never" class="result-card" :class="applyResult.ok ? 'ok' : 'fail'">
        <template #header>
          <div class="pane-head">
            <div class="verdict">
              <el-icon :class="applyResult.ok ? 'c-add' : 'c-del'"><span>{{ applyResult.ok ? '✔' : '✖' }}</span></el-icon>
              <span v-if="applyResult.ok" class="verdict-text">补丁已成功应用 · {{ applyResult.applied }}/{{ applyResult.total }} 个 hunk</span>
              <span v-else class="verdict-text">补丁无法应用（已成功定位 {{ applyResult.applied }}/{{ applyResult.total }} 个 hunk）</span>
            </div>
            <div class="pane-actions">
              <el-button v-if="applyResult.ok" text size="small" @click="useApplyResult">用结果覆盖原文</el-button>
              <el-button v-if="applyResult.ok" text size="small" @click="copyText(applyResult.output, '应用结果')">复制结果</el-button>
              <el-button v-if="applyResult.ok" text size="small" @click="saveText(applyResult.output, 'applied.txt')">保存结果</el-button>
            </div>
          </div>
        </template>

        <div v-if="!applyResult.ok" class="error-box">{{ applyResult.error }}</div>

        <template v-else>
          <div v-if="applyResult.placements.some((item) => item.offset !== 0)" class="offset-box">
            <span class="offset-title">有 hunk 发生了偏移（原文行号与补丁不一致，已模糊定位）：</span>
            <span v-for="item in applyResult.placements.filter((p) => p.offset !== 0)" :key="item.hunk" class="offset-tag">
              #{{ item.hunk }} 期望第 {{ item.expectedLine }} 行 → 实际第 {{ item.actualLine }} 行（{{ item.offset > 0 ? '+' : '' }}{{ item.offset }}）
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
            <span>补丁文本</span>
            <el-button text size="small" @click="openInto('inspect')">打开</el-button>
          </div>
        </template>
        <el-input v-model="inspectText" type="textarea" :rows="10" resize="none" placeholder="粘贴任意 unified diff / git diff 文本，或把文件拖到这里" class="mono" />
      </el-card>

      <el-card v-if="parsedPatch" shadow="never" class="result-card">
        <template #header>
          <div class="pane-head">
            <span>
              {{ parsedPatch.stats.files }} 个文件 · {{ parsedPatch.stats.hunks }} 个 hunk ·
              <span class="c-add">+{{ parsedPatch.stats.additions }}</span> / <span class="c-del">-{{ parsedPatch.stats.deletions }}</span>
            </span>
            <el-button text size="small" @click="copyText(JSON.stringify(parsedPatch.files, null, 2), '结构 JSON')">复制结构 JSON</el-button>
          </div>
        </template>

        <el-alert v-if="parsedPatch.problems.length" type="warning" :closable="false" class="problems">
          <div v-for="(problem, index) in parsedPatch.problems" :key="index" class="problem-line">{{ problem }}</div>
        </el-alert>

        <div v-for="(file, fileIndex) in parsedPatch.files" :key="fileIndex" class="file-block">
          <div class="file-head">
            <span class="file-old">{{ file.oldPath || '(未命名)' }}</span>
            <span class="file-arrow">→</span>
            <span class="file-new">{{ file.newPath || '(未命名)' }}</span>
            <span class="file-count">{{ file.hunks.length }} 个 hunk</span>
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
            <span>原补丁</span>
            <el-button text size="small" @click="openInto('reverse')">打开</el-button>
          </div>
        </template>
        <el-input v-model="reverseSource" type="textarea" :rows="10" resize="none" placeholder="粘贴要撤销的补丁" class="mono" />
      </el-card>

      <el-card shadow="never" class="result-card">
        <template #header>
          <div class="pane-head">
            <span>反向补丁（可直接用于撤销）</span>
            <div class="pane-actions">
              <el-button text size="small" :disabled="!reversedPatch" @click="copyText(reversedPatch, '反向补丁')">复制</el-button>
              <el-button text size="small" :disabled="!reversedPatch" @click="saveText(reversedPatch, 'revert.patch')">保存</el-button>
            </div>
          </div>
        </template>
        <pre v-if="reversedPatch" class="patch-view">{{ reversedPatch }}</pre>
        <el-empty v-else description="粘贴补丁后自动反转" :image-size="60" />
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
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: 12px;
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
  font-size: 13px;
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
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-secondary);
}

.mono :deep(textarea) {
  font-family: var(--yd-font-mono, Consolas, Monaco, 'Courier New', monospace);
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 13px;
}

.error-box {
  margin: 12px 16px;
  padding: 10px 14px;
  border-radius: 6px;
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-color-danger);
  background: var(--el-color-danger-light-9);
  border-left: 3px solid var(--el-color-danger);
}

.offset-box {
  margin: 10px 16px 0;
  padding: 8px 12px;
  border-radius: 6px;
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 12px;

  code {
    color: var(--el-color-primary);
  }
}

.hunk-section {
  font-size: 12px;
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
