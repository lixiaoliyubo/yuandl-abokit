/**
 * lintConfig 页的词条（中文 / English 成对）。
 * 🔴 配置键名（semi / singleQuote / printWidth…）、文件名、依赖包名是技术标识，不翻译；
 *    只有界面标签与生成文件里的注释需要翻译。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  stack: "技术栈",
  quote: "引号",
  single: "单引号",
  double: "双引号",
  semicolon: "分号",
  semiOn: "保留",
  semiOff: "去掉",
  arrowParens: "箭头函数参数括号",
  indent: "缩进",
  printWidth: "行宽",
  trailingComma: "尾随逗号",
  endOfLine: "行尾符",
  withVscode: "同时生成 VS Code 保存即格式化设置",
  copy: "复制",
  copied: "已复制",
  notePrettier: "Prettier 主配置，放在项目根目录。",
  noteIgnore: "不需要格式化的文件与目录，避免格式化第三方代码产生噪音。",
  noteEslint: "ESLint 9 的 flat config：prettier 必须放最后，用来关掉所有与格式冲突的规则。",
  noteInstall: "一次性装齐开发依赖，避免漏装某个插件导致配置启动失败。",
  noteVscode: "工作区设置：保存时先由 ESLint 自动修复，再由 Prettier 统一格式。",
  ignoreDeps: "# 依赖与构建产物",
  ignoreLock: "# 锁文件（由包管理器维护，格式化会产生无意义 diff）",
  ignoreMin: "# 压缩产物",
  ignoreDocs: "# 文档目录不参与格式化",
  tip: "flat config 需要 ESLint 9 及以上；项目里若还留着 .eslintrc 系列文件要先删掉，两套配置会被同时读取。Prettier 只负责格式，ESLint 只负责代码质量，两者重叠的规则由 eslint-config-prettier 统一关掉。",
}

const en: PageMessages<typeof zh> = {
  stack: "Stack",
  quote: "Quotes",
  single: "Single",
  double: "Double",
  semicolon: "Semicolons",
  semiOn: "Keep",
  semiOff: "Omit",
  arrowParens: "Arrow parens",
  indent: "Indent",
  printWidth: "Print width",
  trailingComma: "Trailing comma",
  endOfLine: "End of line",
  withVscode: "Also generate VS Code format-on-save settings",
  copy: "Copy",
  copied: "Copied",
  notePrettier: "Main Prettier config — keep it at the project root.",
  noteIgnore: "Files and folders Prettier should skip, so third-party code does not create noise.",
  noteEslint: "ESLint 9 flat config: prettier must come last so every formatting rule is switched off.",
  noteInstall: "Install all dev dependencies at once so no plugin is missing at startup.",
  noteVscode: "Workspace settings: ESLint fixes on save first, then Prettier normalizes formatting.",
  ignoreDeps: "# Dependencies and build output",
  ignoreLock: "# Lock files (maintained by the package manager; formatting only creates noise)",
  ignoreMin: "# Minified output",
  ignoreDocs: "# Docs are not formatted",
  tip: "Flat config requires ESLint 9 or newer. Remove any leftover .eslintrc files first — both configs would otherwise be read at once. Prettier handles formatting only, ESLint handles code quality only, and eslint-config-prettier switches off the overlapping rules.",
}

export default { zh, en }
