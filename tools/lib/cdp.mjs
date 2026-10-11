/**
 * 共享 CDP 客户端（e2e 验证脚本用）
 * ----------------------------------------------------------------------------
 * 为什么抽出来（DRY）：5 个页面验证脚本都在重复同一段 CDP 样板（连接 / 发消息 / 收消息 /
 * `Runtime.evaluate` 包装 / 调宿主对象）。这段样板里藏了两个**踩过的坑**，散在各处必然被漏改：
 *
 *   1. 🔴 **`location.reload()` 之后原 WebSocket 会失联**：页面重载后，该连接上的
 *      `Runtime.evaluate` 不再返回（既不报错也不回包），脚本表现为永久挂起，
 *      Node 只丢一句 `Detected unsettled top-level await`，完全看不出是哪一步。
 *      → 因此本模块提供 `reload()`：**重载后自动重连**。
 *   2. 页面上下文若真的失联，没有超时就是永久挂起。→ 每次调用默认 15s 超时，
 *      超时按「异常」抛出，会落到脚本的 failures 里，进程能正常收尾并打印结论。
 *
 * 用法：
 *   const cdp = await connectCdp(9222)
 *   await cdp.ev(`location.hash = '#/x'; 'ok'`)
 *   const rows = await cdp.callNative('DataList', 'Color_Info')
 *   await cdp.reload()          // 重载 + 等就绪 + 自动重连
 *   cdp.close()
 *
 * 需要更长的超时（例如量一次可能很慢的桥接调用）时：
 *   const cdp = await connectCdp(9222, { callTimeoutMs: 60000 })
 *
 * 需要 `ev` 之外的原始 CDP 域（如 `Input.dispatchDragEvent` 模拟真实拖拽）时用 `send`：
 *   await cdp.send('Input.dispatchDragEvent', { type: 'drop', x, y, data })
 */

/** 单次 CDP 调用默认超时（毫秒） */
const DEFAULT_CALL_TIMEOUT_MS = 15000

/**
 * 连接到宿主的 WebView2 调试端口。
 * @param {number|string} port CDP 端口。
 * @param {{callTimeoutMs?: number}} [options] 可选：单次调用超时（默认 15s）。
 * @returns {Promise<{ev: Function, callNative: Function, reload: Function, close: Function, send: Function, targetUrl: string}>}
 */
export async function connectCdp(port, options = {}) {
  const CALL_TIMEOUT_MS = options.callTimeoutMs ?? DEFAULT_CALL_TIMEOUT_MS
  const baseUrl = `http://127.0.0.1:${port}`
  const targets = await (await fetch(`${baseUrl}/json/list`)).json()
  const page = targets.find((t) => t.type === 'page')
  if (!page) {
    throw new Error(`未找到 page 目标（宿主是否已带 --webview2-debug-port=${port} 启动？）`)
  }

  let id = 0
  const pending = new Map()
  let ws

  async function openSocket() {
    if (ws) {
      try {
        ws.close()
      } catch {
        /* 忽略 */
      }
    }
    ws = new WebSocket(page.webSocketDebuggerUrl)
    await new Promise((resolve, reject) => {
      if (ws.readyState === 1) resolve()
      ws.onopen = resolve
      ws.onerror = () => reject(new Error('CDP WebSocket 连接失败'))
    })
    ws.onmessage = (event) => {
      const message = JSON.parse(event.data)
      const resolver = pending.get(message.id)
      if (resolver) {
        pending.delete(message.id)
        resolver(message)
      }
    }
  }

  function send(method, params) {
    return new Promise((resolve) => {
      const messageId = ++id
      const timer = setTimeout(() => {
        pending.delete(messageId)
        resolve({
          result: {
            exceptionDetails: {
              text: `CDP 调用超时（${CALL_TIMEOUT_MS / 1000}s）：${method} ${JSON.stringify(params?.expression ?? '').slice(0, 120)}`,
            },
          },
        })
      }, CALL_TIMEOUT_MS)
      pending.set(messageId, (message) => {
        clearTimeout(timer)
        resolve(message)
      })
      ws.send(JSON.stringify({ id: messageId, method, params }))
    })
  }

  /** 求值（异常会被抛出，便于调用方捕获成失败项）。 */
  async function ev(expression) {
    const message = await send('Runtime.evaluate', {
      expression,
      awaitPromise: true,
      returnByValue: true,
    })
    const details = message.result?.exceptionDetails
    if (details) {
      throw new Error(details.exception?.description ?? details.text)
    }
    return message.result?.result?.value
  }

  /** 调宿主对象方法并解析统一契约 `BridgeResult`。 */
  async function callNative(method, ...args) {
    const literal = args.map((a) => JSON.stringify(a)).join(', ')
    return JSON.parse(await ev(`chrome.webview.hostObjects.native.${method}(${literal})`))
  }

  /**
   * 重载页面并等就绪（**自动重连** —— 重载会让原连接失联，这正是本模块存在的理由之一）。
   * @param {number} waitMs 重载后的等待时间。
   */
  async function reload(waitMs = 2600) {
    try {
      await ev(`location.reload(); 'ok'`)
    } catch {
      // 重载本身就可能把当前连接的调用打断，忽略
    }
    await new Promise((r) => setTimeout(r, waitMs))
    await openSocket()
  }

  await openSocket()
  return { ev, callNative, reload, send, close: () => ws.close(), targetUrl: page.url }
}
