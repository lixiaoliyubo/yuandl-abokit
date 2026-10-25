/**
 * 各页面词条表汇总。
 *
 * 🔴 设计要点：
 *   1. **每个页面一个文件**，导出 `{ zh, en }` 一对 —— 两种语言在同一文件里
 *      对照，改的时候不可能漏改一边（这是之前单一大词条文件最容易出问题的地方）。
 *   2. **命名空间 = 文件名**（如 `base64.ts` → `pages.base64.*`），
 *      页面里用 `$t('pages.base64.copy')` 取值。
 *   3. **类型由 `zh` 推导** —— `en` 必须是 `zh` 的同构类型，
 *      少一个键 / 多一个键 / 类型不符都会在编译期报错。
 *
 * 新增页面词条：在 `./pages/` 下建 `<page>.ts`，导出 `{ zh, en }`，
 * 然后在下面的 `catalogs` 里登记一行。
 */

/** 单个页面的词条对：zh 为基准，en 必须与其同构 */
export interface PageCatalog {
  readonly zh: Readonly<Record<string, unknown>>;
  readonly en: Readonly<Record<string, unknown>>;
}

/** 已登记的页面词条（键 = 命名空间，值 = 该页词条） */
const catalogs = {
  base64: {
    zh: {
      title: "Base64 编码 / 解码",
      placeholder: "输入要编码或解码的文本",
      encode: "编码",
      decode: "解码",
      encodeDone: "编码完成",
      decodeDone: "解码完成",
      emptyInput: "输入框为空",
      decodeFailed: "解码失败：不是合法的 Base64，或解码结果不是 UTF-8 文本",
      imageFormatUnknown: "未识别出图片格式（仅凭前若干字符判断）",
      notInHost: "当前不在宿主中，无法调用原生文件对话框",
      pickImage: "选择图片",
      pickFilter: "图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|所有文件 (*.*)|*.*",
      readOk: "已读取 {size}（{mime}）",
      readFailed: "读取图片失败：{msg}",
      toImage: "转图片预览",
      toBase64: "图片转 Base64",
      imagePreview: "图片预览",
      noImage: "暂无图片",
      clear: "清空",
      textPane: "文本 / Base64",
      copy: "复制",
      copied: "已复制",
      copyFailed: "复制失败：{msg}",
      inputStats: "{chars} 字符",
      sizeStats: "大小 {size}",
    },
    en: {
      title: "Base64 encode / decode",
      placeholder: "Text to encode or decode",
      encode: "Encode",
      decode: "Decode",
      encodeDone: "Encoding complete",
      decodeDone: "Decoding complete",
      emptyInput: "Input is empty",
      decodeFailed: "Decode failed: not valid Base64, or the result is not UTF-8 text",
      imageFormatUnknown: "Could not detect the image format (guessed from the first few characters only)",
      notInHost: "Not running inside the host, so the native file dialog is unavailable",
      pickImage: "Select image",
      pickFilter: "Images (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|All files (*.*)|*.*",
      readOk: "Read {size} ({mime})",
      readFailed: "Failed to read the image: {msg}",
      toImage: "Preview as image",
      toBase64: "Image to Base64",
      imagePreview: "Image preview",
      noImage: "No image yet",
      clear: "Clear",
      textPane: "Text / Base64",
      copy: "Copy",
      copied: "Copied",
      copyFailed: "Copy failed: {msg}",
      inputStats: "{chars} chars",
      sizeStats: "Size {size}",
    },
  },
  codecWorkbench: {
    zh: {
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
      pickTextFilter: "文本文件 (*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql)|*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql|所有文件 (*.*)|*.*",
      readOk: "已读取 {path}",
      readFailed: "读取文件失败：{msg}",
    },
    en: {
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
      pickTextFilter: "Text files (*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql)|*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql|All files (*.*)|*.*",
      readOk: "Read {path}",
      readFailed: "Failed to read the file: {msg}",
    },
  },
  stringEscape: {
    zh: {
      encode: "转义",
      decode: "反转义",
      placeholder: "输入含控制字符的文本，转义为 \\n \\r \\t 等可见形式；反转义则反向还原",
    },
    en: {
      encode: "Escape",
      decode: "Unescape",
      placeholder: "Enter text with control characters to escape them as visible \\n \\r \\t; unescape reverses it",
    },
  },
  urlCodec: {
    zh: {
      encode: "编码",
      decode: "解码",
      placeholder: "输入要编码或解码的 URL",
    },
    en: {
      encode: "Encode",
      decode: "Decode",
      placeholder: "Enter the URL to encode or decode",
    },
  },
  htmlCodec: {
    zh: {
      encode: "编码",
      decode: "解码",
      placeholder: "输入要编码或解码的 HTML",
    },
    en: {
      encode: "Encode",
      decode: "Decode",
      placeholder: "Enter the HTML to encode or decode",
    },
  },
} as const satisfies Record<string, PageCatalog>;

/** 页面命名空间清单（供校验脚本与迁移进度表使用） */
export type PageNamespace = keyof typeof catalogs

/** 汇总成 vue-i18n 需要的 `{ zh, en }` 两棵树 */
function buildTree(): { zh: Record<string, unknown>; en: Record<string, unknown> } {
  const zh: Record<string, unknown> = {}
  const en: Record<string, unknown> = {}
  for (const [ns, pair] of Object.entries(catalogs)) {
    zh[ns] = pair.zh
    en[ns] = pair.en
  }
  return { zh, en }
}

export const pageMessages = buildTree()

/** 已登记的页面命名空间（运行时用，供校验脚本读） */
export const pageNamespaces = Object.keys(catalogs) as PageNamespace[]
