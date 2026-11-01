<script setup lang="ts">
/**
 * 代码编辑器（CodeMirror 6）
 * ----------------------------------------------------------------------------
 * 替换格式化类页面原来的 `<el-input type="textarea">`：在原有编辑能力之上补
 * **语法高亮 / 行号 / 括号匹配 / 折叠 / 撤销历史 / Ctrl+F 搜索**。
 *
 * ## 用法
 * ```vue
 * <CodeEditor v-model="input" language="json" placeholder="粘贴 JSON" />
 * <CodeEditor v-model="output" language="sql" readonly />
 * ```
 *
 * ## 设计要点
 * · **v-model 双向**：内部监听 docChanged 往外 emit；外部赋值（格式化结果、示例、
 *   拖入文件）通过对比文档内容再 dispatch，避免回环；
 * · **语言异步加载**：语言包动态 import（见 `utils/codeLanguages.ts`），只加载当前
 *   语言；切换语言走 Compartment reconfigure，不重建编辑器（保留撤销栈与光标）；
 * · **只读模式**用 `EditorState.readOnly + editable(false)`：可选中等仍能滚动、复制、
 *   搜索，不会误改结果；
 * · **配色全走 CSS**（`styles/code-editor.scss`）：容器与 token 都用变量，`html.dark`
 *   下切一套 One Dark 色板，四个主题自动跟随。
 */
import { Compartment, EditorState, type Extension } from '@codemirror/state'
import {
  EditorView,
  crosshairCursor,
  drawSelection,
  dropCursor,
  highlightActiveLine,
  highlightActiveLineGutter,
  highlightSpecialChars,
  keymap,
  lineNumbers,
  placeholder as cmPlaceholder,
  rectangularSelection,
} from '@codemirror/view'
import { defaultKeymap, history, historyKeymap, indentWithTab } from '@codemirror/commands'
import {
  HighlightStyle,
  bracketMatching,
  foldGutter,
  foldKeymap,
  indentOnInput,
  indentUnit,
  syntaxHighlighting,
} from '@codemirror/language'
import { closeBrackets, closeBracketsKeymap } from '@codemirror/autocomplete'
import { highlightSelectionMatches, searchKeymap } from '@codemirror/search'
import { tags as t } from '@lezer/highlight'
import type { KeyBinding } from '@codemirror/view'
import { useKindGuard } from '@/composables/useKindGuard'
import { loadLanguage, type CodeLanguage } from '@/utils/codeLanguages'
import { registerCodeEditorView, unregisterCodeEditorView } from '@/utils/cmRegistry'
import '@/styles/code-editor.scss'

const props = withDefaults(
  defineProps<{
    modelValue: string
    /** 语法高亮语言；传 `null` 表示纯文本（不加载任何语言包） */
    language: CodeLanguage | null
    readonly?: boolean
    /**
     * 纯展示模式（代码截图预览等"物件"场景）：
     * 不挂活动行高亮、自绘选区、选区匹配高亮 —— 点击不会产生任何焦点态背景，
     * 配合外层 user-select:none 即完全不可选中。与 readonly 同用。
     */
    decorative?: boolean
    lineNumbers?: boolean
    placeholder?: string
    /**
     * 额外扩展（如按库表结构动态生成的补全源）。
     *
     * 🔴 用 `shallowRef` 语义传入并把变化当成「整体替换」：语言补全源通常是
     * 由**异步拉到的元数据**算出来的，内容一变就要重建扩展，不能就地 mutate
     * （Compartment.reconfigure 只认引用变化）。
     */
    extraExtensions?: Extension
    /** 额外按键映射（优先级高于内置 defaultKeymap） */
    extraKeymap?: KeyBinding[]
  }>(),
  { readonly: false, decorative: false, lineNumbers: true, placeholder: '' },
)

const emit = defineEmits<{ 'update:modelValue': [value: string] }>()

const host = ref<HTMLDivElement | null>(null)
let view: EditorView | null = null

/** 各可变能力的隔间：改配置只 reconfigure，不重建编辑器 */
const languageCompartment = new Compartment()
const readonlyCompartment = new Compartment()
const lineNumbersCompartment = new Compartment()
const placeholderCompartment = new Compartment()
const extraCompartment = new Compartment()
const extraKeymapCompartment = new Compartment()

/** 语言异步加载的竞态令牌：连续切语言时只认最后一次 */
let languageToken = 0

const { guard: guardKind, reset: resetKindGuard } = useKindGuard()

let kindCheckTimer: number | undefined

/**
 * 内容类型错配提示（防抖 600ms）。
 *
 * 场景：把 HTML 粘进 JS 格式化器、把 SQL 粘进 JSON 工具 —— 至少给一句人话提示，
 * 而不是只让解析器抛语法错误。**只提示不阻断**：识别是启发式的，
 * 误判时用户照常继续输入即可；同一「语言 + 检测类型」组合只提示一次。
 */
function scheduleKindCheck(text: string): void {
  if (props.readonly || props.decorative || !props.language) return
  window.clearTimeout(kindCheckTimer)
  kindCheckTimer = window.setTimeout(() => {
    if (props.language) guardKind(text, props.language)
  }, 600)
}

/**
 * token 配色（颜色本体在 styles/code-editor.scss 里，靠 CSS 类区分明暗）。
 * 覆盖 CJK 场景常见 token：关键字/字符串/数字/注释/函数/类型/属性/变量/运算符。
 */
const highlightStyle = HighlightStyle.define([
  { tag: [t.keyword, t.operatorKeyword, t.modifier, t.controlKeyword, t.definitionKeyword], class: 'cm-hl-keyword' },
  { tag: [t.string, t.special(t.string), t.regexp, t.character], class: 'cm-hl-string' },
  { tag: [t.number, t.bool, t.null, t.atom], class: 'cm-hl-number' },
  { tag: [t.comment, t.lineComment, t.blockComment, t.docComment], class: 'cm-hl-comment' },
  { tag: [t.function(t.variableName), t.function(t.propertyName), t.macroName], class: 'cm-hl-function' },
  { tag: [t.typeName, t.className, t.namespace, t.tagName, t.standard(t.tagName)], class: 'cm-hl-type' },
  { tag: [t.propertyName, t.attributeName, t.attributeValue], class: 'cm-hl-property' },
  { tag: [t.variableName, t.name, t.labelName, t.definition(t.variableName)], class: 'cm-hl-variable' },
  { tag: [t.operator, t.derefOperator], class: 'cm-hl-operator' },
  { tag: [t.punctuation, t.bracket, t.separator], class: 'cm-hl-punct' },
  { tag: [t.meta, t.annotation, t.processingInstruction], class: 'cm-hl-meta' },
  { tag: [t.invalid], class: 'cm-hl-invalid' },
])

/** 只读扩展：可滚动/可复制，但内容不可编辑 */
function readonlyExtensions(readonly: boolean): Extension {
  return readonly ? [EditorState.readOnly.of(true), EditorView.editable.of(false)] : []
}

/** 行号 + 活动行槽（关掉行号时一并去掉槽上的高亮） */
function lineNumberExtensions(show: boolean): Extension {
  return show ? [lineNumbers(), highlightActiveLineGutter()] : []
}

/** 应用语言。 */
async function applyLanguage(language: CodeLanguage | null): Promise<void> {
  languageToken += 1
  const token = languageToken
  // 换语言后重新允许提示（同一份内容在新工具里仍可能是不匹配的）
  resetKindGuard()
  // null = 纯文本：不加载任何语言包，也清掉上一门语言的高亮
  if (!language) {
    if (view && token === languageToken) {
      view.dispatch({ effects: languageCompartment.reconfigure([]) })
    }
    return
  }
  const extension = await loadLanguage(language)
  if (!view || token !== languageToken) {
    return
  }
  view.dispatch({ effects: languageCompartment.reconfigure(extension) })
}

onMounted(() => {
  if (!host.value) {
    return
  }

  const state = EditorState.create({
    doc: props.modelValue,
    extensions: [
      lineNumbersCompartment.of(lineNumberExtensions(props.lineNumbers)),
      history(),
      ...(props.decorative ? [] : [drawSelection()]),
      dropCursor(),
      rectangularSelection(),
      crosshairCursor(),
      highlightSpecialChars(),
      EditorState.allowMultipleSelections.of(true),
      indentOnInput(),
      indentUnit.of('  '),
      bracketMatching(),
      closeBrackets(),
      // 纯展示模式：不挂活动行 / 选区 / 选区匹配高亮（这三个是"点击出现高亮背景
      // 且焦点离开仍残留"的来源），只保留语法着色
      ...(props.decorative
        ? []
        : [highlightActiveLine(), drawSelection(), highlightSelectionMatches()]),
      foldGutter(),
      syntaxHighlighting(highlightStyle),
      keymap.of([
        ...(props.extraKeymap ?? []),
        ...closeBracketsKeymap,
        ...defaultKeymap,
        ...searchKeymap,
        ...historyKeymap,
        ...foldKeymap,
        indentWithTab,
      ]),
      extraKeymapCompartment.of([]),
      placeholderCompartment.of(props.placeholder ? cmPlaceholder(props.placeholder) : []),
      readonlyCompartment.of(readonlyExtensions(props.readonly)),
      languageCompartment.of([]),
      extraCompartment.of(props.extraExtensions ?? []),
      EditorView.updateListener.of((update) => {
        if (update.docChanged) {
          const text = update.state.doc.toString()
          emit('update:modelValue', text)
          scheduleKindCheck(text)
        }
      }),
    ],
  })

  view = new EditorView({ state, parent: host.value })
  registerCodeEditorView(view.dom, view)
  void applyLanguage(props.language)
})

onBeforeUnmount(() => {
  window.clearTimeout(kindCheckTimer)
  if (view) {
    unregisterCodeEditorView(view.dom)
    view.destroy()
    view = null
  }
})

// 外部赋值（示例 / 格式化结果 / 拖入文件）→ 同步进编辑器
watch(
  () => props.modelValue,
  (value) => {
    if (!view) {
      return
    }
    const current = view.state.doc.toString()
    if (value === current) {
      return
    }
    view.dispatch({ changes: { from: 0, to: current.length, insert: value } })
  },
)

// 语言切换（如 JS 页在 JS / TS / JSON 之间切换）
watch(() => props.language, (language) => void applyLanguage(language))

watch(
  () => props.readonly,
  (readonly) => {
    view?.dispatch({ effects: readonlyCompartment.reconfigure(readonlyExtensions(readonly)) })
  },
)

watch(
  () => props.lineNumbers,
  (show) => {
    view?.dispatch({ effects: lineNumbersCompartment.reconfigure(lineNumberExtensions(show)) })
  },
)

watch(
  () => props.placeholder,
  (text) => {
    view?.dispatch({
      effects: placeholderCompartment.reconfigure(text ? cmPlaceholder(text) : []),
    })
  },
)

// 额外扩展（SQL 库表补全源）变化 → 整体 reconfigure
watch(
  () => props.extraExtensions,
  (ext) => {
    view?.dispatch({ effects: extraCompartment.reconfigure(ext ?? []) })
  },
)

watch(
  () => props.extraKeymap,
  (keys) => {
    view?.dispatch({ effects: extraKeymapCompartment.reconfigure(keys ? keymap.of(keys) : []) })
  },
)

/** 聚焦元素。 */
function focus(): void {
  view?.focus()
}

/**
 * 把光标定位到指定行列并滚动到可见区域（JSON 页错误定位用）。
 * 行列超出文档范围时收敛到最近的合法位置。
 */
function gotoLine(line: number, column = 1): void {
  if (!view) {
    return
  }
  const total = view.state.doc.lines
  const target = view.state.doc.line(Math.min(Math.max(1, line), total))
  const position = Math.min(target.from + Math.max(0, column - 1), target.to)
  view.dispatch({ selection: { anchor: position }, scrollIntoView: true })
  view.focus()
}

/** 获取值。 */
function getValue(): string {
  return view?.state.doc.toString() ?? props.modelValue
}

defineExpose({ focus, gotoLine, getValue })
</script>

<template>
  <!--
    🔴 `data-i18n-allow-zh` —— 标记「此处允许出现中文」。
    代码编辑器里装的是**用户数据 / 工具数据**（要解析的 JSON、要转换的代码、
    演示用的 spec…），不是界面文案 —— 翻译它们反而会破坏数据本身。
    自动化验证脚本据此把编辑器内的中文排除在「残留文案」之外。
  -->
  <div
    ref="host"
    class="code-editor"
    :class="{ 'is-readonly': readonly }"
    data-i18n-allow-zh
  ></div>
</template>
