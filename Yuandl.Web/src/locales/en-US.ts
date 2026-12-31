/**
 * i18n messages — English (US).
 *
 * Scope: shell-level UI (header / favorites / theme / tabs / status) +
 *       per-page message catalogs (see ./pages/).
 *
 * Page catalogs live in `./pages/<page>.ts`, each exporting a
 *   `{ zh, en }` pair so the two languages can never drift apart.
 *   `index.ts` merges them into the vue-i18n message tree under
 *   the page's namespace (e.g. `pages.base64.*`).
 *
 * Sidebar menus come from host DTOs (data-driven) and are not part of
 * the message catalog.
 */
import { pageMessages } from "./pages";
import common from "./common";

export default {
  shell: {
    searchPlaceholder: "Search tools",
    /**搜索框的无障碍标签（读屏软件念的） */
    searchAriaLabel: "Search the tool menu",
    /**页面渲染失败时的兜底文案（错误消息为空时） */
    unknownError: "Unknown error",
    searchEmpty: 'No tool matches "{keyword}"',
    /**Ctrl+F global menu search dialog */
    searchDialog: {
      placeholder: "Search menus, Enter to open",
      hint: "↑↓ to select · Enter to open · Esc to close",
    },
    hostConnected: "Host connected",
    hostDisconnected: "Host not connected",
    /**Opened directly in a browser: no desktop shell, not an error */
    browserMode: "Browser build",
    retryConnect: "Retry connection",
    favorite: {
      add: "Add to favorites",
      remove: "Remove favorite",
      dbUnavailable: "Favorites unavailable: database not configured",
      added: 'Favorited "{title}"',
      removed: 'Removed "{title}" from favorites',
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
      /**Home tab title (fixed text, not driven by route meta) */
      home: "Home",
      closeTip: "Close tab",
      /**Pin tab (tab pin icon + context menu) */
      pin: "Pin tab",
      unpin: "Unpin tab",
      /**Context menu items */
      ctxRefresh: "Refresh",
      ctxClose: "Close",
      ctxCloseOthers: "Close others",
      ctxCloseLeft: "Close to the left",
      ctxCloseRight: "Close to the right",
      ctxCloseAll: "Close all (keep home)",
      /**Confirm before close / refresh: the tab still has a running task */
      busyTitle: "Tasks are still running",
      busyLead: "These tabs still have running tasks:",
      busyTail: "Continuing stops those tasks and releases their resources immediately.",
      busyConfirm: "Stop and continue",
      busyCancel: "Cancel",
    },
    update: {
      /**Update notification (host auto-check hits and pushes update.available) */
      title: "New version v{version} available",
      action: "Open download page",
      ignore: "Later",
      /**「Update now」 in the notification: uses the in-app one-click updater */
      install: "Update now",
      installing: "Updating…",
      preparing: "Preparing the update package; the app will restart automatically…",
      progress: "Downloading update {percent}%…",
      installFailed: "Update failed: {msg}",
      page: "Release page",
    },
    routeError: {
      title: "Failed to load page",
      reload: "Reload",
      home: "Back to home",
    },
    nav: {
      /**Menu is empty (structure comes from frontend constants; kept as a safety net) */
      empty: "The menu is empty.",
      /**Clears the search keyword */
      clearSearch: "Clear search",
      /**Sidebar toggle label (tooltip + aria-label) */
      expand: "Expand the sidebar menu",
      collapse: "Collapse the sidebar menu",
      /**Menu display toggles: flat list / A-Z sort, state-aware labels */
      flatOff: "Flat view: list all tools without category groups",
      flatOn: "Flat view is on — click to restore category groups",
      sortOff: "Sort tools A-Z (current language)",
      sortOn: "Sorted by name — click to restore the default order",
      /**Group name that collects desktop-only tools when opened in a browser */
      desktopOnly: "Desktop only",
      /**Shown when a desktop-only item is clicked ({title} = tool name) */
      desktopOnlyTip: "{title} requires the desktop app — it cannot run in a browser",
    },
    /**
     * Capability-degradation notices for the browser build (no host).
     *
     * Says "how it differs from the desktop app", never "it failed" —
     *   degrading is the intended design (plan ).
     */
    web: {
      /**Saving falls back to a download without File System Access; {name} = file name */
      downloaded:
        "This browser cannot pick a save location, so the file went to your Downloads folder: {name}",
    },
    /**
     * Native shell text (WPF title-bar buttons / tray menu / status bar).
     *
     * Pushed to the host by the frontend (`shell.SetNativeText`) — the host
     *   only keeps a snapshot and owns no i18n resources of its own.
     */
    native: {
      maximize: "Maximize",
      restore: "Restore down",
      minimize: "Minimize",
      close: "Close",
      /**Status bar; the host replaces {time} */
      connected: "Connected to host · {time}",
      waitingHost: "Waiting for the frontend…",
      loading: "Loading the interface…",
      errorUiTitle: "Failed to load the interface",
      errorUiHint:
        "The interface (including the navigation menu) is rendered by WebView2 and needs it available. If it cannot be repaired, restart from the tray menu or contact the maintainer.",
      /**{seconds} is replaced by the host */
      errorUiTimeout:
        'WebView2 initialization timed out (over {seconds} seconds).\n\nA common cause is a restricted graphics environment (remote desktop / virtual machine / no GPU).\nTry running on a physical machine, or enable "Use hardware graphics adapters for all Remote Desktop Services sessions".',
      errorRetry: "Retry",
      errorRuntimeButton: "Get the WebView2 Runtime",
      errorNavigationTitle: "Failed to load the page",
      /**{status} is replaced by the host */
      errorNavigationDetail: "WebView2 navigation failed: {status}",
      errorBrowserTitle: "Browser process error",
      /**{kind} / {reason} are replaced by the host */
      errorBrowserDetail: "WebView2 process failure: {kind}\n{reason}",
      errorUnhandled: "An unhandled exception occurred:\n\n{detail}",
      trayShow: "Show main window",
      trayHide: "Hide to tray",
      trayExit: "Exit",
      trayBalloonTitle: "Still running in the background",
      trayBalloonBody:
        "Double-click the tray icon to restore the window; right-click to exit.",
      /**原生框选层提示 */
      appTitle: "Yuandl Developer Toolbox",
      appBrand: "Yuandl Toolbox",
      captureSelectHint: "Drag to select the screen area to record",
      recorderCaptureHint:
        "Hover a window to snap to it　·　drag inside the frame to move it, drag a handle to resize　·　double-click the red frame or click “Start” to begin　·　Esc / right-click to cancel",
      gifCaptureHint:
        "Hover a window to snap to it　·　Esc / right-click to cancel",
      screenCutSelectHint: "Drag to select the screen area to capture",
      screenCutCaptureHint:
        "Hover a window to snap to it　·　double-click the red frame or click “Done” on the toolbar　·　Esc / right-click to cancel",
      /**截图工具条的按钮（带 tooltip） */
      screenCutToolRect: "Rectangle",
      screenCutToolEllipse: "Ellipse",
      screenCutToolArrow: "Arrow",
      screenCutToolPen: "Pen",
      screenCutToolMosaic: "Mosaic",
      screenCutToolText: "Text",
      screenCutToolUndo: "Undo",
      screenCutToolSave: "Save",
      screenCutToolPin: "Pin",
      screenCutToolExit: "Exit",
      screenCutToolDone: "Done",
      /**原生工具条按钮 */
      recordStart: "Start recording",
      recordPause: "Pause",
      recordResume: "Resume",
      recordFinish: "Finish",
      recordCancel: "Cancel",
      recordAudio: "Record sound (before recording only)",
      recordCamera: "Overlay the camera (before recording only)",
      recordSaveAs: "Save as…",
      recordDragTip: "Drag to move the toolbar",
      gifStart: "Start recording",
      gifPause: "Pause",
      gifResume: "Resume",
      gifCancel: "Cancel",
      gifCancelTip:
        "Cancel and discard this recording (Esc / right-click works too)",
      gifFinish: "Finish",
      gifFinishTip: "Stop recording and save the GIF",
      gifSelectRegion: "Drag to select an area first",
      gifInfo: "{width} × {height} · {frames} frames",
      pinTopmost: "Always on top",
      pinUntopmost: "Cancel always on top",
      /**Desktop lyric window */
      musicNotPlaying: "Not playing",
      musicModeListLoop: "Repeat list",
      musicModeSingleLoop: "Repeat one",
      musicModeRandom: "Shuffle",
      musicModeSequential: "Play in order",
      lyricEmpty: "No lyrics",
      musicLyricToggle: "L",
    },
  },
  lang: {
    zhCN: "中文",
    enUS: "English",
    switch: "Language",
  },
  pages: {
    // 跨页面共享词条（宿主桥接错误等），不属于任何单一页面
    common: common.en,
    ...pageMessages.en,
  },
};

