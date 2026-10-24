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

const CJK = /[\u4e00-\u9fff]/

/**
 * 动态组合提示（模板字面量 `复制失败：${msg}`）的句首前缀规则。
 * 只做「锚定句首」的整体前缀替换，剩余部分原样保留 —— 不做词级拼凑。
 */
const PREFIX_RULES: [string, string][] = [
  ['复制失败：', 'Copy failed: '], ['粘贴失败：', 'Paste failed: '], ['保存失败：', 'Save failed: '],
  ['导出失败：', 'Export failed: '], ['读取失败：', 'Read failed: '], ['读取剪贴板失败：', 'Clipboard read failed: '],
  ['打开文件失败：', 'Open file failed: '], ['打开失败：', 'Open failed: '], ['扫描失败：', 'Scan failed: '],
  ['删除失败：', 'Delete failed: '], ['失败：', 'Failed: '], ['停止失败：', 'Stop failed: '],
  ['定位失败：', 'Locate failed: '], ['读取文件失败：', 'File read failed: '], ['连接失败：', 'Connect failed: '],
  ['发送失败：', 'Send failed: '], ['导入失败：', 'Import failed: '], ['选择目录失败：', 'Folder selection failed: '],
  ['选择文件失败：', 'File selection failed: '], ['查询失败：', 'Query failed: '], ['清理失败：', 'Cleanup failed: '],
  ['选择文件夹失败：', 'Folder selection failed: '], ['选择路径失败：', 'Path selection failed: '],
  ['断开失败：', 'Disconnect failed: '], ['转换失败：', 'Conversion failed: '], ['创建失败：', 'Creation failed: '],
  ['下载失败：', 'Download failed: '], ['上传失败：', 'Upload failed: '], ['刷新失败：', 'Refresh failed: '],
  ['启动失败：', 'Start failed: '], ['加载失败：', 'Load failed: '], ['写入失败：', 'Write failed: '],
  ['安装失败：', 'Install failed: '], ['执行失败：', 'Run failed: '], ['部署失败：', 'Deploy failed: '],
  ['解析按键失败：', 'Failed to parse keys: '], ['校验失败：', 'Validation failed: '],
  ['选择失败：', 'Selection failed: '], ['目标库：', 'Target DB: '], ['已复制', 'Copied: '],
  ['已保存到', 'Saved to '], ['已载入', 'Loaded '], ['已读取', 'Read '], ['已导出', 'Exported '],
  ['已生成', 'Generated '], ['已导入', 'Imported '], ['启动项「', 'Startup item "'],
  ['播放失败：', 'Playback failed: '], ['正在播放：', 'Now playing: '],
  ['已缓存并开始播放：', 'Cached and now playing: '], ['已加入待播：', 'Added to queue: '],
  ['已加入播放列表：', 'Added to playlist: '], ['已加入本地音乐：', 'Added to local music: '],
  ['已下载并加入本地音乐：', 'Downloaded and added to local music: '],
  ['已添加：', 'Added: '], ['已就绪：', 'Ready: '], ['读取系统信息失败：', 'Failed to read system info: '],
  ['点击复制 ', 'Click to copy '], ['歌词 — ', 'Lyrics — '],
  ['加载清理类别失败：', 'Failed to load cleanup categories: '],
  // 🔴 动态内容包裹型错误：前缀固定、括号内是接口失败详情（无法预知）。
  //    例：`所有接口均不可用（ipwho.is: HTTP 429；ip-api.com: HTTP 403）`
  ['所有接口均不可用（', 'All interfaces unavailable ('],
  // 🔴 动态错误详情型：`获取本机公网 IP 失败：${selfError}` ——
  //    词典收录的是「获取本机公网 IP 失败」（无冒号），整串带动态后缀时匹配不上。
  ['获取本机公网 IP 失败：', 'Failed to get the public IP: '],
]

/**
 * 句尾后缀规则（与 PREFIX_RULES 镜像）：头是动态值（歌名/域名/方言名）、尾是固定
 * 文案的组合串。命中后翻译「剩余头部」，尾部用固定译文拼接。
 * 例：`「${song}」已经在本地音乐里了` → 头「歌名」+ 尾 ' is already in local music'。
 */
const SUFFIX_RULES: [string, string][] = [
  ['已经在本地音乐里了', ' is already in local music'],
  ['，换个关键字或翻页试试', '. Try another keyword or page'],
  ['（仅缓存，点「下载」才会进本地音乐）', ' (cached only; click "Download" to add to local music)'],
  ['（仅缓存，点「下载」才会加入本地音乐）', ' (cached only; click "Download" to add to local music)'],
  ['（复用了缓存文件，未重复下载）', ' (reused cached file, no duplicate download)'],
  ['方言下解析失败', ' dialect: parse failed'],
  ['（右键删除）', ' (right-click to delete)'],
  ['（本实现未支持，结果未包含这些约束）', ' (not supported here; excluded from results)'],
  ['含个人信息或近期数据，请确认后再清理', ' contains personal or recent data; confirm before cleaning'],
  ['已注册', ' registered'],
  ['已复制', ' copied'],
]

/**
 * 数字槽后缀规则：尾部含动态数字（`共 ${pages} 页`），前缀规则对不上。
 * 匹配时把键里的 `#` 编译成 `(\d+)` 锚定句尾做正则匹配，捕获的数字按序回填。
 * 例：`「${kw}」共 3 页 · 播放只缓存，下载才进本地音乐`。
 */
const SUFFIX_SLOT_RULES: [RegExp, string][] = [
  ['共 # 页 · 播放只缓存，下载才进本地音乐', '# pages · playback caches only, "Download" adds to local music'],
  ['（已依次尝试 # 家解析器；若全部不可达，通常是当前网络屏蔽了 DoH 端口或代理未放行）',
    ' (tried # resolvers in order; if all fail, the DoH port is likely blocked by your network or proxy)'],
].map(([zh, en]) => [
  new RegExp(escapeRegExp(zh).replace(/#/g, '(\\d+)') + '$'),
  en,
] as [RegExp, string])

function escapeRegExp(s: string): string {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

/**
 * 中文标点 → 英文标点。
 *
 * 🔴 只作用于**已经翻译成英文**的输出，不作用于原文。
 *    中文文案里嵌的标点（`；` `）` `，` `：` …）在英文语境下应换成半角写法，
 *    否则会出现「All interfaces unavailable (ipwho.is: HTTP 429；ip-api.com…)」这种
 *    中英混排。逐个塞进词典不现实（标点可嵌在任意位置），在这里统一处理。
 *
 *    注意 `，` → `, ` 需要补一个空格（中文逗号后无空格，英文需要），
 *    而 `；` `）` 这类本身自带视觉间隔的，直接替换即可。
 */
const PUNCT_MAP: [RegExp, string][] = [
  [/；/g, '; '],
  [/，/g, ', '],
  [/：/g, ': '],
  [/（/g, ' ('],
  [/）/g, ')'],
  [/、/g, ', '],
  [/。/g, '. '],
  [/！/g, '!'],
  [/？/g, '?'],
  [/「/g, '"'],
  [/」/g, '"'],
  [/《/g, '"'],
  [/》/g, '"'],
]

/** 译文里还含 CJK 汉字 → 说明它是**故意保留的示例内容**（如乱码演示「浣犲ソ」），不动标点 */
const HAS_CJK = /[\u4e00-\u9fff]/

/**
 * 是否含中文标点。
 * 🔴 不能用 CJK 汉字正则来判断：'；' '）' 这类标点不在 \u4e00-\u9fff 区间内。
 *    像「All interfaces unavailable (a: HTTP 429；b: HTTP 403）」这种译文
 *    一个汉字都没有，却带着中文分号 —— 正是要处理的目标。
 */
const HAS_CN_PUNCT = /[；，：（）、。！？「」《》]/

/** 把译文里的中文标点换成英文写法（无中文标点时原样返回） */
function normalizePunct(en: string): string {
  if (!HAS_CN_PUNCT.test(en)) return en
  // 🔴 译文里仍有汉字（如「粘贴乱码示例：浣犲ソ」）→ 那是刻意保留的示例内容，
  //    连同它的中文标点一起原样留着，改了反而破坏语义。
  if (HAS_CJK.test(en)) return en
  let out = en
  for (const [re, to] of PUNCT_MAP) out = out.replace(re, to)
  // 收尾多余的空格（句号后多出的那个）
  return out.replace(/[ \t]{2,}/g, ' ').replace(/[ ]+([.,;:!?])/g, '$1').trim()
}

/**
 * 对称包裹符号表。
 *
 * 🔴 为什么需要：结构化数据编辑器（JSON / YAML / CSV）里，中文值是被
 *    引号包裹的 —— 文本节点内容是 `"最深层的值"` 而不是 `最深层的值`。
 *    整句精确匹配因此失败，尽管词典里明明有「最深层的值」。
 *    剥离包裹符号后再查表即可命中，且译文保留原有的引号。
 */
const WRAPPERS: [string, string][] = [
  ['"', '"'],
  ["'", "'"],
  ['“', '”'],
  ['‘', '’'],
  ['「', '」'],
  ['『', '』'],
  ['（', '）'],
  ['《', '》'],
  ['【', '】'],
]

/**
 * 剥离对称包裹符号后再查词典，**并把包裹符号加回译文**。
 *
 * @returns 命中时返回可直接替换的译文（含包裹符号），未命中返回 undefined
 */
function lookupStripped(trimmed: string): string | undefined {
  for (const [open, close] of WRAPPERS) {
    if (trimmed.length > open.length + close.length &&
        trimmed.startsWith(open) && trimmed.endsWith(close)) {
      const inner = trimmed.slice(open.length, trimmed.length - close.length)
      const hit = dict.get(inner)
      if (hit !== undefined) return open + hit + close
    }
  }
  return undefined
}

/**
 * 翻译一段原始文本：**只做整句精确匹配**。
 * 🔴 不做词级拼凑 —— 逐词替换会产生「Yes向Icon记Language File」这类碎词乱拼，
 *    观感比保持中文更差。整句未命中 → 保持中文原样（优雅降级，词典随用随补）。
 */
export function translateRaw(raw: string): string {
  if (!raw || !CJK.test(raw)) return raw
  const trimmed = raw.trim()
  if (!trimmed) return raw
  const hit = dict.get(trimmed)
  if (hit !== undefined) return raw.replace(trimmed, normalizePunct(hit))
  // 🔴 被引号等对称符号包裹的中文（JSON/YAML/CSV 的值）：剥离包裹后再查词典，
  //    命中后把包裹符号加回去。
  //    例：`"最深层的值"` → 命中「最深层的值」→ 输出 `"Deepest value"`。
  const stripped = lookupStripped(trimmed)
  if (stripped !== undefined) {
    return raw.replace(trimmed, normalizePunct(stripped))
  }
  // 数字槽回退：Vue 会把 `共 {{n}} 张卡片` 归一成单个文本节点，插值运行时才定值。
  // 把数字串归一成 `#` 后整句查表（如 '共 # 张卡片 · 已设快捷键 #'），
  // 命中后按出现顺序把原数字回填，任意计数都能覆盖。
  if (/\d/.test(trimmed)) {
    const norm = trimmed.replace(/\d+/g, '#')
    const hitNorm = norm === trimmed ? undefined : dict.get(norm)
    if (hitNorm !== undefined) {
      const nums = trimmed.match(/\d+/g) ?? []
      let i = 0
      const en = hitNorm.replace(/#/g, () => nums[i++] ?? '#')
      return raw.replace(trimmed, normalizePunct(en))
    }
  }
  // 动态组合串（toast 模板 `复制失败：${msg}`）的兜底：按句首前缀翻译，
  // 前缀译文 + 剩余部分再做一次整句精确匹配（剩余多为错误详情 / 数据）。
  for (const [zh, en] of PREFIX_RULES) {
    if (trimmed.startsWith(zh)) {
      const rest = trimmed.slice(zh.length)
      const restEn = rest ? translateRaw(rest) : ''
      return raw.replace(trimmed, normalizePunct(en + (restEn === rest ? rest : restEn)))
    }
  }
  // 句尾后缀兜底（头是歌名/域名等动态值）：翻译剩余头部，尾部用固定译文。
  for (const [zh, en] of SUFFIX_RULES) {
    if (trimmed.length > zh.length && trimmed.endsWith(zh)) {
      const rest = trimmed.slice(0, trimmed.length - zh.length)
      const restEn = rest ? translateRaw(rest) : ''
      return raw.replace(trimmed, normalizePunct((restEn === rest ? rest : restEn) + en))
    }
  }
  // 数字槽后缀兜底（尾部含动态数字，如 `「${kw}」共 ${pages} 页 · …`）：
  // `#` 编译为 (\d+) 锚定句尾匹配，捕获数字按序回填，头部递归翻译。
  for (const [re, en] of SUFFIX_SLOT_RULES) {
    const m = trimmed.match(re)
    if (m && m.index !== undefined && m.index > 0) {
      const head = trimmed.slice(0, m.index)
      const headEn = head ? translateRaw(head) : ''
      let i = 1
      const tailEn = en.replace(/#/g, () => m[i++] ?? '#')
      return raw.replace(trimmed, normalizePunct((headEn === head ? head : headEn) + tailEn))
    }
  }
  return raw
}

// ---------------------------------------------------------------------------
// 节点处理与还原缓存
// ---------------------------------------------------------------------------

const SKIP_TAGS = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'CODE', 'PRE', 'TEXTAREA', 'KBD', 'SAMP'])

function shouldSkipEl(el: Element | null): boolean {
  if (!el) return true
  if (SKIP_TAGS.has(el.tagName)) return true
  // CM6 占位符（span.cm-placeholder 内文本）是 UI 提示而非用户数据 —— 放行翻译
  if (el.classList.contains('cm-placeholder') || el.closest('.cm-placeholder')) return false
  // 编辑器内容是用户数据；data-no-i18n 显式豁免
  return !!el.closest('[contenteditable="true"], .cm-editor, .vditor, [data-no-i18n]')
}

/**
 * 子树级跳过：仅用于决定是否**走进**该子树做文本翻译。
 * 🔴 只挡 data-no-i18n 显式豁免区。contenteditable / 编辑器**正文**由
 *    processTextNode → shouldSkipEl 兜底（属性如 placeholder / 工具栏
 *    aria-label 是 UI 文案，必须照常翻译）。
 */
function shouldSkipSubtree(el: Element | null): boolean {
  if (!el) return true
  return !!el.closest('[data-no-i18n]')
}

/** 引擎翻译过的文本节点 → 缓存原文，供切回中文时还原 */
const touchedText = new Map<Text, string>()
/** 节点的上次翻译输出，防观察器死循环 */
const lastOut = new WeakMap<Text, string>()
/** 引擎翻译过的属性 → 缓存原文 */
const touchedAttrs = new Map<Attr, string>()

function processTextNode(node: Text): void {
  const cur = node.nodeValue
  if (cur == null || !CJK.test(cur)) return
  if (lastOut.get(node) === cur) return // 是我们自己写回的译文
  const parent = node.parentElement
  if (!parent || shouldSkipEl(parent)) return
  // 🔴 原文缓存必须**随 Vue 的重写一起更新**（不能只在首次见到时记一次）：
  //    Vue 把按钮文案从「复制」改成「已复制」时，若缓存里还留着「复制」，
  //    切回中文就会显示旧文案 —— 表现为「切换后文案对不上」。
  //    能走到这里说明 cur 不是我们自己写回的译文（上面已排除），
  //    因此 cur 就是 Vue 侧的当前中文原文。
  touchedText.set(node, cur)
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
      // 🔴 用 Map 而非数组：同一属性被 Vue 改写多次时只保留**最新**原文，
      //    顺带避免数组随改写次数无限增长（还原语义与数组等价：
      //    数组按插入序写回，最后一条同样覆盖为最新原文）。
      touchedAttrs.set(attr, attr.value)
      lastOut.set(attr as unknown as Text, out)
      attr.value = out
    }
  }
}

function walkElement(root: Element): void {
  if (shouldSkipSubtree(root)) return
  // 遍历整棵子树：文本节点做翻译（由 processTextNode 自查跳过标签），
  // 每个元素都要检查属性（title/placeholder/aria-label —— 属性不跳过 TEXTAREA 等）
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
      if (el !== root && !shouldSkipSubtree(el)) translateAttrs(el)
    }
  }
}

function fullScan(): void {
  if (!document.body) return
  walkElement(document.body)
}

function restoreAll(): void {
  // 🔴🔴 必须还原**所有**被引擎改写过的节点，不能只还原仍在文档里的。
  //
  // 曾经的写法是 `if (node.isConnected) node.nodeValue = original` ——
  // 这在 keep-alive 场景下会造成英文永久残留：
  //   1. 页 A 被缓存时，整个 DOM 被移出文档（节点 isConnected === false）；
  //   2. 切回中文时，还原被整页跳过；
  //   3. 但 touchedText 随后被 clear()，原文缓存被丢弃；
  //   4. 再切回页 A，DOM 里已是英文，且再也没有任何东西把它改回中文。
  // 实测表现为「切到中文后，缓存过的工具页仍整页显示英文」。
  //
  // 节点被移出文档并不影响写回：Text.nodeValue 与节点是否在文档中无关，
  // 重新挂回时即可看到还原后的中文。
  for (const [node, original] of touchedText) {
    node.nodeValue = original
  }
  touchedText.clear()
  for (const [attr, original] of touchedAttrs) {
    attr.value = original
  }
  touchedAttrs.clear()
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
        if (!shouldSkipSubtree(el)) translateAttrs(el)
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
