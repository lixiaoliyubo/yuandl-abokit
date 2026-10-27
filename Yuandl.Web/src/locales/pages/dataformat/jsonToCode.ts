/**
 * jsonToCode 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - Tab 1「JSON 转代码」的界面文案在本文件的顶层；
 * - Tab 2「SQL 转实体」由 `components/entity/SqlToEntityPanel.vue` 使用，
 *   词条放在 `sql` 子树下（与 Cron 页「解析/构建两个页签共用一个命名空间」的做法一致）；
 * - 保存对话框的过滤器显示名在 `filters` 子树里 —— 词条值**不能含竖线**
 *   （vue-i18n 拿 `|` 当复数分隔符），原生过滤器的竖线由视图拼接；
 * - 生成的代码本身是**产物**，不翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  tabJson: "JSON 转代码",
  tabSql: "SQL 转实体",
  nameSpace: "命名空间",
  nameSpacePlaceholder: "留空则不生成命名空间",
  targetLanguage: "目标语言",
  className: "类名",
  convert: "转换",
  clear: "清空",
  save: "保存",
  inputJson: "输入 JSON",
  /** 输入框的 placeholder */
  inputPlaceholder: '粘贴 JSON，例如 \\{"id":1,"name":"张三"\\}',
  charCount: "{count} 字符",
  sample: "示例",
  paste: "粘贴",
  openFile: "打开文件",
  /** {lang} 是目标语言名（C# / Java …，技术名词不翻译） */
  outputPane: "{lang} 代码",
  copy: "复制",
  outputPlaceholder: "点击「转换」后在此显示生成的代码",
  emptyInput: "请输入 JSON 内容",
  convertDone: "转换完成",
  convertFailed: "转换失败",
  demoLoaded: "演示数据已加载",
  copyDone: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  pasteFailed: "粘贴失败：{msg}",
  notInHost: "当前不在宿主中，无法调用原生文件对话框",
  pickFileTitle: "选择 JSON 文件",
  pickFilterJson: "JSON 文件 (*.json)",
  pickFilterAll: "所有文件 (*.*)",
  readOk: "已读取 {path}",
  readFailed: "读取失败：{msg}",
  nothingToSave: "没有可保存的内容",
  noSaveDialog: "当前不在宿主中，无法弹出保存对话框",
  saveTitle: "保存生成的代码",
  savedOk: "已保存 {path}",
  saveFailed: "保存失败：{msg}",
  /** 复制内容是什么（拼进 copyDone） */
  labels: {
    code: "代码",
  },
  /** 原生保存对话框的过滤器显示名（视图拼成「显示名|模式|…」） */
  filters: {
    csharp: "C# 文件",
    java: "Java 文件",
    cpp: "C++ 文件",
    go: "Go 文件",
    php: "PHP 文件",
    typescript: "TypeScript 文件",
    xml: "XML 文件",
  },
  /** Tab 2：SQL 转实体（SqlToEntityPanel.vue） */
  sql: {
    targetLanguage: "目标语言",
    className: "类名",
    classNamePlaceholder: "默认取表名转 Pascal",
    detectedDialect: "识别方言：{dialect}",
    convert: "转换",
    sample: "示例",
    copy: "复制",
    ddlPane: "建表 DDL",
    entityPane: "实体类代码",
    ddlPlaceholder: "粘贴 CREATE TABLE（MySQL / PostgreSQL / SQL Server / Oracle 自动识别）",
    entityPlaceholder: "点击「转换」后在此显示生成的实体类",
    emptyInput: "请粘贴 CREATE TABLE 建表语句",
    copied: "已复制",
    copyFailed: "复制失败：{msg}",
    errors: {
      noCreateTable: "未找到 CREATE TABLE 语句（请粘贴完整的建表 DDL）",
      noColumns: "未能解析出任何列，请检查 DDL 格式",
    },
  },
} as const

const en: PageMessages<typeof zh> = {
  tabJson: "JSON to code",
  tabSql: "SQL to entity",
  nameSpace: "Namespace",
  nameSpacePlaceholder: "Leave empty to omit namespace",
  targetLanguage: "Target language",
  className: "Class name",
  convert: "Convert",
  clear: "Clear",
  save: "Save",
  inputJson: "Input JSON",
  inputPlaceholder: 'Paste JSON, e.g. \\{"id":1,"name":"John"\\}',
  charCount: "{count} chars",
  sample: "Sample",
  paste: "Paste",
  openFile: "Open file",
  outputPane: "{lang} code",
  copy: "Copy",
  outputPlaceholder: "The generated code appears here after you click Convert",
  emptyInput: "Enter some JSON first",
  convertDone: "Conversion complete",
  convertFailed: "Conversion failed",
  demoLoaded: "Demo data loaded",
  copyDone: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  pasteFailed: "Paste failed: {msg}",
  notInHost: "Not running in the host, so the native file dialog is unavailable",
  pickFileTitle: "Select a JSON file",
  pickFilterJson: "JSON files (*.json)",
  pickFilterAll: "All files (*.*)",
  readOk: "Read {path}",
  readFailed: "Read failed: {msg}",
  nothingToSave: "Nothing to save",
  noSaveDialog: "Not running in the host, so the native save dialog is unavailable",
  saveTitle: "Save the generated code",
  savedOk: "Saved {path}",
  saveFailed: "Save failed: {msg}",
  labels: {
    code: "Code",
  },
  filters: {
    csharp: "C# files",
    java: "Java files",
    cpp: "C++ files",
    go: "Go files",
    php: "PHP files",
    typescript: "TypeScript files",
    xml: "XML files",
  },
  sql: {
    targetLanguage: "Target language",
    className: "Class name",
    classNamePlaceholder: "Defaults to table name",
    detectedDialect: "Detected dialect: {dialect}",
    convert: "Convert",
    sample: "Sample",
    copy: "Copy",
    ddlPane: "Table DDL",
    entityPane: "Entity code",
    ddlPlaceholder: "Paste a CREATE TABLE statement (MySQL / PostgreSQL / SQL Server / Oracle are detected automatically)",
    entityPlaceholder: "The generated entity appears here after you click Convert",
    emptyInput: "Paste a CREATE TABLE statement first",
    copied: "Copied",
    copyFailed: "Copy failed: {msg}",
    errors: {
      noCreateTable: "No CREATE TABLE statement found (paste the full DDL)",
      noColumns: "Could not parse any columns; check the DDL format",
    },
  },
}

export default { zh, en }
