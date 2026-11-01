
import { isDomainAvailable } from "@/api/host";
import { postToHost } from "@/api/bridge";
import { HostMessageNames } from "@/api/messages";

/**
 * 桌面化行为（WebView2 宿主内，不要网页那套交互）
 * ----------------------------------------------------------------------------
 * 用户原话：「不能像网页一样全选或者放大缩小的这种网页动作，因为这是一个桌面应用」。
 *
 * 这里只处理 **CSS 管不到的那部分**（选中能力在 `styles/_base.scss` 里）：
 *
 *   1. **缩放**：Ctrl + 滚轮 / Ctrl + +-0 / 双指捏合 → 一律拦掉。
 *      WebView2 默认开着缩放（`IsZoomControlEnabled = true`），滚轮一动整页布局
 *      按比例放大，卡片、表格全部错位 —— 桌面应用里没有任何一处指望这个能力。
 *      宿主侧已同步关掉（`MainWindow.xaml.cs`），这里是**双保险**：即使宿主设置被
 *      回滚、或页面跑在普通浏览器里调试，行为也一致。
 *
 *   2. **拖放导航**：把文件拖到**没有** `v-drop-load` 的页面时，WebView2 会把该文件
 *      当成导航目标直接打开 —— 整个 SPA 被替换掉，只能重启应用。这里统一吞掉
 *      drop 的默认行为（带 `v-drop-load` 的页面自己 `preventDefault` 过，不受影响）。
 *
 *   3. **右键菜单**：**交回 WebView2 原生菜单**（宿主 `AreDefaultContextMenusEnabled
 *      = true`）。早期版本自绘过一套（剪切/复制/粘贴/全选/刷新/检查），2026-11-01
 *      用户决定改回原生 —— 理由见 `MainWindow.xaml.cs` 里的设置说明：原生菜单的
 *      「检查」是浏览器自己的完整链路，不需要宿主再补一套附着 DevTools 前端的代码，
 *      维护成本为零，且不会随 Edge 升级失效。
 *
 *   4. **Ctrl+A**：只在内容区（输入框 / 代码 / 结果 / 表格单元格）放行，
 *      在侧栏、页头、按钮上按下一律无效（外壳本来就不可选中，选中框不该闪一下）。
 */

/** 内容区选择器 —— 与 `_base.scss` 的可选中白名单保持一致（改一处要改两处） */
const CONTENT_SELECTOR = [
  "input",
  "textarea",
  "select",
  '[contenteditable="true"]',
  ".cm-editor",
  ".mono",
  "pre",
  "code",
  "kbd",
  ".selectable",
  ".el-table .el-table__cell",
  ".el-descriptions__content",
  ".el-alert__description",
].join(",");

/**
 * 元素是否属于「内容区」（可以选中/复制，但不一定能编辑）。
 *
 * 🔴 必须先用 `instanceof Element` 收口，不能直接 `node.closest(...)`：
 *    键盘事件的 target 在多数情况下是元素，但**不保证** —— 派发到 `window` /
 *    `document` 时 target 就是它们，那里没有 `closest`。直接调用会抛
 *    `TypeError: node?.closest is not a function`。
 */
function isContent(node: HTMLElement | null): boolean {
  if (!(node instanceof Element)) {
    return false;
  }
  return !!node.closest(CONTENT_SELECTOR);
}

/* -------------------------------------------------------------------------- */
/* 页面动作：刷新 / 开发者工具                                                  */
/* -------------------------------------------------------------------------- */

/**
 * 请求宿主整页刷新（F5 / Ctrl+Shift+R）。
 *
 * 🔴 为什么不在前端直接 `location.reload()`：开发期要的是「拿到最新源码」。
 *    改完 `.vue` 后前端靠 HMR 热替换，但一旦出现模块图失效（典型症状是控制台
 *    `Failed to fetch dynamically imported module ... 404`），`location.reload()`
 *    只会把同一个坏状态再拉一遍 —— 因为 WebView2 用的是它自己的 HTTP 缓存。
 *    宿主侧走 `CoreWebView2.Reload()` 之外还会清缓存，等价于「硬刷新」。
 *    非宿主环境（浏览器里调试）自动降级为 `location.reload()`。
 */
export function requestReload(): void {
  if (isDomainAvailable("native")) {
    postToHost(HostMessageNames.ReloadRequest, {});
    return;
  }
  window.location.reload();
}

/**
 * 请求宿主打开 WebView2 开发者工具。
 *
 * 🔴 为什么由前端转发：焦点在网页内容里时按键被 WebView2 子窗口吞掉，
 *    WPF 的 `KeyDown` / `PreviewKeyDown` 收不到 —— 前端 keydown 是唯一必经之路。
 *    宿主侧只在 Debug 构建响应（Release 包不给终端用户开调试入口）。
 *
 * 📌 只负责「打开窗口」。定位到某个元素由原生右键菜单的「检查」完成 ——
 *    那条是浏览器自带链路，前端与宿主都不参与。
 */
export function requestDevTools(): void {
  if (!isDomainAvailable("native")) {
    return;
  }
  postToHost(HostMessageNames.DevToolsRequest, {});
}

/* -------------------------------------------------------------------------- */
/* 事件装配                                                                    */
/* -------------------------------------------------------------------------- */

function hasFileDrag(event: DragEvent): boolean {
  return Array.from(event.dataTransfer?.types ?? []).includes("Files");
}

/** Ctrl/Cmd + 滚轮（含触控板双指捏合）视为缩放，拦掉 */
function onWheel(event: WheelEvent): void {
  if (event.ctrlKey || event.metaKey) {
    event.preventDefault();
  }
}

/** `gesture*` 是 WebKit 的捏合事件，Chromium 里不会触发，留着兜底无害 */
function onGesture(event: Event): void {
  event.preventDefault();
}

/**
 * 缩放 / 刷新 / 开发者工具 / 内容区外的 Ctrl+A
 */
function onKeyDown(event: KeyboardEvent): void {
  // F5 / Ctrl+F5（硬刷新）、Ctrl+Shift+R：刷新页面。
  // 🔴 必须先于「修饰键不匹配就 return」的早退，且不走浏览器默认行为 ——
  //    宿主 `AreBrowserAcceleratorKeysEnabled=false` 已交还快捷键，
  //    WebView2 自己不会响应 F5，不在这里补就彻底失效。
  if (
    event.key === "F5" ||
    (event.key === "R" && event.ctrlKey && event.shiftKey && !event.altKey)
  ) {
    event.preventDefault();
    requestReload();
    return;
  }

  // F11 / F12 / Ctrl+Shift+I → 请求宿主打开开发者工具。
  if (
    event.key === "F11" ||
    event.key === "F12" ||
    (event.key === "I" && event.ctrlKey && event.shiftKey && !event.altKey)
  ) {
    event.preventDefault();
    requestDevTools();
    return;
  }

  if (!(event.ctrlKey || event.metaKey) || event.altKey) {
    return;
  }

  // ① 缩放：Ctrl+加号 / Ctrl+减号 / Ctrl+0（= 与 _ 是未按 Shift 的同一物理键）
  if (
    event.key === "+" ||
    event.key === "=" ||
    event.key === "-" ||
    event.key === "_" ||
    event.key === "0"
  ) {
    event.preventDefault();
    return;
  }

  // ② 外壳上的全选（内容区放行，交给浏览器/编辑器）
  if (
    event.key.toLowerCase() === "a" &&
    !isContent(event.target as HTMLElement | null)
  ) {
    event.preventDefault();
  }
}

/** 拖入文件：允许 drop 落地（否则 WebView2 会把文件当导航目标） */
function onDragOver(event: DragEvent): void {
  if (hasFileDrag(event)) {
    event.preventDefault();
  }
}

/** 拖入文件松手：已由页面处理的（v-drop-load / 自定义拖放）放行，其余一律吞掉 */
function onDrop(event: DragEvent): void {
  if (event.defaultPrevented) {
    return;
  }
  if (hasFileDrag(event)) {
    event.preventDefault();
  }
}

/** 是否已装配（HMR 下 main.ts 可能被重复执行） */
let installed = false;

/**
 * 装配全部桌面化行为。**在 `main.ts` 里调用一次**（挂载前即可）。
 */
export function installDesktopShell(): void {
  if (installed) {
    return;
  }
  installed = true;

  // capture 阶段：抢在 CodeMirror / Element Plus 自己的滚轮与按键处理之前
  window.addEventListener("wheel", onWheel, { passive: false, capture: true });
  window.addEventListener("keydown", onKeyDown, true);
  window.addEventListener("dragover", onDragOver, true);
  window.addEventListener("drop", onDrop, false);
  window.addEventListener("gesturestart", onGesture, { passive: false });
  window.addEventListener("gesturechange", onGesture, { passive: false });
}
