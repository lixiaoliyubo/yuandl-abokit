<script setup lang="ts">

/**
 * IEEE754 浮点数查看器 —— 纯前端：十进制 ↔ float32/float64 位模式互拆
 * （符号 / 指数 / 尾数、十六进制位串、特殊值判定），DataView 做位转换保证与 .NET/硬件一致
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
defineOptions({ name: "converters-float754" });

type Width = 32 | 64

const width = ref<Width>(64)
const input = ref('3.141592653589793')

/* ---------- 十进制 → 位 ---------- */
interface BitInfo {
  valid: boolean
  hex: string
  bits: string
  sign: string
  exponent: string
  mantissa: string
  exponentValue: number
  biasedExponent: number
  special: string
  normalized: string
}

function toBits(decimal: string, w: Width): BitInfo {
  const empty: BitInfo = {
    valid: false, hex: '', bits: '', sign: '0', exponent: '', mantissa: '',
    exponentValue: 0, biasedExponent: 0, special: '', normalized: '',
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
  let special = ''
  if (biased === (1 << expBits) - 1) special = mantissa.includes('1') ? 'NaN（非数）' : `${sign === '0' ? '+∞' : '-∞'}（无穷大）`
  else if (biased === 0) special = mantissa.includes('1') ? '非规格化数（Denormal，指数固定为最小值）' : '±0'
  else special = '规格化数'

  // 还原最接近的十进制字面量（区分 float32/64 精度）
  const value = w === 32 ? view.getFloat32(0) : view.getFloat64(0)
  const normalized =
    special === '规格化数'
      ? `(-1)^${sign} × 1.${mantissa}₂ × 2^${biased - bias}`
      : special

  return {
    valid: true, hex, bits, sign, exponent, mantissa,
    exponentValue: biased === 0 ? 1 - bias : biased - bias,
    biasedExponent: biased, special, normalized,
    // @ts-expect-error 附加字段
    exact: value,
  }
}

const info = computed(() => toBits(input.value, width.value))

/* ---------- 位/十六进制 → 十进制 ---------- */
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
    return { w, error: `十六进制长度须为 8（float32）或 16（float64）位，当前 ${raw.length}` }
  }
  const bytes = new Uint8Array(w / 8)
  const hx = raw.padStart(w / 4, '0').slice(-(w / 4))
  for (let i = 0; i < w / 8; i++) bytes[i] = parseInt(hx.slice(i * 2, i * 2 + 2), 16)
  const view = new DataView(bytes.buffer)
  const value = w === 32 ? view.getFloat32(0) : view.getFloat64(0)
  return { w, value }
})

watch(width, () => ElMessage.info(`已切换到 float${width.value}`))
</script>

<template>
  <div class="float-page">
    <el-card shadow="never">
      <template #header>十进制 → 位模式</template>
      <div class="row">
        <el-radio-group v-model="width">
          <el-radio-button :value="64">float64 / double（64 位）</el-radio-button>
          <el-radio-button :value="32">float32 / single（32 位）</el-radio-button>
        </el-radio-group>
      </div>
      <div class="row">
        <span class="label">十进制</span>
        <el-input v-model="input" placeholder="如 3.14、-0.1、1e308、nan" clearable>
          <template #append>
            <el-button
              @click="input = width === 32 ? '340282346638528859811704183484516925440' : '1.7976931348623157e308'"
            >最大值</el-button>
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
          <span class="seg sign">符号（{{ info.sign === '0' ? '+' : '-' }}）</span>
          <span class="seg exp">指数（{{ info.exponent }}₂ = {{ info.biasedExponent }}，阶码值 {{ info.exponentValue }}）</span>
          <span class="seg frac">尾数（{{ width - 1 - (width === 32 ? 8 : 11) }} 位）</span>
        </div>

        <div class="kv">
          <div class="k">十六进制</div>
          <div class="v mono">{{ info.hex }}</div>
        </div>
        <div class="kv">
          <div class="k">类型判定</div>
          <div class="v">{{ info.special }}</div>
        </div>
        <div class="kv" v-if="info.normalized">
          <div class="k">规格化形式</div>
          <div class="v mono">{{ info.normalized }}</div>
        </div>
      </template>
      <el-alert v-else title="输入不是合法数字（支持 nan / inf）" type="error" :closable="false" class="mt" />
    </el-card>

    <el-card shadow="never">
      <template #header>位模式 / 十六进制 → 十进制</template>
      <div class="row">
        <span class="label">HEX / 位串</span>
        <el-input v-model="reverseInput" placeholder="如 400921FB54442D18（float64）或 40490FDB（float32）或 64 位二进制串" clearable />
      </div>
      <div v-if="reverseResult && 'value' in reverseResult" class="kv mt">
        <div class="k">解析结果</div>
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
        位宽按输入自动判定：十六进制 8 位 → float32、16 位 → float64；纯 0/1 串按长度（32/64）判定。
        NaN / ±∞ 照常解析。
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
    width: 84px;
    flex-shrink: 0;
    font-size: 13px;
    color: var(--el-text-color-secondary);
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
    font-size: 13px;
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
  margin-bottom: 12px;

  .seg {
    font-size: 12px;
    text-align: center;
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
  font-size: 13px;

  .k {
    width: 90px;
    flex-shrink: 0;
    color: var(--el-text-color-secondary);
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
  font-size: 12px;
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.mt {
  margin-top: 10px;
}
</style>
