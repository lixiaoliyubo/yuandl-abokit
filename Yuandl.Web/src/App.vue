<script setup lang="ts">
import {
  computed,
  nextTick,
  onBeforeUnmount,
  onErrorCaptured,
  onMounted,
  ref,
  watch,
} from "vue";
import { useRoute, useRouter } from "vue-router";
import { ElMessage } from "element-plus";
import { useAppStore } from "@/stores/app";
import { useNavStore, glyphFromHex } from "@/stores/nav";
import type { MenuGroupDef } from "@/navigation/menu";
import TitleBar from "@/components/TitleBar.vue";
import { useThemeStore, type ThemeName } from "@/stores/theme";
import { useFontStore } from "@/stores/font";
import { onHostEvent, postToHost } from "@/api/bridge";
import { HostMessageNames, type HomeHotkeyPayload } from "@/api/messages";
import { hostApi, isDomainAvailable } from "@/api/host";
import { HostCallError } from "@/api/bridge";
import AppContextMenu from "@/components/AppContextMenu.vue";
import PageSkeleton from "@/components/PageSkeleton.vue";
import { routeLoading } from "@/router";
import { closeContextMenu, requestReload } from "@/composables/desktopShell";
import { useTabsWheelScroll } from "@/composables/useTabsWheelScroll";
import type { HomePageStateResult } from "@/types/host";
import { useI18n } from "vue-i18n";
import { setLocale, type LocaleName } from "@/locales";
import zhCn from "element-plus/es/locale/lang/zh-cn";
import enUs from "element-plus/es/locale/lang/en";

const { t, te, locale } = useI18n();

/** Element Plus 内置文案随语言响应式切换（el-config-provider） */
const epLocale = computed(() => (locale.value === "en-US" ? enUs : zhCn));

/** 语言下拉项 */
const LOCALE_OPTIONS: { value: LocaleName; label: string }[] = [
  { value: "zh-CN", label: "lang.zhCN" },
  { value: "en-US", label: "lang.enUS" },
];

/** 响应语言命令事件。 */
function onLocaleCommand(value: string): void {
  setLocale(value as LocaleName);
}

const route = useRoute();
const router = useRouter();
const app = useAppStore();
const nav = useNavStore();
const theme = useThemeStore();
const font = useFontStore();

// ---------------------------------------------------------------------------
// 页头多标签页（已打开页面，类浏览器标签）
// ---------------------------------------------------------------------------
// 🔴 以路由为唯一标识：`name` 直接用 path，激活态由 route.path 驱动，
//    不单独维护 active 状态 —— 避免「路由已变但标签未跟随」的竞态。
// 🔴 关闭当前标签后跳相邻标签；全部关完回首页。
interface PageTab {
  path: string;
  title: string;
}
const openedTabs = ref<PageTab[]>([]);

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
  const meta = router.resolve(route.path).meta as { titleKey?: string } | undefined;
  const key = meta?.titleKey;
  if (!key) return "";
  const fullKey = `pages.homeCardDesc.${key}`;
  return te(fullKey) ? t(fullKey) : "";
});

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
    });
    if (openedTabs.value.some((t) => t.path === path)) {
      // 已存在的 tab 顺带把标题规整（修复早期以路径入栈的「/」标题）
      const tab = openedTabs.value.find((t) => t.path === path)!;
      if (tab.title !== tabTitle(path)) tab.title = tabTitle(path);
      return;
    }
    openedTabs.value.push({ path, title: tabTitle(path) });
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

/** 关闭标签页。 */
function closeTab(name: string | number): void {
  const path = String(name);
  if (path === "/") return; // 首页 tab 常驻不可关闭
  const idx = openedTabs.value.findIndex((t) => t.path === path);
  if (idx === -1) return;
  openedTabs.value.splice(idx, 1);
  if (path === route.path) {
    const next = openedTabs.value[idx] ?? openedTabs.value[idx - 1];
    void router.push(next?.path ?? "/");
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
    .filter(Boolean),
);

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
// 🔴 折叠态宽度独立于 `--yd-aside-width`（那个 token 是 220px 展开宽度），
//    故新增 `--yd-aside-collapsed-width: 64px`（见 _themes.scss）。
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

/** 搜索命中的叶子项总数（用于空态提示与计数） */
const searchHitCount = computed(() =>
  filteredGroups.value.reduce((sum, group) => sum + group.items.length, 0),
);

/** 是否处于「搜索无结果」状态（区别于「菜单本身为空」） */
const searchMissed = computed(
  () => searchKeyword.value.trim().length > 0 && searchHitCount.value === 0,
);

/** 是否处于「关键词过滤」态（用于菜单行为分支） */
const isSearching = computed(() => searchKeyword.value.trim().length > 0);

/** 搜索命中的第一个叶子项路由：自动「选中」它，Enter 直接打开 */
const firstHitRoute = computed(() => {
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
    `${activeGroupKey.value || "-"}`,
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
  return map;
});

/** 叶子项路由 → 字形（同理，`el-menu-item` 的默认插槽拿不到分组） */
const glyphByRoute = computed(() => {
  const map = new Map<string, string>();
  for (const group of nav.groups) {
    for (const item of group.items) {
      map.set(item.route, glyphFromHex(item.icon));
    }
  }
  return map;
});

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
// 形态与交互规格见 docs/design/02-体验规范.md §4.1：
//   header 右侧、单个图标按钮 + 下拉菜单（三/四段循环按钮易误触，故不采用）。
//
// 图标沿用与宿主同一套 'Segoe MDL2 Assets'，不引入第二套图标字体。
// 码位已经 tools/check-glyphs.py 核过 cmap + 渲染图肉眼确认：
const GLYPHS = {
  light: "\uE706", // Brightness（太阳）
  dark: "\uE708", // QuietHours（月亮）
  custom: "\uE790", // Color（调色盘）
  jinqiu: "\uE735", // FavoriteStarFill（星标 —— 装饰型主题，取"特别的一套皮"之意）
} as const;

/** 当前生效主题的展示名与字形（label 走 i18n：shell.theme.<key>） */
const THEME_META: Record<string, { label: string; glyph: string }> = {
  light: { label: "shell.theme.light", glyph: GLYPHS.light },
  dark: { label: "shell.theme.dark", glyph: GLYPHS.dark },
  custom: { label: "shell.theme.custom", glyph: GLYPHS.custom },
  jinqiu: { label: "shell.theme.jinqiu", glyph: GLYPHS.jinqiu },
};

const currentThemeMeta = computed(
  () => THEME_META[theme.resolved] ?? THEME_META.dark,
);

/** 下拉菜单项（四项：两套明暗基线 + 两套配色变体；hint 同走 i18n） */
const THEME_OPTIONS: { value: ThemeName; label: string; hint: string }[] = [
  { value: "light", label: "shell.theme.light", hint: "shell.theme.lightHint" },
  { value: "dark", label: "shell.theme.dark", hint: "shell.theme.darkHint" },
  {
    value: "custom",
    label: "shell.theme.custom",
    hint: "shell.theme.customHint",
  },
  {
    value: "jinqiu",
    label: "shell.theme.jinqiu",
    hint: "shell.theme.jinqiuHint",
  },
];

/** 响应主题命令事件。 */
function onThemeCommand(value: string): void {
  theme.setTheme(value as ThemeName);
}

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
 * 开关读宿主 appsettings 的 App:RestoreLastRoute（默认开）—— 与设置页同一份真相。
 */
async function restoreLastRoute(): Promise<void> {
  const HOME_PATH = router.resolve("/").path;
  if (route.path !== HOME_PATH) {
    return;
  }
  let allow = true;
  try {
    const result = await hostApi.native.getAppSettings();
    const app = (result.sections?.App ?? {}) as Record<string, unknown>;
    if (typeof app.restoreLastRoute === "boolean") {
      allow = app.restoreLastRoute;
    }
  } catch {
    /* 宿主不可用（纯浏览器调试）时按开处理 */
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

// 标签栏滚动增强（全应用生效）：竖向滚轮 → 标签栏横向滚动，
// 与左右箭头一起保证「标签多到放不下」时可以滑动查看而不会被截断。
useTabsWheelScroll();

onMounted(() => {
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
  void restoreLastRoute();
});

onBeforeUnmount(() => {
  unsubscribeHomeHotkey?.();
  unsubscribeHomeHotkey = null;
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
    // hash 路由切换不会整页刷新，右键菜单的状态挂在全局 —— 不关就会残留到新页面
    closeContextMenu();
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

/** 「常用」子菜单的路由集合 —— 这些页不提供页头收藏 */
const commonGroupRoutes = computed(() => {
  const set = new Set<string>();
  for (const group of nav.groups) {
    // 🔴 用分组标识判等，不能用标题文案 —— 切到英文后"常用"二字不再出现
    if (group.groupKey !== "common") continue;
    for (const item of group.items) set.add(item.route);
  }
  return set;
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
    <el-container class="shell" direction="vertical">
      <!--
      前端自绘标题栏（宿主 WindowChrome.CaptionHeight=0，客户区全部归 WebView2）。
      🔴 标题与页签、页面标题区同源（routeTitle），改语言时三处一起变。
      -->
      <TitleBar :title="routeTitle(route.path)" />

      <!-- 工作区：侧栏 + 内容（标题栏之下） -->
      <el-container class="shell__workspace">
      <!--
      侧边菜单（原为宿主 WPF TreeView，现由前端接管）。
      🔴 宽度消费 --yd-aside-width（220px）—— 该 token 曾长期"无消费方"，
         正是为这次接管预留的。
    -->
      <el-aside
        class="shell__aside"
        :class="{ 'is-collapsed': asideCollapsed }"
        :width="
          asideCollapsed
            ? 'var(--yd-aside-collapsed-width)'
            : 'var(--yd-aside-width)'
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
            @select="onMenuSelect"
            @open="onGroupOpen"
            @close="onGroupClose"
          >
            <el-sub-menu
              v-for="group in filteredGroups"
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
                :class="{
                  'is-first-hit': isSearching && item.route === firstHitRoute,
                }"
              >
                <span class="yd-glyph shell__menu-glyph">{{
                  glyphByRoute.get(item.route)
                }}</span>
                <!-- 菜单项标题取路由 meta.titleKey 的词条，与标签页同源 -->
                <span class="shell__menu-item">{{
                  routeTitle(item.route)
                }}</span>
              </el-menu-item>
            </el-sub-menu>
          </el-menu>
        </el-scrollbar>
        <!-- 桥接状态（原宿主底部状态点的前端等价物） -->
        <div class="shell__status">
          <span
            class="shell__status-dot"
            :class="{ 'is-on': app.hostConnected }"
          />
          <span class="shell__status-text">
            {{
              app.hostConnected
                ? t("shell.hostConnected")
                : t("shell.hostDisconnected")
            }}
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
        :style="{ left: `calc(var(--yd-aside-width-current) - 12px)` }"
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
            class="shell__page-tabs"
            :model-value="route.path"
            @tab-click="
              (p: { props: { name: string | number } }) =>
                onTabClick(p.props.name)
            "
            @tab-remove="closeTab"
          >
            <el-tab-pane
              v-for="t in openedTabs"
              :key="t.path"
              :name="t.path"
              :label="t.title"
              :closable="t.path !== '/'"
            />
          </el-tabs>

          <!--
          页头收藏（「加入收藏」星标按钮，README §6.64）
          🔴 显示条件由宿主给出：`known`（页面有落点）+ 非系统页（Node 组）。
          🔴 星标字形 = MDL2 E734（FavoriteStar）/ E735（FavoriteStarFill），
             用同一码位对实现「空心/实心」。
        -->
          <!--
          页头收藏 + 主题切换（包在同一个容器元素里）
          🔴 收藏显示条件由宿主给出：`known`（页面有落点）+ 非系统页（Node 组）。
          🔴 星标字形 = MDL2 E734（FavoriteStar）/ E735（FavoriteStarFill），
             用同一码位对实现「空心/实心」。
          🔴 主题切换规格见 02-体验规范.md §4.1；切换后经 `theme.changed`
             上报宿主，使标题栏/骨架屏等原生区域一起换色。
        -->
          <div class="shell__header-actions">
            <el-button
              v-if="showFavorite"
              text
              size="small"
              class="shell__favorite-btn"
              :class="{ 'is-favorited': isFavorited }"
              :disabled="favoriteBusy || pageState?.dbAvailable === false"
              :title="favoriteLabel"
              :aria-label="favoriteLabel"
              :aria-pressed="isFavorited"
              @click="onToggleFavorite"
            >
              <span class="yd-glyph shell__favorite-glyph">
                {{ isFavorited ? "\uE735" : "\uE734" }}
              </span>
              <span class="shell__favorite-label">{{ favoriteLabel }}</span>
            </el-button>

            <el-button
              v-if="!app.hostConnected"
              size="small"
              type="primary"
              plain
              @click="app.connectHost()"
            >
              {{ t("shell.retryConnect") }}
            </el-button>

            <el-dropdown trigger="click" @command="onThemeCommand">
              <el-button
                text
                size="small"
                class="shell__theme-btn"
                :title="`${t('shell.theme.title')}：${t(currentThemeMeta.label)}`"
                :aria-label="`${t('shell.theme.title')}：${t(currentThemeMeta.label)}`"
              >
                <span class="yd-glyph shell__theme-glyph">{{
                  currentThemeMeta.glyph
                }}</span>
                <span class="shell__theme-label">{{
                  t(currentThemeMeta.label)
                }}</span>
              </el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item
                    v-for="opt in THEME_OPTIONS"
                    :key="opt.value"
                    :command="opt.value"
                    :class="{ 'is-active-theme': theme.resolved === opt.value }"
                  >
                    <span class="yd-glyph theme-opt__glyph">{{
                      THEME_META[opt.value]?.glyph
                    }}</span>
                    <span class="theme-opt__label">{{ t(opt.label) }}</span>
                    <span class="theme-opt__hint">{{ t(opt.hint) }}</span>
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>

            <!-- 语言切换 -->
            <el-dropdown trigger="click" @command="onLocaleCommand">
              <el-button
                text
                size="small"
                class="shell__lang-btn"
                :title="t('lang.switch')"
                :aria-label="t('lang.switch')"
              >
                <span class="yd-glyph shell__theme-glyph">&#xE8C1;</span>
                <span class="shell__theme-label">{{
                  locale === "en-US" ? "EN" : "中"
                }}</span>
              </el-button>
              <template #dropdown>
                <!--
                🔴 `shell__locale-menu` 是给**自动化验证**用的标记：
                   语言选择器里显示「中文 / English」是**故意**的
                   （每种语言用母语名自称），不能算"残留中文"。
                   验证脚本据此排除这一项。
              -->
                <el-dropdown-menu class="shell__locale-menu">
                  <el-dropdown-item
                    v-for="opt in LOCALE_OPTIONS"
                    :key="opt.value"
                    :command="opt.value"
                    :class="{ 'is-active-theme': locale === opt.value }"
                  >
                    <span class="theme-opt__label">{{ t(opt.label) }}</span>
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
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
          页面标题区（全站统一骨架，阶段一）。
          🔴 放在 shell 层而不是逐页添加：140 条路由里只有 2 处自带 h1/h2
             （且都不是页面标题），逐页补标题必然出现漏改与风格漂移。
          🔴 标题取 `pages.routeTitles.<titleKey>`，副标题取
             `pages.homeCardDesc.<titleKey>`，与标签页 / 卡片墙同源，缺失则不渲染。
          -->
          <header class="shell__page-head">
            <h1 class="shell__page-title">{{ routeTitle(route.path) }}</h1>
            <p v-if="pageDescription" class="shell__page-desc">
              {{ pageDescription }}
            </p>
          </header>

          <!-- 页面主体：独立滚动容器（标题区常驻，只有内容滚动） -->
          <div ref="pageScrollRef" class="shell__page">
            <!--
            🔴 骨架屏只在「路由 chunk 正在加载」时出现，替掉空白空窗。
               骨架屏与路由视图是同级：v-if 互斥，不会同时渲染。
            -->
            <PageSkeleton v-if="routeLoading" variant="card" :rows="4" />
            <div v-else-if="routeError" class="shell__route-error">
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
            <router-view v-else v-slot="{ Component }">
            <!--
            :key="route.path" 显式指定身份 —— 不依赖 vnode type 推断。
            🔴 为什么不加 mode="out-in"：并存的旧页会在新页挂载后再卸载，
               避免「等旧页动画」造成的空窗与卡死；Vditor 的销毁链很长，
               它的离场回调绝不能被下游等待。
            🔴 keep-alive include=已打开 tab 的路由名：tab 内切页不重新挂载，
               关闭 tab 缓存自动释放（见 tabCacheNames 注释）。
            🔴 2026-10-27 按 UI/UX 优化方案改为「只做入场、不做离场」：
               原来的 fade 是新旧页面同时存在的默认过渡（0.18s 双向淡入淡出），
               首帧会露出宿主窗口底色 / 叠影，视觉上就是「闪一下」。
               现在只保留 80ms 的极轻入场，离场不等待 —— 既没有叠影，
               又不会触发 Vditor 离场销毁链被下游等待导致的队列卡死。
            -->
            <transition name="page-in">
              <keep-alive :include="tabCacheNames">
                <component :is="Component" :key="route.path" />
              </keep-alive>
            </transition>
            </router-view>
          </div>
        </el-main>
      </el-container>

      </el-container>

      <!--
      桌面右键菜单（替掉 WebView2 的浏览器菜单）。
      🔴 全局只挂这一个实例：状态在 `composables/desktopShell.ts`，
         事件也在那里装配（main.ts 调用 installDesktopShell）。
    -->
      <AppContextMenu />
    </el-container>
  </el-config-provider>
</template>

<style scoped lang="scss">
.shell {
  position: relative;
  height: 100vh;
  overflow: hidden;

  // 当前侧栏实际宽度 —— 供折叠按钮的绝对定位消费。
  // 🔴 为什么不在按钮上直接写三元表达式：CSS 里拿不到 Vue 的布尔状态，
  //    用一个「状态 → 宽度」的中间变量，按钮样式与侧栏宽度就只有一个真相源。
  --yd-aside-width-current: var(--yd-aside-width);
}

// 工作区：标题栏之下的「侧栏 + 内容」，吃掉剩余高度
.shell__workspace {
  display: flex;
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

// 折叠时把中间变量换成折叠宽度 —— 按钮与侧栏同步收缩，无需 JS 参与。
// 🔴 必须挂在 .shell 上（而非按钮自身）：按钮的 left 是相对 .shell 定位的，
//    变量定义在同一层才生效。
.shell:has(.shell__aside.is-collapsed) {
  --yd-aside-width-current: var(--yd-aside-collapsed-width);
}

// ---------------------------------------------------------------------------
// 侧边菜单
// ---------------------------------------------------------------------------
.shell__aside {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
  background: var(--yd-aside-bg);
  border-right: 1px solid var(--el-border-color-lighter);
  // 折叠动画：只过渡宽度（避免 transition:all 引起子元素重排抖动）
  transition: width var(--yd-dur-base) var(--yd-ease-standard);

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
// 🔴 高度与 header 对齐（--yd-header-height），让侧栏顶边与内容区标题栏底边
//    落在同一条水平线上 —— 这是「原生壳 + WebView」拼接后最容易露馅的地方。
.shell__search {
  display: flex;
  align-items: center;
  height: var(--yd-header-height);
  padding: 0 var(--yd-space-3);
  border-bottom: 1px solid var(--el-border-color-lighter);
}

.shell__search-input {
  width: 100%;

  /* 加大一档：默认尺寸 + 16px 字号，提升侧栏首位操作位的可点性 */
  :deep(.el-input__wrapper) {
    padding: 4px 10px;
  }

  :deep(.el-input__inner) {
    height: 30px;
    font-size: var(--yd-font-base);
  }
}

/* 搜索首命中高亮：提示「Enter 直接打开的是它」 */
:deep(.el-menu-item.is-first-hit) {
  background: var(--el-color-primary-light-9);
  box-shadow: inset 3px 0 0 var(--el-color-primary);
}

.shell__search-glyph {
  font-size: var(--yd-font-sm);
  color: var(--yd-text-placeholder);
}

.shell__nav-hint-line {
  margin: 0 0 var(--yd-space-1);
}

.shell__nav-scroll {
  flex: 1;
  min-height: 0;
  padding: var(--yd-space-2) 0;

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
  padding: var(--yd-space-4);
  font-size: var(--yd-font-xs);
  color: var(--yd-text-secondary);
}

.shell__nav-alert {
  margin: var(--yd-space-2) var(--yd-space-3);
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
// 🔴 分组行必须用**实色**（--yd-menu-group-bg）而非半透明叠加：
//    hover 态本身是半透明底，半透明叠半透明会出现亮度相乘的脏边。
//    子项保持 transparent —— 让它们直接落在侧栏底上，形成"深浅深浅"的节奏。
//
// 🔴 Fluent 化（WinUI NavigationView 观感）：菜单项左右内缩 8px + 6px 圆角，
//    hover/选中呈现「圆角药丸」而非「贴边色条」；分组行同样收进 pill 内，
//    层级靠底色差维持，不靠通栏色块。
:deep(.el-sub-menu__title),
:deep(.el-menu .el-menu-item) {
  margin: 1px var(--yd-space-2);
  border-radius: var(--yd-radius-md);
  transition: background-color var(--yd-dur-fast) var(--yd-ease-standard);
}

:deep(.el-sub-menu__title) {
  background: var(--yd-menu-group-bg);
}

:deep(.el-menu-item) {
  background: var(--yd-menu-item-bg);
}

// 中性灰 hover（Fluent 菜单悬停从不带主色）
:deep(.el-sub-menu__title:hover),
:deep(.el-menu .el-menu-item:hover) {
  background: var(--el-fill-color);
}

// 子项整体缩进一档，强化"从属于上方分组"的视觉归属
:deep(.el-menu .el-menu-item) {
  padding-left: calc(var(--yd-space-5) + var(--yd-space-4)) !important;
}

.shell__menu-glyph {
  width: 16px;
  margin-right: var(--yd-space-2);
  font-size: var(--yd-font-sm);
  color: var(--yd-text-secondary);
}

.shell__menu-group {
  font-size: var(--yd-font-sm);
  color: var(--yd-text-regular);
}

.shell__menu-item {
  font-size: var(--yd-font-sm);
}

// 选中项：圆角药丸形态（margin + 6px 圆角）+ 主色淡底 + 加粗 + 主色字
// （底色 + 字重 + 颜色三通道，WCAG 1.4.1；颜色沿用 primary-light-9 不做改动）
:deep(.el-menu-item.is-active) {
  font-weight: var(--yd-weight-semibold);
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

.shell__status {
  display: flex;
  gap: var(--yd-space-2);
  align-items: center;
  padding: var(--yd-space-3) var(--yd-space-4);
  border-top: 1px solid var(--el-border-color-lighter);
}

.shell__status-dot {
  width: 8px;
  height: 8px;
  background: var(--yd-text-placeholder);
  border-radius: var(--yd-radius-full);

  &.is-on {
    background: var(--yd-status-ok);
  }
}

.shell__status-text {
  font-size: var(--yd-font-xs);
  color: var(--yd-text-secondary);
}

// ---------------------------------------------------------------------------
// 侧栏折叠/展开悬浮按钮
// ---------------------------------------------------------------------------
// 🔴 三个关键点：
//    ① 定位：绝对定位钉在「侧栏右边缘」中线上（top:50%），left 由
//       --yd-aside-width-current 决定 → 侧栏变宽变窄它也自动跟随，无需 JS。
//    ② 层级：z-index 高于侧栏与内容区（侧栏是普通流，内容区有背景），
//       否则会被内容区背景盖住一半。
//    ③ 圆形 + 描边：跨在交界线上时，只有圆形（而非方形）才不显得是"补丁"。
.shell__aside-toggle {
  position: absolute;
  top: 50%;
  left: calc(var(--yd-aside-width-current) - 12px);
  z-index: 20;

  display: inline-flex;
  align-items: center;
  justify-content: center;

  // 视觉 24×24；命中区 32×32（用 padding 撑开，不改视觉尺寸）
  width: 24px;
  height: 24px;
  padding: 0;

  font-family: var(--yd-font-sans);
  color: var(--yd-text-secondary);

  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color);
  border-radius: var(--yd-radius-full);
  box-shadow: var(--yd-shadow-1);

  cursor: pointer;
  transform: translateY(-50%);
  transition:
    color var(--yd-dur-fast) var(--yd-ease-standard),
    border-color var(--yd-dur-fast) var(--yd-ease-standard),
    left var(--yd-dur-base) var(--yd-ease-standard);

  &:hover {
    color: var(--el-color-primary);
    border-color: var(--el-color-primary);
  }

  &:focus-visible {
    outline: var(--yd-focus-ring);
    outline-offset: var(--yd-focus-offset);
  }

  // 命中区扩展（不改视觉尺寸）
  &::after {
    position: absolute;
    inset: -4px;
    content: "";
  }
}

.shell__aside-toggle-glyph {
  font-size: var(--yd-font-xs);
  line-height: 1;
}

// ---------------------------------------------------------------------------
// 主区
// ---------------------------------------------------------------------------
.shell__body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

.shell__header {
  display: flex;
  gap: var(--yd-space-2);
  align-items: center;
  height: var(--yd-header-height);
  padding: 0 var(--yd-space-5);
  border-bottom: 1px solid var(--el-border-color);
}

// 页头多标签：吃掉 header 左侧剩余空间，内部单行滚动
// 🔴 Fluent/SaaS 胶囊化：去掉 el-tabs 的下划线与底部灰线，
//    页签改为圆角胶囊 —— 选中项「白底 pill + 轻阴影」浮在页面底上，
//    与侧栏选中药丸同一语言（复用 --yd-menu-active-* token）。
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
    font-size: var(--yd-font-sm);
    border-radius: var(--yd-radius-md);
    transition:
      background-color var(--yd-dur-fast) var(--yd-ease-standard),
      color var(--yd-dur-fast) var(--yd-ease-standard);

    &:hover {
      background: var(--el-fill-color);
    }
  }

  // 选中胶囊：圆角药丸形态（margin + 6px 圆角）+ 主色淡底，颜色沿用 primary-light-9
  :deep(.el-tabs__item.is-active) {
    color: var(--el-color-primary);
    font-weight: var(--yd-weight-semibold);
    background: var(--el-color-primary-light-9);
  }

  :deep(.el-tabs__content) {
    display: none;
  }
}

// 页头操作区容器：收藏 + 主题（外层统一元素）
.shell__header-actions {
  display: flex;
  align-items: center;
  gap: var(--yd-space-1);
}

// 页头收藏按钮
// 🔴 点亮色用 --el-color-warning（三套主题各自定义），不写死颜色 ——
//    本项目禁硬编码颜色
//    （tools/check-hardcoded-colors.mjs 会拦）。
.shell__favorite-btn {
  color: var(--yd-text-regular);

  &:hover {
    color: var(--el-color-warning);
  }

  &.is-favorited {
    color: var(--el-color-warning);
  }

  // 已收藏时字形用实心星（E735），未收藏用空心（E734）——
  // 不唯颜色区分状态（WCAG 1.4.1），颜色 + 形状双通道。
  &.is-favorited .shell__favorite-glyph {
    transform: scale(1.05);
  }
}

.shell__favorite-glyph {
  font-size: var(--yd-font-md);
  margin-right: 4px;
  transition: transform var(--yd-duration-fast, 0.15s) ease;
}

.shell__favorite-label {
  font-size: var(--yd-font-xs);
}

// 主题切换按钮（header 右侧）
.shell__theme-btn {
  color: var(--yd-text-regular);

  &:hover {
    color: var(--el-color-primary);
  }
}

.shell__theme-glyph {
  font-size: var(--yd-font-md);
  margin-right: 4px;
}

.shell__theme-label {
  font-size: var(--yd-font-xs);
}

.theme-opt__glyph {
  font-size: var(--yd-font-base);
  margin-right: 6px;
  color: var(--yd-text-secondary);
}

.theme-opt__label {
  font-size: var(--yd-font-sm);
}

.theme-opt__hint {
  margin-left: 8px;
  font-size: var(--yd-font-xs);
  color: var(--yd-text-placeholder);
}

// 当前生效主题高亮（不唯颜色：同时加粗，WCAG 1.4.1）
:deep(.el-dropdown-menu__item.is-active-theme) {
  font-weight: var(--yd-weight-semibold);
  color: var(--el-color-primary);

  .theme-opt__glyph {
    color: var(--el-color-primary);
  }
}

// 内容区：纵向两段 —— 常驻的页面标题区 + 可滚动的页面主体
.shell__main {
  display: flex;
  flex-direction: column;
  min-height: 0;
  // 🔴 内边距下放给标题区与滚动区：若留在 el-main 上，滚动条会画在内边距里侧，
  //    与内容右边缘留出一道空隙（视觉上像"内容没占满"）。
  padding: 0;
  overflow: hidden;
  background: var(--el-bg-color-page);
  background-color: var(--el-bg-color-page);
  /* 过渡期避免透出宿主窗口底色（闪屏的另一半原因）；
     contain 减少整页重绘 —— 页面切换时只重绘内容区 */
  contain: layout paint;
}

// 页面标题区（全站统一骨架）：标题 16/600、说明 13px 次要色
.shell__page-head {
  display: flex;
  flex: none;
  flex-direction: column;
  gap: 2px;
  padding: var(--yd-space-5) var(--yd-space-5) var(--yd-space-4);
}

.shell__page-title {
  margin: 0;
  font-size: var(--yd-font-md);
  font-weight: var(--yd-weight-semibold);
  color: var(--yd-text-primary);
  letter-spacing: var(--yd-tracking-tight);
}

.shell__page-desc {
  margin: 0;
  // 行长上限：说明文字超过 ~72 字符会横跨整屏，回扫成本陡增
  max-width: 72ch;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  color: var(--yd-text-secondary);
}

// 页面主体：唯一滚动容器
.shell__page {
  flex: 1;
  min-height: 0;
  padding: 0 var(--yd-space-5) var(--yd-space-5);
  overflow-y: auto;
}

/* 路由级错误兜底：居中铺满内容区，与页面观感一致（不出现"裸"的白屏） */
.shell__route-error {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 60vh;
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
    padding: 0 var(--yd-space-3);
  }

  // 窄屏把内边距收一档（内边距已下放到标题区与滚动区）
  .shell__page-head {
    padding: var(--yd-space-3) var(--yd-space-3) var(--yd-space-2);
  }

  .shell__page {
    padding: 0 var(--yd-space-3) var(--yd-space-3);
  }

  // 触控目标放大（02-体验规范 §2.5）
  .shell__theme-btn {
    min-width: 44px;
    min-height: 44px;
  }

  // 窄屏只留主题图标，避免挤压标题
  .shell__theme-label {
    display: none;
  }
}
</style>

