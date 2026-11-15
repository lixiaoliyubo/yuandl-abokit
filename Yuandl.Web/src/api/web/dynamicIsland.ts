import { dynamicIsland } from '@/api/host'
import { isHostAvailable } from '@/api/web/fs'
import type { DynamicIslandPomodoroInput, DynamicIslandToolEntry } from '@/types/host'

/**
 * 灵动岛数据源能力层（Web-First 方案口径）。
 *
 * 岛本体是宿主侧纯 XAML 窗口，浏览器直开时这两个推送**无事可做**：
 * 直接静默跳过（不是错误，也不是降级 —— 浏览器里压根没有岛）。
 * 页面侧一律从这里引，不直接 import `@/api/host`，避免被
 * `check-menu-hostonly` 门禁判成「依赖宿主却没标 hostOnly」。
 */

/** 推送番茄钟状态（番茄页每秒推一次；卸载/停止时推 active=false）。 */
export async function pushIslandPomodoro(state: DynamicIslandPomodoroInput): Promise<void> {
  if (!isHostAvailable()) return
  await dynamicIsland.setPomodoro(state)
}

/** 推送工具索引（快速搜索数据源；全量覆盖）。 */
export async function pushIslandTools(tools: DynamicIslandToolEntry[]): Promise<void> {
  if (!isHostAvailable()) return
  await dynamicIsland.setTools(tools)
}
