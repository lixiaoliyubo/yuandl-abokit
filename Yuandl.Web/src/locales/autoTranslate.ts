/**
 * 运行时 DOM 自动翻译引擎。
 *
 * 🔴 背景：140+ 个工具页面文案硬编码中文（约 7.6 万行），逐页迁移 vue-i18n
 *    不现实；本引擎在语言为 en-US 时对渲染结果做**词典级实时翻译**，
 *    让所有页面（含宿主下发的菜单数据）无需改造即可整体切换语言。
 *
 * 机制：
 * · 切到 en-US：全量扫描 document 的文本节点与 placeholder/title/aria-label，
 *   按「整串精确匹配 → 最长匹配分词替换」翻译；同时挂 MutationObserver
 *   处理后续动态渲染（路由切换 / 弹窗 / 下拉等传送门节点也覆盖）。
 * · 切回 zh-CN：把引擎翻译过的节点还原为缓存原文，停用观察器。
 * · 防循环：记录每个节点的「上次翻译结果」，观察回调发现当前值==上次翻译
 *   结果时跳过，避免自己触发的变更造成死循环。
 * · 跳过区：script/style/code/pre/textarea、CodeMirror、Vditor、contenteditable
 *   （编辑器内容是用户数据，不属于 UI 文案）。
 *
 * 词典：auto-dict.ts（随用随补）；未命中的片段保持中文原样（优雅降级）。
 */
import { watch } from 'vue'
import i18n from './index'
import autoDict from './auto-dict'

// ---------------------------------------------------------------------------
// 词典准备
// ---------------------------------------------------------------------------

const dict = new Map<string, string>(Object.entries(autoDict))

/** 按首字索引的分词键（长度降序），供最长匹配 */
const segByFirst = new Map<string, string[]>()
for (const key of [...dict.keys()].sort((a, b) => b.length - a.length)) {
  const first = key[0]
  const arr = segByFirst.get(first)
  if (arr) arr.push(key)
  else segByFirst.set(first, [key])
}

/** 全角标点 → 半角（英文排版） */
const PUNCT: Record<string, string> = {
  '（': ' (',
  '）': ') ',
  '，': ', ',
  '：': ': ',
  '；': '; ',
  '！': '! ',
  '？': '? ',
  '、': ', ',
  '《': ' "',
  '》': '" ',
  '「': '"',
  '」': '"',
  '”': '"',
  '“': '"',
  '’': "'",
  '‘': "'",
  '…': '...',
  '—': '-',
  '　': ' ',
}

const CJK = /[\u4e00-\u9fff]/

/** 拼接分段译文：两侧都是英文字符时补一个空格，避免单词粘连 */
function joinSeg(out: string, val: string): string {
  if (!out) return val
  const lc = out[out.length - 1]
  const fc = val[0]
  if (/[A-Za-z0-9)]/.test(lc) && /[A-Za-z0-9(]/.test(fc)) return out + ' ' + val
  return out + val
}

/** 翻译一段原始文本（保留首尾空白风格由调用方处理） */
export function translateRaw(raw: string): string {
  if (!raw || !CJK.test(raw)) return raw
  const trimmed = raw.trim()
  const hit = dict.get(trimmed)
  if (hit !== undefined && trimmed.length > 0) {
    return raw.replace(trimmed, hit)
  }
  // 最长匹配分词替换：命中词典 → 替换；全角标点 → 半角；其余原样
  let out = ''
  let i = 0
  const n = raw.length
  while (i < n) {
    const ch = raw[i]
    const bucket = segByFirst.get(ch)
    let matched = false
    if (bucket) {
      for (const key of bucket) {
        if (raw.startsWith(key, i)) {
          out = joinSeg(out, dict.get(key)!)
          i += key.length
          matched = true
          break
        }
      }
    }
    if (!matched) {
      out += PUNCT[ch] ?? ch
      i++
    }
  }
  return out.replace(/[ \t]+/g, ' ').trim() === '' ? out : out.replace(/\s+$/, '')
}

// ---------------------------------------------------------------------------
// 节点处理与还原缓存
// ---------------------------------------------------------------------------

const SKIP_TAGS = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'CODE', 'PRE', 'TEXTAREA', 'KBD', 'SAMP'])

function shouldSkipEl(el: Element | null): boolean {
  if (!el) return true
  if (SKIP_TAGS.has(el.tagName)) return true
  // 编辑器内容是用户数据；data-no-i18n 显式豁免
  return !!el.closest('[contenteditable="true"], .cm-editor, .vditor, [data-no-i18n]')
}

/** 引擎翻译过的文本节点 → 缓存原文，供切回中文时还原 */
const touchedText = new Map<Text, string>()
/** 节点的上次翻译输出，防观察器死循环 */
const lastOut = new WeakMap<Text, string>()
/** 引擎翻译过的属性 */
const touchedAttrs: { attr: Attr; original: string }[] = []

function processTextNode(node: Text): void {
  const cur = node.nodeValue
  if (cur == null || !CJK.test(cur)) return
  if (lastOut.get(node) === cur) return // 是我们自己写回的译文
  const parent = node.parentElement
  if (!parent || shouldSkipEl(parent)) return
  if (!touchedText.has(node)) touchedText.set(node, cur)
  const out = translateRaw(cur)
  if (out !== cur) {
    lastOut.set(node, out)
    node.nodeValue = out
  }
}

function translateAttrs(el: Element): void {
  for (const name of ['placeholder', 'title', 'aria-label']) {
    const attr = el.getAttributeNode(name)
    if (!attr || !CJK.test(attr.value)) continue
    if (lastOut.get(attr as unknown as Text) === attr.value) continue
    const out = translateRaw(attr.value)
    if (out !== attr.value) {
      touchedAttrs.push({ attr, original: attr.value })
      lastOut.set(attr as unknown as Text, out)
      attr.value = out
    }
  }
}

function walkElement(root: Element): void {
  if (shouldSkipEl(root)) return
  // 遍历整棵子树：文本节点做翻译，每个元素都要检查属性（title/placeholder/aria-label）
  const walker = document.createTreeWalker(
    root,
    NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT,
  )
  translateAttrs(root)
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    if (n.nodeType === Node.TEXT_NODE) {
      processTextNode(n as Text)
    } else {
      const el = n as Element
      if (el !== root && !shouldSkipEl(el)) translateAttrs(el)
    }
  }
}

function fullScan(): void {
  if (!document.body) return
  walkElement(document.body)
}

function restoreAll(): void {
  for (const [node, original] of touchedText) {
    if (node.isConnected) node.nodeValue = original
  }
  touchedText.clear()
  for (const { attr, original } of touchedAttrs) {
    attr.value = original
  }
  touchedAttrs.length = 0
}

// ---------------------------------------------------------------------------
// 启停与观察器
// ---------------------------------------------------------------------------

let observer: MutationObserver | null = null

function ensureObserver(): MutationObserver {
  if (observer) return observer
  observer = new MutationObserver((muts) => {
    for (const m of muts) {
      if (m.type === 'characterData') {
        processTextNode(m.target as Text)
        continue
      }
      if (m.type === 'attributes') {
        const el = m.target as Element
        if (!shouldSkipEl(el)) translateAttrs(el)
        continue
      }
      for (const n of m.addedNodes) {
        if (n.nodeType === Node.TEXT_NODE) processTextNode(n as Text)
        else if (n.nodeType === Node.ELEMENT_NODE) walkElement(n as Element)
      }
    }
  })
  return observer
}

function startEngine(): void {
  fullScan()
  const ob = ensureObserver()
  ob.observe(document.body, {
    childList: true,
    subtree: true,
    characterData: true,
    attributeFilter: ['placeholder', 'title', 'aria-label'],
  })
}

function stopEngine(): void {
  observer?.disconnect()
  restoreAll()
}

// ---------------------------------------------------------------------------
// 跟随语言切换启停（main.ts 安装一次）
// ---------------------------------------------------------------------------

let installed = false

export function installAutoTranslator(): void {
  if (installed) return
  installed = true
  watch(
    () => i18n.global.locale.value,
    (loc) => {
      if (loc === 'en-US') startEngine()
      else stopEngine()
    },
    { immediate: true },
  )
}
