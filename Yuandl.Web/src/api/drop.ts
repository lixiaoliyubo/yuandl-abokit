import { getWebView, onHostEvent } from '@/api/bridge'
import { HostMessageNames, type DropPathsResolvedPayload } from '@/api/messages'

/**
 * 拖拽投放文件
 * ----------------------------------------------------------------------------
 * 把「拖进页面的文件」变成**绝对路径**。
 *
 * **为什么必须绕宿主**：WebView2 里 `DataTransferItem.getAsFileSystemHandle()`
 * 与 `webkitGetAsEntry()` 都不可用，前端只能拿到 `File` 对象本身（要读内容还得
 * 经 `FileReader` 走一趟内存）。而本应用大量页面真正需要的是「路径」——
 * 交给 C# 侧读文件、定位、取属性、做磁盘 IO。WebView2 提供的唯一官方通道是
 * 消息侧信道：`chrome.webview.postMessageWithAdditionalObjects(envelope, files)`，
 * 宿主在 `AdditionalObjects` 里拿到 `CoreWebView2File.Path`（见
 * `Bridge/HostEventHub.cs` / `MainWindow.HandleDropPathsRequest`）。
 *
 * 这里把该通道包装成一次 `await`：发请求 → 等宿主回推 → 按 `requestId` 配对。
 * 拿不到路径时**返回空数组**而非抛异常 —— 调用方据此降级提示。
 */

/** 等待宿主应答的超时（毫秒）。取不到路径时宁可早返回让调用方降级，也不挂住界面。 */
const DROP_RESOLVE_TIMEOUT_MS = 5_000

/** 未决请求表：`requestId` → resolve。页面可能连续拖两次，故按 ID 配对而非单槽位。 */
const pending = new Map<string, (paths: string[]) => void>()

let resolverInstalled = false
let requestSeq = 0

/** 确保 Resolver 已安装。 */
function ensureResolverInstalled(): void {
  if (resolverInstalled) {
    return
  }
  resolverInstalled = true

  onHostEvent<DropPathsResolvedPayload>(HostMessageNames.DropPathsResolved, (payload) => {
    if (!payload || typeof payload.requestId !== 'string') {
      return
    }
    const resolve = pending.get(payload.requestId)
    if (!resolve) {
      return
    }
    pending.delete(payload.requestId)
    resolve(Array.isArray(payload.paths) ? payload.paths : [])
  })
}

/**
 * 从拖拽事件中取出文件列表。
 *
 * `dataTransfer.files` **只在 `drop` 事件上有值**；`dragover` / `dragenter` 阶段
 * 一律为空，判「拖的是不是文件」要用 {@link hasDropFiles}。
 */
export function extractDropFiles(event: DragEvent): File[] {
  const transfer = event.dataTransfer
  if (!transfer) {
    return []
  }
  return Array.from(transfer.files ?? [])
}

/**
 * 拖拽内容里是否含文件（用于决定要不要显示「可投放」高亮）。
 *
 * 拖选文本、拖 DOM 元素时 `types` 里没有 `Files`，此时应保持原有观感、不亮投放区。
 */
export function hasDropFiles(event: DragEvent): boolean {
  const types = event.dataTransfer?.types
  return !!types && Array.prototype.indexOf.call(types, 'Files') >= 0
}

/**
 * 把拖入的 `File` 对象解析为绝对路径。
 *
 * @returns 宿主返回的绝对路径；**拿不到时为空数组**（不在宿主中、运行时过旧、
 *          宿主应答超时、或拖的根本不是文件）。
 */
export async function resolveDroppedFilePaths(files: File[]): Promise<string[]> {
  if (!files.length) {
    return []
  }

  const webview = getWebView()
  const post = webview?.postMessageWithAdditionalObjects
  if (!webview || typeof post !== 'function') {
    // 浏览器直开（无宿主）或 WebView2 运行时过旧：该能力不存在，降级返回
    return []
  }

  ensureResolverInstalled()

  requestSeq += 1
  const requestId = `drop-${Date.now()}-${requestSeq}`

  const answer = new Promise<string[]>((resolve) => {
    pending.set(requestId, resolve)
    setTimeout(() => {
      if (pending.delete(requestId)) {
        resolve([])
      }
    }, DROP_RESOLVE_TIMEOUT_MS)
  })

  try {
    post.call(
      webview,
      { name: HostMessageNames.DropPathsRequest, payload: { requestId }, timestamp: Date.now() },
      files,
    )
  } catch (error: unknown) {
    // 同步失败（如附加对象不受支持）：立刻了结本次请求，避免调用方白等到超时
    const resolve = pending.get(requestId)
    pending.delete(requestId)
    resolve?.([])
    console.error('[Yuandl] 拖拽路径解析请求发送失败：', error)
    return []
  }

  return answer
}
