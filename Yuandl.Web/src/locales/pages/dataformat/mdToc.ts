/**
 * mdToc 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 * 说明：生成的 Markdown 片段属于数据（不翻译）；选项标签与提示要翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  inputTitle: "Markdown 原文",
  outputTitle: "生成的目录",
  placeholderInput: "把 Markdown 粘到这里，标题（# ## ### …）会被识别成目录项",
  placeholderOutput: "目录会实时生成在这里",
  maxDepth: "最大层级",
  depthAll: "全部",
  ordered: "有序列表（1. 2. 3.）",
  withAnchor: "标题带锚点链接",
  wrapTitle: "包裹注释标记",
  titleCount: "识别到 {count} 个标题",
  copy: "复制",
  copied: "已复制",
  clear: "清空",
  empty: "没有识别到标题 —— 请确认使用了 # 开头的 ATX 标题语法。",
  tip: "锚点按 GitHub 规则生成：转小写、去掉标点、空格转连字符、重复标题自动加 -1 / -2 后缀。代码块（``` 或 ~~~）里的 # 不会被当成标题。",
  onlyAtx: "支持 # 到 ###### 六级 ATX 标题；Setext 下划线式标题（=== / ---）不识别，以免与分隔线混淆。",
}

const en: PageMessages<typeof zh> = {
  inputTitle: "Markdown source",
  outputTitle: "Generated table of contents",
  placeholderInput: "Paste Markdown here; headings (# ## ### …) become TOC entries",
  placeholderOutput: "The table of contents is generated here in real time",
  maxDepth: "Max depth",
  depthAll: "All",
  ordered: "Ordered list (1. 2. 3.)",
  withAnchor: "Link headings to anchors",
  wrapTitle: "Wrap with comment markers",
  titleCount: "{count} headings found",
  copy: "Copy",
  copied: "Copied",
  clear: "Clear",
  empty: "No headings found — make sure you use the ATX syntax starting with #.",
  tip: "Anchors follow GitHub rules: lowercase, punctuation stripped, spaces to hyphens, duplicates suffixed with -1 / -2. A # inside fenced code blocks (``` or ~~~) is not treated as a heading.",
  onlyAtx: "Supports ATX headings # through ######. Setext underlined headings (=== / ---) are ignored to avoid confusion with horizontal rules.",
}

export default { zh, en }
