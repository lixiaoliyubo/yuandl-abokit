import { defineStore } from 'pinia'
import { ref } from 'vue'
import { hostApi } from '@/api/host'
import type { NavGroupDto } from '@/types/host'

/**
 * 侧边导航数据。
 * ----------------------------------------------------------------------------
 * 🔴 **唯一数据源是宿主**（`Models/NavItem.cs`，经 `shell.GetNavigation` 下发）。
 * 前端**刻意不内嵌一份菜单常量** —— 那份常量会与宿主的热键注册、
 * `LegacyPageRoutes` 对账、"未迁移页不注册热键"逻辑各维护一遍，
 * 漏改的表现是"菜单点得到、热键没有"这类难查的不一致。
 *
 * 因此本 store 只做三件事：拉取、缓存、暴露 loading/error。
 * 失败时**不伪造菜单**（宁可显示空态提示），因为一份过期的假菜单比空菜单更危险。
 */

/**
 * 图标 → Segoe MDL2 Assets 字形字符。
 *
 * 🔴 兼容两种历史形态（实测宿主两处口径不一，必须都认）：
 *   ① **已解码的字形字符** —— `NavItem.Icon` 在 C# 源码里写的是 `"\uE80F"`，
 *      序列化后到达前端的就是那个**私有区（PUA, U+E000–F8FF）字符本身**，
 *      而不是 `"E80F"` 四个 ASCII 字符。对它 parseInt 会得 NaN。
 *   ② **十六进制码位串**（如 `"E80F"`）—— 文档注释（host.d.ts / NavigationTree.cs）
 *      承诺的形态，同样存在。
 *
 * 判据：单字符且落在 PUA 区 → 直接返回；否则按 hex 解析。
 * 解析失败返回空串（调用方渲染空白，比抛错安全）。
 */
export function glyphFromHex(icon: string): string {
  if (icon.length === 1) {
    const code = icon.codePointAt(0) ?? 0
    if (code >= 0xe000 && code <= 0xf8ff) {
      return icon
    }
  }
  const parsed = Number.parseInt(icon, 16)
  return Number.isFinite(parsed) ? String.fromCharCode(parsed) : ''
}

export const useNavStore = defineStore('nav', () => {
  /** 分组 → 子项；未加载完成时为空数组 */
  const groups = ref<NavGroupDto[]>([])
  /** 是否正在拉取 */
  const loading = ref(false)
  /** 拉取失败的原因；空串表示成功（或尚未尝试） */
  const error = ref('')

  /**
   * 从宿主拉取导航树。
   *
   * 幂等：已有数据且未显式要求刷新时直接返回，避免每个窗口挂载都打一次桥接。
   */
  async function load(force = false): Promise<void> {
    if (loading.value) {
      return
    }
    if (!force && groups.value.length > 0) {
      return
    }

    loading.value = true
    error.value = ''
    try {
      const result = await hostApi.shell.getNavigation()
      groups.value = result.groups
    } catch (e) {
      error.value = e instanceof Error ? e.message : String(e)
    } finally {
      loading.value = false
    }
  }

  return { groups, loading, error, load }
})
