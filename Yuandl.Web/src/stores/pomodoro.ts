import { HostMessageNames, type IslandPomodoroCommandPayload } from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import { pushIslandPomodoro } from '@/api/web/dynamicIsland'

/**
 * 番茄钟全局计时引擎（应用级存活，跨路由）。
 *
 * 🔴 **为什么必须是 store**（2026-11-15 用户反馈"岛上点开始专注没反应"）：
 * 原实现把计时器写在 `PomodoroView` 组件里，灵动岛的「开始专注」经
 * `island.pomodoroCommand` 回流时**只有番茄页挂载着才有人订阅** ——
 * 用户在别的页面点岛按钮就石沉大海。抽到 store（App 启动即实例化）后：
 * 计时与路由无关，岛按钮任何时刻都能驱动，岛卡片状态也恒有真实数据源。
 *
 * 🔴 岛接线（命令订阅 + 状态推送）也归本 store：页面卸载不再推 `active=false`
 * （计时器不再随页面销毁），岛卡片显示的就是全局真实状态。
 *
 * 纯前端计时；WebView2 无系统通知 API，用提示音 + 弹层提醒。
 */

export type PomodoroPhase = 'work' | 'short' | 'long'

/** 三阶段的词条与默认时长（色值留在视图层：渐变 stop 不吃 var()，见视图内注释）。 */
export const POMODORO_PHASES: Record<PomodoroPhase, { labelKey: string; minutes: number }> = {
  work: { labelKey: 'pages.pomodoro.phases.work', minutes: 25 },
  short: { labelKey: 'pages.pomodoro.phases.short', minutes: 5 },
  long: { labelKey: 'pages.pomodoro.phases.long', minutes: 15 },
}

/** 每日统计的持久化键。 */
const STORAGE_KEY = 'yd-pomodoro-stats'

/** 闹铃设置的持久化键（与每日统计分开存，互不影响）。 */
const ALARM_KEY = 'yd-pomodoro-alarm'

export const usePomodoroStore = defineStore('pomodoro', () => {
  const { t } = useI18n()

  /* 设置项 */
  const workMin = ref(25)
  const shortMin = ref(5)
  const longMin = ref(15)
  /** 每 4 个专注进入长休 */
  const roundsBeforeLong = ref(4)

  /* 计时状态 */
  const phase = ref<PomodoroPhase>('work')
  const remaining = ref(25 * 60)
  const running = ref(false)
  const completedRounds = ref(0)
  const soundOn = ref(true)

  /* 每日统计 */
  const dailyDone = ref<Record<string, number>>({})
  const today = computed(() => new Date().toISOString().slice(0, 10))
  const todayCount = computed(() => dailyDone.value[today.value] ?? 0)

  /* 闹铃设置 */
  /** 阶段结束是否闹铃。 */
  const alarmEnabled = ref(true)
  /** 响铃时长（秒）。 */
  const alarmDuration = ref(5)
  /** 响铃次数。 */
  const alarmRepeat = ref(3)
  /** 定时提醒时刻（null = 不启用）。 */
  const alarmAt = ref<Date | null>(null)

  let timer: ReturnType<typeof setInterval> | null = null

  /** 返回阶段分钟。 */
  function phaseMinutes(p: PomodoroPhase): number {
    return p === 'work' ? workMin.value : p === 'short' ? shortMin.value : longMin.value
  }

  const total = computed(() => phaseMinutes(phase.value) * 60)
  const progress = computed(() => 1 - remaining.value / total.value)
  const display = computed(() => {
    const m = Math.floor(remaining.value / 60)
    const s = remaining.value % 60
    return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`
  })

  /**
   * 读取闹铃设置。
   *
   * 🔴 损坏数据一律忽略（保持默认值），不让一条坏记录把整页弄崩。
   */
  function loadAlarmSettings(): void {
    try {
      const raw = localStorage.getItem(ALARM_KEY)
      if (!raw) return
      const saved = JSON.parse(raw) as {
        enabled?: boolean
        duration?: number
        repeat?: number
      }
      alarmEnabled.value = saved.enabled ?? true
      alarmDuration.value = saved.duration ?? 5
      alarmRepeat.value = saved.repeat ?? 3
    } catch {
      /* 忽略损坏数据 */
    }
  }

  /** 保存闹铃设置（任一字段变化时调用）。 */
  function saveAlarmSettings(): void {
    try {
      localStorage.setItem(
        ALARM_KEY,
        JSON.stringify({
          enabled: alarmEnabled.value,
          duration: alarmDuration.value,
          repeat: alarmRepeat.value,
        }),
      )
    } catch {
      /* 忽略 */
    }
  }

  watch([alarmEnabled, alarmDuration, alarmRepeat], saveAlarmSettings)

  /** 加载每日统计。 */
  function loadStats(): void {
    try {
      const raw = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '{}')
      if (raw.date === today.value) dailyDone.value[today.value] = raw.count
    } catch {
      /* 忽略 */
    }
  }

  /** 递增今天。 */
  function bumpToday(): void {
    dailyDone.value[today.value] = (dailyDone.value[today.value] ?? 0) + 1
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify({ date: today.value, count: dailyDone.value[today.value] }))
    } catch {
      /* 忽略 */
    }
  }

  /**
   * 播放闹铃。
   *
   * 🔴 2026-10-27 按 UI/UX 优化方案参数化：原先固定 3 声、不可配置。
   *    现在「响铃时长」决定整段闹铃的期望时长，「响铃次数」决定蜂鸣几声；
   *    次数不足时以次数为准（不为了凑时长而多响）。
   *    `soundOn` 是总开关，`alarmEnabled` 是「阶段结束闹铃」开关，两者都开才响。
   */
  function beep(): void {
    if (!soundOn.value || !alarmEnabled.value) return
    try {
      const ctx = new AudioContext()
      const repeat = Math.max(1, alarmRepeat.value)
      const period = 0.6
      const tone = 0.45
      for (let i = 0; i < repeat; i++) {
        const osc = ctx.createOscillator()
        const gain = ctx.createGain()
        osc.connect(gain)
        gain.connect(ctx.destination)
        osc.type = 'sine'
        osc.frequency.value = 880
        const t0 = ctx.currentTime + i * period
        gain.gain.setValueAtTime(0.001, t0)
        gain.gain.exponentialRampToValueAtTime(0.3, t0 + 0.05)
        gain.gain.exponentialRampToValueAtTime(0.001, t0 + tone)
        osc.start(t0)
        osc.stop(t0 + tone)
      }
      // 期望时长与实际次数取小者，再留 500ms 收尾余量
      const totalMs = Math.min(alarmDuration.value * 1000, repeat * period * 1000) + 500
      setTimeout(() => void ctx.close(), totalMs)
    } catch {
      /* 音频不可用静默 */
    }
  }

  /** 处理下一个阶段。 */
  function nextPhase(): void {
    if (phase.value === 'work') {
      completedRounds.value++
      bumpToday()
      const longDue = completedRounds.value % roundsBeforeLong.value === 0
      phase.value = longDue ? 'long' : 'short'
      ElNotification({
        title: t(longDue ? 'pages.pomodoro.notifyLongBreak' : 'pages.pomodoro.notifyShortBreak'),
        message: t('pages.pomodoro.notifyFocusDone', {
          count: completedRounds.value,
          minutes: phaseMinutes(phase.value),
        }),
        type: 'success',
        duration: 10000,
      })
    } else {
      phase.value = 'work'
      ElNotification({
        title: t('pages.pomodoro.notifyFocusStart'),
        message: t('pages.pomodoro.notifyFocusStartMsg', { minutes: phaseMinutes('work') }),
        type: 'info',
        duration: 8000,
      })
    }
    remaining.value = phaseMinutes(phase.value) * 60
    if (running.value) lastTick = Date.now()
  }

  /** 切换状态（开始/暂停）。 */
  function toggle(): void {
    // 启停统一走 watch(running) → tickAccurate()
    running.value = !running.value
  }

  /** 重置状态。 */
  function reset(): void {
    running.value = false
    if (timer) clearInterval(timer)
    remaining.value = phaseMinutes(phase.value) * 60
  }

  /** 切换阶段。 */
  function switchPhase(p: PomodoroPhase): void {
    running.value = false
    if (timer) clearInterval(timer)
    phase.value = p
    remaining.value = phaseMinutes(p) * 60
  }

  watch([workMin, shortMin, longMin], () => {
    if (!running.value) remaining.value = phaseMinutes(phase.value) * 60
  })

  /* 计时漂移修正：以时间戳为准 */
  let lastTick = 0
  /** 滴答计时（250ms 轮询 + 时间戳差分，切后台不漂移）。 */
  function tickAccurate(): void {
    if (timer) clearInterval(timer)
    lastTick = Date.now()
    timer = setInterval(() => {
      const now = Date.now()
      if (now - lastTick >= 1000) {
        remaining.value -= Math.floor((now - lastTick) / 1000)
        lastTick = now
        if (remaining.value <= 0) {
          remaining.value = 0
          beep()
          nextPhase()
        }
      }
    }, 250)
  }
  watch(running, (v) => {
    if (v) tickAccurate()
    else if (timer) clearInterval(timer)
  })

  /* 定时提醒（每 30 秒检查一次，与计时器独立） */

  /** 已触发过的「日期+时分」键 —— 保证当天同一时刻只响一次。 */
  let alarmFiredFor = ''

  /**
   * 每 30 秒检查一次「定时提醒」。
   *
   * 🔴 用 `alarmFiredFor` 记忆已触发的「日期+时:分」，
   *    否则 30 秒一次的轮询会在同一分钟内重复触发。
   * 🔴 不存定时器句柄：引擎随应用存活，轮询不需要清理。
   */
  function startAlarmClock(): void {
    setInterval(() => {
      if (!alarmEnabled.value || !alarmAt.value) return

      const now = new Date()
      const target = alarmAt.value
      const key = `${now.toDateString()}-${target.getHours()}:${target.getMinutes()}`

      if (
        now.getHours() === target.getHours() &&
        now.getMinutes() === target.getMinutes() &&
        alarmFiredFor !== key
      ) {
        alarmFiredFor = key
        beep()
        ElNotification({
          title: t('pages.pomodoro.notifyAlarm'),
          message: t('pages.pomodoro.notifyAlarmMsg'),
          type: 'warning',
          duration: 10000,
        })
      }
    }, 30_000)
  }

  /* 灵动岛接线：全局状态推岛卡片；岛上的 开始/暂停/跳过 按钮在这里就地执行
     🔴 不再依赖番茄页挂载 —— store 随应用存活，任何页面下岛按钮都有效 */

  /** 番茄是否"进行中"：计时中，或暂停但没回到满进度（重置后不算） */
  const pomodoroActive = computed(() => running.value || remaining.value < total.value)

  /**
   * 把当前番茄状态推给灵动岛（浏览器直开时能力层静默跳过）。
   */
  async function pushIslandState(): Promise<void> {
    const active = pomodoroActive.value
    try {
      await pushIslandPomodoro({
        active,
        running: active && running.value,
        phaseLabel: t(POMODORO_PHASES[phase.value].labelKey),
        remainingText: display.value,
        progress: Math.min(Math.max(progress.value, 0), 1),
        countText: t('pages.pomodoro.islandCount', { count: completedRounds.value + 1 }),
        nextLabel:
          phase.value === 'work'
            ? t('pages.pomodoro.islandNextBreak', {
                minutes: (completedRounds.value + 1) % roundsBeforeLong.value === 0
                  ? longMin.value
                  : shortMin.value,
              })
            : t('pages.pomodoro.notifyFocusStartMsg', { minutes: workMin.value }),
      })
    } catch {
      /* 推送失败静默：岛是增强能力，不能影响番茄计时 */
    }
  }

  /** 状态变化 → 推岛（running 翻转 / 每秒走针 / 换阶段 / 轮数变化都会触发） */
  watch([running, remaining, phase, completedRounds], () => void pushIslandState())

  /** 岛上的开始/暂停/跳过按钮：转发到引擎动作（任何页面下都生效） */
  function onIslandCommand(payload: IslandPomodoroCommandPayload): void {
    if (payload.action === 'pause') {
      toggle()
    } else if (payload.action === 'start') {
      if (!running.value) {
        toggle()
      }
    } else if (payload.action === 'skip') {
      nextPhase()
    }
  }

  /** 是否已初始化（store 随应用存活，init 只允许跑一次，防重复订阅/重复定时器）。 */
  let initialized = false

  /** 状态初始化：读统计与闹铃设置、启动定时提醒、订阅岛命令并推一次初值。 */
  function init(): void {
    if (initialized) {
      return
    }

    initialized = true
    loadStats()
    loadAlarmSettings()
    startAlarmClock()
    // 🔴 不以 isHostAvailable() 为闸（2026-11-15 用户反馈「岛上点开始没反应」）：
    //    onHostEvent 在浏览器直开时本就优雅降级（listener 不装、handler 空挂）；
    //    而宿主里即使这一刻 host 对象还没就绪，后续任何一次 onHostEvent 都会补装
    //    全局监听 —— 到时这里的 handler 照样能收到岛命令，不会因时序被永久卡掉。
    onHostEvent<IslandPomodoroCommandPayload>(
      HostMessageNames.IslandPomodoroCommand,
      onIslandCommand,
    )
    void pushIslandState()
  }

  return {
    /* 设置 */
    workMin,
    shortMin,
    longMin,
    roundsBeforeLong,
    /* 计时状态 */
    phase,
    remaining,
    running,
    completedRounds,
    soundOn,
    /* 统计 */
    today,
    todayCount,
    /* 闹铃 */
    alarmEnabled,
    alarmDuration,
    alarmRepeat,
    alarmAt,
    /* 派生 */
    total,
    progress,
    display,
    pomodoroActive,
    /* 动作 */
    toggle,
    reset,
    switchPhase,
    nextPhase,
    init,
  }

  // 🔴 创建即初始化：App.vue 启动时就实例化本 store，岛命令订阅与定时提醒必须
  //    在「用户从未打开过番茄页」的情况下也生效
  init()
})
