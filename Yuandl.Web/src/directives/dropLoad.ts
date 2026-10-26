import type { Directive, DirectiveBinding } from 'vue'
import { ElMessage } from 'element-plus'
import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import { hostApi } from '@/api/host'
import { getLocale, onLocaleChange, translate } from '@/locales'
import './dropLoad.scss'

/**
 * v-drop-load —— 文本工具页「一键拖入文件载入」通用指令
 * ----------------------------------------------------------------------------
 * 用法（挂在页面根容器上，拖到页面任意位置都能投放）：
 *
 *   <div v-drop-load="{ exts: ['.json', '.txt'], onLoad: (c) => (input = c) }">
 *
 * - 悬停时容器出现高亮遮罩（本指令注入，position:relative 由指令负责）；
 * - 只接管扩展名匹配的文件，其余（图片等）放行给默认行为 / 其它处理器；
 * - 读内容：宿主内走「路径 → file.readText」（BOM/编码由宿主 C# 处理），
 *   浏览器降级 `File.text()`；
 * - 幂等安全：size>0 却读出空串（WebView2 文件内容不可读的退化场景）时
 *   拒绝载入并报错，绝不把空串灌进输入框。
 */

/** 指令绑定参数 */
export interface DropLoadOptions {
  /** 允许载入的扩展名（含点、小写）。缺省 = 常见文本类型 */
  exts?: string[]
  /** 载入回调：文件内容 + 文件名 */
  onLoad: (content: string, fileName: string) => void
  /**
   * 悬停提示文案。
   *
   * 🔴 **优先用 `hintKey`** —— `hint` 是**求值快照**（调用方写 `hint: t(...)`
   *    时只求值一次），切语言后遮罩会留在旧语言。
   *    `hintKey` 由指令自己按当前语言查词条，并订阅语言变更重写。
   */
  hint?: string
  /** 悬停提示的**词条 key**（推荐）—— 指令按当前语言解析，随语言切换更新 */
  hintKey?: string
}

/** 未指定 exts 时的兜底白名单：常见文本 / 配置 / 源码类型 */
const DEFAULT_EXTS = [
  '.txt',
  '.md',
  '.json',
  '.sql',
  '.css',
  '.scss',
  '.less',
  '.js',
  '.ts',
  '.html',
  '.xml',
  '.yaml',
  '.yml',
  '.log',
  '.ini',
  '.csv',
  '.cs',
  '.config',
  '.java',
  '.py',
  '.sh',
]

interface DropLoadState {
  depth: number
  overlay: HTMLElement
  options: DropLoadOptions
}

/** 每个绑定元素一份状态（WeakMap，元素卸载自动回收） */
const states = new WeakMap<HTMLElement, DropLoadState>()

/** 读取拖入文件的文本：宿主路径优先（编码处理在 C# 侧），浏览器降级 File.text() */
async function readDroppedTextFile(file: File): Promise<string> {
  const paths = await resolveDroppedFilePaths([file])
  if (paths.length > 0) {
    const result = await hostApi.file.readText(paths[0])
    return result.text
  }
  return file.text()
}

/** 隐藏叠加层。 */
function hideOverlay(state: DropLoadState): void {
  state.depth = 0
  state.overlay.classList.remove('is-active')
}

/**
 * 按当前语言取文案。
 *
 * 🔴 指令不是组件，拿不到响应式 locale —— 这里取的是**当前**语言的一次性快照，
 *    与遮罩提示（`applyHint`）同一套路：语言变更时由 `onLocaleChange` 统一重写。
 */
function msg(zh: string, en: string): string {
  return getLocale() === 'en-US' ? en : zh
}

/**
 * 取遮罩提示文案。
 *
 * 🔴 优先用 `hintKey`（按当前语言查词条），
 *    其次用 `hint`（调用方给的快照文案），最后用默认文案。
 */
function hintText(options: DropLoadOptions): string {
  if (options.hintKey) {
    return translate(options.hintKey)
  }
  if (options.hint) {
    return options.hint
  }
  return msg('松开载入文件', 'Release to load the file')
}

export const vDropLoad: Directive<HTMLElement, DropLoadOptions> = {
  /** 返回已挂载。 */
  mounted(el: HTMLElement, binding: DirectiveBinding<DropLoadOptions>) {
    if (!binding.value?.onLoad) {
      console.warn('[v-drop-load] 缺少 onLoad 回调，指令未生效')
      return
    }

    // 遮罩需要定位父级
    if (getComputedStyle(el).position === 'static') {
      el.style.position = 'relative'
    }

    const overlay = document.createElement('div')
    overlay.className = 'drop-load-overlay'
    /**
     * 遮罩提示文案。
     * 🔴 指令不是组件，拿不到响应式 locale —— 所以：
     *    1. 挂载时按当前语言取一次；
     *    2. 订阅语言变更，切换时重写（遮罩是长驻 DOM，不更新就会留旧语言）。
     */
    const applyHint = (): void => {
      overlay.textContent = hintText(binding.value)
    }
    applyHint()
    el.appendChild(overlay)
    // 订阅语言变更：遮罩是长驻 DOM，切换语言后要重写文案，否则留旧语言
    const stopWatching = onLocaleChange(applyHint)

    const state: DropLoadState = { depth: 0, overlay, options: binding.value }
    states.set(el, state)

    /** 响应拖拽回车事件。 */
    const onDragEnter = (event: DragEvent): void => {
      if (!hasDropFiles(event)) return
      state.depth += 1
      overlay.classList.add('is-active')
    }

    /** 响应拖拽超出事件。 */
    const onDragOver = (event: DragEvent): void => {
      if (!hasDropFiles(event)) return
      // 持续 preventDefault 才允许 drop 落地
      event.preventDefault()
      overlay.classList.add('is-active')
    }

    /** 响应拖拽离开事件。 */
    const onDragLeave = (event: DragEvent): void => {
      if (!hasDropFiles(event)) return
      state.depth = Math.max(0, state.depth - 1)
      if (state.depth === 0) overlay.classList.remove('is-active')
    }

    /** 响应丢弃事件。 */
    const onDrop = (event: DragEvent): void => {
      hideOverlay(state)
      if (!hasDropFiles(event)) return
      event.preventDefault()
      event.stopPropagation()

      const files = extractDropFiles(event)
      const exts = state.options.exts ?? DEFAULT_EXTS
      const file = files.find((f) => exts.some((ext) => f.name.toLowerCase().endsWith(ext)))
      if (!file) {
        ElMessage.info(
          msg(
            `仅支持拖入 ${exts.join(' / ')} 文件`,
            `Only ${exts.join(' / ')} files can be dropped here`,
          ),
        )
        return
      }

      void (async () => {
        try {
          const content = await readDroppedTextFile(file)
          // WebView2 文件内容不可读（size>0 却读到空）时拒绝载入，绝不灌空串
          if (content.length === 0 && file.size > 0) {
            ElMessage.error(
              msg(
                `无法读取「${file.name}」的内容，请改用「打开文件」或复制粘贴`,
                `Cannot read the contents of "${file.name}" — use "Open file" or copy & paste instead`,
              ),
            )
            return
          }
          state.options.onLoad(content, file.name)
          ElMessage.success(msg(`已载入 ${file.name}`, `Loaded ${file.name}`))
        } catch (cause: unknown) {
          ElMessage.error(
            msg(
              `读取文件失败：${cause instanceof Error ? cause.message : String(cause)}`,
              `Failed to read the file: ${cause instanceof Error ? cause.message : String(cause)}`,
            ),
          )
        }
      })()
    }

    // capture 阶段：抢在内层组件（如 el-input）的默认拖放处理之前
    el.addEventListener('dragenter', onDragEnter, true)
    el.addEventListener('dragover', onDragOver, true)
    el.addEventListener('dragleave', onDragLeave, true)
    el.addEventListener('drop', onDrop, true)

    // 记录解绑所需的一切（unmounted 里没有 binding）
    ;(state as DropLoadState & { cleanup?: () => void }).cleanup = () => {
      el.removeEventListener('dragenter', onDragEnter, true)
      el.removeEventListener('dragover', onDragOver, true)
      el.removeEventListener('dragleave', onDragLeave, true)
      el.removeEventListener('drop', onDrop, true)
      stopWatching()
      overlay.remove()
      states.delete(el)
    }
  },

  // 模板内联对象每次渲染都是新引用，更新时同步到 state
  updated(el: HTMLElement, binding: DirectiveBinding<DropLoadOptions>) {
    const state = states.get(el)
    if (state && binding.value) {
      state.options = binding.value
      overlayHint(state, binding.value)
    }
  },

  /** 处理已卸载。 */
  unmounted(el: HTMLElement) {
    const state = states.get(el) as (DropLoadState & { cleanup?: () => void }) | undefined
    state?.cleanup?.()
  },
}

/** 处理叠加层提示。 */
function overlayHint(state: DropLoadState, options: DropLoadOptions): void {
  // 🔴 必须与 `applyHint` 用同一套文案 —— 否则组件每次重渲染（updated 钩子）
  //    都会把英文遮罩打回中文。指令不是组件，拿不到响应式 locale，
  //    所以这里按**当前**语言取一次即可（语言变更时 `applyHint` 会重写）。
  const text = hintText(options)
  if (state.overlay.textContent !== text) {
    state.overlay.textContent = text
  }
}
