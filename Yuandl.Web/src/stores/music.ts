import { defineStore } from 'pinia'
import { ref } from 'vue'
import type { MusicCloudSongPayload } from '@/api/messages'

/**
 * 音乐播放器页面级状态（跨路由存活）。
 * ----------------------------------------------------------------------------
 * 🔴 **为什么需要这个 store**（用户 2026-10-12 反馈："搜索了云音乐，切到别的页面再切回来被初始化了"）：
 * `MusicView` 没挂 `keep-alive`（**不能挂** —— 离开页面时宿主靠 `pageUnmounted` 决定是否弹小窗口），
 * 所以路由一切走组件就 `unmount`，写在组件里的 `ref` 全丢。把"用户看得见的数据"
 * 提到 store（模块级、随应用存活）后，切回来仍是刚才那批搜索结果。
 * ----------------------------------------------------------------------------
 * 🔴 **只放"数据"，不放"忙碌态"**：`cloudLoading` / `cloudBusyIndex` / `cloudAllBusy` 这类
 * 一次性交互状态留在组件里 —— 切回来时不可能还有旧请求的 UI 在转圈，
 * 存进 store 反而会把新组件的整列按钮锁死（残留的 busyIndex 无人清）。
 * ----------------------------------------------------------------------------
 * 🔴 播放引擎 / 队列 / 播放模式 / 播放态**都不在这里**：那些是宿主的（`MusicPlayerSession`），
 * 前端只是"第四个视图"。本 store 只承载**纯前端**的视图状态。
 */

export const useMusicStore = defineStore('music', () => {
  /**
   * 左侧菜单当前项（`MusicView.menus` 的 id）。
   *
   * 进 store 的理由与云搜索一致：用户在「云音乐」里搜完歌，去设置页改个接口地址再回来，
   * 不该被弹回「全部歌曲」。
   */
  const activeMenu = ref(1)

  /* ---------- 云音乐（在线搜索面板） ---------- */

  /** 是否已配置接口地址（未配置时右侧整块换成引导态）。 */
  const cloudConfigured = ref(false)

  /** 已生效的接口地址（仅用于副标题展示）。 */
  const cloudBaseUrl = ref('')

  /** 搜索框里的关键字（**用户正在编辑**的，与"已搜过的"不同）。 */
  const cloudKeyword = ref('')

  /** 当前这页搜索结果。 */
  const cloudSongs = ref<MusicCloudSongPayload[]>([])

  /** 已搜过的关键字：空串 = 还没搜过（用来区分"没搜"与"搜了没结果"）。 */
  const cloudSearchedKeyword = ref('')

  /** 搜索失败原因（只在搜索失败时渲染成告警条）。 */
  const cloudSearchError = ref('')

  /** 当前页码 / 总页数（服务端固定每页 10 条，翻页只能靠 page）。 */
  const cloudPage = ref(1)
  const cloudTotalPages = ref(1)

  return {
    activeMenu,
    cloudConfigured,
    cloudBaseUrl,
    cloudKeyword,
    cloudSongs,
    cloudSearchedKeyword,
    cloudSearchError,
    cloudPage,
    cloudTotalPages,
  }
})
