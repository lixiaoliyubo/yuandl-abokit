<script setup lang="ts">

/**
 * 番茄计时器 —— 工作/短休/长休循环，WebAudio 提示音 + 页面标题倒计时 + 每日统计
 * 纯前端计时；WebView2 无系统通知 API，用提示音 + 弹层提醒
 */
import { ref, computed, onMounted, onBeforeUnmount, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElNotification } from 'element-plus'
import { VideoPlay, VideoPause, RefreshRight, Trophy } from '@element-plus/icons-vue'
import { usePageTask } from '@/composables/usePageTask'
defineOptions({ name: "utility-pomodoro" });

const { t } = useI18n()

type Phase = 'work' | 'short' | 'long'

const PHASES: Record<Phase, { labelKey: string; minutes: number; color: string }> = {
  work: { labelKey: 'pages.pomodoro.phases.work', minutes: 25, color: 'var(--el-color-warning)' },
  short: { labelKey: 'pages.pomodoro.phases.short', minutes: 5, color: 'var(--el-color-success)' },
  long: { labelKey: 'pages.pomodoro.phases.long', minutes: 15, color: 'var(--el-color-primary)' },
}

const workMin = ref(25)
const shortMin = ref(5)
const longMin = ref(15)
/** 每 4 个专注进入长休 */
const roundsBeforeLong = ref(4)

const phase = ref<Phase>('work')
const remaining = ref(25 * 60)
const running = ref(false)
const completedRounds = ref(0)
const soundOn = ref(true)

const STORAGE_KEY = 'yd-pomodoro-stats'
const dailyDone = ref<Record<string, number>>({})
const today = computed(() => new Date().toISOString().slice(0, 10))
const todayCount = computed(() => dailyDone.value[today.value] ?? 0)

/** 闹铃设置的持久化键（与每日统计分开存，互不影响）。 */
const ALARM_KEY = 'yd-pomodoro-alarm'

/** 阶段结束是否闹铃。 */
const alarmEnabled = ref(true)
/** 响铃时长（秒）。 */
const alarmDuration = ref(5)
/** 响铃次数。 */
const alarmRepeat = ref(3)
/** 定时提醒时刻（null = 不启用）。 */
const alarmAt = ref<Date | null>(null)

let timer: ReturnType<typeof setInterval> | null = null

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

/** 返回阶段分钟。 */
function phaseMinutes(p: Phase): number {
  return p === 'work' ? workMin.value : p === 'short' ? shortMin.value : longMin.value
}

const total = computed(() => phaseMinutes(phase.value) * 60)
const progress = computed(() => 1 - remaining.value / total.value)
const display = computed(() => {
  const m = Math.floor(remaining.value / 60)
  const s = remaining.value % 60
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`
})

/** 加载 Stats。 */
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
      const t = ctx.currentTime + i * period
      gain.gain.setValueAtTime(0.001, t)
      gain.gain.exponentialRampToValueAtTime(0.3, t + 0.05)
      gain.gain.exponentialRampToValueAtTime(0.001, t + tone)
      osc.start(t)
      osc.stop(t + tone)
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

/** 切换状态。 */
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
function switchPhase(p: Phase): void {
  running.value = false
  if (timer) clearInterval(timer)
  phase.value = p
  remaining.value = phaseMinutes(p) * 60
}

watch([workMin, shortMin, longMin], () => {
  if (!running.value) remaining.value = phaseMinutes(phase.value) * 60
})

// 页面标题跟随倒计时（切到别的页也能看到）
const baseTitle = document.title
watch(display, (d) => {
  document.title = running.value
    ? t('pages.pomodoro.documentTitle', { time: d, phase: t(PHASES[phase.value].labelKey) })
    : baseTitle
})

// 计时漂移修正：以时间戳为准
let lastTick = 0
/** 滴答计时 Accurate。 */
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

/** 定时提醒的检查定时器。 */
let alarmTimer: ReturnType<typeof setInterval> | null = null
/** 已触发过的「日期+时分」键 —— 保证当天同一时刻只响一次。 */
let alarmFiredFor = ''

/**
 * 每 30 秒检查一次「定时提醒」。
 *
 * 🔴 用 `alarmFiredFor` 记忆已触发的「日期+时:分」，
 *    否则 30 秒一次的轮询会在同一分钟内重复触发。
 */
function startAlarmClock(): void {
  alarmTimer = setInterval(() => {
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

onMounted(() => {
  loadStats()
  loadAlarmSettings()
  startAlarmClock()
})
onBeforeUnmount(() => {
  if (timer) clearInterval(timer)
  if (alarmTimer) clearInterval(alarmTimer)
  document.title = baseTitle
})

/**
 * 计时进行中 → 登记为页面任务：关闭标签页前提醒（关闭会一并停掉这一轮倒计时）。
 *
 * 🔴 纯前端状态，页面一销毁倒计时就没了 —— 确认框存在的意义是让用户知道
 *    「这一轮还没结束」，而不是真的能保住进度。
 */
usePageTask({
  id: 'pomodoro-timer',
  label: 'pages.pomodoro.taskTimer',
  active: computed(() => running.value),
  stop: () => {
    running.value = false
  },
})

/**
 * 三阶段的渐变端点（与 PHASES 的语义色同源，但用固定十六进制）：
 * 渐变 stop-color 不接受 var() 在某些渲染路径下会被判为无效颜色，
 * 直接给值最稳，也便于和主题色一致地调。
 */
const GRADIENTS: Record<Phase, { from: string; to: string }> = {
  work: { from: '#f7ba2a', to: '#ff7a45' },
  short: { from: '#67c23a', to: '#20c997' },
  long: { from: '#409eff', to: '#7c5cff' },
}
const gradientFrom = computed(() => GRADIENTS[phase.value].from)
const gradientTo = computed(() => GRADIENTS[phase.value].to)

const circumference = 2 * Math.PI * 120
/** 圆环几何（与模板里 <svg viewBox="0 0 280 280"> 保持一致） */
const RING_R = 120
/** 呼吸波纹只在「运行中」播放，避免静止画面持续动 */
const isRunning = computed(() => running.value)
/** 剩余不足 1 分钟时整体切到「冲刺」配色，给出视觉提醒 */
const isUrgent = computed(() => running.value && remaining.value <= 60)
</script>

<template>
  <div class="pomodoro-page">
    <el-card shadow="never">
      <div class="main-grid">
        <div class="timer-col">
          <div class="phase-tabs">
            <el-radio-group v-model="phase" size="small" @change="(p: Phase) => switchPhase(p)">
              <el-radio-button value="work">{{ t('pages.pomodoro.phases.work') }}</el-radio-button>
              <el-radio-button value="short">{{ t('pages.pomodoro.phases.short') }}</el-radio-button>
              <el-radio-button value="long">{{ t('pages.pomodoro.phases.long') }}</el-radio-button>
            </el-radio-group>
          </div>
          <div class="ring-wrap" :class="[`is-${phase}`, { 'is-running': isRunning, 'is-urgent': isUrgent }]">
            <!-- 呼吸波纹：两个错相位的圆环，运行中缓慢扩散 -->
            <span class="pulse pulse--1" aria-hidden="true" />
            <span class="pulse pulse--2" aria-hidden="true" />
            <svg width="280" height="280" viewBox="0 0 280 280" class="ring-svg">
              <defs>
                <linearGradient :id="`pomo-grad-${phase}`" x1="0%" y1="0%" x2="100%" y2="100%">
                  <stop offset="0%" :stop-color="gradientFrom" />
                  <stop offset="100%" :stop-color="gradientTo" />
                </linearGradient>
              </defs>
              <!-- 轨道 -->
              <circle cx="140" cy="140" r="120" fill="none" stroke="var(--el-border-color-lighter)" stroke-width="12" />
              <!-- 内部极淡刻度：60 段，对应 60 分钟满盘，强化"钟"的感觉 -->
              <circle
                cx="140" cy="140" r="104" fill="none"
                stroke="var(--el-border-color-lighter)" stroke-width="6"
                stroke-dasharray="2 9" stroke-linecap="round" class="ring-ticks"
              />
              <!-- 进度弧 -->
              <circle
                cx="140" cy="140" :r="RING_R" fill="none"
                :stroke="`url(#pomo-grad-${phase})`"
                stroke-width="12" stroke-linecap="round"
                :stroke-dasharray="circumference"
                :stroke-dashoffset="circumference * (1 - progress)"
                transform="rotate(-90 140 140)"
                class="ring-progress"
              />
              <!-- 弧头高光点：跟着进度末端走，让"在走"这件事一眼可见 -->
              <circle
                :cx="140 + RING_R * Math.cos((progress * 360 - 90) * Math.PI / 180)"
                :cy="140 + RING_R * Math.sin((progress * 360 - 90) * Math.PI / 180)"
                r="5"
                :fill="gradientTo"
                class="ring-head"
              />
            </svg>
            <div class="ring-center">
              <div class="time mono">{{ display }}</div>
              <div class="phase-label">{{ t(PHASES[phase].labelKey) }}</div>
              <div class="rounds">{{ t('pages.pomodoro.roundsDone', { count: completedRounds }) }}</div>
            </div>
          </div>
          <div class="btn-row">
            <el-button type="primary" size="large" :icon="running ? VideoPause : VideoPlay" @click="toggle">
              {{ running ? t('pages.pomodoro.pause') : t('pages.pomodoro.start') }}
            </el-button>
            <el-button size="large" :icon="RefreshRight" @click="reset">{{ t('pages.pomodoro.reset') }}</el-button>
          </div>
        </div>

        <div class="side-col">
          <div class="stat-cards">
            <div class="stat-card">
              <el-icon><Trophy /></el-icon>
              <div>
                <div class="stat-num">{{ completedRounds }}</div>
                <div class="stat-label">{{ t('pages.pomodoro.statSession') }}</div>
              </div>
            </div>
            <div class="stat-card">
              <el-icon><Trophy /></el-icon>
              <div>
                <div class="stat-num">{{ todayCount }}</div>
                <div class="stat-label">{{ t('pages.pomodoro.statToday') }}</div>
              </div>
            </div>
          </div>

          <el-divider>{{ t('pages.pomodoro.settingsTitle') }}</el-divider>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelWork') }}</span><el-input-number v-model="workMin" :min="1" :max="120" size="small" /> {{ t('pages.pomodoro.unitMinutes') }}
          </div>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelShort') }}</span><el-input-number v-model="shortMin" :min="1" :max="30" size="small" /> {{ t('pages.pomodoro.unitMinutes') }}
          </div>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelLong') }}</span><el-input-number v-model="longMin" :min="1" :max="60" size="small" /> {{ t('pages.pomodoro.unitMinutes') }}
          </div>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelLongInterval') }}</span><el-input-number v-model="roundsBeforeLong" :min="2" :max="10" size="small" /> {{ t('pages.pomodoro.unitFocusRounds') }}
          </div>
          <el-checkbox v-model="soundOn">{{ t('pages.pomodoro.optSound') }}</el-checkbox>

          <!-- 🔴 2026-10-27 按 UI/UX 优化方案新增闹铃设置 -->
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelAlarm') }}</span>
            <el-switch v-model="alarmEnabled" />
          </div>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelAlarmDuration') }}</span>
            <el-input-number v-model="alarmDuration" :min="1" :max="30" size="small" />
            {{ t('pages.pomodoro.unitSeconds') }}
          </div>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelAlarmRepeat') }}</span>
            <el-input-number v-model="alarmRepeat" :min="1" :max="10" size="small" />
            {{ t('pages.pomodoro.unitTimes') }}
          </div>
          <div class="set-row">
            <span>{{ t('pages.pomodoro.labelAlarmAt') }}</span>
            <el-time-picker v-model="alarmAt" format="HH:mm" placeholder="--:--" clearable />
          </div>

          <div class="tip">{{ t('pages.pomodoro.tip') }}</div>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
// 🔴 英文文案比中文长（如 "Long break interval"），flex 容器的子项默认
//    `min-width:auto`（= min-content），长文案会把子项的最小宽度顶高，
//    容器随之变宽 —— 在 en 语言下表现为整页被"无限拉宽"、出现横向滚动条。
//    `min-width:0` 允许子项收缩到容器宽度以内；`max-width:100%` 兜住极端情况。
.pomodoro-page {
  display: flex;
  justify-content: center;
  width: 100%;
  min-width: 0;
  max-width: 100%;
}

.main-grid {
  display: flex;
  gap: 40px;
  align-items: flex-start;
  flex-wrap: wrap;
  justify-content: center;
  // 允许内部换行收缩，不被长文案顶开
  min-width: 0;
  max-width: 100%;
}

.timer-col {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 14px;
}

.ring-wrap {
  position: relative;
  width: 280px;
  height: 280px;
  display: grid;
  place-items: center;

  .ring-svg {
    display: block;
    overflow: visible;
  }

  /* 进度弧：--transition 让每秒一次的 offset 变化变成平滑推进 */
  .ring-progress {
    transition: stroke-dashoffset 0.9s linear;
    filter: drop-shadow(0 0 6px rgb(0 0 0 / 10%));
  }

  /* 旋转刻度层：运行中极慢自转，静止时停住 */
  .ring-ticks {
    transform-origin: 140px 140px;
  }

  &.is-running .ring-ticks {
    animation: pomo-slow-spin 90s linear infinite;
  }

  .ring-head {
    transition:
      cx 0.9s linear,
      cy 0.9s linear;
    filter: drop-shadow(0 0 5px rgb(255 255 255 / 70%));
    opacity: 0.9;
  }

  .ring-center {
    position: absolute;
    inset: 0;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 2px;
    pointer-events: none;

    .time {
      font-size: var(--yd-font-timer);
      font-weight: 700;
      font-variant-numeric: tabular-nums;
      letter-spacing: 2px;
      line-height: 1.05;
    }

    .phase-label {
      font-size: var(--yd-font-xs);
      font-weight: 600;
      letter-spacing: 1px;
      color: var(--el-text-color-secondary);
      text-transform: uppercase;
    }

    .rounds {
      margin-top: 4px;
      font-size: var(--yd-font-xs);
      color: var(--el-text-color-placeholder);
    }
  }
}

/* ---- 呼吸波纹：两个错相位圆环，运行中缓慢外扩 ---- */
.pulse {
  position: absolute;
  inset: 0;
  border-radius: 50%;
  border: 2px solid transparent;
  pointer-events: none;
  opacity: 0;
}

.ring-wrap.is-running .pulse {
  animation: pomo-pulse 3.2s ease-out infinite;
}

.ring-wrap.is-running .pulse--2 {
  animation-delay: 1.6s;
}

.is-work .pulse {
  border-color: rgb(247 186 42 / 55%);
}

.is-short .pulse {
  border-color: rgb(103 194 58 / 55%);
}

.is-long .pulse {
  border-color: rgb(64 158 255 / 55%);
}

@keyframes pomo-pulse {
  0% {
    transform: scale(0.86);
    opacity: 0.75;
  }

  70% {
    opacity: 0.12;
  }

  100% {
    transform: scale(1.16);
    opacity: 0;
  }
}

@keyframes pomo-slow-spin {
  to {
    transform: rotate(360deg);
  }
}

/* ---- 冲刺：最后 1 分钟整体呼吸提醒 ---- */
.ring-wrap.is-urgent {
  animation: pomo-urgent 1.1s ease-in-out infinite;

  .time {
    color: var(--el-color-danger);
  }
}

@keyframes pomo-urgent {
  0%,
  100% {
    transform: scale(1);
  }

  50% {
    transform: scale(1.022);
  }
}

/* 尊重系统「减少动态效果」偏好：只留进度推进，其余动画全关 */
@media (prefers-reduced-motion: reduce) {
  .pulse,
  .ring-wrap.is-running .ring-ticks,
  .ring-wrap.is-urgent {
    animation: none;
  }
}

.mono {
  font-family: Consolas, monospace;
}

.btn-row {
  display: flex;
  gap: 12px;
}

.side-col {
  min-width: 260px;
  // 🔴 允许收缩到 min-width 以下：英文标签更长时由内部换行消化，
  //    而不是把整页撑宽（需求：元素不能超出 el-main 布局宽高）。
  flex: 1 1 260px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
  max-width: 100%;
}

.stat-cards {
  display: flex;
  gap: 12px;

  .stat-card {
    flex: 1;
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 12px 14px;
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 10px;
    background: var(--el-fill-color-lighter);
    transition:
      border-color 0.2s ease,
      transform 0.2s ease;

    &:hover {
      border-color: var(--el-color-warning-light-5);
      transform: translateY(-1px);
    }

    .el-icon {
      font-size: var(--yd-font-stat);
      color: var(--el-color-warning);
    }

    .stat-num {
      font-size: calc(var(--yd-font-base) + 8px);
      font-weight: 700;
      line-height: 1.1;
      font-variant-numeric: tabular-nums;
    }

    .stat-label {
      font-size: var(--yd-font-xs);
      color: var(--el-text-color-secondary);
    }
  }
}

.set-row {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);

  /* 🔴 标签宽度用 min-width 而不是固定 width —— 英文标签更长（如 "Long break interval"），
     固定宽度会被挤到下一行。
     🔴 但 `flex-shrink:0` 必须去掉：它让标签**不许收缩**，英文长标签的宽度
     会直接进容器的 min-content，把整页撑出 el-main（en 语言下的经典 bug）。
     改成 flex-shrink:1 + 允许换行：窄屏时标签文字折行，而不是撑宽布局。 */
  span {
    min-width: 56px;
    flex: 0 1 auto;
    overflow-wrap: anywhere;
  }
}

.tip {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}
</style>
