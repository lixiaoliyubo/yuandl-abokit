/**
 * Vditor 运行时资源的本地地址
 * ----------------------------------------------------------------------------
 * Vditor 不是纯 npm 模块：界面文案、工具栏图标、lute 编译器、代码高亮等都在
 * **运行时**用 `addScript(cdn + '/dist/js/…')` 动态插入 <script> 加载，默认
 * `cdn` 指向 `https://unpkg.com/vditor@4.0.0`。
 *
 * 桌面工具不能依赖公网：
 *   · 断网 / 公司网络封锁 unpkg → 脚本全部 404；
 *   · WebView2 的跟踪防护也会拦第三方脚本；
 *   · 结果就是 i18n 的 Promise 链断掉，`Vditor.prototype.init` 永不执行，
 *     挂载点保持空 div —— 表现为「打开 Markdown 编辑器整页空白」，
 *     而且这个空白会连带把后续路由切换也拖成白屏。
 *
 * 所以资源统一由 `tools/sync-vditor-assets.mjs` 从 node_modules 同步到
 * `public/vditor/`，随包分发；所有要用 cdn 的地方都从这里取，**不要写死公网地址**。
 *
 * 🔴 语义是「**资源根**」，不是「dist 目录」。
 *    Vditor 内部拼接规则是 `${cdn}/dist/js/i18n/zh_CN.js`、`${cdn}/dist/css/…`，
 *    也就是说 cdn 必须指向 `public/vditor` 的**上一级**（即站点根），
 *    这样最终请求才是 `/vditor/dist/js/…`（public/vditor 下的真实结构是
 *    `js/i18n/…`，同步脚本复制的是 `dist/js` 里的内容但保留了 js/ 前缀，
 *    因此还需要在 vditor 目录下放一份 dist/ 映射 —— 见同步脚本的 PLACE_UNDER_DIST）。
 *
 * base 是相对路径（vite.config.ts `base: './'`），用 BASE_URL 拼接后
 * dev（'/'）与包内虚拟主机（'./'）都能解析到正确位置。
 */
const BASE = new URL(import.meta.env.BASE_URL, window.location.href).href.replace(/\/$/, '')

/**
 * 传给 Vditor `options.cdn` 的根地址。
 *
 * 目录约定：public/vditor/dist/… —— 同步脚本把 node_modules/vditor/dist 的
 * 内容整个放进 public/vditor/dist，于是 cdn 取站点根即可让 Vditor 拼出
 * `${BASE}/vditor/dist/js/i18n/zh_CN.js`。
 */
export const VDITOR_CDN = `${BASE}/vditor`

/** 自己 inject <script> 时用的完整前缀（含 dist）。 */
export const VDITOR_DIST = `${VDITOR_CDN}/dist`
