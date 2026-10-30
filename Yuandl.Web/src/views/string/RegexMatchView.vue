<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage, ElInput } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { parseRegexPattern, generateCode, findAllMatches, buildRegexFlags, COMMON_PATTERNS, type RegexTreeNode } from '@/utils/regexMatch'
import { MagicStick, RefreshLeft } from '@element-plus/icons-vue'
defineOptions({ name: "string-regex" });

/**
 * 正则表达式匹配
 * ----------------------------------------------------------------------------
 *
 * - 输入正则 → 左侧语法树（`parseRegexPattern`）
 * - 输入文本 → 匹配高亮 + 底部结果表
 * - 查找 / 替换两种模式；生成代码（8 语言）；常用正则（18 条）
 *
 * ⚠️ 这里用 JS RegExp 而非 .NET Regex，两者语法有差异（如 .NET 的 `(?<name>)` 命名组、
 *    `\d` 的 Unicode 语义等），遇到 JS 不支持的语法会报"正则无效"。
 *    语法树解析与代码生成不受影响（纯字符串转录）。
 */

const { t } = useI18n()

type Mode = 'search' | 'replace'

const regexExpression = ref('')
const replaceString = ref('')
const mode = ref<Mode>('search')
const ignoreCase = ref(false)
const singleline = ref(false)
const multiline = ref(false)
const compiled = ref(false)
const explicitCapture = ref(false)

const matchText = ref('')
const resultText = ref('')

const generatedCode = ref('')
const codeDialogVisible = ref(false)
const codeLang = ref('')

const options = computed(() => ({ ignoreCase: ignoreCase.value, singleline: singleline.value, multiline: multiline.value }))

const tree = computed<RegexTreeNode[]>(() => {
  if (!regexExpression.value) return []
  try {
    return [parseRegexPattern(regexExpression.value)]
  } catch {
    return []
  }
})

/**
 * 语法树 → el-tree 需要的 { label, children }，保留 StartIndex/EndIndex 供点击选中用。
 *
 * 🔴 节点自带的是**语义 id**（`Kind`，与语言无关），显示文案在这里翻译。
 */
function toTreeData(nodes: RegexTreeNode[]): unknown[] {
  return nodes.map((n) => ({
    label: t(`pages.regexMatch.tree.${n.Kind}`, n.Params ?? {}),
    text: n.Text,
    startIndex: n.StartIndex,
    endIndex: n.EndIndex,
    children: toTreeData(n.Children),
  }))
}

const treeData = computed(() => toTreeData(tree.value))

const regexInputRef = ref<InstanceType<typeof ElInput>>()

/** 点击语法树节点 → 选中正则输入框里对应的 [StartIndex, EndIndex) 片段 */
function onNodeClick(data: { startIndex?: number; endIndex?: number }): void {
  const start = data?.startIndex
  const end = data?.endIndex
  if (start === undefined || end === undefined || end < start) return

  const textarea = regexInputRef.value?.$el?.querySelector('textarea')
  if (!textarea) return

  const value = regexExpression.value
  const safeStart = Math.min(Math.max(start, 0), value.length)
  const safeEnd = Math.min(Math.max(end, 0), value.length)
  if (safeStart >= safeEnd && value.length > 0) return

  textarea.focus()
  textarea.setSelectionRange(safeStart, safeEnd)
}

const matches = computed(() => {
  if (!regexExpression.value || !matchText.value) return []
  try {
    return findAllMatches(matchText.value, regexExpression.value, options.value)
  } catch {
    return []
  }
})

/** 匹配高亮 HTML（匹配片段包 <mark>，其余转义） */
const highlightedHtml = computed(() => {
  if (!regexExpression.value || !matchText.value) return escapeHtml(matchText.value)
  let flags: string
  try {
    flags = buildRegexFlags(options.value)
    new RegExp(regexExpression.value, flags) // 校验合法性
  } catch {
    return escapeHtml(matchText.value)
  }
  try {
    const re = new RegExp(regexExpression.value, `${flags}g`)
    let html = ''
    let lastIndex = 0
    let m: RegExpExecArray | null
    while ((m = re.exec(matchText.value)) !== null) {
      html += escapeHtml(matchText.value.slice(lastIndex, m.index))
      html += `<mark>${escapeHtml(m[0])}</mark>`
      lastIndex = m.index + m[0].length
      if (m[0] === '') re.lastIndex++
    }
    html += escapeHtml(matchText.value.slice(lastIndex))
    return html
  } catch {
    return escapeHtml(matchText.value)
  }
})

/** 转义 HTML。 */
function escapeHtml(s: string): string {
  return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
}

/** 匹配结果表：每个匹配一行，展开显示所有 group */
const resultRows = computed(() =>
  matches.value.map((m) => ({
    matchedText: m.groups[0]?.value ?? '',
    groups: m.groups.map((g, i) => ({ name: `$${i}`, value: g.value })),
  })),
)

/** 响应正则输入事件。 */
function onRegexInput(): void {
  resultText.value = ''
}

/** 执行匹配。 */
function doMatch(): void {
  if (!regexExpression.value) {
    ElMessage.warning(t('pages.regexMatch.emptyRegex'))
    return
  }
  const list = matches.value
  if (list.length === 0) {
    ElMessage.info(t('pages.regexMatch.noMatch'))
    return
  }
  ElMessage.success(t(mode.value === 'search' ? 'pages.regexMatch.matchDone' : 'pages.regexMatch.replaceDone'))
}

/** 执行替换。 */
function doReplace(): void {
  if (!regexExpression.value) {
    ElMessage.warning(t('pages.regexMatch.emptyRegex'))
    return
  }
  try {
    const flags = buildRegexFlags(options.value)
    const re = new RegExp(regexExpression.value, `${flags}g`)
    // 支持 $n 反向引用（matchAll 的 m[0] 是整体、m[n] 是第 n 个捕获组）
    const ms = Array.from(matchText.value.matchAll(re))
    let text = matchText.value
    for (const m of ms) {
      const rep = replaceString.value.replace(/\$(\d+)/g, (_, g: string) => {
        const idx = Number(g)
        return m[idx] !== undefined ? String(m[idx]) : ''
      })
      text = text.replace(m[0], rep)
    }
    resultText.value = text
  } catch {
    ElMessage.error(t('pages.regexMatch.invalidRegex'))
  }
}

/** 执行重置。 */
function doReset(): void {
  resultText.value = ''
}

/** 响应生成代码事件。 */
function onGenerateCode(lang: string): void {
  if (!regexExpression.value) {
    ElMessage.warning(t('pages.regexMatch.emptyRegex'))
    return
  }
  codeLang.value = lang
  generatedCode.value = generateCode(regexExpression.value, matchText.value, lang)
  codeDialogVisible.value = true
}

/**
 * 「常用正则」下拉的标题词条 slug。
 *
 * 🔴 `COMMON_PATTERNS` 与 `RegexVizView` 共用，**不改动它**，
 *    所以这里用「下标 → slug」的映射把它的 label 换成词条 key。
 *    顺序必须与 `COMMON_PATTERNS` 一致（18 条）。
 */
const PRESET_SLUGS = [
  'chinese',
  'doubleByte',
  'blankLine',
  'email',
  'url',
  'phone',
  'qq',
  'zipCode',
  'idCard',
  'ipv4',
  'date',
  'positiveInt',
  'negativeInt',
  'integer',
  'nonNegativeInt',
  'nonPositiveInt',
  'positiveFloat',
  'negativeFloat',
] as const

const presets = computed(() =>
  COMMON_PATTERNS.map((p, i) => {
    const slug = PRESET_SLUGS[i]
    return { pattern: p.pattern, label: slug ? t(`pages.regexMatch.presets.${slug}`) : p.label }
  }),
)

/** 响应 Common 正则事件。 */
function onCommonRegex(pattern: string): void {
  regexExpression.value = pattern
}

watch(regexExpression, onRegexInput)

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { onLoad: (content) => { matchText.value = content } }
</script>

<template>
  <div class="regex-match" v-drop-load="dropLoad">
    <el-card shadow="never" class="toolbar">
      <div class="option-row">
        <el-checkbox v-model="ignoreCase">{{ t('pages.regexMatch.ignoreCase') }}</el-checkbox>
        <el-checkbox v-model="singleline">{{ t('pages.regexMatch.singleline') }}</el-checkbox>
        <el-checkbox v-model="multiline">{{ t('pages.regexMatch.multiline') }}</el-checkbox>
        <el-checkbox v-model="compiled">{{ t('pages.regexMatch.compiled') }}</el-checkbox>
        <el-checkbox v-model="explicitCapture">{{ t('pages.regexMatch.explicitCapture') }}</el-checkbox>
      </div>
      <div class="action-row">
        <el-radio-group v-model="mode">
          <el-radio-button value="search">{{ t('pages.regexMatch.searchMode') }}</el-radio-button>
          <el-radio-button value="replace">{{ t('pages.regexMatch.replaceMode') }}</el-radio-button>
        </el-radio-group>
        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button @click="doMatch">{{ t('pages.regexMatch.match') }}</el-button>
        <el-button @click="doReplace">{{ t('pages.regexMatch.matchAll') }}</el-button>
        <el-button :icon="RefreshLeft" @click="doReset">{{ t('pages.regexMatch.reset') }}</el-button>
        <el-dropdown @command="onGenerateCode">
          <el-button :icon="MagicStick">{{ t('pages.regexMatch.generateCode') }}<el-icon class="el-icon--right"><arrow-down /></el-icon></el-button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item command="js">js</el-dropdown-item>
              <el-dropdown-item command="csharp">csharp</el-dropdown-item>
              <el-dropdown-item command="php">php</el-dropdown-item>
              <el-dropdown-item command="py">py</el-dropdown-item>
              <el-dropdown-item command="java">java</el-dropdown-item>
              <el-dropdown-item command="go">go</el-dropdown-item>
              <el-dropdown-item command="rb">rb</el-dropdown-item>
              <el-dropdown-item command="vbnet">vbnet</el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
        <el-dropdown @command="onCommonRegex">
          <el-button>{{ t('pages.regexMatch.commonPatterns') }}<el-icon class="el-icon--right"><arrow-down /></el-icon></el-button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item v-for="preset in presets" :key="preset.pattern" :command="preset.pattern">
                {{ preset.label }}
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
    </el-card>

    <div class="workspace">
      <el-card shadow="never" class="tree-pane">
        <template #header><span>{{ t('pages.regexMatch.treeTitle') }}</span></template>
        <el-tree
          :data="treeData"
          default-expand-all
          :expand-on-click-node="false"
          :props="{ label: 'label', children: 'children' }"
          @node-click="onNodeClick"
        >
          <template #default="{ data }">
            <span class="tree-node" :title="data.text">{{ data.label }}</span>
          </template>
        </el-tree>
      </el-card>

      <div class="main-pane">
        <div class="io-row">
          <el-input ref="regexInputRef" v-model="regexExpression" type="textarea" :rows="4" :placeholder="t('pages.regexMatch.regexPlaceholder')" />
          <el-input v-if="mode === 'replace'" v-model="replaceString" type="textarea" :rows="4" :placeholder="t('pages.regexMatch.replacePlaceholder')" />
        </div>
        <div class="io-row">
          <el-input v-model="matchText" type="textarea" :rows="8" :placeholder="t('pages.regexMatch.matchTextPlaceholder')" />
          <el-input v-if="mode === 'replace'" v-model="resultText" type="textarea" :rows="8" :placeholder="t('pages.regexMatch.resultTextPlaceholder')" readonly />
        </div>
        <div class="highlight-box" v-html="highlightedHtml" />

        <el-table :data="resultRows" size="small" border max-height="200" class="result-table">
          <el-table-column type="expand">
            <template #default="{ row }">
              <div v-for="g in row.groups" :key="g.name" class="group-row">
                <span class="group-name">{{ g.name }}</span>
                <span class="group-value">{{ g.value }}</span>
              </div>
            </template>
          </el-table-column>
          <el-table-column :label="t('pages.regexMatch.groupColumn')" width="80">
            <template #default>$0</template>
          </el-table-column>
          <el-table-column :label="t('pages.regexMatch.capturedColumn')" prop="matchedText" />
        </el-table>
      </div>
    </div>

    <el-dialog v-model="codeDialogVisible" :title="t('pages.regexMatch.codeDialogTitle', { lang: codeLang })" width="620px">
      <pre class="code-box">{{ generatedCode }}</pre>
      <template #footer>
        <el-button @click="codeDialogVisible = false">{{ t('pages.regexMatch.close') }}</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.regex-match {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  flex: none;
}

.option-row {
  display: flex;
  gap: 16px;
  flex-wrap: wrap;
  margin-bottom: 10px;
}

.action-row {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}

.workspace {
  display: flex;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.tree-pane {
  width: 250px;
  flex: none;
  overflow: auto;
}

.tree-node {
  font-size: var(--yd-font-xs);
  /* 英文节点名更长（如 Negative lookbehind）—— 允许折行，别把树撑破 */
  word-break: break-word;
}

.main-pane {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
}

.io-row {
  display: flex;
  gap: 10px;
}

.io-row > * {
  flex: 1;
  min-width: 0;
}

.highlight-box {
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  padding: 8px 10px;
  min-height: 60px;
  max-height: 160px;
  overflow: auto;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-sm);
  white-space: pre-wrap;
  word-break: break-all;
}

.highlight-box :deep(mark) {
  background: var(--yd-mark-bg);
  color: var(--yd-mark-fg);
  padding: 0;
}

.result-table {
  flex: none;
}

.group-row {
  display: flex;
  gap: 12px;
  padding: 2px 0;
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.group-name {
  color: var(--el-color-primary);
  min-width: 32px;
}

.code-box {
  margin: 0;
  padding: 12px;
  background: var(--el-fill-color-light);
  border-radius: 4px;
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
  overflow: auto;
  max-height: 400px;
  white-space: pre;
}
</style>
