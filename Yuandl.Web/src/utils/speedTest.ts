/**
 * 网速测试引擎（纯前端，Cloudflare speed 端点）
 * 端点：`https://speed.cloudflare.com/__down?bytes=N` / `https://speed.cloudflare.com/__up`
 * 两者均明确返回 `Access-Control-Allow-Origin: *`，WebView2 内可跨域直连，无需宿主代理。
 *
 * 测量策略：
 * - 延迟：6 次小请求（bytes=0）取中位，抖动取相邻差的均值；
 * - 下载：fetch 流式读取，阶梯加压（1MB 探路 → 10MB → 25MB 循环），总时长约 8s；
 *   慢启动剔除窗口：前 1 秒的样本不计入均值（否则 TCP 慢启动会拉低数值）；
 * - 上传：XHR `upload.onprogress`（fetch 不提供上传进度），阶梯加压同理；
 * - 全程可 AbortController / XHR.abort() 中途取消。
 */

const DOWN_URL = 'https://speed.cloudflare.com/__down?bytes='
const UP_URL = 'https://speed.cloudflare.com/__up'

/** 单次测试总时长目标（秒）——下载/上传各一程。 */
const PHASE_SECONDS = 8
/** 慢启动剔除窗口（毫秒）：该窗口内的样本不进入均值。 */
const WARMUP_MS = 1000

/** 测试阶段：`latency` 延迟 → `download` 下载 → `upload` 上传 → `done` 全部完成 */
export type SpeedPhase = 'latency' | 'download' | 'upload' | 'done'

export interface SpeedTestResult {
  /** 往返延迟中位数（毫秒，保留一位小数） */
  latencyMs: number
  /** 抖动：相邻两次延迟差的绝对值均值（毫秒） */
  jitterMs: number
  /** 下载速率（Mbps，已剔除慢启动窗口） */
  downloadMbps: number
  /** 上传速率（Mbps） */
  uploadMbps: number
  /** 测试结束时刻的 `Date.now()` 时间戳（毫秒），用于展示「x 分钟前」 */
  finishedAt: number
}

export interface SpeedTestProgress {
  /** 当前所处阶段 */
  phase: SpeedPhase
  /** 该阶段内进度 0–1（总进度由视图按阶段权重换算）。 */
  stageProgress: number
  /** 当前瞬时速率 Mbps（下载/上传阶段）。 */
  instantMbps: number
}

export interface SpeedTestHooks {
  /** 阶段内进度回调，由视图订阅刷新仪表盘；延迟阶段 `instantMbps` 恒为 0 */
  onProgress(progress: SpeedTestProgress): void
}

/** 格式化 Mbps。 */
export function formatMbps(mbps: number): { value: string; unit: string } {
  if (!Number.isFinite(mbps) || mbps <= 0) return { value: '0.00', unit: 'Mbps' }
  if (mbps >= 1000) return { value: (mbps / 1000).toFixed(2), unit: 'Gbps' }
  if (mbps >= 1) return { value: mbps.toFixed(2), unit: 'Mbps' }
  return { value: (mbps * 1000).toFixed(0), unit: 'Kbps' }
}

/** 延迟评级的配色档位，取值对齐 Element Plus 的 tag/alert `type` 枚举 */
export type LatencyGradeType = 'success' | 'primary' | 'warning' | 'danger' | 'info'

/** 返回延迟 Grade。 */
export function latencyGrade(ms: number): { label: string; type: LatencyGradeType } {
  if (ms <= 0) return { label: '—', type: 'info' }
  if (ms < 30) return { label: '极佳', type: 'success' }
  if (ms < 80) return { label: '良好', type: 'primary' }
  if (ms < 150) return { label: '一般', type: 'warning' }
  return { label: '较高', type: 'danger' }
}

/** 构造载荷。 */
function makePayload(bytes: number): Blob {
  const chunk = new Uint8Array(64 * 1024)
  // 填充伪随机字节：全零会被部分中间设备识别为 keepalive 而优化
  crypto.getRandomValues(chunk)
  const parts: BlobPart[] = []
  let left = bytes
  while (left > 0) {
    const take = Math.min(left, chunk.length)
    parts.push(take === chunk.length ? chunk : chunk.slice(0, take))
    left -= take
  }
  return new Blob(parts, { type: 'application/octet-stream' })
}

export class SpeedTester {
  private controller: AbortController | null = null
  private uploadXhr: XMLHttpRequest | null = null

  /** 返回运行中。 */
  get running(): boolean {
    return this.controller !== null || this.uploadXhr !== null
  }

  /** 取消。 */
  cancel(): void {
    this.controller?.abort()
    this.uploadXhr?.abort()
  }

  /** 运行目标。 */
  async run(hooks: SpeedTestHooks): Promise<SpeedTestResult> {
    this.cancel()
    const controller = (this.controller = new AbortController())
    const signal = controller.signal

    try {
      const { latencyMs, jitterMs } = await this.measureLatency(hooks, signal)
      const downloadMbps = await this.measureDownload(hooks, signal)
      const uploadMbps = await this.measureUpload(hooks, signal)
      return { latencyMs, jitterMs, downloadMbps, uploadMbps, finishedAt: Date.now() }
    } finally {
      this.controller = null
    }
  }

  /** 测量延迟。 */
  private async measureLatency(hooks: SpeedTestHooks, signal: AbortSignal): Promise<{ latencyMs: number; jitterMs: number }> {
    const samples: number[] = []
    for (let i = 0; i < 6; i++) {
      if (signal.aborted) break
      const start = performance.now()
      try {
        await fetch(`${DOWN_URL}0`, { cache: 'no-store', signal })
        samples.push(performance.now() - start)
      } catch {
        // 单次失败忽略（网络抖动 / 首次 DNS 解析），继续下一个样本
      }
      hooks.onProgress({ phase: 'latency', stageProgress: (i + 1) / 6, instantMbps: 0 })
    }
    if (!samples.length) throw new Error('延迟测量失败：无法连接测速服务器')

    const sorted = [...samples].sort((a, b) => a - b)
    const median = sorted[Math.floor(sorted.length / 2)]
    let jitter = 0
    for (let i = 1; i < samples.length; i++) jitter += Math.abs(samples[i] - samples[i - 1])
    jitter = samples.length > 1 ? jitter / (samples.length - 1) : 0
    return { latencyMs: Math.round(median * 10) / 10, jitterMs: Math.round(jitter * 10) / 10 }
  }

  /**
   * 下载：循环拉 10MB 块（首块 1MB 探路），累计到 PHASE_SECONDS 秒。
   * 慢启动剔除：用「时间 ≥ WARMUP_MS 之后」的增量算平均速率。
   */
  private async measureDownload(hooks: SpeedTestHooks, signal: AbortSignal): Promise<number> {
    const start = performance.now()
    let bytes = 0
    let warmBytes = 0
    let size = 1_000_000
    let instant = 0

    while (performance.now() - start < PHASE_SECONDS * 1000 && !signal.aborted) {
      const resp = await fetch(`${DOWN_URL}${size}`, { cache: 'no-store', signal })
      if (!resp.ok || !resp.body) throw new Error(`下载测速失败：HTTP ${resp.status}`)
      const reader = resp.body.getReader()
      for (;;) {
        const { done, value } = await reader.read()
        if (done) break
        bytes += value.byteLength
        if (value.byteLength > 0) warmBytes += value.byteLength
        const elapsed = performance.now() - start
        if (elapsed > 500) {
          const elapsedWarm = elapsed - WARMUP_MS
          instant = elapsedWarm > 0 ? (warmBytes * 8) / (elapsedWarm / 1000) / 1e6 : (bytes * 8) / (elapsed / 1000) / 1e6
          hooks.onProgress({
            phase: 'download',
            stageProgress: Math.min(elapsed / (PHASE_SECONDS * 1000), 1),
            instantMbps: instant,
          })
        }
        if (elapsed >= PHASE_SECONDS * 1000) {
          await reader.cancel().catch(() => undefined)
          break
        }
      }
      size = 10_000_000 // 首块探路后上大块
    }

    const elapsed = performance.now() - start
    const warmElapsed = elapsed - WARMUP_MS
    if (elapsed < 400) throw new Error('下载测速被过早中断')
    const mbps = warmElapsed > 800 ? (warmBytes * 8) / (warmElapsed / 1000) / 1e6 : (bytes * 8) / (elapsed / 1000) / 1e6
    return Math.round(mbps * 100) / 100
  }

  /** 测量上传。 */
  private async measureUpload(hooks: SpeedTestHooks, signal: AbortSignal): Promise<number> {
    const start = performance.now()
    let bytes = 0
    let size = 1_000_000
    let instant = 0

    while (performance.now() - start < PHASE_SECONDS * 1000 && !signal.aborted) {
      const blob = makePayload(size)
      await new Promise<void>((resolve, reject) => {
        const xhr = (this.uploadXhr = new XMLHttpRequest())
        const onAbort = () => xhr.abort()
        signal.addEventListener('abort', onAbort, { once: true })
        xhr.open('POST', UP_URL, true)
        // 上传进度
        xhr.upload.onprogress = (e) => {
          bytes = e.loaded
          const elapsed = performance.now() - start
          if (elapsed > 500) {
            instant = (bytes * 8) / (elapsed / 1000) / 1e6
            hooks.onProgress({
              phase: 'upload',
              stageProgress: Math.min(elapsed / (PHASE_SECONDS * 1000), 1),
              instantMbps: instant,
            })
          }
        }
        xhr.onload = () => {
          signal.removeEventListener('abort', onAbort)
          resolve()
        }
        xhr.onerror = () => {
          signal.removeEventListener('abort', onAbort)
          reject(new Error('上传测速失败：网络错误'))
        }
        xhr.onabort = () => {
          signal.removeEventListener('abort', onAbort)
          resolve() // 取消视为该阶段结束，返回已测部分
        }
        xhr.send(blob)
      })
      size = Math.min(size * 4, 25_000_000)
    }

    const elapsed = performance.now() - start
    if (elapsed < 400) throw new Error('上传测速被过早中断')
    const mbps = (bytes * 8) / (elapsed / 1000) / 1e6
    return Math.round(mbps * 100) / 100
  }
}
