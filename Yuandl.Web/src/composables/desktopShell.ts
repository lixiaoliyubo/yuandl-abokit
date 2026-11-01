
import { hostApi, isDomainAvailable } from "@/api/host";
import { postToHost } from "@/api/bridge";
import { HostMessageNames } from "@/api/messages";
import { findCodeEditorView } from "@/utils/cmRegistry";
import { translate } from "@/locales";
import { copyText } from '@/api/web'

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
 *   3. **右键菜单**：WebView2 默认弹的是**浏览器菜单**（返回 / 重新加载 / 另存为 /
 *      打印 / 检查）。桌面应用该有的是「剪切 / 复制 / 粘贴 / 全选」。宿主侧关掉默认
 *      菜单后，由 `AppContextMenu.vue` 渲染自己的菜单；另有「刷新页面 / 开发者工具」
 *      两项页面动作。开发期走「全功能开放」（见 `isContextMenuFullAccess`），
 *      六项恒显示、恒可点，不按目标裁剪。
 *
 *   4. **Ctrl+A**：只在内容区（输入框 / 代码 / 结果 / 表格单元格）放行，
 *      在侧栏、页头、按钮上按下一律无效（外壳本来就不可选中，选中框不该闪一下）。
 *
 * ⚠️ 本模块**不 import CodeMirror**：编辑器视图通过 `utils/cmRegistry` 的反向登记表
 *    取（详见该文件头注释），否则 60KB 的编辑器内核会被并进首屏主包。
 */

/**
 * 右键菜单可执行的动作
 * ---------------------------------------------------------------------------
 * 前四项是**文本动作**（作用于右键处的元素，需要 `target`）；
 * 后两项是**页面动作**（刷新 / 开发者工具，与 `target` 无关）。
 * 两类动作刻意放在同一个联合类型里：菜单只需一种渲染路径，差别只体现在
 * `runContextMenuAction` 的分支和是否需要 `target` 上。
 */
export type ContextMenuAction =
  "cut" | "copy" | "paste" | "selectAll" | "reload" | "devtools";

/** 一条菜单项 */
export interface ContextMenuItem {
  action: ContextMenuAction;
  label: string;
  /** 快捷键提示（仅展示，真正的按键由浏览器/编辑器自己处理） */
  shortcut: string;
  disabled: boolean;
  /** 与其他项之间画分隔线（分组用） */
  dividerBefore?: boolean;
  /** 危险/调试类动作，用次要色渲染 */
  muted?: boolean;
}

/** 菜单状态（`AppContextMenu.vue` 消费） */
interface ContextMenuState {
  visible: boolean;
  x: number;
  y: number;
  items: ContextMenuItem[];
}

const state = reactive<ContextMenuState>({
  visible: false,
  x: 0,
  y: 0,
  items: [],
});

/** 菜单当前针对的元素（右键发生处） */
let target: HTMLElement | null = null;

/** 只读状态给组件用 */
export const contextMenuState = readonly(state);

/* -------------------------------------------------------------------------- */
/* 目标判定                                                                    */
/* -------------------------------------------------------------------------- */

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

/** 不可编辑的 input 类型（点了也不该出现剪切/粘贴） */
const NON_TEXT_INPUT_TYPES = new Set([
  "checkbox",
  "radio",
  "button",
  "submit",
  "reset",
  "file",
  "range",
  "color",
  "image",
]);

/** 原生文本输入控件 */
type TextField = HTMLInputElement | HTMLTextAreaElement;

/** 返回文本字段。 */
function asTextField(node: Element | null): TextField | null {
  if (node instanceof HTMLTextAreaElement) {
    return node;
  }
  if (
    node instanceof HTMLInputElement &&
    !NON_TEXT_INPUT_TYPES.has(node.type)
  ) {
    return node;
  }
  return null;
}

/** 元素是否处于「可编辑」状态（能剪切/粘贴） */
function isEditable(node: HTMLElement | null): boolean {
  if (!node) {
    return false;
  }
  if (asTextField(node)) {
    return !(node as TextField).disabled && !(node as TextField).readOnly;
  }
  const editable = node.closest('[contenteditable="true"]');
  if (editable) {
    return true;
  }
  // CodeMirror：只读模式会把 contentDOM 的 contenteditable 置为 false
  const cmContent = node.closest(".cm-editor")?.querySelector(".cm-content");
  return cmContent?.getAttribute("contenteditable") === "true";
}

/**
 * 元素是否属于「内容区」（可以选中/复制，但不一定能编辑）。
 *
 * 🔴 必须先用 `instanceof Element` 收口，不能直接 `node.closest(...)`：
 *    `contextmenu` 的 target 在多数情况下是元素，但**不保证** ——
 *    派发到 `window` / `document` 时 target 就是它们，那里没有 `closest`。
 *    直接调用会抛 `TypeError: node?.closest is not a function`，
 *    异常一抛出，后面的 `state.visible = true` 永远执行不到，
 *    表现为「右键完全没反应」且只在控制台留一行难懂的 TypeError。
 */
function isContent(node: HTMLElement | null): boolean {
  if (!(node instanceof Element)) {
    return false;
  }
  return !!node.closest(CONTENT_SELECTOR);
}

/** 当前选区文本（输入控件优先，其次文档选区） */
function selectionText(node: HTMLElement | null): string {
  const field = asTextField(node);
  if (field) {
    const start = field.selectionStart ?? 0;
    const end = field.selectionEnd ?? 0;
    return start === end ? "" : field.value.slice(start, end);
  }
  return window.getSelection()?.toString() ?? "";
}

/* -------------------------------------------------------------------------- */
/* 剪贴板（宿主桥优先，浏览器降级）                                             */
/* -------------------------------------------------------------------------- */

async function writeClipboard(text: string): Promise<boolean> {
  try {
    if (isDomainAvailable("native")) {
      await copyText(text);
      return true;
    }
    await navigator.clipboard.writeText(text);
    return true;
  } catch (cause: unknown) {
    ElMessage.error(
      `复制失败：${cause instanceof Error ? cause.message : String(cause)}`,
    );
    return false;
  }
}

/** 读取剪贴板。 */
async function readClipboard(): Promise<string | null> {
  try {
    if (isDomainAvailable("native")) {
      return (await hostApi.native.readClipboardText()).text;
    }
    return await navigator.clipboard.readText();
  } catch (cause: unknown) {
    ElMessage.error(
      `读取剪贴板失败：${cause instanceof Error ? cause.message : String(cause)}`,
    );
    return null;
  }
}

/* -------------------------------------------------------------------------- */
/* 写入 / 全选                                                                 */
/* -------------------------------------------------------------------------- */

/**
 * 往编辑器里插入文本。
 *
 * 三条路径，优先级从精确到兜底：
 *   ① 原生 input/textarea → `setRangeText` + 手动补 `input` 事件（Vue 的 v-model 靠它收值）；
 *   ② CodeMirror → 直接 `view.dispatch(replaceSelection)`，光标与撤销栈都由 CM 自己维护；
 *   ③ 其它 contenteditable → `document.execCommand('insertText')`。
 *
 * 🔴 ② 之所以走登记表（`utils/cmRegistry`）而不是 import CodeMirror：编辑器内核是按页
 *    懒加载的，直接 import 会把 60KB 并进首屏主包。`import type` 编译后会被擦除。
 */
function insertText(node: HTMLElement, text: string): void {
  const field = asTextField(node);
  if (field) {
    field.focus();
    const start = field.selectionStart ?? field.value.length;
    const end = field.selectionEnd ?? start;
    field.setRangeText(text, start, end, "end");
    // setRangeText 不触发事件，必须手动补一个，否则 v-model 收不到（界面不回显）
    field.dispatchEvent(new Event("input", { bubbles: true }));
    return;
  }

  const view = findCodeEditorView(node);
  if (view) {
    if (view.state.readOnly) {
      return;
    }
    view.dispatch(view.state.replaceSelection(text));
    view.focus();
    return;
  }

  const editable = node.closest<HTMLElement>('[contenteditable="true"]');
  if (editable) {
    editable.focus();
    document.execCommand("insertText", false, text);
  }
}

/** 全选：输入控件走 select()，CodeMirror 走 selection 派发，其余用显式 Range */
function selectAll(node: HTMLElement): void {
  const field = asTextField(node);
  if (field) {
    field.focus();
    field.select();
    return;
  }

  const view = findCodeEditorView(node);
  if (view) {
    view.dispatch({ selection: { anchor: 0, head: view.state.doc.length } });
    view.focus();
    return;
  }

  const scope = node.closest<HTMLElement>('[contenteditable="true"]') ?? node;
  const selection = window.getSelection();
  if (!selection) {
    return;
  }
  const range = document.createRange();
  range.selectNodeContents(scope);
  selection.removeAllRanges();
  selection.addRange(range);
}

/* -------------------------------------------------------------------------- */
/* 开发期：全功能开放                                                            */
/* -------------------------------------------------------------------------- */

/**
 * 「右键全部功能开放」开关的存储键（localStorage，跨会话记住）。
 *
 * 取值同 `CONTEXT_MENU_KEY`：只有显式的 `'off'` 关闭，其余（含未设置）视为开启。
 * 稳定之后只要把它置为 `'off'`，菜单就回到「按目标裁剪 + 无选区置灰」的成品行为，
 * 不用改代码。
 */
const CONTEXT_MENU_FULL_KEY = "yd-context-menu-full";

/**
 * 右键菜单是否「全功能开放」（**当前默认开启**：项目处于开发阶段）。
 *
 * 开启时菜单恒为六项（剪切 / 复制 / 粘贴 / 全选 / 刷新页面 / 开发者工具），
 * 且一律可点 —— 不按「是否在内容区」「是否可编辑」「有没有选区」裁剪或置灰。
 * 开发期要的就是「哪儿都能右键、点了一定有用」：排查一个只读面板里的报错文本时，
 * 目标既不是 input 也没有选区，按成品规则菜单会只剩两项，最需要的复制反而不在。
 */
export function isContextMenuFullAccess(): boolean {
  try {
    return window.localStorage.getItem(CONTEXT_MENU_FULL_KEY) !== "off";
  } catch {
    return true;
  }
}

/**
 * 设置「全功能开放」开关。
 *
 * 仅由开发/调试入口调用；发布前调 `setContextMenuFullAccess(false)` 即可恢复成品行为。
 */
export function setContextMenuFullAccess(enabled: boolean): void {
  try {
    window.localStorage.setItem(CONTEXT_MENU_FULL_KEY, enabled ? "on" : "off");
  } catch {
    /* 存储不可用 → 仅当前会话生效 */
  }
}

/** 提示「这个位置不能写入」（走词条，跟随当前语言） */
function notifyNotEditable(): void {
  ElMessage.info(translate("shell.contextMenu.notEditable"));
}

/* -------------------------------------------------------------------------- */
/* 菜单动作                                                                    */
/* -------------------------------------------------------------------------- */

/** 关闭右键菜单 */
export function closeContextMenu(): void {
  if (state.visible) {
    state.visible = false;
  }
}

/** 执行菜单项 */
export async function runContextMenuAction(
  action: ContextMenuAction,
): Promise<void> {
  // 页面动作先于 target 校验：它们在空白处右键也该能用
  if (action === "reload") {
    closeContextMenu();
    requestReload();
    return;
  }
  if (action === "devtools") {
    // 带上右键处的视口坐标：宿主据此在 DevTools 里定位并高亮这个元素
    // （与 Edge「右键 → 检查」同一个体验）。坐标要在 closeContextMenu 之前取。
    const point = { x: state.x, y: state.y };
    closeContextMenu();
    requestDevTools(point);
    return;
  }

  const node = target;
  closeContextMenu();
  if (!node) {
    return;
  }

  const full = isContextMenuFullAccess();

  switch (action) {
    case "copy": {
      const text = selectionText(node);
      if (text) {
        await writeClipboard(text);
        return;
      }
      // 全开放模式下退化为「复制右键处元素的文本」——没选区时点复制不该毫无反应
      if (full) {
        const fallback = node.innerText?.trim();
        if (fallback) {
          await writeClipboard(fallback);
        }
      }
      return;
    }
    case "cut": {
      const text = selectionText(node);
      if (!text) {
        return;
      }
      if (!(await writeClipboard(text))) {
        return;
      }
      // 只读位置删不掉原文：已经复制成功，静默收尾（提示会打断连续的复制动作）
      if (isEditable(node)) {
        insertText(node, "");
      }
      return;
    }
    case "paste": {
      const text = await readClipboard();
      if (!text) {
        return;
      }
      // insertText 对不可编辑的元素是静默无效的，这里必须显式告诉用户一次
      if (!isEditable(node)) {
        notifyNotEditable();
        return;
      }
      insertText(node, text);
      return;
    }
    case "selectAll":
      selectAll(node);
      return;
  }
}

/* -------------------------------------------------------------------------- */
/* 页面动作：刷新 / 开发者工具                                                  */
/* -------------------------------------------------------------------------- */

/**
 * 请求宿主整页刷新（F5 / 右键「刷新页面」）。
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
 * 🔴 带坐标时（右键菜单的「检查」）：宿主会让 DevTools 直接**定位并高亮**
 *    该坐标处的元素，对齐 Edge / Chrome「右键 → 检查」的行为；不带坐标（F12 等
 *    快捷键入口）就只是把 DevTools 打开，不抢选中态。
 *
 * @param point 右键处的**视口坐标**（clientX / clientY）。省略则只开窗口。
 */
export function requestDevTools(point?: { x: number; y: number }): void {
  if (!isDomainAvailable("native")) {
    return;
  }
  postToHost(
    HostMessageNames.DevToolsRequest,
    point ? { x: Math.round(point.x), y: Math.round(point.y) } : {},
  );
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
 * 缩放 / 刷新 / 开发者工具 / 内容区外的 Ctrl+A（顺带用 Esc 关右键菜单）
 */
function onKeyDown(event: KeyboardEvent): void {
  if (event.key === "Escape") {
    closeContextMenu();
    return;
  }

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

/**
 * 自绘右键菜单的总开关（localStorage，跨会话记住）。
 *
 * 取值：只有显式的 `'off'` 关闭，其余（含未设置）一律视为开启 ——
 * 这样默认行为就是「已开启」，与需求「先开启」一致，不必让用户先配一遍。
 */
const CONTEXT_MENU_KEY = "yd-context-menu";

/** 自绘右键菜单是否启用（默认启用） */
export function isContextMenuEnabled(): boolean {
  try {
    return window.localStorage.getItem(CONTEXT_MENU_KEY) !== "off";
  } catch {
    // 存储不可用（隐私模式 / 沙箱）→ 用默认值
    return true;
  }
}

/**
 * 设置自绘右键菜单开关，立即生效并持久化。
 *
 * 关闭后右键完全交回 WebView2 原生菜单（带拼写检查 / 翻译等浏览器能力）；
 * 开启则使用本项目自绘菜单（多出「刷新页面 F5」「开发者工具 F12」两项）。
 */
export function setContextMenuEnabled(enabled: boolean): void {
  try {
    window.localStorage.setItem(CONTEXT_MENU_KEY, enabled ? "on" : "off");
  } catch {
    /* 存储不可用 → 仅当前会话生效 */
  }
  if (!enabled) {
    closeContextMenu();
  }
}

/**
 * 右键：关掉浏览器菜单，按目标决定弹出自己的菜单。
 *
 * 🔴 必须挂在**冒泡**阶段，且先看 `defaultPrevented`：
 *    项目里已有多处页面级右键菜单（会话消息、取色器、二维码、接口树…），它们用
 *    `@contextmenu.prevent[.stop]` 接管。若本监听器抢在 capture 阶段执行，就会出现
 *    「两个菜单同时弹」；挂冒泡 + 认 `defaultPrevented`／被 `stop` 掉，页面自己的
 *    菜单永远优先，本菜单只是**兜底**。
 *
 * ⚠️ 外壳上右键也弹菜单（只是没有文本动作，只剩「刷新页面 / 开发者工具」）。
 *    早期版本在这里直接 `return`，导致「控制台报错时在空白处右键没有任何反应」，
 *    而刷新恰恰是排查时需要的能力 —— 菜单兜底就该处处可用。
 */
function onContextMenu(event: MouseEvent): void {
  if (event.defaultPrevented) {
    return;
  }

  // 🔴 总开关必须在 `preventDefault()` **之前**判断：
  //    `yd-context-menu = 'off'` 的语义是「完全交回 WebView2 原生菜单」，
  //    一旦先 preventDefault 再把函数返回，右键就变成什么菜单都没有。
  //    保留这个开关是需求本身的要求（「先开启，稳定了再关闭」）：
  //    自绘菜单提供「刷新 / 开发者工具」，原生则天然带拼写检查、翻译等能力，
  //    留一个持久化开关就能不改代码切换，出问题时也能一键排除干扰。
  if (!isContextMenuEnabled()) {
    return;
  }

  event.preventDefault();

  // target 可能是 window / document（事件直接派发到它们时没有 closest），
  // 只有真正的 Element 才继续做内容区判定 —— 详见 isContent 的注释。
  const raw = event.target;
  const node = raw instanceof Element ? (raw as HTMLElement) : null;
  const inContent = node !== null && isContent(node);
  const editable = node !== null && isEditable(node);
  const full = isContextMenuFullAccess();

  const items: ContextMenuItem[] = [];

  // 🔴 菜单项文案走词条（`shell.contextMenu.*`）：右键菜单在每次弹出时构造，
  //    用 `translate()` 按**当前**语言取值，切语言后再右键即是新语言。
  //
  // 🔴 全开放模式（开发期，见 `isContextMenuFullAccess`）：四项文本动作**恒全部
  //    出现、恒可点**，不再看 inContent / editable / hasSelection。
  //    成品行为仍保留在 else 分支里，开关一关就自动回到裁剪逻辑。
  if (full || editable) {
    const hasSelection = node !== null && selectionText(node).length > 0;
    items.push(
      {
        action: "cut",
        label: translate("shell.contextMenu.cut"),
        shortcut: "Ctrl+X",
        disabled: full ? false : !hasSelection,
      },
      {
        action: "copy",
        label: translate("shell.contextMenu.copy"),
        shortcut: "Ctrl+C",
        disabled: full ? false : !hasSelection,
      },
      {
        action: "paste",
        label: translate("shell.contextMenu.paste"),
        shortcut: "Ctrl+V",
        disabled: false,
      },
      {
        action: "selectAll",
        label: translate("shell.contextMenu.selectAll"),
        shortcut: "Ctrl+A",
        disabled: false,
      },
    );
  } else if (inContent) {
    const hasSelection = selectionText(node!).length > 0;
    items.push(
      {
        action: "copy",
        label: translate("shell.contextMenu.copy"),
        shortcut: "Ctrl+C",
        disabled: !hasSelection,
      },
      {
        action: "selectAll",
        label: translate("shell.contextMenu.selectAll"),
        shortcut: "Ctrl+A",
        disabled: false,
      },
    );
  }

  // 页面动作恒在末尾：与上面的文本动作之间画一条分隔线
  items.push(
    {
      action: "reload",
      label: translate("shell.contextMenu.reload"),
      shortcut: "F5",
      disabled: false,
      dividerBefore: items.length > 0,
    },
    {
      action: "devtools",
      label: translate("shell.contextMenu.devtools"),
      shortcut: "F12",
      disabled: false,
      muted: true,
    },
  );

  // 全开放模式下任何右键处都作为动作落点（复制该处文本、全选该处内容），
  // 成品行为只认内容区，避免在侧栏 / 页头上误触发选中。
  target = full || inContent ? node : null;
  state.items = items;
  state.x = event.clientX;
  state.y = event.clientY;
  state.visible = true;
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
  // 冒泡阶段（不是 capture）：给页面自己的右键菜单让路，理由见 onContextMenu
  window.addEventListener("contextmenu", onContextMenu, false);
  window.addEventListener("gesturestart", onGesture, { passive: false });
  window.addEventListener("gesturechange", onGesture, { passive: false });

  // 菜单的关闭时机：点击任意处（菜单自身除外）/ 滚动 / 窗口失焦。
  //
  // 🔴 必须排除菜单内部：pointerdown 早于 click，若在这里把 visible 置 false，
  //    `v-if` 会在 click 派发前就把菜单卸掉 —— 表现为"点了没反应"。
  //
  // 🔴 三个监听都必须「菜单没开就早退」。原因：`scroll`/`pointerdown` 在 capture
  //    阶段监听的是**整棵文档树**，任何一个内部容器（Element Plus 的滚动条、
  //    代码编辑器的虚拟滚动、Vditor 的模式切换）发生滚动或按下，都会把刚打开
  //    的菜单立刻关掉。早期版本没有这个早退，表现为「右键菜单偶尔一闪就没了」。
  window.addEventListener(
    "pointerdown",
    (event) => {
      if (!state.visible) {
        return;
      }
      // 同 isContent：target 不保证是 Element（可能是 window / document），
      // 先收口再 closest，否则这里抛错会让菜单永远关不掉。
      const raw = event.target;
      if (raw instanceof Element && raw.closest(".app-context-menu")) {
        return;
      }
      closeContextMenu();
    },
    true,
  );
  window.addEventListener("blur", () => {
    if (state.visible) {
      closeContextMenu();
    }
  });
  window.addEventListener("resize", () => {
    if (state.visible) {
      closeContextMenu();
    }
  });
  window.addEventListener(
    "scroll",
    () => {
      if (state.visible) {
        closeContextMenu();
      }
    },
    { passive: true, capture: true },
  );
}

