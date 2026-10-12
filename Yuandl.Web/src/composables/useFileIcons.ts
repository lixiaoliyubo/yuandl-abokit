import { ref } from 'vue'
import { hostApi, isDomainAvailable } from '@/api/host'

/**
 * 文件图标批量加载器（进程管理 / 软件管理的图标列共用）。
 * ----------------------------------------------------------------------------
 * **为什么是「批量 + 合并」而不是像 AdbView 那样逐行 readBase64**：
 * `el-table` 不做虚拟滚动时**所有行**都会渲染，逐行调用就是几百次跨语言往返
 * （每次 COM 编组 1ms 起），而宿主侧一次批量调用只花一份总时间。
 * 这里用微任务合并：同一轮渲染里所有 `iconOf()` 攒成一个请求。
 *
 * **为什么缓存放在模块级而不是页面级**：程序目录下的 exe 会同时出现在
 * 「进程管理」（按可执行文件路径）和「软件管理」（按 DisplayIcon 路径）里，
 * 两个页面共享一份缓存就少一次整批往返。宿主侧也有缓存，这里是省往返次数。
 *
 * **失败语义**：桥接报错不弹提示（图标是装饰性信息，不该打断列表页），
 * 但会把该批路径记进 `failed` 并停止重试 —— 否则每次重渲染都会重新发起，
 * 变成"图标一直转、请求打不停"的风暴。页面刷新时调 `retry()` 放行这批路径。
 */

/** 已拿到图标的路径 → data URI（响应式，供模板直接取） */
const icons = ref<Record<string, string>>({})

/** 已发起过请求的路径（含失败）—— 防止渲染循环重复入队 */
const requested = new Set<string>()

/** 请求失败、已停止重试的路径（`retry()` 时清空） */
const failed = new Set<string>()

/** 待发送队列 + 是否已排干 */
let queue: string[] = []
let flushScheduled = false

/** 在途请求的串行链：连点刷新时不会打出多个并发批次 */
let inflight: Promise<void> = Promise.resolve()

async function flush(): Promise<void> {
  flushScheduled = false
  const batch = queue
  queue = []
  if (batch.length === 0) {
    return
  }

  inflight = inflight.then(async () => {
    if (!isDomainAvailable('native')) {
      return
    }
    try {
      const items = await hostApi.native.getFileIcons(batch)
      if (items.length === 0) {
        return
      }
      // 一次性换新对象：让 Vue 只触发一轮更新，而不是逐键写入触发 N 轮
      const next = { ...icons.value }
      for (const item of items) {
        if (item.path && item.dataUri) {
          next[item.path] = item.dataUri
        }
      }
      icons.value = next
    } catch {
      for (const path of batch) {
        failed.add(path)
      }
    }
  })

  await inflight
}

function schedule(path: string): void {
  queue.push(path)
  if (flushScheduled) {
    return
  }
  flushScheduled = true
  // 微任务合并：Vue 的一轮渲染是同步的，所有 iconOf() 落在同一个任务里 → 一次批量
  void Promise.resolve().then(flush)
}

/**
 * 取某路径的图标 data URI；未就绪时返回空串（模板侧显示占位块）。
 *
 * 未命中缓存时会**顺便入队**，所以模板里可以直接
 * `:src="iconOf(row.path)"` —— 与 AdbView 的 `iconSrc()` 用法保持一致。
 */
export function fileIcon(path: string): string {
  const key = typeof path === 'string' ? path.trim() : ''
  if (!key) {
    return ''
  }

  const hit = icons.value[key]
  if (hit) {
    return hit
  }

  if (!requested.has(key) && !failed.has(key)) {
    requested.add(key)
    schedule(key)
  }
  return ''
}

/** 放行之前失败的路径，让下次渲染能重试（页面刷新时调用）。 */
export function retryFileIcons(): void {
  if (failed.size === 0) {
    return
  }
  for (const path of failed) {
    requested.delete(path)
  }
  failed.clear()
}

/** 批量预取（列表刚加载完时主动调一次，省掉首屏逐行入队的微任务往返）。 */
export function preloadFileIcons(paths: string[]): void {
  for (const path of paths) {
    fileIcon(path)
  }
}
