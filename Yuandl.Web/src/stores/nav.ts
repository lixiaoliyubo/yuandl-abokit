import { HOME_MENU_ITEM, menuGroups, type MenuGroupDef } from "@/navigation/menu";

/**
 * 侧边导航数据。
 * 🔴 **唯一数据源是前端常量** [`@/navigation/menu`]。
 *
 * 为什么不再向宿主拉取：菜单属于**界面**，界面语言由前端切换，
 * 宿主既不该维护一份标题文案，也不该决定菜单里有哪些项。
 * 交给宿主会出现两个后果：
 *   ① 宿主下发中文标题 → 英文模式下侧边栏仍是中文；
 *   ② 宿主 `NavItems` 与前端常量各维护一遍 → "菜单点得到、卡片/热键没有"的双源漂移。
 *
 * 因此本 store 只做一件事：把常量暴露成响应式集合。没有 loading / error 态——
 * 常量不会加载失败。
 */

/**
 * 图标 → Segoe MDL2 Assets 字形字符。
 *
 * 🔴 兼容两种形态（历史数据与常量可能同时出现，必须都认）：
 *   ① **已解码的字形字符** —— 单字符且落在私有区（PUA, U+E000–F8FF）时直接返回；
 *   ② **十六进制码位串**（如 `"E80F"`）—— 菜单常量采用这种形态。
 *
 * 解析失败返回空串（调用方渲染空白，比抛错安全）。
 */
export function glyphFromHex(icon: string): string {
  if (icon.length === 1) {
    const code = icon.codePointAt(0) ?? 0;
    if (code >= 0xe000 && code <= 0xf8ff) {
      return icon;
    }
  }
  const parsed = Number.parseInt(icon, 16);
  return Number.isFinite(parsed) ? String.fromCharCode(parsed) : "";
}

export const useNavStore = defineStore("nav", () => {
  /** 分组 → 子项（直接来自前端常量，不含任何文案） */
  const groups = computed<readonly MenuGroupDef[]>(() => menuGroups);

  return { groups };
});

/**
 * 路由 → 菜单图标码位（十六进制串）。
 *
 * 用途：首页卡片墙需要与侧边栏**同功能项图标一致**。菜单里有的路由以菜单为准，
 * 没有的（无落点页 / 已并入别页的重定向路由）由调用方回落到宿主换算的码位。
 */
export const menuGlyphByRoute: ReadonlyMap<string, string> = new Map([
  // 首页已提到一级、不属于任何分组（见 HOME_MENU_ITEM），要单独登记
  [HOME_MENU_ITEM.route, HOME_MENU_ITEM.icon] as const,
  ...menuGroups.flatMap((group) =>
    group.items.map((item) => [item.route, item.icon] as const),
  ),
]);

// 页头标签持久化（UX 方案 #3，2026-10-30）
// 🔴 只存「路径 + 当时标题」的最小结构：标题在恢复时会按当前语言重新解析，
//    存储里的文案仅作解析失败时的兜底展示。
// 🔴 LRU 上限 10 条：超出从最旧裁掉（调用方负责裁剪，这里只兜底截断）。
// 🔴 评审结论：重启后**恢复记录但停在首页** —— 这里只提供读写，
//    「不自动激活」由 App.vue 的路由初始状态保证（路由始终从 `/` 起步）。

/** 最近打开标签的持久化上限。 */
export const PERSISTED_TABS_LIMIT = 10;

/** 持久化的标签结构（与 App.vue 的 PageTab 同构）。 */
export interface PersistedTab {
  /** 前端路由路径（如 `/utility/adb`），恢复时据此回到对应页面 */
  path: string;
  /** 保存时的标题快照；恢复时按当前语言重新解析，仅在解析失败时作兜底展示 */
  title: string;
  /** 🔴 钉住的 tab 重启后仍紧贴首页（2026-10-30） */
  pinned?: boolean;
}

/** localStorage 键。v1：结构变更时递版本，读旧键自然失效。 */
const TABS_STORAGE_KEY = "yd.openedTabs.v1";

/**
 * 读取持久化的最近标签。
 *
 * 格式非法 / 存储不可用时返回空数组 —— 持久化失败绝不能影响启动。
 */
export function loadPersistedTabs(): PersistedTab[] {
  try {
    const raw = localStorage.getItem(TABS_STORAGE_KEY);
    if (!raw) return [];
    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    return parsed
      .filter(
        (item): item is PersistedTab =>
          typeof item === "object" &&
          item !== null &&
          typeof (item as PersistedTab).path === "string" &&
          typeof (item as PersistedTab).title === "string" &&
          // 🔴 挂件路由（/widget/**）已下线（2026-11-14 挂件改宿主纯 XAML）：
          //    旧版本可能把它当普通页签持久化过，残留数据一律滤掉
          !(item as PersistedTab).path.startsWith("/widget/"),
      )
      .map((item) =>
        // pinned 只认布尔：脏数据（旧版本 / 手改）一律按未钉处理
        typeof item.pinned === "boolean" ? item : { path: item.path, title: item.title },
      )
      .slice(-PERSISTED_TABS_LIMIT);
  } catch {
    return [];
  }
}

/**
 * 持久化最近标签（LRU ≤ {@link PERSISTED_TABS_LIMIT}）。
 *
 * 写入失败静默忽略：隐私模式 / 配额满时导航行为不受影响。
 */
export function persistTabs(tabs: readonly PersistedTab[]): void {
  try {
    localStorage.setItem(
      TABS_STORAGE_KEY,
      JSON.stringify(tabs.slice(-PERSISTED_TABS_LIMIT)),
    );
  } catch {
    // 存储不可用：跳过
  }
}
