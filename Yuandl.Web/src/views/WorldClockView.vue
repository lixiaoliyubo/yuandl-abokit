<script setup lang="ts">

/**
 * 世界时钟 —— 多时区实时卡片 + 任意 IANA 时区添加 + 时差换算
 */
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { Delete, Plus } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'
defineOptions({ name: "utility-world-clock" });

/**
 * 日期/时间格式跟随界面语言。
 * 🔴 为什么不用写死的 'zh-CN'：`toLocaleDateString` 的 locale 决定月份名与星期名
 *    （"10月25日星期日" vs "October 25, Sunday"）。写死 zh-CN 会让 en-US 模式下
 *    这一行始终是中文 —— 词典级 DOM 翻译治不了它（它是 Intl 生成的，不是硬编码串）。
 */
const { locale } = useI18n()

/** Intl 用的 locale 名（vue-i18n 的 'zh-CN' / 'en-US' 正好都是合法 BCP-47 标签） */
function intlLocale(): string {
  return locale.value === 'en-US' ? 'en-US' : 'zh-CN'
}

interface ClockItem { zone: string; label: string }

const DEFAULT_ZONES: ClockItem[] = [
  { zone: 'Asia/Shanghai', label: '北京' },
  { zone: 'Asia/Hong_Kong', label: '中国香港' },
  { zone: 'Asia/Taipei', label: '中国台北' },
  { zone: 'Asia/Tokyo', label: '东京' },
  { zone: 'Asia/Singapore', label: '新加坡' },
  { zone: 'America/New_York', label: '纽约' },
  { zone: 'America/Los_Angeles', label: '洛杉矶' },
  { zone: 'Europe/London', label: '伦敦' },
  { zone: 'Europe/Paris', label: '巴黎' },
  { zone: 'Australia/Sydney', label: '悉尼' },
]

const STORAGE_KEY = 'yd-world-clocks'
const clocks = ref<ClockItem[]>([])
try {
  const saved = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null')
  if (Array.isArray(saved) && saved.length) clocks.value = saved
} catch { /* 忽略 */ }
if (clocks.value.length === 0) clocks.value = DEFAULT_ZONES.slice(0, 6)

const now = ref(new Date())
let timer: number | null = null
onMounted(() => {
  timer = window.setInterval(() => (now.value = new Date()), 1000)
})
onBeforeUnmount(() => timer !== null && clearInterval(timer))

function fmtTime(zone: string): string {
  return now.value.toLocaleTimeString('zh-CN', { timeZone: zone, hour12: false })
}
function fmtDate(zone: string): string {
  // 🔴 locale 跟随界面语言 —— 见 intlLocale() 的说明
  return now.value.toLocaleDateString(intlLocale(), { timeZone: zone, month: 'long', day: 'numeric', weekday: 'long' })
}
/** 与北京时间的时差（小时，含半小时） */
function offsetHours(zone: string): number {
  const s = now.value.toLocaleString('en-US', { timeZone: zone })
  const b = now.value.toLocaleString('en-US', { timeZone: 'Asia/Shanghai' })
  return (new Date(s).getTime() - new Date(b).getTime()) / 3600000
}
function offsetText(zone: string): string {
  const h = offsetHours(zone)
  if (Math.abs(h) < 0.001) return '与北京同时'
  const sign = h > 0 ? '+' : '-'
  const abs = Math.abs(h)
  const hm = Number.isInteger(abs) ? `${abs}h` : `${Math.floor(abs)}h${Math.round((abs % 1) * 60)}m`
  return `北京${sign}${hm}`
}
function isDay(zone: string): boolean {
  const h = Number(now.value.toLocaleString('en-GB', { timeZone: zone, hour: '2-digit', hour12: false }))
  return h >= 6 && h < 18
}

// 添加自定义时区
const allZones = Intl.supportedValuesOf('timeZone')
const newZone = ref('')
const filteredZones = computed(() => {
  const q = newZone.value.trim().toLowerCase()
  const exist = new Set(clocks.value.map((c) => c.zone))
  const pool = q ? allZones.filter((z) => z.toLowerCase().includes(q)) : allZones
  return pool.filter((z) => !exist.has(z)).slice(0, 12)
})

function addZone(zone: string) {
  if (clocks.value.length >= 24) {
    ElMessage.warning('最多 24 个时区卡片')
    return
  }
  const label = zone.split('/').pop()!.replace(/_/g, ' ')
  clocks.value.push({ zone, label })
  persist()
  newZone.value = ''
}

function removeClock(i: number) {
  clocks.value.splice(i, 1)
  persist()
}

function persist() {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(clocks.value))
}

function resetDefault() {
  clocks.value = DEFAULT_ZONES.slice()
  persist()
}

// 时差换算
const convA = ref('Asia/Shanghai')
const convB = ref('America/New_York')
const convTimeA = ref('')
const convResult = computed(() => {
  if (!convTimeA.value) return '—'
  // 按 A 时区输入的墙上时间 → B 时区的墙上时间
  const m = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})$/.exec(convTimeA.value.trim())
  if (!m) return '格式：YYYY-MM-DD HH:mm'
  // 求 A 时区该墙上时间对应的 UTC 时刻：从当前 UTC 往返逼近
  const guess = (utcMs: number, zone: string, wall: Date): number => {
    const asZone = new Date(utcMs).toLocaleString('sv-SE', { timeZone: zone })
    const asWall = new Date(asZone.replace(' ', 'T') + 'Z')
    return utcMs + (wall.getTime() - asWall.getTime())
  }
  const wall = new Date(`${m[1]}-${m[2]}-${m[3]}T${m[4]}:${m[5]}:00Z`)
  let utc = wall.getTime()
  for (let i = 0; i < 3; i++) utc = guess(utc, convA.value, wall)
  const b = new Date(utc).toLocaleString('sv-SE', { timeZone: convB.value })
  return b
})
</script>

<template>
  <div class="world-page">
    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>世界时钟</span>
          <div class="ops">
            <el-select
              v-model="newZone"
              filterable
              remote-show-suffix
              placeholder="搜索 IANA 时区添加，如 Shanghai"
              class="zone-select"
              clearable
              allow-create
              default-first-option
              @change="(z: string) => z && addZone(z)"
            >
              <el-option v-for="z in filteredZones" :key="z" :label="z" :value="z" />
              <template #empty>
                <span class="dim">输入关键字过滤（{{ allZones.length }} 个时区）</span>
              </template>
            </el-select>
            <el-button :icon="Plus" @click="newZone && addZone(newZone)">添加</el-button>
            <el-button text @click="resetDefault">恢复默认</el-button>
          </div>
        </div>
      </template>
      <div class="clock-grid">
        <div
          v-for="(c, i) in clocks"
          :key="c.zone"
          class="clock-card"
          :class="[`tone-${i % 6}`, { night: !isDay(c.zone) }]"
        >
          <div class="clock-head">
            <span class="clock-label">{{ c.label }}</span>
            <el-button :icon="Delete" text size="small" class="del" @click="removeClock(i)" />
          </div>
          <div class="clock-time mono">{{ fmtTime(c.zone) }}</div>
          <div class="clock-date">{{ fmtDate(c.zone) }}</div>
          <div class="clock-offset mono">{{ offsetText(c.zone) }} · {{ isDay(c.zone) ? '☀ 白天' : '🌙 夜间' }}</div>
        </div>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header><span>时差换算（A 时区的墙上时间 → B 时区）</span></template>
      <div class="conv-bar">
        <el-select v-model="convA" filterable class="zone-select">
          <el-option v-for="z in allZones" :key="z" :label="z" :value="z" />
        </el-select>
        <el-input v-model="convTimeA" placeholder="YYYY-MM-DD HH:mm，空 = 当前" clearable class="mono" />
        <el-select v-model="convB" filterable class="zone-select">
          <el-option v-for="z in allZones" :key="z" :label="z" :value="z" />
        </el-select>
      </div>
      <div class="conv-out">
        <code class="mono">{{ convResult }}</code>
      </div>
      <div class="tip">正确处理夏令时：按 IANA 规则计算，输入按 A 时区当地墙上时间解释</div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.world-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .ops {
    display: flex;
    align-items: center;
    gap: 8px;
  }
}

.zone-select {
  width: 280px;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.mono {
  font-family: Consolas, monospace;
}

.clock-grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
  gap: 12px;
}

.clock-card {
  border: 1px solid var(--el-border-color-light);
  border-radius: 10px;
  padding: 12px 14px;
  transition: background 0.3s, border-color 0.3s;

  /*
   * 每个时区卡片一个「淡淡的」主题色底，用于在一屏十几张卡里快速区分。
   *
   * 🔴 为什么用 `color-mix` 而不是直接写 rgba/hex：
   *   1) 硬编码色被 tools/check-hardcoded-colors.mjs 拦（项目配色必须走主题变量）；
   *   2) 主题有亮/暗四套，写死浅色在暗色主题下会变成刺眼的白块；
   *      `color-mix(in srgb, <主题色> 12%, transparent)` 会自动跟随当前主题。
   * 🔴 只混 10%~15%：用户要的是「淡淡背景」，高了就成了彩色便签纸，反而抢时间数字。
   */
  &.tone-0 { background: color-mix(in srgb, var(--el-color-primary) 11%, transparent); border-color: color-mix(in srgb, var(--el-color-primary) 22%, transparent); }
  &.tone-1 { background: color-mix(in srgb, var(--el-color-success) 11%, transparent); border-color: color-mix(in srgb, var(--el-color-success) 22%, transparent); }
  &.tone-2 { background: color-mix(in srgb, var(--el-color-warning) 12%, transparent); border-color: color-mix(in srgb, var(--el-color-warning) 24%, transparent); }
  &.tone-3 { background: color-mix(in srgb, var(--el-color-danger) 10%, transparent); border-color: color-mix(in srgb, var(--el-color-danger) 20%, transparent); }
  &.tone-4 { background: color-mix(in srgb, var(--el-color-info) 12%, transparent); border-color: color-mix(in srgb, var(--el-color-info) 24%, transparent); }
  &.tone-5 { background: color-mix(in srgb, var(--el-color-primary-light-3) 16%, transparent); border-color: color-mix(in srgb, var(--el-color-primary-light-3) 30%, transparent); }

  /* 夜间：压暗一档，与白天的同一主题色区分开 */
  &.night {
    background: color-mix(in srgb, var(--el-text-color-primary) 8%, transparent);
    border-color: var(--el-border-color);
  }

  .clock-head {
    display: flex;
    align-items: center;
    justify-content: space-between;

    .clock-label {
      font-weight: 600;
    }

    .del {
      opacity: 0;
      transition: opacity 0.2s;
    }
  }

  &:hover .del {
    opacity: 1;
  }

  .clock-time {
    font-size: 26px;
    font-weight: 600;
    letter-spacing: 1px;
    margin: 4px 0 2px;
    font-variant-numeric: tabular-nums;
  }

  .clock-date {
    color: var(--el-text-color-secondary);
    font-size: 12px;
  }

  .clock-offset {
    margin-top: 6px;
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.conv-bar {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 12px;

  .mono {
    flex: 1;
    min-width: 200px;
  }
}

.conv-out {
  padding: 12px 16px;
  background: var(--el-fill-color-light);
  border-radius: 6px;

  code {
    font-size: 15px;
  }
}

.tip {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
}
</style>
