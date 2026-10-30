import type {
  BridgeResult,
  HostMessageEnvelope,
  WebView2ChromeWebView,
} from "@/types/host";
import { hasMessage, translate } from "@/locales";

/**
 * 桥接底层设施
 * ----------------------------------------------------------------------------
 * 只做四件事：**定位宿主域**、**统一超时**、**统一解析 BridgeResult**、**消息通道收发**。
 * 业务方法一律在 `@/api/host` 里按域组织，本文件不出现具体业务。
 */

/** 宿主调用默认超时（毫秒） */
const DEFAULT_TIMEOUT_MS = 10_000;

/**
 * 传给 `invokeDomain` / `withTimeout` 的超时参数：**不设超时**。
 *
 * 只给「时长由人决定」的调用用 —— 系统模态文件对话框（`file.Pick*`）、
 * 拖窗循环（`native.StartWindowDrag`）。其它调用一律保留默认 10s：
 * 那是「宿主卡死」的保护网，去掉就变成无限等待。
 */
export const NO_TIMEOUT = 0;

/**
 * 🔴 错误消息走共享词条 `pages.common.host.*` —— 本文件被 100+ 个文件消费，
 *    消息会直接显示在页面上，不能硬编码中文。
 *    这里不是组件，用 `translate()`（非组件翻译入口）一次性求值。
 */

/** 宿主桥接不可用：不在 WebView2 中，或宿主对象尚未注册 */
export class HostUnavailableError extends Error {
  constructor(domain?: string) {
    super(
      domain
        ? translate("pages.common.host.domainUnavailable", { domain })
        : translate("pages.common.host.unavailable"),
    );
    this.name = "HostUnavailableError";
  }
}

/** 宿主调用超时 —— 通常意味着宿主侧阻塞（如弹出了模态对话框） */
export class HostTimeoutError extends Error {
  constructor(method: string, ms: number) {
    super(translate("pages.common.host.timeout", { method, ms }));
    this.name = "HostTimeoutError";
  }
}

/** 宿主返回值不符合约定（如不是合法 JSON、方法不存在） */
export class HostProtocolError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "HostProtocolError";
  }
}

/** 宿主返回了业务失败（`BridgeResult.ok === false`），不是链路故障 */
export class HostCallError extends Error {
  readonly code: string;
  /** 宿主给的消息词条键（新代码优先用，缺失时按 code 兜底） */
  readonly messageKey?: string;
  /** 词条的命名参数 */
  readonly messageParams?: Record<string, unknown>;

  constructor(
    code: string,
    message: string,
    messageKey?: string,
    messageParams?: Record<string, unknown>,
  ) {
    super(message);
    this.name = "HostCallError";
    this.code = code;
    this.messageKey = messageKey;
    this.messageParams = messageParams;
  }
}

/**
 * 把宿主业务失败翻译成当前语言的话术（**唯一收口点**）。
 *
 * 🔴 三级降级，顺序不可换：
 *   ① 宿主给了 `messageKey` → 按 key + 参数翻译（细分场景）
 *   ② 没 key，但码有通用词条 → `pages.host.errors.<code>`
 *   ③ 都没有 → `pages.host.unknown`（带 code，便于定位）
 *
 * 🔴 非 `HostCallError` 的异常（超时、桥接不可用、协议错误）本身
 *    已经是词条渲染结果，原样返回。
 */
export function formatHostError(
  cause: unknown,
  fallbackKey = "pages.host.unknown",
): string {
  if (!(cause instanceof HostCallError)) {
    return cause instanceof Error ? cause.message : String(cause);
  }

  if (cause.messageKey) {
    return translate(cause.messageKey, cause.messageParams ?? {});
  }

  const genericKey = `pages.host.errors.${cause.code}`;
  if (hasMessage(genericKey)) {
    return translate(genericKey);
  }

  return translate(fallbackKey, { code: cause.code });
}

// ---------------------------------------------------------------------------
// 域定位
// ---------------------------------------------------------------------------

/** 取 WebView2 注入对象；浏览器直开时为 `undefined` */
export function getWebView(): WebView2ChromeWebView | undefined {
  if (typeof window === "undefined") {
    return undefined;
  }
  return window.chrome?.webview;
}

/**
 * 解析某个域宿主对象的代理。
 *
 * **优先官方路径**（`chrome.webview.hostObjects.<name>`），引导脚本注入的
 * `window.host.<name>` 仅作兜底 —— 官方明确提示宿主对象代理不宜长期缓存，
 * 所以这里**每次现取**，不做缓存。
 *
 * 🔴 控制台里成片的 `Uncaught (in promise) #<Object>` **不是这里产生的**：
 *    那是宿主引导脚本在 Vditor 插入的 about:blank 导出 iframe 里访问
 *    `hostObjects` 导致的（WebView2 代理在无宿主对象的文档里 COM 失败，
 *    且失败落在异步 Promise 上，try/catch 接不到）。
 *    修复在宿主侧 `MainWindow.BootstrapScript` 的顶层文档判定。
 *    这里加 try/catch 只是防御：代理的 getter 在极端情况下可能同步抛出。
 */
export function resolveDomain<T>(name: string): T | undefined {
  try {
    const fromOfficial = getWebView()?.hostObjects?.[name];
    if (fromOfficial) {
      return fromOfficial as T;
    }
  } catch {
    // 代理 getter 同步抛出（宿主对象未注册 / COM 不可用）→ 退到别名路径
  }

  const alias = window.host?.[name as keyof typeof window.host];
  return alias as T | undefined;
}

/** 某域是否可用（不代表调用一定能成功） */
export function isDomainAvailable(name: string): boolean {
  return resolveDomain(name) !== undefined;
}

/** 取域代理，不可用则抛 `HostUnavailableError` */
export function requireDomain<T>(name: string): T {
  const domain = resolveDomain<T>(name);
  if (!domain) {
    throw new HostUnavailableError(name);
  }
  return domain;
}

// ---------------------------------------------------------------------------
// 调用包装
// ---------------------------------------------------------------------------

/**
 * 统一超时包装。
 *
 * 入参用 `Promise.resolve(...)` 归一化：宿主代理在不同 WebView2 版本下
 * 既可能直接返回 Promise，也可能返回已解析值，这样两种情形都能兜住。
 *
 * 🔴 `ms <= 0` 表示**不设超时**：只用于「时长由人决定」的调用（系统模态
 *    文件对话框、拖窗循环）。这类调用给固定超时是错的 —— 用户在对话框里
 *    挑目录超过 N 秒，Promise 提前 reject，等他选完结果就被丢掉了
 *    （2026-10-30 用户实测「第一次选文件/文件夹没反应，第二次才行」即此）。
 */
export function withTimeout<T>(
  promise: Promise<T>,
  method: string,
  ms = DEFAULT_TIMEOUT_MS,
): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    const timer =
      ms > 0
        ? setTimeout(() => reject(new HostTimeoutError(method, ms)), ms)
        : undefined;
    // 🔴 这里的 `promise` 常常是 **WebView2 host object 代理返回的原生 Promise**。
    //    代理在宿主方法抛错时用一个普通对象（非 Error）拒绝；若直接 `.then(onOk, onErr)`
    //    而不给失败分支兜底，V8 会为这条派生链再报一次 unhandledrejection ——
    //    控制台里那些成片的 `Uncaught (in promise) #<Object>` 正是这么来的，
    //    数量与调用次数成正比，会把真正的错误刷出屏幕。
    //    用 `.then(...).catch(...)` 结尾确保派生链**有自己的接收者**。
    Promise.resolve(promise)
      .then(
        (value) => {
          clearTimeout(timer);
          resolve(value);
        },
        (error: unknown) => {
          clearTimeout(timer);
          reject(
            error instanceof Error
              ? error
              : new Error(describeHostError(error)),
          );
        },
      )
      .catch(() => {
        /* 已在上面 resolve/reject，这里只为吞掉派生链的多余拒绝 */
      });
  });
}

/**
 * 把宿主代理抛出的「非 Error 对象」转成可读文本。
 *
 * WebView2 的 IDispatch 代理失败时给的是 `{ code, message }` 形状的普通对象，
 * `String(obj)` 只会得到 `[object Object]`，日志里完全看不出原因。
 */
function describeHostError(error: unknown): string {
  if (typeof error === "object" && error !== null) {
    const record = error as Record<string, unknown>;
    const message = record.message ?? record.Message;
    const code = record.code ?? record.Code;
    if (typeof message === "string" && message) {
      return typeof code === "string" || typeof code === "number"
        ? translate("pages.common.host.callFailedWithCode", {
            code: String(code),
            message,
          })
        : translate("pages.common.host.callFailed", { message });
    }
  }
  return translate("pages.common.host.callFailed", { message: String(error) });
}

/** 宿主对象方法在代理上的原始形态 */
type RawMethod = (...args: string[]) => Promise<unknown>;

/**
 * 调用某域的某个方法，返回其**原始字符串**。
 *
 * 方法名必须与 C# 完全一致（PascalCase）；若代理上不存在该方法，
 * 直接抛 `HostProtocolError` —— 比让 IDispatch 抛出 `E_INVALIDARG` 更好定位
 * （后者报的是"参数错误"，会把人引向错误方向）。
 */
export async function callDomain(
  domainName: string,
  methodName: string,
  args: string[] = [],
  timeoutMs: number = DEFAULT_TIMEOUT_MS,
): Promise<string> {
  const domain = requireDomain<Record<string, unknown>>(domainName);
  const method = domain[methodName];

  if (typeof method !== "function") {
    throw new HostProtocolError(
      translate("pages.common.host.methodMissing", {
        domain: domainName,
        method: methodName,
      }),
    );
  }

  const raw = await withTimeout(
    (method as RawMethod).apply(domain, args),
    `${domainName}.${methodName}`,
    timeoutMs,
  );

  return typeof raw === "string" ? raw : String(raw);
}

/**
 * 调用宿主方法并拆解 `BridgeResult`。
 *
 * @throws {HostCallError} 宿主返回 `ok: false`（业务失败）
 * @throws {HostProtocolError} 返回值不是合法 JSON 或不是 `BridgeResult` 形状
 */
export async function invokeDomain<T>(
  domainName: string,
  methodName: string,
  args: string[] = [],
  timeoutMs: number = DEFAULT_TIMEOUT_MS,
): Promise<T> {
  const raw = await callDomain(domainName, methodName, args, timeoutMs);
  return unwrapResult<T>(raw, `${domainName}.${methodName}`);
}

/** 拆解 `BridgeResult` JSON；`ok: false` 时抛 `HostCallError` */
export function unwrapResult<T>(raw: string, method: string): T {
  let parsed: BridgeResult<T>;
  try {
    parsed = JSON.parse(raw) as BridgeResult<T>;
  } catch {
    throw new HostProtocolError(
      translate("pages.common.host.invalidJson", {
        method,
        raw: String(raw).slice(0, 120),
      }),
    );
  }

  if (!parsed || typeof parsed !== "object" || typeof parsed.ok !== "boolean") {
    throw new HostProtocolError(
      translate("pages.common.host.badResult", { method }),
    );
  }

  if (!parsed.ok) {
    throw new HostCallError(
      parsed.code ?? "Unknown",
      parsed.message ??
        translate("pages.common.host.methodCallFailed", { method }),
      parsed.messageKey,
      parsed.messageParams,
    );
  }

  return parsed.data as T;
}

// ---------------------------------------------------------------------------
// 消息通道（事件回推）
// ---------------------------------------------------------------------------

type HostEventListener = (
  payload: unknown,
  message: HostMessageEnvelope,
) => void;

/** 按消息名分发的订阅表（模块级单例，整个前端共享一条 message 监听） */
const listeners = new Map<string, Set<HostEventListener>>();
let listeningInstalled = false;

/** 确保正在监听已安装。 */
function ensureListeningInstalled(): void {
  if (listeningInstalled) {
    return;
  }

  const webview = getWebView();
  if (!webview) {
    // 不在宿主中（浏览器直开）：不安装监听，也不报错 —— 页面应能优雅降级
    return;
  }

  webview.addEventListener("message", (event) => {
    const envelope = event.data as HostMessageEnvelope | undefined;
    if (
      !envelope ||
      typeof envelope !== "object" ||
      typeof envelope.name !== "string"
    ) {
      return;
    }

    const handlers = listeners.get(envelope.name);
    if (!handlers) {
      return;
    }

    for (const handler of handlers) {
      try {
        handler(envelope.payload, envelope);
      } catch (error: unknown) {
        // 单个订阅者出错不影响其它订阅者
        console.error(
          `[Yuandl] 事件 '${envelope.name}' 的订阅者抛出异常：`,
          error,
        );
      }
    }
  });

  listeningInstalled = true;
}

/**
 * 订阅宿主回推的事件。**支持同一消息名的多个订阅者**（这正是阶段 1 从
 * "方法调用式同步"升级为消息通道的动机之一）。
 *
 * @returns 取消订阅函数
 */
export function onHostEvent<P>(
  name: string,
  handler: (payload: P, message: HostMessageEnvelope<P>) => void,
): () => void {
  ensureListeningInstalled();

  let handlers = listeners.get(name);
  if (!handlers) {
    handlers = new Set();
    listeners.set(name, handlers);
  }

  const listener = handler as HostEventListener;
  handlers.add(listener);

  return () => {
    const current = listeners.get(name);
    if (!current) {
      return;
    }
    current.delete(listener);
    if (current.size === 0) {
      listeners.delete(name);
    }
  };
}

/**
 * 向宿主发送消息（前端 → 宿主方向）。
 *
 * @returns 是否成功送出（不在宿主中时为 `false`）
 */
export function postToHost(name: string, payload?: unknown): boolean {
  const webview = getWebView();
  if (!webview) {
    return false;
  }

  webview.postMessage({ name, payload, timestamp: Date.now() });
  return true;
}

