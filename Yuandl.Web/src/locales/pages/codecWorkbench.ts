/**
 * codecWorkbench 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
      encode: "编码",
      decode: "解码",
      placeholder: "输入内容，自动转换",
      input: "输入",
      result: "结果",
      paste: "粘贴",
      openFile: "打开文件",
      copyResult: "复制结果",
      resultToInput: "结果 → 输入",
      clear: "清空",
      charCount: "{chars} 字符",
      resultPlaceholder: "转换结果会显示在这里",
      convertFailed: "转换失败",
      copied: "已复制到剪贴板",
      copyFailed: "复制失败：{msg}",
      pasteFailed: "粘贴失败：{msg}",
      notInHost: "当前不在宿主中，无法调用原生文件对话框",
      pickTextFile: "选择文本文件",
      pickTextFilter: "文本文件 (*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql)\\|*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql\\|所有文件 (*.*)\\|*.*",
      readOk: "已读取 {path}",
      readFailed: "读取文件失败：{msg}",
    } as const

const en: PageMessages<typeof zh> = {
      encode: "Encode",
      decode: "Decode",
      placeholder: "Enter content to convert automatically",
      input: "Input",
      result: "Result",
      paste: "Paste",
      openFile: "Open file",
      copyResult: "Copy result",
      resultToInput: "Result to input",
      clear: "Clear",
      charCount: "{chars} chars",
      resultPlaceholder: "The conversion result appears here",
      convertFailed: "Conversion failed",
      copied: "Copied to clipboard",
      copyFailed: "Copy failed: {msg}",
      pasteFailed: "Paste failed: {msg}",
      notInHost: "Not running inside the host, so the native file dialog is unavailable",
      pickTextFile: "Select a text file",
      pickTextFilter: "Text files (*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql)\\|*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql\\|All files (*.*)\\|*.*",
      readOk: "Read {path}",
      readFailed: "Failed to read the file: {msg}",
    }

export default { zh, en }
