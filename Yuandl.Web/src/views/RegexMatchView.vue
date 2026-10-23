<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage, ElInput } from 'element-plus'
import { parseRegexPattern, generateCode, findAllMatches, buildRegexFlags, COMMON_PATTERNS, type RegexTreeNode } from '@/utils/regexMatch'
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

/** 语法树 → el-tree 需要的 { label, children }，保留 StartIndex/EndIndex 供点击选中用 */
function toTreeData(nodes: RegexTreeNode[]): unknown[] {
  return nodes.map((n) => ({
    label: n.Header,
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

function onRegexInput(): void {
  resultText.value = ''
}

function doMatch(): void {
  if (!regexExpression.value) {
    ElMessage.warning('请输入正则表达式内容.')
    return
  }
  const list = matches.value
  if (list.length === 0) {
    ElMessage.info('没有找到匹配')
    return
  }
  ElMessage.success(mode.value === 'search' ? '全部匹配完成' : '全部替换完成')
}

function doReplace(): void {
  if (!regexExpression.value) {
    ElMessage.warning('请输入正则表达式内容.')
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
    ElMessage.error('正则无效或替换失败')
  }
}

function doReset(): void {
  resultText.value = ''
}

function onGenerateCode(lang: string): void {
  if (!regexExpression.value) {
    ElMessage.warning('请输入正则表达式内容.')
    return
  }
  codeLang.value = lang
  generatedCode.value = generateCode(regexExpression.value, matchText.value, lang)
  codeDialogVisible.value = true
}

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
        <el-checkbox v-model="ignoreCase">忽略大小写</el-checkbox>
        <el-checkbox v-model="singleline">单行模式</el-checkbox>
        <el-checkbox v-model="multiline">多行模式</el-checkbox>
        <el-checkbox v-model="compiled">编辑模式</el-checkbox>
        <el-checkbox v-model="explicitCapture">分割模式</el-checkbox>
      </div>
      <div class="action-row">
        <el-radio-group v-model="mode">
          <el-radio-button value="search">查找模式</el-radio-button>
          <el-radio-button value="replace">替换模式</el-radio-button>
        </el-radio-group>
        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button @click="doMatch">匹配</el-button>
        <el-button @click="doReplace">全部匹配</el-button>
        <el-button @click="doReset">重置</el-button>
        <el-dropdown @command="onGenerateCode">
          <el-button>生成代码<el-icon class="el-icon--right"><arrow-down /></el-icon></el-button>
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
          <el-button>常用正则表达式<el-icon class="el-icon--right"><arrow-down /></el-icon></el-button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item v-for="item in COMMON_PATTERNS" :key="item.label" :command="item.pattern">
                {{ item.label }}
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
    </el-card>

    <div class="workspace">
      <el-card shadow="never" class="tree-pane">
        <template #header><span>语法树</span></template>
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
          <el-input ref="regexInputRef" v-model="regexExpression" type="textarea" :rows="4" placeholder="在此输入正则表达式，如：([\s\S]*?)" />
          <el-input v-if="mode === 'replace'" v-model="replaceString" type="textarea" :rows="4" placeholder="在此输入要替换的字符串，如：$1" />
        </div>
        <div class="io-row">
          <el-input v-model="matchText" type="textarea" :rows="8" placeholder="在此显示要匹配的本文" />
          <el-input v-if="mode === 'replace'" v-model="resultText" type="textarea" :rows="8" placeholder="在此显示替换后的结果" readonly />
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
          <el-table-column label="分组" width="80">
            <template #default>$0</template>
          </el-table-column>
          <el-table-column label="捕获内容" prop="matchedText" />
        </el-table>
      </div>
    </div>

    <el-dialog v-model="codeDialogVisible" :title="`生成 ${codeLang} 代码`" width="620px">
      <pre class="code-box">{{ generatedCode }}</pre>
      <template #footer>
        <el-button @click="codeDialogVisible = false">关闭</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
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
  font-size: 13px;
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
  font-size: 12px;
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
  font-size: 12px;
  overflow: auto;
  max-height: 400px;
  white-space: pre;
}
</style>
