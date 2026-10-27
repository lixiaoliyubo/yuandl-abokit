/**
 * base64 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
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
      pickFilter: "图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)\\|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp\\|所有文件 (*.*)\\|*.*",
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
    } as const

const en: PageMessages<typeof zh> = {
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
      pickFilter: "Images (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)\\|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp\\|All files (*.*)\\|*.*",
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
    }

export default { zh, en }
