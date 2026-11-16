/**
 * 最近使用的工具 —— 首页「最近使用」区的数据源。
 *
 * 🔴 存 `localStorage` 而不是远程库：远程库禁 DDL（见项目约定），
 *    且「最近点过哪些页」属于**本机使用偏好**，不该跨设备同步。
 *    与远程桌面的收藏/最近是同一套做法。
 *
 * 🔴 记录点放在 `App.vue` 的路由监听里（那里已经筛掉了 404 与无法解析的路由），
 *    本模块只负责「读写 + 上限裁剪」，不做任何路由判断。
 */

import { ref } from "vue";

/** 局部存储键（v1：结构变更时递版本，旧键自然失效） */
const STORAGE_KEY = "yd.recentTools.v1";

/** 保留的最近条目上限（首页一行展示，超出从最旧裁掉） */
export const RECENT_TOOLS_LIMIT = 8;

/** 一条最近使用记录 */
export interface RecentToolEntry {
  /** 前端路由路径 */
  path: string;
  /** 最近一次打开的时间戳（毫秒） */
  at: number;
}

/**
 * 读取最近使用记录。
 *
 * 存储不可用 / JSON 损坏 / 结构不符时返回空数组 —— 首页绝不能因为读偏好失败而打不开。
 *
 * @returns 按时间**从新到旧**排序的记录
 */
export function loadRecentTools(): RecentToolEntry[] {
  try {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) {
      return [];
    }

    const parsed: unknown = JSON.parse(raw);
    if (!Array.isArray(parsed)) {
      return [];
    }

    return parsed
      .filter(
        (item): item is RecentToolEntry =>
          typeof item === "object" &&
          item !== null &&
          typeof (item as RecentToolEntry).path === "string" &&
          typeof (item as RecentToolEntry).at === "number",
      )
      .sort((a, b) => b.at - a.at)
      .slice(0, RECENT_TOOLS_LIMIT);
  } catch {
    return [];
  }
}

/** 首页「最近使用」用的响应式快照（跨页面共享，App.vue 记录后首页即时可见） */
export const recentTools = ref<RecentToolEntry[]>(loadRecentTools());

/** 落盘（失败静默：隐私模式 / 配额满不影响导航） */
function persist(entries: RecentToolEntry[]): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(entries));
  } catch {
    // 存储不可用：跳过
  }
}

/**
 * 记录一次页面访问（同路由只保留最新一条）。
 *
 * @param path 目标路由路径
 */
export function recordRecentTool(path: string): void {
  const next = [
    { path, at: Date.now() },
    ...recentTools.value.filter((item) => item.path !== path),
  ].slice(0, RECENT_TOOLS_LIMIT);

  recentTools.value = next;
  persist(next);
}

/** 清空最近使用记录 */
export function clearRecentTools(): void {
  recentTools.value = [];
  persist([]);
}
