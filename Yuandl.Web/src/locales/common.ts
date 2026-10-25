/**
 * 跨页面共享词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 命名空间：`common` —— 不属于任何单一页面、被多个页面共用的文案。
 * 目前只有宿主桥接的错误消息（`src/api/bridge.ts` 抛出的，被 100+ 文件消费）。
 */

import type { PageMessages } from './catalog-types/types'

const zh = {
  host: {
    /** 宿主桥接不可用（未指定域） */
    unavailable: "宿主桥接不可用：当前不在 WebView2 宿主中，或宿主对象尚未注册",
    /** 宿主域不可用：{domain} */
    domainUnavailable: "宿主域 '{domain}' 不可用：当前不在 WebView2 宿主中，或该域尚未注册",
    /** 宿主调用超时：{method}（{ms}ms） */
    timeout: "宿主调用超时：{method}（{ms}ms）",
  },
} as const

const en: PageMessages<typeof zh> = {
  host: {
    unavailable: "The host bridge is unavailable: not running inside a WebView2 host, or the host object is not registered yet",
    domainUnavailable: "The host domain '{domain}' is unavailable: not running inside a WebView2 host, or that domain is not registered yet",
    timeout: "The host call timed out: {method} ({ms}ms)",
  },
}

export default { zh, en }
