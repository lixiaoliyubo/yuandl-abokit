<script setup lang="ts">

/**
 * 世界时钟 —— 多时区实时卡片 + 任意 IANA 时区添加 + 时差换算
 */
import { ref, computed, onMounted, onBeforeUnmount } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { Delete, Plus, RefreshLeft } from '@element-plus/icons-vue'
defineOptions({ name: "utility-world-clock" });

/**
 * 世界时钟 —— 多时区实时卡片 + 任意 IANA 时区添加 + 时差换算
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/worldClock.ts` 的 `worldClock` 命名空间下。
 *    城市名随语言变（`pages.worldClock.cities.*`），日期/时间格式跟随 `locale`。
 */

const { t, locale } = useI18n()

interface ClockItem {
  zone: string
  /** 城市词条 key（默认时区有；自定义时区没有，显示名按 IANA id 派生） */
  labelKey?: string
}

/**
 * 默认时区。
 *
 * 🔴 只存**词条 key**，不存中文 —— 城市名要随语言变。
 *    自定义添加的时区按 IANA id 末段派生显示名（如 `America/New_York` → New York）。
 */
const DEFAULT_ZONES: readonly ClockItem[] = [
  { zone: 'Asia/Shanghai', labelKey: 'shanghai' },
  { zone: 'Asia/Hong_Kong', labelKey: 'hongKong' },
  { zone: 'Asia/Taipei', labelKey: 'taipei' },
  { zone: 'Asia/Tokyo', labelKey: 'tokyo' },
  { zone: 'Asia/Singapore', labelKey: 'singapore' },
  { zone: 'America/New_York', labelKey: 'newYork' },
  { zone: 'America/Los_Angeles', labelKey: 'losAngeles' },
  { zone: 'Europe/London', labelKey: 'london' },
  { zone: 'Europe/Paris', labelKey: 'paris' },
  { zone: 'Australia/Sydney', labelKey: 'sydney' },
]

const STORAGE_KEY = 'yd-world-clocks'
const clocks = ref<ClockItem[]>([])
/**
 * 读旧存档。
 *
 * 🔴 旧存档是 `{zone, label}`（label 是中文城市名）。这里只取 `zone`，
 *    再按 zone 补回 `labelKey` —— 这样切到英文时默认城市仍显示英文名。
 */
try {
  const saved = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? 'null')
  if (Array.isArray(saved) && saved.length) {
    const restored: ClockItem[] = []
    for (const item of saved as unknown[]) {
      const zone = (item as { zone?: unknown })?.zone
      if (typeof zone !== 'string') continue
      restored.push({ zone, labelKey: presetKeyOf(zone) })
    }
    clocks.value = restored
  }
} catch { /* 忽略 */ }
if (clocks.value.length === 0) clocks.value = DEFAULT_ZONES.slice(0, 6)

const now = ref(new Date())
let timer: number | null = null
onMounted(() => {
  timer = window.setInterval(() => (now.value = new Date()), 1000)
})
onBeforeUnmount(() => timer !== null && clearInterval(timer))

/** 时间/日期格式跟随当前语言 */
function fmtTime(zone: string): string {
  return now.value.toLocaleTimeString(locale.value, { timeZone: zone, hour12: false, hourCycle: 'h23' })
}
/** 返回格式化日期。 */
function fmtDate(zone: string): string {
  return now.value.toLocaleDateString(locale.value, { timeZone: zone, month: 'long', day: 'numeric', weekday: 'long' })
}
/** 与北京时间的时差（小时，含半小时） */
function offsetHours(zone: string): number {
  const s = now.value.toLocaleString('en-US', { timeZone: zone })
  const b = now.value.toLocaleString('en-US', { timeZone: 'Asia/Shanghai' })
  return (new Date(s).getTime() - new Date(b).getTime()) / 3600000
}
/** 基准城市名（随语言变） */
function baseCity(): string {
  return t('pages.worldClock.cities.shanghai')
}
/** 返回偏移量文本。 */
function offsetText(zone: string): string {
  const h = offsetHours(zone)
  const city = baseCity()
  if (Math.abs(h) < 0.001) return t('pages.worldClock.offsetSame', { city })
  const sign = h > 0 ? '+' : '-'
  const abs = Math.abs(h)
  const hm = Number.isInteger(abs) ? `${abs}h` : `${Math.floor(abs)}h${Math.round((abs % 1) * 60)}m`
  return t('pages.worldClock.offsetDiff', { city, sign, offset: hm })
}
/** 判断是否天。 */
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

/** 添加时区。 */
function addZone(zone: string) {
  if (clocks.value.length >= 24) {
    ElMessage.warning(t('pages.worldClock.maxZones'))
    return
  }
  clocks.value.push({ zone, labelKey: presetKeyOf(zone) })
  persist()
  newZone.value = ''
}

/** 移除时钟。 */
function removeClock(i: number) {
  clocks.value.splice(i, 1)
  persist()
}

/** 持久化。 */
function persist() {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(clocks.value))
}

/** 重置默认值。 */
function resetDefault() {
  clocks.value = DEFAULT_ZONES.slice()
  persist()
}

/** 时区显示名：默认城市走词条，自定义时区按 IANA id 末段派生 */
function presetKeyOf(zone: string): string | undefined {
  return DEFAULT_ZONES.find((d) => d.zone === zone)?.labelKey
}
/** 返回时区标签。 */
function zoneLabel(item: ClockItem): string {
  if (item.labelKey) {
    return t(`pages.worldClock.cities.${item.labelKey}`)
  }
  return item.zone.split('/').pop()!.replace(/_/g, ' ')
}

// 时差换算
const convA = ref('Asia/Shanghai')
const convB = ref('America/New_York')
const convTimeA = ref('')
const convResult = computed(() => {
  if (!convTimeA.value) return '—'
  // 按 A 时区输入的墙上时间 → B 时区的墙上时间
  const m = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})$/.exec(convTimeA.value.trim())
  if (!m) return t('pages.worldClock.convFormat')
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
          <span>{{ t('pages.worldClock.title') }}</span>
          <div class="ops">
            <el-select
              v-model="newZone"
              filterable
              remote-show-suffix
              :placeholder="t('pages.worldClock.searchPlaceholder')"
              class="zone-select"
              clearable
              allow-create
              default-first-option
              @change="(z: string) => z && addZone(z)"
            >
              <el-option v-for="z in filteredZones" :key="z" :label="z" :value="z" />
              <template #empty>
                <span class="dim">{{ t('pages.worldClock.filterEmpty', { count: allZones.length }) }}</span>
              </template>
            </el-select>
            <el-button :icon="Plus" @click="newZone && addZone(newZone)">{{ t('pages.worldClock.add') }}</el-button>
            <el-button text :icon="RefreshLeft" @click="resetDefault">{{ t('pages.worldClock.resetDefault') }}</el-button>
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
            <span class="clock-label">{{ zoneLabel(c) }}</span>
            <el-button :icon="Delete" text size="small" class="del" @click="removeClock(i)" />
          </div>
          <div class="clock-time mono">{{ fmtTime(c.zone) }}</div>
          <div class="clock-date">{{ fmtDate(c.zone) }}</div>
          <div class="clock-offset mono">{{ offsetText(c.zone) }} · {{ isDay(c.zone) ? t('pages.worldClock.day') : t('pages.worldClock.night') }}</div>
        </div>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header><span>{{ t('pages.worldClock.convTitle') }}</span></template>
      <div class="conv-bar">
        <el-select v-model="convA" filterable class="zone-select">
          <el-option v-for="z in allZones" :key="z" :label="z" :value="z" />
        </el-select>
        <el-input v-model="convTimeA" :placeholder="t('pages.worldClock.convPlaceholder')" clearable class="mono" />
        <el-select v-model="convB" filterable class="zone-select">
          <el-option v-for="z in allZones" :key="z" :label="z" :value="z" />
        </el-select>
      </div>
      <div class="conv-out">
        <code class="mono">{{ convResult }}</code>
      </div>
      <div class="tip">{{ t('pages.worldClock.convTip') }}</div>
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
    /* 英文态按钮更长（Restore defaults），允许换行，别把下拉框挤扁 */
    flex-wrap: wrap;
  }
}

.zone-select {
  width: 280px;
}

.dim {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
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
      /* 英文态城市名更长（Los Angeles），允许换行，别顶掉删除按钮 */
      min-width: 0;
      overflow-wrap: anywhere;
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
    font-size: var(--yd-font-stat);
    font-weight: 600;
    letter-spacing: 1px;
    margin: 4px 0 2px;
    font-variant-numeric: tabular-nums;
  }

  .clock-date {
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
  }

  .clock-offset {
    margin-top: 6px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    /* 英文态时差文案更长（Same as Beijing），允许换行 */
    overflow-wrap: anywhere;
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
    font-size: var(--yd-font-base);
  }
}

.tip {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}
</style>
