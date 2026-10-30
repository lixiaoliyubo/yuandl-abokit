import { isDomainAvailable } from '@/api/bridge'
import { hostApi } from '@/api/host'
import type { FileDialogOptions } from '@/types/host'
import type { YdFilePickerAcceptType } from '@/types/fs-access'

/**
 * 文件 IO 能力层（Web-First 方案 §6 第一批）
 * ----------------------------------------------------------------------------
 * 把「挑文件 → 读」「挑位置 → 写」的宿主两步式调用原样镜像到浏览器：
 * 宿主可用走宿主（行为与今天完全一致）；否则走 File System Access API
 * （WebView2 需宿主放行一次 `COREWEBVIEW2_PERMISSION_KIND_FILE_READ_WRITE`），
 * 再不行（非 Chromium）走 `<input type="file">` / `<a download>` 兜底。
 *
 * 🔴 形态对齐：返回的 `FsFileRef.path` 在宿主侧是绝对路径、浏览器侧是文件名，
 *    页面里展示路径 / `split(/[\\/]/).pop()` 取文件名的代码**不用改**；
 *    调用点只把 `hostApi.file.*` 换成本模块同名方法。
 */

/** 已选文件引用：宿主路径或浏览器句柄 / File 对象的统一包装 */
export interface FsFileRef {
  /** 来源端：`host` = 宿主路径写入，`web` = 浏览器句柄 / 下载兜底 */
  readonly kind: 'host' | 'web';
  /** 宿主：绝对路径；浏览器：文件名（展示口径一致） */
  readonly path: string;
  /** 文件名（`path` 的最后一段，已算好，页面不必再 split） */
  readonly name: string;
}

/** `pickOpen` 的结果（对齐 `FilePickResult` 的判定方式） */
export interface WebOpenPickResult {
  canceled: boolean;
  items: FsFileRef[];
}

/** `pickSave` 的结果 */
export interface WebSavePickResult {
  canceled: boolean;
  /** 取消时为 `null` */
  item: FsFileRef | null;
}

/** 与宿主 `FileReadResult` 对齐的读取结果 */
export interface WebFileText {
  path: string;
  text: string;
  length: number;
  encoding: string;
}

/** 与宿主 `FileReadBase64Result` 对齐的读取结果 */
export interface WebFileBase64 {
  path: string;
  base64: string;
  length: number;
  mimeType: string;
}

/** 与宿主 `FileWriteResult` 对齐的写入结果 */
export interface WebFileWritten {
  path: string;
  length: number;
}

/** 宿主侧引用（内部） */
interface HostRef extends FsFileRef {
  readonly kind: 'host';
}

/** 浏览器侧引用（内部）：FSA 句柄或兜底 File */
interface WebRef extends FsFileRef {
  readonly kind: 'web';
  readonly handle?: FileSystemFileHandle;
  readonly file?: File;
  /** 兜底下载时的文件名（无句柄场景写盘用） */
  readonly suggestedName?: string;
}

/** 宿主是否可用（native 域存在即视同整套宿主可用） */
export function isHostAvailable(): boolean {
  return isDomainAvailable('native')
}

/** 当前环境是否支持 File System Access（WebView2 / Chromium 86+） */
export function supportsFileSystemAccess(): boolean {
  return typeof window.showOpenFilePicker === 'function' &&
    typeof window.showSaveFilePicker === 'function'
}

// ---------------------------------------------------------------------------
// Win32 过滤器串 → FSA types
// ---------------------------------------------------------------------------

/** 常见扩展名 → MIME（保存对话框的 accept 映射用；不在表内走 octet-stream） */
const MIME_BY_EXT: Record<string, string> = {
  json: 'application/json',
  xml: 'application/xml',
  txt: 'text/plain',
  md: 'text/markdown',
  csv: 'text/csv',
  yaml: 'text/yaml',
  yml: 'text/yaml',
  toml: 'text/plain',
  html: 'text/html',
  svg: 'image/svg+xml',
  png: 'image/png',
  jpg: 'image/jpeg',
  jpeg: 'image/jpeg',
  gif: 'image/gif',
  webp: 'image/webp',
  ico: 'image/x-icon',
  xlsx: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
  docx: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
  pdf: 'application/pdf',
  zip: 'application/zip',
}

function mimeOf(ext: string): string {
  return MIME_BY_EXT[ext.toLowerCase()] ?? 'application/octet-stream'
}

/**
 * Win32 过滤器串（`描述|*.a;*.b|描述|*.*`）→ FSA `types`。
 *
 * `*.*` / `*` 的「所有文件」项在 FSA 里没有对应物，直接丢弃
 * （FSA 默认自带 Accept-All 选项）。解析不出任何扩展名时返回 `undefined`
 * （FSA 允许省略 types = 接受任意文件）。
 */
export function parseWin32Filter(filter?: string): YdFilePickerAcceptType[] | undefined {
  if (!filter) return undefined
  const parts = filter.split('|')
  const types: YdFilePickerAcceptType[] = []

  for (let index = 0; index + 1 < parts.length; index += 2) {
    const description = parts[index]?.trim() || `File ${types.length + 1}`
    const extensions = new Set<string>()

    for (const pattern of (parts[index + 1] ?? '').split(';')) {
      const match = /^\*?\.(\w+)$/.exec(pattern.trim())
      if (match?.[1]) {
        extensions.add(match[1].toLowerCase())
      }
    }

    if (extensions.size > 0) {
      const accept: Record<string, string[]> = {}
      for (const ext of extensions) {
        const mime = mimeOf(ext)
        accept[mime] = [...(accept[mime] ?? []), `.${ext}`]
      }
      types.push({ description, accept })
    }
  }

  return types.length > 0 ? types : undefined
}

// ---------------------------------------------------------------------------
// 读：pickOpen + read*
// ---------------------------------------------------------------------------

/** hostRef 构造。 */
function hostRef(path: string): HostRef {
  return { kind: 'host', path, name: path.split(/[\\/]/).pop() ?? path }
}

/** webRef 构造。 */
function webRef(file: File, handle?: FileSystemFileHandle): WebRef {
  return { kind: 'web', path: file.name, name: file.name, file, handle }
}

/**
 * 弹「打开文件」。
 *
 * 宿主模态对话框没有超时（`NO_TIMEOUT`，理由见 `hostApi.file.pickOpen`）；
 * 浏览器侧 `showOpenFilePicker` 自带用户手势要求 —— 必须在点击事件链内调用。
 */
export async function pickOpen(options: FileDialogOptions = {}): Promise<WebOpenPickResult> {
  if (isHostAvailable()) {
    const picked = await hostApi.file.pickOpen(options)
    return { canceled: picked.canceled, items: picked.paths.map(hostRef) }
  }

  if (window.showOpenFilePicker) {
    try {
      const handles = await window.showOpenFilePicker({
        multiple: options.multiselect ?? false,
        types: parseWin32Filter(options.filter),
      })
      const items = await Promise.all(handles.map(async (handle) => webRef(await handle.getFile(), handle)))
      return { canceled: items.length === 0, items }
    } catch (cause: unknown) {
      if (isAbortError(cause)) {
        return { canceled: true, items: [] }
      }
      throw cause
    }
  }

  // 兜底：<input type="file">（返回 File 对象，后续 read* 走同一条路）
  const files = await pickViaInput(options)
  return { canceled: files.length === 0, items: files.map((file) => webRef(file)) }
}

/** `<input type="file">` 兜底选择。 */
function pickViaInput(options: FileDialogOptions): Promise<File[]> {
  return new Promise((resolve) => {
    const input = document.createElement('input')
    input.type = 'file'
    input.multiple = options.multiselect ?? false
    // Win32 过滤器串转 HTML accept（`*.a;*.b` → `.a,.b`）
    const accept = parseWin32Filter(options.filter)
      ?.flatMap((type) => Object.values(type.accept).flat())
      .join(',')
    if (accept) {
      input.accept = accept
    }
    input.style.display = 'none'
    document.body.appendChild(input)
    input.addEventListener('change', () => {
      resolve(Array.from(input.files ?? []))
      input.remove()
    })
    // 用户取消：change 不触发，focus 回来后清理
    window.addEventListener(
      'focus',
      () => window.setTimeout(() => {
        if (input.isConnected && (input.files?.length ?? 0) === 0) {
          resolve([])
          input.remove()
        }
      }, 300),
      { once: true },
    )
    input.click()
  })
}

/** 取 WebRef 的 File（宿主引用没有）。 */
async function fileOf(item: FsFileRef): Promise<File> {
  if (item instanceof Object && (item as WebRef).kind === 'web') {
    const web = item as WebRef
    if (web.file) return web.file
    if (web.handle) return web.handle.getFile()
  }
  throw new Error(`FsFileRef 已失效或类型不符: ${item.path}`)
}

/** 读文本。浏览器固定 UTF-8（宿主才有编码探测）。 */
export async function readText(item: FsFileRef): Promise<WebFileText> {
  if (item.kind === 'host') {
    const read = await hostApi.file.readText(item.path)
    return { path: read.path, text: read.text, length: read.length, encoding: read.encoding }
  }
  const file = await fileOf(item)
  return { path: item.path, text: await file.text(), length: file.size, encoding: 'utf-8' }
}

/** ArrayBuffer → Base64（分块 btoa，避免字符串长度上限）。 */
export function bytesToBase64(bytes: Uint8Array): string {
  let binary = ''
  const chunk = 0x8000
  for (let offset = 0; offset < bytes.length; offset += chunk) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + chunk))
  }
  return btoa(binary)
}

/** 读 Base64（二进制内容用；文本用 {@link readText}）。 */
export async function readBase64(item: FsFileRef): Promise<WebFileBase64> {
  if (item.kind === 'host') {
    return hostApi.file.readBase64(item.path)
  }
  const file = await fileOf(item)
  const base64 = bytesToBase64(new Uint8Array(await file.arrayBuffer()))
  return { path: item.path, base64, length: file.size, mimeType: file.type || 'application/octet-stream' }
}

/** 读原始字节（HexViewer / Hash 类页面的分块读取入口）。 */
export async function readBinary(item: FsFileRef): Promise<Uint8Array> {
  if (item.kind === 'host') {
    const read = await hostApi.file.readBase64(item.path)
    return Uint8Array.from(atob(read.base64), (ch) => ch.charCodeAt(0))
  }
  return new Uint8Array(await (await fileOf(item)).arrayBuffer())
}

// ---------------------------------------------------------------------------
// 写：pickSave + write*
// ---------------------------------------------------------------------------

/**
 * 弹「另存为」。返回的 `item` 传给 {@link writeText} / {@link writeBase64} / {@link writeBinary}。
 *
 * 浏览器无 FSA 时返回**只含文件名**的引用（`handle` 为空），
 * write* 会退化为 `<a download>` —— 与宿主「选位置落盘」的差异是
 * 文件落在浏览器下载目录，方案 §7 的既定降级。
 */
export async function pickSave(options: FileDialogOptions = {}): Promise<WebSavePickResult> {
  if (isHostAvailable()) {
    const picked = await hostApi.file.pickSave(options)
    return {
      canceled: picked.canceled,
      item: picked.path ? hostRef(picked.path) : null,
    }
  }

  if (window.showSaveFilePicker) {
    try {
      const handle = await window.showSaveFilePicker({
        suggestedName: options.fileName,
        types: parseWin32Filter(options.filter),
      })
      const saved: WebRef = { kind: 'web', path: handle.name, name: handle.name, handle };
      return { canceled: false, item: saved }
    } catch (cause: unknown) {
      if (isAbortError(cause)) {
        return { canceled: true, item: null }
      }
      throw cause
    }
  }

  const name = options.fileName || 'download'
  const fallback: WebRef = { kind: 'web', path: name, name, suggestedName: name };
  return { canceled: false, item: fallback }
}

/** 取写入目标句柄；无句柄（兜底场景）返回 `null`，由调用方走下载。 */
async function writableOf(item: FsFileRef): Promise<FileSystemWritableFileStream | null> {
  const web = item as WebRef
  return web.kind === 'web' && web.handle ? web.handle.createWritable() : null
}

/** 写文本。 */
export async function writeText(item: FsFileRef, content: string): Promise<WebFileWritten> {
  if (item.kind === 'host') {
    return hostApi.file.writeText(item.path, content)
  }

  const writable = await writableOf(item)
  if (writable) {
    await writable.write(new Blob([content]))
    await writable.close()
    return { path: item.path, length: new Blob([content]).size }
  }

  downloadBlob(new Blob([content], { type: 'text/plain;charset=utf-8' }), (item as WebRef).suggestedName ?? item.name)
  return { path: item.path, length: new Blob([content]).size }
}

/** 写 Base64（二进制；与 `hostApi.file.writeBase64` 的入参口径一致）。 */
export async function writeBase64(item: FsFileRef, base64: string): Promise<WebFileWritten> {
  if (item.kind === 'host') {
    return hostApi.file.writeBase64(item.path, base64)
  }

  const bytes = Uint8Array.from(atob(base64), (ch) => ch.charCodeAt(0))
  const writable = await writableOf(item)
  if (writable) {
    await writable.write(bytes)
    await writable.close()
    return { path: item.path, length: bytes.length }
  }

  downloadBlob(new Blob([bytes]), (item as WebRef).suggestedName ?? item.name)
  return { path: item.path, length: bytes.length }
}

/** 写原始字节。 */
export async function writeBinary(item: FsFileRef, bytes: Uint8Array): Promise<WebFileWritten> {
  return writeBase64(item, bytesToBase64(bytes))
}

/** `<a download>` 触发浏览器下载（无 FSA 环境的最终兜底）。 */
export function downloadBlob(blob: Blob, fileName: string): void {
  const anchor = document.createElement('a')
  anchor.href = URL.createObjectURL(blob)
  anchor.download = fileName
  anchor.click()
  window.setTimeout(() => URL.revokeObjectURL(anchor.href), 10_000)
}

/** FSA 的用户取消以 `AbortError`（name === 'AbortError'）表达，不是失败。 */
function isAbortError(cause: unknown): boolean {
  return cause instanceof DOMException && cause.name === 'AbortError'
}
