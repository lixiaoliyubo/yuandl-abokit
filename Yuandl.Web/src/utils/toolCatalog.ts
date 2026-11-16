/**
 * 工具目录 —— 首页「搜索 / 分类浏览」的**唯一数据源**。
 *
 * 🔴 为什么不复用 `NavigationCard` 表：那是**收藏**（用户主动固定的少数几页），
 *    首页要能搜索与浏览**全部**工具，两者语义不同。
 *    目录直接由 `@/navigation/menu`（侧栏结构唯一权威）派生：
 *    分类 = 菜单分组、工具 = 菜单项、图标 = 菜单码位、标题 = `pages.routeTitles.<titleKey>`、
 *    描述 = `pages.homeCardDesc.<titleKey>`，与侧栏逐项一致，不会出现双源漂移。
 */

import type { Router } from "vue-router";
import { menuGroups } from "@/navigation/menu";

/** 目录里的一个工具（= 一个可打开的页面） */
export interface ToolEntry {
  /** 前端路由路径，如 `/encoding/base64` */
  route: string;
  /** 所属分组标识（`menuGroups[].groupKey`） */
  groupKey: string;
  /** Segoe MDL2 字形码位（十六进制串），取自菜单常量 */
  icon: string;
  /** 标题词条 key（`pages.routeTitles.<titleKey>`） */
  titleKey: string;
  /** 描述词条 key（`pages.homeCardDesc.<titleKey>`），缺词条时由调用方判空 */
  descKey: string;
}

/** 目录里的一个分类（= 一个菜单分组） */
export interface ToolGroup {
  /** 分组标识 */
  groupKey: string;
  /** 分组标题词条 key（`pages.routeTitles.group.<groupKey>`） */
  titleKey: string;
  /** 分组图标码位 */
  icon: string;
  /** 组内工具（顺序即菜单顺序） */
  items: ToolEntry[];
}

/**
 * 由菜单常量构建工具目录。
 *
 * @param router 用于读取路由 `meta.titleKey`（标题/描述词条都由它派生）
 * @param includeHostOnly 是否收录「桌面专属」工具（浏览器直开时收进来点不开，故排除）
 * @returns 只含**至少一个可用工具**的分组；无 `titleKey` 的路由会被跳过
 */
export function buildToolCatalog(
  router: Router,
  includeHostOnly: boolean,
): ToolGroup[] {
  const groups: ToolGroup[] = [];

  for (const group of menuGroups) {
    const items: ToolEntry[] = [];

    for (const item of group.items) {
      if (!includeHostOnly && item.hostOnly) {
        continue;
      }

      const resolved = router.resolve(item.route);
      const titleKey =
        typeof resolved.meta?.titleKey === "string"
          ? resolved.meta.titleKey
          : "";

      // 没有 titleKey 的路由无法取标题/描述，进目录只会显示成路径串，直接跳过
      if (!titleKey) {
        continue;
      }

      items.push({
        route: item.route,
        groupKey: group.groupKey,
        icon: item.icon,
        titleKey: `pages.routeTitles.${titleKey}`,
        descKey: `pages.homeCardDesc.${titleKey}`,
      });
    }

    if (items.length === 0) {
      continue;
    }

    groups.push({
      groupKey: group.groupKey,
      titleKey: `pages.routeTitles.group.${group.groupKey}`,
      icon: group.icon,
      items,
    });
  }

  return groups;
}
