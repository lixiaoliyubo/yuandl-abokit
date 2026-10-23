<script setup lang="ts">

/**
 * Markdown 编辑器 —— 基于 Vditor。
 * ----------------------------------------------------------------------------
 * 纯前端能力：Vditor 是浏览器端 Markdown 编辑器（三种模式 + 完整工具栏 +
 * 公式/流程图/表格/代码高亮），不触系统边界 → 全部留在前端。
 *
 * 与宿主的交互只保留两件真正需要原生的能力：
 *   · 图片落地  → `file.writeBase64` 把粘贴/拖入的图片存到本地目录，返回路径插回 md；
 *   · 导出/另存 → `file.pickSave` + `file.writeText`（网页环境降级 Blob 下载）；
 *   · 导出图片  → `file.pickSave` + `file.writeBase64`（网页环境降级 <a download>）。
 *
 * ## 模式
 *   wysiwyg = 所见即所得（默认）｜ ir = 即时渲染（类 Typora）｜ sv = 分屏预览
 *
 * ## 主题
 * 跟随项目 `yd-theme`：`useThemeStore().isDark` → Vditor `theme: 'dark' | 'classic'`。
 * 切换时调 `vditor.setTheme(...)` 热更，无需重建编辑器。
 *
 * ## 图片上传（关键）
 * Vditor 默认把粘贴图片转 base64 内嵌，会让单文件急剧膨胀。这里用 `upload.handler`
 * 拦截：File → base64 → `file.writeBase64` 写到 `图片\Yuandl\markdown\` 目录
 * （时间戳命名），返回本地绝对路径给 Vditor 插入 `![](path)`。
 * 浏览器/网页降级环境（无 file 桥）时退回 base64 内嵌，保证可用。
 */
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import html2canvas from 'html2canvas'
import Vditor from 'vditor'
import 'vditor/dist/index.css'

import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import { hostApi, isDomainAvailable } from '@/api/host'
import { useThemeStore } from '@/stores/theme'
// 代码块卡片（One Dark 外观 + 复制）：全局样式，见 utils/codeBlockCard.ts 的结构约束说明
import { decorateCodeBlocks, ensureHljsLoaded, highlightPreviewCodes, installCodeBlockCopy } from '@/utils/codeBlockCard'
import { VDITOR_CDN } from '@/utils/vditorAssets'
import '@/styles/code-block-card.scss'

const fileBridgeAvailable = isDomainAvailable('file')

const themeStore = useThemeStore()
const isDark = computed(() => themeStore.isDark)

/** 编辑器挂载点（宿主 div）。 */
const editorRef = ref<HTMLDivElement | null>(null)

/** Vditor 实例（null = 尚未初始化）。 */
let vditor: Vditor | null = null

/** 编辑模式：所见即所得 / 即时渲染 / 分屏预览。 */
const mode = ref<'wysiwyg' | 'ir' | 'sv'>('wysiwyg')

/** 当前字数（Vditor counter 回调喂进来）。 */
const wordCount = ref(0)

/** 导出图片进行中（按钮 loading 态）。 */
const exportingImage = ref(false)

// ---------------------------------------------------------------------------
// 拖入 .md / .txt 文件载入
// ---------------------------------------------------------------------------

/** 支持拖入载入的文本文件扩展名（小写）。 */
const TEXT_FILE_EXTS = ['.md', '.markdown', '.txt'] as const

/** 是否有文件正悬停在编辑器上空（投放高亮态）。 */
const dropActive = ref(false)

/** dragenter/dragleave 配对计数（子元素进出会成对触发，计数避免边界闪烁）。 */
let dragDepth = 0

/** 按扩展名判断是否为可载入的文本文件。 */
function isTextFile(name: string): boolean {
  const lower = name.toLowerCase()
  return TEXT_FILE_EXTS.some((ext) => lower.endsWith(ext))
}

/** 文件悬停高亮（capture 阶段：文件拖入优先于 Vditor 自身的拖放逻辑）。 */
function onDragEnterCapture(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  dragDepth += 1
  dropActive.value = true
}

function onDragOverCapture(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  // 持续 preventDefault 才允许 drop 落地
  event.preventDefault()
  dropActive.value = true
}

function onDragLeaveCapture(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  dragDepth = Math.max(0, dragDepth - 1)
  if (dragDepth === 0) {
    dropActive.value = false
  }
}

/** 文件投放：只接管 .md / .markdown / .txt，其余（如图片）放行给 Vditor 原逻辑。 */
function onDropCapture(event: DragEvent): void {
  dragDepth = 0
  dropActive.value = false

  if (!hasDropFiles(event)) {
    return
  }

  const files = extractDropFiles(event)
  const textFile = files.find((file) => isTextFile(file.name))
  if (!textFile) {
    // 非文本文件（图片等）：不拦截，交给 Vditor 内部处理（如图片落地上传）
    return
  }

  event.preventDefault()
  event.stopPropagation()
  void loadDroppedFile(textFile)
}

/** 读取拖入文件的文本内容：宿主内走「路径 → 宿主读文件」（BOM/编码由宿主处理），浏览器降级 File.text()。 */
async function readDroppedFileContent(file: File): Promise<string> {
  if (fileBridgeAvailable) {
    const paths = await resolveDroppedFilePaths([file])
    if (paths.length > 0) {
      const result = await hostApi.file.readText(paths[0])
      return result.text
    }
  }
  return file.text()
}

/** 载入拖入的文本文件：当前有内容时先确认替换，避免误覆盖。 */
async function loadDroppedFile(file: File): Promise<void> {
  let content = ''
  try {
    content = await readDroppedFileContent(file)
  } catch (cause: unknown) {
    ElMessage.error(`读取文件失败：${(cause as Error).message ?? '未知原因'}`)
    return
  }

  // WebView2 里 File 内容可能不可读（size>0 却读出空串）：宁可不载入也不能清空编辑器
  if (content.length === 0 && file.size > 0) {
    ElMessage.error(`无法读取「${file.name}」的内容，请改用「复制粘贴」载入`)
    return
  }

  if (currentMarkdown().trim().length > 0) {
    try {
      await ElMessageBox.confirm(`载入「${file.name}」会替换当前内容，是否继续？`, '载入文件', {
        type: 'warning',
        confirmButtonText: '替换',
        cancelButtonText: '取消',
      })
    } catch {
      return
    }
  }

  // clearStack：载入新文件视作新会话，丢弃旧的撤销栈
  vditor?.setValue(content, true)
  wordCount.value = content.length
  ElMessage.success(`已载入 ${file.name}`)
}

/** 图片落地的本地目录（惰性解析一次）。 */
let imageDir: string | null = null

/** 代码块卡片装饰观察器（见 onMounted / attachCodeCardObserver）。 */
let codeCardObserver: MutationObserver | null = null
/** rAF 去抖标记。 */
let decorateScheduled = false

/**
 * 合并同一帧内的多次 DOM 变更后统一补卡片外观。
 *
 * 卡片（One Dark 外观 + 复制）只属于「预览」：仅分屏预览（sv）模式、且 root
 * 限定为预览窗格 `.vditor-preview` 时装饰。wysiwyg / ir 是编辑态，保持 Vditor
 * 原生编辑外观（hljs 也在 createVditor 里按模式关闭）。
 */
function scheduleDecorate(): void {
  if (decorateScheduled) {
    return
  }
  decorateScheduled = true
  requestAnimationFrame(() => {
    decorateScheduled = false
    if (!editorRef.value || mode.value !== 'sv') {
      return
    }
    const preview = editorRef.value.querySelector<HTMLElement>('.vditor-preview')
defineOptions({ name: "dataformat-markdown" });
    if (!preview) {
      return
    }
    if (!highlightPreviewCodes(preview)) {
      ensureHljsLoaded(() => scheduleDecorate())
    }
    decorateCodeBlocks(preview)
  })
}

/**
 * （重新）挂代码块卡片观察器。
 * 模式切换走 `:key="mode"` 会换全新挂载 div，旧观察器随之失效，必须重挂。
 */
function attachCodeCardObserver(): void {
  codeCardObserver?.disconnect()
  if (!editorRef.value) {
    return
  }
  codeCardObserver = new MutationObserver(scheduleDecorate)
  codeCardObserver.observe(editorRef.value, { childList: true, subtree: true })
}

// ---------------------------------------------------------------------------
// 图片上传
// ---------------------------------------------------------------------------

/**
 * 解析图片落地目录（`图片\Yuandl\markdown\`）。
 * 只在首次上传时向宿主问一次，之后复用。
 */
async function resolveImageDir(): Promise<string | null> {
  if (imageDir !== null) {
    return imageDir
  }

  if (!fileBridgeAvailable) {
    imageDir = ''
    return null
  }

  try {
    const pictures = await hostApi.file.getSpecialFolder('pictures')
    if (!pictures.path) {
      imageDir = ''
      return null
    }

    // 用正斜杠拼，跨层传递不折腾反斜杠转义
    const dir = `${pictures.path.replace(/\\/g, '/').replace(/\/$/, '')}/Yuandl/markdown`
    imageDir = dir
    return dir
  } catch {
    imageDir = ''
    return null
  }
}

/**
 * 把一张图片 File 落到本地目录，返回可插入 md 的路径。
 * 失败 / 无 file 桥时返回 null（调用方退回 base64 内嵌）。
 */
async function persistImage(file: File): Promise<string | null> {
  const dir = await resolveImageDir()
  if (!dir || !fileBridgeAvailable) {
    return null
  }

  try {
    // 时间戳命名：避开中文/特殊字符，也避免同名覆盖
    const ext = (file.name.split('.').pop() || 'png').toLowerCase().replace(/[^a-z0-9]/g, '')
    const safeExt = ['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp'].includes(ext) ? ext : 'png'
    const name = `md-${Date.now()}-${Math.random().toString(36).slice(2, 8)}.${safeExt}`

    // File → base64（Vditor 的 handler 拿到的已经是 File，这里自己读）
    const base64 = await fileToBase64(file)
    if (base64 === null) {
      return null
    }

    const target = `${dir}/${name}`
    await hostApi.file.writeBase64(target, base64)

    // 返回正斜杠的本地绝对路径；Vditor 会把它写进 ![](...) 供预览/导出引用
    return target
  } catch {
    return null
  }
}

/** File → base64（去 data: 前缀）。 */
function fileToBase64(file: File): Promise<string | null> {
  return new Promise((resolve) => {
    const reader = new FileReader()
    reader.onload = () => {
      const result = reader.result
      if (typeof result !== 'string') {
        resolve(null)
        return
      }
      // 去掉 "data:image/png;base64," 前缀，只留裸 base64
      const comma = result.indexOf(',')
      resolve(comma >= 0 ? result.slice(comma + 1) : result)
    }
    reader.onerror = () => resolve(null)
    reader.readAsDataURL(file)
  })
}

// ---------------------------------------------------------------------------
// 导出
// ---------------------------------------------------------------------------

/** 取当前 Markdown 源码。 */
function currentMarkdown(): string {
  return vditor?.getValue() ?? ''
}

/** 复制 Markdown 源码。 */
async function copyMarkdown(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info('当前没有内容可复制')
    return
  }

  try {
    await hostApi.native.copyText(md)
    ElMessage.success('已复制 Markdown 源码')
  } catch {
    try {
      await navigator.clipboard.writeText(md)
      ElMessage.success('已复制 Markdown 源码')
    } catch {
      ElMessage.error('复制失败')
    }
  }
}

/** 导出为 .md 文件。 */
async function exportMarkdown(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info('当前没有内容可导出')
    return
  }

  if (fileBridgeAvailable) {
    try {
      const picked = await hostApi.file.pickSave({
        title: '导出 Markdown',
        filter: 'Markdown 文件 (*.md)|*.md',
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.md') ? picked.path : `${picked.path}.md`
      await hostApi.file.writeText(target, md)
      ElMessage.success('已导出 Markdown 文件')
      return
    } catch (cause: unknown) {
      ElMessage.error(`导出失败：${(cause as Error).message ?? '未知原因'}`)
      return
    }
  }

  // 网页环境降级：Blob 下载
  const blob = new Blob([md], { type: 'text/markdown;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = 'document.md'
  a.click()
  URL.revokeObjectURL(url)
  ElMessage.success('已导出 Markdown 文件')
}

/** 导出为图片：离屏渲染 Markdown（含代码高亮）→ html2canvas 截图 → 保存 PNG。 */
async function exportImage(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info('当前没有内容可导出')
    return
  }

  const dark = isDark.value
  const bg = dark ? '#1e1e1e' : '#ffffff'
  const fg = dark ? '#c9d1d9' : '#24292e'
  const hljsStyle = dark ? 'github-dark' : 'github'

  // 离屏容器：不在视口内但参与布局，html2canvas 才能取到真实渲染样式
  const wrapper = document.createElement('div')
  wrapper.style.cssText = [
    'position:fixed',
    'left:-99999px',
    'top:0',
    'z-index:-1',
    'width:860px',
    'padding:48px',
    'box-sizing:border-box',
    `background:${bg}`,
    `color:${fg}`,
    'font-family:"Segoe UI","PingFang SC","Microsoft YaHei",sans-serif',
    'font-size:15px',
    'line-height:1.8',
    'word-break:break-word',
  ].join(';')
  document.body.appendChild(wrapper)

  exportingImage.value = true
  try {
    // 用 Vditor 静态渲染管线：得到与预览一致的 HTML（含 hljs 高亮、KaTeX、流程图等）
    await Vditor.preview(wrapper, md, {
      lang: 'zh_CN',
      mode: dark ? 'dark' : 'light',
      theme: { current: dark ? 'dark' : 'light' },
      hljs: { enable: true, style: hljsStyle, lineNumber: false },
    })
    // 导出图里也带卡片顶栏（圆点 + 语言标签）；不加复制按钮——图片上的按钮点不了
    decorateCodeBlocks(wrapper, false)
    // 等两帧，确保样式与图片解码完成
    await new Promise<void>((resolve) => requestAnimationFrame(() => requestAnimationFrame(() => resolve())))

    const canvas = await html2canvas(wrapper, {
      scale: 2,
      backgroundColor: bg,
      useCORS: true,
      logging: false,
    })
    const dataUrl = canvas.toDataURL('image/png')
    const base64 = dataUrl.slice(dataUrl.indexOf(',') + 1)

    if (fileBridgeAvailable) {
      const picked = await hostApi.file.pickSave({
        title: '导出图片',
        filter: 'PNG 图片 (*.png)|*.png',
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.png') ? picked.path : `${picked.path}.png`
      await hostApi.file.writeBase64(target, base64)
      ElMessage.success('已导出图片')
      return
    }

    // 网页环境降级：直接触发下载
    const a = document.createElement('a')
    a.href = dataUrl
    a.download = 'markdown.png'
    a.click()
    ElMessage.success('已导出图片')
  } catch (cause: unknown) {
    ElMessage.error(`导出失败：${(cause as Error).message ?? '未知原因'}`)
  } finally {
    wrapper.remove()
    exportingImage.value = false
  }
}

/** 导出为 .html（用 Vditor 渲染好的预览 HTML）。 */
async function exportHtml(): Promise<void> {
  const html = vditor?.getHTML() ?? ''
  if (html.trim().length === 0) {
    ElMessage.info('当前没有内容可导出')
    return
  }

  const full = `<!DOCTYPE html>\n<html lang="zh-CN">\n<head>\n<meta charset="utf-8">\n<title>导出的 Markdown</title>\n</head>\n<body>\n${html}\n</body>\n</html>`

  if (fileBridgeAvailable) {
    try {
      const picked = await hostApi.file.pickSave({
        title: '导出 HTML',
        filter: 'HTML 文件 (*.html)|*.html',
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.html') ? picked.path : `${picked.path}.html`
      await hostApi.file.writeText(target, full)
      ElMessage.success('已导出 HTML 文件')
    } catch (cause: unknown) {
      ElMessage.error(`导出失败：${(cause as Error).message ?? '未知原因'}`)
    }
    return
  }

  const blob = new Blob([full], { type: 'text/html;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = 'document.html'
  a.click()
  URL.revokeObjectURL(url)
  ElMessage.success('已导出 HTML 文件')
}

// ---------------------------------------------------------------------------
// 初始化 / 销毁
// ---------------------------------------------------------------------------

/** 工具栏（完整：公式/图表/表格/图片/目录等）。 */
const TOOLBAR = [
  'emoji',
  'headings',
  'bold',
  'italic',
  'strike',
  'link',
  '|',
  'list',
  'ordered-list',
  'check',
  'outdent',
  'indent',
  '|',
  'quote',
  'line',
  'code',
  'inline-code',
  'insert-before',
  'insert-after',
  '|',
  'upload',
  'table',
  '|',
  'undo',
  'redo',
  '|',
  'fullscreen',
  'outline',
  'both',
  'export',
]

/** 图片上传：优先落本地目录返回路径，失败降级 base64，再失败回空串。 */
async function uploadImage(files: File[]): Promise<string> {
  const file = files[0]
  if (!file) {
    return ''
  }

  // 路径一：写本地目录，返回本地绝对路径
  const persisted = await persistImage(file)
  if (persisted) {
    return persisted
  }

  // 路径二：降级内嵌 base64
  try {
    const dataUrl = await new Promise<string>((resolve, reject) => {
      const reader = new FileReader()
      reader.onload = () => resolve(reader.result as string)
      reader.onerror = () => reject(new Error('读取图片失败'))
      reader.readAsDataURL(file)
    })
    return dataUrl
  } catch {
    return ''
  }
}

/**
 * Vditor 运行时资源根（本地，不用 CDN）—— 详见 `utils/vditorAssets.ts` 与
 * `tools/sync-vditor-assets.mjs` 的头注释。
 *
 * 🔴 这是本页最关键的配置：Vditor 初始化时会用 `addScript(cdn + '/dist/js/…')`
 *    动态加载 i18n 文案、工具栏图标、lute 编译器、代码高亮。默认 cdn 指向
 *    `https://unpkg.com/vditor@4.0.0`，一旦不可达（断网 / 网络封锁 / WebView2
 *    跟踪防护），i18n 的 Promise 链断在 `.catch`，`Vditor.prototype.init`
 *    永不执行 —— 挂载点保持空 div，**整页空白**；初始化抛在微任务里，
 *    路由守卫接不住，切到别的页面也跟着白屏。
 */

/** 编辑器是否初始化失败（失败时展示可重试的兜底层，而不是留白）。 */
const initFailed = ref(false)

/**
 * 创建 Vditor 实例（初始化与模式切换共用，避免两份配置漂移）。
 * @param value 初始内容（模式切换时传入保留的旧值）。
 */
function createVditor(value = ''): Vditor {
  const instance = new Vditor(editorRef.value!, {
    // 见 VDITOR_CDN 注释：必须是本地资源，否则离线即白屏。
    // 🔴 注意这里传的是「资源根」，Vditor 内部会自己再拼 `/dist/js/…`。
    //    所以必须是 public/vditor 的上一级，即 public 根 —— 传 public/vditor
    //    会拼成 vditor/dist/js/… 直接 404（这个坑实机踩过）。
    cdn: VDITOR_CDN,
    mode: mode.value,
    theme: isDark.value ? 'dark' : 'classic',
    icon: 'ant',
    lang: 'zh_CN',
    height: '100%',
    minHeight: 400,
    placeholder: '在此输入 Markdown 内容…',
    toolbar: TOOLBAR,
    value,
    counter: {
      enable: true,
      type: 'text',
      after(length) {
        wordCount.value = length
      },
    },
    cache: {
      enable: true,
      id: 'yuandl-markdown-editor',
    },
    preview: {
      hljs: {
        // 代码语法高亮只在「预览」需要：分屏预览（sv）的右窗格开着，
        // wysiwyg / ir 是编辑态，关闭高亮让代码块回到普通编辑外观。
        // （顶栏复制按钮同理，由 scheduleDecorate 的 sv 守卫保证。）
        enable: mode.value === 'sv',
        lineNumber: false,
        defaultLang: '',
        style: isDark.value ? 'github-dark' : 'github',
      },
    },
    upload: {
      accept: 'image/*',
      // 自定义上传：图片落本地目录返回路径；落不了退回 base64；再失败回空串
      handler: uploadImage,
    },
  })
  return instance
}

onMounted(() => {
  if (!editorRef.value) {
    return
  }

  try {
    vditor = createVditor()
  } catch (error) {
    // 同步抛出（如 options 非法）：兜底层接管，绝不让异常冒到路由层
    reportInitFailure(error)
    return
  }

  // 代码块卡片：Vditor 每次输入/重渲染都会重建 pre（属性与追加的按钮被冲掉），
  // 用 MutationObserver 兜住，rAF 去抖合并同一帧内的多次变更。
  // 装饰本身只在 sv 预览窗格生效（见 scheduleDecorate）。
  installCodeBlockCopy()
  attachCodeCardObserver()
  scheduleDecorate()

  // 🔴 兜底巡检：Vditor 的初始化是异步的（先 addScript 加载 i18n / 图标 / lute，
  //    成功后才 init）。这条链一旦 reject，异常只出现在控制台的
  //    "Uncaught (in promise)"，本组件毫无感知 —— 用户看到的就是整页空白。
  //    这里在下一个宏任务检查挂载点有没有被 Vditor 接管，没接管就认定失败。
  //
  //    ⚠️ 判据必须用 `classList.contains('vditor')` 而不是 `querySelector('.vditor')`：
  //       Vditor 是**给挂载元素自己加 `.vditor` 类**，不会创建一层子节点。
  //       用 querySelector 永远返回 null，会把成功的初始化误判成失败并盖上兜底层
  //       （实机踩过：编辑器明明渲染好了，却被"初始化失败"覆盖）。
  window.setTimeout(() => {
    if (!vditor || editorRef.value?.classList.contains('vditor')) {
      return
    }
    reportInitFailure(new Error('Vditor 运行时资源加载失败（检查 public/vditor/dist 是否存在）'))
  }, 3000)
})

/**
 * 记录初始化失败并给出可见反馈。
 *
 * 为什么重要：以前这里失败是「静默白屏 + 控制台一堆 Promise 未捕获」，
 * 排查成本极高。现在页面内显示可重试的兜底层，控制台也留一条带原因的日志。
 */
function reportInitFailure(error: unknown): void {
  initFailed.value = true
  const message = error instanceof Error ? error.message : String(error)
  console.error('[MarkdownEditor] Vditor 初始化失败：', message, error)
}

/** 兜底层的「重试」：清空容器后重新初始化一次。 */
async function retryInit(): Promise<void> {
  initFailed.value = false
  try {
    vditor?.destroy()
  } catch {
    // 初始化失败过的实例内部状态不完整，destroy 抛错是预期内的，忽略即可
  }
  vditor = null
  await nextTick()
  if (!editorRef.value) {
    return
  }
  editorRef.value.innerHTML = ''
  try {
    vditor = createVditor()
    attachCodeCardObserver()
  } catch (error) {
    reportInitFailure(error)
  }
}

onBeforeUnmount(() => {
  codeCardObserver?.disconnect()
  codeCardObserver = null
  // 🔴 destroy 必须包 try：初始化失败（异步资源没加载完）时，Vditor 实例内部
  //    的 element / toolbar 字段还是 undefined，destroy() 会抛
  //    「Cannot read properties of undefined (reading 'element')」，
  //    把异常冒到全局 —— 用户一离开页面就整片白。
  try {
    vditor?.destroy()
  } catch (error) {
    console.warn('[MarkdownEditor] 销毁未完成的 Vditor 实例时出错（可忽略）：', error)
  }
  vditor = null
})

/** 明暗主题切换：编辑器 UI、内容主题、代码高亮样式一并热更，无需重建。 */
watch(isDark, (dark) => {
  vditor?.setTheme(dark ? 'dark' : 'classic', dark ? 'dark' : 'light', dark ? 'github-dark' : 'github')
})

/** 编辑模式切换（顶部下拉）。 */
async function switchMode(next: 'wysiwyg' | 'ir' | 'sv'): Promise<void> {
  if (next === mode.value || !vditor) {
    return
  }

  // 先取旧内容再销毁，重建时带回，避免丢字
  const value = vditor.getValue()
  vditor.destroy()
  vditor = null
  mode.value = next
  // :key=mode 会让 Vue 换一个全新的挂载 div —— Vditor 在旧元素上原地重建
  // 有静默挂载失败的风险（destroy 后容器内部状态不干净），换新容器最稳
  await nextTick()
  vditor = createVditor(value)
  // 挂载 div 换新了，观察器必须跟着重挂到新容器上
  attachCodeCardObserver()
}
</script>

<template>
  <!--
    拖拽事件全部挂 capture 阶段：抢在 Vditor 内部拖放逻辑之前接管文件投放。
    只拦 .md / .markdown / .txt，图片等其它文件照常放行。
  -->
  <div
    class="markdown-editor"
    :class="{ 'markdown-editor--drop-active': dropActive }"
    @dragenter.capture="onDragEnterCapture"
    @dragover.capture="onDragOverCapture"
    @dragleave.capture="onDragLeaveCapture"
    @drop.capture="onDropCapture"
  >
    <!-- 拖入文件悬停提示层（不参与命中测试，drop 仍落在容器上） -->
    <div v-if="dropActive" class="markdown-editor__drop-overlay">松开载入 .md / .txt 文件</div>
    <!-- 顶栏 -->
    <div class="markdown-editor__bar">
      <div class="markdown-editor__bar-left">
        <span class="markdown-editor__title">Markdown 编辑器</span>
        <!-- 不用 v-model：v-model 会先改 mode 再触发 change，导致 switchMode 的
             "同模式"守卫永远命中而直接返回（选项形同虚设）。改为受控绑定，
             mode 只在 switchMode 内部更新。 -->
        <el-select :model-value="mode" class="markdown-editor__mode" @change="switchMode">
          <el-option label="所见即所得" value="wysiwyg" />
          <el-option label="即时渲染" value="ir" />
          <el-option label="分屏预览" value="sv" />
        </el-select>
      </div>

      <div class="markdown-editor__bar-right">
        <span class="markdown-editor__count">字数：{{ wordCount }}</span>
        <el-button text @click="copyMarkdown">复制源码</el-button>
        <el-button text @click="exportMarkdown">导出 .md</el-button>
        <el-button text :loading="exportingImage" @click="exportImage">导出图片</el-button>
        <el-button text @click="exportHtml">导出 .html</el-button>
      </div>
    </div>

    <!--
      编辑器主体：:key 随模式变化，保证每次切换都在全新容器上初始化 Vditor。
      初始化失败时不显示空白 —— 覆盖一层可重试的提示，并保留「导出/复制」等
      不依赖 Vditor 实例的按钮可用性由顶栏自己兜（见 reportInitFailure）。
    -->
    <div class="markdown-editor__main">
      <div :key="mode" ref="editorRef" class="markdown-editor__body" />
      <div v-if="initFailed" class="markdown-editor__fallback">
        <p class="markdown-editor__fallback-title">编辑器初始化失败</p>
        <p class="markdown-editor__fallback-desc">
          Vditor 的运行时资源（i18n / 图标 / lute 编译器）没有加载成功。
          若项目刚更新过，请执行一次 <code>npm run vditor:assets</code> 重新同步本地资源。
        </p>
        <el-button type="primary" plain @click="retryInit">重试</el-button>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.markdown-editor {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  position: relative;
}

/* 拖入文件悬停态：外圈高亮提示可投放 */
.markdown-editor--drop-active {
  outline: 2px dashed var(--el-color-primary);
  outline-offset: -2px;
}

.markdown-editor__drop-overlay {
  position: absolute;
  inset: 0;
  z-index: 10;
  display: flex;
  align-items: center;
  justify-content: center;
  pointer-events: none;
  background: color-mix(in srgb, var(--el-color-primary) 12%, transparent);
  color: var(--el-color-primary);
  font-size: 15px;
  font-weight: 600;
}

.markdown-editor__bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 8px 14px;
  border-bottom: 1px solid var(--el-border-color-lighter);
  flex-shrink: 0;
}

.markdown-editor__bar-left,
.markdown-editor__bar-right {
  display: flex;
  align-items: center;
  gap: 10px;
}

.markdown-editor__title {
  font-size: 15px;
  font-weight: 600;
}

.markdown-editor__mode {
  width: 128px;
}

.markdown-editor__count {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

/* 编辑器主体区：Vditor 挂载点 + 失败兜底层叠放 */
.markdown-editor__main {
  position: relative;
  flex: 1;
  min-height: 0;
}

.markdown-editor__body {
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

/* 初始化失败兜底：盖住（本应为空的）编辑区，绝不留白 */
.markdown-editor__fallback {
  position: absolute;
  inset: 0;
  z-index: 5;
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
  align-items: center;
  justify-content: center;
  padding: var(--yd-space-6);
  text-align: center;
  background: var(--el-bg-color);
}

.markdown-editor__fallback-title {
  margin: 0;
  font-family: var(--yd-font-sans);
  font-size: var(--yd-font-md);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.markdown-editor__fallback-desc {
  max-width: 480px;
  margin: 0;
  font-family: var(--yd-font-sans);
  font-size: var(--yd-font-sm);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

/* 行内命令用等宽字体，与正文区分 */
.markdown-editor__fallback-desc code {
  padding: 1px 5px;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
  border-radius: var(--yd-radius-xs);
}

/* Vditor 内部高度撑满容器（scoped 下用 :deep 穿透） */
.markdown-editor__body :deep(.vditor) {
  height: 100%;
  border: none;
  border-radius: 0;
}
</style>
