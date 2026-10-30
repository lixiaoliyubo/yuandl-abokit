/**
 * 多语言词条 —— 简体中文（默认语言）。
 *
 * 覆盖范围：shell 级 UI（页头 / 收藏 / 主题 / 标签页 / 状态）+
 *          各页面的独立词条表（见 ./pages/）。
 *
 * 🔴 页面词条放在 `./pages/<page>.ts`，每个文件导出 `{ zh, en }` 一对 ——
 *    两种语言在同一文件里对照，改的时候不可能漏改一边。
 *    `index.ts` 负责合并进 vue-i18n 消息树，挂到页面自己的命名空间下
 *    （如 `pages.base64.*`）。
 *
 * 侧边菜单的**结构**来自前端常量（`src/navigation/menu.ts`），
 * **标题**走 `pages.routeTitles`（分组用 `routeTitles.group.<groupKey>`）。
 */
import { pageMessages } from "./pages";
import common from "./common";

export default {
  shell: {
    searchPlaceholder: "搜索功能",
    /** 搜索框的无障碍标签（读屏软件念的） */
    searchAriaLabel: "搜索功能菜单",
    /** 页面渲染失败时的兜底文案（错误消息为空时） */
    unknownError: "未知错误",
    searchEmpty: "没有匹配「{keyword}」的功能",
    /** Ctrl+F 全局菜单搜索弹窗 */
    searchDialog: {
      placeholder: "搜索菜单，Enter 打开",
      hint: "↑↓ 选择 · Enter 打开 · Esc 关闭",
    },
    hostConnected: "已连接宿主",
    hostDisconnected: "未连接宿主",
    /** 浏览器直开：不是故障，只是没有桌面壳 */
    browserMode: "浏览器版",
    retryConnect: "重试连接宿主",
    favorite: {
      add: "加入收藏",
      remove: "取消收藏",
      dbUnavailable: "收藏不可用：数据库未配置",
      added: "已收藏「{title}」",
      removed: "已取消「{title}」",
    },
    theme: {
      title: "主题",
      light: "浅色",
      lightHint: "明亮环境",
      dark: "深色",
      darkHint: "默认，与原工具箱一致",
      custom: "青灰夜景",
      customHint: "偏青暗色",
      jinqiu: "金秋龙狮",
      jinqiuHint: "靛青主色 + 秋金点缀",
    },
    tabs: {
      /** 首页常驻标签页的标题（不随路由 meta 走，固定文案） */
      home: "首页",
      closeTip: "关闭标签页",
      /** 钉住标签（tab 图钉 + 右键菜单，2026-10-30） */
      pin: "钉住标签页",
      unpin: "取消钉住",
      /** 右键菜单六项 */
      ctxRefresh: "刷新",
      ctxClose: "关闭",
      ctxCloseOthers: "关闭其它",
      ctxCloseLeft: "关闭左侧",
      ctxCloseRight: "关闭右侧",
      ctxCloseAll: "全部关闭（除首页）",
      /** 关闭 / 刷新前确认：该页还有任务在跑（2026-10-30） */
      busyTitle: "有任务正在运行",
      busyLead: "以下页面还有正在运行的任务：",
      busyTail: "继续将立即停止这些任务并释放资源。",
      busyConfirm: "停止并继续",
      busyCancel: "取消",
    },
    update: {
      /** 更新通知（宿主自动检查命中后回推 update.available） */
      title: "发现新版本 v{version}",
      action: "前往下载",
      ignore: "下次再说",
    },
    routeError: {
      title: "页面加载失败",
      reload: "重新加载",
      home: "返回概览",
    },
    nav: {
      /** 菜单为空（结构来自前端常量，正常不会出现；保留以防常量被清空） */
      empty: "菜单为空。",
      /** 搜索无结果时清空输入 */
      clearSearch: "清空搜索",
      /** 侧栏折叠按钮的语义标签（tooltip + aria-label） */
      expand: "展开侧边菜单",
      collapse: "收起侧边菜单",
      /** 菜单显示开关（2026-10-30）：平铺 / A-Z 排序，文案区分开关状态 */
      flatOff: "平铺显示：不按分类，直接列出全部一级工具",
      flatOn: "已平铺显示，点按恢复分类分组",
      sortOff: "按名称 A-Z 排序（当前语言）",
      sortOn: "已按名称排序，点按恢复默认顺序",
      /** 浏览器直开时，桌面专属工具折叠成的分组名 */
      desktopOnly: "桌面专属",
      /** 点击桌面专属项时的提示（{title} = 工具名） */
      desktopOnlyTip: "「{title}」需要桌面版才能运行，浏览器里点不开",
    },
    /** 桌面右键菜单（自绘，替掉 WebView2 的浏览器菜单） */
    contextMenu: {
      cut: "剪切",
      copy: "复制",
      paste: "粘贴",
      selectAll: "全选",
      reload: "刷新页面",
      /** 与浏览器原生右键同措辞（Chrome 的「检查」），动作 = 打开 DevTools */
      devtools: "检查",
      /** 在只读位置点了「粘贴」时的提示 */
      notEditable: "这里不是可输入的位置，无法粘贴",
    },
    /**
     * 浏览器直开（无宿主）时的能力降级提示。
     *
     * 🔴 只说明「和桌面版有什么不同」，不说「失败」——降级是既定设计（方案 §7）。
     */
    web: {
      /** 无 File System Access 时保存退化为下载；{name} = 文件名 */
      downloaded: "当前浏览器不支持选择保存位置，文件已存到默认下载目录：{name}",
    },
    /**
     * 原生壳文案（WPF 标题栏按钮 / 托盘菜单 / 状态栏）。
     *
     * 🔴 这些文本**由前端推送**给宿主（`shell.SetNativeText`），
     *    宿主只保存快照——它不维护独立的 i18n 资源，避免两套词条漂移。
     */
    native: {
      maximize: "最大化",
      restore: "向下还原",
      minimize: "最小化",
      close: "关闭",
      /** 状态栏；{time} 由宿主替换成实际时间 */
      connected: "已连接前端 · {time}",
      /** 前端尚未就绪时的状态栏 */
      waitingHost: "等待前端就绪…",
      /** 骨架屏加载提示 */
      loading: "正在加载界面…",
      /** 兜底错误面板 */
      errorUiTitle: "界面加载失败",
      errorUiHint:
        "界面（含导航菜单）由 WebView2 承载，需要它可用。若无法修复，可尝试用托盘菜单重启或联系维护者。",
      /** {seconds} 由宿主替换 */
      errorUiTimeout:
        "WebView2 控件初始化超时（超过 {seconds} 秒）。\n\n常见原因是图形环境受限（远程桌面 / 虚拟机 / 无 GPU）。\n可尝试：在物理机上运行，或在远程桌面会话中启用「将硬件图形适配器应用于所有远程桌面服务会话」。",
      errorRetry: "重试",
      errorRuntimeButton: "获取 WebView2 运行时",
      errorNavigationTitle: "页面加载失败",
      /** {status} 由宿主替换成 WebErrorStatus */
      errorNavigationDetail: "WebView2 导航失败：{status}",
      errorBrowserTitle: "浏览器进程异常",
      /** {kind} / {reason} 由宿主替换 */
      errorBrowserDetail: "WebView2 进程失败：{kind}\n{reason}",
      /** 未处理异常对话框；{detail} 由宿主替换 */
      errorUnhandled: "发生未处理的异常：\n\n{detail}",
      trayShow: "显示主窗口",
      trayHide: "隐藏到托盘",
      trayExit: "退出",
      trayBalloonTitle: "仍在后台运行",
      trayBalloonBody: "双击托盘图标可恢复窗口，右键可选择退出。",
      /** 原生框选层提示 */
      appTitle: "Yuandl 开发者工具箱",
      appBrand: "Yuandl 工具箱",
      captureSelectHint: "拖拽框选要录制的屏幕区域",
      recorderCaptureHint:
        "把光标停在某个窗口上可直接框住它　·　双击红框或点「开始」开录　·　Esc / 右键取消",
      gifCaptureHint: "把光标停在某个窗口上可直接框住它　·　Esc / 右键取消",
      screenCutSelectHint: "拖拽框选要截取的屏幕区域",
      screenCutCaptureHint:
        "把光标停在某个窗口上可直接框住它　·　双击红框或点工具条「完成」　·　Esc / 右键取消",
      /** 截图工具条的按钮（带 tooltip） */
      screenCutToolRect: "矩形",
      screenCutToolEllipse: "椭圆",
      screenCutToolArrow: "箭头",
      screenCutToolPen: "画笔",
      screenCutToolMosaic: "马赛克",
      screenCutToolText: "文本",
      screenCutToolUndo: "撤销",
      screenCutToolSave: "保存",
      screenCutToolPin: "钉图",
      screenCutToolExit: "退出",
      screenCutToolDone: "完成",
      /** 原生工具条按钮 */
      recordStart: "开始录制",
      recordPause: "暂停",
      recordResume: "继续",
      recordFinish: "完成",
      recordCancel: "取消",
      gifStart: "开始录制",
      gifPause: "暂停",
      gifResume: "继续",
      gifCancel: "取消",
      gifCancelTip: "取消并丢弃本次录制（Esc / 右键同样生效）",
      gifFinish: "完成",
      gifFinishTip: "结束录制并保存 GIF",
      /** GIF 工具条：还没框选时的提示 */
      gifSelectRegion: "请先框选区域",
      /** GIF 工具条：区域与帧数；{width} / {height} / {frames} 由宿主替换 */
      gifInfo: "{width} × {height} · {frames} 帧",
      pinTopmost: "置顶",
      pinUntopmost: "取消置顶",
      /** 音乐迷你窗 / 歌词窗 */
      musicNotPlaying: "未在播放",
      musicModeListLoop: "列表循环",
      musicModeSingleLoop: "单曲循环",
      musicModeRandom: "随机循环",
      musicModeSequential: "顺序循环",
      lyricEmpty: "暂无歌词",
      musicLyricToggle: "词",
    },
  },
  lang: {
    zhCN: "中文",
    enUS: "English",
    /** 语言切换按钮的 title / aria-label */
    switch: "语言",
  },
  pages: {
    // 🔴 跨页面共享词条（宿主桥接错误等），不属于任何单一页面
    common: common.zh,
    ...pageMessages.zh,
  },
};

