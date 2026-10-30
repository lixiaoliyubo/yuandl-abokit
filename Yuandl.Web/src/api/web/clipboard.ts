import { hostApi } from '@/api/host'
import { isHostAvailable } from '@/api/web/fs'

/**
 * 剪贴板能力层（Web-First 方案 §6 第一批）
 * ----------------------------------------------------------------------------
 * 🔴 **在 WebView2 里一律宿主优先**，这是两次实测的结论，不要再"优化"成前端优先：
 *
 * | 操作 | 实测现象 |
 * | --- | --- |
 * | `navigator.clipboard.writeText` | 全新用户数据目录下调用会拉起 `edge://permission-request-dialog` 权限对话框（且 CDP 的 `Runtime.evaluate` 会挂起，等用户应答）；文档失焦时直接 `NotAllowedError` |
 * | `navigator.clipboard.readText` | 同上，权限种类为 `clipboard-read`，必然弹窗 |
 *
 * 桌面应用里"点一次复制弹一个系统权限框"是不可接受的，而宿主
 * `native.copyText` 用 Win32 剪贴板写入，零弹窗、失焦也可靠（内部还带占用重试）。
 * 所以此处的降级方向是「宿主优先、浏览器兜底」—— 浏览器兜底只服务于"没有宿主"的场景，
 * 桌面里永远走不到。
 *
 * 其它能力层模块（`fs` / `store`）同为此序，理由一致：WebView2 对
 * File System Access、持久化等同样会走权限策略。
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
