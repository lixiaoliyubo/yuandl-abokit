/**
 * xmlJson 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {


  conversion: '转换',
  indent: '缩进',
  indent2: '2 空格',
  indent4: '4 空格',
  attributes: '属性',
  ignoreAttributes: '忽略属性',
  preserveTypes: '数字/布尔保持原生类型',
  outputDeclaration: '输出 XML 声明',
  rootElement: '根元素',
  demo: '示例',
  copy: '复制',
  clear: '清空',
  attrBecomes: '属性会变成',
  atAttrName: '\\@属性名',
  textNodeBecomes: '键，文本节点变成',
  sameNameLimit: '；单个同名子元素是对象、多个才是数组 —— 这条差异在 JSON 侧无法区分，属 XML→JSON 的固有限制。',
  startsWith: '以',
  atPrefixRule: '开头的键写成属性，其余写成子元素；数组展开成同名重复元素；非法标签名会自动改写成合法形式。',
  charCount: '字符',
  paste: '粘贴',
  openFile: '打开文件',
  prefixAt: '前缀 \\@',
  prefixUnderscore: '前缀 _',
  noPrefix: '不加前缀',
  convertFailed: '转换失败',
  hint: '提示',
  inputAutoConvert: '输入内容，自动转换',
  outputPlaceholder: '转换结果显示在这里',
  inputXml: '输入 XML',
  inputJson: '输入 JSON',
  outputJson: '输出 JSON',
  outputXml: '输出 XML',
  copied: '已复制',
  notInHost: '当前不在宿主中，无法调用原生文件对话框',
  selectFile: '选择文件',
  fileFilter: 'XML / JSON 文件 (*.xml;*.json)\\|*.xml;*.json\\|所有文件 (*.*)\\|*.*',
  copyFailed: '复制失败：{p0}',
  pasteFailed: '粘贴失败：{p0}',
  readFailed: '读取失败：{p0}',
  become: '成',
  jsonLimit: 'JSON 的固有限制。',
  readDone: '已读取 {p0}',
  chars: '符',
  /**
   * `utils/xmlJson.ts` 产出的校验错误与警告 —— **直接上屏的界面文案**。
   * utils 不是组件，用 `translate()` 取词条。
   */
  utils: {
    /** 校验错误的位置前缀：第 {line} 行 第 {col} 列： */
    errorPosition: '第 {line} 行 第 {col} 列：',
    /** 校验错误的位置前缀（只有行号） */
    errorPositionLine: '第 {line} 行：',
    /** 兜底的校验错误文案 */
    errorInvalid: 'XML 格式不合法',
    /** XML → JSON：多个顶层元素 */
    multipleRoots: 'XML 有 {count} 个顶层元素（{keys}），JSON 会是一个多键对象',
    /** XML → JSON：忽略了属性 */
    ignoreAttributes: '已选择忽略属性：`\\@属性名` 不会出现在结果中',
    /** JSON → XML：顶层是标量 */
    scalarRoot: '顶层不是对象/数组，已用根元素包裹',
    /** JSON → XML：顶层是数组 */
    arrayRoot: '顶层是数组，已用 <{root}> 包裹（元素名 item）',
    /** JSON → XML：生成结果没通过自检 */
    validationFailed: '生成的 XML 未通过校验：{error}',
    /** JSON → XML：标签名非法被改写 */
    tagRenamed: '标签名「{name}」不合法，已改写为「{safe}」',
    /** JSON 解析失败 */
    parseFailed: 'JSON 解析失败：{msg}',
  },
}

const en: PageMessages<typeof zh> = {


  conversion: 'Conversion',
  indent: 'Indent',
  indent2: '2 spaces',
  indent4: '4 spaces',
  attributes: 'Attributes',
  ignoreAttributes: 'Ignore attributes',
  preserveTypes: 'Keep native number/boolean types',
  outputDeclaration: 'Output XML declaration',
  rootElement: 'Root element',
  demo: 'Demo',
  copy: 'Copy',
  clear: 'Clear',
  attrBecomes: 'Attributes become ',
  atAttrName: '\\@attributeName',
  textNodeBecomes: ' keys, text nodes become ',
  sameNameLimit: '; a single child element with the same name becomes an object, several become an array — JSON cannot tell the difference, which is an inherent XML→JSON limitation.',
  startsWith: 'Keys starting with ',
  atPrefixRule: ' are written as attributes, the rest as child elements; arrays expand into repeated elements with the same name; invalid tag names are rewritten into a valid form.',
  charCount: ' chars',
  paste: 'Paste',
  openFile: 'Open file',
  prefixAt: 'Prefix \\@',
  prefixUnderscore: 'Prefix _',
  noPrefix: 'No prefix',
  convertFailed: 'Conversion failed',
  hint: 'Hint',
  inputAutoConvert: 'Enter content, it converts automatically',
  outputPlaceholder: 'The conversion result shows up here',
  inputXml: 'Input XML',
  inputJson: 'Input JSON',
  outputJson: 'Output JSON',
  outputXml: 'Output XML',
  copied: 'Copied',
  notInHost: 'Not running in the host, the native file dialog cannot be called',
  selectFile: 'Select file',
  fileFilter: 'XML / JSON files (*.xml;*.json)\\|*.xml;*.json\\|All files (*.*)\\|*.*',
  copyFailed: 'Copy failed: {p0}',
  pasteFailed: 'Paste failed: {p0}',
  readFailed: 'Read failed: {p0}',
  become: 'become',
  jsonLimit: 'an inherent limitation of JSON.',
  readDone: 'Read {p0}',
  chars: 'chars',
  utils: {
    errorPosition: 'line {line}, column {col}: ',
    errorPositionLine: 'line {line}: ',
    errorInvalid: 'The XML is malformed',
    multipleRoots: 'The XML has {count} top-level elements ({keys}); the JSON will be an object with several keys',
    ignoreAttributes: 'Attributes are ignored: `\\@attributeName` will not appear in the result',
    scalarRoot: 'The top level is not an object or an array, so it was wrapped in a root element',
    arrayRoot: 'The top level is an array, so it was wrapped in <{root}> (item element name)',
    validationFailed: 'The generated XML did not pass validation: {error}',
    tagRenamed: 'The tag name "{name}" is invalid and was rewritten to "{safe}"',
    parseFailed: 'Failed to parse the JSON: {msg}',
  },
}

export default { zh, en }
