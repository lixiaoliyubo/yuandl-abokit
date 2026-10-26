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
 * 侧边菜单来自宿主 DTO（数据驱动），属内容数据不在词条范围。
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
    hostConnected: "已连接宿主",
    hostDisconnected: "未连接宿主",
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
    },
    routeError: {
      title: "页面加载失败",
      reload: "重新加载",
      home: "返回概览",
    },
    nav: {
      /** 菜单加载中 */
      loading: "正在加载菜单…",
      /** 菜单加载失败（el-alert 的 title） */
      loadFailed: "菜单加载失败",
      /** 宿主没返回任何导航项 */
      empty: "菜单为空 —— 宿主未返回任何导航项。",
      /** 搜索无结果时清空输入 */
      clearSearch: "清空搜索",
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
