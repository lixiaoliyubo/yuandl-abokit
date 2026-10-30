<script setup lang="ts">

/**
 * Base32 / Base58 / Base62 / Base85 编解码
 * ----------------------------------------------------------------------------
 * 与 Base64 页互为补充：这一页管 Base64 **之外**的 Base 家族（都带 Unicode 兜底）。
 * 全部纯前端手写编解码，零依赖：
 *  - Base32（RFC 4648，标准字母表 A-Z2-7，'=' 填充，大小写不敏感、容错忽略空白）
 *  - Base58（Bitcoin 字母表：去掉 0OIl 易混字符，无填充，大数除法按字节流算）
 *  - Base62（0-9A-Za-z，常用于短链 ID，无填充）
 *  - Base85 / Ascii85（Git 与 PDF 用的那套，'z' 压缩全零组、'y' 压缩空格可选）
 *
 * 🔴 Unicode 处理：先把字符串 UTF-8 编码成字节再进 Base 族（与 Base64 页同约定），
 *    解码走 TextDecoder 严格模式回原文，直接换挡不会出现半个汉字。
 */
import { ref, computed, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { useDebounceFn } from '@vueuse/core'
import { CopyDocument, Delete, Document } from '@element-plus/icons-vue'
defineOptions({ name: "encoding-base-family" });

const { t } = useI18n()

type Fam = 'base32' | 'base58' | 'base62' | 'base85'

/**
 * 各 Base 族的展示信息。
 * 🔴 `alphabetKey` / `hintKey` 存的是**词条 key**，不是文案本身 ——
 *    文案在 `locales/pages/baseFamily.ts` 的 `baseFamily` 命名空间下。
 *    `label`（Base32 / Base58 …）是产品名式技术名词，两种语言一致，不翻译。
 */
const FAMILIES: ReadonlyArray<{ value: Fam; label: string; alphabetKey: string; hintKey: string }> = [
  { value: 'base32', label: 'Base32', alphabetKey: 'pages.baseFamily.alphabet.base32', hintKey: 'pages.baseFamily.famHint.base32' },
  { value: 'base58', label: 'Base58', alphabetKey: 'pages.baseFamily.alphabet.base58', hintKey: 'pages.baseFamily.famHint.base58' },
  { value: 'base62', label: 'Base62', alphabetKey: 'pages.baseFamily.alphabet.base62', hintKey: 'pages.baseFamily.famHint.base62' },
  { value: 'base85', label: 'Base85', alphabetKey: 'pages.baseFamily.alphabet.base85', hintKey: 'pages.baseFamily.famHint.base85' },
]

const input = ref('')
const family = ref<Fam>('base58')
const direction = ref<'encode' | 'decode'>('encode')
const output = ref('')
const stats = computed(() => {
  const n = output.value.length
  const src = input.value.length
  if (!n || !src) return ''
  const ratio = (n / src * 100).toFixed(1)
  return t('pages.baseFamily.stats', { src, n, ratio })
})

/* ------------------------------ 字节级编解码 ------------------------------ */
const A32 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
const A58 = '123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz'
const A62 = '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz'

/** 返回 UTF-8 字节。 */
function utf8Bytes(s: string): Uint8Array {
  return new TextEncoder().encode(s)
}

/** 由 UTF-8 得到字节。 */
function bytesFromUtf8(b: Uint8Array): string {
  return new TextDecoder('utf-8', { fatal: true }).decode(b)
}

/** 编码 Base32。 */
function encodeBase32(bytes: Uint8Array): string {
  let out = ''
  let bits = 0
  let value = 0
  for (const b of bytes) {
    value = (value << 8) | b
    bits += 8
    while (bits >= 5) {
      out += A32[(value >>> (bits - 5)) & 31]
      bits -= 5
    }
  }
  if (bits > 0) {
    out += A32[(value << (5 - bits)) & 31]
  }
  while (out.length % 8 !== 0) out += '='
  return out
}

/** 解码 Base32。 */
function decodeBase32(s: string): Uint8Array {
  const clean = s.replace(/[\s-]/g, '').replace(/=+$/, '').toUpperCase()
  const bytes: number[] = []
  let bits = 0
  let value = 0
  for (const ch of clean) {
    const idx = A32.indexOf(ch)
    if (idx < 0) throw new Error(t('pages.baseFamily.errBadChar32', { ch }))
    value = (value << 5) | idx
    bits += 5
    if (bits >= 8) {
      bytes.push((value >>> (bits - 8)) & 0xff)
      bits -= 8
    }
  }
  return new Uint8Array(bytes)
}

/** Base58：把字节流看作大端大整数，反复除 58 取余（按 256 进制手算） */
function encodeBase58(bytes: Uint8Array): string {
  if (bytes.length === 0) return ''
  // 前导零 → '1'
  let zeros = 0
  while (zeros < bytes.length && bytes[zeros] === 0) zeros++
  const digits: number[] = []
  for (let i = zeros; i < bytes.length; i++) {
    let carry = bytes[i]
    for (let j = 0; j < digits.length; j++) {
      carry += digits[j] << 8
      digits[j] = carry % 58
      carry = (carry / 58) | 0
    }
    while (carry > 0) {
      digits.push(carry % 58)
      carry = (carry / 58) | 0
    }
  }
  let out = '1'.repeat(zeros)
  for (let i = digits.length - 1; i >= 0; i--) out += A58[digits[i]]
  return out || (zeros ? '1'.repeat(zeros) : '')
}

/** 解码 Base58。 */
function decodeBase58(s: string): Uint8Array {
  const clean = s.replace(/\s/g, '')
  if (!clean) return new Uint8Array(0)
  let zeros = 0
  while (zeros < clean.length && clean[zeros] === '1') zeros++
  const bytes: number[] = []
  for (let i = zeros; i < clean.length; i++) {
    const v = A58.indexOf(clean[i])
    if (v < 0) throw new Error(t('pages.baseFamily.errBadChar58', { ch: clean[i] }))
    let carry = v
    for (let j = 0; j < bytes.length; j++) {
      carry += bytes[j] * 58
      bytes[j] = carry & 0xff
      carry >>= 8
    }
    while (carry > 0) {
      bytes.push(carry & 0xff)
      carry >>= 8
    }
  }
  // 大端还原：bytes 目前是低位在前
  const out = new Uint8Array(zeros + bytes.length)
  for (let i = 0; i < bytes.length; i++) out[out.length - 1 - i] = bytes[i]
  return out
}

/** 编码 Base62。 */
function encodeBase62(bytes: Uint8Array): string {
  if (bytes.length === 0) return ''
  let zeros = 0
  while (zeros < bytes.length && bytes[zeros] === 0) zeros++
  const digits: number[] = []
  for (let i = zeros; i < bytes.length; i++) {
    let carry = bytes[i]
    for (let j = 0; j < digits.length; j++) {
      carry += digits[j] << 8
      digits[j] = carry % 62
      carry = (carry / 62) | 0
    }
    while (carry > 0) {
      digits.push(carry % 62)
      carry = (carry / 62) | 0
    }
  }
  let out = '0'.repeat(zeros)
  for (let i = digits.length - 1; i >= 0; i--) out += A62[digits[i]]
  return out || (zeros ? '0'.repeat(zeros) : '')
}

/** 解码 Base62。 */
function decodeBase62(s: string): Uint8Array {
  const clean = s.replace(/\s/g, '')
  if (!clean) return new Uint8Array(0)
  let zeros = 0
  while (zeros < clean.length && clean[zeros] === '0') zeros++
  const bytes: number[] = []
  for (let i = zeros; i < clean.length; i++) {
    const v = A62.indexOf(clean[i])
    if (v < 0) throw new Error(t('pages.baseFamily.errBadChar62', { ch: clean[i] }))
    let carry = v
    for (let j = 0; j < bytes.length; j++) {
      carry += bytes[j] * 62
      bytes[j] = carry & 0xff
      carry >>= 8
    }
    while (carry > 0) {
      bytes.push(carry & 0xff)
      carry >>= 8
    }
  }
  const out = new Uint8Array(zeros + bytes.length)
  for (let i = 0; i < bytes.length; i++) out[out.length - 1 - i] = bytes[i]
  return out
}

/** Ascii85：4 字节组 → 5 个字符；全零组用 'z'；末尾不足 4 字节按零补齐并截短 */
function encodeBase85(bytes: Uint8Array): string {
  let out = ''
  let i = 0
  while (i < bytes.length) {
    if (i + 4 <= bytes.length && bytes[i] === 0 && bytes[i + 1] === 0 && bytes[i + 2] === 0 && bytes[i + 3] === 0) {
      out += 'z'
      i += 4
      continue
    }
    const chunk = [bytes[i] ?? 0, bytes[i + 1] ?? 0, bytes[i + 2] ?? 0, bytes[i + 3] ?? 0]
    let n = 0
    for (const b of chunk) n = n * 256 + b
    const five: string[] = new Array(5)
    for (let j = 4; j >= 0; j--) {
      five[j] = String.fromCharCode(n % 85 + 33)
      n = (n / 85) | 0
    }
    const remaining = bytes.length - i
    out += remaining >= 4 ? five.join('') : five.slice(0, remaining + 1).join('')
    i += 4
  }
  return out
}

/** 解码 Base85。 */
function decodeBase85(s: string): Uint8Array {
  const clean = s.replace(/\s+/g, '').replace(/^<~|~>$/g, '')
  const bytes: number[] = []
  let i = 0
  while (i < clean.length) {
    if (clean[i] === 'z') {
      bytes.push(0, 0, 0, 0)
      i++
      continue
    }
    const group: number[] = []
    let j = i
    while (j < clean.length && group.length < 5 && clean[j] !== 'z') {
      const v = clean.charCodeAt(j) - 33
      if (v < 0 || v > 84) throw new Error(t('pages.baseFamily.errBadChar85', { ch: clean[j] }))
      group.push(v)
      j++
    }
    i = j
    // 不足 5 位按 'u'（84）补齐
    const padded = [...group]
    while (padded.length < 5) padded.push(84)
    let n = 0
    for (const v of padded) n = n * 85 + v
    if (n > 0xffffffff) throw new Error(t('pages.baseFamily.errOverflow85'))
    const quad = [(n >>> 24) & 0xff, (n >>> 16) & 0xff, (n >>> 8) & 0xff, n & 0xff]
    const keep = group.length - 1 // n 个字符编码 n-1 字节
    if (keep > 0) bytes.push(...quad.slice(0, keep))
  }
  return new Uint8Array(bytes)
}

/* ------------------------------ 派发 ------------------------------ */
const ENCODERS: Record<Fam, (b: Uint8Array) => string> = {
  base32: encodeBase32,
  base58: encodeBase58,
  base62: encodeBase62,
  base85: encodeBase85,
}
const DECODERS: Record<Fam, (s: string) => Uint8Array> = {
  base32: decodeBase32,
  base58: decodeBase58,
  base62: decodeBase62,
  base85: decodeBase85,
}

/** 运行目标。 */
function run() {
  const src = input.value
  if (!src.trim()) {
    output.value = ''
    return
  }
  try {
    if (direction.value === 'encode') {
      output.value = ENCODERS[family.value](utf8Bytes(src))
    } else {
      output.value = bytesFromUtf8(DECODERS[family.value](src))
    }
  } catch (e) {
    output.value = ''
    const msg = e instanceof Error ? e.message : String(e)
    // 解码失败常见于：不是 UTF-8 文本 / 非法字符 —— 给可操作的提示
    ElMessage.error(msg)
  }
}

const onInput = useDebounceFn(run, 200)
watch([family, direction], run)

/** 复制输出。 */
async function copyOut() {
  if (!output.value) return
  await navigator.clipboard.writeText(output.value)
  ElMessage.success(t('pages.baseFamily.copied'))
}

/** 返回交换。 */
function swap() {
  if (!output.value) return
  input.value = output.value
  direction.value = direction.value === 'encode' ? 'decode' : 'encode'
}

const SAMPLES: Record<Fam, string> = {
  base32: t('pages.baseFamily.sampleHello'),
  base58: t('pages.baseFamily.sampleHello'),
  base62: t('pages.baseFamily.sampleHello'),
  base85: t('pages.baseFamily.sampleHello'),
}

/** 处理填充值示例。 */
function fillSample() {
  input.value = SAMPLES[family.value]
  direction.value = 'encode'
  run()
}
</script>

<template>
  <div class="b32-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <span class="title">{{ t('pages.baseFamily.title') }}</span>
          <span class="hint">{{ t('pages.baseFamily.hint') }}</span>
        </div>
      </template>

      <div class="toolbar">
        <el-radio-group v-model="family">
          <el-radio-button v-for="f in FAMILIES" :key="f.value" :value="f.value">{{ f.label }}</el-radio-button>
        </el-radio-group>
        <el-radio-group v-model="direction">
          <el-radio-button value="encode">{{ t('pages.baseFamily.dirEncode') }}</el-radio-button>
          <el-radio-button value="decode">{{ t('pages.baseFamily.dirDecode') }}</el-radio-button>
        </el-radio-group>
        <el-button size="small" :icon="Document" @click="fillSample">{{ t('pages.baseFamily.sample') }}</el-button>
        <span class="grow" />
        <span class="alphabet mono">{{ t(FAMILIES.find((f) => f.value === family)!.alphabetKey) }}</span>
      </div>
      <div class="fam-hint">{{ t(FAMILIES.find((f) => f.value === family)!.hintKey) }}</div>

      <div class="grid">
        <div class="pane">
          <div class="pane-head">
            <span>{{ direction === 'encode' ? t('pages.baseFamily.panePlain') : t('pages.baseFamily.paneCipher') }}</span>
            <el-button size="small" link :icon="Delete" @click="input = ''; output = ''">{{ t('pages.baseFamily.clear') }}</el-button>
          </div>
          <el-input
            v-model="input"
            type="textarea"
            :rows="10"
            class="mono"
            :placeholder="direction === 'encode' ? t('pages.baseFamily.placeholderEncode') : t('pages.baseFamily.placeholderDecode')"
            @input="onInput"
          />
        </div>
        <div class="mid-col">
          <!--
            🔴 方向按钮用**插槽文本**而不是 :icon 属性：
               :icon 接收的是组件（或已注册的图标名），传 "→" 这种字符串会被当成
               组件名去解析 → 解析不到就渲染成「一个没有任何图标的蓝色圆钮」。
          -->
          <el-button type="primary" circle @click="run">{{ direction === 'encode' ? '→' : '←' }}</el-button>
          <el-button circle @click="swap" :title="t('pages.baseFamily.swapTitle')">⇄</el-button>
        </div>
        <div class="pane">
          <div class="pane-head">
            <span>{{ direction === 'encode' ? t('pages.baseFamily.paneCipher') : t('pages.baseFamily.panePlain') }}</span>
            <el-button size="small" link type="primary" :icon="CopyDocument" @click="copyOut">{{ t('pages.baseFamily.copy') }}</el-button>
          </div>
          <el-input
            v-model="output"
            type="textarea"
            :rows="10"
            class="mono"
            readonly
            :placeholder="t('pages.baseFamily.resultPlaceholder')"
          />
        </div>
      </div>
      <div class="foot-note">
        <span v-if="stats">{{ stats }}</span>
        <span v-else>{{ t('pages.baseFamily.footNote') }}</span>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.b32-page {
  // 页面根容器撑满滚动区：卡片的百分比高度需要一个确定高度作参照
  height: 100%;
}
.main-card {
  // 🔴 随窗口自适应：卡片占满页面可用宽高（原 `max-width + margin:0 auto` 会把它钉死），
  //    并且整条链路都转成纵向 flex —— 卡片 → 内容区 → 栅格 → 两个 textarea 逐级分高度，
  //    窗口变高时输入/输出框跟着变高，而不是永远 10 行。
  height: 100%;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
    // 🔴 flex 子项默认 min-height:auto，会被内容撑破导致外层出现滚动条
    min-height: 0;
  }
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}
.head .title {
  font-size: var(--yd-font-md);
  font-weight: var(--yd-weight-semibold);
  color: var(--el-text-color-primary);
}
.head .hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.mono {
  font-family: var(--yd-font-mono);
}
.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}
.grow {
  flex: 1;
}
.alphabet {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.fam-hint {
  margin-top: 6px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}
.grid {
  margin-top: 12px;
  display: grid;
  grid-template-columns: 1fr auto 1fr;
  gap: 12px;
  align-items: stretch;
  // 吃掉卡片里除工具条/说明之外的全部剩余高度
  flex: 1;
  min-height: 0;
}
// 左右两栏：标题行固定，输入框吃掉剩余高度
.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-textarea) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
  }

  // 🔴 EP 会按 `rows` 给 textarea 写死一个内联 min-height，
  //    这里必须 !important 才能覆盖内联样式，让高度由 flex 决定。
  :deep(.el-textarea__inner) {
    flex: 1;
    min-height: 0 !important;
    // 高度已由布局自适应，去掉右下角手动拖拽柄（否则会与 flex 高度打架）
    resize: none;
  }
}
.mid-col {
  display: flex;
  flex-direction: column;
  // 🔴 必须显式 align-items: center：默认 stretch 会把圆形按钮拉成横条/贴左，
  //    这就是「按钮没有左右居中」的根因。
  align-items: center;
  justify-content: center;
  gap: 8px;

  // 两枚圆形按钮统一成等宽等高、内容居中（箭头是文字，需要压平行高）
  :deep(.el-button.is-circle) {
    width: 34px;
    height: 34px;
    padding: 0;
    font-size: var(--yd-font-md);
    line-height: 1;
  }

  // 🔴 EP 有 `.el-button + .el-button { margin-left: 12px }`（横向排列的默认间距），
  //    这里是纵向堆叠，那条左外边距会把第二枚按钮顶偏 6px —— 必须清零。
  :deep(.el-button + .el-button) {
    margin-left: 0;
  }
}
.pane-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 6px;
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}
.foot-note {
  margin-top: 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
</style>
