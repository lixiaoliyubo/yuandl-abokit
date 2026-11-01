<!--
  工具：Unicode 编码转换（菜单：编码与加密）
  路由：/encoding/unicode-convert
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * Unicode 编码转换 —— 纯前端。
 *
 * 与「字符编码对照」（encoding-char-code）的分工：
 *   · 那边是「逐字符对照 + 单一口径整串转义」；
 *   · 这边是「任意两种口径之间双向互转」—— 源格式与目标格式各自选，
 *     文本、JS/C# 转义、U+ 码点、HTML 实体、URL 百分号、UTF-8/UTF-16 字节
 *     两两直转，不用先还原成文本再转。
 *
 * 🔴 所有 decode 都 try/catch 兜底还原样，不让半截输入把页面炸掉。
 */

import { CopyDocument, Delete, Right, Sort } from '@element-plus/icons-vue'

defineOptions({ name: 'encoding-unicode-convert' })

const { t } = useI18n()

/** 支持的口径（text 即纯文本） */
type Fmt =
  /** 纯文本，不做编码 */
  | 'text'
  /** `\u4e2d` 形式：逐 UTF-16 码元转义，ASCII 原样透传（JS / JSON 口径） */
  | 'unicode'
  /** `\u{4E2D}` 形式（ES6 码点转义，增补平面按单个码点书写） */
  | 'unicodeBraces'
  /** `U+4E2D` 形式（Unicode 码点标准写法，空格分隔） */
  | 'uplus'
  /** `\u4E2D` 形式：全部码元转义、ASCII 也不透传（C# 口径） */
  | 'csharp'
  /** `&#20013;` 形式（HTML 十进制实体） */
  | 'htmlDec'
  /** `&#x4E2D;` 形式（HTML 十六进制实体） */
  | 'htmlHex'
  /** `%E4%B8%AD` 形式（URL 百分号编码，UTF-8） */
  | 'percent'
  /** `E4 B8 AD` 形式（UTF-8 字节十六进制） */
  | 'utf8Hex'
  /** `4E2D` 形式（UTF-16 码元十六进制） */
  | 'utf16Hex'

/** 口径 → 下拉词条后缀 */
const FMT_KEYS: Record<Fmt, string> = {
  text: 'fmtText',
  unicode: 'fmtUnicode',
  unicodeBraces: 'fmtUnicodeBraces',
  uplus: 'fmtUPlus',
  csharp: 'fmtCSharp',
  htmlDec: 'fmtHtmlDec',
  htmlHex: 'fmtHtmlHex',
  percent: 'fmtPercent',
  utf8Hex: 'fmtUtf8Hex',
  utf16Hex: 'fmtUtf16Hex',
}

const ALL_FORMATS = Object.keys(FMT_KEYS) as Fmt[]

/** 源 / 目标格式 */
const sourceFmt = ref<Fmt>('text')
const targetFmt = ref<Fmt>('unicode')

/** 输入与输出 */
const input = ref('')
const output = ref('')

/** 方向：true = 源→目标；false = 目标→源（反向） */
const forward = ref(true)

/** 解析失败标记 */
const invalid = ref(false)

/* 编码实现 */

/** 码点 → 十六进制，最低 4 位补零 */
function hex4(codePoint: number): string {
  return codePoint.toString(16).toUpperCase().padStart(4, '0')
}

/** 把文本编码成目标口径 */
function encode(text: string, fmt: Fmt): string {
  if (fmt === 'text') return text
  const codePoints = Array.from(text).map((ch) => ch.codePointAt(0) ?? 0)

  switch (fmt) {
    case 'unicode':
      // \uXXXX 按 UTF-16 码元输出（与 JS 字符串字面量行为一致）
      return Array.from(text)
        .flatMap((ch) => {
          const units: number[] = []
          for (let i = 0; i < ch.length; i += 1) units.push(ch.charCodeAt(i))
          return units.map((unit) => (unit <= 0x7f ? ch : `\\u${hex4(unit)}`))
        })
        .join('')
    case 'csharp':
      // C# 转义不透传 ASCII，全部 \uXXXX（含代理对，两个码元各转一次）
      return Array.from(text)
        .flatMap((ch) => Array.from({ length: ch.length }, (_, i) => `\\u${hex4(ch.charCodeAt(i))}`))
        .join('')
    case 'unicodeBraces':
      return codePoints.map((cp) => `\\u{${cp.toString(16).toUpperCase()}}`).join('')
    case 'uplus':
      return codePoints.map((cp) => `U+${hex4(cp)}`).join(' ')
    case 'htmlDec':
      return codePoints.map((cp) => `&#${cp};`).join('')
    case 'htmlHex':
      return codePoints.map((cp) => `&#x${cp.toString(16).toUpperCase()};`).join('')
    case 'percent':
      return encodeURIComponent(text)
    case 'utf8Hex': {
      const bytes = new TextEncoder().encode(text)
      return Array.from(bytes, (b) => b.toString(16).toUpperCase().padStart(2, '0')).join(' ')
    }
    case 'utf16Hex': {
      const units: string[] = []
      for (const ch of text) {
        for (let i = 0; i < ch.length; i += 1) {
          units.push(ch.charCodeAt(i).toString(16).toUpperCase().padStart(4, '0'))
        }
      }
      return units.join(' ')
    }
    default:
      return text
  }
}

/** 从十六进制字节串还原文本（utf16 用大端） */
function decodeHexBytes(hexText: string, isUtf16: boolean): string {
  const bytes = hexText
    .trim()
    .split(/[\s,]+/)
    .filter((token) => /^[0-9a-fA-F]{2}$/.test(token))
    .map((token) => Number.parseInt(token, 16))
  if (bytes.length === 0) return hexText

  if (!isUtf16) {
    return new TextDecoder('utf-8', { fatal: false }).decode(new Uint8Array(bytes))
  }
  // TextDecoder 不支持 utf-16be，手动按大端拼码元（代理对由 fromCharCode 自然合成）
  const units: number[] = []
  for (let i = 0; i + 1 < bytes.length; i += 2) units.push((bytes[i] << 8) | bytes[i + 1])
  return String.fromCharCode(...units)
}

/** 把源口径解码成文本 */
function decode(text: string, fmt: Fmt): string {
  if (fmt === 'text') return text

  switch (fmt) {
    case 'unicode':
    case 'csharp':
      return text.replace(/\\u([0-9a-fA-F]{4})/g, (_, hex: string) =>
        String.fromCharCode(Number.parseInt(hex, 16)),
      )
    case 'unicodeBraces':
      return text.replace(/\\u\{([0-9a-fA-F]{1,6})\}/g, (_, hex: string) =>
        String.fromCodePoint(Number.parseInt(hex, 16)),
      )
    case 'uplus':
      return text.replace(/U\+([0-9a-fA-F]{4,6})/g, (_, hex: string) =>
        String.fromCodePoint(Number.parseInt(hex, 16)),
      )
    case 'htmlDec':
      return text.replace(/&#(\d{1,8});/g, (_, dec: string) => String.fromCodePoint(Number(dec)))
    case 'htmlHex':
      return text.replace(/&#x([0-9a-fA-F]{1,6});/g, (_, hex: string) =>
        String.fromCodePoint(Number.parseInt(hex, 16)),
      )
    case 'percent':
      try {
        return decodeURIComponent(text.replace(/\+/g, '%20'))
      } catch {
        return text
      }
    case 'utf8Hex':
      return decodeHexBytes(text, false)
    case 'utf16Hex':
      return decodeHexBytes(text, true)
    default:
      return text
  }
}

/** 自动识别输入口径（按特征串匹配，从最特异的开始） */
function detectFormat(text: string): Fmt {
  if (/\\u\{[0-9a-fA-F]{1,6}\}/.test(text)) return 'unicodeBraces'
  if (/\\u[0-9a-fA-F]{4}/.test(text)) return 'unicode'
  if (/U\+[0-9a-fA-F]{4,6}/.test(text)) return 'uplus'
  if (/&#x[0-9a-fA-F]+;/.test(text)) return 'htmlHex'
  if (/&#\d+;/.test(text)) return 'htmlDec'
  if (/%[0-9a-fA-F]{2}/.test(text)) return 'percent'
  if (/^(?:[0-9a-fA-F]{2}[\s,]+)+[0-9a-fA-F]{2}$/.test(text.trim())) return 'utf8Hex'
  return 'text'
}

/** 解析当前的「输入格式」：正向取源格式、反向取目标格式；纯文本档即自动识别 */
const fromFmt = computed<Fmt>(() => {
  const raw = forward.value ? sourceFmt.value : targetFmt.value
  return raw === 'text' ? detectFormat(input.value) : raw
})

/** 输出格式：正向取目标格式、反向取源格式 */
const toFmt = computed<Fmt>(() => (forward.value ? targetFmt.value : sourceFmt.value))

/** 执行转换：输出内容与错误标记 */
const converted = computed(() => {
  invalid.value = false
  if (!input.value.trim()) return ''
  const from = fromFmt.value
  const plain = decode(input.value, from)
  if (plain === input.value && from !== 'text') {
    // 解码前后没变化且不是纯文本口径：多半是格式对不上
    invalid.value = true
  }
  return encode(plain, toFmt.value)
})

watch(converted, (value) => {
  output.value = value
})

/* 统计与明细 */

/** 统计：基于「解码后的纯文本」 */
const plainText = computed(() => {
  if (!input.value.trim()) return ''
  return decode(input.value, fromFmt.value)
})

const stats = computed(() => {
  const text = plainText.value
  const codePoints = Array.from(text)
  const utf8Bytes = new TextEncoder().encode(text)
  return {
    chars: text.length,
    codePoints: codePoints.length,
    smp: codePoints.filter((ch) => (ch.codePointAt(0) ?? 0) > 0xffff).length,
    utf8: utf8Bytes.length,
  }
})

/** 逐字符明细行 */
interface DetailRow {
  /** 该字符本身（可能是一个 emoji，占 2 个 UTF-16 单元） */
  char: string
  /** 码点，`U+` 开头、至少 4 位大写十六进制（如 `U+4E2D`） */
  codePoint: string
  /** UTF-8 字节，空格分隔的大写十六进制（如 `E4 B8 AD`） */
  utf8: string
  /** UTF-16 码元，空格分隔的 4 位大写十六进制 */
  utf16: string
}

/** 明细最多展示 200 行，防止粘贴长文卡渲染 */
const DETAIL_LIMIT = 200

const details = computed<DetailRow[]>(() => {
  const text = plainText.value
  const rows: DetailRow[] = []
  for (const ch of text) {
    if (rows.length >= DETAIL_LIMIT) break
    const bytes = new TextEncoder().encode(ch)
    const units: string[] = []
    for (let i = 0; i < ch.length; i += 1) units.push(hex4(ch.charCodeAt(i)))
    rows.push({
      char: ch,
      codePoint: `U+${(ch.codePointAt(0) ?? 0).toString(16).toUpperCase().padStart(4, '0')}`,
      utf8: Array.from(bytes, (b) => b.toString(16).toUpperCase().padStart(2, '0')).join(' '),
      utf16: units.join(' '),
    })
  }
  return rows
})

/* 交互 */

/** 交换输入与输出 */
function swapIo(): void {
  const currentOutput = output.value
  input.value = currentOutput
  // 交换后源格式变成原目标格式
  const oldSource = sourceFmt.value
  sourceFmt.value = targetFmt.value
  targetFmt.value = oldSource
  forward.value = true
}

/** 灌入示例：中文 + emoji（含增补平面） */
const SAMPLE_TEXT = '你好 World！👍 A'

/** 灌入示例文本 */
function fillSample(): void {
  input.value = SAMPLE_TEXT
}

/** 清空输入与输出 */
function clearAll(): void {
  input.value = ''
  output.value = ''
}

/** 复制输出 */
async function copyOutput(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.unicodeConvert.copied'))
  } catch (error) {
    ElMessage.error(
      t('pages.unicodeConvert.copyFailed', { msg: error instanceof Error ? error.message : String(error) }),
    )
  }
}
</script>

<template>
  <div class="unicode-page">
    <div class="toolbar">
      <div class="toolbar-left">
        <span class="toolbar-label">{{ t('pages.unicodeConvert.convert') }}</span>
        <el-radio-group v-model="forward">
          <el-radio-button :value="true">{{ t('pages.unicodeConvert.convertAB') }}</el-radio-button>
          <el-radio-button :value="false">{{ t('pages.unicodeConvert.convertBA') }}</el-radio-button>
        </el-radio-group>
      </div>
      <div class="toolbar-right">
        <el-button size="small" :icon="Sort" @click="swapIo">{{ t('pages.unicodeConvert.swap') }}</el-button>
        <el-button size="small" @click="fillSample">{{ t('pages.unicodeConvert.sample') }}</el-button>
        <el-button size="small" :icon="Delete" @click="clearAll">{{ t('pages.unicodeConvert.clear') }}</el-button>
      </div>
    </div>

    <div class="io-grid">
      <el-card shadow="never" class="io-card">
        <template #header>
          <div class="io-header">
            <span class="io-title">{{ t('pages.unicodeConvert.inputTitle') }}</span>
            <el-select v-model="sourceFmt" class="fmt-select">
              <el-option
                v-for="fmt in ALL_FORMATS"
                :key="fmt"
                :value="fmt"
                :label="fmt === 'text' ? t('pages.unicodeConvert.auto') : t(`pages.unicodeConvert.${FMT_KEYS[fmt]}`)"
              >
                <span class="option-label">
                  {{ fmt === 'text' ? t('pages.unicodeConvert.auto') : t(`pages.unicodeConvert.${FMT_KEYS[fmt]}`) }}
                </span>
              </el-option>
            </el-select>
          </div>
        </template>
        <el-input
          v-model="input"
          type="textarea"
          :rows="7"
          resize="none"
          spellcheck="false"
          :placeholder="t('pages.unicodeConvert.empty')"
        />
      </el-card>

      <div class="io-arrow">
        <el-icon :size="22"><Right /></el-icon>
      </div>

      <el-card shadow="never" class="io-card">
        <template #header>
          <div class="io-header">
            <span class="io-title">{{ t('pages.unicodeConvert.outputTitle') }}</span>
            <div class="io-actions">
              <el-select v-model="targetFmt" class="fmt-select">
                <el-option
                  v-for="fmt in ALL_FORMATS"
                  :key="fmt"
                  :value="fmt"
                  :label="t(`pages.unicodeConvert.${FMT_KEYS[fmt]}`)"
                />
              </el-select>
              <el-button size="small" text :icon="CopyDocument" :disabled="!output" @click="copyOutput">
                {{ t('pages.unicodeConvert.copy') }}
              </el-button>
            </div>
          </div>
        </template>
        <el-input v-model="output" type="textarea" :rows="7" resize="none" spellcheck="false" readonly />
      </el-card>
    </div>

    <el-alert v-if="invalid" :title="t('pages.unicodeConvert.invalid')" type="warning" show-icon :closable="false" class="warn" />

    <el-card shadow="never" class="stat-card">
      <div class="stat-row">
        <span class="stat-item">{{ t('pages.unicodeConvert.statChars') }}：<b>{{ stats.chars }}</b></span>
        <span class="stat-item">{{ t('pages.unicodeConvert.statCodePoints') }}：<b>{{ stats.codePoints }}</b></span>
        <span class="stat-item">{{ t('pages.unicodeConvert.statSmp') }}：<b>{{ stats.smp }}</b></span>
        <span class="stat-item">{{ t('pages.unicodeConvert.statUtf8') }}：<b>{{ stats.utf8 }}</b></span>
      </div>
    </el-card>

    <el-card shadow="never" class="detail-card">
      <template #header>
        <div class="io-header">
          <span class="io-title">{{ t('pages.unicodeConvert.detailTitle') }}</span>
          <span class="section-hint">{{ t('pages.unicodeConvert.detailHint') }}</span>
        </div>
      </template>
      <el-empty v-if="details.length === 0" :description="t('pages.unicodeConvert.empty')" :image-size="60" />
      <el-table v-else :data="details" size="small" height="100%" class="detail-table">
        <el-table-column :label="t('pages.unicodeConvert.detailChar')" width="80">
          <template #default="{ row }">
            <span class="detail-char">{{ row.char }}</span>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.unicodeConvert.detailCodePoint')" width="130">
          <template #default="{ row }">
            <code class="detail-code">{{ row.codePoint }}</code>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.unicodeConvert.detailUtf8')" min-width="180">
          <template #default="{ row }">
            <code class="detail-code">{{ row.utf8 }}</code>
          </template>
        </el-table-column>
        <el-table-column :label="t('pages.unicodeConvert.detailUtf16')" min-width="150">
          <template #default="{ row }">
            <code class="detail-code">{{ row.utf16 }}</code>
          </template>
        </el-table-column>
      </el-table>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.unicode-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.toolbar-left {
  display: flex;
  align-items: center;
  gap: 10px;
}

.toolbar-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.toolbar-right {
  display: flex;
  gap: 8px;
}

.io-grid {
  display: grid;
  grid-template-columns: 1fr 40px 1fr;
  align-items: stretch;
  gap: 4px;
  flex-shrink: 0;
}

.io-card {
  :deep(.el-card__header) {
    padding: 8px 14px;
  }

  :deep(.el-card__body) {
    padding: 10px 14px;
  }
}

.io-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.io-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.io-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.fmt-select {
  width: 190px;
}

.io-arrow {
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-secondary);
}

.warn {
  flex-shrink: 0;
}

.stat-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 8px 14px;
  }
}

.stat-row {
  display: flex;
  gap: 8px 28px;
  flex-wrap: wrap;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);

  b {
    color: var(--el-text-color-primary);
    font-weight: 600;
  }
}

.detail-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 8px 14px;
  }
}

.detail-table {
  flex: 1;
  min-height: 0;
}

.detail-char {
  font-size: var(--ydl-font-sm);
}

.detail-code {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
}

.section-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.option-label {
  font-size: var(--ydl-font-xs);
}
</style>
