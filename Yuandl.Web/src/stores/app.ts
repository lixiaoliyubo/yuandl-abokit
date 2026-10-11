import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { hostApi, isHostAvailable } from '@/api/host'
import type { HostInfo } from '@/types/host'

/**
 * 应用级状态：宿主连接情况。
 *
 * 阶段 0/1 只需感知"是否在宿主中 / 能否 ping 通 / 宿主环境如何"，
 * 后续阶段再扩展（如原生事件订阅的集中管理）。
 */
export const useAppStore = defineStore('app', () => {
  const hostConnected = ref(false)
  const hostInfo = ref<HostInfo | null>(null)
  const lastPingAt = ref<string | null>(null)
  /** 最近一次 ping 的宿主应答文本（如 `pong: web-ready @ 17:40:01.123`） */
  const lastPingReply = ref<string | null>(null)
  const connectError = ref<string | null>(null)

  const webVersion = '0.1.0'

  /** 宿主对象是否已注入（不代表已握手成功） */
  const hostObjectPresent = computed(() => isHostAvailable())

  /** 与宿主握手：ping + 拉取宿主信息 */
  async function connectHost(): Promise<boolean> {
    connectError.value = null
    try {
      const pong = await hostApi.shell.ping('web-ready')
      lastPingReply.value = pong.reply
      hostInfo.value = await hostApi.shell.getHostInfo()
      lastPingAt.value = new Date().toISOString()
      hostConnected.value = true
      return true
    } catch (error: unknown) {
      hostConnected.value = false
      connectError.value = error instanceof Error ? error.message : String(error)
      return false
    }
  }

  return {
    hostConnected,
    hostObjectPresent,
    hostInfo,
    lastPingAt,
    lastPingReply,
    connectError,
    webVersion,
    connectHost,
  }
})
