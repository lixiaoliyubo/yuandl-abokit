<script setup lang="ts">

/**
 * 单位换算大全 —— 10 域换算 + 人民币大写 + 大小写转换 + 汇率换算
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument } from '@element-plus/icons-vue'
import { useI18n } from 'vue-i18n'
import {
  UNIT_DOMAINS, convert, rmbAmountEnglish, rmbUppercase, convertCase, CASE_MODES, fetchRate, CURRENCIES, type CaseMode,
} from '@/utils/unitConvert'
defineOptions({ name: "converters-unit-convert" });

const activeTab = ref('unit')

// ---------- 单位换算 ----------
const domain = ref(UNIT_DOMAINS[0]!)
const fromUnit = ref(UNIT_DOMAINS[0]!.units[0]!.id)
const toUnit = ref(UNIT_DOMAINS[0]!.units[2]!.id)
const amount = ref(1)

function switchDomain(d: typeof UNIT_DOMAINS[number]) {
  domain.value = d
  fromUnit.value = d.units[0]!.id
  toUnit.value = d.units[Math.min(2, d.units.length - 1)]!.id
}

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
    label: u.label,
    value: fmt(convert(v, domain.value.id, fromUnit.value, u.id)),
    isTarget: u.id === toUnit.value,
  }))
})

async function copyResult(row: { label: string; value: string }) {
  try {
    await navigator.clipboard.writeText(`${amount.value} ${fromUnit.value} = ${row.value} ${row.label}`)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}

// ---------- 人民币大写 ----------
const { locale } = useI18n()
const isEnLocale = computed(() => locale.value === 'en-US')
const rmbInput = ref('1234.56')
/**
 * 🔴 中文大写（壹贰叁…元整）是**中文特有**的记法，英文界面里既看不懂也不该出现
 *    → en-US 下改用英文金额写法（"One Thousand Two Hundred … Only"）。
 */
const rmbUpper = computed(() => {
  const n = Number(rmbInput.value)
  if (!Number.isFinite(n)) return '请输入有效金额'
  if (Math.abs(n) >= 1e16) return '金额过大（超出常见记账范围）'
  return isEnLocale.value ? rmbAmountEnglish(n) : rmbUppercase(n)
})
async function copyRmb() {
  try {
    await navigator.clipboard.writeText(rmbUpper.value)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}

// ---------- 大小写 ----------
const caseInput = ref('helloWorld Foo bar_baz')
const caseMode = ref<CaseMode>('snake')
const caseOut = computed(() => convertCase(caseInput.value, caseMode.value))
async function copyCase() {
  try {
    await navigator.clipboard.writeText(caseOut.value)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}

// ---------- 汇率 ----------
const rateFrom = ref('CNY')
const rateTo = ref('USD')
const rateAmount = ref(1000)
const rate = ref<number | null>(null)
const rateDate = ref('')
const rateLoading = ref(false)
const rateConverted = computed(() => (rate.value === null ? '—' : fmt(Number(rateAmount.value) * rate.value)))

async function refreshRate() {
  rateLoading.value = true
  try {
    const r = await fetchRate(rateFrom.value, rateTo.value)
    rate.value = r.rate
    rateDate.value = r.date
    localStorage.setItem('yd-rate-cache', JSON.stringify({ from: rateFrom.value, to: rateTo.value, rate: r.rate, date: r.date }))
  } catch (e) {
    ElMessage.error(`获取汇率失败：${(e as Error).message}`)
  } finally {
    rateLoading.value = false
  }
}

// 离线缓存：进入时恢复上次汇率
try {
  const cached = JSON.parse(localStorage.getItem('yd-rate-cache') ?? 'null')
  if (cached) {
    if (CURRENCIES.includes(cached.from)) rateFrom.value = cached.from
    if (CURRENCIES.includes(cached.to)) rateTo.value = cached.to
    rate.value = cached.rate
    rateDate.value = `${cached.date}（缓存）`
  }
} catch { /* 忽略坏缓存 */ }

watch([rateFrom, rateTo], () => {
  rate.value = null
  rateDate.value = ''
})
</script>

<template>
  <div class="unit-page">
    <el-tabs v-model="activeTab">
      <el-tab-pane label="单位换算" name="unit">
        <div class="domain-chips">
          <el-check-tag
            v-for="d in UNIT_DOMAINS"
            :key="d.id"
            :checked="domain.id === d.id"
            @change="switchDomain(d)"
          >{{ d.label }}</el-check-tag>
        </div>
        <div class="conv-bar">
          <el-input-number v-model="amount" :controls="false" class="amount-input mono" />
          <el-select v-model="fromUnit" class="unit-select">
            <el-option v-for="u in domain.units" :key="u.id" :label="u.label" :value="u.id" />
          </el-select>
          <span class="arrow">→</span>
          <el-select v-model="toUnit" class="unit-select">
            <el-option v-for="u in domain.units" :key="u.id" :label="u.label" :value="u.id" />
          </el-select>
        </div>
        <el-table :data="results" size="small" stripe :row-class-name="({ row }: { row: { isTarget: boolean } }) => (row.isTarget ? 'target-row' : '')">
          <el-table-column prop="label" label="单位" width="180" />
          <el-table-column prop="value" label="换算结果">
            <template #default="{ row }"><code class="mono">{{ row.value }}</code></template>
          </el-table-column>
          <el-table-column width="60" align="right">
            <template #default="{ row }">
              <el-button :icon="CopyDocument" text size="small" @click="copyResult(row)" />
            </template>
          </el-table-column>
        </el-table>
      </el-tab-pane>

      <el-tab-pane label="人民币大写" name="rmb">
        <el-input v-model="rmbInput" size="large" placeholder="如 1234.56" class="rmb-input mono">
          <template #prepend>¥</template>
        </el-input>
        <div class="rmb-result">
          <code class="mono">{{ rmbUpper }}</code>
          <el-button :icon="CopyDocument" text size="small" @click="copyRmb">复制</el-button>
        </div>
        <div class="rmb-examples">
          <el-tag v-for="e in ['0', '1002', '1234.56', '100000000', '0.05', '-88.88']" :key="e" size="small" class="ex-tag" @click="rmbInput = e">{{ e }}</el-tag>
        </div>
      </el-tab-pane>

      <el-tab-pane label="大小写转换" name="case">
        <el-input v-model="caseInput" type="textarea" :rows="3" placeholder="输入英文，支持 mixedCase / snake_case / kebab-case 互相转换" />
        <div class="case-bar">
          <el-radio-group v-model="caseMode">
            <el-radio-button v-for="m in CASE_MODES" :key="m.id" :value="m.id">{{ m.label }}</el-radio-button>
          </el-radio-group>
          <el-button :icon="CopyDocument" @click="copyCase">复制结果</el-button>
        </div>
        <div class="case-out">
          <code class="mono">{{ caseOut }}</code>
        </div>
      </el-tab-pane>

      <el-tab-pane label="汇率换算" name="rate">
        <div class="rate-bar">
          <el-input-number v-model="rateAmount" :controls="false" class="amount-input mono" />
          <el-select v-model="rateFrom" class="cur-select">
            <el-option v-for="c in CURRENCIES" :key="c" :label="c" :value="c" />
          </el-select>
          <span class="arrow">→</span>
          <el-select v-model="rateTo" class="cur-select">
            <el-option v-for="c in CURRENCIES" :key="c" :label="c" :value="c" />
          </el-select>
          <el-button type="primary" :loading="rateLoading" @click="refreshRate">获取汇率</el-button>
        </div>
        <div class="rate-result">
          <code class="mono big">{{ rateAmount }} {{ rateFrom }} = {{ rateConverted }} {{ rateTo }}</code>
          <span v-if="rate" class="mono dim">1 {{ rateFrom }} = {{ rate }} {{ rateTo }}（{{ rateDate }}）</span>
        </div>
        <div class="tip">汇率来自 frankfurter.app（欧洲央行数据，工作日更新），上次结果已缓存供离线参考</div>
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
      font-size: 17px;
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
      font-size: 16px;
      font-weight: 600;
    }

    .dim {
      color: var(--el-text-color-secondary);
      font-size: 12px;
    }
  }

  .tip {
    margin-top: 10px;
    color: var(--el-text-color-secondary);
    font-size: 12px;
  }
}
</style>
