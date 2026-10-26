import type { EditorView } from '@codemirror/view'

/**
 * CodeMirror 视图登记表（`.cm-editor` DOM → EditorView）
 * ----------------------------------------------------------------------------
 * 为什么需要它：桌面化行为（右键菜单的剪切/粘贴、Ctrl+A 全选）只有拿到
 * `EditorView` 才能精准改文档；而 CodeMirror 是**按页懒加载**的（`CodeEditor.vue`
 * 只在打开代码类页面时才把 60KB 的 chunk 拉进来）。
 *
 * 如果直接在 `desktopShell.ts` 里 `import { EditorView } from '@codemirror/view'`，
 * 核心包就会被并进**首屏主包**，等于把懒加载白做了。这里只存引用、不 import 运行时代码
 * （`import type` 编译后会被完全擦除），主包零增长。
 */
const views = new WeakMap<Element, EditorView>()

/** 注册代码编辑器视图。 */
export function registerCodeEditorView(host: Element, view: EditorView): void {
  views.set(host, view)
}

/** 注销代码编辑器视图。 */
export function unregisterCodeEditorView(host: Element): void {
  views.delete(host)
}

/** 查找代码编辑器视图。 */
export function findCodeEditorView(node: Element | null): EditorView | null {
  const editor = node?.closest('.cm-editor')
  return editor ? (views.get(editor) ?? null) : null
}
