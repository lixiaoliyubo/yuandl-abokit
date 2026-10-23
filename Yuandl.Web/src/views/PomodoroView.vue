<script setup lang="ts">
/**
 * 番茄钟 —— 工作/短休/长休循环，WebAudio 提示音 + 页面标题倒计时 + 每日统计
 * 纯前端计时；WebView2 无系统通知 API，用提示音 + 弹层提醒
 */
import { ref, computed, onMounted, onBeforeUnmount, watch } from 'vue'
import { ElNotification } from 'element-plus'
import { VideoPlay, VideoPause, RefreshRight, Trophy } from '@element-plus/icons-vue'

type Phase = 'work' | 'short' | 'long'

const PHASES: Record<Phase, { label: string; minutes: number; color: string }> = {
  work: { label: '专注', minutes: 25, color: 'var(--el-color-warning)' },
  short: { label: '短休', minutes: 5, color: 'var(--el-color-success)' },
  long: { label: '长休', minutes: 15, color: 'var(--el-color-primary)' },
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

let timer: ReturnType<typeof setInterval> | null = null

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

function loadStats(): void {
  try {
    const raw = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '{}')
    if (raw.date === today.value) dailyDone.value[today.value] = raw.count
  } catch {
    /* 忽略 */
  }
}

function bumpToday(): void {
  dailyDone.value[today.value] = (dailyDone.value[today.value] ?? 0) + 1
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify({ date: today.value, count: dailyDone.value[today.value] }))
  } catch {
    /* 忽略 */
  }
}

function beep(times = 2): void {
  if (!soundOn.value) return
  try {
    const ctx = new AudioContext()
    for (let i = 0; i < times; i++) {
      const osc = ctx.createOscillator()
      const gain = ctx.createGain()
      osc.connect(gain)
      gain.connect(ctx.destination)
      osc.type = 'sine'
      osc.frequency.value = 880
      const t = ctx.currentTime + i * 0.6
      gain.gain.setValueAtTime(0.001, t)
      gain.gain.exponentialRampToValueAtTime(0.3, t + 0.05)
      gain.gain.exponentialRampToValueAtTime(0.001, t + 0.45)
      osc.start(t)
      osc.stop(t + 0.5)
    }
    setTimeout(() => void ctx.close(), times * 600 + 500)
  } catch {
    /* 音频不可用静默 */
  }
}

function nextPhase(): void {
  if (phase.value === 'work') {
    completedRounds.value++
    bumpToday()
    const longDue = completedRounds.value % roundsBeforeLong.value === 0
    phase.value = longDue ? 'long' : 'short'
    ElNotification({
      title: longDue ? '该长休了 🌿' : '该休息了 ☕',
      message: `完成 ${completedRounds.value} 个专注！休息 ${phaseMinutes(phase.value)} 分钟`,
      type: 'success',
      duration: 10000,
    })
  } else {
    phase.value = 'work'
    ElNotification({ title: '开始专注 🎯', message: `${phaseMinutes('work')} 分钟专注开始`, type: 'info', duration: 8000 })
  }
  remaining.value = phaseMinutes(phase.value) * 60
  if (running.value) lastTick = Date.now()
}

function toggle(): void {
  // 启停统一走 watch(running) → tickAccurate()
  running.value = !running.value
}

function reset(): void {
  running.value = false
  if (timer) clearInterval(timer)
  remaining.value = phaseMinutes(phase.value) * 60
}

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
  document.title = running.value ? `(${d}) ${PHASES[phase.value].label} · 番茄钟` : baseTitle
})

// 计时漂移修正：以时间戳为准
let lastTick = 0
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
        beep(3)
        nextPhase()
      }
    }
  }, 250)
}
watch(running, (v) => {
  if (v) tickAccurate()
  else if (timer) clearInterval(timer)
})

onMounted(loadStats)
onBeforeUnmount(() => {
  if (timer) clearInterval(timer)
  document.title = baseTitle
})

const circumference = 2 * Math.PI * 120
</script>

<template>
  <div class="pomodoro-page">
    <el-card shadow="never">
      <div class="main-grid">
        <div class="timer-col">
          <div class="phase-tabs">
            <el-radio-group v-model="phase" size="small" @change="(p: Phase) => switchPhase(p)">
              <el-radio-button value="work">专注</el-radio-button>
              <el-radio-button value="short">短休</el-radio-button>
              <el-radio-button value="long">长休</el-radio-button>
            </el-radio-group>
          </div>
          <div class="ring-wrap">
            <svg width="280" height="280" viewBox="0 0 280 280">
              <circle cx="140" cy="140" r="120" fill="none" stroke="var(--el-border-color-lighter)" stroke-width="14" />
              <circle
                cx="140" cy="140" r="120" fill="none"
                :stroke="PHASES[phase].color"
                stroke-width="14" stroke-linecap="round"
                :stroke-dasharray="circumference"
                :stroke-dashoffset="circumference * (1 - progress)"
                transform="rotate(-90 140 140)"
                style="transition: stroke-dashoffset 0.3s linear"
              />
            </svg>
            <div class="ring-center">
              <div class="time mono">{{ display }}</div>
              <div class="phase-label" :style="{ color: PHASES[phase].color }">{{ PHASES[phase].label }}</div>
            </div>
          </div>
          <div class="btn-row">
            <el-button type="primary" size="large" :icon="running ? VideoPause : VideoPlay" @click="toggle">
              {{ running ? '暂停' : '开始' }}
            </el-button>
            <el-button size="large" :icon="RefreshRight" @click="reset">重置</el-button>
          </div>
        </div>

        <div class="side-col">
          <div class="stat-cards">
            <div class="stat-card">
              <el-icon><Trophy /></el-icon>
              <div>
                <div class="stat-num">{{ completedRounds }}</div>
                <div class="stat-label">本次会话专注</div>
              </div>
            </div>
            <div class="stat-card">
              <el-icon><Trophy /></el-icon>
              <div>
                <div class="stat-num">{{ todayCount }}</div>
                <div class="stat-label">今日完成</div>
              </div>
            </div>
          </div>

          <el-divider>设置</el-divider>
          <div class="set-row">
            <span>专注</span><el-input-number v-model="workMin" :min="1" :max="120" size="small" /> 分钟
          </div>
          <div class="set-row">
            <span>短休</span><el-input-number v-model="shortMin" :min="1" :max="30" size="small" /> 分钟
          </div>
          <div class="set-row">
            <span>长休</span><el-input-number v-model="longMin" :min="1" :max="60" size="small" /> 分钟
          </div>
          <div class="set-row">
            <span>长休间隔</span><el-input-number v-model="roundsBeforeLong" :min="2" :max="10" size="small" /> 个专注
          </div>
          <el-checkbox v-model="soundOn">结束提示音</el-checkbox>
          <div class="tip">窗口最小化到别的页面时，标题栏会显示 (MM:SS) 倒计时；完成时响铃 + 弹出提醒。计时基于时间戳防休眠漂移</div>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.pomodoro-page {
  display: flex;
  justify-content: center;
}

.main-grid {
  display: flex;
  gap: 40px;
  align-items: flex-start;
  flex-wrap: wrap;
  justify-content: center;
}

.timer-col {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 14px;
}

.ring-wrap {
  position: relative;

  .ring-center {
    position: absolute;
    inset: 0;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;

    .time {
      font-size: 52px;
      font-weight: 700;
      font-variant-numeric: tabular-nums;
      letter-spacing: 2px;
    }

    .phase-label {
      font-size: 14px;
      font-weight: 600;
    }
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
  display: flex;
  flex-direction: column;
  gap: 12px;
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

    .el-icon {
      font-size: 26px;
      color: var(--el-color-warning);
    }

    .stat-num {
      font-size: 22px;
      font-weight: 700;
      line-height: 1.1;
    }

    .stat-label {
      font-size: 12px;
      color: var(--el-text-color-secondary);
    }
  }
}

.set-row {
  display: flex;
  align-items: center;
  gap: 10px;
  font-size: 13px;
  color: var(--el-text-color-secondary);

  span {
    width: 56px;
  }
}

.tip {
  color: var(--el-text-color-secondary);
  font-size: 12px;
  line-height: 1.7;
}
</style>
