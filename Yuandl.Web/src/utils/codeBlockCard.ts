/**
 * 代码块卡片（One Dark 外观）+ 复制能力
 * ----------------------------------------------------------------------------
 * 视觉规范与官网 portal（E:\源动力官网\Yuandl.Web packages/shared-utils/code-block.ts
 * + apps/portal-web/src/styles/markdown.scss）同源：固定深色 macOS 窗口卡 ——
 * 三色圆点 + 语言标签 + 「复制」按钮。
 *
 * ## 为什么不照搬官网的「包裹 DOM」方案
 * 官网两条渲染管线（markdown-it / 消毒后二次高亮）产出的预览 DOM 是只读的，
 * 可以随便包一层 `div.code-block`。Vditor 不行——源码级确认过三处结构依赖：
 *   · `showCode.ts` 用 `previewElement.previousElementSibling` 找编辑区节点；
 *   · `index.css` 的 `.vditor-wysiwyg__block pre:first-child / :last-child`
 *     按子元素位置排版；
 *   · `showCode` 还读 `previewElement.firstElementChild` 判断图表类型。
 * 因此这里对 Vditor 管理的 DOM **零结构侵入**：
 *   · 只往展示态 `pre` 上加 class + `data-code-lang` 属性；
 *   · 圆点 / 语言标签用伪元素画（`::before` / `::after` + `attr()`）;
 *   · 复制按钮追加为 `pre` 的**最后一个**子元素（first-child 相关检查不受影响）。
 *
 * ## 复制为什么用事件委托
 * 与官网 code-block-copy.ts 同理：`pre` 会被 Vditor 周期性重建（每次输入都重渲染），
 * 逐个绑定必然漏；在 document 上挂一次 click + `closest()` 认领，一次安装永久生效。
 */

import { VDITOR_DIST } from '@/utils/vditorAssets'

/** 语言别名 → 顶栏展示名。未收录直接大写原样展示。 */
const CODE_LANG_LABELS: Record<string, string> = {
  csharp: 'C#',
  cs: 'C#',
  dotnet: 'C#',
  js: 'JavaScript',
  javascript: 'JavaScript',
  ts: 'TypeScript',
  typescript: 'TypeScript',
  jsx: 'JSX',
  tsx: 'TSX',
  vue: 'Vue',
  html: 'HTML',
  xml: 'XML',
  css: 'CSS',
  scss: 'SCSS',
  less: 'Less',
  json: 'JSON',
  yaml: 'YAML',
  yml: 'YAML',
  sql: 'SQL',
  bash: 'Shell',
  sh: 'Shell',
  shell: 'Shell',
  zsh: 'Shell',
  console: 'Shell',
  powershell: 'PowerShell',
  ps1: 'PowerShell',
  bat: 'Batch',
  python: 'Python',
  py: 'Python',
  java: 'Java',
  go: 'Go',
  rust: 'Rust',
  cpp: 'C++',
  c: 'C',
  php: 'PHP',
  md: 'Markdown',
  markdown: 'Markdown',
  text: 'Text',
  plaintext: 'Text',
}

/** 由渲染器接管、不做成代码卡片的「图表类」语言（内容是图形不是源码）。 */
const GRAPH_LANGS = new Set([
  'mermaid',
  'flowchart',
  'echarts',
  'mindmap',
  'markmap',
  'plantuml',
  'smiles',
  'abc',
  'graphviz',
  'math',
])

/** 顶栏标签文案；空语言退回 TEXT。 */
function codeLangLabel(lang: string): string {
  const normalized = lang.trim()
  if (!normalized) return 'TEXT'
  return CODE_LANG_LABELS[normalized.toLowerCase()] ?? normalized.toUpperCase()
}

/** 从 code 元素的 class（language-xxx）取语言标识。 */
function langOf(code: Element): string {
  const match = /language-([\w+#-]+)/.exec(code.className)
  return match?.[1] ?? ''
}

/** 剪贴板写入：clipboard API 优先，非安全上下文降级 execCommand（与官网实现一致）。 */
async function writeClipboard(text: string): Promise<boolean> {
  const clip = globalThis.navigator?.clipboard
  if (clip && typeof clip.writeText === 'function') {
    try {
      await clip.writeText(text)
      return true
    } catch {
      // 权限被拒 / 非安全上下文 → 落到下面的兜底
    }
  }

  const ta = document.createElement('textarea')
  ta.value = text
  ta.setAttribute('readonly', '')
  ta.style.position = 'fixed'
  ta.style.top = '-9999px'
  ta.style.opacity = '0'
  document.body.appendChild(ta)
  ta.select()
  let ok = false
  try {
    ok = document.execCommand('copy')
  } catch {
    ok = false
  }
  document.body.removeChild(ta)
  return ok
}

/** 安装标记：HMR / 多实例只挂一个监听 */
const COPY_INSTALL_FLAG = '__yuandlMdCodeCopyInstalled'
/** 「已复制」反馈时长（毫秒） */
const COPY_FEEDBACK_MS = 1600

// ---------------------------------------------------------------------------
// 预览代码块高亮（自管，绕开 Vditor hljs 管线的两个坑）
// ---------------------------------------------------------------------------
// 坑 1：Vditor 4.0.0 构造时直入 sv 模式，首帧渲染可能不加载 hljs 脚本
//       （wysiwyg→sv 直切实测复现：预览代码块一直是纯文本）。
// 坑 2：其 tokenize 循环用 `className.replace("language-", "")` 取语言，代码块
//       一旦带上 hljs 类就解析成 "js hljs" → getLanguage 失败 → 降级 plaintext，
//       把已有 token span 整个洗掉。所以我们绝不给 code 加 hljs 类、也绝不调用
//       它的 highlightRender，改为自己同步 token 化：
//       · 语言用正则取第一个 language-xxx（不受额外类干扰）；
//       · data-md-hl 标记保证幂等（MutationObserver 反复进入不会死循环）；
//       · 即使 Vditor 之后重算（语言解析仍正确），结果一致，无冲突。

/** hljs 全局对象（Vditor / 本模块注入脚本后挂在 window 上）。 */
interface HljsGlobal {
  getLanguage: (lang: string) => unknown
  highlight: (code: string, option: { language: string; ignoreIllegals?: boolean }) => { value: string }
}

function getHljs(): HljsGlobal | null {
  const hljs = (globalThis as { hljs?: HljsGlobal }).hljs
  return hljs && typeof hljs.highlight === 'function' ? hljs : null
}

/** 本模块自注入脚本的 id（独立于 Vditor 的 vditorHljsScript，避免加载竞态）。 */
const HLJS_SCRIPT_ID = 'yuandlMdHljsScript'
// 🔴 原来写死 `https://unpkg.com/vditor@4.0.0`：断网 / 网络受限时脚本 404，
//    代码块永远不高亮，且 Markdown 编辑器跟着起不来。改走随包分发的本地资源，
//    详见 `utils/vditorAssets.ts`。

/**
 * 确保 window.hljs 就绪，就绪后回调 onReady。
 * 已就绪 → 同步回调；Vditor 已在加载（有 vditorHljsScript 标签）→ 等它的脚本
 * 生效（轮询）；否则注入本模块自己的脚本标签。
 */
export function ensureHljsLoaded(onReady: () => void): void {
  if (getHljs()) {
    onReady()
    return
  }

  // Vditor 自己的标签已在加载：轮询等它生效，不重复注入
  if (document.getElementById('vditorHljsScript') || document.getElementById(HLJS_SCRIPT_ID)) {
    const started = Date.now()
    const poll = (): void => {
      if (getHljs()) {
        onReady()
      } else if (Date.now() - started < 10_000) {
        window.setTimeout(poll, 200)
      }
    }
    window.setTimeout(poll, 200)
    return
  }

  const script = document.createElement('script')
  script.id = HLJS_SCRIPT_ID
  script.src = `${VDITOR_DIST}/js/highlight.js/highlight.min.js?v=11.7.0`
  script.onload = onReady
  script.onerror = onReady // 失败也要了结等待方（下次装饰会重试）
  document.head.appendChild(script)
}

/**
 * 给 root（预览窗格）内的代码块做语法高亮。
 *
 * @returns 是否全部就绪（hljs 可用且无需再等）。false = hljs 脚本未加载，
 *          调用方应安排 ensureHljsLoaded 后重试。
 */
export function highlightPreviewCodes(root: HTMLElement): boolean {
  const hljs = getHljs()
  let ready = true

  root.querySelectorAll<HTMLElement>('pre > code').forEach((code) => {
    if (code.dataset.mdHl === '1') {
      return
    }
    const match = /language-([\w#+-]+)/.exec(code.className)
    const lang = match?.[1]?.toLowerCase() ?? ''
    // 图表类语言交给各自渲染器，不参与 token 化
    if (!match || GRAPH_LANGS.has(lang)) {
      code.dataset.mdHl = '1'
      return
    }
    if (!hljs) {
      ready = false
      return
    }
    try {
      const language = hljs.getLanguage(lang) ? lang : 'plaintext'
      code.innerHTML = hljs.highlight(code.textContent ?? '', { language, ignoreIllegals: true }).value
    } catch {
      // 单块高亮失败不阻塞其余代码块
    }
    code.dataset.mdHl = '1'
  })

  return ready
}

/** 复制按钮三态外观切换。 */
function paintCopyButton(btn: HTMLButtonElement, state: 'copy' | 'copied' | 'failed'): void {
  const text = btn.querySelector('.md-code-copy__text')
  const label = state === 'copied' ? '已复制' : state === 'failed' ? '复制失败' : '复制'
  btn.classList.toggle('is-copied', state === 'copied')
  btn.classList.toggle('is-failed', state === 'failed')
  if (text) text.textContent = label
}

/**
 * 安装代码块复制能力（整个应用只需调一次；组件 onMounted 里调用）。
 * document 级事件委托：pre 会被 Vditor 周期性重建，逐个绑定必然漏。
 */
export function installCodeBlockCopy(doc: Document = document): void {
  const flag = doc as unknown as Record<string, boolean | undefined>
  if (flag[COPY_INSTALL_FLAG]) return
  flag[COPY_INSTALL_FLAG] = true

  const timers = new WeakMap<HTMLButtonElement, ReturnType<typeof setTimeout>>()

  doc.addEventListener('click', (event) => {
    const target = event.target
    if (!(target instanceof Element)) return

    const btn = target.closest<HTMLButtonElement>('.md-code-copy')
    if (!btn) return

    // 只取 <code> 的 textContent：顶栏圆点 / 语言标签 / 按钮文案不会混进剪贴板
    const code = btn.closest('pre')?.querySelector('code')
    if (!code) return

    void writeClipboard(code.textContent ?? '').then((ok) => {
      paintCopyButton(btn, ok ? 'copied' : 'failed')
      const prev = timers.get(btn)
      if (prev) clearTimeout(prev)
      timers.set(
        btn,
        setTimeout(() => {
          paintCopyButton(btn, 'copy')
          timers.delete(btn)
        }, COPY_FEEDBACK_MS),
      )
    })
  })
}

/**
 * 给 root 容器内的展示态代码块补卡片外观。
 *
 * - 只处理含 `code` 的 `pre`，跳过编辑态 pre 与图表类语言；
 * - 幂等：已标注（`md-code-card`）的跳过，供 MutationObserver 反复调用。
 *
 * ## 编辑态 pre 一律不动（重要）
 * 卡片外观只属于「预览」。Vditor 里下面这些 pre 是编辑表面，装饰它们会直接
 * 破坏编辑体验（实测：编辑容器本身就是 `<pre class="vditor-reset">`，曾被误当
 * 代码块罩上 One Dark 底色 + 复制按钮）：
 *   · `vditor-reset`            —— 编辑内容容器（wysiwyg / ir / sv 都有，本身就是 pre）；
 *   · `vditor-wysiwyg__pre`     —— wysiwyg 代码块编辑源；
 *   · `vditor-wysiwyg__preview` —— wysiwyg 代码块内联预览；
 *   · `vditor-ir__marker--pre`  —— ir 代码块编辑源；
 *   · `vditor-ir__preview`      —— ir 代码块内联预览。
 * 调用方（MarkdownEditorView）也只在分屏预览模式、且 root 限定为预览窗格时
 * 才调用本函数，这里是双保险。
 *
 * @param copy 是否追加「复制」按钮（导出图片时不加——图片里的按钮点不了）。
 */
export function decorateCodeBlocks(root: HTMLElement, copy = true): void {
  const EDIT_PRE_CLASSES = [
    'vditor-reset',
    'vditor-wysiwyg__pre',
    'vditor-wysiwyg__preview',
    'vditor-ir__marker--pre',
    'vditor-ir__preview',
  ]

  const pres = root.querySelectorAll('pre')
  pres.forEach((pre) => {
    if (pre.classList.contains('md-code-card')) return
    // 编辑态 pre 不是「物件」，保持 Vditor 原生编辑外观
    if (EDIT_PRE_CLASSES.some((cls) => pre.classList.contains(cls))) return

    const code = pre.querySelector('code')
    if (!code) return

    const lang = langOf(code)
    if (GRAPH_LANGS.has(lang.toLowerCase())) return

    pre.classList.add('md-code-card')
    pre.dataset.codeLang = codeLangLabel(lang)

    if (!copy) return
    // 追加为最后一个子元素：Vditor 对 pre 的 first-child / previous-sibling 检查不受影响
    if (!pre.querySelector(':scope > .md-code-copy')) {
      const btn = document.createElement('button')
      btn.type = 'button'
      btn.className = 'md-code-copy'
      btn.title = '复制'
      const span = document.createElement('span')
      span.className = 'md-code-copy__text'
      span.textContent = '复制'
      btn.appendChild(span)
      pre.appendChild(btn)
    }
  })
}
