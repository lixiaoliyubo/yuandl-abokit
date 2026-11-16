// 【模块】Yuandl.Web/src/island/bridge.ts
// 【性质】灵动岛页面 ↔ C# 壳层的消息桥：收 island.state、发 island.cmd
// 【说明】岛是独立 WebView2 入口，不走主应用的 hostApi 域调用桥（那是主窗口 WebView2 的通道），
//        直接用 WebView2 原生消息（window.chrome.webview）。

import type { IslandState } from './types'

/** 是否运行在宿主 WebView2 里（false = 浏览器直接打开 island.html 调样式，走 mock 数据）。 */
export function isIslandHostAvailable(): boolean {
  return typeof window !== 'undefined' && 'chrome' in window && !!window.chrome?.webview
}

/**
 * 订阅 C# 推送的全量状态。
 *
 * @param callback 状态到达回调（每次都是完整快照）
 * @returns 退订函数
 */
export function onIslandState(callback: (state: IslandState) => void): () => void {
  /** 消息监听器：校验形状后把全量状态递给回调。 */
  const handler = (event: { data: unknown }): void => {
    const data = event.data as Partial<IslandState> | undefined
    if (data && typeof data.scene === 'string' && typeof data.expanded === 'boolean') {
      callback(data as IslandState)
    }
  }
  window.chrome?.webview?.addEventListener('message', handler)
  return () => window.chrome?.webview?.removeEventListener('message', handler)
}

/**
 * 向 C# 壳层发一条命令。
 *
 * @param action 命令动作（nav/music/pomodoro/recordStart/recordStop/pickColor/taskAction/openTool/brightness/anchor/dragStart/copyColor/collapse/activate/hold/setEnabled）
 * @param value 命令参数（可选）
 */
export function sendIslandCmd(action: string, value?: unknown): void {
  window.chrome?.webview?.postMessage({ name: 'island.cmd', action, value })
}

/** 浏览器调试用的 mock 状态（样式开发时在普通浏览器打开 island.html 可看）。 */
export const MOCK_STATE: IslandState = {
  scene: 'music',
  expanded: true,
  anchor: 'top',
  theme: 'light',
  brightness: 64,
  tools: [
    { name: 'JSON 格式化', group: '数据格式', route: '/dataformat/json' },
    { name: '二维码生成', group: 'utility', route: '/utility/qrcode' },
    { name: '番茄钟', group: 'time', route: '/time/pomodoro' },
    { name: '取色器', group: 'utility', route: '/utility/color-picker' },
  ],
  music: {
    active: false,
    playing: false,
    positionSeconds: 0,
    totalSeconds: 0,
    songName: '',
    author: '',
    lyricLine: '',
    hasLyric: false,
    coverImage: '',
  },
  pomodoro: null,
  record: { active: false, elapsedText: '00:00', detailText: '' },
  task: null,
  clipboard: null,
  color: null,
  status: {
    cpu: 12.3,
    memPercent: 61.4,
    memUsed: 17.5,
    net: '86 KB/s',
    netPercent: 4.2,
    optimize: null,
  },
}
