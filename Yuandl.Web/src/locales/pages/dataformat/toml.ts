/**
 * TOML / INI 格式化与互转（TomlView）词条（中文 / English 成对）。
 *
 * 🔴 两种语言在同一文件里对照，`PageMessages<typeof zh>` 编译期保证同构。
 * 🔴 格式名 TOML / JSON / INI 是固定标识，不翻译。
 * 🔴 不能出现示例色值（色值门禁）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  source: '源文本',
  sourceFormat: '源格式',
  tomlName: 'TOML',
  jsonName: 'JSON',
  iniName: 'INI',
  sourcePlaceholder: '按左侧选择的源格式粘贴内容',
  convert: '转换',
  converting: '转换中…',
  tomlOutput: 'TOML 输出',
  jsonOutput: 'JSON 输出',
  iniOutput: 'INI 输出',
  noResult: '还没有转换结果',
  formatToml: '格式化 TOML',
  formatIni: '格式化 INI',
  copy: '复制',
  copied: '已复制',
  copyFailed: '复制失败：{msg}',
  convertFailed: '转换失败：{msg}',
  emptyInput: '请先粘贴源文本',
  parseError: '源文本不是合法的{fmt}：{msg}',
  noteTitle: '说明',
  noteComments: '注释保留策略：三种格式的解析器都会丢弃注释，转换结果是「数据等价」而非「逐字等价」',
  noteIniTypes: 'INI 无类型系统：所有值按字符串处理，true/false 原样输出为字面量',
  noteTomlLimits: 'TOML 数组元素类型必须一致、顶层不支持裸数组（TOML 规范限制）',
  noteNoUpload: '转换在浏览器端完成（smol-toml / ini 按需动态加载），内容不会上传到任何地方',
}

const en: PageMessages<typeof zh> = {
  source: 'Source',
  sourceFormat: 'Source format',
  tomlName: 'TOML',
  jsonName: 'JSON',
  iniName: 'INI',
  sourcePlaceholder: 'Paste content in the source format selected on the left',
  convert: 'Convert',
  converting: 'Converting…',
  tomlOutput: 'TOML Output',
  jsonOutput: 'JSON Output',
  iniOutput: 'INI Output',
  noResult: 'No result yet',
  formatToml: 'Format TOML',
  formatIni: 'Format INI',
  copy: 'Copy',
  copied: 'Copied',
  copyFailed: 'Copy failed: {msg}',
  convertFailed: 'Conversion failed: {msg}',
  emptyInput: 'Paste source text first',
  parseError: 'Source is not valid {fmt}: {msg}',
  noteComments: 'Comment policy: parsers for all three formats drop comments; the result is data-equivalent, not literal-equivalent',
  noteIniTypes: 'INI has no type system: every value is a string; true/false stay as literals',
  noteTomlLimits: 'TOML array elements must share one type and a bare top-level array is not allowed (per the TOML spec)',
  noteTitle: 'Notes',
  noteNoUpload: 'Conversion runs in the browser (smol-toml / ini loaded on demand); nothing is uploaded',
}

export default { zh, en }
