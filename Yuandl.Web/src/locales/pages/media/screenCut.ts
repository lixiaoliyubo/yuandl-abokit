/**
 * screenCut 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  start: "开始截图",
  pickFile: "选择文件",
  saveFile: "保存文件",
  emptyTitle: "还没有图片",
  emptyHint: "点下方「开始截图」框选屏幕区域，或「选择文件」打开一张图片。",
  imageAlt: "截图",
  noHostBridge: "当前环境没有宿主桥接，截图不可用",
  canceled: "截图已取消",
  savedTo: "截图已保存：{path}",
  invalidImage: "图片无效",
  saved: "已保存",
  overlayActive: "截图覆盖层仍在屏幕上，请继续框选或按 Esc 取消",
  pickTitle: "选择图片",
  saveTitle: "保存图片",
  filterImages: "图片文件 (*.png;*.jpg;*.jpeg;*.bmp)",
  filterAll: "所有文件 (*.*)",
  /** 宿主截图终态的提示（宿主只回 noticeKey + 参数） */
  startFailed: "截图启动失败：{msg}",
  captureFailed: "截图失败：{msg}",
  capturedCopied: "截图成功并复制到剪贴板",
  captured: "截图成功",
  pinned: "已钉图：双击图片或按 Esc 关闭",
} as const;

const en: PageMessages<typeof zh> = {
  start: "Start screenshot",
  pickFile: "Open file",
  saveFile: "Save file",
  emptyTitle: "No image yet",
  emptyHint:
    'Click "Start screenshot" below to select a screen area, or "Open file" to load an image.',
  imageAlt: "Screenshot",
  noHostBridge:
    "No host bridge in the current environment, screenshots are unavailable",
  canceled: "Screenshot canceled",
  savedTo: "Screenshot saved: {path}",
  invalidImage: "Invalid image",
  saved: "Saved",
  overlayActive:
    "The screenshot overlay is still on screen, finish selecting an area or press Esc to cancel",
  pickTitle: "Select an Image",
  saveTitle: "Save an Image",
  filterImages: "Image files (*.png;*.jpg;*.jpeg;*.bmp)",
  filterAll: "All files (*.*)",
  /** 宿主截图终态的提示（宿主只回 noticeKey + 参数） */
  startFailed: "Failed to start the screenshot: {msg}",
  captureFailed: "Screenshot failed: {msg}",
  capturedCopied: "Screenshot taken and copied to the clipboard",
  captured: "Screenshot taken",
  pinned: "Pinned: double-click the image or press Esc to close it",
};

export default { zh, en };

