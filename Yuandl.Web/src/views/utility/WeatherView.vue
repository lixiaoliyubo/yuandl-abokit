<!--
  工具：天气查询（菜单：其他工具）
  路由：/utility/weather
  前后端链路：无宿主依赖，前端直连 Open-Meteo（浏览器 / 桌面通用）
-->

<script setup lang="ts">
/**
 * 天气查询 —— 实况 + 未来 24 小时 + 未来 7 天 + 空气质量
 *
 * 数据全部来自 Open-Meteo 免费接口（免 Key、支持 CORS），见 `utils/weather.ts`。
 * 本页只负责：城市选择 / 单位切换 / 展示与错误提示。
 */

import { Close, Location, Refresh } from '@element-plus/icons-vue'
import type { DailyPoint, TemperatureUnit, WeatherBundle, WeatherPlace } from '@/utils/weather'
import {
  WeatherRequestError,
  aqiLevel,
  conditionOf,
  fetchWeather,
  hhmm,
  locateByIp,
  searchPlaces,
  weatherCodeKey,
  windDirectionKey,
} from '@/utils/weather'
import WeatherGlyph from '@/components/weather/WeatherGlyph.vue'

defineOptions({ name: 'utility-weather' })

const { t, locale } = useI18n()

/** 上次选中的城市（localStorage，跨会话保留） */
const PLACE_STORAGE = 'yd-weather-place'
/** 「我的地区」清单（localStorage，用户手动加过的城市，最多 8 个） */
const PLACES_STORAGE = 'yd-weather-places'
/** 温度单位（localStorage） */
const UNIT_STORAGE = 'yd-weather-unit'
/** 自动刷新间隔：Open-Meteo 实况约 15 分钟更新一次，10 分钟拉一次足够 */
const REFRESH_MS = 10 * 60 * 1000
/** 「我的地区」最多保留几个（再多就变成书签管理，工具页不需要） */
const MAX_SAVED_PLACES = 8

const unit = ref<TemperatureUnit>('celsius')
const place = ref<WeatherPlace | null>(null)
const options = ref<WeatherPlace[]>([])
const searching = ref(false)
const loading = ref(false)
const locating = ref(false)
const data = ref<WeatherBundle | null>(null)
const updatedAt = ref<Date | null>(null)
/** 「我的地区」清单（首项通常是 IP 定位到的那座城） */
const savedPlaces = ref<WeatherPlace[]>([])
/** IP 定位得到的城市键（列表里给它标个定位角标） */
const ipKey = ref('')

/**
 * 错误描述 —— 存**词条 key + 插值参数**，不存拼好的文案。
 *
 * 🔴 切语言时提示要跟着变（`computed` 重算），存成品字符串会永远停在旧语言。
 */
const errorKey = ref('')
const errorParams = ref<Record<string, string | number>>({})
const errorText = computed(() =>
  errorKey.value ? t(errorKey.value, errorParams.value) : '',
)

/** 最近一次天气请求的中止器（切城市时取消上一次，避免旧结果覆盖新结果） */
let weatherAbort: AbortController | null = null
/** 自动刷新计时器 */
let refreshTimer: number | null = null

/** 接口语言跟随界面（城市名/国家名由接口本地化，中英文都能搜） */
const apiLang = computed(() => (locale.value.startsWith('en') ? 'en' : 'zh'))

/** 温度单位符号 */
const unitSymbol = computed(() =>
  unit.value === 'celsius' ? t('pages.weather.unitC') : t('pages.weather.unitF'),
)

/** 四舍五入成整数（温度、气压这类不需要小数） */
function round(value: number): number {
  return Math.round(value)
}

/** 一位小数（降水量这类小数值有意义） */
function fixed1(value: number): string {
  return value.toFixed(1)
}

/** 城市下拉项的主标题 */
function optionLabel(item: WeatherPlace): string {
  return item.name
}

/** 城市下拉项的副标题（省份 + 国家，避免同名城市选错） */
function optionMeta(item: WeatherPlace): string {
  return [item.admin1, item.country].filter((part) => !!part && part !== item.name).join(' · ')
}

/** 存档里的一条地点（宽松读取，坏字段直接忽略） */
type StoredPlace = Partial<WeatherPlace> & { name?: string }

/**
 * 把存档条目还原成 {@link WeatherPlace}（经纬度缺一不可）。
 *
 * @param raw 存档条目
 * @returns 还原后的地点；字段不全时返回 null
 */
function toStoredPlace(raw: StoredPlace | null): WeatherPlace | null {
  if (!raw || typeof raw.latitude !== 'number' || typeof raw.longitude !== 'number') {
    return null
  }
  return {
    key: `${raw.latitude},${raw.longitude}`,
    name: raw.name ?? `${raw.latitude},${raw.longitude}`,
    admin1: raw.admin1,
    country: raw.country,
    latitude: raw.latitude,
    longitude: raw.longitude,
    timezone: raw.timezone,
  }
}

/** 读本地存档（单位 + 上次城市 + 我的地区），坏数据直接忽略。 */
function restoreSaved(): void {
  try {
    const savedUnit = localStorage.getItem(UNIT_STORAGE)
    if (savedUnit === 'celsius' || savedUnit === 'fahrenheit') {
      unit.value = savedUnit
    }

    const placeRaw = JSON.parse(localStorage.getItem(PLACE_STORAGE) ?? 'null') as StoredPlace | null
    const restored = toStoredPlace(placeRaw)
    if (restored) {
      place.value = restored
      // 🔴 下拉框按 `value-key` 在选项里找 label，存档的城市不在选项里会显示成对象字符串
      options.value = [restored]
    }

    const listRaw = JSON.parse(localStorage.getItem(PLACES_STORAGE) ?? '[]') as StoredPlace[]
    if (Array.isArray(listRaw)) {
      const list = listRaw
        .map((item) => toStoredPlace(item))
        .filter((item): item is WeatherPlace => item !== null)
      savedPlaces.value = list.slice(0, MAX_SAVED_PLACES)
    }
    const ipSaved = localStorage.getItem(`${PLACES_STORAGE}-ip`)
    if (ipSaved) {
      ipKey.value = ipSaved
    }
  } catch {
    // 存档损坏：按首次使用处理
  }
}

/** 「我的地区」落盘（写失败只影响下次打开时的列表，不影响本次使用）。 */
function persistPlaces(): void {
  try {
    localStorage.setItem(PLACES_STORAGE, JSON.stringify(savedPlaces.value))
    localStorage.setItem(`${PLACES_STORAGE}-ip`, ipKey.value)
  } catch {
    // 隐私模式/配额满：忽略
  }
}

/**
 * 把地点并入「我的地区」（同 key 视为同一地，置顶并去重）。
 *
 * @param target 要保存的地点
 */
function upsertSavedPlace(target: WeatherPlace): void {
  const rest = savedPlaces.value.filter((item) => item.key !== target.key)
  savedPlaces.value = [target, ...rest].slice(0, MAX_SAVED_PLACES)
  persistPlaces()
}

/**
 * 保证下拉框里有这个城市（否则选中项会渲染成对象字符串）。
 *
 * @param target 当前地点
 */
function ensureOption(target: WeatherPlace): void {
  if (!options.value.some((item) => item.key === target.key)) {
    options.value = [target, ...options.value]
  }
}

/**
 * 切换当前地点（并记进「我的地区」）。
 *
 * @param target 目标地点
 * @param fromIp 是否来自 IP 定位（true 时给列表项打个定位角标）
 */
function applyPlace(target: WeatherPlace, fromIp = false): void {
  place.value = target
  ensureOption(target)
  upsertSavedPlace(target)
  if (fromIp) {
    ipKey.value = target.key
    persistPlaces()
  }
}

/**
 * 移除「我的地区」里的一项；删的是当前城市时自动切到列表第一项。
 *
 * @param target 要移除的地点
 */
function removeSavedPlace(target: WeatherPlace): void {
  savedPlaces.value = savedPlaces.value.filter((item) => item.key !== target.key)
  if (ipKey.value === target.key) {
    ipKey.value = ''
  }
  persistPlaces()

  if (place.value?.key !== target.key) {
    return
  }

  const next = savedPlaces.value[0]
  if (next) {
    place.value = next
    void load()
  } else {
    place.value = null
    data.value = null
  }
}

/**
 * 点「我的地区」里的城市。
 *
 * @param target 目标地点
 */
function onSelectSaved(target: WeatherPlace): void {
  if (place.value?.key === target.key) {
    return
  }
  place.value = target
  ensureOption(target)
  void load()
}

/**
 * 拉取天气。
 *
 * @param silent 自动刷新时静默拉取（不显示 loading 遮罩，失败也不弹提示）
 */
async function load(silent = false): Promise<void> {
  const target = place.value
  if (!target) {
    return
  }

  weatherAbort?.abort()
  const controller = new AbortController()
  weatherAbort = controller
  if (!silent) {
    loading.value = true
    errorKey.value = ''
  }

  try {
    const result = await fetchWeather(target, unit.value, controller.signal)
    if (controller.signal.aborted) {
      return
    }
    data.value = result
    updatedAt.value = new Date()
    errorKey.value = ''
    localStorage.setItem(PLACE_STORAGE, JSON.stringify(target))
  } catch (cause) {
    if (cause instanceof WeatherRequestError && cause.detail === 'aborted') {
      return
    }
    if (silent) {
      return
    }
    data.value = null
    const timedOut = cause instanceof WeatherRequestError && cause.detail === 'timeout'
    errorKey.value = timedOut
      ? 'pages.weather.errors.timeout'
      : 'pages.weather.errors.request'
    errorParams.value = {
      detail: cause instanceof WeatherRequestError ? cause.detail : String(cause),
    }
  } finally {
    if (weatherAbort === controller) {
      weatherAbort = null
      loading.value = false
    }
  }
}

/** 城市远程搜索（下拉框输入触发） */
async function onSearch(keyword: string): Promise<void> {
  const text = keyword.trim()
  if (!text) {
    options.value = place.value ? [place.value] : []
    return
  }

  searching.value = true
  try {
    const found = await searchPlaces(text, apiLang.value)
    if (found.length === 0) {
      ElMessage.info(t('pages.weather.errors.noMatch'))
    }
    options.value = found
  } catch (cause) {
    const detail = cause instanceof WeatherRequestError ? cause.detail : String(cause)
    ElMessage.error(t('pages.weather.errors.searchFailed', { detail }))
  } finally {
    searching.value = false
  }
}

/** 下拉框选中城市 */
function onPlaceChange(value: WeatherPlace | null): void {
  if (!value) {
    return
  }
  applyPlace(value)
  void load()
}

/**
 * 按出口 IP 定位并显示当地天气（首次进入 / 工具栏「定位」按钮）。
 *
 * 🔴 定位失败只是提示一声：用户仍可手搜城市，不弹错误遮罩。
 */
async function onLocate(): Promise<void> {
  if (locating.value) {
    return
  }

  locating.value = true
  try {
    const found = await locateByIp()
    if (!found) {
      ElMessage.warning(t('pages.weather.errors.locateFailed'))
      return
    }

    applyPlace(found, true)
    await load()
  } finally {
    locating.value = false
  }
}

/** 首次进入：先按 IP 定位；定位不可用时落到默认城市（绝不留白页）。 */
async function bootstrap(): Promise<void> {
  await onLocate()
  if (!place.value) {
    await pickQuick(t('pages.weather.cities.shanghai'))
  }
}

/** 单位切换后重新请求（接口按请求单位返回数值，不在前端换算是为了少一处四舍五入偏差） */
function onUnitChange(): void {
  localStorage.setItem(UNIT_STORAGE, unit.value)
  void load()
}

/** 常用城市一键查询（标签跟随界面语言，接口本身支持中英文名） */
async function pickQuick(label: string): Promise<void> {
  searching.value = true
  try {
    const found = await searchPlaces(label, apiLang.value)
    const first = found[0]
    if (!first) {
      ElMessage.info(t('pages.weather.errors.noMatch'))
      return
    }
    options.value = found
    applyPlace(first)
    await load()
  } catch (cause) {
    const detail = cause instanceof WeatherRequestError ? cause.detail : String(cause)
    ElMessage.error(t('pages.weather.errors.searchFailed', { detail }))
  } finally {
    searching.value = false
  }
}

/** 常用城市清单（key 既是词条后缀，也是接口搜索关键词） */
const QUICK_CITIES = ['shanghai', 'beijing', 'guangzhou', 'shenzhen', 'hangzhou', 'chengdu'] as const

/** 实况 */
const current = computed(() => data.value?.current ?? null)

/** 今日（逐日第一条） */
const today = computed<DailyPoint | null>(() => data.value?.daily[0] ?? null)

/** 城市展示名（省名与城市名重复时不重复显示，如「上海 · 上海市」） */
const placeText = computed(() => {
  const target = place.value
  if (!target) {
    return t('pages.weather.noPlace')
  }
  const parts = [target.name]
  if (target.admin1 && !target.admin1.startsWith(target.name)) {
    parts.push(target.admin1)
  }
  if (target.country) {
    parts.push(target.country)
  }
  return parts.join(' · ')
})

/** 天气代码 → 描述文案 */
function codeText(code: number): string {
  return t(`pages.weather.${weatherCodeKey(code)}`)
}

/** 实况描述 */
const descText = computed(() => (current.value ? codeText(current.value.code) : ''))

/** 逐小时（含昼夜判定，用于图标换月亮） */
const hourly = computed(() =>
  (data.value?.hourly ?? []).map((point) => ({
    ...point,
    isDay: isDaylight(point.time),
  })),
)

/**
 * 判断某个时刻是否白天：与该时刻所在日期的日出/日落做字符串比较。
 *
 * @param time 当地时刻（`YYYY-MM-DDTHH:mm`）
 * @returns 白天返回 true；缺日出日落数据时按白天处理
 */
function isDaylight(time: string): boolean {
  const day = data.value?.daily.find((item) => item.date === time.slice(0, 10))
  if (!day || !day.sunrise || !day.sunset) {
    return true
  }
  const clock = time.slice(11, 16)
  return clock >= hhmm(day.sunrise) && clock < hhmm(day.sunset)
}

/** 关键指标（湿度 / 风 / 气压 / 降水 / 云量 / 紫外线 / 日出 / 日落 / 空气质量） */
interface Metric {
  /** 指标名 */
  label: string
  /** 指标值 */
  value: string
  /** 附加说明（风向、AQI 分级） */
  sub: string
  /** 色调：仅空气质量用 */
  tone: '' | 'is-good' | 'is-warn' | 'is-bad'
}

const metrics = computed<Metric[]>(() => {
  const live = current.value
  const day = today.value
  if (!live) {
    return []
  }

  const air = data.value?.air ?? null
  const airValue = air?.aqi ?? null
  const level = airValue === null ? '' : t(`pages.weather.aqiLevels.${aqiLevel(airValue)}`)
  const airTone: Metric['tone'] =
    airValue === null ? '' : airValue <= 40 ? 'is-good' : airValue <= 60 ? 'is-warn' : 'is-bad'

  return [
    { label: t('pages.weather.metrics.humidity'), value: `${round(live.humidity)}%`, sub: '', tone: '' },
    {
      label: t('pages.weather.metrics.wind'),
      value: `${round(live.windSpeed)} km/h`,
      sub: t(`pages.weather.windDirs.${windDirectionKey(live.windDirection)}`),
      tone: '',
    },
    {
      label: t('pages.weather.metrics.precipitation'),
      value: `${fixed1(live.precipitation)} mm`,
      sub: day ? `${t('pages.weather.hourlyProb')} ${round(day.precipProb)}%` : '',
      tone: '',
    },
    { label: t('pages.weather.metrics.pressure'), value: `${round(live.pressure)} hPa`, sub: '', tone: '' },
    { label: t('pages.weather.metrics.cloud'), value: `${round(live.cloudCover)}%`, sub: '', tone: '' },
    {
      label: t('pages.weather.metrics.uv'),
      value: day ? `${round(day.uvMax)}` : '—',
      sub: day && day.uvMax >= 6 ? 'UV 6+' : '',
      tone: '',
    },
    {
      label: t('pages.weather.metrics.sunrise'),
      value: day ? hhmm(day.sunrise) : '—',
      sub: '',
      tone: '',
    },
    { label: t('pages.weather.metrics.sunset'), value: day ? hhmm(day.sunset) : '—', sub: '', tone: '' },
    {
      label: t('pages.weather.metrics.aqi'),
      value: airValue === null ? '—' : `${round(airValue)}`,
      sub: level,
      tone: airTone,
    },
  ]
})

/** 一周温度区间（画每天的温区条用） */
const weekRange = computed(() => {
  const list = data.value?.daily ?? []
  if (list.length === 0) {
    return { min: 0, span: 1 }
  }
  const min = Math.min(...list.map((item) => item.min))
  const max = Math.max(...list.map((item) => item.max))
  return { min, span: max === min ? 1 : max - min }
})

/**
 * 单日温区条的位置与长度（相对本周最低/最高温度）。
 *
 * @param day 当天预报
 * @returns 供 `:style` 使用的 left / width
 */
function barStyle(day: DailyPoint): Record<string, string> {
  const { min, span } = weekRange.value
  const left = ((day.min - min) / span) * 100
  const width = Math.max(((day.max - day.min) / span) * 100, 6)
  return { left: `${left}%`, width: `${width}%` }
}

/**
 * 日期标签：今天 / 明天 / 星期几。
 *
 * @param date 日期（`YYYY-MM-DD`）
 * @param index 在逐日列表中的序号
 * @returns 当前语言下的日期标签
 */
function dayLabel(date: string, index: number): string {
  if (index === 0) {
    return t('pages.weather.today')
  }
  if (index === 1) {
    return t('pages.weather.tomorrow')
  }
  return new Intl.DateTimeFormat(locale.value, { weekday: 'short' }).format(
    new Date(`${date}T00:00:00`),
  )
}

/** 更新时间（跟随界面语言，只取时分） */
const updatedText = computed(() => {
  if (!updatedAt.value) {
    return ''
  }
  const clock = new Intl.DateTimeFormat(locale.value, {
    hour: '2-digit',
    minute: '2-digit',
  }).format(updatedAt.value)
  return t('pages.weather.updatedAt', { time: clock })
})

restoreSaved()

onMounted(() => {
  if (place.value) {
    void load()
  } else {
    // 首次进入：按 IP 归属地定位（失败再落到默认城市）
    void bootstrap()
  }
  refreshTimer = window.setInterval(() => {
    // 页面在后台时不拉，省流量也避免无意义请求
    if (!document.hidden) {
      void load(true)
    }
  }, REFRESH_MS)
})

onBeforeUnmount(() => {
  if (refreshTimer !== null) {
    window.clearInterval(refreshTimer)
    refreshTimer = null
  }
  weatherAbort?.abort()
})
</script>

<template>
  <div class="weather-page">
    <div class="toolbar">
      <el-select
        v-model="place"
        value-key="key"
        class="place-select"
        filterable
        remote
        clearable
        :remote-method="onSearch"
        :loading="searching"
        :placeholder="t('pages.weather.searchPlaceholder')"
        @change="onPlaceChange"
      >
        <el-option
          v-for="item in options"
          :key="item.key"
          :label="optionLabel(item)"
          :value="item"
        >
          <div class="opt">
            <span class="opt-name">{{ item.name }}</span>
            <span class="opt-meta">{{ optionMeta(item) }}</span>
          </div>
        </el-option>
      </el-select>

      <el-button :icon="Refresh" :loading="loading" @click="load()">
        {{ t("pages.weather.refresh") }}
      </el-button>

      <el-tooltip :content="t('pages.weather.locateHint')">
        <el-button :icon="Location" :loading="locating" @click="onLocate">
          {{ t("pages.weather.locate") }}
        </el-button>
      </el-tooltip>

      <el-radio-group v-model="unit" @change="onUnitChange">
        <el-radio-button value="celsius">{{ t("pages.weather.unitC") }}</el-radio-button>
        <el-radio-button value="fahrenheit">{{ t("pages.weather.unitF") }}</el-radio-button>
      </el-radio-group>

      <span class="dim">{{ t("pages.weather.source") }}</span>
      <span v-if="updatedText" class="dim">{{ updatedText }}</span>
    </div>

    <div v-if="savedPlaces.length > 0" class="places">
      <span class="places-label">{{ t("pages.weather.savedPlaces") }}</span>
      <div
        v-for="item in savedPlaces"
        :key="item.key"
        class="place-chip"
        :class="{ 'is-active': place?.key === item.key }"
        :title="optionMeta(item)"
        @click="onSelectSaved(item)"
      >
        <el-icon v-if="item.key === ipKey" class="chip-ip"><Location /></el-icon>
        <span class="chip-name">{{ item.name }}</span>
        <el-icon class="chip-close" @click.stop="removeSavedPlace(item)">
          <Close />
        </el-icon>
      </div>
    </div>

    <el-alert
      v-if="errorText"
      type="error"
      :closable="false"
      show-icon
      class="error-bar"
    >
      <template #title>
        <span>{{ errorText }}</span>
        <el-button link type="primary" class="retry" @click="load()">
          {{ t("pages.weather.retry") }}
        </el-button>
      </template>
    </el-alert>

    <el-card v-if="!place" shadow="never" class="empty-card">
      <el-empty :description="t('pages.weather.emptyHint')">
        <template #image>
          <div class="empty-glyph">
            <WeatherGlyph condition="partly" :size="56" />
          </div>
        </template>
        <div class="empty-title">{{ t("pages.weather.emptyTitle") }}</div>
        <div class="quick">
          <span class="quick-label">{{ t("pages.weather.quickPick") }}</span>
          <el-button
            v-for="city in QUICK_CITIES"
            :key="city"
            size="small"
            plain
            @click="pickQuick(t(`pages.weather.cities.${city}`))"
            >{{ t(`pages.weather.cities.${city}`) }}</el-button
          >
        </div>
      </el-empty>
    </el-card>

    <div v-else v-loading="loading" :element-loading-text="t('pages.weather.loading')" class="body">
      <el-card v-if="current && today" shadow="never" class="now-card">
        <div class="now-top">
          <div class="now-glyph" :class="conditionOf(current.code)">
            <WeatherGlyph :condition="conditionOf(current.code)" :is-day="current.isDay" :size="60" />
          </div>

          <div class="now-figures">
            <div class="now-temp">
              {{ round(current.temperature) }}<span class="now-unit">{{ unitSymbol }}</span>
            </div>
            <div class="now-place">{{ placeText }}</div>
            <div class="now-desc">
              {{ descText }} · {{ t("pages.weather.feelsLike") }}
              {{ round(current.apparent) }}{{ unitSymbol }}
            </div>
          </div>

          <div class="now-range">
            <span class="range-label">{{ t("pages.weather.todayRange") }}</span>
            <span class="range-value">
              {{ round(today.min) }}{{ unitSymbol }} ~ {{ round(today.max) }}{{ unitSymbol }}
            </span>
          </div>
        </div>

        <div class="now-metrics">
          <div
            v-for="metric in metrics"
            :key="metric.label"
            class="metric"
            :class="metric.tone"
          >
            <span class="metric-label">{{ metric.label }}</span>
            <span class="metric-value">{{ metric.value }}</span>
            <span v-if="metric.sub" class="metric-sub">{{ metric.sub }}</span>
          </div>
        </div>
      </el-card>

      <el-card v-if="hourly.length > 0" shadow="never">
        <template #header>{{ t("pages.weather.hourlyTitle") }}</template>
        <div class="hour-strip">
          <div
            v-for="(point, index) in hourly"
            :key="point.time"
            class="hour-item"
            :class="{ 'is-now': index === 0 }"
          >
            <span class="hour-time">{{ index === 0 ? t("pages.weather.now") : hhmm(point.time) }}</span>
            <WeatherGlyph
              :condition="conditionOf(point.code)"
              :is-day="point.isDay"
              :size="22"
              class="hour-glyph"
            />
            <span class="hour-temp">{{ round(point.temperature) }}°</span>
            <span class="hour-pop">{{ round(point.precipProb) }}%</span>
          </div>
        </div>
      </el-card>

      <el-card v-if="data && data.daily.length > 0" shadow="never">
        <template #header>{{ t("pages.weather.dailyTitle") }}</template>
        <div class="day-list">
          <div v-for="(day, index) in data.daily" :key="day.date" class="day-row">
            <span class="day-name">{{ dayLabel(day.date, index) }}</span>
            <WeatherGlyph
              :condition="conditionOf(day.code)"
              :size="20"
              class="day-glyph"
            />
            <span class="day-desc">{{ codeText(day.code) }}</span>
            <span class="day-pop">{{ round(day.precipProb) }}%</span>
            <span class="day-min">{{ round(day.min) }}°</span>
            <div class="day-track">
              <div class="day-fill" :style="barStyle(day)" />
            </div>
            <span class="day-max">{{ round(day.max) }}°</span>
          </div>
        </div>
      </el-card>

      <div class="tip">{{ t("pages.weather.tip") }}</div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.weather-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.toolbar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;

  .place-select {
    width: 280px;
  }
}

.dim {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

/* 「我的地区」：一排可选、可删的城市胶囊（首项通常是 IP 定位到的那座城） */
.places {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;

  .places-label {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.place-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 26px;
  padding: 0 6px 0 9px;
  border-radius: 13px;
  cursor: pointer;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  background: var(--el-fill-color-light);
  transition: background-color 0.2s ease, color 0.2s ease;

  &:hover {
    background: var(--el-color-primary-light-9);
  }

  &.is-active {
    color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
    font-weight: 600;
  }

  .chip-ip {
    font-size: 12px;
  }

  .chip-close {
    font-size: 12px;
    color: var(--el-text-color-placeholder);

    &:hover {
      color: var(--el-color-danger);
    }
  }
}

.opt {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 12px;

  .opt-name {
    font-weight: 500;
  }

  .opt-meta {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.error-bar {
  flex: none;

  .retry {
    margin-left: 8px;
  }
}

.empty-card {
  .empty-glyph {
    color: var(--el-color-primary);
    display: flex;
    justify-content: center;
  }

  .empty-title {
    margin-bottom: 10px;
    font-size: var(--ydl-font-md);
    font-weight: 600;
    color: var(--el-text-color-primary);
  }

  .quick {
    display: flex;
    align-items: center;
    justify-content: center;
    flex-wrap: wrap;
    gap: 8px;
  }

  .quick-label {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.body {
  display: flex;
  flex-direction: column;
  gap: 14px;
  min-height: 200px;
}

/* 实况卡：大图标 + 大字温度 + 右侧今日区间，指标网格在下方横向铺开 */
.now-card {
  .now-top {
    display: flex;
    align-items: center;
    gap: 18px;
    padding-bottom: 4px;
  }

  .now-glyph {
    flex: none;
    width: 76px;
    height: 76px;
    border-radius: 20px;
    display: flex;
    align-items: center;
    justify-content: center;
    color: var(--el-color-warning);
    background: var(--el-color-warning-light-9);

    &.rain,
    &.drizzle,
    &.thunder {
      color: var(--el-color-primary);
      background: var(--el-color-primary-light-9);
    }

    &.snow {
      color: var(--el-color-info);
      background: var(--el-color-info-light-9);
    }

    &.fog,
    &.unknown {
      color: var(--el-text-color-secondary);
      background: var(--el-fill-color-light);
    }
  }

  .now-figures {
    flex: 1;
    min-width: 0;
  }

  .now-temp {
    font-size: 44px;
    font-weight: 300;
    line-height: 1.05;
    color: var(--el-text-color-primary);
    font-variant-numeric: tabular-nums;

    .now-unit {
      margin-left: 2px;
      font-size: 18px;
      font-weight: 400;
      color: var(--el-text-color-regular);
    }
  }

  .now-place {
    margin-top: 4px;
    font-size: var(--ydl-font-md);
    font-weight: 600;
    color: var(--el-text-color-primary);
  }

  .now-desc {
    margin-top: 2px;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }

  .now-range {
    flex: none;
    display: flex;
    flex-direction: column;
    align-items: flex-end;
    gap: 4px;
    padding-left: 16px;

    .range-label {
      font-size: var(--ydl-font-xs);
      color: var(--el-text-color-secondary);
    }

    .range-value {
      font-size: var(--ydl-font-md);
      font-weight: 600;
      color: var(--el-text-color-primary);
      font-variant-numeric: tabular-nums;
    }
  }

  .now-metrics {
    margin-top: 16px;
    padding-top: 14px;
    border-top: 1px solid var(--el-border-color-lighter);
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(96px, 1fr));
    gap: 14px 10px;
  }

  .metric {
    display: flex;
    flex-direction: column;
    gap: 3px;
    min-width: 0;

    .metric-label {
      font-size: var(--ydl-font-xs);
      color: var(--el-text-color-secondary);
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }

    .metric-value {
      font-size: var(--ydl-font-md);
      font-weight: 600;
      color: var(--el-text-color-primary);
      font-variant-numeric: tabular-nums;
      white-space: nowrap;
    }

    .metric-sub {
      font-size: var(--ydl-font-xs);
      color: var(--el-text-color-secondary);
      white-space: nowrap;
    }

    &.is-good .metric-value {
      color: var(--el-color-success);
    }

    &.is-warn .metric-value {
      color: var(--el-color-warning);
    }

    &.is-bad .metric-value {
      color: var(--el-color-danger);
    }
  }
}

.hour-strip {
  display: flex;
  gap: 2px;
  overflow-x: auto;
  padding-bottom: 6px;

  &::-webkit-scrollbar {
    height: 6px;
  }

  &::-webkit-scrollbar-thumb {
    border-radius: 3px;
    background: var(--el-border-color);
  }
}

.hour-item {
  flex: none;
  width: 62px;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 5px;
  padding: 8px 0;
  border-radius: 10px;

  .hour-time {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    font-variant-numeric: tabular-nums;
  }

  .hour-glyph {
    color: var(--el-text-color-regular);
  }

  .hour-temp {
    font-size: var(--ydl-font-sm);
    font-weight: 600;
    color: var(--el-text-color-primary);
    font-variant-numeric: tabular-nums;
  }

  .hour-pop {
    font-size: var(--ydl-font-xs);
    color: var(--el-color-primary);
    font-variant-numeric: tabular-nums;
  }

  &.is-now {
    background: var(--el-color-primary-light-9);

    .hour-time {
      color: var(--el-color-primary);
      font-weight: 600;
    }
  }
}

.day-list {
  display: flex;
  flex-direction: column;
}

.day-row {
  display: grid;
  grid-template-columns: 74px 24px minmax(80px, 1fr) 46px 42px minmax(90px, 1.4fr) 42px;
  align-items: center;
  gap: 10px;
  padding: 7px 4px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);

  + .day-row {
    border-top: 1px solid var(--el-border-color-lighter);
  }

  .day-name {
    font-weight: 600;
    color: var(--el-text-color-primary);
  }

  .day-glyph {
    color: var(--el-text-color-regular);
  }

  .day-desc {
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }

  .day-pop {
    color: var(--el-color-primary);
    text-align: right;
    font-variant-numeric: tabular-nums;
  }

  .day-min,
  .day-max {
    text-align: right;
    font-variant-numeric: tabular-nums;
  }

  .day-min {
    color: var(--el-text-color-secondary);
  }

  .day-max {
    color: var(--el-text-color-primary);
    font-weight: 600;
  }

  .day-track {
    position: relative;
    height: 6px;
    border-radius: 3px;
    background: var(--el-fill-color);

    .day-fill {
      position: absolute;
      top: 0;
      height: 6px;
      border-radius: 3px;
      background: var(--el-color-primary);
      opacity: 0.75;
    }
  }
}

.tip {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.6;
}
</style>
