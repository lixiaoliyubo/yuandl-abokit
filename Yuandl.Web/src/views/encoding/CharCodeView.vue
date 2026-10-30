<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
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
import { CopyDocument, Delete, Document, Promotion } from '@element-plus/icons-vue'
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
 *
 * 🔴 界面文案全部走 vue-i18n（词条在 `src/locales/pages/charCode.ts`）；
 *    示例文本、字符本身、ASCII 官方名称是**数据**，不翻译。
 */

const { t } = useI18n()
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const activeTab = ref<'chars' | 'escape' | 'ascii'>('chars')
const error = ref('')

/** 复制文本。 */
async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.charCode.copyDone', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.charCode.copyFailed', {
      msg: formatHostError(cause),
    }))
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
    return t('pages.charCode.gbkWarning', { count: stats.value.gbkUnmappable })
  }
  return ''
})

/** 整行复制：把该字符的所有口径拼成一段，方便贴进 issue */
function rowDump(entry: CharEntry): string {
  const name = entry.name || t(entry.categoryKey)
  return [
    `${t('pages.charCode.rowDump.char')}: ${entry.char}`,
    `${t('pages.charCode.rowDump.codePoint')}: U+${entry.hex} (${entry.decimal})`,
    `${t('pages.charCode.rowDump.name')}: ${name}`,
    `Unicode: ${entry.unicodeEscape}`,
    `${t('pages.charCode.rowDump.html')}: ${entry.htmlDecimal} / ${entry.htmlHex}`,
    `${t('pages.charCode.rowDump.url')}: ${entry.urlComponent}`,
    `${t('pages.charCode.rowDump.utf8Bytes')}: ${entry.utf8Bytes} (${entry.utf8Length} ${t('pages.charCode.rowDump.byteUnit')})`,
    `${t('pages.charCode.rowDump.gbkBytes')}: ${entry.gbkLength || t('pages.charCode.rowDump.gbkUnmappable')} ${t('pages.charCode.rowDump.byteUnit')}`,
  ].join('\n')
}

/** 加载示例。 */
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

/** 由代码点得到安全。 */
function safeFromCodePoint(codePoint: number): string {
  if (!Number.isInteger(codePoint) || codePoint < 0 || codePoint > 0x10ffff) {
    return '\uFFFD'
  }
  return String.fromCodePoint(codePoint)
}

/** 运行代码点查询参数。 */
function runCodePointQuery(): void {
  const text = codePointsToText(codePointInput.value)
  codePointResult.value = text ?? ''
  error.value = text === null ? t('pages.charCode.codePointParseFailed') : ''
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
          <el-radio-button value="chars">{{ t('pages.charCode.tabChars') }}</el-radio-button>
          <el-radio-button value="escape">{{ t('pages.charCode.tabEscape') }}</el-radio-button>
          <el-radio-button value="ascii">{{ t('pages.charCode.tabAscii') }}</el-radio-button>
        </el-radio-group>

        <template v-if="activeTab === 'chars'">
          <el-select v-model="urlStyle" class="url-style" size="default">
            <el-option
              v-for="item in URL_ENCODE_STYLES"
              :key="item.value"
              :label="t(item.labelKey)"
              :value="item.value"
            >
              <span class="option-label">{{ t(item.labelKey) }}</span>
              <span class="option-hint">{{ t(item.hintKey) }}</span>
            </el-option>
          </el-select>
          <el-checkbox v-model="onlyNonAscii">{{ t('pages.charCode.onlyNonAscii') }}</el-checkbox>
          <el-button size="small" text :icon="Document" @click="loadDemo">{{ t('pages.charCode.sample') }}</el-button>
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
            <span class="card-title">{{ t('pages.charCode.inputTitle') }}</span>
            <span class="card-actions">
              <el-tag size="small" effect="plain">
                {{ t('pages.charCode.stats.charCount', { count: stats.charCount }) }}
              </el-tag>
              <el-tag size="small" effect="plain">
                {{ t('pages.charCode.stats.codeUnitCount', { count: stats.codeUnitCount }) }}
              </el-tag>
              <el-tag size="small" effect="plain">
                {{ t('pages.charCode.stats.utf8Bytes', { count: stats.utf8Bytes }) }}
              </el-tag>
              <el-tag size="small" effect="plain">
                {{ t('pages.charCode.stats.gbkBytes', { count: stats.gbkBytes }) }}
              </el-tag>
            </span>
          </div>
        </template>
        <el-input
          v-model="rawText"
          type="textarea"
          :rows="3"
          resize="none"
          :placeholder="t('pages.charCode.inputPlaceholder')"
        />
        <div class="stat-row">
          <span>{{ t('pages.charCode.stats.ascii', { count: stats.asciiCount }) }}</span>
          <span>{{ t('pages.charCode.stats.nonAscii', { count: stats.nonAsciiCount }) }}</span>
          <span>{{ t('pages.charCode.stats.cjk', { count: stats.cjkCount }) }}</span>
          <span>{{ t('pages.charCode.stats.emoji', { count: stats.emojiCount }) }}</span>
          <span v-if="stats.controlCount">
            {{ t('pages.charCode.stats.control', { count: stats.controlCount }) }}
          </span>
          <span>{{ t('pages.charCode.stats.lines', { count: stats.lineCount }) }}</span>
        </div>
      </el-card>

      <el-card shadow="never" class="table-card">
        <el-empty v-if="!visibleEntries.length" :description="t('pages.charCode.noChars')" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div class="row row--head">
            <span>{{ t('pages.charCode.colChar') }}</span>
            <span>{{ t('pages.charCode.colCodePoint') }}</span>
            <span>{{ t('pages.charCode.colCategoryName') }}</span>
            <span>{{ t('pages.charCode.colUnicode') }}</span>
            <span>{{ t('pages.charCode.colHtmlEntity') }}</span>
            <span>{{ t('pages.charCode.colUrlEncoding') }}</span>
            <span>{{ t('pages.charCode.colUtf8Gbk') }}</span>
            <span></span>
          </div>
          <div
            v-for="(entry, index) in visibleEntries"
            :key="`${entry.codePoint}-${index}`"
            class="row"
            :title="t('pages.charCode.copyEscapeTitle', { escape: entry.unicodeEscape })"
            @click="copyText(entry.unicodeEscape, t('pages.charCode.labels.escape'))"
          >
            <span class="cell cell--char mono">{{ entry.display }}</span>
            <span class="cell mono">
              U+{{ entry.hex }}
              <em class="dim">{{ entry.decimal }}</em>
            </span>
            <span class="cell">
              <el-tag size="small" effect="plain" class="cat-tag">{{ entry.category }}</el-tag>
              <span class="name">{{ entry.name || t(entry.categoryKey) }}</span>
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
              <el-button
                size="small"
                text
                :icon="CopyDocument"
                @click.stop="copyText(rowDump(entry), t('pages.charCode.labels.row'))"
              >
                {{ t('pages.charCode.copyRow') }}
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
            <span class="card-title">{{ t('pages.charCode.tabEscape') }}</span>
            <span class="card-actions">
              <el-radio-group v-model="inputMode" size="small">
                <el-radio-button value="text">{{ t('pages.charCode.modeTextToEscape') }}</el-radio-button>
                <el-radio-button value="escape">{{ t('pages.charCode.modeEscapeToText') }}</el-radio-button>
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
                  :label="t(item.labelKey)"
                  :value="item.value"
                >
                  <span class="option-label">{{ t(item.labelKey) }}</span>
                  <span class="option-hint">{{ t(item.hintKey) }}</span>
                </el-option>
              </el-select>
            </span>
          </div>
        </template>

        <div class="escape-grid">
          <div class="escape-col">
            <div class="col-head">
              <span class="col-label">
                {{ inputMode === 'text' ? t('pages.charCode.labelRawText') : t('pages.charCode.labelEscapeString') }}
              </span>
              <el-button size="small" text :icon="Delete" @click="escapeInput = ''">{{ t('pages.charCode.clear') }}</el-button>
            </div>
            <el-input
              v-model="escapeInput"
              class="escape-textarea mono"
              type="textarea"
              :rows="9"
              resize="none"
              :placeholder="
                inputMode === 'text'
                  ? t('pages.charCode.escapeInputPlaceholder')
                  : t('pages.charCode.unescapeInputPlaceholder')
              "
            />
          </div>

          <div class="escape-col">
            <div class="col-head">
              <span class="col-label">
                {{ inputMode === 'text' ? t('pages.charCode.labelEscapeResult') : t('pages.charCode.labelRestoredText') }}
              </span>
              <span class="col-actions">
                <el-tag v-if="escapeOutput" size="small" effect="plain">
                  {{ t('pages.charCode.outputCharCount', { count: escapeOutput.length }) }}
                </el-tag>
                <el-button
                  size="small"
                  text
                  :disabled="!escapeOutput"
                  :icon="CopyDocument"
                  @click="copyText(escapeOutput, t('pages.charCode.labels.result'))"
                >
                  {{ t('pages.charCode.copy') }}
                </el-button>
                <el-button
                  v-if="inputMode === 'text'"
                  size="small"
                  text
                  :disabled="!escapeOutput"
                  :icon="Promotion"
                  @click="useResultAsInput"
                >
                  {{ t('pages.charCode.sendToRestore') }}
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
              :placeholder="t('pages.charCode.resultPlaceholder')"
            />
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="escape-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.charCode.codePointTitle') }}</span>
            <span class="card-actions">
              <el-button size="small" text :icon="Delete" @click="codePointInput = ''">{{ t('pages.charCode.clear') }}</el-button>
            </span>
          </div>
        </template>
        <div class="codepoint">
          <el-input
            v-model="codePointInput"
            class="mono"
            :placeholder="t('pages.charCode.codePointPlaceholder')"
            clearable
          />
          <div class="codepoint-out">
            <span class="col-label">{{ t('pages.charCode.restore') }}</span>
            <span class="codepoint-value mono">{{ codePointResult || '—' }}</span>
            <el-button
              size="small"
              text
              :disabled="!codePointResult"
              :icon="CopyDocument"
              @click="copyText(codePointResult, t('pages.charCode.labels.text'))"
            >
              {{ t('pages.charCode.copy') }}
            </el-button>
          </div>
        </div>
        <div class="hint">
          {{ t('pages.charCode.codePointHint') }}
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
            :placeholder="t('pages.charCode.asciiSearchPlaceholder')"
            clearable
          />
          <el-tag size="small" effect="plain">{{ filteredAscii.length }} / 128</el-tag>
          <span class="hint">{{ t('pages.charCode.asciiHint') }}</span>
        </div>
      </el-card>

      <el-card shadow="never" class="table-card">
        <el-empty v-if="!filteredAscii.length" :description="t('pages.charCode.noMatch')" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div class="row row--ascii row--head">
            <span>{{ t('pages.charCode.colDecimal') }}</span>
            <span>{{ t('pages.charCode.colHex') }}</span>
            <span>{{ t('pages.charCode.colOctal') }}</span>
            <span>{{ t('pages.charCode.colBinary') }}</span>
            <span>{{ t('pages.charCode.colChar') }}</span>
            <span>{{ t('pages.charCode.colName') }}</span>
            <span>{{ t('pages.charCode.colShorthand') }}</span>
          </div>
          <div
            v-for="row in filteredAscii"
            :key="row.code"
            class="row row--ascii"
            :title="t('pages.charCode.copyUnicode', { p0: row.hex })"
            @click="copyText(`\\u${row.hex}`, t('pages.charCode.labels.escape'))"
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.warn {
  flex-shrink: 0;
}

.hint {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-base);
  font-weight: 600;
  color: var(--el-color-primary);
  text-align: center;
}

.cell--actions {
  display: flex;
  justify-content: flex-end;
}

.url-cell {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  word-break: break-all;
  white-space: normal;
}

.cat-tag {
  margin-right: 6px;
  font-family: var(--el-font-family-mono, monospace);
}

.name {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.dim {
  font-style: normal;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-base);
  color: var(--el-text-color-primary);
  word-break: break-all;
}

.search {
  flex: 1;
  max-width: 420px;
  min-width: 220px;
}
</style>
