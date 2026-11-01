<!--
  工具：单位换算大全（菜单：转换器）
  路由：/converters/unit-convert
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * 单位换算大全 —— 10 域换算 + 人民币大写 + 大小写转换 + 汇率换算
 */

import { CopyDocument } from '@element-plus/icons-vue'
import {
  UNIT_DOMAINS, convert, rmbUppercase, rmbAmountEnglish, convertCase, CASE_MODES, fetchRate, CURRENCIES, type CaseMode,
} from '@/utils/unitConvert'
defineOptions({ name: "converters-unit-convert" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/unitConvert.ts` 的 `unitConvert` 命名空间下。
 */
const { t, locale } = useI18n()

const activeTab = ref('unit')

// 单位换算
const domain = ref(UNIT_DOMAINS[0]!)
const fromUnit = ref(UNIT_DOMAINS[0]!.units[0]!.id)
const toUnit = ref(UNIT_DOMAINS[0]!.units[2]!.id)
const amount = ref(1)

/** 切换领域。 */
function switchDomain(d: typeof UNIT_DOMAINS[number]) {
  domain.value = d
  fromUnit.value = d.units[0]!.id
  toUnit.value = d.units[Math.min(2, d.units.length - 1)]!.id
}

/** 返回格式化。 */
function fmt(n: number | null): string {
  if (n === null || !Number.isFinite(n)) return '—'
  if (n !== 0 && (Math.abs(n) >= 1e12 || Math.abs(n) < 1e-6)) return n.toExponential(6)
  return String(Number(n.toPrecision(12)))
}

const results = computed(() => {
  const v = Number(amount.value)
  if (!Number.isFinite(v)) return []
  return domain.value.units.map((u) => ({
    id: u.id,
    label: t(u.labelKey),
    value: fmt(convert(v, domain.value.id, fromUnit.value, u.id)),
    isTarget: u.id === toUnit.value,
  }))
})

/** 复制结果。 */
async function copyResult(row: { label: string; value: string }) {
  try {
    await navigator.clipboard.writeText(`${amount.value} ${fromUnit.value} = ${row.value} ${row.label}`)
    ElMessage.success(t('pages.unitConvert.copied'))
  } catch {
    ElMessage.error(t('pages.unitConvert.copyFailed'))
  }
}

// 人民币大写
const rmbInput = ref('1234.56')
const rmbUpper = computed(() => {
  const n = Number(rmbInput.value)
  if (!Number.isFinite(n)) return t('pages.unitConvert.rmbInvalid')
  if (Math.abs(n) >= 1e16) return t('pages.unitConvert.rmbTooLarge')
  // 🔴 中文大写与英文金额是两种文字体系，按当前语言分支（locale 是响应式的，
  //    切语言时本 computed 会自动重算）
  return locale.value === 'en-US' ? rmbAmountEnglish(n) : rmbUppercase(n)
})
/** 复制 Rmb。 */
async function copyRmb() {
  try {
    await navigator.clipboard.writeText(rmbUpper.value)
    ElMessage.success(t('pages.unitConvert.copied'))
  } catch {
    ElMessage.error(t('pages.unitConvert.copyFailed'))
  }
}

// 大小写
const caseInput = ref('helloWorld Foo bar_baz')
const caseMode = ref<CaseMode>('snake')
const caseOut = computed(() => convertCase(caseInput.value, caseMode.value))
/** 复制大小写。 */
async function copyCase() {
  try {
    await navigator.clipboard.writeText(caseOut.value)
    ElMessage.success(t('pages.unitConvert.copied'))
  } catch {
    ElMessage.error(t('pages.unitConvert.copyFailed'))
  }
}

// 汇率
const rateFrom = ref('CNY')
const rateTo = ref('USD')
const rateAmount = ref(1000)
const rate = ref<number | null>(null)
const rateDate = ref('')
/** 本次汇率是否来自离线缓存（用于在汇率行上标注「缓存」） */
const rateFromCache = ref(false)
const rateLoading = ref(false)
const rateConverted = computed(() => (rate.value === null ? '—' : fmt(Number(rateAmount.value) * rate.value)))

/** 汇率缓存有效期（UX 方案 #9）：汇率日频变化，12 小时内直接用缓存 */
const RATE_CACHE_TTL_MS = 12 * 60 * 60 * 1000

/** 缓存结构：带抓取时间，判断新鲜度用 */
interface RateCache {
  /** 源币种代码（ISO 4217，如 `CNY`） */
  from: string
  /** 目标币种代码，与 `from` 组成唯一匹配键 */
  to: string
  /** 1 单位 `from` 折合多少 `to` */
  rate: number
  /** 汇率数据日期（宿主返回的 `yyyy-MM-dd`，用于展示「更新于」） */
  date: string
  /** 抓取时刻的时间戳（毫秒），与 `RATE_CACHE_TTL_MS` 比对判断是否过期 */
  fetchedAt: number
}

/** 缓存是否对当前币对新鲜可用。 */
function freshRateCache(from: string, to: string): RateCache | null {
  try {
    const cached = JSON.parse(localStorage.getItem('yd-rate-cache') ?? 'null') as RateCache | null
    if (
      cached &&
      cached.from === from &&
      cached.to === to &&
      typeof cached.rate === 'number' &&
      typeof cached.fetchedAt === 'number' &&
      Date.now() - cached.fetchedAt < RATE_CACHE_TTL_MS
    ) {
      return cached
    }
  } catch { /* 忽略坏缓存 */ }
  return null
}

/** 把错误转成可展示文案：宿主回的 `pages.*` 词条 key 要翻译，其余原样展示。 */
function rateErrorMessage(error: unknown): string {
  const message = error instanceof Error ? error.message : String(error)
  return message.startsWith('pages.') ? t(message) : message
}

/** 刷新 Rate。 */
async function refreshRate() {
  rateLoading.value = true
  try {
    // UX 方案 #9：12h 内同币对直接用缓存，不重复打网络
    const cached = freshRateCache(rateFrom.value, rateTo.value)
    if (cached) {
      rate.value = cached.rate
      rateDate.value = cached.date
      rateFromCache.value = true
      return
    }
    const r = await fetchRate(rateFrom.value, rateTo.value)
    rate.value = r.rate
    rateDate.value = r.date
    rateFromCache.value = false
    localStorage.setItem('yd-rate-cache', JSON.stringify({ from: rateFrom.value, to: rateTo.value, rate: r.rate, date: r.date, fetchedAt: Date.now() }))
  } catch (e) {
    ElMessage.error(t('pages.unitConvert.rateFailed', { msg: rateErrorMessage(e) }))
  } finally {
    rateLoading.value = false
  }
}

// 离线缓存：进入时恢复上次汇率（无论新旧 —— 展示值先有着落，标注「缓存」）
try {
  const cached = JSON.parse(localStorage.getItem('yd-rate-cache') ?? 'null')
  if (cached) {
    if (CURRENCIES.includes(cached.from)) rateFrom.value = cached.from
    if (CURRENCIES.includes(cached.to)) rateTo.value = cached.to
    rate.value = cached.rate
    rateDate.value = cached.date
    rateFromCache.value = true
  }
} catch { /* 忽略坏缓存 */ }

watch([rateFrom, rateTo], () => {
  rate.value = null
  rateDate.value = ''
  rateFromCache.value = false
})
</script>

<template>
  <div class="unit-page">
    <el-tabs v-model="activeTab">
      <el-tab-pane :label="t('pages.unitConvert.tabUnit')" name="unit">
        <div class="domain-chips">
          <el-check-tag
            v-for="d in UNIT_DOMAINS"
            :key="d.id"
            :checked="domain.id === d.id"
            @change="switchDomain(d)"
          >{{ t(d.labelKey) }}</el-check-tag>
        </div>
        <div class="conv-bar">
          <el-input-number v-model="amount" :controls="false" class="amount-input mono" />
          <el-select v-model="fromUnit" class="unit-select">
            <el-option v-for="u in domain.units" :key="u.id" :label="t(u.labelKey)" :value="u.id" />
          </el-select>
          <span class="arrow">→</span>
          <el-select v-model="toUnit" class="unit-select">
            <el-option v-for="u in domain.units" :key="u.id" :label="t(u.labelKey)" :value="u.id" />
          </el-select>
        </div>
        <el-table :data="results" size="small" stripe :row-class-name="({ row }: { row: { isTarget: boolean } }) => (row.isTarget ? 'target-row' : '')">
          <el-table-column prop="label" :label="t('pages.unitConvert.colUnit')" width="180" />
          <el-table-column prop="value" :label="t('pages.unitConvert.colResult')">
            <template #default="{ row }"><code class="mono">{{ row.value }}</code></template>
          </el-table-column>
          <el-table-column width="60" align="right">
            <template #default="{ row }">
              <el-button :icon="CopyDocument" text size="small" @click="copyResult(row)" />
            </template>
          </el-table-column>
        </el-table>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.unitConvert.tabRmb')" name="rmb">
        <el-input v-model="rmbInput" size="large" :placeholder="t('pages.unitConvert.rmbPlaceholder')" class="rmb-input mono">
          <template #prepend>¥</template>
        </el-input>
        <div class="rmb-result">
          <code class="mono">{{ rmbUpper }}</code>
          <el-button :icon="CopyDocument" text size="small" @click="copyRmb">{{ t('pages.unitConvert.copy') }}</el-button>
        </div>
        <div class="rmb-examples">
          <el-tag v-for="e in ['0', '1002', '1234.56', '100000000', '0.05', '-88.88']" :key="e" size="small" class="ex-tag" @click="rmbInput = e">{{ e }}</el-tag>
        </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.unitConvert.tabCase')" name="case">
        <el-input v-model="caseInput" type="textarea" :rows="3" :placeholder="t('pages.unitConvert.casePlaceholder')" />
        <div class="case-bar">
          <el-radio-group v-model="caseMode">
            <el-radio-button v-for="m in CASE_MODES" :key="m.id" :value="m.id">{{ t(m.labelKey) }}</el-radio-button>
          </el-radio-group>
          <el-button :icon="CopyDocument" @click="copyCase">{{ t('pages.unitConvert.copyResult') }}</el-button>
        </div>
        <div class="case-out">
          <code class="mono">{{ caseOut }}</code>
        </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.unitConvert.tabRate')" name="rate">
        <div class="rate-bar">
          <el-input-number v-model="rateAmount" :controls="false" class="amount-input mono" />
          <el-select v-model="rateFrom" class="cur-select">
            <el-option v-for="c in CURRENCIES" :key="c" :label="c" :value="c" />
          </el-select>
          <span class="arrow">→</span>
          <el-select v-model="rateTo" class="cur-select">
            <el-option v-for="c in CURRENCIES" :key="c" :label="c" :value="c" />
          </el-select>
          <el-button type="primary" :loading="rateLoading" @click="refreshRate">{{ t('pages.unitConvert.rateFetch') }}</el-button>
        </div>
        <div class="rate-result">
          <code class="mono big">{{ rateAmount }} {{ rateFrom }} = {{ rateConverted }} {{ rateTo }}</code>
          <span v-if="rate" class="mono dim">{{ t('pages.unitConvert.rateLine', { from: rateFrom, rate, to: rateTo, date: rateDate }) }}</span>
          <span v-if="rate && rateFromCache" class="mono dim">{{ t('pages.unitConvert.rateCached') }}</span>
        </div>
        <div class="tip">{{ t('pages.unitConvert.rateTip') }}</div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
.unit-page {
  .domain-chips {
    display: flex;
    gap: 8px;
    flex-wrap: wrap;
    margin-bottom: 14px;
  }

  .conv-bar,
  .rate-bar {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;
    margin-bottom: 14px;

    .amount-input {
      width: 180px;
    }

    .unit-select {
      width: 180px;
    }

    .cur-select {
      width: 100px;
    }

    .arrow {
      color: var(--el-text-color-secondary);
    }
  }

  .mono {
    font-family: Consolas, 'Courier New', monospace;
  }

  :deep(.target-row) {
    background-color: var(--el-color-primary-light-9) !important;
  }

  .rmb-input {
    max-width: 420px;
  }

  .rmb-result {
    margin-top: 14px;
    display: flex;
    align-items: center;
    gap: 10px;

    code {
      font-size: var(--ydl-font-md);
      font-weight: 600;
      word-break: break-all;
    }
  }

  .rmb-examples {
    margin-top: 12px;
    display: flex;
    gap: 8px;
    flex-wrap: wrap;

    .ex-tag {
      cursor: pointer;
    }
  }

  .case-bar {
    display: flex;
    align-items: center;
    gap: 10px;
    flex-wrap: wrap;
    margin: 14px 0;
  }

  .case-out {
    padding: 12px 16px;
    background: var(--el-fill-color-light);
    border-radius: 6px;
    word-break: break-all;
    min-height: 44px;
  }

  .rate-result {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 12px 16px;
    background: var(--el-fill-color-light);
    border-radius: 6px;

    .big {
      font-size: var(--ydl-font-md);
      font-weight: 600;
    }

    .dim {
      color: var(--el-text-color-secondary);
      font-size: var(--ydl-font-xs);
    }
  }

  .tip {
    margin-top: 10px;
    color: var(--el-text-color-secondary);
    font-size: var(--ydl-font-xs);
  }
}
</style>
