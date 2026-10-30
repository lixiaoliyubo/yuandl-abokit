<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  buildJsonTreeRows,
  countJsonNodes,
  jsonRowKey,
  jsonToXml,
  normalizeJsonKey,
  parseJsonLoose,
  parseJsonScalar,
  renameJsonKey,
  setJsonByPath,
  type JsonErrorLocation,
  type JsonErrorText,
  type JsonTreeRow,
} from '@/utils/format'
import { CopyDocument, Delete, Document, Download, Expand, MagicStick } from '@element-plus/icons-vue'
defineOptions({ name: "dataformat-json" });

const { t, locale } = useI18n()

/**
 * JSON 格式化 / 校验 —— 布局对照 `json-tool/JSON在线解析格式化工具.html` 照搬
 * ----------------------------------------------------------------------------
 *
 * 页面骨架（**完全照搬参考工具**，不做 Element Plus 化改写）：
 *   顶栏(统计) / 左输入 · 可拖拽分隔条 · 右输出 / 状态条
 *   工具栏：格式化/压缩(单按钮切换) · 转 XML · 折叠/展开(单按钮切换) ‖ 行号 · 复制 · 下载 · 全屏
 *
 * 结果区是**自绘 DOM 树**（不是 el-tree），这样才能得到参考工具那种
 * "行号槽 + 大括号 + 可折叠箭头 + 等宽对齐"的观感；`el-tree` 做不到这一层。
 *
 * 与宿主的交互只保留两件真正需要原生的能力：
 *   · 下载保存 → `file.pickSave` + `file.writeText`（网页环境降级 Blob 下载）
 *   · 复制     → `native.copyText`（网页环境降级 clipboard API）
 */

// ---------------------------------------------------------------------------
// 状态
// ---------------------------------------------------------------------------

const input = ref('')
/** 保留转义：兼容粘贴进来已带一层转义的 JSON 串 */
const keepEscape = ref(true)

/** 解析成功后的值；undefined = 尚未解析成功 */
const parsedValue = ref<unknown>(undefined)
/** 解析失败的定位信息 */
const errorLocation = ref<JsonErrorLocation | null>(null)

/** 结果视图：`tree` = 结构树，`plain` = 纯文本（压缩 / 转 XML 后的落地视图） */
const resultMode = ref<'tree' | 'plain'>('tree')
/** 纯文本视图的内容 */
const plainText = ref('')
/** 最近一次格式化文本（树视图下复制 / 下载 / 行号槽的取数来源） */
const prettyText = ref('')

/**
 * 当前输出是不是**压缩态**（单行）。
 * 「格式化 / 压缩」是一个按钮切换，靠这个标志决定按钮文案与下一次动作：
 *   compact=false → 按钮显示「压缩」，点了变单行；
 *   compact=true  → 按钮显示「格式化」，点了恢复缩进。
 */
const compact = ref(false)

/**
 * 状态条文案：**存词条 key + 参数**，渲染时才 `t()` ——
 * 这样切换语言时状态条会跟着重译（存成品文案就不会）。
 */
interface StatusText {
  key: string
  params?: Record<string, unknown>
}

/** 状态条：`idle` / `ok` / `err` */
const statusKind = ref<'idle' | 'ok' | 'err'>('idle')
/** 状态条主文案（普通状态） */
const statusText = ref<StatusText>({ key: 'pages.jsonFormat.waiting' })
/** 状态条错误详情（保留原始结构，切语言时能重新翻译） */
const statusError = ref<{ error: JsonErrorText; location: JsonErrorLocation | null } | null>(null)
/** 状态条右侧详情（错误时为可点击的"定位"入口；成功时为耗时） */
const statusDetail = ref<StatusText | null>(null)
/** 临时提示（1.6s 后回到常规状态） */
const flashText = ref<(StatusText & { token: number }) | null>(null)

/** 状态条主文案（渲染用） */
const statusMessage = computed(() => {
  if (flashText.value) {
    return t(flashText.value.key, flashText.value.params ?? {})
  }
  if (statusError.value) {
    return t('pages.jsonFormat.parseFailed', {
      msg: describeJsonError(statusError.value.error, statusError.value.location),
    })
  }
  return t(statusText.value.key, statusText.value.params ?? {})
})
/** 状态条右侧详情（渲染用） */
const statusDetailText = computed(() =>
  statusDetail.value ? t(statusDetail.value.key, statusDetail.value.params ?? {}) : '',
)

/** 行号槽整体开关 */
const linesVisible = ref(true)
/** 全屏（隐藏顶栏、主体占满） */
const fullscreen = ref(false)

/** 树折叠状态：key = 节点路径，value = 是否折叠 */
const folded = ref<Record<string, boolean>>({})
/** 每次重绘树时递增，用于强制刷新 */
const treeRevision = ref(0)

/**
 * 折叠/展开是一个按钮切换（不再拆成两个按钮）。
 * `allCollapsed` 由真实的折叠表反推 —— 只有"根节点已折叠"才算全折叠，
 * 这样用户手动点开某个子节点后，按钮会自动回到"折叠"态，不会说谎。
 */
const allCollapsed = computed(() => {
  const root = treeModel.value
  return root !== null && folded.value[jsonRowKey(root.path)] === true
})

const leftPercent = ref(38)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const hasValue = computed(() => parsedValue.value !== undefined)
const inputChars = computed(() => input.value.length)
const inputLines = computed(() => countLines(input.value))
const nodeCount = computed(() => (hasValue.value ? countJsonNodes(parsedValue.value) : 0))

/** 结果区当前应当被复制 / 下载的文本 */
const outputText = computed(() =>
  resultMode.value === 'plain' ? plainText.value : prettyText.value,
)
/** 编辑器实例（错误定位要往里跳光标） */
const inputEditor = ref<InstanceType<typeof CodeEditor> | null>(null)
/** 纯文本结果的语言（压缩后是 JSON，转 XML 后是 XML，语法高亮要跟着换） */
const plainKind = ref<'json' | 'xml'>('json')
// ---------------------------------------------------------------------------
// 树模型（自绘 DOM 树的数据；节点类型定义在 `utils/format.ts` 里共用）
// ---------------------------------------------------------------------------

const treeModel = computed<JsonTreeRow | null>(() =>
  hasValue.value ? buildJsonTreeRows(parsedValue.value, null, false, []) : null,
)

// ---------------------------------------------------------------------------
// 解析 —— 输入变化即解析（与参考工具"文本变化即渲染"一致）
// ---------------------------------------------------------------------------

watch([input, keepEscape], () => {
  render()
})

/** 渲染视图。 */
function render(): void {
  // 🔴 常规渲染会**覆盖**临时提示（与原实现一致：render 直接改写状态条文案）
  flashText.value = null
  const outcome = parseJsonLoose(input.value, keepEscape.value)

  if (outcome.status === 'empty') {
    parsedValue.value = undefined
    errorLocation.value = null
    plainText.value = ''
    prettyText.value = ''
    statusKind.value = 'idle'
    statusText.value = { key: 'pages.jsonFormat.waiting' }
    statusError.value = null
    statusDetail.value = null
    folded.value = {}
    compact.value = false
    treeRevision.value += 1
    return
  }

  if (outcome.status === 'error') {
    parsedValue.value = undefined
    errorLocation.value = outcome.location
    prettyText.value = ''
    statusKind.value = 'err'
    statusError.value = { error: outcome.error, location: outcome.location }
    statusDetail.value = outcome.location ? { key: 'pages.jsonFormat.locateError' } : null
    folded.value = {}
    compact.value = false
    treeRevision.value += 1
    return
  }

  parsedValue.value = outcome.value
  errorLocation.value = null
  prettyText.value = JSON.stringify(outcome.value, null, 4)
  statusKind.value = 'ok'
  statusText.value = {
    key: 'pages.jsonFormat.parseOk',
    params: { count: countJsonNodes(outcome.value).toLocaleString() },
  }
  statusError.value = null
  statusDetail.value = { key: 'pages.jsonFormat.elapsed', params: { ms: Math.round(outcome.elapsedMs) } }
  folded.value = {}
  /*
   * 🔴 不要在这里无脑 `compact.value = false`。
   *    `doMinify()` 写入单行文本后会触发本函数，若在此清零，
   *    按钮就永远停在「压缩」态 —— 切换等于失效。
   *    判据很直接：当前输入**就是**它压出来的单行文本 → 保持压缩态。
   */
  compact.value = input.value === JSON.stringify(outcome.value)
  treeRevision.value += 1
}

/**
 * 把 utils 产出的 `{ key, params }` 渲染成完整错误文案（带行列位置）。
 *
 * 🔴 utils 层**不产出成品文案**（否则英文态下仍是中文），
 *    这里用 `t()` 现场翻译。
 */
function describeJsonError(error: JsonErrorText, location: JsonErrorLocation | null): string {
  const base = t(`pages.jsonFormat.errors.${error.key}`, error.params ?? {})
  if (!location) {
    return base
  }
  return t('pages.jsonFormat.errors.atPosition', { base, line: location.line, col: location.col })
}

/** 统计行。 */
function countLines(text: string): number {
  return text ? text.split('\n').length : 0
}

// ---------------------------------------------------------------------------
// 就地编辑（点键改名 / 点值改值）
// ---------------------------------------------------------------------------

/**
 * 把编辑结果写回模型：改值 / 改键名 → 重新序列化 → 同步输入区 → 重绘。
 *
 * 与参考工具 `syncAfterEdit` 一致：编辑后 `input` 会变成格式化后的文本，
 * 因此**编辑动作会顺带规范化输入**（这也正是"所见即所得"的直观来源）。
 */
function applyEdit(mutator: (value: unknown) => unknown): void {
  const next = mutator(parsedValue.value)
  parsedValue.value = next
  const text = JSON.stringify(next, null, 4)
  prettyText.value = text
  // 同步回输入区（会触发 watch → render）；为避免重复解析抖动，直接赋值即可
  if (input.value !== text) {
    input.value = text
  } else {
    treeRevision.value += 1
  }
  flash({ key: 'pages.jsonFormat.edited' })
}

/** 提交一次值编辑：`raw` 为 null 表示取消。 */
function commitValueEdit(path: Array<string | number>, oldText: string, raw: string | null): void {
  if (raw === null || raw === oldText) {
    treeRevision.value += 1
    return
  }
  applyEdit((value) => setJsonByPath(value, path, parseJsonScalar(raw)))
}

/** 提交一次键名编辑：`raw` 为 null 表示取消。 */
function commitKeyEdit(path: Array<string | number>, oldKey: string, raw: string | null): void {
  if (raw === null) {
    treeRevision.value += 1
    return
  }
  const newKey = normalizeJsonKey(raw)
  if (!newKey || newKey === oldKey) {
    treeRevision.value += 1
    return
  }
  const renamed = renameJsonKey(parsedValue.value, path, newKey)
  if (!renamed) {
    flash({ key: 'pages.jsonFormat.keyExists', params: { key: newKey } }, 'err')
    treeRevision.value += 1
    return
  }
  applyEdit((value) => value)
}

/** 树行事件：键名编辑提交 */
function onEditKey(node: JsonTreeRow, raw: string | null): void {
  const oldKey = String(node.path[node.path.length - 1])
  commitKeyEdit(node.path, oldKey, raw)
}

/** 树行事件：值编辑提交 */
function onEditValue(node: JsonTreeRow, raw: string | null): void {
  commitValueEdit(node.path, node.scalarText, raw)
}

// ---------------------------------------------------------------------------
// 工具栏动作
// ---------------------------------------------------------------------------

function doFormat(): void {
  if (!hasValue.value) {
    return
  }
  input.value = prettyText.value
  resultMode.value = 'tree'
  compact.value = false
  flash({ key: 'pages.jsonFormat.formatted' })
}

/** 执行压缩。 */
function doMinify(): void {
  if (!hasValue.value) {
    return
  }
  const mini = JSON.stringify(parsedValue.value)
  prettyText.value = mini
  plainText.value = mini
  plainKind.value = 'json'
  input.value = mini
  resultMode.value = 'plain'
  // compact 由 render() 依"输入是否等于单行文本"判定，这里不重复赋值
  flash({ key: 'pages.jsonFormat.minified' })
}

/**
 * 格式化 / 压缩 —— 单按钮切换（与「折叠 / 展开」同一交互模型）。
 * 当前是压缩态 → 点了还原缩进；否则 → 点了压成单行。
 */
function toggleFormat(): void {
  if (compact.value) {
    doFormat()
  } else {
    doMinify()
  }
}

/** 将执行转换为 XML。 */
function doToXml(): void {
  if (!hasValue.value) {
    ElMessage.warning(t('pages.jsonFormat.needValidJson'))
    return
  }
  plainText.value = jsonToXml(parsedValue.value, 'root')
  plainKind.value = 'xml'
  resultMode.value = 'plain'
  flash({ key: 'pages.jsonFormat.toXmlDone' })
}

/** 显示树。 */
function showTree(): void {
  resultMode.value = 'tree'
}

/** 返回折叠。 */
function foldAll(collapse: boolean): void {
  if (!hasValue.value) {
    return
  }
  const next: Record<string, boolean> = {}
  collectContainers(treeModel.value, next, collapse)
  folded.value = next
  treeRevision.value += 1
}

/** 折叠/展开按钮：按当前状态反转（全折叠 → 展开，否则 → 折叠）。 */
function toggleFoldAll(): void {
  foldAll(!allCollapsed.value)
}

/** 收集 Containers。 */
function collectContainers(node: JsonTreeRow | null, target: Record<string, boolean>, collapse: boolean): void {
  if (!node || !node.container) {
    return
  }
  target[jsonRowKey(node.path)] = collapse
  for (const child of node.children) {
    collectContainers(child, target, collapse)
  }
}

/** 切换折叠。 */
function toggleFold(node: JsonTreeRow): void {
  folded.value = { ...folded.value, [jsonRowKey(node.path)]: !folded.value[jsonRowKey(node.path)] }
}

/** 判断是否 Folded。 */
function isFolded(node: JsonTreeRow): boolean {
  return folded.value[jsonRowKey(node.path)] === true
}

/** 执行清空。 */
function doClear(): void {
  input.value = ''
  flash({ key: 'pages.jsonFormat.cleared' })
}

/** 执行示例。 */
function doExample(): void {
  sampleText = JSON.stringify(buildSample(), null, 2)
  input.value = sampleText
  resultMode.value = 'tree'
  flash({ key: 'pages.jsonFormat.sampleLoaded' })
}

/** flash 序号（用来判断定时器触发时提示是否已被新的提示覆盖） */
let flashSeq = 0

/** 状态条短暂提示（1.6s 后回到常规状态） */
function flash(text: StatusText, kind: 'ok' | 'err' = 'ok'): void {
  const token = ++flashSeq
  statusKind.value = kind
  flashText.value = { ...text, token }
  if (kind === 'err') {
    statusDetail.value = null
  }
  window.setTimeout(() => {
    if (flashText.value?.token === token) {
      flashText.value = null
      render()
    }
  }, 1600)
}

/** 点击状态条右侧详情 → 把光标定位到出错行列 */
function locateError(): void {
  if (!errorLocation.value) {
    return
  }
  inputEditor.value?.gotoLine(errorLocation.value.line, errorLocation.value.col)
}

/** 执行复制。 */
async function doCopy(): Promise<void> {
  const text = outputText.value
  if (!text) {
    return
  }

  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text)
    } else {
      fallbackCopy(text)
    }
    flash({ key: 'pages.jsonFormat.copied' })
  } catch {
    fallbackCopy(text)
  }
}

/** 处理兜底 Copy。 */
function fallbackCopy(text: string): void {
  const textarea = document.createElement('textarea')
  textarea.value = text
  textarea.style.position = 'fixed'
  textarea.style.opacity = '0'
  document.body.appendChild(textarea)
  textarea.select()
  try {
    document.execCommand('copy')
    flash({ key: 'pages.jsonFormat.copied' })
  } catch {
    flash({ key: 'pages.jsonFormat.copyFailed' }, 'err')
  }
  document.body.removeChild(textarea)
}

/** 执行保存。 */
async function doSave(): Promise<void> {
  const text = outputText.value
  if (!text) {
    ElMessage.warning(t('pages.jsonFormat.nothingToSave'))
    return
  }

  const isPlain = resultMode.value === 'plain'
  const fileName = isPlain ? 'json-data.xml' : 'json-data.json'

  // 网页环境：直接触发浏览器下载
  if (!fileBridgeAvailable.value) {
    downloadInBrowser(text, fileName, isPlain)
    return
  }

  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.jsonFormat.saveTitle'),
      // 🔴 原生对话框的过滤器用 `|` 分隔，而 `|` 在 vue-i18n 里是复数分隔符
      //    —— 词条里不能带竖线，页面拼回去。
      filter: isPlain
        ? [t('pages.jsonFormat.saveFilterXml'), '*.xml', t('pages.jsonFormat.saveFilterTxt'), '*.txt', t('pages.jsonFormat.saveFilterAll'), '*.*'].join('|')
        : [t('pages.jsonFormat.saveFilterJson'), '*.json', t('pages.jsonFormat.saveFilterAll'), '*.*'].join('|'),
      fileName,
    })
    if (picked.canceled || !picked.path) {
      return
    }
    const written = await hostApi.file.writeText(picked.path, text)
    flash({ key: 'pages.jsonFormat.saved', params: { path: written.path } })
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jsonFormat.saveFailed', { msg: formatHostError(cause) }))
  }
}

/** 下载 In 浏览器。 */
function downloadInBrowser(text: string, fileName: string, isXml: boolean): void {
  const blob = new Blob([text], { type: isXml ? 'application/xml;charset=utf-8' : 'application/json;charset=utf-8' })
  const anchor = document.createElement('a')
  anchor.href = URL.createObjectURL(blob)
  anchor.download = fileName
  anchor.click()
  URL.revokeObjectURL(anchor.href)
  flash({ key: 'pages.jsonFormat.downloaded', params: { file: fileName } })
}

/** 切换行。 */
function toggleLines(): void {
  linesVisible.value = !linesVisible.value
}

/** 切换全屏。 */
function toggleFullscreen(): void {
  fullscreen.value = !fullscreen.value
}

// ---------------------------------------------------------------------------
// 拖拽分栏
// ---------------------------------------------------------------------------

const workspace = ref<HTMLElement | null>(null)
let dragging = false

/** 响应指针 Down 事件。 */
function onPointerDown(event: PointerEvent): void {
  dragging = true
  ;(event.currentTarget as HTMLElement).setPointerCapture(event.pointerId)
  event.preventDefault()
}

/** 响应指针移动事件。 */
function onPointerMove(event: PointerEvent): void {
  if (!dragging || !workspace.value) {
    return
  }
  const rect = workspace.value.getBoundingClientRect()
  const percent = ((event.clientX - rect.left) / rect.width) * 100
  leftPercent.value = Math.max(20, Math.min(70, percent))
}

/** 响应指针 Up 事件。 */
function onPointerUp(): void {
  dragging = false
}

/** 响应按键事件。 */
function onKeydown(event: KeyboardEvent): void {
  if (event.key === 'Escape' && fullscreen.value) {
    fullscreen.value = false
  }
}

onMounted(() => {
  document.addEventListener('keydown', onKeydown)
})
onBeforeUnmount(() => {
  document.removeEventListener('keydown', onKeydown)
})

// ---------------------------------------------------------------------------
// 示例数据
// ---------------------------------------------------------------------------

/**
 * 示例 JSON。
 *
 * 🔴 **键名**（name / version / author …）是数据结构，不翻译；
 *    **中文取值**走词条 —— 否则英文态下右侧结构树里会残留中文。
 */
function buildSample(): Record<string, unknown> {
  return {
    name: t('pages.jsonFormat.sample.title'),
    version: '1.0.0',
    author: { name: t('pages.jsonFormat.sample.author'), email: 'demo@example.com', active: true },
    tags: [
      'json',
      t('pages.jsonFormat.sample.tagFormat'),
      t('pages.jsonFormat.sample.tagValidate'),
      t('pages.jsonFormat.sample.tagMinify'),
      t('pages.jsonFormat.sample.tagToXml'),
    ],
    stats: { users: 12800, rating: 4.87, nullable: null },
    config: {
      indent: 4,
      features: { treeView: true, inlineEdit: true, xmlExport: true, minify: false },
      colors: ['#2563eb', '#16a34a', '#d97706'],
    },
    nested: { a: { b: { c: { d: t('pages.jsonFormat.sample.deepValue') } } } },
    list: [
      { id: 1, name: t('pages.jsonFormat.sample.item1') },
      { id: 2, name: t('pages.jsonFormat.sample.item2') },
      { id: 3, name: t('pages.jsonFormat.sample.item3') },
    ],
    meta: { createdAt: '2026-10-11T10:00:00+08:00', tip: t('pages.jsonFormat.sample.tip') },
  }
}

/** 当前载入的示例文本（用于判断切语言时能不能安全重载示例） */
let sampleText = JSON.stringify(buildSample(), null, 2)

// 首屏载入示例（与参考工具 init 里 doExample() 的行为一致）
input.value = sampleText

/**
 * 切语言时，若输入区仍是**未经改动**的示例，就跟着换成新语言的示例 ——
 * 否则结构树里会留着旧语言的中文。
 */
watch(locale, () => {
  const next = JSON.stringify(buildSample(), null, 2)
  if (input.value === sampleText) {
    input.value = next
  }
  sampleText = next
})

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { exts: ['.json', '.txt'], onLoad: (content) => { input.value = content } }</script>

<template>
  <div class="json-format" :class="{ 'is-fullscreen': fullscreen }" v-drop-load="dropLoad">
    <!-- ===== 顶部统计条（不设页面标题，标题由外壳承担） ===== -->
    <div class="json-format__stats">
      <el-tag size="small" effect="plain">{{ t('pages.jsonFormat.stats.chars', { count: inputChars.toLocaleString() }) }}</el-tag>
      <el-tag size="small" effect="plain">{{ t('pages.jsonFormat.stats.lines', { count: inputLines.toLocaleString() }) }}</el-tag>
      <el-tag size="small" effect="plain">{{ t('pages.jsonFormat.stats.nodes', { count: nodeCount.toLocaleString() }) }}</el-tag>
      <span class="json-format__spacer"></span>
      <el-button
        size="small"
        text
        :class="{ active: fullscreen }"
        :title="t('pages.jsonFormat.fullscreenTitle')"
        @click="toggleFullscreen"
      >
        <JsonIcon name="fullscreen" />{{ t('pages.jsonFormat.fullscreen') }}
      </el-button>
    </div>

    <!-- ===== 主体：左输入 / 分隔条 / 右输出 ===== -->
    <main ref="workspace" class="json-format__workspace">
      <!-- 左：输入 -->
      <section class="json-format__pane json-format__pane--input" :style="{ flexBasis: leftPercent + '%' }">
        <div class="json-format__pane-head">
          <span class="json-format__pane-title">{{ t('pages.jsonFormat.inputPane') }}</span>
          <span class="json-format__spacer"></span>
          <label class="json-format__switch" :title="t('pages.jsonFormat.keepEscapeTitle')">
            <input v-model="keepEscape" type="checkbox" />
            {{ t('pages.jsonFormat.keepEscape') }}
          </label>
          <el-button size="small" text :title="t('pages.jsonFormat.exampleTitle')" :icon="Document" @click="doExample">
            <JsonIcon name="bulb" />{{ t('pages.jsonFormat.example') }}
          </el-button>
          <el-button size="small" text :title="t('pages.jsonFormat.clearTitle')" :disabled="!input" :icon="Delete" @click="doClear">
            <JsonIcon name="trash" />{{ t('pages.jsonFormat.clear') }}
          </el-button>
        </div>
        <CodeEditor
          ref="inputEditor"
          v-model="input"
          class="json-format__editor"
          language="json"
          :line-numbers="linesVisible"
          :placeholder="t('pages.jsonFormat.inputPlaceholder')"
        />
      </section>

      <!-- 分隔条 -->
      <div
        class="json-format__divider"
        :title="t('pages.jsonFormat.dividerTitle')"
        @pointerdown="onPointerDown"
        @pointermove="onPointerMove"
        @pointerup="onPointerUp"
        @pointercancel="onPointerUp"
      ></div>

      <!-- 右：输出 -->
      <section class="json-format__pane json-format__pane--output">
        <div class="json-format__pane-head">
          <span class="json-format__pane-title">{{ t('pages.jsonFormat.outputPane') }}</span>
          <span class="json-format__spacer"></span>
          <el-button
            size="small"
            type="primary"
            :disabled="!hasValue"
            :title="compact ? t('pages.jsonFormat.formatTitle') : t('pages.jsonFormat.minifyTitle')"
            :icon="MagicStick"
            @click="toggleFormat"
          >
            <JsonIcon :name="compact ? 'format' : 'minify'" />{{ compact ? t('pages.jsonFormat.format') : t('pages.jsonFormat.minify') }}
          </el-button>
          <el-button size="small" :title="t('pages.jsonFormat.toXmlTitle')" :disabled="!hasValue" @click="doToXml">
            <JsonIcon name="xml" />{{ t('pages.jsonFormat.toXml') }}
          </el-button>
          <el-button
            size="small"
            text
            :disabled="!hasValue"
            :title="allCollapsed ? t('pages.jsonFormat.expandAllTitle') : t('pages.jsonFormat.foldAllTitle')"
            :icon="Expand"
            @click="toggleFoldAll"
          >
            <JsonIcon :name="allCollapsed ? 'expand' : 'fold'" />{{ allCollapsed ? t('pages.jsonFormat.expandAll') : t('pages.jsonFormat.foldAll') }}
          </el-button>
          <el-button v-if="resultMode === 'plain'" size="small" text :title="t('pages.jsonFormat.backToTreeTitle')" @click="showTree">
            {{ t('pages.jsonFormat.backToTree') }}
          </el-button>
          <el-divider direction="vertical" />
          <el-button
            size="small"
            text
            :class="{ active: linesVisible }"
            :title="t('pages.jsonFormat.linesTitle')"
            @click="toggleLines"
          >
            <JsonIcon name="lines" />{{ t('pages.jsonFormat.lines') }}
          </el-button>
          <el-button size="small" text :title="t('pages.jsonFormat.copyTitle')" :disabled="!outputText" :icon="CopyDocument" @click="doCopy">
            <JsonIcon name="copy" />{{ t('pages.jsonFormat.copy') }}
          </el-button>
          <el-button size="small" text :title="t('pages.jsonFormat.downloadTitle')" :disabled="!outputText" :icon="Download" @click="doSave">
            <JsonIcon name="save" />{{ t('pages.jsonFormat.download') }}
          </el-button>
        </div>

        <!-- 状态条 -->
        <div class="json-format__statusbar" :class="`is-${statusKind}`">
          <span class="dot"></span>
          <span class="msg">{{ statusMessage }}</span>
          <span
            class="detail"
            :class="{ clickable: statusKind === 'err' && statusDetailText }"
            @click="statusKind === 'err' && locateError()"
          >{{ statusDetailText }}</span>
        </div>

        <!-- 结果区 -->
        <div class="json-format__out-body">
          <div v-if="resultMode === 'tree'" :key="treeRevision" class="json-format__tree">
            <template v-if="treeModel">
              <TreeNodeRow
                :node="treeModel"
                :folded="folded"
                :is-folded="isFolded"
                @toggle="toggleFold"
                @edit-key="onEditKey"
                @edit-value="onEditValue"
              />
            </template>
            <span v-else class="meta">{{ t('pages.jsonFormat.waiting') }}</span>
          </div>

          <CodeEditor
            v-else
            class="json-format__editor json-format__editor--out"
            :model-value="plainText"
            :language="plainKind"
            :line-numbers="linesVisible"
            readonly
          />
        </div>
      </section>
    </main>
  </div>
</template>

<script lang="ts">
import { defineComponent, h, nextTick, ref as vRef, type PropType } from 'vue'
// 🔴 渲染函数组件里要用词条，只能自己 `useI18n()` ——
//    `<script setup>` 的 `t` 在这个块的作用域里拿不到。
//    这里用**别名**导入，避免与 `<script setup>` 的同名导入冲突。
import { useI18n as useI18nInTree } from 'vue-i18n'
import type { JsonTreeRow as TreeRowShape } from '@/utils/format'

/**
 * 参考工具里的图标路径（逐条照搬，24x24 viewBox，描边式）。
 * 用一张表集中管理，避免在模板里塞一堆重复的 <svg>。
 */
const ICON_PATHS: Record<string, string[]> = {
  // 输入区
  edit: ['M12 20h9', 'M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z'],
  bulb: ['M9 18h6', 'M10 22h4', 'M12 2a7 7 0 0 0-7 7c0 2 .8 3.6 2 5a6 6 0 0 1 2 5h6a6 6 0 0 1 2-5c1.2-1.4 2-3 2-5a7 7 0 0 0-7-7z'],
  trash: ['M3 6h18', 'M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2', 'M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6'],
  // 输出区
  doc: ['M4 22h16a2 2 0 0 0 2-2V4a2 2 0 0 0-2-2H8a2 2 0 0 0-2 2v16a2 2 0 0 1-2 2zm0 0a2 2 0 0 1-2-2v-9c0-1.1.9-2 2-2h4'],
  format: ['M4 6h16', 'M4 12h10', 'M4 18h16', 'M18 10l3 2-3 2', 'M18 14V6'],
  minify: ['M4 6h16', 'M4 12h10', 'M4 18h16', 'M18 10l-3 2 3 2', 'M18 14V6'],
  xml: ['M7 8l-4 4 4 4', 'M17 8l4 4-4 4', 'M13 6l-2 12'],
  fold: ['M8 9l4-4 4 4', 'M8 15l4 4 4-4'],
  expand: ['M8 9l4 4 4-4', 'M8 15l4 4 4-4'],
  lines: ['M4 6h16', 'M4 12h16', 'M4 18h16', 'M11 6v12'],
  copy: ['M9 9h12v12H9z', 'M5 15V5a2 2 0 0 1 2-2h10'],
  save: ['M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4', 'M7 10l5 5 5-5', 'M12 15V3'],
  fullscreen: ['M8 3H5a2 2 0 0 0-2 2v3', 'M21 8V5a2 2 0 0 0-2-2h-3', 'M3 16v3a2 2 0 0 0 2 2h3', 'M16 21h3a2 2 0 0 0 2-2v-3'],
}

/** 参考工具的图标：24x24、无填充、2px 描边、圆头圆角。 */
const JsonIcon = defineComponent({
  name: 'JsonIcon',
  props: {
    name: { type: String, required: true },
  },
  /** 准备环境。 */
  setup(props) {
    return () =>
      h(
        'svg',
        {
          class: 'json-format__icon',
          viewBox: '0 0 24 24',
          fill: 'none',
          stroke: 'currentColor',
          'stroke-width': 2,
          'stroke-linecap': 'round',
          'stroke-linejoin': 'round',
          'aria-hidden': 'true',
        },
        (ICON_PATHS[props.name] ?? []).map((d) => h('path', { d })),
      )
  },
})

/**
 * 递归树行 —— 用渲染函数实现（模板里自己引用自己有循环类型问题）。
 * 结构对照参考工具 `buildNode`：箭头 + 键 + 大括号 + 项数 + 子节点 + 闭合括号。
 *
 * 🔴 折叠必须靠 **DOM 事件冒泡拦截**，不能靠"子节点 emit → 逐级 re-emit"：
 *    后者会把子行的点击一路冒泡给所有祖先行，点一个子节点就把整棵树全折叠了。
 *    参考工具同样是在行上 `e.stopPropagation()`（见其 `buildNode`）。
 *
 * 就地编辑（对照参考工具 `beginEdit / startEditKey / startEditValue`）：
 *   点键名 → 变输入框改键名；点标量值 → 变输入框改值。
 *   Enter / 失焦提交，Esc 取消；取消或未改动则原样恢复。
 *   编辑框自身的事件都必须 stopPropagation，否则会误触折叠。
 */
const TreeNodeRow = defineComponent({
  name: 'TreeNodeRow',
  props: {
    node: { type: Object as PropType<TreeRowShape>, required: true },
    folded: { type: Object as PropType<Record<string, boolean>>, required: true },
    isFolded: { type: Function as PropType<(node: TreeRowShape) => boolean>, required: true },
  },
  emits: ['toggle', 'edit-key', 'edit-value'],
  /** 准备环境。 */
  setup(props, { emit }) {
    /**
     * 🔴 渲染函数组件里自己取词条 —— `<script setup>` 的 `t` 拿不到。
     *    `useI18n()` 无本地词条时返回**全局 composer**，切语言会跟着重渲染。
     */
    const { t } = useI18nInTree()

    /** 当前正在编辑的字段：`key` / `val` / null */
    const editing = vRef<'key' | 'val' | null>(null)
    /** 编辑框 DOM 引用，挂载后自动聚焦并全选 */
    const editorEl = vRef<HTMLInputElement | null>(null)

    /** 聚焦编辑器。 */
    function focusEditor(el: Element | { $el?: Element } | null): void {
      void nextTick(() => {
        const node = (el as { $el?: Element })?.$el instanceof HTMLInputElement
          ? ((el as { $el: Element }).$el as HTMLInputElement)
          : (editorEl.value as HTMLInputElement | null)
        if (node) {
          node.focus()
          node.select()
        }
      })
    }

    /** 构造编辑器。 */
    function makeEditor(prefill: string, onCommit: (raw: string) => void, onCancel: () => void) {
      return h('input', {
        ref: editorEl,
        class: 'inline-edit',
        type: 'text',
        value: prefill,
        spellcheck: false,
        // 各事件都阻止冒泡 —— 否则会连带触发行折叠
        onClick: (event: MouseEvent) => event.stopPropagation(),
        onPointerdown: (event: PointerEvent) => event.stopPropagation(),
        onMousedown: (event: MouseEvent) => event.stopPropagation(),
        onKeydown: (event: KeyboardEvent) => {
          event.stopPropagation()
          if (event.key === 'Enter') {
            editing.value = null
            onCommit((event.target as HTMLInputElement).value)
          } else if (event.key === 'Escape') {
            editing.value = null
            onCancel()
          }
        },
        onBlur: (event: FocusEvent) => {
          // 失焦即提交（与参考工具一致）
          editing.value = null
          onCommit((event.target as HTMLInputElement).value)
        },
        onVnodeMounted: (vnode) => focusEditor(vnode.el as Element | null),
      })
    }

    /** 键名节点（可编辑） */
    function makeKey(node: TreeRowShape, text: string) {
      return h(
        'span',
        {
          class: ['key', node.isIndex ? 'idx' : ''],
          title: node.isIndex ? '' : t('pages.jsonFormat.tree.editKeyTitle'),
          onClick: node.isIndex
            ? undefined
            : (event: MouseEvent) => {
                event.stopPropagation()
                editing.value = 'key'
              },
        },
        text,
      )
    }

    /**
     * 编辑键名时的预填文本 —— 去掉展示用的包裹双引号。
     * `keyLabel` 是为**展示**拼的（对象键带头尾引号），编辑框里只该出现键名本身。
     */
    function keyDraft(node: TreeRowShape): string {
      return node.isIndex ? node.keyLabel : normalizeJsonKey(node.keyLabel)
    }

    return () => {
      const node = props.node
      const parts: ReturnType<typeof h>[] = []

      if (node.container) {
        const isArr = node.container === 'array'
        const collapsed = props.isFolded(node)

        parts.push(h('span', { class: 'toggle' }, collapsed ? '\u25b8' : '\u25be'))

        if (node.keyLabel) {
          const label = editing.value === 'key'
            ? makeEditor(
                keyDraft(node),
                (raw) => emit('edit-key', node, raw),
                () => emit('edit-key', node, null),
              )
            : makeKey(node, `${node.keyLabel}: `)
          parts.push(label)
        }

        parts.push(h('span', { class: 'brace' }, isArr ? '[' : '{'))
        parts.push(h('span', { class: 'meta' }, ` ${t('pages.jsonFormat.tree.itemCount', { count: node.size })} `))

        if (!collapsed) {
          parts.push(
            h(
              'div',
              { class: 'children' },
              node.children.map((child) =>
                h(TreeNodeRow, {
                  node: child,
                  folded: props.folded,
                  isFolded: props.isFolded,
                  onToggle: (target: TreeRowShape) => emit('toggle', target),
                  onEditKey: (target: TreeRowShape, raw: string | null) => emit('edit-key', target, raw),
                  onEditValue: (target: TreeRowShape, raw: string | null) => emit('edit-value', target, raw),
                }),
              ),
            ),
          )
        }

        parts.push(h('span', { class: 'brace' }, isArr ? ']' : '}'))

        return h(
          'div',
          {
            class: ['row', isArr ? 'arr' : 'obj'],
            'data-path': JSON.stringify(node.path),
            // 只折叠"自己这一行"，并阻止冒泡 —— 否则祖先行会被连带折叠
            onClick: (event: MouseEvent) => {
              event.stopPropagation()
              emit('toggle', node)
            },
          },
          parts,
        )
      }

      if (node.keyLabel) {
        const label = editing.value === 'key'
          ? makeEditor(
              keyDraft(node),
              (raw) => emit('edit-key', node, raw),
              () => emit('edit-key', node, null),
            )
          : makeKey(node, `${node.keyLabel}: `)
        parts.push(label)
      }

      if (editing.value === 'val') {
        parts.push(
          makeEditor(
            // 预填**不带引号**的原文：引号只是 JSON 的展示语法，编辑时不该出现
            node.scalarRawText,
            (raw) => emit('edit-value', node, raw),
            () => emit('edit-value', node, null),
          ),
        )
      } else {
        parts.push(
          h(
            'span',
            {
              class: ['val', node.scalarKind ?? 'nul'],
              title: t('pages.jsonFormat.tree.editValueTitle'),
              onClick: (event: MouseEvent) => {
                event.stopPropagation()
                editing.value = 'val'
              },
            },
            node.scalarText,
          ),
        )
      }

      // 标量行的点击同样不能冒泡到祖先行
      return h('div', { class: 'row', onClick: (event: MouseEvent) => event.stopPropagation() }, parts)
    }
  },
})

export default { components: { TreeNodeRow, JsonIcon } }
</script>

<style scoped lang="scss">
/*
 * JSON 格式化 —— 与项目其它页面保持同一套骨架：
 *   el-card / pane-header / pane-actions / el-tag 统计 / el-button size="small"
 * 颜色一律走 --el-* / --yd-* token（见 styles/_themes.scss）。
 *
 * ⚠️ 本页在外壳里**不设页面标题**（标题由外壳标题栏承担）；
 *    仅保留一条统计行。
 */
.json-format {
  --jf-line-height: 1.6;
  --jf-status-h: 32px;

  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;

  &.is-fullscreen {
    position: fixed;
    inset: 0;
    z-index: 3000;
    padding: var(--yd-pad, 12px);
    background: var(--el-bg-color-page);

    .json-format__stats {
      display: none;
    }
    .json-format__workspace {
      flex: 1;
    }
  }
}

/* ===== 统计行 ===== */
.json-format__stats {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  gap: 8px;
}

.json-format__spacer {
  flex: 1 1 0;
  min-width: 0;
}

/* ===== 主体：左输入 / 分隔条 / 右输出 ===== */
.json-format__workspace {
  display: flex;
  flex: 1;
  min-height: 0;
}

.json-format__pane {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  background: var(--el-bg-color);
  border: var(--yd-border, 1px solid var(--el-border-color));
  border-radius: var(--yd-radius-md, 6px);
  overflow: hidden;

  &--input {
    flex: 0 0 38%;
  }

  &--output {
    flex: 1 1 auto;
  }
}

.json-format__pane-head {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px;
  min-height: 40px;
  padding: 4px 12px;
  border-bottom: var(--yd-border-subtle, 1px solid var(--el-border-color-lighter));
  background: var(--el-fill-color-lighter);

  /*
   * 🔴 工具栏按钮较多（格式化/压缩/转XML/折叠/行号/复制/下载/全屏），
   *    右栏一窄就会溢出。**必须换行**，不能用 overflow:hidden ——
   *    否则末尾的「下载」「全屏」会被裁掉，看起来像"按钮被删了"。
   */
  .el-button + .el-button {
    margin-left: 0;
  }

  /* 按钮内的图标与文字之间留一点气口 */
  :deep(.el-button > span) {
    display: inline-flex;
    align-items: center;
    gap: 4px;
  }
}

/* 参考工具的描边图标（随按钮文字颜色走） */
.json-format__icon {
  width: 14px;
  height: 14px;
  flex-shrink: 0;
}

.json-format__pane-title {
  margin-right: 4px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
  white-space: nowrap;
}

.json-format__switch {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  cursor: pointer;
  white-space: nowrap;

  input {
    width: 14px;
    height: 14px;
    accent-color: var(--el-color-primary);
    cursor: pointer;
  }
}

/* ===== 编辑区 ===== */
/* 输入/输出都用 CodeEditor（CodeMirror 6）：语法高亮 + 行号 + 括号匹配都在组件内部，
   页面只负责让它撑满分栏（行号槽由 :line-numbers 控制，不再自绘 gutter） */
.json-format__editor {
  flex: 1;
  min-width: 0;
  min-height: 0;

  &--out {
    height: 100%;
  }
}

/* ===== 状态条 ===== */
.json-format__statusbar {
  height: var(--jf-status-h);
  flex-shrink: 0;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 0 12px;
  border-bottom: var(--yd-border-subtle, 1px solid var(--el-border-color-lighter));
  font-size: var(--yd-font-xs);
  white-space: nowrap;
  overflow: hidden;

  .dot {
    width: 8px;
    height: 8px;
    border-radius: 50%;
    flex-shrink: 0;
  }

  .msg {
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .detail {
    margin-left: auto;
    flex-shrink: 0;
    color: var(--el-text-color-secondary);

    &.clickable {
      cursor: pointer;
      text-decoration: underline;
    }
  }

  &.is-ok {
    color: var(--el-color-success);
    background: var(--el-color-success-light-9);

    .dot {
      background: var(--el-color-success);
    }
  }

  &.is-err {
    color: var(--el-color-danger);
    background: var(--el-color-danger-light-9);

    .dot {
      background: var(--el-color-danger);
    }

    .detail {
      color: var(--el-color-danger);
    }
  }

  &.is-idle {
    color: var(--el-text-color-secondary);
    background: var(--el-fill-color-lighter);

    .dot {
      background: var(--el-text-color-placeholder);
    }
  }
}

/* ===== 结果区 ===== */
.json-format__out-body {
  display: flex;
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.json-format__tree {
  flex: 1;
  min-width: 0;
  padding: 8px 12px 24px;
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  line-height: var(--jf-line-height);

  :deep(.row) {
    white-space: pre-wrap;
    word-break: break-all;
  }

  :deep(.row.obj),
  :deep(.row.arr) {
    cursor: pointer;
    user-select: none;
  }

  :deep(.row.obj:hover),
  :deep(.row.arr:hover) {
    background: var(--el-fill-color-light);
    border-radius: var(--yd-radius-sm, 4px);
  }

  :deep(.children) {
    margin-left: 22px;
    padding-left: 8px;
    border-left: var(--yd-border-subtle, 1px solid var(--el-border-color-lighter));
  }

  :deep(.toggle) {
    display: inline-block;
    width: 14px;
    font-size: var(--yd-font-xs);
    text-align: center;
    color: var(--el-text-color-secondary);
    flex-shrink: 0;
  }

  :deep(.key) {
    color: var(--el-color-primary);
  }

  :deep(.val) {
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color-light);
      border-radius: var(--yd-radius-xs, 3px);
    }
  }

  /* 就地编辑输入框（点键 / 点值后就地替换） */
  :deep(.inline-edit) {
    min-width: 60px;
    padding: 0 3px;
    border: 1px solid var(--el-color-primary-light-5);
    border-radius: var(--yd-radius-xs, 3px);
    outline: 0;
    background: var(--el-bg-color);
    color: inherit;
    font: inherit;
    box-shadow: 0 0 0 2px var(--el-color-primary-light-9);
  }

  :deep(.val.str) {
    color: var(--el-color-success);
  }
  :deep(.val.num) {
    color: var(--el-color-warning);
  }
  :deep(.val.bool) {
    color: var(--el-color-danger);
  }
  :deep(.val.nul) {
    color: var(--el-text-color-secondary);
  }

  :deep(.brace) {
    color: var(--el-text-color-regular);
  }

  :deep(.meta) {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

/* ===== 分隔条 ===== */
.json-format__divider {
  width: 12px;
  flex-shrink: 0;
  position: relative;
  cursor: col-resize;
  background: transparent;

  &::after {
    content: '';
    position: absolute;
    left: 5px;
    top: 0;
    bottom: 0;
    width: 2px;
    border-radius: 1px;
    background: transparent;
    transition: background 0.12s;
  }

  &:hover::after {
    background: var(--el-color-primary-light-5);
  }
}
</style>
