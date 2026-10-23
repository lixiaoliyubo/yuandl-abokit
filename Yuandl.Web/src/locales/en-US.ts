/**
 * i18n messages — English (US).
 *
 * Scope: shell-level UI (header / favorites / theme / tabs / status).
 * Sidebar menus come from host DTOs (data-driven) and are not part of
 * the message catalog. Tool-page strings are added incrementally.
 */
export default {
  shell: {
    searchPlaceholder: "Search tools",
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
      closeTip: "Close tab",
    },
    routeError: {
      title: "Failed to load page",
      reload: "Reload",
      home: "Back to overview",
    },
  },
  lang: {
    zhCN: "中文",
    enUS: "English",
  },
};
