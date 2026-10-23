/**
 * 多语言词条 —— 简体中文（默认语言）。
 *
 * 覆盖范围：shell 级 UI（页头 / 收藏 / 主题 / 标签页 / 状态）。
 * 侧边菜单来自宿主 DTO（数据驱动），属内容数据不在词条范围。
 * 各工具页面内部的文案随用随补（t('xxx') + 两个语言文件同步加键）。
 */
export default {
  shell: {
    searchPlaceholder: "搜索功能",
    searchEmpty: "没有匹配「{keyword}」的功能",
    hostConnected: "已连接宿主",
    hostDisconnected: "未连接宿主",
    retryConnect: "重试连接宿主",
    favorite: {
      add: "加入收藏",
      remove: "取消收藏",
      dbUnavailable: "收藏不可用：数据库未配置",
      added: "已收藏「{title}」",
      removed: "已取消收藏「{title}」",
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
      closeTip: "关闭标签页",
    },
    routeError: {
      title: "页面加载失败",
      reload: "重新加载",
      home: "返回概览",
    },
  },
  lang: {
    zhCN: "中文",
    enUS: "English",
  },
};
