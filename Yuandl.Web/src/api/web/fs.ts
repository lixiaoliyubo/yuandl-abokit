import { ElMessage } from 'element-plus'
import { isDomainAvailable } from '@/api/bridge'
import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import { hostApi } from '@/api/host'
import { translate } from '@/locales'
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

/** 扩展名 → MIME；表外一律按二进制流处理 */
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
// 拖拽投放：File 对象 → 可读引用
// ---------------------------------------------------------------------------

/**
 * 拖入的 `File` → 可读引用。
 *
 * 🔴 为什么不暴露 `File` 给页面：宿主与浏览器的读取口径要一致。
 *    宿主内 `File` 只是「路径的载体」—— 真正的读取走消息侧信道拿绝对路径，
 *    交给 C#（编码探测、大文件流式读、二进制 Base64 都在那边）；
 *    浏览器直开拿不到路径，就直接把 `File` 本身当数据源（`text()` / `arrayBuffer()`）。
 *    页面只拿到 {@link FsFileRef}，两种环境调用点完全相同。
 *
 * 拿不到路径（非宿主 / 运行时过旧 / 宿主应答超时）时**整体退回 `File` 来源**，
 * 不让「部分宿主 + 部分 File」的混合列表漏到调用方。
 */
export async function refsFromDrop(files: File[]): Promise<FsFileRef[]> {
  const list = files.filter((file): file is File => !!file)
  if (list.length === 0) {
    return []
  }

  if (isHostAvailable()) {
    const paths = await resolveDroppedFilePaths(list)
    if (paths.length === list.length) {
      return paths.map((path) => hostRef(path))
    }
  }

  return list.map((file) => webRef(file))
}

/** 读拖入文件为文本（宿主优先，浏览器 `File.text()` 降级）。 */
export async function readDroppedText(file: File): Promise<WebFileText> {
  const [ref] = await refsFromDrop([file])
  if (!ref) {
    throw new Error('没有可读取的文件')
  }
  return readText(ref)
}

/** 读拖入文件为 Base64（图片 / 二进制拖入场景）。 */
export async function readDroppedBase64(file: File): Promise<WebFileBase64> {
  const [ref] = await refsFromDrop([file])
  if (!ref) {
    throw new Error('没有可读取的文件')
  }
  return readBase64(ref)
}

/** 拖拽内容里是否含文件（透传，页面不必再从 `@/api/drop` 引）。 */
export { hasDropFiles, extractDropFiles }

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

// ---------------------------------------------------------------------------
// 目录：批量导出（QrBatchView 等「一次写一整个文件夹」的场景）
// ---------------------------------------------------------------------------

/** 已选目录引用：宿主绝对路径或浏览器目录句柄 */
export interface FsDirRef {
  /** 来源端：`host` = 宿主路径，`web` = 浏览器目录句柄 */
  readonly kind: 'host' | 'web';
  /** 宿主：绝对路径；浏览器：目录名（展示口径） */
  readonly path: string;
  /** 浏览器侧的目录句柄（宿主为空） */
  readonly handle?: FileSystemDirectoryHandle;
}

/** `pickFolder` 的结果 */
export interface WebFolderPickResult {
  canceled: boolean;
  /**
   * 选中的目录。
   *
   * 🔴 为 `null` 表示**当前环境没有目录选择器**（非 Chromium，或 `showDirectoryPicker` 被禁用），
   *    不是"用户取消" —— 调用方应改为打包下载（`canceled` 仍为 `false`）。
   */
  dir: FsDirRef | null;
}

/**
 * 弹「选择文件夹」（批量导出用）。
 *
 * 宿主侧走原生文件夹对话框（与 `hostApi.file.pickFolder` 一致）；
 * 浏览器侧走 `showDirectoryPicker`，不支持时返回 `dir: null` 让调用方降级。
 */
export async function pickFolder(options: FileDialogOptions = {}): Promise<WebFolderPickResult> {
  if (isHostAvailable()) {
    const picked = await hostApi.file.pickFolder(options)
    return {
      canceled: !picked.path,
      dir: picked.path ? { kind: 'host', path: picked.path } : null,
    }
  }

  if (!window.showDirectoryPicker) {
    return { canceled: false, dir: null }
  }

  try {
    const handle = await window.showDirectoryPicker({ mode: 'readwrite' })
    return { canceled: false, dir: { kind: 'web', path: handle.name, handle } }
  } catch (cause: unknown) {
    if (isAbortError(cause)) {
      return { canceled: true, dir: null }
    }
    throw cause
  }
}

/**
 * 往已选目录里写一个文件。
 *
 * @param dir {@link pickFolder} 的返回值（不能是 `null`）。
 * @param fileName 文件名（调用方保证已非法字符已替换）。
 * @param base64 文件内容的 Base64。
 * @returns 写入结果（`path` 是全路径或"目录名/文件名"）。
 */
export async function writeIntoFolder(
  dir: FsDirRef,
  fileName: string,
  base64: string,
): Promise<WebFileWritten> {
  if (dir.kind === 'host') {
    return hostApi.file.writeBase64(`${dir.path}\\${fileName}`, base64)
  }

  const bytes = Uint8Array.from(atob(base64), (ch) => ch.charCodeAt(0))
  const handle = await dir.handle?.getFileHandle(fileName, { create: true })
  if (!handle) {
    throw new Error(`目录句柄已失效: ${dir.path}`)
  }

  const writable = await handle.createWritable()
  await writable.write(bytes)
  await writable.close()
  return { path: `${dir.path}/${fileName}`, length: bytes.length }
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

/**
 * 本次会话是否已经提示过「保存退化为下载」。
 *
 * 🔴 只提示一次：批量导出（如九宫格一次写 9 张）会连续走 10 次兜底，
 *    每次都弹就会把界面刷满；文件去向讲清楚一遍即可。
 */
let downloadHintShown = false

/** 兜底下载的非阻塞提示：说明文件去了哪，避免用户以为「保存失败」。 */
function hintDownloadFallback(fileName: string): void {
  if (downloadHintShown) return
  downloadHintShown = true
  ElMessage.info(translate('shell.web.downloaded', { name: fileName }))
}

/** `<a download>` 触发浏览器下载（无 FSA 环境的最终兜底）。 */
export function downloadBlob(blob: Blob, fileName: string): void {
  const anchor = document.createElement('a')
  anchor.href = URL.createObjectURL(blob)
  anchor.download = fileName
  anchor.click()
  window.setTimeout(() => URL.revokeObjectURL(anchor.href), 10_000)
  hintDownloadFallback(fileName)
}

/** FSA 的用户取消以 `AbortError`（name === 'AbortError'）表达，不是失败。 */
function isAbortError(cause: unknown): boolean {
  return cause instanceof DOMException && cause.name === 'AbortError'
}
