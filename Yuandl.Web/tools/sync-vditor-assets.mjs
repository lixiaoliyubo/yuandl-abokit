// tools/sync-vditor-assets.mjs
// ---------------------------------------------------------------------------
// 把 Vditor 的运行时资源从 node_modules 同步到 public/vditor/ 。
//
// 为什么必须这么做
// ---------------------------------------------------------------------------
// Vditor 不是「纯 npm 模块」，它把一大批能力做成了**运行时脚本**：
//   · dist/js/i18n/zh_CN.js        —— 界面文案
//   · dist/js/icons/ant.js         —— 工具栏图标（SVG 字符串）
//   · dist/js/lute/lute.min.js      —— Markdown → HTML 编译器（WASM）
//   · dist/js/highlight.js/…       —— 代码高亮
//   · dist/js/katex、mermaid…      —— 公式 / 图表 / 流程图渲染器
// 初始化时它用 `addScript(cdn + '/dist/js/…')` 动态插入 <script> 加载，默认
// cdn = `https://unpkg.com/vditor@4.0.0`。
//
// 后果：**断网、公司网络封锁 unpkg、或 WebView2 的跟踪防护拦截**时，这些脚本
// 全部加载失败。i18n 的 .then(init) 链断掉后 `Vditor.prototype.init` 永不执行，
// 编辑器挂载点保持空 div —— 表现为「打开 Markdown 编辑器整页空白」，并且因为
// 初始化是同步抛出的 Promise 拒绝、没有被路由守卫捕获，后续路由切换也跟着白屏。
// 这不是网络偶发问题，而是**离线可用性缺陷**：桌面工具不该依赖公网 CDN。
//
// 做法：把需要的那部分 dist 复制到 public/vditor/（Vite 原样拷进 dist），
// 前端 createVditor 时传 `cdn: <base>vditor` 指向本地。
//
// 体积取舍
// ---------------------------------------------------------------------------
// 完整 dist 24MB（mathjax 6.5M / lute 3.6M / mermaid 3.5M / graphviz 2M …）。
// 安装包里塞 24MB 渲染器不划算，这里只带「Markdown 编辑器必需 + 轻量增强」：
//   ✅ i18n / icons / lute        —— 必需，缺一个编辑器就起不来
//   ✅ highlight.js               —— 代码高亮（预览模式在用）
//   ✅ katex                      —— 行内公式 $…$，1.5M 可接受
//   ❌ mathjax                    —— 与 katex 功能重叠，6.5M 不值
//   ❌ mermaid / graphviz / …     —— 图表渲染，日常 Markdown 笔记极少用
// 缺的渲染器 Vditor 只在遇到对应语法时才去加载，缺失不会影响编辑器本身。
//
// 用法：node tools/sync-vditor-assets.mjs
//       已接进 package.json 的 dev / build 前置步骤，无需手动执行。
// ---------------------------------------------------------------------------
import { cpSync, existsSync, mkdirSync, readdirSync, rmSync, statSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { fileURLToPath } from 'node:url'

const webRoot = join(dirname(fileURLToPath(import.meta.url)), '..')
const sourceRoot = join(webRoot, 'node_modules', 'vditor', 'dist')
// 🔴 目标目录必须带一层 dist：Vditor 内部拼接规则是
//      `${options.cdn}/dist/js/i18n/zh_CN.js`
//    所以 cdn 只给到「站点根/vditor」，dist 由它自己拼。同步时把
//    node_modules/vditor/dist 的内容整体放进 public/vditor/dist，
//    最终 URL 才是 /vditor/dist/js/i18n/zh_CN.js（与 public 下的真实文件对齐）。
//
//    踩过的坑：曾把内容直接铺在 public/vditor/js/… 并让 cdn 指向 public/vditor，
//    结果 Vditor 又拼了一层 dist，实际请求 /vditor/dist/js/… 全部 404，
//    编辑器照样白屏 —— 目录结构必须与 Vditor 的拼接约定严格一致。
const targetRoot = join(webRoot, 'public', 'vditor', 'dist')

/** 需要随包分发的子路径（相对 node_modules/vditor/dist） */
const INCLUDE = [
  'js/i18n',
  'js/icons',
  'js/lute',
  'js/highlight.js',
  'js/katex',
  'css',
  'images', // emoji 图片（emojiPath 指向这里）
  'index.css', // 编辑器自身样式（前端已 import，这里是给运行时 <link> 兜底）
]

if (!existsSync(sourceRoot)) {
  console.error(`[vditor] 未找到 ${sourceRoot}，请先执行 npm install`)
  process.exit(1)
}

// 🔴 全程**不做删除**，只做覆盖式同步。
//    cpSync 会按需创建目录并覆盖同名文件，对于「上游删除了某文件」的情况，
//    旧文件会残留 —— 这里接受这个代价：残留文件不会被任何代码引用，
//    对运行零影响，而删除几百个文件在各种安全策略下都可能被拦下
//    （本机就撞上过 node 删除保护 shim：单次批量删除超过 50 个直接抛错，
//      连带把整个 dev / build 启动流程打断）。宁可多几个死文件，也不要
//    让构建因为删文件失败。
mkdirSync(targetRoot, { recursive: true })

let bytes = 0
let count = 0

for (const relativePath of INCLUDE) {
  const from = join(sourceRoot, relativePath)
  if (!existsSync(from)) {
    // 上游版本变化导致某目录消失时给出提示，但不中断构建
    console.warn(`[vditor] 跳过（不存在）：${relativePath}`)
    continue
  }
  const to = join(targetRoot, relativePath)
  mkdirSync(dirname(to), { recursive: true })
  cpSync(from, to, { recursive: true, force: true })
  count += 1
  bytes += measure(to)
}

/** 递归统计字节数（仅用于打印日志） */
function measure(path) {
  const info = statSync(path)
  if (!info.isDirectory()) {
    return info.size
  }
  let total = 0
  for (const entry of readdirSync(path, { withFileTypes: true })) {
    total += measure(join(path, entry.name))
  }
  return total
}

// readdirSync 已在顶部统一 import

// ---------------------------------------------------------------------------
// 🔴 字体去重（唯一一处删除例外）：KaTeX 的字体带 ttf / woff / woff2 三份同源
//    格式，桌面端 WebView2 是现代 Chromium，@font-face 的 src 列表 woff2 必中，
//    ttf / woff 永远不会被下载 —— 纯死重（约 0.8MB）。只清 katex/fonts，
//    其余目录仍维持「只覆盖不删除」的策略不变。
// ---------------------------------------------------------------------------
const katexFontsDir = join(targetRoot, 'js', 'katex', 'fonts')
let prunedBytes = 0
let prunedCount = 0

function pruneFonts(path) {
  for (const entry of readdirSync(path, { withFileTypes: true })) {
    const full = join(path, entry.name)
    if (entry.isDirectory()) {
      pruneFonts(full)
    } else if (/\.(ttf|woff)$/i.test(entry.name)) {
      prunedBytes += statSync(full).size
      rmSync(full)
      prunedCount += 1
    }
  }
}

if (existsSync(katexFontsDir)) {
  pruneFonts(katexFontsDir)
}

console.log(
  `[vditor] 已同步 ${count} 项到 public/vditor（${(bytes / 1024 / 1024).toFixed(1)} MB）` +
    (prunedCount > 0
      ? `，裁掉 ${prunedCount} 个冗余字体（ttf/woff，-${(prunedBytes / 1024 / 1024).toFixed(1)} MB）`
      : ''),
)
