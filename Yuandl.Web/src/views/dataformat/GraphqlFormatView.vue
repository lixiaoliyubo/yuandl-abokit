<!--
  工具：GraphQL 格式化（菜单：数据格式）
  路由：/dataformat/graphql
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * GraphQL 格式化与速查
 * 零依赖手写实现（graphql 包 1MB+ 不值得为格式化引）：
 *  - 格式化：重排缩进（2 空格），操作/字段/参数/变量各行对齐，压缩与美化互转
 *  - 校验：括号/花括号配对、字符串未闭合等结构级检查（不做类型级 schema 校验）
 *  - 信息提取：操作名/类型（query/mutation/subscription）、变量声明、指令、fragment
 *  - 速查表：操作类型 / 变量 / 别名 / 指令 / 内省 五组常用语法
 */

import { useDebounceFn } from '@vueuse/core'
import { useKindGuard } from '@/composables/useKindGuard'
import { CopyDocument, Delete, Document } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-graphql" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n，
 *    词条在 `locales/pages/graphqlFormat.ts` 的 `graphqlFormat` 命名空间下。
 *
 *    例：**示例 GraphQL 代码本身是数据**（不翻译），界面文案与结构校验提示才走词条。
 */
const { t } = useI18n()

const input = ref('')
const mode = ref<'pretty' | 'min'>('pretty')

/** 输入格式基础校验：粘进 JSON / SQL 等明显不是 GraphQL 的内容时提示一次 */
const { guard: guardKind } = useKindGuard()
const checkInputKind = useDebounceFn((text: string) => guardKind(text, 'graphql'), 600)
watch(input, (value) => checkInputKind(value))

/* 词法辅助 */
interface Token {
  /** 词法单元的原始文本（未做任何改写） */
  text: string
  /** 词法类别：`punct` 标点 / `word` 标识符 / `string` 字符串 / `comment` 注释 / `number` 数字 */
  kind: 'punct' | 'word' | 'string' | 'comment' | 'number'
}

/** 手写分词：字符串（含块串 """）与注释整体保留，其余按标点/词切 */
function tokenize(src: string): Token[] {
  const tokens: Token[] = []
  let i = 0
  const n = src.length
  while (i < n) {
    const c = src[i]
    // 注释 # 到行尾
    if (c === '#') {
      let j = i
      while (j < n && src[j] !== '\n') j++
      tokens.push({ text: src.slice(i, j), kind: 'comment' })
      i = j
      continue
    }
    // 块字符串 """
    if (src.startsWith('"""', i)) {
      const end = src.indexOf('"""', i + 3)
      const stop = end === -1 ? n : end + 3
      tokens.push({ text: src.slice(i, stop), kind: 'string' })
      i = stop
      continue
    }
    // 单引号（GraphQL 标准没有，但枚举描述里可能遇到，兜底）
    if (c === '"') {
      let j = i + 1
      while (j < n && src[j] !== '"') {
        if (src[j] === '\\') j++
        j++
      }
      const stop = Math.min(j + 1, n)
      tokens.push({ text: src.slice(i, stop), kind: 'string' })
      i = stop
      continue
    }
    if (/[{}()[\]:,=@$]/.test(c)) {
      // 省略号（fragment spread / inline fragment）— 按词处理
      tokens.push({ text: c, kind: 'punct' })
      i++
      continue
    }
    if (c === '.') {
      if (src.startsWith('...', i)) {
        tokens.push({ text: '...', kind: 'punct' })
        i += 3
      } else {
        tokens.push({ text: c, kind: 'punct' })
        i++
      }
      continue
    }
    if (/\s/.test(c)) {
      i++
      continue
    }
    let j = i
    while (j < n && !/[{}()[\]:,=@$.\s"#]/.test(src[j])) j++
    const word = src.slice(i, Math.max(j, i + 1))
    tokens.push({ text: word, kind: /^-?[\d.]+$/.test(word) ? 'number' : 'word' })
    i = Math.max(j, i + 1)
  }
  return tokens
}

/* 格式化 */
const INDENT = '  '

/** 格式化内容。 */
function format(src: string, minify: boolean): string {
  const tokens = tokenize(src)
  if (tokens.length === 0) return ''
  let out = ''
  let depth = 0
  let lineStarted = true
  /** 处理换行符。 */
  const newline = () => {
    if (!minify) {
      out += '\n' + INDENT.repeat(depth)
    }
    lineStarted = true
  }
  /** 放置。 */
  const put = (s: string) => {
    out += s
    lineStarted = false
  }

  for (let i = 0; i < tokens.length; i++) {
    const t = tokens[i]
    const prev = tokens[i - 1]
    switch (t.text) {
      case '{':
      case '[':
        put(t.text)
        depth++
        newline()
        break
      case '}':
      case ']':
        depth = Math.max(0, depth - 1)
        if (!lineStarted && !minify) newline()
        put(t.text)
        newline()
        break
      case ':':
        put(': ')
        break
      case ',':
        newline()
        break
      case '$':
      case '@':
        // 变量/指令符号紧贴后面的名字
        put(t.text)
        break
      case '...':
        if (!lineStarted && !minify) put(' ')
        put('...')
        break
      case '=':
        put(' = ')
        break
      case '(':
        put('(')
        break
      case ')':
        put(')')
        break
      case ']':
        put(']')
        break
      default: {
        const needSpace =
          !lineStarted &&
          !minify &&
          prev &&
          prev.kind === 'word' &&
          t.kind === 'word'
        if (needSpace) out += ' '
        put(t.text)
      }
    }
  }
  return minify ? out.replace(/\s+/g, ' ').trim() : out.trim() + '\n'
}

const output = computed(() => {
  const src = input.value.trim()
  if (!src) return ''
  try {
    return format(src, mode.value === 'min')
  } catch {
    return ''
  }
})

/* 校验 + 提取 */
interface Issue {
  /** 出错所在的行号（1 起，按 `\n` 计数） */
  line: number
  /** 错误描述（校验时已按当前语言渲染成成品文案） */
  msg: string
}

/** 检查。 */
function check(src: string): Issue[] {
  const issues: Issue[] = []
  const stack: Array<{ ch: string; line: number }> = []
  let line = 1
  let i = 0
  const PAIRS: Record<string, string> = { '{': '}', '[': ']', '(': ')' }
  while (i < src.length) {
    const c = src[i]
    if (c === '\n') line++
    if (c === '#') {
      while (i < src.length && src[i] !== '\n') i++
      continue
    }
    if (c === '"') {
      if (src.startsWith('"""', i)) {
        const end = src.indexOf('"""', i + 3)
        if (end === -1) {
          issues.push({ line, msg: t('pages.graphqlFormat.errBlockStringUnclosed') })
          break
        }
        line += src.slice(i, end).split('\n').length - 1
        i = end + 3
        continue
      }
      let j = i + 1
      let closed = false
      while (j < src.length) {
        if (src[j] === '\\') { j += 2; continue }
        if (src[j] === '"') { closed = true; break }
        if (src[j] === '\n') break
        j++
      }
      if (!closed) issues.push({ line, msg: t('pages.graphqlFormat.errStringUnclosed') })
      i = j + 1
      continue
    }
    if (c === '{' || c === '[' || c === '(') {
      stack.push({ ch: c, line })
    } else if (c === '}' || c === ']' || c === ')') {
      const top = stack.pop()
      if (!top) {
        issues.push({ line, msg: t('pages.graphqlFormat.errExtraChar', { ch: c }) })
      } else if (PAIRS[top.ch] !== c) {
        issues.push({
          line,
          msg: t('pages.graphqlFormat.errMismatch', { ch: c, open: top.ch, line: top.line }),
        })
      }
    }
    i++
  }
  for (const s of stack) {
    issues.push({ line: s.line, msg: t('pages.graphqlFormat.errUnclosed', { ch: s.ch }) })
  }
  return issues
}

const issues = computed(() => (input.value.trim() ? check(input.value) : []))

const info = computed(() => {
  const src = input.value
  if (!src.trim()) return null
  const ops = [...src.matchAll(/\b(query|mutation|subscription)\b\s*(\w+)?/gi)].map((m) => ({
    type: m[1],
    name: m[2] || t('pages.graphqlFormat.anonymous'),
  }))
  const vars = [...src.matchAll(/\$(\w+)\s*:\s*([![\w.]+|\[[^\]]*\]]+)/g)].map((m) => ({
    name: '$' + m[1],
    type: m[2],
  }))
  const fragments = [...src.matchAll(/\bfragment\s+(\w+)\s+on\s+(\w+)/g)].map((m) => ({
    name: m[1],
    on: m[2],
  }))
  const directives = [...new Set([...src.matchAll(/@(\w+)/g)].map((m) => '@' + m[1]))]
  const aliases = [...src.matchAll(/(\w+)\s*:\s*(?!\w*\s*[:(])(\w+)/g)].length
  return { ops, vars, fragments, directives, aliases }
})

const run = useDebounceFn(() => { /* output 为 computed 自动跟随 */ }, 0)

/** 复制输出。 */
async function copyOut() {
  if (!output.value) return
  await navigator.clipboard.writeText(output.value)
  ElMessage.success(t('pages.graphqlFormat.copied'))
}

/** 清空全部。 */
function clearAll() {
  input.value = ''
}

const SAMPLE = `query GetUser($id: ID!, $withPosts: Boolean! = false) {
  user(id: $id) {
    id name email
    posts(first: 10) @include(if: $withPosts) { title createdAt }
    ...UserFields
  }
}
fragment UserFields on User { avatar bio }`
</script>

<template>
  <div class="gql-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          
          
          <span class="grow" />
          <el-button size="small" :icon="Document" @click="input = SAMPLE">{{ t('pages.graphqlFormat.sample') }}</el-button>
          <el-button size="small" :icon="Delete" @click="clearAll">{{ t('pages.graphqlFormat.clear') }}</el-button>
        </div>
      </template>

      <div class="bar">
        <el-radio-group v-model="mode">
          <el-radio-button value="pretty">{{ t('pages.graphqlFormat.pretty') }}</el-radio-button>
          <el-radio-button value="min">{{ t('pages.graphqlFormat.minify') }}</el-radio-button>
        </el-radio-group>
        <el-tag v-if="issues.length" type="danger" size="small" effect="plain">
          {{ t('pages.graphqlFormat.issueCount', { count: issues.length }) }}
        </el-tag>
        <el-tag v-else-if="input.trim()" type="success" size="small" effect="plain">
          {{ t('pages.graphqlFormat.checkPassed') }}
        </el-tag>
      </div>

      <el-alert v-for="(iss, i) in issues.slice(0, 5)" :key="i" type="error" :closable="false" class="issue"
        :title="t('pages.graphqlFormat.issueAtLine', { line: iss.line, msg: iss.msg })" />

      <div class="grid">
        <div class="pane">
          <div class="pane-head"><span>{{ t('pages.graphqlFormat.inputPane') }}</span></div>
          <el-input v-model="input" type="textarea" :rows="16" class="mono"
            :placeholder="t('pages.graphqlFormat.inputPlaceholder')" @input="run" />
        </div>
        <div class="pane">
          <div class="pane-head">
            <span>{{ t('pages.graphqlFormat.outputPane') }}</span>
            <el-button size="small" link type="primary" :icon="CopyDocument" @click="copyOut">{{ t('pages.graphqlFormat.copy') }}</el-button>
          </div>
          <el-input :model-value="output" type="textarea" :rows="16" class="mono" readonly
            :placeholder="t('pages.graphqlFormat.outputPlaceholder')" />
        </div>
      </div>

      <div v-if="info" class="info">
        <div class="info-block" v-if="info.ops.length">
          <div class="ib-title">{{ t('pages.graphqlFormat.opsTitle') }}</div>
          <el-tag v-for="(o, i) in info.ops" :key="i" size="small" effect="plain" class="tag mono">
            {{ o.type }} {{ o.name }}
          </el-tag>
        </div>
        <div class="info-block" v-if="info.vars.length">
          <div class="ib-title">{{ t('pages.graphqlFormat.varsTitle') }}</div>
          <el-tag v-for="(v, i) in info.vars" :key="i" size="small" type="warning" effect="plain" class="tag mono">
            {{ v.name }}: {{ v.type }}
          </el-tag>
        </div>
        <div class="info-block" v-if="info.fragments.length">
          <div class="ib-title">{{ t('pages.graphqlFormat.fragmentsTitle') }}</div>
          <el-tag v-for="(f, i) in info.fragments" :key="i" size="small" type="success" effect="plain" class="tag mono">
            fragment {{ f.name }} on {{ f.on }}
          </el-tag>
        </div>
        <div class="info-block" v-if="info.directives.length">
          <div class="ib-title">{{ t('pages.graphqlFormat.cheatDirective') }}</div>
          <el-tag v-for="d in info.directives" :key="d" size="small" type="info" effect="plain" class="tag mono">{{ d }}</el-tag>
          <span class="alias-count">{{ t('pages.graphqlFormat.aliasCount', { count: info.aliases }) }}</span>
        </div>
      </div>

      <el-collapse class="cheat">
        <el-collapse-item :title="t('pages.graphqlFormat.cheatTitle')" name="c">
          <div class="cheat-grid">
            <div class="cheat-item" v-for="c in CHEATS" :key="c.titleKey">
              <div class="ci-title">{{ t(c.titleKey) }}</div>
              <pre class="mono ci-code">{{ c.code }}</pre>
            </div>
          </div>
        </el-collapse-item>
      </el-collapse>
    </el-card>
  </div>
</template>

<script lang="ts">
/**
 * 速查表数据（非响应式，放普通 script 常量）
 *
 * 🔴 `titleKey` 存的是**词条 key**（不是文案本身）—— 标题是界面文案，要翻译；
 *    `code` 是 **GraphQL 代码示例**（数据，不翻译）。
 */
const CHEATS = [
  {
    titleKey: 'pages.graphqlFormat.cheatBasic',
    code: `query {
  user(id: "1") {
    name
    friends { name }
  }
}`,
  },
  {
    titleKey: 'pages.graphqlFormat.cheatVars',
    code: `query Q($id: ID!, $n: Int = 10) {
  user(id: $id) { name }
}`,
  },
  {
    titleKey: 'pages.graphqlFormat.cheatAlias',
    code: `query {
  admin: user(role: ADMIN) { name }
  guest: user(role: GUEST) { name }
}`,
  },
  {
    titleKey: 'pages.graphqlFormat.cheatDirective',
    code: `query Q($v: Boolean!) {
  user { name email @include(if: $v) }
  # @include / @skip / 自定义 @deprecated
}`,
  },
  {
    titleKey: 'pages.graphqlFormat.cheatFragment',
    code: `fragment F on User { name avatar }
query { user { ...F posts { ...F } } }`,
  },
  {
    titleKey: 'pages.graphqlFormat.cheatMutation',
    code: `mutation M($input: AddPostInput!) {
  addPost(input: $input) {
    id
    errors { message }
  }
}`,
  },
] as const
</script>

<style scoped lang="scss">
.gql-page {
  // 页面根容器撑满滚动区：卡片的 min-height: 100% 需要一个确定高度作参照
  height: 100%;
}
.main-card {
  // 🔴 随窗口自适应：占满页面可用宽高，卡片 → 内容区 → 栅格 → 两个 textarea
  //    逐级分高度，窗口变高时输入/输出框跟着变高，而不是永远 16 行。
  height: 100%;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
  }
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}
.head .title {
  font-size: var(--ydl-font-md);
  font-weight: var(--ydl-weight-semibold);
  color: var(--el-text-color-primary);
}
.head .hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}
.grow {
  flex: 1;
}
.mono {
  font-family: var(--ydl-font-mono);
}
.bar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 10px;
}
.issue {
  margin-bottom: 6px;
}
.grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  // 吃掉工具条 / 校验提示之外的剩余高度
  flex: 1;
  min-height: 0;
  align-items: stretch;
}
// 左右两栏：标题行固定，输入框吃掉剩余高度
.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-textarea) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
  }

  // 🔴 EP 会按 `rows` 给 textarea 写死内联 min-height，必须 !important 覆盖
  :deep(.el-textarea__inner) {
    flex: 1;
    min-height: 0 !important;
    resize: none;
  }
}
.pane-head {
  // 🔴 左右两栏头部必须等高（24px = el-button small 高度）：左侧只有文字、
  //    右侧多了「复制」小按钮，若不钉死高度，右栏头部会高出几像素，
  //    把输出 textarea 顶低，出现「输入框比输出框高」的观感。
  height: 24px;
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 6px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
}
.info {
  margin-top: 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.info-block {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}
.ib-title {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  min-width: 70px;
}
.tag {
  font-family: var(--ydl-font-mono);
}
.alias-count {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}
.cheat {
  margin-top: 14px;
}
.cheat-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(320px, 1fr));
  gap: 10px;
}
.cheat-item {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  padding: 10px;
}
.ci-title {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  margin-bottom: 6px;
}
.ci-code {
  margin: 0;
  font-size: var(--ydl-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-primary);
  white-space: pre-wrap;
}
</style>
