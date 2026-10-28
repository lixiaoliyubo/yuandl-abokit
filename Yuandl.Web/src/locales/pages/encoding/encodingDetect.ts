/**
 * encodingDetect 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 🔴 **判定依据 / 结论**：`utils/encodingDetect.ts` 里存**词条 key**
 *    （`reasons[].key` / `verdict.key`），页面用 `t()` 翻译 ——
 *    这些是界面文案（给用户看的依据说明），必须跟着语言走。
 *
 * 🔴 **示例数据不翻译**：`DEMO_BATCH` 是「工具要处理的内容本身」，保持原样。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 分段方式 ----
  sectionLabel: "分段",
  separatorBlank: "空行分段",
  separatorLine: "每行一段",
  separatorComma: "逗号或换行",
  onlySuspicious: "只看疑似乱码",

  // ---- 操作 ----
  demo: "示例",
  paste: "粘贴",
  openFile: "打开文件",
  copyAllRestored: "复制全部还原",
  clear: "清空",

  // ---- 说明（拆成片段，模板里保留 <strong> 标记）----
  hintBefore: "判定只看",
  hintStrong: "字符本身",
  hintAfter: "（用户粘进来的字节早丢了），依据是：严格 UTF-8 解码是否通过、不可打印字符占比、中文占比、以及「Ã / Â 系列」与「锛 / 銆 / 浣 系列」两类乱码特征字。每条结果都会列出命中了哪些判据 —— 分数不是黑盒。",

  // ---- 汇总条 ----
  totalSegments: "共 {count} 段",
  encodingCount: "{label}：{count}",
  suspiciousCount: "疑似乱码 {count} 段",

  // ---- 输入面板 ----
  inputTitle: "待探测文本",
  charCount: "{count} 字符",
  inputPlaceholder:
    "粘贴一批文本：空行分段，或改成「每行一段」；也可以直接把 .txt / .csv / .log 拖进来",

  // ---- 结果面板 ----
  resultTitle: "探测结果（{count} 段）",
  compareDecode: "对照解码",
  emptyResult: "没有内容 / 没有疑似乱码",
  confidence: "置信度 {level}",
  unknown: "未知",
  originLabel: "原文",
  restoreSuggestion: "建议还原（{from} → {to}）",
  copy: "复制",
  scoreValue: "{score} 分",
  candidatesTitle: "各编码候选得分",
  lossy: "有损",

  // ---- 对照面板 ----
  compareTitle: "对照：#{index} 段按 {encoding} 解码",
  decodeEmpty: "（该编码下无法解码 / 结果为空）",
  compareHintBefore: "换编码看同一段文本会变成什么 —— 这是判断「到底是哪种编码」最直观的办法：",
  compareHintAfter: "看着像正常中文的那个编码，通常就是对的那个。",

  // ---- 置信度档位 ----
  confidenceLevels: {
    high: "高",
    medium: "中",
    low: "低",
  },

  // ---- 结论（utils/encodingDetect.ts 返回词条 key）----
  verdicts: {
    noContent: "没有内容",
    unknown: "无法判断",
    normalUtf8: "正常文本，UTF-8 即可正确表示",
    mostLikely: "最可能是 {label}",
    mojibake: "看起来已乱码：像是 {to} 字节被当成 {from} 读，建议按 {to} 还原",
  },

  // ---- 判定依据（utils/encodingDetect.ts 返回词条 key）----
  reasons: {
    strictUtf8Ok: "严格 UTF-8 解码通过",
    strictUtf8Failed: "严格 UTF-8 解码失败（含非法字节序列）",
    replacementChar: "该编码下出现替换符",
    controlRatio: "不可打印字符占 {percent}%",
    cjkRatio: "中文占 {percent}%",
    latinMojibake: "检出 {count} 处 Latin 乱码特征（Ã / Â / â 系列）",
    gbkMojibake: "检出 {count} 处 GBK 乱码特征字（锛 / 銆 / 浣 系列）",
  },

  // ---- 提示消息 ----
  contentLabel: "内容",
  restoredAllLabel: "全部还原结果",
  restoredLabel: "还原结果",
  decodedLabel: "解码结果",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  demoLoaded: "已载入示例（正常中文 / GBK 乱码 / Latin 乱码 / 英文杂排 / 日文）",
  clipboardEmpty: "剪贴板里没有文本",
  readClipboardFailed: "读取剪贴板失败：{msg}",
  pickTitle: "选择文本文件",
  loadedFile: "已载入 {path}（宿主判定为 {encoding}）",
  openFailed: "打开文件失败：{msg}",

  // ---- 原生「打开文件」对话框 ----
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterText: "文本文件 (*.txt;*.csv;*.log;*.json;*.md)",
  pickFilterTextPattern: "*.txt;*.csv;*.log;*.json;*.md",
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",

  // ---- 拖放提示 ----
  dropHint: "松开载入文本文件",
} as const

const en: PageMessages<typeof zh> = {
  sectionLabel: "Segmentation",
  separatorBlank: "Blank line",
  separatorLine: "One per line",
  separatorComma: "Comma or newline",
  onlySuspicious: "Only suspected mojibake",

  demo: "Sample",
  paste: "Paste",
  openFile: "Open file",
  copyAllRestored: "Copy all restored",
  clear: "Clear",

  hintBefore: "Detection only looks at the",
  hintStrong: "characters themselves",
  hintAfter:
    " (the bytes the user pasted are long gone). The signals are: whether strict UTF-8 decoding succeeds, the share of non-printable characters, the share of CJK characters, and two kinds of mojibake markers — the “Ã / Â series” and the “锛 / 銆 / 浣 series”. Every result lists which signals it hit — the score is not a black box.",

  totalSegments: "{count} segments in total",
  encodingCount: "{label}: {count}",
  suspiciousCount: "{count} suspected mojibake segments",

  inputTitle: "Text to detect",
  charCount: "{count} characters",
  inputPlaceholder:
    "Paste a batch of text: split by blank lines, or switch to one segment per line; you can also drop .txt / .csv / .log files in",

  resultTitle: "Detection results ({count} segments)",
  compareDecode: "Compare decoding",
  emptyResult: "No content / no suspected mojibake",
  confidence: "Confidence {level}",
  unknown: "Unknown",
  originLabel: "Original",
  restoreSuggestion: "Suggested restore ({from} → {to})",
  copy: "Copy",
  scoreValue: "{score} points",
  candidatesTitle: "Scores per candidate encoding",
  lossy: "Lossy",

  compareTitle: "Compare: segment #{index} decoded as {encoding}",
  decodeEmpty: "(cannot be decoded with this encoding / result is empty)",
  compareHintBefore:
    "Switch the encoding to see what the same segment turns into — the most direct way to tell which encoding it really is:",
  compareHintAfter: "the encoding that looks like normal Chinese is usually the right one.",

  confidenceLevels: {
    high: "High",
    medium: "Medium",
    low: "Low",
  },

  verdicts: {
    noContent: "No content",
    unknown: "Cannot tell",
    normalUtf8: "Normal text — UTF-8 represents it correctly",
    mostLikely: "Most likely {label}",
    mojibake: "Looks like mojibake: {to} bytes seem to have been read as {from} — try restoring it as {to}",
  },

  reasons: {
    strictUtf8Ok: "Strict UTF-8 decoding succeeded",
    strictUtf8Failed: "Strict UTF-8 decoding failed (illegal byte sequences)",
    replacementChar: "Replacement characters appear with this encoding",
    controlRatio: "Non-printable characters make up {percent}%",
    cjkRatio: "CJK characters make up {percent}%",
    latinMojibake: "{count} Latin mojibake markers detected (Ã / Â / â series)",
    gbkMojibake: "{count} GBK mojibake markers detected (锛 / 銆 / 浣 series)",
  },

  contentLabel: "Content",
  restoredAllLabel: "All restored results",
  restoredLabel: "Restored result",
  decodedLabel: "Decoded result",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  demoLoaded: "Sample loaded (normal Chinese / GBK mojibake / Latin mojibake / mixed English / Japanese)",
  clipboardEmpty: "The clipboard holds no text",
  readClipboardFailed: "Failed to read the clipboard: {msg}",
  pickTitle: "Pick a text file",
  loadedFile: "Loaded {path} (the host detected it as {encoding})",
  openFailed: "Failed to open the file: {msg}",

  pickFilterText: "Text files (*.txt;*.csv;*.log;*.json;*.md)",
  pickFilterTextPattern: "*.txt;*.csv;*.log;*.json;*.md",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",

  dropHint: "Release to load the text file",
}

export default { zh, en }
