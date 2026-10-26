/**
 * i18n messages — English (US).
 *
 * Scope: shell-level UI (header / favorites / theme / tabs / status) +
 *        per-page message catalogs (see ./pages/).
 *
 * 🔴 Page catalogs live in `./pages/<page>.ts`, each exporting a
 *    `{ zh, en }` pair so the two languages can never drift apart.
 *    `index.ts` merges them into the vue-i18n message tree under
 *    the page's namespace (e.g. `pages.base64.*`).
 *
 * Sidebar menus come from host DTOs (data-driven) and are not part of
 * the message catalog.
 */
import { pageMessages } from "./pages";
import common from "./common";

export default {
  shell: {
    searchPlaceholder: "Search tools",
    /** 搜索框的无障碍标签（读屏软件念的） */
    searchAriaLabel: "Search the tool menu",
    /** 页面渲染失败时的兜底文案（错误消息为空时） */
    unknownError: "Unknown error",
    searchEmpty: "No tool matches \"{keyword}\"",
    hostConnected: "Host connected",
    hostDisconnected: "Host not connected",
    retryConnect: "Retry connection",
    favorite: {
      add: "Add to favorites",
      remove: "Remove favorite",
      dbUnavailable: "Favorites unavailable: database not configured",
      added: "Favorited \"{title}\"",
      removed: "Removed \"{title}\" from favorites",
    },
    theme: {
      title: "Theme",
      light: "Light",
      lightHint: "Bright environments",
      dark: "Dark",
      darkHint: "Default, matches the original toolbox",
      custom: "Cyan Night",
      customHint: "Teal dark tones",
      jinqiu: "Autumn Gold",
      jinqiuHint: "Indigo base with autumn gold accents",
    },
    tabs: {
      /** Home tab title (fixed text, not driven by route meta) */
      home: "Home",
      closeTip: "Close tab",
    },
    routeError: {
      title: "Failed to load page",
      reload: "Reload",
      home: "Back to overview",
    },
    nav: {
      /** 菜单加载中 */
      loading: "Loading menu…",
      /** 菜单加载失败（el-alert 的 title） */
      loadFailed: "Failed to load menu",
      /** 宿主没返回任何导航项 */
      empty: "Menu is empty — the host returned no navigation items.",
      /** 搜索无结果时清空输入 */
      clearSearch: "Clear search",
    },
  },
  lang: {
    zhCN: "中文",
    enUS: "English",
    switch: "Language",
  },
  pages: {
    // 🔴 跨页面共享词条（宿主桥接错误等），不属于任何单一页面
    common: common.en,
    ...pageMessages.en,
  },
};
