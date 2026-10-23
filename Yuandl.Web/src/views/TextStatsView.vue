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
import { ElMessage } from 'element-plus'
defineOptions({ name: "string-text-stats" });

const text = ref('')

const CJK_RE = /[\u4e00-\u9fff\u3400-\u4dbf\uf900-\ufaff]|[\ud840-\ud87f][\udc00-\udfff]/g
const WORD_RE = /[A-Za-z0-9][A-Za-z0-9''-]*/g
const SENT_RE = /[^.!?。！？…]+[.!?。！？…]+|[^.!?。！？…]+$/g

const stats = computed(() => {
  const t = text.value
  if (!t) return null

  const chars = t.length
  const charsNoWs = t.replace(/\s/g, '').length
  const cjk = (t.match(CJK_RE) || []).length
  const words = (t.match(WORD_RE) || []).length
  const lines = t.split(/\r\n|\r|\n/).length
  const paragraphs = t.split(/\n\s*\n|\r\n\s*\r\n/).map((p) => p.trim()).filter(Boolean).length || (t.trim() ? 1 : 0)
  const sentences = (t.match(SENT_RE) || []).map((s) => s.trim()).filter(Boolean)

  const spaces = (t.match(/ /g) || []).length
  const digits = (t.match(/\d/g) || []).length
  const punct = (t.match(/[^\p{L}\p{N}\s]/gu) || []).length
  const lettersEn = (t.match(/[A-Za-z]/g) || []).length

  // 阅读时长：中日韩按字 300/min，英文按词 200/min，取和
  const readMin = cjk / 300 + words / 200
  const readText = readMin < 1
    ? `${Math.max(1, Math.round(readMin * 60))} 秒`
    : readMin < 60
      ? `${Math.ceil(readMin)} 分钟`
      : `${Math.floor(readMin / 60)} 小时 ${Math.ceil(readMin % 60)} 分钟`

  // 最长/最短句
  let longest = ''
  let shortest = ''
  for (const s of sentences) {
    if (s.length > longest.length) longest = s
    if (!shortest || s.length < shortest.length) shortest = s
  }

  // 字符 Top（排除空白），按码点聚合（代理对算一个字）
  const freq = new Map<string, number>()
  for (const ch of t.replace(/\s/g, '')) {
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
  { key: 'plain', label: '纯文本' },
  { key: 'markdown', label: 'Markdown' },
  { key: 'json', label: 'JSON' },
] as const
const exportFormat = ref<'plain' | 'markdown' | 'json'>('plain')

const reportText = computed(() => {
  const s = stats.value
  if (!s) return ''
  const rows: Array<[string, string | number]> = [
    ['字数（Word 口径）', s.cjk + s.words],
    ['字符数', s.chars],
    ['字符数（不含空白）', s.charsNoWs],
    ['中文/日文汉字', s.cjk],
    ['英文单词', s.words],
    ['英文单词平均长度', s.avgWordLen],
    ['句子数', s.sentences],
    ['句子平均长度', s.avgSentence],
    ['段落数', s.paragraphs],
    ['行数', s.lines],
    ['空格', s.spaces],
    ['数字字符', s.digits],
    ['标点符号', s.punct],
    ['预计阅读时长', s.readText],
  ]
  if (exportFormat.value === 'json') {
    return JSON.stringify(Object.fromEntries(rows), null, 2)
  }
  if (exportFormat.value === 'markdown') {
    return ['| 指标 | 值 |', '| --- | -- |', ...rows.map(([k, v]) => `| ${k} | ${v} |`)].join('\n')
  }
  return rows.map(([k, v]) => `${k}：${v}`).join('\n')
})

async function copyReport() {
  if (!reportText.value) return
  await navigator.clipboard.writeText(reportText.value)
  ElMessage.success('统计报告已复制')
}

function loadSample() {
  text.value = `工具箱是一款面向开发者的 Windows 桌面应用，内置 137 个工具页面，覆盖编码、字符串、数据格式、转换、调试与管理等九大分组。

它基于 WPF + WebView2 混合架构：纯逻辑在 Vue 前端实现，触达系统边界的能力（剪贴板、窗口、钩子、原生网络）由 C# 宿主完成。Everything runs locally —— 数据不出网。`
}
</script>

<template>
  <div class="ts-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <span class="title">文本统计</span>
          <span class="hint">字数（Word 口径）/ 字符 / 句子 / 段落 / 阅读时长 / 字符 Top，输入即统计</span>
          <span class="grow" />
          <el-button size="small" @click="loadSample">示例</el-button>
          <el-button size="small" @click="text = ''">清空</el-button>
        </div>
      </template>

      <div class="layout">
        <div class="editor">
          <el-input
            v-model="text"
            type="textarea"
            :rows="18"
            class="ta"
            placeholder="粘贴或输入文本…"
          />
        </div>

        <div class="panel" v-if="stats">
          <div class="metric-grid">
            <div class="metric hero">
              <div class="v">{{ stats.cjk + stats.words }}</div>
              <div class="k">字数（汉字 + 英文词）</div>
            </div>
            <div class="metric"><div class="v">{{ stats.chars }}</div><div class="k">字符数</div></div>
            <div class="metric"><div class="v">{{ stats.charsNoWs }}</div><div class="k">不含空白</div></div>
            <div class="metric"><div class="v">{{ stats.cjk }}</div><div class="k">汉字</div></div>
            <div class="metric"><div class="v">{{ stats.words }}</div><div class="k">英文单词</div></div>
            <div class="metric"><div class="v">{{ stats.sentences }}</div><div class="k">句子</div></div>
            <div class="metric"><div class="v">{{ stats.paragraphs }}</div><div class="k">段落</div></div>
            <div class="metric"><div class="v">{{ stats.lines }}</div><div class="k">行</div></div>
          </div>

          <el-descriptions :column="1" size="small" border class="extra">
            <el-descriptions-item label="句子平均长度">{{ stats.avgSentence }} 字符</el-descriptions-item>
            <el-descriptions-item label="英文单词平均长度">{{ stats.avgWordLen }} 字母</el-descriptions-item>
            <el-descriptions-item label="空格 / 数字 / 标点">{{ stats.spaces }} / {{ stats.digits }} / {{ stats.punct }}</el-descriptions-item>
            <el-descriptions-item label="预计阅读时长">{{ stats.readText }}</el-descriptions-item>
            <el-descriptions-item v-if="stats.longest" label="最长句">{{ stats.longest.slice(0, 80) }}{{ stats.longest.length > 80 ? '…' : '' }}</el-descriptions-item>
            <el-descriptions-item v-if="stats.shortest" label="最短句">{{ stats.shortest.slice(0, 80) }}</el-descriptions-item>
          </el-descriptions>

          <div class="top-block">
            <div class="top-title">字符 Top 12（不含空白）</div>
            <div class="top-list">
              <span v-for="[ch, n] in stats.top" :key="ch" class="chip" :title="`U+${ch.codePointAt(0)!.toString(16).toUpperCase().padStart(4, '0')}`">
                <b>{{ ch === ' ' ? '␠' : ch }}</b> ×{{ n }}
              </span>
            </div>
          </div>

          <div class="report-bar">
            <el-radio-group v-model="exportFormat" size="small">
              <el-radio-button v-for="f in FORMATS" :key="f.key" :value="f.key">{{ f.label }}</el-radio-button>
            </el-radio-group>
            <el-button size="small" type="primary" plain @click="copyReport">复制报告</el-button>
          </div>
        </div>

        <el-empty v-else class="panel empty" description="输入文本后显示统计" :image-size="70" />
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.ts-page {
}
.main-card {
  max-width: 1200px;
  margin: 0 auto;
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
