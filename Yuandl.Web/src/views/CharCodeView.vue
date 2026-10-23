<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  ASCII_TABLE,
  DEMO_TEXT,
  ESCAPE_STYLES,
  URL_ENCODE_STYLES,
  codePointsToText,
  describeText,
  escapeText,
  summarize,
  type CharEntry,
  type EscapeStyle,
  type InputMode,
  type UrlEncodeStyle,
} from '@/utils/charCode'
defineOptions({ name: "encoding-char-code" });

/**
 * 字符编码对照（ASCII / Unicode / URL / HTML 实体）
 * ----------------------------------------------------------------------------
 * 三个 Tab：
 *   1. **逐字符对照** —— 输入任意文本，一行一个字符，列出码点 / 转义 / HTML 实体 /
 *      URL 编码 / UTF-8 字节 / GBK 字节长度。排查「这个字到底是什么」用它。
 *   2. **整串转换** —— 把整段文本转成某一种口径的转义串（\\uXXXX、HTML 实体、URL、
 *      十六进制字节），复制走。也可反向：粘贴一串转义还原成文本。
 *   3. **ASCII 表** —— 0x00–0x7F 全表，可搜索。
 *
 * 拖入：`.txt` / `.md` / 任意源码，直接落到输入框。
 */
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const activeTab = ref<'chars' | 'escape' | 'ascii'>('chars')
const error = ref('')

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* Tab 1：逐字符对照                                                            */
/* -------------------------------------------------------------------------- */

const rawText = ref(DEMO_TEXT)
const urlStyle = ref<UrlEncodeStyle>('component')
/** 只显示非 ASCII 字符 —— 大段英文里找中文时省事 */
const onlyNonAscii = ref(false)

const entries = computed(() => describeText(rawText.value, urlStyle.value))

const visibleEntries = computed(() =>
  onlyNonAscii.value ? entries.value.filter((entry) => !entry.isAscii) : entries.value,
)

const stats = computed(() => summarize(entries.value, rawText.value))

const gbkWarning = computed(() => {
  if (stats.value.gbkUnmappable > 0) {
    return `有 ${stats.value.gbkUnmappable} 个字符在 GBK 下无法表示（emoji / 增补平面字符），存成 GBK 会变成 ? 或乱码。`
  }
  return ''
})

/** 整行复制：把该字符的所有口径拼成一段，方便贴进 issue */
function rowDump(entry: CharEntry): string {
  return [
    `字符: ${entry.char}`,
    `码点: U+${entry.hex} (${entry.decimal})`,
    `名称: ${entry.name}`,
    `Unicode: ${entry.unicodeEscape}`,
    `HTML: ${entry.htmlDecimal} / ${entry.htmlHex}`,
    `URL: ${entry.urlComponent}`,
    `UTF-8: ${entry.utf8Bytes} (${entry.utf8Length} 字节)`,
    `GBK: ${entry.gbkLength || '不可表示'} 字节`,
  ].join('\n')
}

function loadDemo(): void {
  rawText.value = DEMO_TEXT
}

/* -------------------------------------------------------------------------- */
/* Tab 2：整串转换                                                              */
/* -------------------------------------------------------------------------- */

const escapeInput = ref('')
const escapeStyle = ref<EscapeStyle>('unicode')
const inputMode = ref<InputMode>('text')

/** 反向解析用：粘贴的码点串 */
const codePointInput = ref('')
const codePointResult = ref('')

const escapeOutput = computed(() => {
  error.value = ''
  if (inputMode.value === 'text') {
    return escapeText(escapeInput.value, escapeStyle.value)
  }
  // 反向：把转义串还原成文本
  return unescapeText(escapeInput.value)
})

/** 反向还原：覆盖常见几种转义写法，一次全换掉 */
function unescapeText(input: string): string {
  if (!input) {
    return ''
  }
  let text = input
    .replace(/\\u\{([0-9a-fA-F]{1,6})\}/g, (_, hex: string) => safeFromCodePoint(parseInt(hex, 16)))
    .replace(/\\u([0-9a-fA-F]{4})/g, (_, hex: string) => safeFromCodePoint(parseInt(hex, 16)))
    .replace(/\\x([0-9a-fA-F]{2})/g, (_, hex: string) => safeFromCodePoint(parseInt(hex, 16)))
    .replace(/&#x([0-9a-fA-F]{1,6});/g, (_, hex: string) => safeFromCodePoint(parseInt(hex, 16)))
    .replace(/&#(\d{1,7});/g, (_, dec: string) => safeFromCodePoint(Number(dec)))

  // 纯十六进制字节串（用空白分隔）→ 按 UTF-8 解码，失败再按 GBK 兜底
  if (/^(?:[0-9a-fA-F]{2}\s+)+[0-9a-fA-F]{2}$/.test(text.trim())) {
    return decodeBytesHex(text, 'utf-8')
  }

  // URL 编码：先百分号解码。decodeURIComponent 会一次吃掉整个 %E4%BD%A0 序列，
  // 比逐个 %XX 还原成 charCode 更准（后者拿到的是 UTF-8 字节，不是字符）
  if (/%[0-9a-fA-F]{2}/.test(text)) {
    try {
      text = decodeURIComponent(text.replace(/\+/g, ' '))
    } catch {
      // 非法序列（半数被截断）时退化为逐字节 Latin-1 还原，至少不抛错
      text = text.replace(/%([0-9a-fA-F]{2})/g, (_, hex: string) =>
        String.fromCharCode(parseInt(hex, 16)),
      )
    }
  }

  return text
}

/** 十六进制字节串 → 文本，可指定编码（utf-8 / gbk） */
function decodeBytesHex(hexText: string, encoding: string): string {
  const bytes = hexText
    .trim()
    .split(/\s+/)
    .map((h) => parseInt(h, 16))
  try {
    return new TextDecoder(encoding, { fatal: false }).decode(new Uint8Array(bytes))
  } catch {
    return '?'
  }
}

function safeFromCodePoint(codePoint: number): string {
  if (!Number.isInteger(codePoint) || codePoint < 0 || codePoint > 0x10ffff) {
    return '\uFFFD'
  }
  return String.fromCodePoint(codePoint)
}

function runCodePointQuery(): void {
  const text = codePointsToText(codePointInput.value)
  codePointResult.value = text ?? ''
  error.value =
    text === null
      ? '无法解析：请输入十进制数字，或带 0x / U+ 前缀的十六进制码点'
      : ''
}

watch(codePointInput, runCodePointQuery)

/** 拼一段反向结果贴回输入框 */
function useResultAsInput(): void {
  if (!escapeOutput.value) {
    return
  }
  inputMode.value = 'text'
  escapeInput.value = escapeOutput.value
}

/* -------------------------------------------------------------------------- */
/* Tab 3：ASCII 表                                                              */
/* -------------------------------------------------------------------------- */

const asciiKeyword = ref('')

const filteredAscii = computed(() => {
  const kw = asciiKeyword.value.trim().toLowerCase()
  if (!kw) {
    return ASCII_TABLE
  }
  return ASCII_TABLE.filter((row) =>
    [String(row.code), row.hex, row.octal, row.binary, row.char, row.display, row.name, row.shorthand]
      .join(' ')
      .toLowerCase()
      .includes(kw),
  )
})

/* -------------------------------------------------------------------------- */
/* 拖入                                                                        */
/* -------------------------------------------------------------------------- */

function onDropLoad(content: string): void {
  rawText.value = content
  escapeInput.value = content
  activeTab.value = 'chars'
}
</script>

<template>
  <div class="char-code" v-drop-load="{ exts: ['.txt', '.md', '.log', '.json', '.xml', '.csv'], onLoad: onDropLoad }">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="activeTab">
          <el-radio-button value="chars">逐字符对照</el-radio-button>
          <el-radio-button value="escape">整串转换</el-radio-button>
          <el-radio-button value="ascii">ASCII 表</el-radio-button>
        </el-radio-group>

        <template v-if="activeTab === 'chars'">
          <el-select v-model="urlStyle" class="url-style" size="default">
            <el-option
              v-for="item in URL_ENCODE_STYLES"
              :key="item.value"
              :label="item.label"
              :value="item.value"
            >
              <span class="option-label">{{ item.label }}</span>
              <span class="option-hint">{{ item.hint }}</span>
            </el-option>
          </el-select>
          <el-checkbox v-model="onlyNonAscii">只显示非 ASCII</el-checkbox>
          <el-button size="small" text @click="loadDemo">示例</el-button>
        </template>
      </div>
    </el-card>

    <el-alert
      v-if="gbkWarning"
      class="warn"
      type="warning"
      :closable="false"
      show-icon
      :title="gbkWarning"
    />

    <!-- ==================== 逐字符对照 ==================== -->
    <template v-if="activeTab === 'chars'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">输入文本</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">{{ stats.charCount }} 字符</el-tag>
              <el-tag size="small" effect="plain">{{ stats.codeUnitCount }} code unit</el-tag>
              <el-tag size="small" effect="plain">UTF-8 {{ stats.utf8Bytes }} 字节</el-tag>
              <el-tag size="small" effect="plain">GBK ≈ {{ stats.gbkBytes }} 字节</el-tag>
            </span>
          </div>
        </template>
        <el-input
          v-model="rawText"
          type="textarea"
          :rows="3"
          resize="none"
          placeholder="输入或拖入任意文本，下面逐字符列出各种编码"
        />
        <div class="stat-row">
          <span>ASCII {{ stats.asciiCount }}</span>
          <span>非 ASCII {{ stats.nonAsciiCount }}</span>
          <span>中文/全角 {{ stats.cjkCount }}</span>
          <span>增补平面/emoji {{ stats.emojiCount }}</span>
          <span v-if="stats.controlCount">控制字符 {{ stats.controlCount }}</span>
          <span>行数 {{ stats.lineCount }}</span>
        </div>
      </el-card>

      <el-card shadow="never" class="table-card">
        <el-empty v-if="!visibleEntries.length" description="没有可显示的字符" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div class="row row--head">
            <span>字符</span>
            <span>码点</span>
            <span>类别 / 名称</span>
            <span>Unicode</span>
            <span>HTML 实体</span>
            <span>URL 编码</span>
            <span>UTF-8 / GBK</span>
            <span></span>
          </div>
          <div
            v-for="(entry, index) in visibleEntries"
            :key="`${entry.codePoint}-${index}`"
            class="row"
            :title="`点击复制 ${entry.unicodeEscape}`"
            @click="copyText(entry.unicodeEscape, '转义')"
          >
            <span class="cell cell--char mono">{{ entry.display }}</span>
            <span class="cell mono">
              U+{{ entry.hex }}
              <em class="dim">{{ entry.decimal }}</em>
            </span>
            <span class="cell">
              <el-tag size="small" effect="plain" class="cat-tag">{{ entry.category }}</el-tag>
              <span class="name">{{ entry.name }}</span>
            </span>
            <span class="cell mono">{{ entry.unicodeEscape }}</span>
            <span class="cell mono">{{ entry.htmlDecimal }}</span>
            <span class="cell mono url-cell">{{ entry.urlComponent }}</span>
            <span class="cell mono">
              {{ entry.utf8Bytes }}
              <em class="dim">
                / {{ entry.gbkLength || '—' }}
                <span v-if="entry.byteDiffers" class="diff-flag">≠</span>
              </em>
            </span>
            <span class="cell cell--actions">
              <el-button size="small" text @click.stop="copyText(rowDump(entry), '整行')">
                整行
              </el-button>
            </span>
          </div>
        </div>
      </el-card>
    </template>

    <!-- ==================== 整串转换 ==================== -->
    <template v-else-if="activeTab === 'escape'">
      <el-card shadow="never" class="escape-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">整串转换</span>
            <span class="card-actions">
              <el-radio-group v-model="inputMode" size="small">
                <el-radio-button value="text">文本 → 转义</el-radio-button>
                <el-radio-button value="escape">转义 → 文本</el-radio-button>
              </el-radio-group>
              <el-select
                v-if="inputMode === 'text'"
                v-model="escapeStyle"
                class="style-select"
                size="default"
              >
                <el-option
                  v-for="item in ESCAPE_STYLES"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                >
                  <span class="option-label">{{ item.label }}</span>
                  <span class="option-hint">{{ item.hint }}</span>
                </el-option>
              </el-select>
            </span>
          </div>
        </template>

        <div class="escape-grid">
          <div class="escape-col">
            <div class="col-head">
              <span class="col-label">{{ inputMode === 'text' ? '原始文本' : '转义串' }}</span>
              <el-button size="small" text @click="escapeInput = ''">清空</el-button>
            </div>
            <el-input
              v-model="escapeInput"
              class="escape-textarea mono"
              type="textarea"
              :rows="9"
              resize="none"
              :placeholder="
                inputMode === 'text'
                  ? '输入要转义的文本，如 Hello 世界'
                  : '粘贴 \\u4F60 或 &#20320; 或 %E4%BD%A0 或 UTF-8 十六进制字节串'
              "
            />
          </div>

          <div class="escape-col">
            <div class="col-head">
              <span class="col-label">{{ inputMode === 'text' ? '转义结果' : '还原文本' }}</span>
              <span class="col-actions">
                <el-tag v-if="escapeOutput" size="small" effect="plain">
                  {{ escapeOutput.length }} 字符
                </el-tag>
                <el-button
                  size="small"
                  text
                  :disabled="!escapeOutput"
                  @click="copyText(escapeOutput, '结果')"
                >
                  复制
                </el-button>
                <el-button
                  v-if="inputMode === 'text'"
                  size="small"
                  text
                  :disabled="!escapeOutput"
                  @click="useResultAsInput"
                >
                  送去还原
                </el-button>
              </span>
            </div>
            <el-input
              class="escape-textarea mono"
              type="textarea"
              :rows="9"
              resize="none"
              readonly
              :model-value="escapeOutput"
              placeholder="结果"
            />
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="escape-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">码点 → 文本</span>
            <span class="card-actions">
              <el-button size="small" text @click="codePointInput = ''">清空</el-button>
            </span>
          </div>
        </template>
        <div class="codepoint">
          <el-input
            v-model="codePointInput"
            class="mono"
            placeholder="输入码点，如 0x4F60 0x597D 或 U+4F60 U+597D 或 20320 22909"
            clearable
          />
          <div class="codepoint-out">
            <span class="col-label">还原</span>
            <span class="codepoint-value mono">{{ codePointResult || '—' }}</span>
            <el-button
              size="small"
              text
              :disabled="!codePointResult"
              @click="copyText(codePointResult, '文本')"
            >
              复制
            </el-button>
          </div>
        </div>
        <div class="hint">
          十六进制需带 <code>0x</code> / <code>U+</code> 前缀或含 a–f 字母；纯数字按十进制解析。
        </div>
      </el-card>
    </template>

    <!-- ==================== ASCII 表 ==================== -->
    <template v-else>
      <el-card shadow="never" class="toolbar">
        <div class="toolbar-row">
          <el-input
            v-model="asciiKeyword"
            class="search"
            placeholder="搜索：65 / 0x41 / A / Letter / \\n"
            clearable
          />
          <el-tag size="small" effect="plain">{{ filteredAscii.length }} / 128</el-tag>
          <span class="hint">单击任意一行复制其字符的 \u 转义。</span>
        </div>
      </el-card>

      <el-card shadow="never" class="table-card">
        <el-empty v-if="!filteredAscii.length" description="没有匹配项" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div class="row row--ascii row--head">
            <span>十进制</span>
            <span>十六</span>
            <span>八进制</span>
            <span>二进制</span>
            <span>字符</span>
            <span>名称</span>
            <span>简写</span>
          </div>
          <div
            v-for="row in filteredAscii"
            :key="row.code"
            class="row row--ascii"
            :title="`点击复制 \\u${row.hex}`"
            @click="copyText(`\\u${row.hex}`, '转义')"
          >
            <span class="cell mono">{{ row.code }}</span>
            <span class="cell mono">{{ row.hex }}</span>
            <span class="cell mono">{{ row.octal }}</span>
            <span class="cell mono">{{ row.binary }}</span>
            <span class="cell char-cell mono" :class="{ faded: row.code < 0x20 || row.code === 0x7f }">
              {{ row.display }}
            </span>
            <span class="cell name">{{ row.name || '—' }}</span>
            <span class="cell mono dim">{{ row.shorthand || '—' }}</span>
          </div>
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.char-code {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.url-style,
.style-select {
  width: 320px;
}

.option-label {
  margin-right: 8px;
}

.option-hint {
  font-size: 11px;
  color: var(--el-text-color-secondary);
}

.warn {
  flex-shrink: 0;
}

.hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  min-height: 24px;
}

.card-title {
  font-weight: 600;
}

.card-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.input-card,
.escape-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

.stat-row {
  display: flex;
  gap: 16px;
  flex-wrap: wrap;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.table-card {
  flex: 1;
  min-height: 0;
  overflow: auto;

  :deep(.el-card__body) {
    padding: 0;
  }
}

.rows {
  display: flex;
  flex-direction: column;
  font-size: 12.5px;
}

.row {
  display: grid;
  grid-template-columns: 64px 116px minmax(0, 1.1fr) 96px 96px minmax(0, 1.2fr) minmax(0, 1fr) 64px;
  gap: 10px;
  align-items: center;
  padding: 5px 14px;
  cursor: pointer;
}

.row--ascii {
  grid-template-columns: 64px 64px 64px 100px 64px minmax(0, 2fr) 64px;
  cursor: pointer;
}

.row--head {
  position: sticky;
  top: 0;
  z-index: 1;
  font-weight: 600;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  background-color: var(--el-bg-color);
  border-bottom: 1px solid var(--el-border-color-lighter);
  cursor: default;
}

.cell {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cell--char,
.char-cell {
  font-size: 15px;
  font-weight: 600;
  color: var(--el-color-primary);
  text-align: center;
}

.cell--actions {
  display: flex;
  justify-content: flex-end;
}

.url-cell {
  font-size: 11.5px;
  color: var(--el-text-color-regular);
  word-break: break-all;
  white-space: normal;
}

.cat-tag {
  margin-right: 6px;
  font-family: var(--el-font-family-mono, monospace);
}

.name {
  font-size: 11.5px;
  color: var(--el-text-color-regular);
}

.dim {
  font-style: normal;
  color: var(--el-text-color-secondary);
  font-size: 11px;
}

.faded {
  opacity: 0.55;
}

.diff-flag {
  margin-left: 2px;
  font-weight: 700;
  color: var(--el-color-warning);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);

  :deep(.el-textarea__inner) {
    font-family: var(--el-font-family-mono, monospace);
    font-size: 13px;
    line-height: 1.6;
  }
}

.escape-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 14px;
}

.escape-col {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
}

.col-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  min-height: 24px;
}

.col-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.col-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.escape-textarea {
  :deep(.el-textarea__inner) {
    font-size: 13px;
    line-height: 1.6;
  }
}

.codepoint {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.codepoint-out {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background-color: var(--el-fill-color-lighter);
}

.codepoint-value {
  flex: 1;
  min-width: 0;
  font-size: 14px;
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.search {
  flex: 1;
  max-width: 420px;
  min-width: 220px;
}
</style>
