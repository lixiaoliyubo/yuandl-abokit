import { hostApi } from '@/api/host'
import { isHostAvailable } from '@/api/web/fs'

/**
 * 剪贴板能力层（Web-First 方案 §6 第一批）
 * ----------------------------------------------------------------------------
 * 宿主可用走宿主（桌面内行为与今天完全一致、无权限弹窗），否则
 * `navigator.clipboard`（安全上下文；读取类操作浏览器会请求权限）。
 *
 * 🔴 顺序是「宿主优先、浏览器兜底」而不是反过来：`navigator.clipboard.readText`
 *    在 WebView2 里可能弹权限提示，桌面应用没有任何一处希望看到它。
 */

/** 写文本。 */
export async function copyText(text: string): Promise<void> {
  if (isHostAvailable()) {
    await hostApi.native.copyText(text)
    return
  }
  await navigator.clipboard.writeText(text)
}

/** 读文本。 */
export async function readClipboardText(): Promise<string> {
  if (isHostAvailable()) {
    return (await hostApi.native.readClipboardText()).text
  }
  return navigator.clipboard.readText()
}

/** 读图片：PNG Base64（不含 `data:` 前缀）；无图片时 `null`。 */
export async function readClipboardImage(): Promise<{ base64: string; mimeType: string } | null> {
  if (isHostAvailable()) {
    const result = await hostApi.native.readClipboardImage()
    return result.base64 ? { base64: result.base64, mimeType: 'image/png' } : null
  }

  const items = await navigator.clipboard.read().catch(() => [])
  for (const item of items) {
    const type = item.types.find((t) => t.startsWith('image/'))
    if (!type) continue
    const blob = await item.getType(type)
    return { base64: blobToBase64(await blob.arrayBuffer()), mimeType: type }
  }
  return null
}

/** 写图片（PNG Base64，与宿主 `writeClipboardImage` 入参口径一致）。 */
export async function writeClipboardImage(base64: string, mimeType = 'image/png'): Promise<void> {
  if (isHostAvailable()) {
    await hostApi.native.writeClipboardImage(base64)
    return
  }

  const bytes = Uint8Array.from(atob(base64), (ch) => ch.charCodeAt(0))
  await navigator.clipboard.write([new ClipboardItem({ [mimeType]: new Blob([bytes], { type: mimeType }) })])
}

/** ArrayBuffer → Base64（与 `fs.bytesToBase64` 同算法；独立实现避免模块环）。 */
function blobToBase64(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer)
  let binary = ''
  const chunk = 0x8000
  for (let offset = 0; offset < bytes.length; offset += chunk) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + chunk))
  }
  return btoa(binary)
}
