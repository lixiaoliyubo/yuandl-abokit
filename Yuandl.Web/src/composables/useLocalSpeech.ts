/**
 * 本机语音朗读兜底（渲染层）
 * ----------------------------------------------------------------------------
 * 用途：Edge TTS **在线**合成不可用（服务端 403/401/429、断网）时，仍保证「播放」出声。
 *
 * 为什么放在渲染层而不是宿主 C#：
 *   本机语音由渲染引擎（Chromium）自行枚举与驱动。宿主侧要拿到同一批语音，需引入 WinRT
 *   投影（`Windows.Media.SpeechSynthesis`）并把整体 TFM 抬到 `net8.0-windows10.0.xxxxx`；
 *   而这批语音正是浏览器侧 `speechSynthesis` 直接可见的 —— 本机实测 3 条 zh-CN：
 *   `Microsoft Huihui / Kangkang / Yaoyao`（均 localService=true，离线可用，
 *   见 tools/probe-tts-cs 与 README §6.57）。
 *
 * 🔴 硬边界：本机语音**只能朗读，无法产出音频文件**。故「下载 / 保存位置」与「批量处理」
 *    **不做降级** —— 它们必须依赖在线合成，失败时按原样报错。
 */

/** 本机语音的性别。Web Speech API 不提供该元数据，只能按名归纳；取不到即不参与筛选。 */
const VOICE_GENDER_HINTS: Record<string, 'Female' | 'Male'> = {
  huihui: 'Female',
  yaoyao: 'Female',
  xiaoxiao: 'Female',
  xiaoyi: 'Female',
  kangkang: 'Male',
  yunxi: 'Male',
  yunyang: 'Male',
  yunjian: 'Male',
}

/** 朗读结束原因：`canceled` 是调用方 `stop()` 的正常结果，不是错误。 */
export type LocalSpeechResult = 'ended' | 'canceled' | 'error'

export interface LocalSpeechOptions {
  /** 目标区域（如 zh-CN）。找不到匹配本机语音时**不降级**（用异语种读中文只会得到乱码）。 */
  locale: string
  /** 期望性别；仅作**择优**，匹配不到就退回该语种第一条。 */
  gender?: 'Female' | 'Male'
  /** UI 语速（-50~50，百分比），与在线路径同一口径。 */
  rate: number
  /** UI 音量（1~100），与在线路径同一口径。 */
  volume: number
}

function hintGender(name: string): 'Female' | 'Male' | null {
  const lower = name.toLowerCase()
  for (const [key, gender] of Object.entries(VOICE_GENDER_HINTS)) {
    if (lower.includes(key)) return gender
  }
  return null
}

/**
 * 本机语音朗读器（每次使用取一个实例，实例内不持有语音清单）。
 */
export function useLocalSpeech() {
  const supported = typeof window !== 'undefined' && 'speechSynthesis' in window

  /** 读一次系统语音清单；Chromium 首次调用常返回空数组，需等 `voiceschanged`。 */
  function listVoices(): Promise<SpeechSynthesisVoice[]> {
    if (!supported) return Promise.resolve([])
    const read = (): SpeechSynthesisVoice[] => window.speechSynthesis.getVoices()
    const first = read()
    if (first.length > 0) return Promise.resolve(first)

    return new Promise((resolve) => {
      let settled = false
      const finish = (): void => {
        if (settled) return
        settled = true
        window.speechSynthesis.removeEventListener('voiceschanged', finish)
        resolve(read())
      }
      window.speechSynthesis.addEventListener('voiceschanged', finish)
      // 兜底：某些环境不派发 voiceschanged
      window.setTimeout(finish, 2000)
    })
  }

  /**
   * 按区域挑一条本机语音；没有该语种时返回 `null`（调用方据此放弃降级）。
   */
  async function pickVoice(
    locale: string,
    gender?: 'Female' | 'Male',
  ): Promise<SpeechSynthesisVoice | null> {
    if (!supported || !locale) return null
    const all = await listVoices()
    const target = locale.toLowerCase()
    const primary = target.split('-')[0]

    const exact = all.filter((v) => v.lang.toLowerCase() === target)
    const pool = exact.length > 0 ? exact : all.filter((v) => v.lang.toLowerCase().startsWith(primary))
    if (pool.length === 0) return null

    if (gender) {
      const matched = pool.find((v) => hintGender(v.name) === gender)
      if (matched) return matched
    }
    return pool[0]
  }

  /**
   * 朗读文本。
   * @returns `ended` 正常读完 / `canceled` 被 `stop()` 打断 / `error` 引擎报错
   */
  function speak(text: string, options: LocalSpeechOptions, voice: SpeechSynthesisVoice): Promise<LocalSpeechResult> {
    if (!supported) return Promise.resolve('error')

    return new Promise((resolve) => {
      const utterance = new SpeechSynthesisUtterance(text)
      utterance.voice = voice
      utterance.lang = voice.lang
      // UI 语速 -50~50（百分比）→ 倍率 0.5~1.5；UI 音量 1~100 → 0~1
      utterance.rate = Math.min(10, Math.max(0.1, 1 + options.rate / 100))
      utterance.volume = Math.min(1, Math.max(0, options.volume / 100))
      utterance.onend = () => resolve('ended')
      utterance.onerror = (event) =>
        resolve(event.error === 'canceled' || event.error === 'interrupted' ? 'canceled' : 'error')
      window.speechSynthesis.speak(utterance)
    })
  }

  /** 打断当前朗读（幂等）。 */
  function stop(): void {
    if (supported) window.speechSynthesis.cancel()
  }

  return { supported, listVoices, pickVoice, speak, stop }
}
