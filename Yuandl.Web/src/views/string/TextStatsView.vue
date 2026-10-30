<script setup lang="ts">

/**
 * 文本统计
 * ----------------------------------------------------------------------------
 * 粘贴即统计，面向「写作 / 文案 / 排版」场景（与面向代码的字符串工具页区分）：
 *  - 字数（中日韩按字计、英文按词计，这是 Word 的口径）
 *  - 字符数（含/不含空白）、段落数、行数、句子数
 *  - 阅读时长（中文按 300 字/分钟，英文按 200 词/分钟）
 *  - 最长句 / 最短句、各字符 Top 榜（排除空白）
 *  - 中英文字符占比、空格/标点/数字分布
 * 全部正则实时计算，零依赖。
 */
import { ref, computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { CopyDocument, Delete, Document } from '@element-plus/icons-vue'
defineOptions({ name: "string-text-stats" });

const { t, locale } = useI18n()

const text = ref('')

const CJK_RE = /[\u4e00-\u9fff\u3400-\u4dbf\uf900-\ufaff]|[\ud840-\ud87f][\udc00-\udfff]/g
const WORD_RE = /[A-Za-z0-9][A-Za-z0-9''-]*/g
const SENT_RE = /[^.!?。！？…]+[.!?。！？…]+|[^.!?。！？…]+$/g

const stats = computed(() => {
  // 🔴 别名用 `src` 而不是 `t` —— `t` 已被 useI18n() 占用（遮蔽会让翻译静默失效）
  const src = text.value
  if (!src) return null

  const chars = src.length
  const charsNoWs = src.replace(/\s/g, '').length
  const cjk = (src.match(CJK_RE) || []).length
  const words = (src.match(WORD_RE) || []).length
  const lines = src.split(/\r\n|\r|\n/).length
  const paragraphs = src.split(/\n\s*\n|\r\n\s*\r\n/).map((p) => p.trim()).filter(Boolean).length || (src.trim() ? 1 : 0)
  const sentences = (src.match(SENT_RE) || []).map((s) => s.trim()).filter(Boolean)

  const spaces = (src.match(/ /g) || []).length
  const digits = (src.match(/\d/g) || []).length
  const punct = (src.match(/[^\p{L}\p{N}\s]/gu) || []).length
  const lettersEn = (src.match(/[A-Za-z]/g) || []).length

  // 阅读时长：中日韩按字 300/min，英文按词 200/min，取和
  const readMin = cjk / 300 + words / 200
  // 🔴 单位的成品文案走词条（按语言分支），不写死「秒/分钟/小时」
  const readText = readMin < 1
    ? t('pages.textStats.readTimeSeconds', { count: Math.max(1, Math.round(readMin * 60)) })
    : readMin < 60
      ? t('pages.textStats.readTimeMinutes', { count: Math.ceil(readMin) })
      : t('pages.textStats.readTimeHours', {
        count: Math.floor(readMin / 60),
        minutes: Math.ceil(readMin % 60),
      })

  // 最长/最短句
  let longest = ''
  let shortest = ''
  for (const s of sentences) {
    if (s.length > longest.length) longest = s
    if (!shortest || s.length < shortest.length) shortest = s
  }

  // 字符 Top（排除空白），按码点聚合（代理对算一个字）
  const freq = new Map<string, number>()
  for (const ch of src.replace(/\s/g, '')) {
    freq.set(ch, (freq.get(ch) ?? 0) + 1)
  }
  const top = [...freq.entries()].sort((a, b) => b[1] - a[1]).slice(0, 12)

  return {
    chars, charsNoWs, cjk, words, lines, paragraphs,
    sentences: sentences.length, spaces, digits, punct, lettersEn,
    avgSentence: sentences.length ? Math.round(charsNoWs / sentences.length) : 0,
    avgWordLen: words ? Math.round(lettersEn / words * 10) / 10 : 0,
    readText, longest, shortest, top,
  }
})

const FORMATS = [
  { key: 'plain', labelKey: 'pages.textStats.formatPlain' },
  { key: 'markdown', labelKey: 'pages.textStats.formatMarkdown' },
  { key: 'json', labelKey: 'pages.textStats.formatJson' },
] as const
const exportFormat = ref<'plain' | 'markdown' | 'json'>('plain')

const reportText = computed(() => {
  const s = stats.value
  if (!s) return ''
  const rows: Array<[string, string | number]> = [
    [t('pages.textStats.report.wordCount'), s.cjk + s.words],
    [t('pages.textStats.report.charCount'), s.chars],
    [t('pages.textStats.report.charCountNoWs'), s.charsNoWs],
    [t('pages.textStats.report.cjk'), s.cjk],
    [t('pages.textStats.report.words'), s.words],
    [t('pages.textStats.report.avgWordLen'), s.avgWordLen],
    [t('pages.textStats.report.sentences'), s.sentences],
    [t('pages.textStats.report.avgSentence'), s.avgSentence],
    [t('pages.textStats.report.paragraphs'), s.paragraphs],
    [t('pages.textStats.report.lines'), s.lines],
    [t('pages.textStats.report.spaces'), s.spaces],
    [t('pages.textStats.report.digits'), s.digits],
    [t('pages.textStats.report.punct'), s.punct],
    [t('pages.textStats.report.readTime'), s.readText],
  ]
  if (exportFormat.value === 'json') {
    return JSON.stringify(Object.fromEntries(rows), null, 2)
  }
  if (exportFormat.value === 'markdown') {
    const head = `| ${t('pages.textStats.reportTableHeadMetric')} | ${t('pages.textStats.reportTableHeadValue')} |`
    return [head, '| --- | -- |', ...rows.map(([k, v]) => `| ${k} | ${v} |`)].join('\n')
  }
  const sep = t('pages.textStats.reportSeparator')
  return rows.map(([k, v]) => `${k}${sep}${v}`).join('\n')
})

/** 复制上报。 */
async function copyReport() {
  if (!reportText.value) return
  await navigator.clipboard.writeText(reportText.value)
  ElMessage.success(t('pages.textStats.copied'))
}

/** 示例文本：英文态给英文样例（否则统计结果对不上语言） */
function loadSample() {
  text.value = locale.value === 'en-US'
    ? t('pages.textStats.sampleTextEn')
    : t('pages.textStats.sampleText')
}
</script>

<template>
  <div class="ts-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <span class="title">{{ t('pages.textStats.title') }}</span>
          <span class="hint">{{ t('pages.textStats.hint') }}</span>
          <span class="grow" />
          <el-button size="small" :icon="Document" @click="loadSample">{{ t('pages.textStats.sample') }}</el-button>
          <el-button size="small" :icon="Delete" @click="text = ''">{{ t('pages.textStats.clear') }}</el-button>
        </div>
      </template>

      <div class="layout">
        <div class="editor">
          <el-input
            v-model="text"
            type="textarea"
            :rows="18"
            class="ta"
            :placeholder="t('pages.textStats.placeholder')"
          />
        </div>

        <div class="panel" v-if="stats">
          <div class="metric-grid">
            <div class="metric hero">
              <div class="v">{{ stats.cjk + stats.words }}</div>
              <div class="k">{{ t('pages.textStats.metricWordCount') }}</div>
            </div>
            <div class="metric"><div class="v">{{ stats.chars }}</div><div class="k">{{ t('pages.textStats.metricChars') }}</div></div>
            <div class="metric"><div class="v">{{ stats.charsNoWs }}</div><div class="k">{{ t('pages.textStats.metricCharsNoWs') }}</div></div>
            <div class="metric"><div class="v">{{ stats.cjk }}</div><div class="k">{{ t('pages.textStats.metricCjk') }}</div></div>
            <div class="metric"><div class="v">{{ stats.words }}</div><div class="k">{{ t('pages.textStats.metricWords') }}</div></div>
            <div class="metric"><div class="v">{{ stats.sentences }}</div><div class="k">{{ t('pages.textStats.metricSentences') }}</div></div>
            <div class="metric"><div class="v">{{ stats.paragraphs }}</div><div class="k">{{ t('pages.textStats.metricParagraphs') }}</div></div>
            <div class="metric"><div class="v">{{ stats.lines }}</div><div class="k">{{ t('pages.textStats.metricLines') }}</div></div>
          </div>

          <el-descriptions :column="1" size="small" border class="extra">
            <el-descriptions-item :label="t('pages.textStats.descAvgSentence')">{{ stats.avgSentence }} {{ t('pages.textStats.unitChar') }}</el-descriptions-item>
            <el-descriptions-item :label="t('pages.textStats.descAvgWordLen')">{{ stats.avgWordLen }} {{ t('pages.textStats.unitLetter') }}</el-descriptions-item>
            <el-descriptions-item :label="t('pages.textStats.descSpaces')">{{ stats.spaces }} / {{ stats.digits }} / {{ stats.punct }}</el-descriptions-item>
            <el-descriptions-item :label="t('pages.textStats.descReadTime')">{{ stats.readText }}</el-descriptions-item>
            <el-descriptions-item v-if="stats.longest" :label="t('pages.textStats.descLongest')">{{ stats.longest.slice(0, 80) }}{{ stats.longest.length > 80 ? '…' : '' }}</el-descriptions-item>
            <el-descriptions-item v-if="stats.shortest" :label="t('pages.textStats.descShortest')">{{ stats.shortest.slice(0, 80) }}</el-descriptions-item>
          </el-descriptions>

          <div class="top-block">
            <div class="top-title">{{ t('pages.textStats.topTitle') }}</div>
            <div class="top-list">
              <span v-for="[ch, n] in stats.top" :key="ch" class="chip" :title="`U+${ch.codePointAt(0)!.toString(16).toUpperCase().padStart(4, '0')}`">
                <b>{{ ch === ' ' ? '␠' : ch }}</b> ×{{ n }}
              </span>
            </div>
          </div>

          <div class="report-bar">
            <el-radio-group v-model="exportFormat" size="small">
              <el-radio-button v-for="f in FORMATS" :key="f.key" :value="f.key">{{ t(f.labelKey) }}</el-radio-button>
            </el-radio-group>
            <el-button size="small" type="primary" plain :icon="CopyDocument" @click="copyReport">{{ t('pages.textStats.copyReport') }}</el-button>
          </div>
        </div>

        <el-empty v-else class="panel empty" :description="t('pages.textStats.emptyDescription')" :image-size="70" />
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.ts-page {
  // 页面根容器撑满滚动区：卡片的 min-height: 100% 需要一个确定高度作参照
  height: 100%;
}
.main-card {
  // 🔴 随窗口自适应：占满页面可用宽高，并把卡片 → 内容区 → 栅格 → 输入框
  //    整条链路转成纵向 flex，窗口变高时输入框跟着变高，而不是永远 18 行。
  height: 100%;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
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
.grow {
  flex: 1;
}
.layout {
  display: grid;
  grid-template-columns: minmax(320px, 1fr) minmax(300px, 380px);
  gap: 16px;
  // 吃掉卡片里除标题之外的全部剩余高度
  flex: 1;
  min-height: 0;
  align-items: stretch;
}
// 编辑器列：标题行固定（暂无），输入框吃掉剩余高度
.editor {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-textarea) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
  }

  // 🔴 EP 会按 `rows` 给 textarea 写死内联 min-height，必须 !important 覆盖
  :deep(.el-textarea__inner) {
    flex: 1;
    min-height: 0 !important;
    resize: none;
  }
}
.ta :deep(textarea) {
  font-family: var(--yd-font-sans);
}
.panel {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}
.panel.empty {
  align-items: center;
  justify-content: center;
}
.metric-grid {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 8px;
}
.metric {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  padding: 8px 6px;
  text-align: center;
}
.metric.hero {
  grid-column: span 4;
  background: var(--el-color-primary-light-9);
  border-color: var(--el-color-primary-light-7);
  padding: 12px;
}
.metric .v {
  font-size: var(--yd-font-xl);
  font-weight: var(--yd-weight-semibold);
  font-family: var(--yd-font-mono);
  color: var(--el-color-primary);
  line-height: 1.2;
}
.metric:not(.hero) .v {
  font-size: var(--yd-font-md);
  color: var(--el-text-color-primary);
}
.metric .k {
  margin-top: 2px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.extra {
  font-size: var(--yd-font-xs);
}
.top-block {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  padding: 10px;
}
.top-title {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  margin-bottom: 8px;
}
.top-list {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
.chip {
  font-size: var(--yd-font-xs);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 999px;
  padding: 2px 8px;
  cursor: default;
}
.chip b {
  font-family: var(--yd-font-mono);
  color: var(--el-text-color-primary);
}
.report-bar {
  display: flex;
  align-items: center;
  gap: 10px;
}
</style>
