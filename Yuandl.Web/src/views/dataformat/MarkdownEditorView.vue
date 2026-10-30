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
import { useI18n } from 'vue-i18n'

import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import { hostApi, isDomainAvailable } from '@/api/host'
import { useThemeStore } from '@/stores/theme'
// 代码块卡片（One Dark 外观 + 复制）：全局样式，见 utils/codeBlockCard.ts 的结构约束说明
import { decorateCodeBlocks, ensureHljsLoaded, highlightPreviewCodes, installCodeBlockCopy } from '@/utils/codeBlockCard'
import { VDITOR_CDN } from '@/utils/vditorAssets'
import '@/styles/code-block-card.scss'
import { CopyDocument, Download, RefreshRight } from '@element-plus/icons-vue'

const fileBridgeAvailable = isDomainAvailable('file')

const { t, locale } = useI18n()

const themeStore = useThemeStore()
const isDark = computed(() => themeStore.isDark)

/** Vditor 自带的 UI 语言包（随应用语言走） */
const vditorLang = computed(() => (locale.value === 'en-US' ? 'en_US' : 'zh_CN'))

/** 编辑器挂载点（宿主 div）。 */
const editorRef = ref<HTMLDivElement | null>(null)

/** Vditor 实例（null = 尚未初始化）。 */
let vditor: Vditor | null = null

/** 编辑模式：所见即所得 / 即时渲染 / 分屏预览。 */
const mode = ref<'wysiwyg' | 'ir' | 'sv'>('wysiwyg')

/**
 * 编辑器挂载点的 key。
 *
 * 🔴 模式**或语言**变化都要换全新挂载 div —— Vditor 销毁后在旧容器上原地重建
 *    有静默挂载失败的风险，换新容器最稳。
 */
const editorKey = computed(() => `${mode.value}:${locale.value}`)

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

/** 判断是否文本文件。 */
function isTextFile(name: string): boolean {
  const lower = name.toLowerCase()
  return TEXT_FILE_EXTS.some((ext) => lower.endsWith(ext))
}

/** 响应拖拽回车截取事件。 */
function onDragEnterCapture(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  dragDepth += 1
  dropActive.value = true
}

/** 响应拖拽超出截取事件。 */
function onDragOverCapture(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  // 持续 preventDefault 才允许 drop 落地
  event.preventDefault()
  dropActive.value = true
}

/** 响应拖拽离开截取事件。 */
function onDragLeaveCapture(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  dragDepth = Math.max(0, dragDepth - 1)
  if (dragDepth === 0) {
    dropActive.value = false
  }
}

/** 响应丢弃截取事件。 */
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

/** 读取已丢弃文件内容。 */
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

/** 加载已丢弃文件。 */
async function loadDroppedFile(file: File): Promise<void> {
  let content = ''
  try {
    content = await readDroppedFileContent(file)
  } catch (cause: unknown) {
    ElMessage.error(t('pages.markdownEditor.errReadFile', { msg: (cause as Error).message ?? '' }))
    return
  }

  // WebView2 里 File 内容可能不可读（size>0 却读出空串）：宁可不载入也不能清空编辑器
  if (content.length === 0 && file.size > 0) {
    ElMessage.error(t('pages.markdownEditor.errUnreadable', { name: file.name }))
    return
  }

  if (currentMarkdown().trim().length > 0) {
    try {
      await ElMessageBox.confirm(
        t('pages.markdownEditor.confirmLoadBody', { name: file.name }),
        t('pages.markdownEditor.confirmLoadTitle'),
        {
          type: 'warning',
          confirmButtonText: t('pages.markdownEditor.confirmLoadOk'),
          cancelButtonText: t('pages.markdownEditor.confirmLoadCancel'),
        },
      )
    } catch {
      return
    }
  }

  // clearStack：载入新文件视作新会话，丢弃旧的撤销栈
  vditor?.setValue(content, true)
  wordCount.value = content.length
  ElMessage.success(t('pages.markdownEditor.msgLoaded', { name: file.name }))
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

/** 将文件转换为 Base64。 */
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

function currentMarkdown(): string {
  return vditor?.getValue() ?? ''
}

/** 复制 Markdown。 */
async function copyMarkdown(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info(t('pages.markdownEditor.infoNothingToCopy'))
    return
  }

  try {
    await hostApi.native.copyText(md)
    ElMessage.success(t('pages.markdownEditor.msgCopied'))
  } catch {
    try {
      await navigator.clipboard.writeText(md)
      ElMessage.success(t('pages.markdownEditor.msgCopied'))
    } catch {
      ElMessage.error(t('pages.markdownEditor.errCopy'))
    }
  }
}

/** 导出 Markdown。 */
async function exportMarkdown(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info(t('pages.markdownEditor.infoNothingToExport'))
    return
  }

  if (fileBridgeAvailable) {
    try {
      const picked = await hostApi.file.pickSave({
        title: t('pages.markdownEditor.pickSaveMdTitle'),
        filter: [
          t('pages.markdownEditor.filterMdDesc'),
          t('pages.markdownEditor.filterMdPattern'),
        ].join('|'),
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.md') ? picked.path : `${picked.path}.md`
      await hostApi.file.writeText(target, md)
      ElMessage.success(t('pages.markdownEditor.msgExportedMd'))
      return
    } catch (cause: unknown) {
      ElMessage.error(t('pages.markdownEditor.errExport', { msg: (cause as Error).message ?? '' }))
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
  ElMessage.success(t('pages.markdownEditor.msgExportedMd'))
}

/** 导出图片。 */
async function exportImage(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info(t('pages.markdownEditor.infoNothingToExport'))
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
    // 🔴 这里刻意**不走** --yd-font-* 令牌：导出的是一张「图片」，
    //    它的版式（字号/行高/页边距）应当可预期，不随全局字体档位漂移。
    //    15px 也满足「任何地方不小于 13px」的下限。
    'font-size:15px',
    'line-height:1.8',
    'word-break:break-word',
  ].join(';')
  document.body.appendChild(wrapper)

  exportingImage.value = true
  try {
    // 用 Vditor 静态渲染管线：得到与预览一致的 HTML（含 hljs 高亮、KaTeX、流程图等）
    await Vditor.preview(wrapper, md, {
      lang: vditorLang.value,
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
        title: t('pages.markdownEditor.btnExportImage'),
        filter: [
          t('pages.markdownEditor.filterPngDesc'),
          t('pages.markdownEditor.filterPngPattern'),
        ].join('|'),
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.png') ? picked.path : `${picked.path}.png`
      await hostApi.file.writeBase64(target, base64)
      ElMessage.success(t('pages.markdownEditor.msgExportedImage'))
      return
    }

    // 网页环境降级：直接触发下载
    const a = document.createElement('a')
    a.href = dataUrl
    a.download = 'markdown.png'
    a.click()
    ElMessage.success(t('pages.markdownEditor.msgExportedImage'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.markdownEditor.errExport', { msg: (cause as Error).message ?? '' }))
  } finally {
    wrapper.remove()
    exportingImage.value = false
  }
}

/** 导出 HTML。 */
async function exportHtml(): Promise<void> {
  const html = vditor?.getHTML() ?? ''
  if (html.trim().length === 0) {
    ElMessage.info(t('pages.markdownEditor.infoNothingToExport'))
    return
  }

  const htmlLang = locale.value === 'en-US' ? 'en-US' : 'zh-CN'
  const full =
    `<!DOCTYPE html>\n<html lang="${htmlLang}">\n<head>\n<meta charset="utf-8">\n` +
    `<title>${t('pages.markdownEditor.exportedHtmlTitle')}</title>\n</head>\n<body>\n${html}\n</body>\n</html>`

  if (fileBridgeAvailable) {
    try {
      const picked = await hostApi.file.pickSave({
        title: t('pages.markdownEditor.pickSaveHtmlTitle'),
        filter: [
          t('pages.markdownEditor.filterHtmlDesc'),
          t('pages.markdownEditor.filterHtmlPattern'),
        ].join('|'),
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.html') ? picked.path : `${picked.path}.html`
      await hostApi.file.writeText(target, full)
      ElMessage.success(t('pages.markdownEditor.msgExportedHtml'))
    } catch (cause: unknown) {
      ElMessage.error(t('pages.markdownEditor.errExport', { msg: (cause as Error).message ?? '' }))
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
  ElMessage.success(t('pages.markdownEditor.msgExportedHtml'))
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

/** 上传图片。 */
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
      reader.onerror = () => reject(new Error(t('pages.markdownEditor.errReadImage')))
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
 * @param disableCache 传入初始内容时禁用草稿缓存（避免旧缓存盖掉交接内容）。
 */
function createVditor(value = '', disableCache = false): Vditor {
  const instance = new Vditor(editorRef.value!, {
    // 见 VDITOR_CDN 注释：必须是本地资源，否则离线即白屏。
    // 🔴 注意这里传的是「资源根」，Vditor 内部会自己再拼 `/dist/js/…`。
    //    所以必须是 public/vditor 的上一级，即 public 根 —— 传 public/vditor
    //    会拼成 vditor/dist/js/… 直接 404（这个坑实机踩过）。
    cdn: VDITOR_CDN,
    mode: mode.value,
    theme: isDark.value ? 'dark' : 'classic',
    icon: 'ant',
    lang: vditorLang.value,
    height: '100%',
    minHeight: 400,
    placeholder: t('pages.markdownEditor.editorPlaceholder'),
    toolbar: TOOLBAR,
    value,
    counter: {
      enable: true,
      type: 'text',
      /** 处理之后。 */
      after(length) {
        wordCount.value = length
      },
    },
    cache: {
      enable: !disableCache,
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

  // HTML → Markdown 页（#23）的跳转交接：一次性读取并清除固定键；
  // 有交接内容时传入初始值并禁用本次草稿缓存，避免旧缓存盖掉交接内容。
  const handoff = sessionStorage.getItem('yuandl-html-to-md-handoff') ?? ''
  if (handoff) {
    sessionStorage.removeItem('yuandl-html-to-md-handoff')
  }

  try {
    vditor = createVditor(handoff, handoff !== '')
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
    reportInitFailure(new Error(t('pages.markdownEditor.vditorLoadFailed')))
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

/** 重试初始化。 */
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

/** 切换模式。 */
async function switchMode(next: 'wysiwyg' | 'ir' | 'sv'): Promise<void> {
  if (next === mode.value || !vditor) {
    return
  }

  mode.value = next
  await recreateEditor()
}

/**
 * 销毁并重建编辑器实例（保留当前内容）。
 *
 * 两种场景要走这条路：
 * - 切换编辑模式（wysiwyg / ir / sv 的渲染管线不同）；
 * - 切换语言（Vditor 的 UI 文案在初始化时按 `lang` 载入，运行期改不了）。
 */
async function recreateEditor(): Promise<void> {
  if (!vditor) return

  // 先取旧内容再销毁，重建时带回，避免丢字
  const value = vditor.getValue()
  vditor.destroy()
  vditor = null
  // :key 变了会让 Vue 换一个全新的挂载 div —— Vditor 在旧元素上原地重建
  // 有静默挂载失败的风险（destroy 后容器内部状态不干净），换新容器最稳
  await nextTick()
  vditor = createVditor(value)
  // 挂载 div 换新了，观察器必须跟着重挂到新容器上
  attachCodeCardObserver()
}

/** 语言切换：重建编辑器，让 Vditor 的 UI 文案也跟着换。 */
watch(locale, () => {
  void recreateEditor()
})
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
    <div v-if="dropActive" class="markdown-editor__drop-overlay">{{ t('pages.markdownEditor.dropOverlay') }}</div>
    <!-- 顶栏 -->
    <div class="markdown-editor__bar">
      <div class="markdown-editor__bar-left">
        <span class="markdown-editor__title">{{ t('pages.markdownEditor.title') }}</span>
        <!-- 不用 v-model：v-model 会先改 mode 再触发 change，导致 switchMode 的
             "同模式"守卫永远命中而直接返回（选项形同虚设）。改为受控绑定，
             mode 只在 switchMode 内部更新。 -->
        <el-select :model-value="mode" class="markdown-editor__mode" @change="switchMode">
          <el-option :label="t('pages.markdownEditor.modeWysiwyg')" value="wysiwyg" />
          <el-option :label="t('pages.markdownEditor.modeIr')" value="ir" />
          <el-option :label="t('pages.markdownEditor.modeSv')" value="sv" />
        </el-select>
      </div>

      <div class="markdown-editor__bar-right">
        <span class="markdown-editor__count">{{ t('pages.markdownEditor.wordCount', { count: wordCount }) }}</span>
        <el-button text :icon="CopyDocument" @click="copyMarkdown">{{ t('pages.markdownEditor.btnCopy') }}</el-button>
        <el-button text :icon="Download" @click="exportMarkdown">{{ t('pages.markdownEditor.btnExportMd') }}</el-button>
        <el-button text :loading="exportingImage" :icon="Download" @click="exportImage">{{ t('pages.markdownEditor.btnExportImage') }}</el-button>
        <el-button text :icon="Download" @click="exportHtml">{{ t('pages.markdownEditor.btnExportHtml') }}</el-button>
      </div>
    </div>

    <!--
      编辑器主体：:key 随模式/语言变化，保证每次切换都在全新容器上初始化 Vditor。
      初始化失败时不显示空白 —— 覆盖一层可重试的提示，并保留「导出/复制」等
      不依赖 Vditor 实例的按钮可用性由顶栏自己兜（见 reportInitFailure）。
    -->
    <div class="markdown-editor__main">
      <div :key="editorKey" ref="editorRef" class="markdown-editor__body" />
      <div v-if="initFailed" class="markdown-editor__fallback">
        <p class="markdown-editor__fallback-title">{{ t('pages.markdownEditor.initFailedTitle') }}</p>
        <p class="markdown-editor__fallback-desc">
          {{ t('pages.markdownEditor.initFailedDesc1') }}
          <code>{{ t('pages.markdownEditor.initFailedDescCmd') }}</code>
          {{ t('pages.markdownEditor.initFailedDesc2') }}
        </p>
        <el-button type="primary" plain :icon="RefreshRight" @click="retryInit">{{ t('pages.markdownEditor.btnRetry') }}</el-button>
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
  font-size: var(--yd-font-base);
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
  font-size: var(--yd-font-base);
  font-weight: 600;
}

.markdown-editor__mode {
  width: 128px;
}

.markdown-editor__count {
  font-size: var(--yd-font-xs);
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
