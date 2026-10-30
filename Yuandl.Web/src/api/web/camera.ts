import { HostCallError, onHostEvent } from '@/api/bridge'
import { hostApi } from '@/api/host'
import { isHostAvailable } from '@/api/web/fs'
import { HostMessageNames } from '@/api/messages'
import type { BarcodeCameraFramePayload } from '@/types/host'

/**
 * 摄像头能力层（Web-First 方案 §6 第四批 · 二维码解耦）
 * ----------------------------------------------------------------------------
 * 二维码页的「识别」页签要用摄像头预览。宿主走 OpenCvSharp 的 `VideoCapture` 推帧，
 * 本层在无宿主时落到 `getUserMedia` + canvas 抽帧，**帧的回调形态完全一致**
 * （`{ base64, width, height }` 的 JPEG），页面不需要知道自己站在哪一侧。
 *
 * 🔴 **桌面端为什么仍然宿主优先**：WebView2 对 `getUserMedia` 会走
 *    `PermissionRequested` 弹权限框，而宿主对 OpenCV 直接开设备不弹 ——
 *    换成浏览器 API 在这个壳里是体验倒退（与剪贴板同一条结论，见 `web/clipboard.ts`）。
 *    本层的浏览器实现只为「没有宿主的环境」兜底，不是桌面主路径。
 *
 * 🔴 **抽帧频率对齐宿主**：宿主约 5 fps 推帧，这里同样按 200ms 抽一次 ——
 *    再快只是白烧 CPU（识别是用户手动点「解析」触发的，不是实时扫码）。
 */

/** 抽帧间隔（毫秒），与宿主的 5 fps 对齐 */
const FRAME_INTERVAL_MS = 200

/** 推给页面的 JPEG 质量（0~1）；0.72 在 640×480 下约 30KB/帧，预览足够 */
const FRAME_QUALITY = 0.72

/** 前端侧的帧订阅者 */
const frameListeners = new Set<(payload: BarcodeCameraFramePayload) => void>()

/** 当前打开的媒体流（浏览器路径用） */
let activeStream: MediaStream | null = null

/** 抽帧定时器 */
let frameTimer: number | null = null

/** 暂存帧的 video 元素（不挂到文档上，仅作 drawImage 的源） */
let frameSource: HTMLVideoElement | null = null

/** 每次 `cameraDevices()` 拿到的设备 id，按页面用的下标顺序对应 */
let deviceIds: string[] = []

/**
 * 枚举可用摄像头。
 *
 * @returns 设备名清单；**下标**才是页面实际使用的选择键（与宿主同约定）。
 *
 * 浏览器侧首次调用（未授权）时 `label` 是空串 —— 此时给「摄像头 N」的占位名，
 * 拿到授权后再点一次「刷新摄像头」就会显示真实设备名。
 */
export async function cameraDevices(): Promise<{ devices: string[] }> {
  if (isHostAvailable()) {
    return hostApi.camera.devices()
  }

  if (!navigator.mediaDevices?.enumerateDevices) {
    deviceIds = []
    return { devices: [] }
  }

  const all = await navigator.mediaDevices.enumerateDevices()
  const cameras = all.filter((device) => device.kind === 'videoinput')
  deviceIds = cameras.map((device) => device.deviceId)
  return {
    devices: cameras.map((device, index) => device.label || `Camera ${index + 1}`),
  }
}

/**
 * 把当前帧推给所有订阅者。
 *
 * @param source 正在播放的 video 元素。
 */
function pushFrame(source: HTMLVideoElement): void {
  const width = source.videoWidth
  const height = source.videoHeight
  if (width === 0 || height === 0) return

  const canvas = document.createElement('canvas')
  canvas.width = width
  canvas.height = height

  const ctx = canvas.getContext('2d')
  if (!ctx) return
  ctx.drawImage(source, 0, 0, width, height)

  const dataUrl = canvas.toDataURL('image/jpeg', FRAME_QUALITY)
  const base64 = dataUrl.slice(dataUrl.indexOf(',') + 1)
  const payload: BarcodeCameraFramePayload = { base64, width, height }
  frameListeners.forEach((listener) => listener(payload))
}

/**
 * 释放浏览器侧的采集资源（幂等）。
 */
function releaseCapture(): void {
  if (frameTimer !== null) {
    window.clearInterval(frameTimer)
    frameTimer = null
  }
  if (activeStream) {
    activeStream.getTracks().forEach((track) => track.stop())
    activeStream = null
  }
  if (frameSource) {
    frameSource.pause()
    frameSource.srcObject = null
    frameSource = null
  }
}

/**
 * 打开指定下标的摄像头并开始推帧。
 *
 * @param deviceIndex 设备下标（`cameraDevices()` 的返回顺序）。
 * @returns `started: true`。
 * @throws {HostCallError} `NoDeviceSelected` —— 没选设备（下标为负）；
 * @throws {HostCallError} `CameraUnavailable` —— 设备被占用 / 无权限 / 打不开。
 */
export async function cameraStart(deviceIndex: number): Promise<{ started: boolean }> {
  if (isHostAvailable()) {
    return hostApi.camera.start(deviceIndex)
  }

  if (deviceIndex < 0) {
    throw new HostCallError('NoDeviceSelected', '请选选择一个摄像头设备')
  }

  releaseCapture()

  const deviceId = deviceIds[deviceIndex]
  try {
    activeStream = await navigator.mediaDevices.getUserMedia({
      video: deviceId ? { deviceId: { exact: deviceId } } : true,
      audio: false,
    })
  } catch {
    throw new HostCallError('CameraUnavailable', '摄像头故障')
  }

  const video = document.createElement('video')
  video.srcObject = activeStream
  video.muted = true
  video.playsInline = true
  await video.play().catch(() => undefined)
  frameSource = video

  frameTimer = window.setInterval(() => {
    if (frameSource) pushFrame(frameSource)
  }, FRAME_INTERVAL_MS)

  return { started: true }
}

/**
 * 停止采集并释放设备。
 *
 * @returns `stopped` 表示本次是否真的停掉了一路流（幂等，没在跑时返回 `false`）。
 */
export async function cameraStop(): Promise<{ stopped: boolean }> {
  if (isHostAvailable()) {
    return hostApi.camera.stop()
  }

  const wasRunning = activeStream !== null
  releaseCapture()
  return { stopped: wasRunning }
}

/**
 * 订阅摄像头帧。
 *
 * @param handler 每帧回调。
 * @returns 取消订阅的函数。
 *
 * 宿主可用时直接转发宿主的 `barcode.camera.frame` 事件（行为与改造前一致）。
 */
export function onCameraFrame(
  handler: (payload: BarcodeCameraFramePayload) => void,
): () => void {
  if (isHostAvailable()) {
    return onHostEvent<BarcodeCameraFramePayload>(HostMessageNames.BarcodeCameraFrame, handler)
  }

  frameListeners.add(handler)
  return () => {
    frameListeners.delete(handler)
  }
}
