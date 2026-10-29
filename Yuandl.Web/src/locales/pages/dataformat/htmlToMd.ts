/**
 * HTML → Markdown（HtmlToMdView）词条（中文 / English 成对）。
 *
 * 🔴 两种语言在同一文件里对照，`PageMessages<typeof zh>` 编译期保证同构。
 * 🔴 turndown 选项名（setext/atx/fenced 等）是库的固定标识，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  input: 'HTML 源码',
  inputPlaceholder: '粘贴 HTML 片段或完整页面，拖入 .html 文件也可以',
  dropInvalid: '仅支持拖入 .html / .htm 文本文件',
  dropReadFailed: '读取拖入文件失败：{msg}',
  options: '转换选项',
  gfm: 'GFM 扩展（表格 / 删除线 / 任务列表）',
  headingStyle: '标题风格',
  codeBlockStyle: '代码块风格',
  bullet: '无序列表符号',
  emDelimiter: '强调（em）符号',
  strongDelimiter: '加粗（strong）符号',
  linkStyle: '链接风格',
  linkInline: '行内',
  linkReferenced: '引用',
  convert: '转换为 Markdown',
  converting: '转换中…',
  output: 'Markdown 结果',
  noResult: '还没有转换结果',
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败：{msg}',
  openEditor: '在 Markdown 编辑器中打开',
  convertFailed: '转换失败：{msg}',
  emptyInput: '请先粘贴 HTML 源码',
  noteTitle: '说明',
  noteGfm: 'GFM 插件让表格转为管道表、删除线转为 ~~波浪线~~、任务列表转为 - [ ] 复选框',
  noteRules: '代码块按围栏 ``` 输出并尽量标注语言；图片转为 ![]()；嵌套列表按层级缩进',
  noteHandoff: '「在 Markdown 编辑器中打开」会把结果一次性交接给 Markdown 编辑器页',
  noteNoUpload: '转换在浏览器端完成（turndown 按需动态加载），内容不会上传到任何地方',
}

const en: PageMessages<typeof zh> = {
  input: 'HTML Source',
  inputPlaceholder: 'Paste an HTML fragment or a full page; dragging a .html file also works',
  dropInvalid: 'Only .html / .htm text files are accepted',
  dropReadFailed: 'Failed to read dropped file: {msg}',
  options: 'Options',
  gfm: 'GFM extensions (tables / strikethrough / task lists)',
  headingStyle: 'Heading style',
  codeBlockStyle: 'Code block style',
  bullet: 'Unordered bullet',
  emDelimiter: 'Emphasis (em) marker',
  strongDelimiter: 'Strong (bold) marker',
  linkStyle: 'Link style',
  linkInline: 'Inline',
  linkReferenced: 'Referenced',
  convert: 'Convert to Markdown',
  converting: 'Converting…',
  output: 'Markdown Result',
  noResult: 'No result yet',
  copy: 'Copy',
  copied: 'Copied',
  copyFailed: 'Copy failed: {msg}',
  openEditor: 'Open in Markdown Editor',
  convertFailed: 'Conversion failed: {msg}',
  emptyInput: 'Paste HTML source first',
  noteTitle: 'Notes',
  noteGfm: 'The GFM plugin converts tables to pipe tables, strikethrough to ~~tildes~~, task lists to - [ ] checkboxes',
  noteRules: 'Code blocks are emitted as ``` fences with language hints when possible; images become ![](); nested lists indent per level',
  noteHandoff: '"Open in Markdown Editor" hands the result over to the Markdown editor page once',
  noteNoUpload: 'Conversion runs in the browser (turndown loaded on demand); nothing is uploaded',
}

export default { zh, en }
