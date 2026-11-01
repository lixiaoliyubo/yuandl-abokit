<script setup lang="ts">
import {
  computed,
  h,
  nextTick,
  onBeforeUnmount,
  onErrorCaptured,
  onMounted,
  ref,
  watch,
} from "vue";
import { ElButton } from 'element-plus'
import { useAppStore } from "@/stores/app";
import { Back, CircleClose, Close, Delete, RefreshRight, Right } from "@element-plus/icons-vue";
import {
  useNavStore,
  glyphFromHex,
  loadPersistedTabs,
  persistTabs,
  PERSISTED_TABS_LIMIT,
} from "@/stores/nav";
import { DESKTOP_ONLY_GROUP, HOME_MENU_ITEM } from "@/navigation/menu";
import type { MenuGroupDef, MenuItemDef } from "@/navigation/menu";
import TitleBar from "@/components/TitleBar.vue";
import { useThemeStore } from "@/stores/theme";
import { useFontStore } from "@/stores/font";
import { getWebView, onHostEvent, postToHost } from "@/api/bridge";
import { HostMessageNames, type HomeHotkeyPayload, type UpdateAvailablePayload } from "@/api/messages";
import { hostApi, isDomainAvailable } from "@/api/host";
import { isHostAvailable } from "@/api/web";
import { HostCallError } from "@/api/bridge";
import MenuSearchOverlay from "@/components/MenuSearchOverlay.vue";
import DependencyGuard from "@/components/DependencyGuard.vue";
import PageSkeleton from "@/components/PageSkeleton.vue";
import { routeLoading } from "@/router";
import { skeletonVariant } from "@/router/skeletons";
import { requestReload } from "@/composables/desktopShell";
import { useTabsWheelScroll } from "@/composables/useTabsWheelScroll";
import { mountBackgroundParallax } from "@/utils/backgroundParallax";
import { usePageTasksStore } from "@/stores/pageTasks";
import type { HomePageStateResult } from "@/types/host";
import zhCn from "element-plus/es/locale/lang/zh-cn";
import enUs from "element-plus/es/locale/lang/en";

const { t, te, locale } = useI18n();

/** Element Plus 内置文案随语言响应式切换（el-config-provider） */
const epLocale = computed(() => (locale.value === "en-US" ? enUs : zhCn));

const route = useRoute();
const router = useRouter();
const app = useAppStore();

/**
 * 是否跑在 WebView2 壳里（浏览器直开为 false）。
 *
 * 🔴 与 `isHostAvailable()` 不是一回事：后者问「桥接通不通」，这里问「有没有壳」。
 *    浏览器里桥接当然不通，但那不是故障 —— 「未连接宿主 / 重试连接」这类提示
 *    对浏览器用户毫无意义，只会让人以为坏了。
 */
const inWebView2 = !!getWebView();

/** 侧栏底部状态文案：连上了 / 壳在但桥接断了 / 纯浏览器 */
const hostStatusText = computed(() => {
  if (app.hostConnected) return t("shell.hostConnected");
  return inWebView2 ? t("shell.hostDisconnected") : t("shell.browserMode");
});

const nav = useNavStore();
const theme = useThemeStore();
const font = useFontStore();
/** 页面任务注册表：关闭 / 刷新标签页前查询、停止页面上正在跑的任务 */
const pageTasks = usePageTasksStore();

// ---------------------------------------------------------------------------
// 页头多标签页（已打开页面，类浏览器标签）
// ---------------------------------------------------------------------------
// 🔴 以路由为唯一标识：`name` 直接用 path，激活态由 route.path 驱动，
//    不单独维护 active 状态 —— 避免「路由已变但标签未跟随」的竞态。
// 🔴 关闭当前标签后跳相邻标签；全部关完回首页。
// 🔴 2026-10-30（UX 方案 #3）：标签列表持久化到 localStorage（LRU 10 条），
//    重启后**恢复记录但停在首页** —— 记录只供用户点回，不自动激活任何旧 tab。
interface PageTab {
  path: string;
  title: string;
  /** 🔴 钉住的 tab 常驻首页之后，不参与 LRU 裁剪、不可关闭（2026-10-30 用户需求） */
  pinned?: boolean;
}
const restoredTabs = loadPersistedTabs()
  // 持久化里的路径必须是当前路由表能解析的（防止路由改名后残留死 tab）
  .filter((t) => t.path !== "/" && router.resolve(t.path).matched.length > 0)
  // 标题按当前语言重新解析（上次会话存的是当时语言的文案）
  .map((t) => ({ path: t.path, title: tabTitle(t.path), pinned: t.pinned }));
const openedTabs = ref<PageTab[]>([
  // 🔴 首页 tab 常驻且必须在最前：持久化恢复的旧 tab 依次排在后面。
  //    曾经只在 route watch（immediate）里 push 当前页 —— 启动时首页被
  //    append 到恢复列表末尾，视觉上「首页跑到选卡最后一个」。
  { path: "/", title: tabTitle("/") },
  // 钉住的 tab 恢复后仍紧贴首页（稳定分区：钉住区保持原相对顺序）
  ...restoredTabs.filter((t) => t.pinned),
  ...restoredTabs.filter((t) => !t.pinned),
]);

/**
 * 标签数超过上限时从最旧开始裁（首页 tab、钉住 tab 与当前激活 tab 永不裁）。
 *
 * 🔴 有任务在跑的 tab 也不裁：LRU 裁剪是**无提示**的自动行为，静默掐掉一个
 *    正在扫描 / 正在监听的页面会让人以为工具坏了。宁可暂时超出上限。
 * 🔴 仍然显式停一次任务：万一后续改成强制裁剪，也不会留下宿主侧连接。
 */
function trimTabs(activePath: string): void {
  while (openedTabs.value.length > PERSISTED_TABS_LIMIT) {
    const idx = openedTabs.value.findIndex(
      (t) =>
        t.path !== "/" &&
        !t.pinned &&
        t.path !== activePath &&
        !pageTasks.hasActive(t.path),
    );
    if (idx === -1) break;
    const [dropped] = openedTabs.value.splice(idx, 1);
    void pageTasks.stopAll(dropped.path);
  }
}

// 任何标签变化（新开/关闭/标题随语言刷新）都立即落盘
watch(
  openedTabs,
  (tabs) => {
    persistTabs(tabs);
    // 页签增删 / 标题变长变短都会挪动页签位置，滑块要跟着重新贴合
    void nextTick(() => syncTabGlider());
  },
  { deep: true },
);

/**
 * 路由标题 → 当前语言的文案。
 *
 * 🔴 路由表存的是 `meta.titleKey`（**词条 key**，不是文案本身）——
 *    真正的文案在 `pages.routeTitles.<titleKey>`，由 `t()` 按当前语言解析。
 *    这样切到英文后标签页标题 / 收藏卡片标题才会跟着变。
 */
function routeTitle(path: string, fallback: string = path): string {
  const resolved = router.resolve(path);
  const key = resolved.meta?.titleKey;
  if (!key) return fallback;
  return t("pages.routeTitles." + key);
}

/** tab 标题：首页固定「首页」；其余取路由 meta.titleKey 解析出的当前语言标题，缺失时回退路径 */
function tabTitle(path: string): string {
  if (path === "/") return t("shell.tabs.home");
  return routeTitle(path);
}

/**
 * 当前页面的说明文案（页面标题区副标题）。
 *
 * 🔴 复用首页卡片墙的描述词条 `pages.homeCardDesc.<titleKey>` ——
 *    它与 `pages.routeTitles.<titleKey>` 键完全同构（同一路由名派生），
 *    标题、菜单、卡片描述三处指向同一页面时键必须一致，否则必然漂移。
 * 🔴 只覆盖已登记描述的页面（约 62 个）；其余页面返回空串，标题区只显示标题。
 *    这里用 `te()` 探测而不是维护白名单：新增描述词条后自动生效。
 */
const pageDescription = computed<string>(() => {
  const meta = router.resolve(route.path).meta as
    { titleKey?: string } | undefined;
  const key = meta?.titleKey;
  if (!key) return "";
  const fullKey = `pages.homeCardDesc.${key}`;
  return te(fullKey) ? t(fullKey) : "";
});

/**
 * 侧栏菜单项 hover 的 Tooltip 文案（用户 2026-10-30 全站约定）：
 * 页面里不再渲染「菜单标题 + 描述」，描述只出现在这里。
 * 与 pageDescription 同源（pages.homeCardDesc.<titleKey>），未登记的页面返回空串
 * —— 模板据此决定是否包 el-tooltip。
 */
function menuDescription(path: string): string {
  const key = router.resolve(path).meta?.titleKey;
  if (!key) return "";
  const fullKey = `pages.homeCardDesc.${key}`;
  return te(fullKey) ? t(fullKey) : "";
}

/**
 * 页面主体的滚动容器。
 *
 * 🔴 滚动容器从 el-main 下移到了 `.shell__page`（标题区需要常驻不滚），
 *    于是「切页回到顶部」不能再依赖浏览器默认行为，必须在这里手动复位。
 */
const pageScrollRef = ref<HTMLElement | null>(null);

watch(
  () => route.path,
  (path) => {
    // 切页回到顶部：等 DOM 更新完再复位，避免新页首帧带着上一页的滚动位置
    void nextTick(() => {
      if (pageScrollRef.value) pageScrollRef.value.scrollTop = 0;
      // 高亮滑块跟着激活页签走（等 is-active 类落到新页签上再量位置）
      syncTabGlider();
    });
    if (openedTabs.value.some((t) => t.path === path)) {
      // 已存在的 tab 顺带把标题规整（修复早期以路径入栈的「/」标题）
      const tab = openedTabs.value.find((t) => t.path === path)!;
      if (tab.title !== tabTitle(path)) tab.title = tabTitle(path);
      return;
    }
    // 🔴 404 / 无法解析的路由不进 tab：否则「页面不存在」会被持久化，
    //    重启后残留死选卡（用户实测启动时 tabs 里挂着历史 404 页）。
    //    🔴 catch-all（name === 'not-found'）**有** matched 记录，
    //       matched.length 判断拦不住它，必须按名字过滤。
    const resolved = router.resolve(path);
    if (resolved.matched.length === 0 || resolved.name === "not-found") {
      return;
    }
    openedTabs.value.push({ path, title: tabTitle(path) });
    trimTabs(path);
  },
  { immediate: true },
);

/**
 * 语言切换后刷新已打开标签页的标题。
 *
 * 🔴 为什么必须单独 watch：`tabTitle()` 把词条**解析成字符串**存进
 *    `openedTabs`，而 `watch(() => route.path)` 只在路由变化时触发 ——
 *    切语言不会换路由，那些字符串就还是旧语言的文案。
 *    这里按新语言重新解析一遍，标题才跟着切。
 */
watch(locale, () => {
  for (const tab of openedTabs.value) {
    tab.title = tabTitle(tab.path);
  }
});

/** 响应标签页点击事件。 */
function onTabClick(name: string | number): void {
  const path = String(name);
  if (path !== route.path) void router.push(path);
}

/**
 * 页签高亮滑块（平移指示器）
 * ---------------------------------------------------------------------------
 * 用户 2026-11-01：激活态不要「瞬间换底色」，要像按钮组滑块那样**从上一个
 * 页签平移到新页签**（A、B、C 三个页签，B 激活时点 A，高亮块从 B 滑到 A）。
 *
 * 做法：在 `.el-tabs__nav` 里塞一个绝对定位的 `.shell__tab-glider`，
 * 由 JS 按当前 `.el-tabs__item.is-active` 的 offsetLeft / offsetWidth 定位，
 * `is-active` 自身只留文字色与字重（不再画底色）。
 *
 * 🔴 为什么手动 append 到 `.el-tabs__nav` 而不是写在模板里：
 *    `.el-tabs__nav` 是 el-tabs 的内部结构，模板插槽碰不到；而滑块必须是
 *    nav 的**直接子元素**，才能在「页签多到放不下」时跟着 nav 的 translateX
 *    一起滚动（useTabsWheelScroll 驱动的也是这套滚动）。
 *    因此每次同步都先 querySelector 找一遍 —— EP 重建 nav 时滑块会被丢弃，
 *    找回来重挂即可。
 */
const pageTabsRef = ref<{ $el: HTMLElement } | null>(null);

/** 页签滑块的 ResizeObserver：页签增删 / 语言 / 字号变化都会让页签宽度变。 */
let tabGliderRo: ResizeObserver | null = null;

/**
 * 把高亮滑块移到当前激活页签（并让宽度贴合页签）。
 * @param silent 为 true 时立即就位、不播平移（首帧避免「从 0 滑进来」）
 */
function syncTabGlider(silent = false): void {
  const nav = pageTabsRef.value?.$el.querySelector<HTMLElement>(
    ".el-tabs__nav",
  );
  const active = nav?.querySelector<HTMLElement>(".el-tabs__item.is-active");
  if (!nav || !active) return;

  let glider = nav.querySelector<HTMLElement>(".shell__tab-glider");
  if (!glider) {
    glider = document.createElement("span");
    glider.className = "shell__tab-glider";
    // 纯装饰：不参与无障碍树、不接鼠标（否则页签的 hover / 关闭按钮会失灵）
    glider.setAttribute("aria-hidden", "true");
    nav.appendChild(glider);
  }

  // 🔴 先量后写：offsetLeft/offsetWidth 会强制一次布局，和写样式交替会多回流一轮
  const left = active.offsetLeft;
  const width = active.offsetWidth;

  if (silent) glider.style.setProperty("transition", "none");
  glider.style.width = `${width}px`;
  glider.style.transform = `translateX(${left}px)`;
  if (silent) {
    // 让 silent 定位先落地，再恢复过渡；否则下一次移动会从 x=0 滑过来
    void glider.offsetWidth;
    glider.style.removeProperty("transition");
  }
}

/**
 * 开始盯住页签栏宽度（幂等，只在首次调用时生效）。
 * 🔴 只观察 `.el-tabs__nav`：滑块是 absolute 定位，不会反过来改 nav 尺寸，
 *    所以不会出现「观察 → 回调改样式 → 又触发观察」的循环。
 */
function watchTabGliderResize(): void {
  if (tabGliderRo) return;
  const nav = pageTabsRef.value?.$el.querySelector<HTMLElement>(
    ".el-tabs__nav",
  );
  if (!nav) return;
  tabGliderRo = new ResizeObserver(() => syncTabGlider());
  tabGliderRo.observe(nav);
}

/**
 * 关闭 / 刷新前确认：把待关闭标签页里的活跃任务逐条列出。
 *
 * 🔴 只在**确实有任务在跑**时弹窗 —— 平常关 tab 不应该多一次点击。
 * 🔴 用 VNode 而不是拼 HTML 字符串：任务名来自词条，走 text 节点更安全，
 *    也不需要 `dangerouslyUseHTMLString`。
 * @param paths 本次要关闭 / 刷新的页面路由
 * @returns 用户是否确认继续（无任务时恒为 true）
 */
async function confirmStopTasks(paths: readonly string[]): Promise<boolean> {
  const entries = paths
    .map((path) => ({ path, tasks: pageTasks.activeTasks(path) }))
    .filter((entry) => entry.tasks.length > 0);
  if (entries.length === 0) return true;

  // 🔴 样式走内联：ElMessageBox 的内容挂在 body 上，App.vue 的 scoped 样式够不到
  const content = h("div", { style: "max-width: 420px;" }, [
    h("p", { style: "margin: 0 0 6px;" }, t("shell.tabs.busyLead")),
    h(
      "ul",
      { style: "margin: 0 0 8px; padding-left: 18px; max-height: 220px; overflow: auto;" },
      entries.map((entry) =>
        h(
          "li",
          { key: entry.path },
          `${tabTitle(entry.path)}：${entry.tasks
            .map((task) => t(task.label))
            .join("、")}`,
        ),
      ),
    ),
    h("p", { style: "margin: 0;" }, t("shell.tabs.busyTail")),
  ]);

  try {
    await ElMessageBox.confirm(content, t("shell.tabs.busyTitle"), {
      type: "warning",
      confirmButtonText: t("shell.tabs.busyConfirm"),
      cancelButtonText: t("shell.tabs.busyCancel"),
      // 误点遮罩就取消掉一个正在跑的扫描，代价太大
      closeOnClickModal: false,
    });
    return true;
  } catch {
    // 取消 / 关闭弹窗：放弃本次操作
    return false;
  }
}

/**
 * 停止这些页面上的全部任务。
 * @param paths 页面路由
 */
async function stopTasksOf(paths: readonly string[]): Promise<void> {
  await Promise.all(paths.map((path) => pageTasks.stopAll(path)));
}

/** 关闭标签页（钉住的 tab 不可关，与浏览器钉住标签语义一致）。 */
async function closeTab(name: string | number): Promise<void> {
  const path = String(name);
  if (path === "/") return; // 首页 tab 常驻不可关闭
  const before = openedTabs.value.findIndex((t) => t.path === path);
  if (before === -1 || openedTabs.value[before].pinned) return;

  // 有任务在跑 → 先确认，再显式停止（不依赖页面自己的 onBeforeUnmount）
  if (!(await confirmStopTasks([path]))) return;
  await stopTasksOf([path]);

  // 确认期间用户可能已经切页 / 关掉别的 tab，索引必须重新定位
  const idx = openedTabs.value.findIndex((t) => t.path === path);
  if (idx === -1) return;
  openedTabs.value.splice(idx, 1);
  if (path === route.path) {
    const next = openedTabs.value[idx] ?? openedTabs.value[idx - 1];
    void router.push(next?.path ?? "/");
  }
}

/**
 * 钉住 / 取消钉住标签页（tab 上的图钉图标 + 右键菜单，2026-10-30 用户需求）。
 *
 * 排位规则：
 * - 钉住 → 移到「首页 + 已钉区」之后（即第一个未钉 tab 之前）；
 * - 取消 → 追加到未钉区末尾。
 * 🔴 刻意不记录「钉住前的原始下标」再恢复：重启 / 关 tab / LRU 裁剪都会让
 *    原下标失效，按原下标恢复反而会插出意外的空档；追加到未钉区末尾
 *    （等同「最新使用」位置）最可预期。
 */
function togglePinTab(path: string): void {
  const idx = openedTabs.value.findIndex((t) => t.path === path);
  if (idx === -1 || path === "/") return;
  const tab = openedTabs.value[idx];
  openedTabs.value.splice(idx, 1);
  if (tab.pinned) {
    tab.pinned = false;
    openedTabs.value.push(tab);
    return;
  }
  tab.pinned = true;
  const firstUnpinned = openedTabs.value.findIndex(
    (t, i) => i > 0 && !t.pinned,
  );
  if (firstUnpinned === -1) {
    openedTabs.value.push(tab);
  } else {
    openedTabs.value.splice(firstUnpinned, 0, tab);
  }
}

/**
 * keep-alive 的 include 列表 = 已打开 tab 的路由名。
 * 🔴 视图组件用 defineOptions({ name }) 显式命名（批量脚本生成），
 *    include 按组件名匹配；关闭 tab 时路由名随之移出列表，缓存自动释放。
 * 🔴 tab 打开的页面切换不再重新挂载 —— 重型页面（Vditor/音频/数据库等）
 *    反复 mount/unmount 的长销毁链正是"点着点着卡死"的主要来源。
 */
const tabCacheNames = computed(() =>
  openedTabs.value
    .map((t) => String(router.resolve(t.path).name ?? ""))
    .filter(Boolean)
    .filter((name) => !refreshExcluded.value.has(name)),
);

/**
 * 刷新 tab 时临时排除的缓存名 —— keep-alive 的 include 里没有它，
 * 下一次挂载就是全新实例（缓存随之作废），恢复后继续正常缓存。
 */
const refreshExcluded = ref(new Set<string>());
/** 刷新当前页时短暂卸载路由视图（配合排除集 = 彻底重建）。 */
const refreshing = ref(false);

/**
 * 刷新某个 tab 对应的页面。
 *
 * 🔴 仅 v-if 重挂不够：keep-alive 会把旧实例缓存原样取回，必须先把路由名
 *    移出 include，重挂完成后（nextTick）再还回去 —— 缓存即被重建。
 * 🔴 刷新 = 销毁重建，正在跑的任务会随实例一起消失，因此走和关闭相同的确认链路。
 */
async function refreshTab(path: string): Promise<void> {
  const name = String(router.resolve(path).name ?? "");
  if (!name) return;
  if (!(await confirmStopTasks([path]))) return;
  await stopTasksOf([path]);
  if (path !== route.path) {
    await router.push(path);
  }

  const excluded = new Set(refreshExcluded.value);
  excluded.add(name);
  refreshExcluded.value = excluded;
  await nextTick();
  if (path === route.path) {
    refreshing.value = true;
    await nextTick();
    refreshing.value = false;
  }

  const restored = new Set(refreshExcluded.value);
  restored.delete(name);
  refreshExcluded.value = restored;
}

// ---------------------------------------------------------------------------
// 标签页右键菜单（关闭 / 关闭其它 / 关闭左侧 / 关闭右侧 / 全部关闭 / 刷新）
// ---------------------------------------------------------------------------
const tabMenu = ref({ visible: false, x: 0, y: 0, path: "" });

/** el-tabs 上原捕获 contextmenu：从事件目标回查所属 tab 的 path。 */
function onTabsContextmenu(e: MouseEvent): void {
  const item = (e.target as HTMLElement | null)?.closest(
    ".shell__page-tabs .el-tabs__item",
  ) as HTMLElement | null;
  if (!item) return;
  // 🔴 EP 给每个 tab 项写入 id="tab-<paneName>"；paneName 就是我们的路由 path
  const path = item.id.replace(/^tab-/, "");
  if (!openedTabs.value.some((t) => t.path === path)) return;
  e.preventDefault();
  tabMenu.value = {
    visible: true,
    x: Math.max(8, Math.min(e.clientX, window.innerWidth - TAB_MENU_W - 8)),
    y: Math.max(8, Math.min(e.clientY, window.innerHeight - TAB_MENU_H - 8)),
    path,
  };
}

/** 全局按下：点在菜单外就关（菜单内的按下交给动作按钮本身）。 */
function onTabMenuPointerDown(e: MouseEvent): void {
  if (!tabMenu.value.visible) return;
  if ((e.target as HTMLElement | null)?.closest(".tab-ctx-menu")) return;
  closeTabMenu();
}

/** Esc 关闭。 */
function onTabMenuKeydown(e: KeyboardEvent): void {
  if (e.key === "Escape" && tabMenu.value.visible) closeTabMenu();
}

onMounted(() => {
  window.addEventListener("pointerdown", onTabMenuPointerDown, true);
  window.addEventListener("keydown", onTabMenuKeydown);
  // 页签高亮滑块：首帧直接就位（不播平移），随后开始盯页签栏宽度变化
  void nextTick(() => {
    syncTabGlider(true);
    watchTabGliderResize();
  });
});

onBeforeUnmount(() => {
  window.removeEventListener("pointerdown", onTabMenuPointerDown, true);
  window.removeEventListener("keydown", onTabMenuKeydown);
  tabGliderRo?.disconnect();
  tabGliderRo = null;
});

/** 菜单估算尺寸：用于贴边收敛（避免被窗口裁掉）。 */
const TAB_MENU_W = 190;
const TAB_MENU_H = 268;

/** 关闭右键菜单（点击别处 / Esc / 执行任一动作）。 */
function closeTabMenu(): void {
  tabMenu.value = { ...tabMenu.value, visible: false };
}

/** 菜单动作共用的收尾：关菜单（动作本身可能是异步的，不等它结束）。 */
function withMenu(fn: () => void | Promise<void>): () => void {
  return () => {
    void fn();
    closeTabMenu();
  };
}

/**
 * 批量关闭的统一前置：确认 + 停止任务。
 *
 * 🔴 多个页面各有任务时**合并成一次确认**，逐页弹窗会点到手软。
 * @param paths 本次要关闭的页面路由
 * @returns 是否继续执行关闭
 */
async function prepareBatchClose(paths: readonly string[]): Promise<boolean> {
  if (paths.length === 0) return false;
  if (!(await confirmStopTasks(paths))) return false;
  await stopTasksOf(paths);
  return true;
}

/** 右键菜单：钉住 / 取消钉住该 tab。 */
const ctxPin = withMenu(() => togglePinTab(tabMenu.value.path));

/** 右键菜单：关闭该 tab（首页不可关，按钮置灰）。 */
const ctxClose = withMenu(() => closeTab(tabMenu.value.path));

/** 右键菜单：关闭其它（保留首页与右键的这一个）。 */
const ctxCloseOthers = withMenu(async () => {
  const keep = new Set(["/", tabMenu.value.path]);
  const paths = openedTabs.value.map((t) => t.path).filter((p) => !keep.has(p));
  if (!(await prepareBatchClose(paths))) return;
  openedTabs.value = openedTabs.value.filter((t) => keep.has(t.path));
  if (!keep.has(route.path)) void router.push(tabMenu.value.path);
});

/** 右键菜单：关闭左侧（首页 index 0 常驻，只清 1..idx-1）。 */
const ctxCloseLeft = withMenu(async () => {
  const idx = openedTabs.value.findIndex((t) => t.path === tabMenu.value.path);
  if (idx <= 1) return;
  const paths = openedTabs.value.slice(1, idx).map((t) => t.path);
  if (!(await prepareBatchClose(paths))) return;
  const drop = new Set(paths);
  openedTabs.value = openedTabs.value.filter((t) => !drop.has(t.path));
  if (!openedTabs.value.some((t) => t.path === route.path)) {
    void router.push(tabMenu.value.path);
  }
});

/** 右键菜单：关闭右侧。 */
const ctxCloseRight = withMenu(async () => {
  const idx = openedTabs.value.findIndex((t) => t.path === tabMenu.value.path);
  if (idx === -1) return;
  const paths = openedTabs.value.slice(idx + 1).map((t) => t.path);
  if (!(await prepareBatchClose(paths))) return;
  const drop = new Set(paths);
  openedTabs.value = openedTabs.value.filter((t) => !drop.has(t.path));
  // 被关的是当前页 → 跳到右键的这个
  if (!openedTabs.value.some((t) => t.path === route.path)) {
    void router.push(tabMenu.value.path);
  }
});

/** 右键菜单：全部关闭（除首页常驻），回首页。 */
const ctxCloseAll = withMenu(async () => {
  const paths = openedTabs.value.map((t) => t.path).filter((p) => p !== "/");
  if (!(await prepareBatchClose(paths))) return;
  openedTabs.value = openedTabs.value.filter((t) => t.path === "/");
  void router.push("/");
});

/** 右键菜单：刷新该 tab 的页面。 */
const ctxRefresh = withMenu(() => void refreshTab(tabMenu.value.path));

/** 菜单项的可执行性（首页 / 越界位置灰掉对应项）。 */
const tabMenuFlags = computed(() => {
  const path = tabMenu.value.path;
  const idx = openedTabs.value.findIndex((t) => t.path === path);
  return {
    closable: path !== "/" && idx !== -1 && !openedTabs.value[idx]?.pinned,
    hasLeft: idx > 1, // 首页（0）之后、目标之前还有非首页 tab
    hasRight: idx !== -1 && idx < openedTabs.value.length - 1,
    pinned: openedTabs.value[idx]?.pinned === true,
  };
});

// ---------------------------------------------------------------------------
// 路由错误边界
// ---------------------------------------------------------------------------
// 见模板里 <component :is="Component" v-if="!routeError"> 的注释。
// 这里保存「可读的失败原因」；非空即渲染 el-result 兜底页。
const routeError = ref("");

/**
 * 记录渲染失败并给出兜底页。
 *
 * 触发来源有两处，都走这里：
 *   1. `main.ts` 的 `app.config.errorHandler` → `yd:route-error` 自定义事件；
 *   2. 本组件的 `onErrorCaptured`（能捕获子组件 setup / 渲染异常的场景）。
 *
 * 🔴 为什么不能只靠 `onErrorCaptured`：页面组件是懒加载的异步组件，
 *    `router-view` 内部 resolve 失败发生在渲染调度之外，根组件的
 *    errorCaptured 钩子接不到，必须叠加 app 级 errorHandler 才兜得住。
 */
function onUnhandled(error: unknown): void {
  const message = error instanceof Error ? error.message : String(error);
  console.error("[App] 页面渲染失败：", error);
  routeError.value = message || t("shell.unknownError");
}

// main.ts 的全局 errorHandler 转发进来（见 onUnhandled 注释）
window.addEventListener("yd:route-error", (event) => {
  onUnhandled((event as CustomEvent<unknown>).detail);
});

// 子组件链路上的同步异常：兜一层，避免冒到顶层卸载整个 router-view
onErrorCaptured((error) => {
  onUnhandled(error);
  return false;
});

/**
 * 恢复：清掉错误标记并整页刷新。
 *
 * 为什么刷新而不是原地重挂：懒加载 chunk 失败通常是**模块图/缓存已坏**
 * （控制台伴随 `Failed to fetch dynamically imported module`），
 * 原地重挂只会再失败一次。整页刷新（宿主侧还会清缓存）才治本。
 */
function recoverRoute(): void {
  routeError.value = "";
  requestReload();
}

/** 返回首页。 */
function goHome(): void {
  routeError.value = "";
  if (route.path === "/") {
    requestReload();
    return;
  }
  void router.push("/");
}

/**
 * 新页面开始加载时自动清掉上一次的错误 —— 用户从菜单点了别的页，
 * 就不该再看到上一页的白屏兜底。
 */
watch(
  () => route.path,
  () => {
    if (routeError.value) {
      routeError.value = "";
    }
  },
);

// ---------------------------------------------------------------------------
// 侧边菜单
// ---------------------------------------------------------------------------
// 结构来自前端常量 `@/navigation/menu`（route + icon + groupKey，**不含文案**）。
// 标题按当前语言现解析：分组取 `pages.routeTitles.group.<groupKey>`，
// 菜单项取路由 `meta.titleKey` 对应的 `pages.routeTitles.*` —— 切语言即时生效。
// 宿主不再下发菜单，也不再画原生 TreeView（这也让三套主题天然覆盖菜单，
// 原生 TreeView 的画笔在 App.xaml 里，改主题它不会跟随）。

/**
 * 当前展开的分组标识（`groupKey`，不是标题文案）。
 *
 * 🔴 手风琴（accordion）语义：**至多一个分组展开**，点开 A 时 B 自动收起。
 *    互斥本身交给 `el-menu` 的 `:unique-opened`（EP 内部 `openMenu` 会把不在
 *    同一路径上的分组过滤掉），本 ref 只负责另外两件事：
 *      ① 「重建后应该展开哪一组」—— 见 `menuKey`；
 *      ② 记住用户的选择，供「侧栏折叠 → 展开」往返后恢复。
 *
 * 🔴 为什么必须同时维护：EP 的 `default-openeds` **只在实例创建时读一次**
 *    （`menu.mjs` 里 `openedMenus` 初始化后再没有任何对它的 watch），
 *    组件不重建时改这个数组毫无效果。所以「程序化改展开集合」必须靠重建。
 */
const openedGroups = ref<string[]>([]);

/** 响应分组打开事件。 */
function onGroupOpen(index: string): void {
  openedGroups.value = [index];
}

/** 响应分组关闭事件。 */
function onGroupClose(index: string): void {
  openedGroups.value = openedGroups.value.filter((key) => key !== index);
}

/** 窄屏抽屉是否打开 */

// ---------------------------------------------------------------------------
// 侧栏折叠（悬浮按钮）
// ---------------------------------------------------------------------------
// 为什么是「悬浮」而非 header 里的按钮：侧栏宽度由 `el-aside` 的 width 属性
// 驱动，按钮若放在侧栏内部会被一起压到 64px 的折叠宽度里 —— 折叠后按钮自己
// 也得跟着变小，用户很难再点开。悬浮在**侧栏与内容区的交界线**上则始终可见、
// 位置恒定（这是所有 IDE 的通行做法，如 VS Code / WebStorm）。
//
// 🔴 折叠态宽度独立于 `--ydl-aside-width`（那个 token 是 220px 展开宽度），
//    故新增 `--ydl-aside-collapsed-width: 64px`（见 _themes.scss）。
//    → 折叠宽度必须 ≥ 图标 16px + 左右 padding，且能容纳缩进后的子项。
const ASIDE_COLLAPSED_KEY = "yd-aside-collapsed";

/**
 * 侧栏是否折叠。
 *
 * 初值同步读 localStorage —— 侧栏是**首屏就渲染**的结构，
 * 若等 onMounted 再设会出现「先展开 220px 再缩到 64px」的跳动。
 */
const asideCollapsed = ref(readAsideCollapsed());

/** 读取侧栏折叠的。 */
function readAsideCollapsed(): boolean {
  try {
    return localStorage.getItem(ASIDE_COLLAPSED_KEY) === "1";
  } catch {
    // 隐私模式 / 存储被禁用：退回展开态，不影响功能
    return false;
  }
}

/** 切换侧栏。 */
function toggleAside(): void {
  asideCollapsed.value = !asideCollapsed.value;
  try {
    localStorage.setItem(ASIDE_COLLAPSED_KEY, asideCollapsed.value ? "1" : "0");
  } catch {
    // 持久化失败只影响「下次启动的记忆」，当前会话仍生效，不打断用户
  }
}

/** 折叠按钮的语义标签（含状态，供读屏与 tooltip） */
const asideToggleLabel = computed(() =>
  asideCollapsed.value ? t("shell.nav.expand") : t("shell.nav.collapse"),
);

// ---------------------------------------------------------------------------
// 菜单显示模式：平铺（不分分类） / 按名称 A-Z 排序（2026-10-30 用户需求）
// ---------------------------------------------------------------------------
// 两个独立开关，均持久化到 localStorage（与侧栏折叠态同一套读写口径：
// 初值在 setup 阶段同步读，避免首屏跳动；写失败只影响下次启动的记忆）。
const MENU_FLAT_KEY = "yd-menu-flat";
const MENU_SORT_KEY = "yd-menu-sort";

/** 读取菜单显示开关。 */
function readMenuFlag(key: string): boolean {
  try {
    return localStorage.getItem(key) === "1";
  } catch {
    // 存储不可用：退回默认值
    return false;
  }
}

/** 写入菜单显示开关。 */
function writeMenuFlag(key: string, on: boolean): void {
  try {
    localStorage.setItem(key, on ? "1" : "0");
  } catch {
    // 持久化失败只影响「下次启动的记忆」，当前会话仍生效
  }
}

/** 是否平铺显示（隐藏分组标题，所有工具直接列成一级菜单） */
const menuFlat = ref(readMenuFlag(MENU_FLAT_KEY));

/** 是否按名称 A-Z 排序（按当前语言的标题，中文走拼音序） */
const menuSorted = ref(readMenuFlag(MENU_SORT_KEY));

/** 切换平铺显示。 */
function toggleMenuFlat(): void {
  menuFlat.value = !menuFlat.value;
  writeMenuFlag(MENU_FLAT_KEY, menuFlat.value);
}

/** 切换 A-Z 排序。 */
function toggleMenuSort(): void {
  menuSorted.value = !menuSorted.value;
  writeMenuFlag(MENU_SORT_KEY, menuSorted.value);
}

/** 平铺开关的 tooltip（含状态语义） */
const flatToggleLabel = computed(() =>
  menuFlat.value ? t("shell.nav.flatOn") : t("shell.nav.flatOff"),
);

/** 排序开关的 tooltip（含状态语义） */
const sortToggleLabel = computed(() =>
  menuSorted.value ? t("shell.nav.sortOn") : t("shell.nav.sortOff"),
);

// ---------------------------------------------------------------------------
// 菜单搜索（侧栏顶部）
// ---------------------------------------------------------------------------
// 放在侧栏顶部而非标题栏：菜单有 9 组 57 项，滚动查找成本高；
// 搜索框紧邻被过滤对象，符合「输入 → 结果在正下方」的空间一致性。
// 🔴 搜索**只过滤不排序**：保持宿主下发的原顺序（分组内顺序即使用频率），
//    重新按相关度排序会让用户每次输入的菜单位置都变，反而更难形成肌肉记忆。
const searchKeyword = ref("");

/**
 * 分组标题 → 当前语言的文案。
 *
 * 🔴 菜单常量里只有 `groupKey`（**受控标识**），真正的文案在
 *    `pages.routeTitles.group.<groupKey>`，由 `t()` 按当前语言解析。
 */
function groupTitle(groupKey: string): string {
  return t("pages.routeTitles.group." + groupKey);
}

/** 分组标题是否命中关键词（分组名命中时保留整组，便于「按分组浏览」） */
function groupMatches(group: MenuGroupDef, keyword: string): boolean {
  return groupTitle(group.groupKey).toLowerCase().includes(keyword);
}

/**
 * 按关键词过滤后的分组树。
 *
 * 两条命中路径：① 分组名命中 → 整组保留；② 仅子项命中 → 只保留命中的子项。
 * 另：子项标题或路由命中都算 —— 路由命中让「记得路径但记不住名称」也能找到。
 *
 * 🔴 标题匹配必须用**当前语言**的文案（`routeTitle`），否则英文模式下
 *    只有中文关键词能命中、英文关键词搜不到。
 */
const filteredGroups = computed<readonly MenuGroupDef[]>(() => {
  const keyword = searchKeyword.value.trim().toLowerCase();
  if (!keyword) {
    return nav.groups;
  }

  const result: MenuGroupDef[] = [];
  for (const group of nav.groups) {
    const items = groupMatches(group, keyword)
      ? group.items
      : group.items.filter(
          (item) =>
            routeTitle(item.route).toLowerCase().includes(keyword) ||
            item.route.toLowerCase().includes(keyword),
        );
    if (items.length > 0) {
      result.push({ ...group, items });
    }
  }
  return result;
});

/**
 * 按当前语言标题排序（`menuSorted` 开启时启用）。
 *
 * 🔴 `localeCompare` 带当前 locale：中文走拼音序、英文走字母序 ——
 *    「A-Z」在两种语言下都符合直觉。始终返回新数组，不改菜单常量。
 */
function sortByTitle(items: readonly MenuItemDef[]): MenuItemDef[] {
  if (!menuSorted.value) return [...items];
  return [...items].sort((a, b) =>
    routeTitle(a.route).localeCompare(routeTitle(b.route), locale.value),
  );
}

/**
 * 是否浏览器直开（无宿主）。
 *
 * 🔴 只影响**菜单结构**，不碰业务：宿主可用时菜单与改造前逐字一致。
 */
const webMode = computed(() => !isHostAvailable());

/** 该项在当前环境是否不可用（桌面专属 + 无宿主） */
function isDesktopOnly(item: MenuItemDef): boolean {
  return webMode.value && item.hostOnly === true;
}

/**
 * 菜单树（已按运行环境分叉）。
 *
 * 浏览器直开时把 `hostOnly` 项从各自分组摘出来，统一收进末尾的「桌面专属」分组：
 * 原分组照常只显示能跑的项，桌面专属分组默认收起、项置灰（点一次给提示）。
 * **不直接隐藏** —— 用户要能看到桌面版还有哪些工具，这也是唯一的引导位。
 */
const webGroups = computed<readonly MenuGroupDef[]>(() => {
  if (!webMode.value) {
    return filteredGroups.value;
  }

  const groups: MenuGroupDef[] = [];
  const desktopItems: MenuItemDef[] = [];
  for (const group of filteredGroups.value) {
    const runnable = group.items.filter((item) => item.hostOnly !== true);
    desktopItems.push(...group.items.filter((item) => item.hostOnly === true));
    if (runnable.length > 0) {
      groups.push({ ...group, items: runnable });
    }
  }
  if (desktopItems.length > 0) {
    groups.push({ ...DESKTOP_ONLY_GROUP, items: desktopItems });
  }
  return groups;
});

/** 分组模式的展示树：搜索过滤 → 组内按需排序 */
const displayGroups = computed<MenuGroupDef[]>(() =>
  webGroups.value.map((group) => ({
    ...group,
    items: sortByTitle(group.items),
  })),
);

/** 平铺模式的展示列表：跨组全量工具，按需做**全局** A-Z（平铺语义下用户要的是全集排序） */
const flatItems = computed<MenuItemDef[]>(() =>
  sortByTitle(webGroups.value.flatMap((group) => group.items)),
);

/**
 * 「首页」一级项是否可见。
 *
 * 🔴 用户 2026-11-01：「首页」不再是「常用」分组里的子项，而是**置顶的一级菜单项**。
 *    它不属于任何分组，所以不参与 `filteredGroups`，搜索匹配要单独算。
 */
const homeNavVisible = computed(() => {
  const keyword = searchKeyword.value.trim().toLowerCase();
  if (!keyword) return true;
  return (
    routeTitle(HOME_MENU_ITEM.route).toLowerCase().includes(keyword) ||
    HOME_MENU_ITEM.route.toLowerCase().includes(keyword)
  );
});

/** 搜索命中的叶子项总数（用于空态提示与计数） */
const searchHitCount = computed(
  () =>
    webGroups.value.reduce((sum, group) => sum + group.items.length, 0) +
    (homeNavVisible.value ? 1 : 0),
);

/** 是否处于「搜索无结果」状态（区别于「菜单本身为空」） */
const searchMissed = computed(
  () => searchKeyword.value.trim().length > 0 && searchHitCount.value === 0,
);

/** 是否处于「关键词过滤」态（用于菜单行为分支） */
const isSearching = computed(() => searchKeyword.value.trim().length > 0);

/** 搜索命中的第一个叶子项路由：自动「选中」它，Enter 直接打开 */
const firstHitRoute = computed(() => {
  // 首页是一级项且排在最前，命中时它就是第一个
  if (homeNavVisible.value) return HOME_MENU_ITEM.route;
  for (const group of filteredGroups.value) {
    const first = group.items[0];
    if (first) return first.route;
  }
  return "";
});

/** Enter 打开第一个命中项（并清空搜索回到完整菜单） */
function openFirstHit(): void {
  const target = firstHitRoute.value;
  if (!target) return;
  if (target !== route.path) void router.push(target);
  clearSearch();
}

/**
 * 搜索中强制展开所有分组。
 *
 * 理由：搜索时用户要的是「一眼看到全部命中」，若沿用用户手动折叠的状态，
 * 命中的项可能藏在折叠组里 —— 看起来像「搜不到」。
 * 手风琴语义下这一点更关键：不强制全展开的话，命中项只要不在唯一那组里就等于搜不到。
 */
const effectiveOpenedGroups = computed(() =>
  isSearching.value
    ? filteredGroups.value.map((group) => group.groupKey)
    : openedGroups.value,
);

/**
 * 是否启用「同时只允许一个分组展开」。
 *
 * 🔴 搜索期间必须关掉：结果可能横跨 8 个分组，此时点开某一组的标题会（按互斥语义）
 *    把其余命中组一并收起 —— 用户会误以为「刚才还搜到的东西没了」。
 *    所以只在非搜索态互斥；搜索态允许并存，退出搜索后由重建统一收回单选。
 */
const uniqueOpened = computed(() => !isSearching.value);

/** 清空搜索并（可选）把焦点交还输入框 */
const searchInputRef = ref<{ focus: () => void } | null>(null);

/** 清空搜索。 */
function clearSearch(): void {
  searchKeyword.value = "";
  searchInputRef.value?.focus();
}

/** 当前路由命中的分组标识 —— 用于把菜单滚动到当前项附近并默认展开该组 */
const activeGroupKey = computed(() => {
  const hit = nav.groups.find((group) =>
    group.items.some((item) => item.route === route.path),
  );
  return hit?.groupKey ?? "";
});

/**
 * `el-menu` 的重建键。
 *
 * 🔴 为什么需要它：`default-openeds` 在 EP 里**没有 watch**，只在实例创建时读一次
 *    （`element-plus/es/components/menu/src/menu.mjs` 的 `openedMenus` 初始化之后，
 *    再没有任何地方读过它）。因此有三处「程序化改变展开集合」的需求时，
 *    唯一可靠的手段就是换 key 让组件重建：
 *      ① 侧栏折叠 ↔ 展开（折叠态 `openedMenus` 会被 EP 清空）；
 *      ② 进入 / 退出搜索（搜索态强制全展开）；
 *      ③ 当前路由换到了另一个分组（热键跳转、首页卡片跳转等非菜单入口）。
 *
 * 🔴 刻意**不包含** `openedGroups` 本身：用户点标题展开/收起是由 EP 内部状态驱动的，
 *    若把它算进 key，每次点击都会立刻重建菜单 —— 收起动画被砍掉、滚动位置重置，
 *    还可能与 `unique-opened` 的互斥过程打架（视觉上是"闪一下"）。
 *    用户的点击只更新 `openedGroups` 这份镜像，不进 key。
 *
 * 值只用三个离散维度编码，故输入关键词的过程中不会反复重建。
 */
const menuKey = computed(
  () =>
    `${asideCollapsed.value ? "collapsed" : "expanded"}|` +
    `${isSearching.value ? "search" : "normal"}|` +
    `${activeGroupKey.value || "-"}|` +
    // 平铺 / 排序切换会改变 el-menu 的子项结构（分组 ↔ 一级平铺），必须重建
    `${menuFlat.value ? "flat" : "grouped"}|` +
    `${menuSorted.value ? "az" : "nat"}`,
);

/**
 * 分组标识 → 字形。
 *
 * `el-menu` 的表头插槽只给标题字符串，要同时画图标只能用 `#title` 插槽，
 * 那里拿不到分组对象 —— 故先建一张查找表。
 */
const glyphByGroup = computed(() => {
  const map = new Map<string, string>();
  for (const group of nav.groups) {
    map.set(group.groupKey, glyphFromHex(group.icon));
  }
  // 「桌面专属」是运行期合成的分组，不在菜单常量里
  map.set(DESKTOP_ONLY_GROUP.groupKey, glyphFromHex(DESKTOP_ONLY_GROUP.icon));
  return map;
});

/** 叶子项路由 → 字形（同理，`el-menu-item` 的默认插槽拿不到分组） */
const glyphByRoute = computed(() => {
  const map = new Map<string, string>();
  // 首页是一级项、不在任何分组里（见 HOME_MENU_ITEM），要单独登记
  map.set(HOME_MENU_ITEM.route, glyphFromHex(HOME_MENU_ITEM.icon));
  for (const group of nav.groups) {
    for (const item of group.items) {
      map.set(item.route, glyphFromHex(item.icon));
    }
  }
  return map;
});

/**
 * 菜单项点击（挂在原生 span 上）。
 *
 * 桌面专属项只提示、不导航：`disabled` 已经拦掉了 `el-menu` 的 `select`，
 * 这里负责把「为什么点不开」讲清楚；可用项直接放行，交给 `el-menu` 的 select。
 */
function onMenuHit(item: MenuItemDef, event: Event): void {
  if (!isDesktopOnly(item)) {
    return;
  }
  // 阻止选中态变化与窄屏抽屉关闭（用户并没有离开当前页）
  event.stopPropagation();
  ElMessage.warning(
    t("shell.nav.desktopOnlyTip", { title: routeTitle(item.route) }),
  );
}

/** 单击叶子项：跳路由并关掉窄屏抽屉 */
function onMenuSelect(path: string): void {
  if (path !== route.path) {
    void router.push(path);
  }
}

// 首次拿到菜单后，只展开「当前路由所在的分组」。
// 🔴 手风琴语义下不可能全展开 —— 这一点与旧原生 TreeView（IsExpanded=True 全展开）
//    的行为不同，是用户明确要求的变更。菜单没命中任何路由时退回第一组，
//    保证首屏总有一组是开的（否则侧栏看起来像"没有内容"）。
watch(
  () => nav.groups,
  (groups) => {
    if (groups.length === 0) {
      return;
    }
    const current = activeGroupKey.value || groups[0].groupKey;
    openedGroups.value = [current];
  },
  { immediate: true },
);

// 路由变化时把「当前分组」设为唯一展开项（覆盖热键、首页卡片等非菜单入口）。
// 🔴 用 replace 而不是 append：append 会越积越多，直接破坏手风琴的"至多一组"不变量。
//    只在 `openedGroups[0]` 与目标组不同时才改 —— 若用户手动词收起当前组后原地停留，
//    本 watcher 不会自动把它弹开（`activeGroupKey` 没变就不会触发）。
watch(
  () => activeGroupKey.value,
  (key) => {
    if (key && openedGroups.value[0] !== key) {
      openedGroups.value = [key];
    }
  },
);

// ---------------------------------------------------------------------------
// 主题切换
// ---------------------------------------------------------------------------
// 🔴 主题 / 字号开关已迁到窗口页眉（`components/TitleBar.vue`）——
//    它们是「全局外观」开关，位置应固定在最外层，不随页面级页头变化。
//    本组件只保留主题的**宿主同步**职责（挂载后补报一次，见 syncToHost）。

// ---------------------------------------------------------------------------
// 路由 → 宿主同步
// ---------------------------------------------------------------------------
// 菜单搬到前端后，跳转由本组件发起，但仍要回报宿主：
// 宿主侧 `LegacyPageRoutes` / 全局热键 / 窗口标题都用得上这条消息，
// 且「路由已同步」的回执（`route.synced`）对 e2e 断言是必要信号。
function reportRoute(path: string): void {
  postToHost(HostMessageNames.RouteChanged, { path });
  // 记住「上次停留的页面」：启动时恢复用（设置页「启动时恢复上次页面」开关）
  try {
    localStorage.setItem(LAST_ROUTE_KEY, path);
  } catch {
    /* localStorage 不可用（隐私模式等）时静默放弃 */
  }
}

/** 「上次停留页面」的 localStorage 键 */
const LAST_ROUTE_KEY = "yd-last-route";

/**
 * 🔴 必须在 setup 阶段快照：onMounted 里 reportRoute('/') 会先把键覆盖成本次启动页，
 * 等到恢复逻辑再读就只剩 '/' 了（实机踩过）。
 */
const previousLastRoute = (() => {
  try {
    return localStorage.getItem(LAST_ROUTE_KEY) ?? "";
  } catch {
    return "";
  }
})();

/**
 * 启动时恢复上次访问的页面。
 *
 * 只在「落在默认首页」时生效：宿主带初始路由启动（托盘菜单/热键直达某页）、
 * 或用户手动输 URL 时 route.path 不是默认值，尊重那个目标不抢跳。
 * 🔴 默认**关**（UX 方案 #3 评审结论 2026-10-30：重启后停在首页，
 *    tab 只恢复记录不自动激活）；设置页「启动时恢复上次页面」显式打开后
 *    才恢复旧行为 —— 开关读宿主 appsettings 的 App:RestoreLastRoute，
 *    宿主不可用（纯浏览器调试）时同样按关处理。
 */
async function restoreLastRoute(): Promise<void> {
  const HOME_PATH = router.resolve("/").path;
  if (route.path !== HOME_PATH) {
    return;
  }
  let allow = false;
  try {
    const result = await hostApi.native.getAppSettings();
    const app = (result.sections?.App ?? {}) as Record<string, unknown>;
    if (typeof app.restoreLastRoute === "boolean") {
      allow = app.restoreLastRoute;
    }
  } catch {
    /* 宿主不可用：按默认关处理（评审结论） */
  }
  if (!allow) {
    return;
  }
  let last = previousLastRoute;
  if (!last || last === HOME_PATH) {
    return;
  }
  // 路由表里已不存在的旧路径不恢复（避免功能下线后启动落 404）
  const resolved = router.resolve(last);
  if (resolved.matched.length === 0) {
    return;
  }
  await router.push(last);
}

// ---------------------------------------------------------------------------
// 导航卡片全局热键（宿主侧 RegisterHotKey 命中后回推，见 README §6.60）
// ---------------------------------------------------------------------------
// 放在这里的理由：热键是**应用级**的，用户在哪个页面上按都要跳 ——
// 挂在 HomeView 里只有「恰好停在概览页」时才生效。
// 宿主回推的负载已带**解析好的路由**（无落点的页根本不会注册热键），
// 前端不需要知道「旧类名 → 路由」这张表。
function onHomeHotkey(payload: HomeHotkeyPayload): void {
  if (!payload.route || route.path === payload.route) {
    return;
  }

  void router.push(payload.route);
}

let unsubscribeHomeHotkey: (() => void) | null = null;
let unsubscribeUpdateAvailable: (() => void) | null = null;

/**
 * 宿主自动检查更新命中（update.available，24h 节流）：弹通知，点按钮跳 Release 页。
 *
 * 🔴 挂在 App.vue 而不是设置页：更新提醒是**应用级**的，用户停在哪个页面都要能看到。
 */
function onUpdateAvailable(payload: UpdateAvailablePayload): void {
  const button = h(
    ElButton,
    {
      size: "small",
      type: "primary",
      onClick: () => {
        document.querySelector(".el-notification")?.remove();
        // 有附件直链（绿色 zip 包）就直接下包，否则跳 Release 页
        void hostApi.native.openExternal(payload.downloadUrl || payload.url);
      },
    },
    () => t("shell.update.action"),
  );
  // 🔴 样式走内联：ElNotification 挂在 body 上，App.vue 的 scoped 样式够不到
  const body = h("div", { style: "max-width: 320px;" }, [
    payload.notes
      ? h(
          "p",
          {
            style:
              "margin: 0 0 10px; font-size: 12px; line-height: 1.6; color: var(--ydl-text-secondary, var(--el-text-color-regular));",
          },
          payload.notes,
        )
      : null,
    button,
  ]);
  ElNotification({
    title: t("shell.update.title", { version: payload.version }),
    message: body,
    type: "info",
    duration: 0, // 用户不处理就不消失 —— 错过一次更新提醒的代价太高
  });
}

// 标签栏滚动增强（全应用生效）：竖向滚轮 → 标签栏横向滚动，
// 与左右箭头一起保证「标签多到放不下」时可以滑动查看而不会被截断。
useTabsWheelScroll();

// 背景星空的鼠标视差（纯视觉，见 utils/backgroundParallax.ts）；卸载函数见 onBeforeUnmount
let disposeBackgroundParallax: (() => void) | null = null;

onMounted(() => {
  disposeBackgroundParallax = mountBackgroundParallax();
  void app.connectHost();
  reportRoute(route.path);
  // 宿主可能在我们挂载前就绪（或 WebView2 重连过），补报一次当前主题，
  // 避免原生区域停在默认暗色而前端是浅色。
  theme.syncToHost();
  // 字号档位同理：内联脚本可能因 localStorage 异常没跑成，这里与 DOM 对齐一次。
  font.syncToDom();
  // 原生壳（WPF 标题栏 / 托盘 / 状态栏）的文案由前端提供，挂载时先推一次
  syncNativeShellText();
  void refreshPageState(route.path);
  unsubscribeHomeHotkey = onHostEvent<HomeHotkeyPayload>(
    HostMessageNames.HomeHotkey,
    onHomeHotkey,
  );
  unsubscribeUpdateAvailable = onHostEvent<UpdateAvailablePayload>(
    HostMessageNames.UpdateAvailable,
    onUpdateAvailable,
  );
  void restoreLastRoute();
});

onBeforeUnmount(() => {
  disposeBackgroundParallax?.();
  disposeBackgroundParallax = null;
  unsubscribeHomeHotkey?.();
  unsubscribeHomeHotkey = null;
  unsubscribeUpdateAvailable?.();
  unsubscribeUpdateAvailable = null;
});

/**
 * 取带**宿主占位符**的原生壳词条。
 *
 * 🔴 这些词条里的 `{time}` / `{seconds}` / `{status}` / `{kind}` / `{reason}`
 *    是给**宿主**替换的，前端不做插值。但直接把带占位符的串交给 vue-i18n 会
 *    报「缺少参数」，所以这里把占位符原样填回去（值仍是 `{name}`）。
 */
function nativeText(key: string, placeholders: readonly string[] = []): string {
  if (placeholders.length === 0) {
    return t(key);
  }

  const params: Record<string, string> = {};
  for (const name of placeholders) {
    params[name] = `{${name}}`;
  }

  return t(key, params);
}

/**
 * 把**原生壳文案**推给宿主（WPF 标题栏按钮 tooltip / 托盘菜单 / 状态栏 / 兜底错误面板）。
 *
 * 🔴 宿主不维护自己的 i18n 资源：文案的唯一来源是 `shell.native.*` 词条，
 *    切语言后重推一次，宿主只做快照替换。
 */
function syncNativeShellText(): void {
  if (!isDomainAvailable("shell")) {
    return;
  }

  void hostApi.shell
    .setNativeText({
      maximize: nativeText("shell.native.maximize"),
      restore: nativeText("shell.native.restore"),
      minimize: nativeText("shell.native.minimize"),
      close: nativeText("shell.native.close"),
      connected: nativeText("shell.native.connected", ["time"]),
      waitingHost: nativeText("shell.native.waitingHost"),
      loading: nativeText("shell.native.loading"),
      errorUiTitle: nativeText("shell.native.errorUiTitle"),
      errorUiHint: nativeText("shell.native.errorUiHint"),
      errorUiTimeout: nativeText("shell.native.errorUiTimeout", ["seconds"]),
      errorRetry: nativeText("shell.native.errorRetry"),
      errorRuntimeButton: nativeText("shell.native.errorRuntimeButton"),
      errorNavigationTitle: nativeText("shell.native.errorNavigationTitle"),
      errorNavigationDetail: nativeText("shell.native.errorNavigationDetail", [
        "status",
      ]),
      errorBrowserTitle: nativeText("shell.native.errorBrowserTitle"),
      errorBrowserDetail: nativeText("shell.native.errorBrowserDetail", [
        "kind",
        "reason",
      ]),
      errorUnhandled: nativeText("shell.native.errorUnhandled", ["detail"]),
      trayShow: nativeText("shell.native.trayShow"),
      trayHide: nativeText("shell.native.trayHide"),
      trayExit: nativeText("shell.native.trayExit"),
      trayBalloonTitle: nativeText("shell.native.trayBalloonTitle"),
      trayBalloonBody: nativeText("shell.native.trayBalloonBody"),
      appTitle: nativeText("shell.native.appTitle"),
      appBrand: nativeText("shell.native.appBrand"),
      captureSelectHint: nativeText("shell.native.captureSelectHint"),
      recorderCaptureHint: nativeText("shell.native.recorderCaptureHint"),
      gifCaptureHint: nativeText("shell.native.gifCaptureHint"),
      screenCutSelectHint: nativeText("shell.native.screenCutSelectHint"),
      screenCutCaptureHint: nativeText("shell.native.screenCutCaptureHint"),
      screenCutToolRect: nativeText("shell.native.screenCutToolRect"),
      screenCutToolEllipse: nativeText("shell.native.screenCutToolEllipse"),
      screenCutToolArrow: nativeText("shell.native.screenCutToolArrow"),
      screenCutToolPen: nativeText("shell.native.screenCutToolPen"),
      screenCutToolMosaic: nativeText("shell.native.screenCutToolMosaic"),
      screenCutToolText: nativeText("shell.native.screenCutToolText"),
      screenCutToolUndo: nativeText("shell.native.screenCutToolUndo"),
      screenCutToolSave: nativeText("shell.native.screenCutToolSave"),
      screenCutToolPin: nativeText("shell.native.screenCutToolPin"),
      screenCutToolExit: nativeText("shell.native.screenCutToolExit"),
      screenCutToolDone: nativeText("shell.native.screenCutToolDone"),
      recordStart: nativeText("shell.native.recordStart"),
      recordPause: nativeText("shell.native.recordPause"),
      recordResume: nativeText("shell.native.recordResume"),
      recordFinish: nativeText("shell.native.recordFinish"),
      recordCancel: nativeText("shell.native.recordCancel"),
      gifStart: nativeText("shell.native.gifStart"),
      gifPause: nativeText("shell.native.gifPause"),
      gifResume: nativeText("shell.native.gifResume"),
      gifCancel: nativeText("shell.native.gifCancel"),
      gifCancelTip: nativeText("shell.native.gifCancelTip"),
      gifFinish: nativeText("shell.native.gifFinish"),
      gifFinishTip: nativeText("shell.native.gifFinishTip"),
      gifSelectRegion: nativeText("shell.native.gifSelectRegion"),
      gifInfo: nativeText("shell.native.gifInfo", [
        "width",
        "height",
        "frames",
      ]),
      pinTopmost: nativeText("shell.native.pinTopmost"),
      pinUntopmost: nativeText("shell.native.pinUntopmost"),
      musicNotPlaying: nativeText("shell.native.musicNotPlaying"),
      musicModeListLoop: nativeText("shell.native.musicModeListLoop"),
      musicModeSingleLoop: nativeText("shell.native.musicModeSingleLoop"),
      musicModeRandom: nativeText("shell.native.musicModeRandom"),
      musicModeSequential: nativeText("shell.native.musicModeSequential"),
      lyricEmpty: nativeText("shell.native.lyricEmpty"),
      musicLyricToggle: nativeText("shell.native.musicLyricToggle"),
    })
    .catch(() => {
      // 宿主未实现该方法（旧版）或桥接不可用：静默降级为宿主内置文案
    });
}

// 语言切换后立即重推 —— 标题栏 tooltip / 托盘菜单 / 状态栏随之换语言
watch(locale, () => {
  syncNativeShellText();
});

watch(
  () => route.path,
  (path) => {
    reportRoute(path);
    void refreshPageState(path);
  },
);

// ---------------------------------------------------------------------------
// 页头收藏（「加入收藏」星标，README §6.64）
// ---------------------------------------------------------------------------
// 页头「加入收藏」星标按钮；「常用」子菜单（概览/桥接自检/设置等）不显示。
//
// **收藏键**：已迁移页 = 旧页面类名（宿主 `LegacyPageRoutes` 反查）；
// 未迁移页 = 路由路径本身（卡片标题用前端按 `route.meta.titleKey`
// 解析出来的当前语言标题）。
// 因此**所有真实页面都可收藏** —— 只排除常用子菜单、概览与 404。
//
// **三态**：`favorited` 决定星标是否点亮；`dbAvailable:false` 时按钮禁用。

/** 当前页收藏状态；`null` 表示还没查到 / 不可收藏 */
const pageState = ref<HomePageStateResult | null>(null);

/** 收藏请求在飞（防连点造成重复插入） */
const favoriteBusy = ref(false);

/**
 * 「常用」子菜单的路由集合 —— 这些页不提供页头收藏。
 *
 * 🔴 用户 2026-11-01 删除「常用」分组后，这里改为**显式清单**：
 *    常驻页（首页 / 设置 / 两个仅调试直达的页）本来就不该出现在收藏里，
 *    原先靠「在 common 组里」隐式排除，分组没了必须写死，否则设置页会冒出星标。
 */
const commonGroupRoutes = computed(() => {
  return new Set<string>(["/", "/settings", "/bridge", "/utility/css-vars"]);
});

/** 是否渲染页头星标：有标题的真实页面，且不在「常用」子菜单 */
const showFavorite = computed(
  () =>
    Boolean(route.meta.titleKey) &&
    route.name !== "home" &&
    route.name !== "not-found" &&
    !commonGroupRoutes.value.has(route.path),
);

/** 星标是否点亮 */
const isFavorited = computed(() => pageState.value?.favorited === true);

/** 悬停提示：按状态补全语义（去掉即不再能点开） */
const favoriteLabel = computed(() => {
  if (pageState.value?.dbAvailable === false) {
    return t("shell.favorite.dbUnavailable");
  }
  return isFavorited.value
    ? t("shell.favorite.remove")
    : t("shell.favorite.add");
});

let favoriteToken = 0;

/**
 * 拉取当前页的收藏状态。
 *
 * 每次路由变化都重拉（收藏键随页变）；用递增 token 丢弃迟到的应答 ——
 * 快速切页时旧请求可能后返回，直接写 state 会让星标显示成上一页的状态。
 * 宿主不可用 / 桥接报错时静默降级为「不显示按钮」。
 */
async function refreshPageState(path: string): Promise<void> {
  if (!isDomainAvailable("native")) {
    pageState.value = null;
    return;
  }

  const token = ++favoriteToken;
  try {
    const state = await hostApi.home.pageState(path, routeTitle(path, ""));
    if (token === favoriteToken) {
      pageState.value = state;
    }
  } catch {
    // 桥接失败不外抛：页头星标是增强功能，缺失不应打断导航
    if (token === favoriteToken) {
      pageState.value = null;
    }
  }
}

/** 点击星标：切换收藏并就地更新状态 */
async function onToggleFavorite(): Promise<void> {
  if (favoriteBusy.value || !showFavorite.value) {
    return;
  }

  favoriteBusy.value = true;
  try {
    const result = await hostApi.home.toggleFavorite(
      route.path,
      routeTitle(route.path, ""),
    );
    if (route.path !== result.route) {
      // 途中切了页：丢弃这次结果，交给新页自己的刷新
      return;
    }
    pageState.value = {
      ...(pageState.value ?? {
        known: true,
        route: result.route,
        titleKey: result.titleKey,
        isSystem: false,
        favorited: false,
        dbAvailable: true,
      }),
      favorited: result.favorited,
      cardId: result.card?.id ?? null,
    };
    // 提示里的标题按当前语言渲染：宿主只回 key，文案归前端
    const favoriteTitle =
      result.titleKey && te(result.titleKey)
        ? t(result.titleKey)
        : routeTitle(route.path);
    ElMessage.success(
      result.favorited
        ? t("shell.favorite.added", { title: favoriteTitle })
        : t("shell.favorite.removed", { title: favoriteTitle }),
    );
  } catch (error: unknown) {
    const message =
      error instanceof HostCallError ? error.message : String(error);
    ElMessage.warning(message);
    // 失败后重拉一次：宿主侧可能已部分生效（如删行成功但热键重建失败）
    void refreshPageState(route.path);
  } finally {
    favoriteBusy.value = false;
  }
}
</script>

<template>
  <el-config-provider :locale="epLocale">
    <!--
      全站背景：视差星空（纯装饰，样式见 styles/_bgfx.scss）。
      🔴 层级：.app-bgfx 在 #app 的层叠上下文里取 z-index:-1 —— 排在内容之下、body 背景之上；
         玻璃卡是半透明的，所以动效只会「隐约透出」，不会糊住正文。
      🔴 结构：__depth 只吃鼠标位移（JS 写 --ydl-par-x/y，每层 --ydl-par-k 决定放大倍数），
         __sky 只吃 CSS 下落动画 —— transform 必须拆到父子两层，写在一个元素上会互相覆盖。
         层级从远到近：far(0.4) → mid(0.85) → near(1.35) → hero(2)。
      🔴 纯装饰：aria-hidden + pointer-events:none，不吃点击、不进朗读。
    -->
    <div class="app-bgfx" aria-hidden="true">
      <div class="app-bgfx__depth app-bgfx__depth--far">
        <span class="app-bgfx__sky app-bgfx__sky--far"></span>
        <span class="app-bgfx__ring app-bgfx__ring--outer"></span>
      </div>
      <div class="app-bgfx__depth app-bgfx__depth--mid">
        <span class="app-bgfx__sky app-bgfx__sky--mid"></span>
        <span class="app-bgfx__meteor app-bgfx__meteor--a"></span>
        <span class="app-bgfx__meteor app-bgfx__meteor--b"></span>
        <span class="app-bgfx__meteor app-bgfx__meteor--c"></span>
      </div>
      <div class="app-bgfx__depth app-bgfx__depth--near">
        <span class="app-bgfx__sky app-bgfx__sky--near"></span>
      </div>
      <div class="app-bgfx__depth app-bgfx__depth--hero">
        <span class="app-bgfx__sky app-bgfx__sky--hero"></span>
        <span class="app-bgfx__ring app-bgfx__ring--inner"></span>
      </div>
    </div>

    <el-container class="shell" direction="vertical">
      <!--
      前端自绘标题栏（宿主 WindowChrome.CaptionHeight=0，客户区全部归 WebView2）。
      🔴 标题与页签同源（routeTitle）；页面说明作为 hover tooltip 挂在标题上。
      -->
      <TitleBar
        :title="routeTitle(route.path)"
        :description="pageDescription"
        :favorite-visible="showFavorite"
        :favorited="isFavorited"
        :favorite-label="favoriteLabel"
        :favorite-disabled="favoriteBusy || pageState?.dbAvailable === false"
        @toggle-favorite="onToggleFavorite"
      />

      <!-- 工作区：侧栏 + 内容（标题栏之下） -->
      <el-container class="shell__workspace">
        <!--
      侧边菜单（原为宿主 WPF TreeView，现由前端接管）。
      🔴 宽度消费 --ydl-aside-width（220px）—— 该 token 曾长期"无消费方"，
         正是为这次接管预留的。
    -->
        <el-aside
          class="shell__aside"
          :class="{ 'is-collapsed': asideCollapsed }"
          :width="
            asideCollapsed
              ? 'var(--ydl-aside-collapsed-width)'
              : 'var(--ydl-aside-width)'
          "
        >
          <!--
        侧栏顶部：搜索框（取代原「YD / Yuandl 工具箱」品牌区）。
        🔴 品牌字样已移除 —— 窗口标题栏与「关于」页已是更强的品牌落点，
           侧栏顶部是**最高价值的操作位**，用于菜单检索比重复品牌名更有用。
        🔴 折叠态整个搜索区隐藏 —— 64px 放不下输入框，硬塞会变成一条不可用的缝。
      -->
          <div v-show="!asideCollapsed" class="shell__search">
            <el-input
              ref="searchInputRef"
              v-model="searchKeyword"
              class="shell__search-input"
              clearable
              :placeholder="t('shell.searchPlaceholder')"
              :aria-label="t('shell.searchAriaLabel')"
              @keydown.enter.prevent="openFirstHit"
            >
              <template #prefix>
                <span class="yd-glyph shell__search-glyph">&#xE721;</span>
              </template>
            </el-input>
          </div>

          <el-scrollbar class="shell__nav-scroll">
            <!-- 菜单结构来自前端常量，不会加载失败；只剩「空」与「搜索无结果」两种提示 -->
            <div v-if="nav.groups.length === 0" class="shell__nav-hint">
              {{ t("shell.nav.empty") }}
            </div>

            <!-- 搜索无结果（区别于「菜单本身为空」） -->
            <div v-else-if="searchMissed" class="shell__nav-hint">
              <p class="shell__nav-hint-line">
                {{ t("shell.searchEmpty", { keyword: searchKeyword.trim() }) }}
              </p>
              <el-button text size="small" @click="clearSearch">{{
                t("shell.nav.clearSearch")
              }}</el-button>
            </div>

            <!--
          🔴 `unique-opened`（手风琴）：同时至多一个分组展开，点开 A 时 B 自动收起。
             EP 的 `openMenu` 会把不在同一路径上的分组直接过滤掉，无需自己实现互斥。
             搜索态临时关掉互斥（结果横跨多组，互斥会让命中项莫名消失）。

          🔴 `:key` 用 `menuKey` 而不是单纯的折叠态：`default-openeds` 在 EP 里
             没有 watch，只有重建组件才会被重新读取（详见 `menuKey` 的注释）。
        -->
            <el-menu
              v-else
              :key="menuKey"
              :default-active="route.path"
              :default-openeds="effectiveOpenedGroups"
              :unique-opened="uniqueOpened"
              :collapse="asideCollapsed"
              class="shell__menu"
              :class="{ 'is-flat': menuFlat }"
              @select="onMenuSelect"
              @open="onGroupOpen"
              @close="onGroupClose"
            >
              <!--
                🔴 首页：**置顶的一级菜单项**（用户 2026-11-01）。
                   原先是「常用」分组里的第一个子项，而应用启动即落在首页 ——
                   分组只是多出一层折叠动作，故提为一级项、并删掉「常用」分组。
                   分组模式 / 平铺模式都复用它，所以写在 `v-if="menuFlat"` 之外。
              -->
              <el-menu-item
                v-if="homeNavVisible"
                :index="HOME_MENU_ITEM.route"
                class="shell__menu-home"
                :class="{
                  'is-first-hit': isSearching && firstHitRoute === HOME_MENU_ITEM.route,
                }"
                @click.capture="onMenuHit(HOME_MENU_ITEM, $event)"
              >
                <span class="yd-glyph shell__menu-glyph">{{
                  glyphByRoute.get(HOME_MENU_ITEM.route)
                }}</span>
                <el-tooltip
                  v-if="menuDescription(HOME_MENU_ITEM.route)"
                  :content="menuDescription(HOME_MENU_ITEM.route)"
                  placement="right"
                  :show-after="500"
                >
                  <span class="shell__menu-item">{{
                    routeTitle(HOME_MENU_ITEM.route)
                  }}</span>
                </el-tooltip>
                <span v-else class="shell__menu-item">{{
                  routeTitle(HOME_MENU_ITEM.route)
                }}</span>
              </el-menu-item>

              <!-- 平铺模式：不分分类，所有工具直接列成一级菜单 -->
              <template v-if="menuFlat">
                <el-menu-item
                  v-for="item in flatItems"
                  :key="item.route"
                  :index="item.route"
                  :disabled="isDesktopOnly(item)"
                  :class="{
                    'is-first-hit': isSearching && item.route === firstHitRoute,
                    'is-desktop-only': isDesktopOnly(item),
                  }"
                  @click.capture="onMenuHit(item, $event)"
                >
                  <span class="yd-glyph shell__menu-glyph">{{
                    glyphByRoute.get(item.route)
                  }}</span>
                  <!--
                🔴 描述 Tooltip（2026-10-30 全站约定）：页面里不渲染标题/描述，
                   移入菜单项时才显示。未登记描述的页面不包 tooltip。
              -->
                  <el-tooltip
                    v-if="menuDescription(item.route)"
                    :content="menuDescription(item.route)"
                    placement="right"
                    :show-after="500"
                  >
                    <span class="shell__menu-item">{{
                      routeTitle(item.route)
                    }}</span>
                  </el-tooltip>
                  <span v-else class="shell__menu-item">{{
                    routeTitle(item.route)
                  }}</span>
                </el-menu-item>
              </template>

              <!-- 分组模式（默认）：手风琴分组 + 组内按需排序 -->
              <template v-else>
                <el-sub-menu
                  v-for="group in displayGroups"
                  :key="group.groupKey"
                  :index="group.groupKey"
                >
                  <template #title>
                    <span class="yd-glyph shell__menu-glyph">{{
                      glyphByGroup.get(group.groupKey)
                    }}</span>
                    <!-- 分组标题按当前语言解析，切换语言即时生效 -->
                    <span class="shell__menu-group">{{
                      groupTitle(group.groupKey)
                    }}</span>
                  </template>

                  <el-menu-item
                    v-for="item in group.items"
                    :key="item.route"
                    :index="item.route"
                    :disabled="isDesktopOnly(item)"
                    :class="{
                      'is-first-hit':
                        isSearching && item.route === firstHitRoute,
                      'is-desktop-only': isDesktopOnly(item),
                    }"
                    @click.capture="onMenuHit(item, $event)"
                  >
                    <span class="yd-glyph shell__menu-glyph">{{
                      glyphByRoute.get(item.route)
                    }}</span>
                    <!-- 菜单项标题取路由 meta.titleKey 的词条，与标签页同源 -->
                    <!-- 描述 Tooltip 与平铺模式同款（页面里不渲染标题/描述） -->
                    <el-tooltip
                      v-if="menuDescription(item.route)"
                      :content="menuDescription(item.route)"
                      placement="right"
                      :show-after="500"
                    >
                      <span class="shell__menu-item">{{
                        routeTitle(item.route)
                      }}</span>
                    </el-tooltip>
                    <span v-else class="shell__menu-item">{{
                      routeTitle(item.route)
                    }}</span>
                  </el-menu-item>
                </el-sub-menu>
              </template>
            </el-menu>
          </el-scrollbar>
          <!-- 桥接状态（原宿主底部状态点的前端等价物） -->
          <div class="shell__status">
            <span
              class="shell__status-dot"
              :class="{ 'is-on': app.hostConnected }"
            />
            <span class="shell__status-text">
              {{ hostStatusText }}
            </span>
            <!--
          菜单显示开关：平铺（不分分类） / 按名称 A-Z 排序。
          🔴 放在底部状态栏（用户 2026-10-30：原位置在搜索框下方太显眼），
             右对齐收在「已连接宿主」旁 —— 低频设置不与导航争注意力。
        -->
            <span class="shell__nav-tools">
              <el-tooltip :content="flatToggleLabel" placement="top">
                <button
                  type="button"
                  class="shell__tool-btn"
                  :class="{ 'is-on': menuFlat }"
                  :title="flatToggleLabel"
                  :aria-pressed="menuFlat"
                  @click="toggleMenuFlat"
                >
                  <span class="yd-glyph">&#xE8FD;</span>
                </button>
              </el-tooltip>
              <el-tooltip :content="sortToggleLabel" placement="top">
                <button
                  type="button"
                  class="shell__tool-btn"
                  :class="{ 'is-on': menuSorted }"
                  :title="sortToggleLabel"
                  :aria-pressed="menuSorted"
                  @click="toggleMenuSort"
                >
                  <span class="yd-glyph">&#xE8CB;</span>
                </button>
              </el-tooltip>
            </span>
          </div>
        </el-aside>
        <!--
      侧栏折叠/展开悬浮按钮。
      🔴 放在 el-aside **之外**（与内容区同级）—— 这样它不会被侧栏的 overflow:hidden
         裁掉、也不会随侧栏宽度变化而位移。用绝对定位钉在交界线上。
      🔴 触控目标 24×24 视觉 / 32×32 命中区（移动端逻辑同 44px，见媒体查询）。
    -->
        <button
          type="button"
          class="shell__aside-toggle"
          :style="{ left: `calc(var(--ydl-aside-width-current) - 12px)` }"
          :title="asideToggleLabel"
          :aria-label="asideToggleLabel"
          :aria-expanded="!asideCollapsed"
          @click="toggleAside"
        >
          <span class="yd-glyph shell__aside-toggle-glyph">
            {{ asideCollapsed ? "\uE76C" : "\uE76B" }}
          </span>
        </button>

        <el-container class="shell__body" direction="vertical">
          <el-header class="shell__header">
            <!-- 已打开页面的标签页（类浏览器多标签：点击切换、可关闭） -->
            <el-tabs
              ref="pageTabsRef"
              class="shell__page-tabs"
              @contextmenu="onTabsContextmenu"
              :model-value="route.path"
              @tab-click="
                (p: { props: { name: string | number } }) =>
                  onTabClick(p.props.name)
              "
              @tab-remove="closeTab"
            >
              <el-tab-pane
                v-for="tab in openedTabs"
                :key="tab.path"
                :name="tab.path"
                :label="tab.title"
                :closable="tab.path !== '/' && !tab.pinned"
              >
                <!--
              钉住图标（2026-10-30 用户需求）：非首页 tab 都显示图钉，
              未钉时悬停才显形（不打扰常态），钉住后常显主色。
              🔴 @click.stop 阻止冒泡 —— 否则点图钉会同时把 tab 切为激活。
              🔴 首页 tab 走同一个 #label（Home 图标 + 文字）；不能给空
                 label 或漏 label —— 否则文字图标都消失（用户 2026-10-30 反馈）。
            -->
                <template #label>
                  <span class="shell__tab-label">
                    <span
                      v-if="tab.path === '/'"
                      class="yd-glyph shell__tab-home"
                      >&#xE80F;</span
                    >
                    <span
                      v-else
                      class="yd-glyph shell__tab-pin"
                      :class="{ 'is-pinned': tab.pinned }"
                      :title="
                        tab.pinned
                          ? t('shell.tabs.unpin')
                          : t('shell.tabs.pin')
                      "
                      @click.stop="togglePinTab(tab.path)"
                      >&#xE718;</span
                    >
                    <span class="shell__tab-text">{{ tab.title }}</span>
                  </span>
                </template>
              </el-tab-pane>
            </el-tabs>

            <!-- 标签页右键菜单（自绘浮层；点击别处 / Esc 关闭） -->
            <teleport to="body">
              <div
                v-if="tabMenu.visible"
                class="tab-ctx-menu"
                :style="{ left: tabMenu.x + 'px', top: tabMenu.y + 'px' }"
                @contextmenu.prevent
              >
                <button class="tab-ctx-menu__item" @click="ctxRefresh">
                  <el-icon><RefreshRight /></el-icon>{{ t("shell.tabs.ctxRefresh") }}
                </button>
                <button
                  class="tab-ctx-menu__item"
                  :disabled="tabMenu.path === '/'"
                  @click="ctxPin"
                >
                  <span
                    class="yd-glyph tab-ctx-menu__glyph"
                    :class="{ 'is-pinned': tabMenuFlags.pinned }"
                    >&#xE718;</span
                  >{{
                    tabMenuFlags.pinned
                      ? t("shell.tabs.unpin")
                      : t("shell.tabs.pin")
                  }}
                </button>
                <button
                  class="tab-ctx-menu__item"
                  :disabled="!tabMenuFlags.closable"
                  @click="ctxClose"
                >
                  <el-icon><Close /></el-icon>{{ t("shell.tabs.ctxClose") }}
                </button>
                <button
                  class="tab-ctx-menu__item"
                  :disabled="!tabMenuFlags.closable"
                  @click="ctxCloseOthers"
                >
                  <el-icon><CircleClose /></el-icon>{{ t("shell.tabs.ctxCloseOthers") }}
                </button>
                <button
                  class="tab-ctx-menu__item"
                  :disabled="!tabMenuFlags.hasLeft"
                  @click="ctxCloseLeft"
                >
                  <el-icon><Back /></el-icon>{{ t("shell.tabs.ctxCloseLeft") }}
                </button>
                <button
                  class="tab-ctx-menu__item"
                  :disabled="!tabMenuFlags.hasRight"
                  @click="ctxCloseRight"
                >
                  <el-icon><Right /></el-icon>{{ t("shell.tabs.ctxCloseRight") }}
                </button>
                <div class="tab-ctx-menu__sep" />
                <button class="tab-ctx-menu__item" @click="ctxCloseAll">
                  <el-icon><Delete /></el-icon>{{ t("shell.tabs.ctxCloseAll") }}
                </button>
              </div>
            </teleport>

            <!--
          页头操作区：重试连接。
          🔴 收藏按钮已上移到窗口页眉（TitleBar.vue）操作区第一位
             （用户 2026-10-30），与主题/字号/语言开关同区。
        -->
            <div class="shell__header-actions">
              <!--
                「重试连接」只在 WebView2 壳里才有意义：纯浏览器永远连不上，
                渲染出来只会让用户以为坏了（状态文案同理，见 hostStatusText）。
              -->
              <el-button
                v-if="!app.hostConnected && inWebView2"
                size="small"
                type="primary"
                plain
                @click="app.connectHost()"
              >
                {{ t("shell.retryConnect") }}
              </el-button>
            </div>
          </el-header>

          <!--
        内容区。
        🔴 错误兜底层**不能放进 <transition> 里**（曾经的写法）：
           `<transition mode="out-in">` 的插槽里出现两个 v-if/v-else 分支时，
           Vue 会在离场动画结束回调里再切换分支。而 Markdown 编辑器的离场
           要销毁 Vditor（异步解析 + 全局 SVG 注入 + MutationObserver），
           离场动画的 after-leave 一旦被打断，out-in 队列就永久卡住 ——
           插槽不再求值，之后所有路由都渲染成注释占位节点 → 全站白屏。
           （⚠️ HTML 注释里绝不能再出现字面量的「注释结束符」示例代码：
            它会被浏览器当成外层注释的终点，后半段注释直接变成渲染到
            每个页面上的正文 —— 用户看到的就是「）→ 全站白屏」飘在
            所有页面。此处曾踩坑，示例代码一律改用文字描述。）
        现在：兜底层与路由视图是**同级兄弟**，过渡只包路由视图本身。
      -->
          <el-main class="shell__main">
            <!--
            🔴 页面标题与说明已上移到窗口标题栏（TitleBar）：
               标题居中显示、说明在 hover 标题时以 tooltip 给出。
               内容区不再有独立标题条，省下一整行高度给正文。
          -->
            <div ref="pageScrollRef" class="shell__page">
              <!--
            🔴 2026-10-30（UX 方案 #2）：路由视图**恒在**（只随错误态隐藏）。
               此前的 v-if 互斥写法会在懒加载期间把 router-view 整棵子树
               （连同 keep-alive 缓存）卸载，keep-alive 从未真正生效 ——
               「A→B→回A」时 A 页状态全丢（CDP 实测：输入值清空、DOM 重建）。
               现在加载期间旧页保持挂载，由 el-main 里的半透明覆盖层盖住。
            -->
              <!--
            🔴 v-show 不能直接挂在 <router-view> 上：RouterView 的渲染根是
               KeepAlive 组件 vnode（非元素），运行时指令无处落地，控制台每次
               渲染都报「Runtime directive used on component with non-element
               root node」。包一层 display:contents 的普通 div 承载指令 ——
               可见时不生成盒子（布局与原先完全一致），隐藏时内联 display:none
               照常生效。
            -->
              <div v-show="!routeError && !refreshing" class="shell__page-view">
                <router-view v-slot="{ Component }">
                <!--
            :key="route.path" 显式指定身份 —— 不依赖 vnode type 推断。
            🔴 为什么不加 mode="out-in"：并存的旧页会在新页挂载后再卸载，
               避免「等旧页动画」造成的空窗与卡死；Vditor 的销毁链很长，
               它的离场回调绝不能被下游等待。
            🔴 keep-alive include=已打开 tab 的路由名：tab 内切页不重新挂载，
               关闭 tab 缓存自动释放（见 tabCacheNames 注释）。
            🔴 2026-10-27 曾改为「只做入场、不做离场」的 80ms 淡入；
               2026-10-30 用户反馈切 tab 仍「闪一下」——入场 opacity 0.85→1
               在新旧页同帧交换时依然露宿主底色，桌面软件的正确做法是
               **硬切**（VS Code / Chrome 的 tab 均无过渡），故彻底去掉
               <transition>，keep-alive 直接包路由组件。离场链本就不存在，
               不触碰 Vditor 的离场销毁问题。
            -->
                <keep-alive :include="tabCacheNames">
                  <component :is="Component" :key="route.path" />
                </keep-alive>
                </router-view>
              </div>
              <!-- 路由级错误兜底：与路由视图同级，出错时盖住旧页 -->
              <div v-if="routeError" class="shell__route-error">
                <el-result
                  icon="error"
                  :title="t('shell.routeError.title')"
                  :sub-title="routeError"
                >
                  <template #extra>
                    <el-button type="primary" @click="recoverRoute">{{
                      t("shell.routeError.reload")
                    }}</el-button>
                    <el-button @click="goHome">{{
                      t("shell.routeError.home")
                    }}</el-button>
                  </template>
                </el-result>
              </div>
            </div>
            <!--
          半透明加载覆盖层（UX 方案 #2）。
          🔴 与滚动容器同级兄弟（el-main 定位），不放 .shell__page 内部 ——
             放进滚动容器会跟随内容滚动，页面滚下去覆盖层就露馅。
          🔴 半透明底 + 磨砂：加载期间旧页保持可见（轮廓可辨），PageSkeleton
             居中提供进度感；chunk 加载完成（routeLoading=false）即消失。
        -->
            <div v-if="routeLoading" class="shell__page-loading">
              <!-- 🔴 骨架形态跟目标路由走（router/skeletons.ts）：骨架 → 内容布局不变 -->
              <PageSkeleton :variant="skeletonVariant(String(route.name))" :rows="4" />
            </div>
          </el-main>
        </el-container>
      </el-container>

      <!--
      缺依赖引导弹窗（B3 #12）：全局单例，任何页面 ensureDependencies 都复用它。
      状态在 composables/useDependencyGuard.ts（模块级单例），这里只挂组件。
    -->
      <DependencyGuard />
      <!-- 全局菜单搜索（Ctrl+F 唤起的命令面板，见组件注释） -->
      <MenuSearchOverlay />
    </el-container>
  </el-config-provider>
</template>

<style scoped lang="scss">
.shell {
  position: relative;
  height: 100vh;
  overflow: hidden;
  // 外壳本身透明：Mica 底纹来自 body（--ydl-mica-background），
  // 玻璃卡之间露出的就是那层柔光底纹。
  background: transparent;

  // 当前侧栏实际宽度 —— 供折叠按钮的绝对定位消费。
  // 🔴 为什么不在按钮上直接写三元表达式：CSS 里拿不到 Vue 的布尔状态，
  //    用一个「状态 → 宽度」的中间变量，按钮样式与侧栏宽度就只有一个真相源。
  --ydl-aside-width-current: var(--ydl-aside-width);
}

// 工作区：标题栏之下的「侧栏 + 内容」，吃掉剩余高度
// 🔴 参考图里侧栏与内容区是**两张各自独立的玻璃卡**，两者之间留一条缝，
//    缝里透出 Mica 底纹 —— 不做「外层一张大卡把两者包住」的写法。
.shell__workspace {
  position: relative;
  display: flex;
  flex: 1;
  gap: var(--ydl-space-2);
  min-height: 0;
  padding-top: var(--ydl-space-2);
  margin: 0 var(--ydl-space-3) var(--ydl-space-3);
  background: transparent;
}

// 折叠时把中间变量换成折叠宽度 —— 按钮与侧栏同步收缩，无需 JS 参与。
// 🔴 变量挂在 .shell 上、按钮用绝对定位消费：变量是继承的，两侧单点定义即可；
//    按钮的定位基准是 .shell__workspace（它的 position: relative 见上）。
.shell:has(.shell__aside.is-collapsed) {
  --ydl-aside-width-current: var(--ydl-aside-collapsed-width);
}

// ---------------------------------------------------------------------------
// 侧边菜单
// ---------------------------------------------------------------------------
.shell__aside {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
  background: var(--ydl-aside-bg);
  border: 1px solid var(--ydl-glass-panel-border);
  border-radius: 15px;
  box-shadow: var(--ydl-glass-panel-shadow);
  // 侧栏自身也做一层磨砂，与外层玻璃叠出「玻璃叠玻璃」的层次
  backdrop-filter: blur(26px) saturate(1.5);
  -webkit-backdrop-filter: blur(26px) saturate(1.5);
  // 折叠动画：只过渡宽度（避免 transition:all 引起子元素重排抖动）
  transition: width var(--ydl-dur-base) var(--ydl-ease-standard);

  // 折叠态：交给 el-menu 的 :collapse（子项变悬浮弹出面板）。
  // 🔴 EP 的折叠 CSS 会把 `.el-sub-menu__title > span` **全部**隐藏
  //    （visibility:hidden;width:0）—— 它默认图标用 <i class="el-icon">，
  //    而我们的字形是 <span class="yd-glyph">，会被误伤 → 折叠条全空白。
  //    这里精准豁免字形 span、隐藏文本 span、并让标题图标居中。
  &.is-collapsed {
    .shell__status-text {
      display: none;
    }

    :deep(.el-menu--collapse > .el-sub-menu > .el-sub-menu__title) {
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 0;

      > span.shell__menu-glyph {
        visibility: visible;
        width: 16px;
        height: 16px;
        overflow: visible;
      }

      > span.shell__menu-group {
        display: none;
      }
    }
  }
}

// 侧栏顶部搜索区。
// 🔴 高度与 header 对齐（--ydl-header-height），让侧栏顶边与内容区标题栏底边
//    落在同一条水平线上 —— 这是「原生壳 + WebView」拼接后最容易露馅的地方。
.shell__search {
  display: flex;
  align-items: center;
  height: var(--ydl-header-height);
  padding: 0 var(--ydl-space-3);
  border-bottom: 1px solid var(--ydl-glass-divider);
}

.shell__search-input {
  width: 100%;

  /* 加大一档：默认尺寸 + 16px 字号，提升侧栏首位操作位的可点性 */
  :deep(.el-input__wrapper) {
    padding: 4px 10px;
  }

  :deep(.el-input__inner) {
    height: 30px;
    font-size: var(--ydl-font-base);
  }
}

/* 搜索首命中高亮：提示「Enter 直接打开的是它」 */
:deep(.el-menu-item.is-first-hit) {
  background: var(--el-color-primary-light-9);
  box-shadow: inset 3px 0 0 var(--el-color-primary);
}

.shell__search-glyph {
  font-size: var(--ydl-font-sm);
  color: var(--ydl-text-placeholder);
}

// 菜单显示开关行（平铺 / A-Z 排序）：两个小图标钮，紧贴搜索框下方
.shell__nav-tools {
  display: flex;
  gap: var(--ydl-space-1);
  /* 🔴 底部状态栏版式（2026-10-30 从搜索框下移到这里）：右对齐，
     与状态文字之间留白；去掉原来的顶部 padding（那是旧位置的）。 */
  margin-left: auto;
  align-items: center;
}

.shell__tool-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  padding: 0;
  color: var(--el-text-color-secondary);
  cursor: pointer;
  background: transparent;
  border: 1px solid transparent;
  border-radius: var(--ydl-radius-sm);
  transition:
    color var(--ydl-dur-instant) var(--ydl-ease-standard),
    background-color var(--ydl-dur-instant) var(--ydl-ease-standard);

  .yd-glyph {
    font-size: var(--ydl-font-base);
  }

  &:hover {
    color: var(--el-text-color-primary);
    background: var(--el-fill-color);
  }

  // 开启态：主色淡底 + 主色字，与「选中」语义一致
  &.is-on {
    color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }
}

.shell__nav-hint-line {
  margin: 0 0 var(--ydl-space-1);
}

.shell__nav-scroll {
  flex: 1;
  min-height: 0;
  padding: var(--ydl-space-2) 0;

  // 侧栏隐藏滚动条但保留滚动能力。
  // 🔴 隐藏的是 el-scrollbar 自绘的滑块轨道（.el-scrollbar__bar），
  //    不是浏览器原生滚动条 —— 滚轮滚动与触控板滑动都由 el-scrollbar 的
  //    wrap 元素负责，去掉滑块不影响滚动，只是不再有可视指示。
  //    不用 overflow: hidden 之类的做法：那会连滚动一起禁掉。
  :deep(.el-scrollbar__bar) {
    display: none;
  }
}

.shell__nav-hint {
  padding: var(--ydl-space-4);
  font-size: var(--ydl-font-xs);
  color: var(--ydl-text-secondary);
}

.shell__nav-alert {
  margin: var(--ydl-space-2) var(--ydl-space-3);
  width: auto;
}

// 菜单本身不画底（容器已有底色），避免两层次级背景叠出脏感
.shell__menu {
  background: transparent;
  border-right: none;
}

// ---------------------------------------------------------------------------
// 菜单两层配色：分组标题行（深）→ 子项（浅）
// ---------------------------------------------------------------------------
// 🔴 目的：57 个子项平铺在 9 个分组下时，若两层同色，视觉上是一条无结构的
//    长列表（用户反馈原话：「主菜单和子菜单背景颜色可以有点差异」）。
//    给分组行一档底色后，分组成为"容器"，子项成为"内容"，层级一眼可辨。
//
// 🔴 分组行必须用**实色**（--ydl-menu-group-bg）而非半透明叠加：
//    hover 态本身是半透明底，半透明叠半透明会出现亮度相乘的脏边。
//    子项保持 transparent —— 让它们直接落在侧栏底上，形成"深浅深浅"的节奏。
//
// 🔴 Fluent 化（WinUI NavigationView 观感）：菜单项左右内缩 8px + 6px 圆角，
//    hover/选中呈现「圆角药丸」而非「贴边色条」；分组行同样收进 pill 内，
//    层级靠底色差维持，不靠通栏色块。
:deep(.el-sub-menu__title),
:deep(.el-menu .el-menu-item) {
  margin: 1px var(--ydl-space-2);
  border-radius: var(--ydl-radius-md);
  transition: background-color var(--ydl-dur-fast) var(--ydl-ease-standard);
}

:deep(.el-sub-menu__title) {
  background: var(--ydl-menu-group-bg);
}

:deep(.el-menu-item) {
  background: var(--ydl-menu-item-bg);
}

// 中性灰 hover（Fluent 菜单悬停从不带主色）
:deep(.el-sub-menu__title:hover),
:deep(.el-menu .el-menu-item:hover) {
  background: var(--el-fill-color);
}

// 子项整体缩进一档，强化"从属于上方分组"的视觉归属
:deep(.el-menu .el-menu-item) {
  padding-left: calc(var(--ydl-space-5) + var(--ydl-space-4)) !important;
}

// 首页是一级项（与分组标题平级），分组模式下与分组标题左对齐；
// 平铺模式下所有项都是同级，退回子项缩进，避免它独自凸出一档。
// 🔴 特异性 (0,3,0) > 上面那条 (0,2,0)，且同为 !important，靠特异性取胜。
:deep(.shell__menu > .el-menu-item.shell__menu-home) {
  padding-left: var(--ydl-space-5) !important;
  // 与下方分组留一点呼吸：一眼能看出它是独立项，不是某个分组的成员
  margin-bottom: var(--ydl-space-1);
}

:deep(.shell__menu.is-flat > .el-menu-item.shell__menu-home) {
  padding-left: calc(var(--ydl-space-5) + var(--ydl-space-4)) !important;
  margin-bottom: 0;
}

.shell__menu-glyph {
  width: 16px;
  margin-right: var(--ydl-space-2);
  font-size: var(--ydl-font-sm);
  color: var(--ydl-text-secondary);
}

.shell__menu-group {
  font-size: var(--ydl-font-sm);
  color: var(--ydl-text-regular);
}

.shell__menu-item {
  font-size: var(--ydl-font-sm);
}

// 图标 + 标题的点击命中层：撑满整行，桌面专属项靠它接住点击（见 onMenuHit）
.shell__menu-hit {
  display: flex;
  flex: 1;
  align-items: center;
  min-width: 0;
}

// 选中项：圆角药丸形态（margin + 6px 圆角）+ 主色淡底 + 加粗 + 主色字
// （底色 + 字重 + 颜色三通道，WCAG 1.4.1；颜色沿用 primary-light-9 不做改动）
:deep(.el-menu-item.is-active) {
  font-weight: var(--ydl-weight-semibold);
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);

  .shell__menu-glyph {
    color: var(--el-color-primary);
  }
}

// 选中项悬停时保持选中底，不被中性灰 hover 抢走
:deep(.el-menu .el-menu-item.is-active:hover) {
  background: var(--el-color-primary-light-9);
}

// 桌面专属项（只在浏览器直开时出现）：EP 的 disabled 已置灰，
// 这里让图标跟着降饱和（否则灰字配亮图标，看着仍像可点），鼠标也不改手势。
:deep(.el-menu .el-menu-item.is-desktop-only) {
  cursor: default;

  .shell__menu-glyph {
    color: var(--ydl-text-placeholder);
  }
}

.shell__status {
  display: flex;
  gap: var(--ydl-space-2);
  align-items: center;
  padding: var(--ydl-space-3) var(--ydl-space-4);
  border-top: 1px solid var(--ydl-glass-divider);
}

.shell__status-dot {
  width: 8px;
  height: 8px;
  background: var(--ydl-text-placeholder);
  border-radius: var(--ydl-radius-full);

  &.is-on {
    background: var(--ydl-status-ok);
  }
}

.shell__status-text {
  font-size: var(--ydl-font-xs);
  color: var(--ydl-text-secondary);
}

// ---------------------------------------------------------------------------
// 侧栏折叠/展开悬浮按钮
// ---------------------------------------------------------------------------
// 🔴 三个关键点：
//    ① 定位：绝对定位钉在「侧栏右边缘」中线上（top:50%），left 由
//       --ydl-aside-width-current 决定 → 侧栏变宽变窄它也自动跟随，无需 JS。
//    ② 层级：z-index 高于侧栏与内容区（侧栏是普通流，内容区有背景），
//       否则会被内容区背景盖住一半。
//    ③ 圆形 + 描边：跨在交界线上时，只有圆形（而非方形）才不显得是"补丁"。
.shell__aside-toggle {
  position: absolute;
  top: 50%;
  // 两侧卡片之间是 8px 缝隙，按钮 24px 宽 → left 退 8px 正好骑在缝隙中线上，
  // 不会一头压进内容卡的圆角里。
  left: calc(var(--ydl-aside-width-current) - var(--ydl-space-2));
  z-index: 20;

  display: inline-flex;
  align-items: center;
  justify-content: center;

  // 视觉 24×24；命中区 32×32（用 padding 撑开，不改视觉尺寸）
  width: 24px;
  height: 24px;
  padding: 0;

  font-family: var(--ydl-font-sans);
  color: var(--ydl-text-secondary);

  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color);
  border-radius: var(--ydl-radius-full);
  box-shadow: var(--ydl-shadow-1);

  cursor: pointer;
  transform: translateY(-50%);
  transition:
    color var(--ydl-dur-fast) var(--ydl-ease-standard),
    border-color var(--ydl-dur-fast) var(--ydl-ease-standard),
    left var(--ydl-dur-base) var(--ydl-ease-standard);

  &:hover {
    color: var(--el-color-primary);
    border-color: var(--el-color-primary);
  }

  &:focus-visible {
    outline: var(--ydl-focus-ring);
    outline-offset: var(--ydl-focus-offset);
  }

  // 命中区扩展（不改视觉尺寸）
  &::after {
    position: absolute;
    inset: -4px;
    content: "";
  }
}

.shell__aside-toggle-glyph {
  font-size: var(--ydl-font-xs);
  line-height: 1;
}

// ---------------------------------------------------------------------------
// 主区
// ---------------------------------------------------------------------------
// 🔴 Fluent 内容卡：参考图里的「白色亚克力圆角卡片容器」。
//    与侧栏卡同高同圆角，两者并排浮在 Mica 底纹上，中间留 8px 缝隙。
.shell__body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  background: var(--ydl-glass-content-bg);
  border: 1px solid var(--ydl-glass-content-border);
  border-radius: 15px;
  box-shadow: var(--ydl-glass-content-shadow);
}

.shell__header {
  display: flex;
  gap: var(--ydl-space-2);
  align-items: center;
  height: var(--ydl-header-height);
  padding: 0 var(--ydl-space-4);
  border-bottom: 1px solid var(--ydl-glass-divider);
}

// 页头多标签：吃掉 header 左侧剩余空间，内部单行滚动
// 🔴 Fluent/SaaS 胶囊化：去掉 el-tabs 的下划线与底部灰线，
//    页签改为圆角胶囊 —— 选中项「白底 pill + 轻阴影」浮在页面底上，
//    与侧栏选中药丸同一语言（复用 --ydl-menu-active-* token）。
.shell__page-tabs {
  flex: 1;
  min-width: 0;

  // 去掉下划线模式的底部灰线与高亮条（胶囊化后它们是杂质）
  :deep(.el-tabs__nav-wrap)::after {
    display: none;
  }

  :deep(.el-tabs__active-bar) {
    display: none;
  }

  :deep(.el-tabs__header) {
    margin: 0;
    border-bottom: none;
  }

  :deep(.el-tabs__item) {
    margin: 0 2px;
    font-size: var(--ydl-font-sm);
    border-radius: var(--ydl-radius-md);
    // 🔴 页签要压在滑块之上（滑块是 absolute，非定位元素会被它盖住文字）
    z-index: 1;
    transition:
      background-color var(--ydl-dur-fast) var(--ydl-ease-standard),
      color var(--ydl-dur-fast) var(--ydl-ease-standard);
  }

  // hover 底色只给**未选中**页签：选中项自己再画一层会盖住下面的滑块，
  // 看起来像「滑块被按灭了」（用户 2026-11-01 的滑块方案）。
  :deep(.el-tabs__item:not(.is-active):hover) {
    background: var(--el-fill-color);
  }

  // 🔴 EP 的页签是按「下划线模式」调的：首项去左内边距、末项去右内边距（为了贴边）。
  //    胶囊化之后这条规则会让末项（尤其选中态）右侧明显缺一块，
  //    首项同理不对称 —— 这里把两边补回默认的 20px。
  :deep(.el-tabs__item.is-top:nth-last-child(2)) {
    padding-right: 20px;
  }
  :deep(.el-tabs__item.el-tabs__item:nth-child(2)) {
    padding-left: 20px;
  }
  :deep(.el-tabs__item.is-top:last-child) {
    padding-right: 20px;
  }

  // 选中态：只留文字色与字重。**底色交给 .shell__tab-glider**（平移滑块）——
  // 页签自己画底色的话，切换时只能「旧的淡出 + 新的淡入」，看不到高亮块从
  // 上一个页签滑过来的过程（用户 2026-11-01 要求平移动画）。
  :deep(.el-tabs__item.is-active) {
    color: var(--el-color-primary);
    font-weight: var(--ydl-weight-semibold);
    background: transparent;
  }

  // 高亮滑块本体（由 syncTabGlider 注入到 .el-tabs__nav，故用 :deep 穿透 scoped）
  :deep(.shell__tab-glider) {
    position: absolute;
    top: 2px;
    right: auto;
    bottom: 2px;
    left: 0;
    z-index: 0;
    background: var(--el-color-primary-light-9);
    border-radius: var(--ydl-radius-md);
    // 不吃鼠标：页签 hover、关闭按钮、图钉点击全部照旧
    pointer-events: none;
    transition:
      transform var(--ydl-dur-slow) var(--ydl-ease-standard),
      width var(--ydl-dur-slow) var(--ydl-ease-standard);
    will-change: transform;
  }

  :deep(.el-tabs__content) {
    display: none;
  }
}

// tab 标签内容（#label 插槽）：标题 + 图钉（首页为 Home 图标）
.shell__tab-label {
  display: inline-flex;
  gap: 4px;
  align-items: center;
}

.shell__tab-text {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

// 首页 tab 的 Home 图标（与标题文字同行，常态可见）
.shell__tab-home {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);

  .el-tabs__item.is-active & {
    color: var(--el-color-primary);
  }
}

// 图钉：未钉时悬停 tab 才显形（常态不打扰），钉住后常显主色
// 🔴 E718 字形默认是横向图钉（针尖朝左）——正好当「未钉住」形态；
//    钉住后旋转 90° 变竖直（针尖朝下 = 钉在页签上），两态方向可辨。
// 🔴 点击即钉/取（模板里 @click.stop），与浏览器钉住标签语义一致
.shell__tab-pin {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  opacity: 0;
  cursor: pointer;
  transition:
    opacity var(--ydl-dur-instant) var(--ydl-ease-standard),
    color var(--ydl-dur-instant) var(--ydl-ease-standard),
    transform var(--ydl-dur-instant) var(--ydl-ease-standard);

  &:hover {
    color: var(--el-color-primary);
  }

  &.is-pinned {
    transform: rotate(90deg);
    color: var(--el-color-primary);
    opacity: 1;
  }
}

:deep(.el-tabs__item:hover .shell__tab-pin),
:deep(.el-tabs__item.is-active .shell__tab-pin) {
  opacity: 1;
}

// 页头操作区容器：收藏 + 主题（外层统一元素）
.shell__header-actions {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-1);
}

// 收藏按钮已上移到窗口页眉（TitleBar.vue 的 .titlebar__btn--favorite），样式随之迁移

// 主题 / 字号 / 语言已全部迁到页眉（TitleBar.vue），页头不再需要按钮样式

// 内容区：单一滚动容器（页面标题与说明已上移到窗口标题栏）
.shell__main {
  display: flex;
  flex-direction: column;
  min-height: 0;
  // 🔴 UX 方案 #2：加载覆盖层的定位基准 —— 覆盖层作为 el-main 的直接子级
  //    absolute inset:0，不随 .shell__page 滚动。
  position: relative;
  // 🔴 内边距下放给滚动区：若留在 el-main 上，滚动条会画在内边距里侧，
  //    与内容右边缘留出一道空隙（视觉上像"内容没占满"）。
  padding: 0;
  overflow: hidden;
  // 内容卡的底色由 .shell__body 提供，主区保持透明 ——
  // 玻璃卡的通透感就来自「不再叠一层不透明页面底」。
  background: transparent;
  /* 过渡期避免透出宿主窗口底色（闪屏的另一半原因）；
     contain 减少整页重绘 —— 页面切换时只重绘内容区 */
  contain: layout paint;
}

// 页面主体：唯一滚动容器
.shell__page {
  flex: 1;
  min-height: 0;
  padding: var(--ydl-space-5);
  overflow-y: auto;
}

/* v-show 宿主（见模板注释）：可见时不生成盒子，页面布局与直挂 .shell__page 完全一致 */
.shell__page-view {
  display: contents;
}

/* 路由级错误兜底：居中铺满内容区，与页面观感一致（不出现"裸"的白屏） */
.shell__route-error {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 60vh;
}

/* UX 方案 #2：懒加载期间的半透明覆盖层（盖住旧页，骨架屏居中） */
.shell__page-loading {
  position: absolute;
  inset: 0;
  z-index: 30;
  display: flex;
  align-items: center;
  justify-content: center;
  // 半透明底 + 轻磨砂：旧页轮廓可辨但足够压住正文；跟随深浅主题
  background: var(--el-mask-color);
  backdrop-filter: blur(2px);
}

// ---------------------------------------------------------------------------
// 响应式：<=768px 侧栏收起为抽屉，改由汉堡按钮唤出
// ---------------------------------------------------------------------------
@media (max-width: 768px) {
  // 🔴 必须用 display:none 而非 width:0 —— el-aside 会参与 flex 布局，
  //    留 0 宽度仍会吃掉一条边框与 padding。
  .shell__aside {
    display: none;
  }

  // 窄屏没有常驻侧栏可折叠（改走抽屉），悬浮按钮无意义 → 隐藏。
  .shell__aside-toggle {
    display: none;
  }

  .shell__header {
    padding: 0 var(--ydl-space-3);
  }

  // 窄屏把内边距收一档（内边距已下放到滚动区）
  .shell__page {
    padding: var(--ydl-space-3);
  }

  // 触控目标放大（02-体验规范 §2.5）
  // 主题 / 字号 / 语言按钮已在页眉内，各自在 TitleBar.vue 里处理
}

/* 标签页右键菜单（自绘浮层；teleport 到 body，避免被 el-header 的 overflow 裁掉） */
.tab-ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 150px;
  padding: 4px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: 6px;
  box-shadow: var(--el-box-shadow-light);

  &__item {
    display: flex;
    align-items: center;
    gap: 8px;
    width: 100%;
    padding: 6px 12px;
    border: none;
    border-radius: 4px;
    background: transparent;
    color: var(--el-text-color-primary);
    font-size: var(--ydl-font-sm, 13px);
    text-align: left;
    cursor: pointer;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &:disabled {
      color: var(--el-text-color-disabled);
      cursor: not-allowed;

      &:hover {
        background: transparent;
      }
    }

    .el-icon {
      color: var(--el-text-color-secondary);
    }
  }

  // 图钉等 yd-glyph 字形图标（el-icon 之外的字形入口，颜色对齐 el-icon）
  &__glyph {
    font-size: var(--ydl-font-sm, 13px);
    color: var(--el-text-color-secondary);
    // 与 tab 上的图钉同构：未钉横向（字形原样）、钉住竖直
    &.is-pinned {
      transform: rotate(90deg);
    }
  }

  &__sep {
    height: 1px;
    margin: 4px 8px;
    background: var(--el-border-color-lighter);
  }
}
</style>
