/**
 * 脚手架（ScaffoldView）—— 页面文案
 * ---------------------------------------------------------------------------
 * 命名空间：`scaffold`
 *
 * 🔴 **生成物是数据**：`.gitignore` / `.env` 的规则、注释与变量说明是**产物内容**
 *    （用户复制进自己仓库的文件），按迁移指南不翻译 —— 它们留在 `src/utils/scaffold.ts`。
 *    本词条表只覆盖界面文案：页签、卡片标题、按钮、空状态、提示消息。
 *
 * 🔴 **文件对话框 filter 里的竖线**：`|` 是 vue-i18n 的复数分隔符，
 *    所以 filter 拆成不含 `|` 的两条词条，由页面用 `join('|')` 拼回去
 *    （见 `ScaffoldView.vue` 的 `pickFilter`）。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  // ---- 页签 / 卡片标题 ----
  tabEnv: ".env 模板",
  pickStack: "选择技术栈",
  pickGroups: "选择服务分组",
  preview: "预览",

  // ---- 操作 ----
  selectAll: "全选",
  clearAll: "清空",
  copy: "复制",
  saveAsFile: "保存为文件",
  trailingNewline: "末尾保留换行",
  blankValues: "生成 .env.example（值全部留空）",
  projectName: "项目名",

  // ---- 计数与空状态 ----
  ignoreSummary: "已选 {selected} / {total} 组，共 {rules} 条规则（去重后）。",
  lineCount: "{count} 行",
  varCount: "{count} 个变量",
  emptyStack: "（未选择任何技术栈）",
  emptyGroups: "（未选择任何分组）",

  // ---- 说明 ----
  envHint: "勾「生成 .env.example」时输出可入库的模板；否则输出带示例值的 .env。记得把 .env 加进 .gitignore。",

  // ---- 提示消息 ----
  contentLabel: "内容",
  copied: "{label}已复制",
  copyFailed: "复制失败：{msg}",
  saved: "已保存 {path}",
  saveFailed: "保存失败：{msg}",
  downloaded: "已下载 {fileName}",

  // ---- 原生「另存为」对话框 ----
  saveTitle: "保存文件",
  /** filter 的每一段都是「描述|通配符」，拆开存，页面用 `|` 拼接 */
  pickFilterAll: "所有文件 (*.*)",
  pickFilterAllPattern: "*.*",

  // ---- .gitignore 分组（chips 上的标题与说明）----
  ignoreGroupCommon: "通用",
  ignoreGroupCommonHint: "操作系统与编辑器产生的垃圾文件",
  ignoreGroupNode: "Node / 前端",
  ignoreGroupNodeHint: "依赖、构建产物、缓存",
  ignoreGroupDotnet: ".NET / C#",
  ignoreGroupDotnetHint: "Visual Studio 官方模板的常用子集",
  ignoreGroupJava: "Java / Kotlin",
  ignoreGroupJavaHint: "Maven / Gradle 工程",
  ignoreGroupPython: "Python",
  ignoreGroupPythonHint: "venv、字节码、缓存",
  ignoreGroupGo: "Go",
  ignoreGroupGoHint: "二进制、测试产物",
  ignoreGroupRust: "Rust",
  ignoreGroupRustHint: "target 目录",
  ignoreGroupEnv: "环境变量与密钥",
  ignoreGroupEnvHint: "强烈建议勾上，避免误提交",
  ignoreGroupIde: "JetBrains / Rider",
  ignoreGroupIdeHint: "Rider 与 IntelliJ 系工程文件",

  // ---- .env 分组（chips 上的标题）----
  envGroupApp: "应用基础",
  envGroupApi: "接口地址",
  envGroupDb: "数据库",
  envGroupAuth: "认证",
  envGroupMail: "邮件 / 短信",
  envGroupStorage: "对象存储 / CDN",
  envGroupAi: "AI 服务",
  envGroupLog: "日志与监控",
} as const

const en: PageMessages<typeof zh> = {
  tabEnv: ".env template",
  pickStack: "Select the tech stack",
  pickGroups: "Select the service groups",
  preview: "Preview",

  selectAll: "Select all",
  clearAll: "Clear",
  copy: "Copy",
  saveAsFile: "Save as file",
  trailingNewline: "Keep a trailing newline",
  blankValues: "Generate .env.example (leave every value blank)",
  projectName: "Project name",

  ignoreSummary: "{selected} of {total} groups selected, {rules} rules in total (after de-duplication).",
  lineCount: "{count} lines",
  varCount: "{count} variables",
  emptyStack: "(no tech stack selected)",
  emptyGroups: "(no group selected)",

  envHint: "Tick Generate .env.example to get a template that can be committed; otherwise you get an .env with sample values. Remember to add .env to .gitignore.",

  contentLabel: "Content",
  copied: "{label} copied",
  copyFailed: "Copy failed: {msg}",
  saved: "Saved {path}",
  saveFailed: "Save failed: {msg}",
  downloaded: "Downloaded {fileName}",

  saveTitle: "Save file",
  pickFilterAll: "All files (*.*)",
  pickFilterAllPattern: "*.*",

  ignoreGroupCommon: "Common",
  ignoreGroupCommonHint: "Junk files produced by the OS and by editors",
  ignoreGroupNode: "Node / Frontend",
  ignoreGroupNodeHint: "Dependencies, build output and caches",
  ignoreGroupDotnet: ".NET / C#",
  ignoreGroupDotnetHint: "A common subset of the official Visual Studio templates",
  ignoreGroupJava: "Java / Kotlin",
  ignoreGroupJavaHint: "Maven / Gradle projects",
  ignoreGroupPython: "Python",
  ignoreGroupPythonHint: "venv, bytecode and caches",
  ignoreGroupGo: "Go",
  ignoreGroupGoHint: "Binaries and test artifacts",
  ignoreGroupRust: "Rust",
  ignoreGroupRustHint: "The target directory",
  ignoreGroupEnv: "Environment variables and secrets",
  ignoreGroupEnvHint: "Strongly recommended — avoids accidental commits",
  ignoreGroupIde: "JetBrains / Rider",
  ignoreGroupIdeHint: "Rider and IntelliJ project files",

  envGroupApp: "Application basics",
  envGroupApi: "API endpoints",
  envGroupDb: "Database",
  envGroupAuth: "Authentication",
  envGroupMail: "Email / SMS",
  envGroupStorage: "Object storage / CDN",
  envGroupAi: "AI services",
  envGroupLog: "Logging and monitoring",
}

export default { zh, en }
