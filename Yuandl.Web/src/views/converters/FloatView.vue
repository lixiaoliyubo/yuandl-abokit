<!--
  工具：IEEE754 浮点查看（菜单：转换器）
  路由：/converters/float754
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

/**
 * IEEE754 浮点数查看器 —— 纯前端：十进制 ↔ float32/float64 位模式互拆
 * （符号 / 指数 / 尾数、十六进制位串、特殊值判定），DataView 做位转换保证与 .NET/硬件一致
 */

defineOptions({ name: "converters-float754" });

const { t } = useI18n()

/** 浮点位宽：单精度 32 位 / 双精度 64 位 */
type Width = 32 | 64

/**
 * 位模式的特殊值类别 —— **与语言无关的判定结果**，
 * 显示文案走词条（`pages.float.special.*`）。
 */
type SpecialKind = 'normal' | 'nan' | 'infinity' | 'denormal' | 'zero'

const width = ref<Width>(64)
const input = ref('3.141592653589793')

/* 十进制 → 位 */
interface BitInfo {
  /** 输入能否解析成合法浮点数（false 时其余字段只是占位） */
  valid: boolean
  /** 位模式的十六进制表示，按 32/64 位定宽补零 */
  hex: string
  /** 位模式的二进制串，长度等于当前字宽（32 或 64） */
  bits: string
  /** 符号位，单字符 `0` / `1` */
  sign: string
  /** 阶码位段（8 位或 11 位）的二进制串 */
  exponent: string
  /** 尾数位段（23 位或 52 位）的二进制串 */
  mantissa: string
  /** 阶码按移码解读后的实际值（已减去偏置，即 2 的指数） */
  exponentValue: number
  /** 阶码的原始无符号值（未减偏置，32 位偏置 127、64 位偏置 1023） */
  biasedExponent: number
  /** 特殊值类别（NaN / ±∞ / 次正规数 / ±0 / 常规数） */
  special: SpecialKind
  /** 是否为常规数（阶码既非全 0 也非全 1） */
  isNormal: boolean
  /** 归一化表达式（如 `(-1)^0 × 1.100…₂ × 2^1`）；非常规数时为空串 */
  normalized: string
  /** 位模式按当前精度解码出的实数（float32 会有截断误差） */
  exact: number
}

/** 转换为位。 */
function toBits(decimal: string, w: Width): BitInfo {
  const empty: BitInfo = {
    valid: false, hex: '', bits: '', sign: '0', exponent: '', mantissa: '',
    exponentValue: 0, biasedExponent: 0, special: 'normal', isNormal: false,
    normalized: '', exact: 0,
  }
  const n = Number(decimal.trim())
  if (!Number.isFinite(Number(decimal.trim())) && !/^(nan|infinity|inf)$/i.test(decimal.trim())) return empty

  const buf = new ArrayBuffer(w / 8)
  const view = new DataView(buf)
  if (w === 32) view.setFloat32(0, n)
  else view.setFloat64(0, n)

  const bytes = new Uint8Array(buf)
  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0').toUpperCase()).join('')
  const bits = Array.from(bytes, (b) => b.toString(2).padStart(8, '0')).join('')

  const expBits = w === 32 ? 8 : 11
  const sign = bits[0]
  const exponent = bits.slice(1, 1 + expBits)
  const mantissa = bits.slice(1 + expBits)

  const biased = parseInt(exponent, 2)
  const bias = (1 << (expBits - 1)) - 1
  let special: SpecialKind = 'normal'
  if (biased === (1 << expBits) - 1) special = mantissa.includes('1') ? 'nan' : 'infinity'
  else if (biased === 0) special = mantissa.includes('1') ? 'denormal' : 'zero'
  else special = 'normal'

  const isNormal = special === 'normal'

  // 还原最接近的十进制字面量（区分 float32/64 精度）
  const value = w === 32 ? view.getFloat32(0) : view.getFloat64(0)
  // 规格化形式是**数学表达式**（数据），不翻译
  const normalized = isNormal ? `(-1)^${sign} × 1.${mantissa}₂ × 2^${biased - bias}` : ''

  return {
    valid: true, hex, bits, sign, exponent, mantissa,
    exponentValue: biased === 0 ? 1 - bias : biased - bias,
    biasedExponent: biased, special, isNormal, normalized,
    exact: value,
  }
}

const info = computed(() => toBits(input.value, width.value))

/** 特殊值判定的显示文案（`t` 在 computed 里是响应式的，切语言自动刷新） */
const specialLabel = computed(() => {
  switch (info.value.special) {
    case 'nan':
      return t('pages.float.special.nan')
    case 'infinity':
      return t('pages.float.special.infinity', { sign: info.value.sign === '0' ? '+' : '-' })
    case 'denormal':
      return t('pages.float.special.denormal')
    case 'zero':
      return t('pages.float.special.zero')
    default:
      return t('pages.float.special.normal')
  }
})

/* 位/十六进制 → 十进制 */
const reverseInput = ref('400921FB54442D18')
const reverseResult = computed(() => {
  let raw = reverseInput.value.trim().replace(/^0[xX]/, '').replace(/\s+/g, '')
  let bitsStr = ''
  if (/^[01]+$/.test(raw)) {
    bitsStr = raw
    raw = ''
    // 二进制位串 → 十六进制
    const padded = bitsStr.padStart(Math.ceil(bitsStr.length / 4) * 4, '0')
    let hx = ''
    for (let i = 0; i < padded.length; i += 4) hx += parseInt(padded.slice(i, i + 4), 2).toString(16)
    raw = hx
  }
  if (!/^[0-9a-fA-F]+$/.test(raw) || raw.length === 0) return null
  const w: Width = bitsStr ? ((bitsStr.length === 64 ? 64 : 32) as Width) : raw.length <= 8 ? 32 : 64
  if (!bitsStr && raw.length !== 8 && raw.length !== 16) {
    return { w, error: t('pages.float.hexLengthError', { len: raw.length }) }
  }
  const bytes = new Uint8Array(w / 8)
  const hx = raw.padStart(w / 4, '0').slice(-(w / 4))
  for (let i = 0; i < w / 8; i++) bytes[i] = parseInt(hx.slice(i * 2, i * 2 + 2), 16)
  const view = new DataView(bytes.buffer)
  const value = w === 32 ? view.getFloat32(0) : view.getFloat64(0)
  return { w, value }
})

watch(width, () => ElMessage.info(t('pages.float.switchedTo', { width: width.value })))
</script>

<template>
  <div class="float-page">
    <el-card shadow="never">
      <template #header>{{ t('pages.float.decToBits') }}</template>
      <div class="row">
        <el-radio-group v-model="width">
          <el-radio-button :value="64">{{ t('pages.float.width64') }}</el-radio-button>
          <el-radio-button :value="32">{{ t('pages.float.width32') }}</el-radio-button>
        </el-radio-group>
      </div>
      <div class="row">
        <span class="label">{{ t('pages.float.decimal') }}</span>
        <el-input v-model="input" :placeholder="t('pages.float.decimalPlaceholder')" clearable>
          <template #append>
            <el-button
              @click="input = width === 32 ? '340282346638528859811704183484516925440' : '1.7976931348623157e308'"
            >{{ t('pages.float.maxValue') }}</el-button>
          </template>
        </el-input>
      </div>

      <template v-if="info.valid">
        <div class="bits-visual">
          <span class="seg sign" :style="{ flex: 1 }">{{ info.sign }}</span>
          <span class="seg exp" :style="{ flex: width === 32 ? 8 : 11 }">{{ info.exponent }}</span>
          <span class="seg frac" :style="{ flex: width - 1 - (width === 32 ? 8 : 11) }">{{ info.mantissa }}</span>
        </div>
        <div class="bits-legend">
          <span class="seg sign">{{ t('pages.float.signLegend', { sign: info.sign === '0' ? '+' : '-' }) }}</span>
          <span class="seg exp">
            {{ t('pages.float.expLegend', { exp: info.exponent, biased: info.biasedExponent, value: info.exponentValue }) }}
          </span>
          <span class="seg frac">
            {{ t('pages.float.mantissaLegend', { count: width - 1 - (width === 32 ? 8 : 11) }) }}
          </span>
        </div>

        <div class="kv">
          <div class="k">{{ t('pages.float.hex') }}</div>
          <div class="v mono">{{ info.hex }}</div>
        </div>
        <div class="kv">
          <div class="k">{{ t('pages.float.typeJudge') }}</div>
          <div class="v">{{ specialLabel }}</div>
        </div>
        <div class="kv">
          <div class="k">{{ t('pages.float.normalized') }}</div>
          <div class="v mono">{{ info.normalized || specialLabel }}</div>
        </div>
      </template>
      <el-alert v-else :title="t('pages.float.invalidNumber')" type="error" :closable="false" class="mt" />
    </el-card>

    <el-card shadow="never">
      <template #header>{{ t('pages.float.bitsToDec') }}</template>
      <div class="row">
        <span class="label">{{ t('pages.float.hexOrBits') }}</span>
        <el-input v-model="reverseInput" :placeholder="t('pages.float.hexPlaceholder')" clearable />
      </div>
      <div v-if="reverseResult && 'value' in reverseResult" class="kv mt">
        <div class="k">{{ t('pages.float.parseResult') }}</div>
        <div class="v mono">float{{ reverseResult.w }} = {{ reverseResult.value }}</div>
      </div>
      <el-alert
        v-else-if="reverseResult && 'error' in reverseResult"
        :title="reverseResult.error"
        type="warning"
        :closable="false"
        class="mt"
      />
      <div class="tip">
        {{ t('pages.float.tipWidth') }}
        {{ t('pages.float.tipSpecial') }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.float-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-bottom: 10px;

  .label {
    width: 96px;
    flex-shrink: 0;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    word-break: break-word;
  }
}

.bits-visual {
  display: flex;
  gap: 4px;
  margin: 8px 0 4px;

  .seg {
    padding: 8px 0;
    border-radius: 6px;
    text-align: center;
    font-family: Consolas, monospace;
    font-size: var(--ydl-font-xs);
    letter-spacing: 2px;
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }

  .sign {
    background: var(--el-color-danger-light-7);
    color: var(--el-color-danger);
  }

  .exp {
    background: var(--el-color-warning-light-7);
    color: var(--el-color-warning-dark-2);
  }

  .frac {
    background: var(--el-color-primary-light-7);
    color: var(--el-color-primary);
  }
}

.bits-legend {
  display: flex;
  gap: 4px;
  row-gap: 4px;
  /* 英文比中文长 —— 允许换行，避免图例溢出卡片 */
  flex-wrap: wrap;
  margin-bottom: 12px;

  .seg {
    font-size: var(--ydl-font-xs);
    text-align: center;
    min-width: 0;
    word-break: break-word;
  }

  .sign { color: var(--el-color-danger); }
  .exp { color: var(--el-color-warning-dark-2); }
  .frac { color: var(--el-color-primary); }
}

.kv {
  display: flex;
  gap: 12px;
  padding: 6px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);
  font-size: var(--ydl-font-xs);

  .k {
    width: 90px;
    flex-shrink: 0;
    color: var(--el-text-color-secondary);
    /* 英文标签更长（如 Normalized form）—— 允许折行 */
    word-break: break-word;
  }

  .v {
    word-break: break-all;
  }
}

.mono {
  font-family: Consolas, monospace;
}

.tip {
  margin-top: 8px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.mt {
  margin-top: 10px;
}
</style>
