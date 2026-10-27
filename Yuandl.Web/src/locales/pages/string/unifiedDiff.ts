/**
 * unifiedDiff 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 原生文件对话框的 filter 用 `|` 分隔「描述|通配符」，
 *   而 `|` 又是 vue-i18n 的复数分隔符 —— 所以**拆成不含 `|` 的词条**，
 *   由页面用 `join('|')` 拼回去（见 `pickFilter`）。
 * - 字面 `@` 必须写成 `\\@`（源码两个反斜杠）—— 裸 `@` 会让
 *   vue-i18n 编译器报 "Invalid linked format"。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  /* Tab 与工具栏 */
  tabCreate: "生成补丁",
  tabApply: "应用补丁",
  tabInspect: "解析补丁",
  loadDemo: "载入示例",
  clear: "清空",

  /* 生成补丁 */
  oldFile: "旧文件",
  newFile: "新文件",
  contextLines: "上下文",
  gitHeader: "加 diff --git 头",
  originalPane: "原文",
  revisedPane: "新文",
  openFile: "打开",
  revisedPlaceholder: "粘贴修改后的文本，或把文件拖到这里",
  standardDiff: "标准 unified diff",
  copy: "复制",
  save: "保存",
  emptyCreate: "两侧都填上内容后自动生成",

  /* 应用补丁 */
  fuzz: "模糊定位",
  fuzzHint: "行号对不上时上下搜索的最大行数，0 = 严格按行号",
  ignoreTrailing: "忽略行尾空白",
  applySourcePane: "待打补丁的原文",
  patchPane: "补丁内容",
  applyPlaceholder: "粘贴原文，或把文件拖到这里",
  patchPlaceholder: "粘贴 unified diff（含 \\@\\@ 段落头），或把 .patch 文件拖到这里",
  useResult: "用结果覆盖原文",
  copyResult: "复制结果",
  saveResult: "保存结果",

  /* 解析补丁 */
  inspectPane: "补丁文本",
  inspectPlaceholder: "粘贴任意 unified diff / git diff 文本，或把文件拖到这里",
  copyStructure: "复制结构 JSON",
  unnamed: "(未命名)",

  /* 反向补丁 */
  reversePane: "原补丁",
  reversePlaceholder: "粘贴要撤销的补丁",
  reverseTitle: "反向补丁（可直接用于撤销）",
  emptyReverse: "粘贴补丁后自动反转",

  /* 统计 */
  statsSections: "{count} 段",
  statsHunks: "{count} 个 hunk",
  statsFiles: "{count} 个文件",

  /* 判定与偏移 */
  verdictOk: "补丁已成功应用 · {applied}/{total} 个 hunk",
  verdictFail: "补丁无法应用（已成功定位 {applied}/{total} 个 hunk）",
  offsetTitle: "有 hunk 发生了偏移（原文行号与补丁不一致，已模糊定位）：",
  offsetItem: "#{hunk} 期望第 {expected} 行 → 实际第 {actual} 行（{offset}）",

  /* 复制时的对象名 */
  labelPatch: "补丁",
  labelContent: "内容",
  labelResult: "应用结果",
  labelStructure: "结构 JSON",
  labelReverse: "反向补丁",

  /* 提示消息 */
  nothingToCopy: "没有可复制的内容",
  copied: "已复制{label}",
  copyFailed: "复制失败，请手动选中复制",
  applyNotOk: "补丁未成功应用，无法回填",
  filledBack: "已用结果覆盖原文，可继续叠加下一个补丁",
  notInHost: "当前不在宿主中运行，请直接拖入或粘贴文本",
  pickTitle: "选择文本文件",
  readFailed: "读取失败",
  loaded: "已载入 {file}（{encoding}）",
  readError: "读取文件失败",
  emptyContent: "内容为空",
  saveTitle: "保存补丁",
  saved: "已保存（{size} 字节）",
  saveFailed: "保存失败",
  demoLoaded: "已载入示例（右侧为补丁应用后的结果）",

  /* 文件对话框 filter（每段都是「描述|通配符」，拆开存，页面用 `|` 拼接） */
  filterCodeLabel: "文本与代码",
  filterCodePattern: "*.txt;*.md;*.json;*.js;*.ts;*.vue;*.cs;*.java;*.py;*.sql;*.yml;*.yaml;*.xml;*.html;*.css;*.scss;*.patch;*.diff;*.log",
  filterAllLabel: "全部文件",
  filterAllPattern: "*.*",
  filterPatchLabel: "补丁文件",
  filterPatchPattern: "*.patch;*.diff",
  filterPlainLabel: "文本文件",
  filterPlainPattern: "*.txt",

  /* 解析 / 应用过程中产生的问题（由 utils 层产出 key，页面渲染） */
  problems: {
    countMismatch: "{header} 声明行数与实际不符（实际 {old}/{new}），已按实际内容处理",
    missingFileHeader: "补丁缺少 `---` / `+++` 文件头，已按无名文件解析",
    unrecognizedLine: "第 {line} 行无法识别，已忽略：{text}",
  },
  errors: {
    noHunk: "没有解析到任何 hunk，请确认这是 unified diff（含 \\@\\@ 段落头）",
    hunkNotFound: "第 {hunk} 个 hunk（{header}）在原文中找不到匹配位置。期望第 {expected} 行起为「{expectedText}」，实际该处为「{actualText}」。原文可能与补丁不同版本。",
  },
} as const

const en: PageMessages<typeof zh> = {
  tabCreate: "Create patch",
  tabApply: "Apply patch",
  tabInspect: "Inspect patch",
  loadDemo: "Load demo",
  clear: "Clear",

  oldFile: "Old file",
  newFile: "New file",
  contextLines: "Context lines",
  gitHeader: "Add diff --git header",
  originalPane: "Original",
  revisedPane: "Revised",
  openFile: "Open",
  revisedPlaceholder: "Paste the revised text, or drag a file here",
  standardDiff: "Standard unified diff",
  copy: "Copy",
  save: "Save",
  emptyCreate: "Fill in both sides to generate a patch automatically",

  fuzz: "Fuzzy locate",
  fuzzHint: "How far to search up or down when the line numbers do not match; 0 = strictly by line number",
  ignoreTrailing: "Ignore trailing whitespace",
  applySourcePane: "Source to patch",
  patchPane: "Patch content",
  applyPlaceholder: "Paste the source text, or drag a file here",
  patchPlaceholder: "Paste a unified diff (with \\@\\@ hunk headers), or drag a .patch file here",
  useResult: "Overwrite source with result",
  copyResult: "Copy result",
  saveResult: "Save result",

  inspectPane: "Patch text",
  inspectPlaceholder: "Paste any unified diff / git diff text, or drag a file here",
  copyStructure: "Copy structure JSON",
  unnamed: "(unnamed)",

  reversePane: "Original patch",
  reversePlaceholder: "Paste the patch to revert",
  reverseTitle: "Reversed patch (ready to revert)",
  emptyReverse: "Paste a patch to reverse it automatically",

  statsSections: "{count} sections",
  statsHunks: "{count} hunks",
  statsFiles: "{count} files",

  verdictOk: "Patch applied successfully · {applied}/{total} hunks",
  verdictFail: "Patch could not be applied ({applied}/{total} hunks located)",
  offsetTitle: "Some hunks were offset (the source line numbers differ from the patch, so they were located fuzzily):",
  offsetItem: "#{hunk} expected line {expected} → actual line {actual} ({offset})",

  labelPatch: "patch",
  labelContent: "content",
  labelResult: "apply result",
  labelStructure: "structure JSON",
  labelReverse: "reverse patch",

  nothingToCopy: "Nothing to copy",
  copied: "Copied {label}",
  copyFailed: "Copy failed, please select the text and copy it manually",
  applyNotOk: "The patch was not applied, so it cannot be filled back",
  filledBack: "The source was overwritten with the result; you can stack the next patch",
  notInHost: "Not running inside the host, please drag in or paste the text directly",
  pickTitle: "Select a text file",
  readFailed: "Read failed",
  loaded: "Loaded {file} ({encoding})",
  readError: "Failed to read the file",
  emptyContent: "The content is empty",
  saveTitle: "Save patch",
  saved: "Saved ({size} bytes)",
  saveFailed: "Save failed",
  demoLoaded: "Demo loaded (the right pane shows the result after applying the patch)",

  filterCodeLabel: "Text and code",
  filterCodePattern: "*.txt;*.md;*.json;*.js;*.ts;*.vue;*.cs;*.java;*.py;*.sql;*.yml;*.yaml;*.xml;*.html;*.css;*.scss;*.patch;*.diff;*.log",
  filterAllLabel: "All files",
  filterAllPattern: "*.*",
  filterPatchLabel: "Patch files",
  filterPatchPattern: "*.patch;*.diff",
  filterPlainLabel: "Text files",
  filterPlainPattern: "*.txt",

  problems: {
    countMismatch: "{header} declares a line count that does not match the content (actual {old}/{new}); the actual content was used",
    missingFileHeader: "The patch is missing the `---` / `+++` file header; it was parsed as an unnamed file",
    unrecognizedLine: "Line {line} could not be recognized and was ignored: {text}",
  },
  errors: {
    noHunk: "No hunk was parsed; make sure this is a unified diff (with \\@\\@ hunk headers)",
    hunkNotFound: "Hunk {hunk} ({header}) could not be located in the source. Line {expected} was expected to start with \"{expectedText}\", but it is \"{actualText}\" there. The source may be a different version of the patch.",
  },
}

export default { zh, en }
