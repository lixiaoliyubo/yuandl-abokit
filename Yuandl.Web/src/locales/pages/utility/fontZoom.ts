/**
 * fontZoom 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  previewTitle: '字体预览',
  refresh: '刷新',
  copyList: '复制列表',
  sample: '样张',
  reset: '还原',
  fontSize: '字号',
  fontWeight: '字重',
  weightNormal: '常规',
  weightBold: '加粗',
  background: '底色',
  bgLight: '浅',
  bgDark: '深',
  clickRowToCopy: '单击整行复制字体名。',
  zoomRuler: '屏幕放大镜标尺',
  cursorAt: '光标 (',
  zoomAboveCursor: '上方是光标附近',
  zoomPixelGrid: '像素的放大视图，格子对应单个像素； 单击任意格子复制该像素的颜色（十六进制）。标尺用于目测横跨几个像素。',
  previewTextPlaceholder: '要预览的文字',
  filterByName: '按名称筛选',
  noMatchingFont: '没有匹配的字体',
  switchOn: '开启',
  switchOff: '关闭',
  browserNoCapture: '浏览器环境无法抓取屏幕像素',
  hostCaptureRequired: '该功能依赖宿主抓屏（native.ReadScreenZoom），在应用内打开本页即可使用。',
  enableZoomHint: '打开开关后，放大镜会跟随鼠标实时显示光标附近的像素',
  zoomImage: '屏幕放大图',
  loading: '读取中…',
  fontSourceHost: '字体列表来自宿主（InstalledFontCollection），与控制面板一致。',
  fontSourceBrowser: '当前为浏览器降级模式，仅列出探测到可用的候选字体；宿主环境下会读取系统全量字体。',
  noColorPicked: '尚未取色',
  fontCount: '{p0} 种字体',
  content: '内容',
  readSystemFontsFailed: '读取系统字体失败，使用浏览器降级方案',
  captureFailed: '抓屏失败',
  colorValue: '颜色值',
  /** 复制提示里的「字体列表」标签 */
  fontListLabel: '字体列表',
  /** 复制提示里的「字体名」标签 */
  fontNameLabel: '字体名',
  copiedSuffix: '{p0}已复制',
  copyFailed: '复制失败：{p0}',
  rulerHint: '尺用于目测横跨几个像素。',
  sampleText: '我是样张 The quick brown fox 0123456789 ￥\\@#&',
  fontMicrosoftYaHei: '微软雅黑',
  fontSimSun: '宋体',
  fontSimHei: '黑体',
  fontKaiTi: '楷体',
  fontFangSong: '仿宋',
  fontDengXian: '等线',
}

const en: PageMessages<typeof zh> = {

  previewTitle: 'Font preview',
  refresh: 'Refresh',
  copyList: 'Copy list',
  sample: 'Sample',
  reset: 'Reset',
  fontSize: 'Size',
  fontWeight: 'Weight',
  weightNormal: 'Normal',
  weightBold: 'Bold',
  background: 'Background',
  bgLight: 'Light',
  bgDark: 'Dark',
  clickRowToCopy: 'Click a row to copy the font name.',
  zoomRuler: 'Screen magnifier ruler',
  cursorAt: 'Cursor (',
  zoomAboveCursor: 'A magnified view of the pixels near the cursor',
  zoomPixelGrid: 'pixel grid; each cell is one pixel. Click any cell to copy that pixel color (hex). The ruler helps you judge how many pixels it spans.',
  previewTextPlaceholder: 'Text to preview',
  filterByName: 'Filter by name',
  noMatchingFont: 'No matching fonts',
  switchOn: 'On',
  switchOff: 'Off',
  browserNoCapture: 'The browser environment cannot capture screen pixels',
  hostCaptureRequired: 'This feature relies on the host screen capture (native.ReadScreenZoom); open this page inside the app to use it.',
  enableZoomHint: 'Once enabled, the magnifier follows the mouse and shows the pixels near the cursor in real time',
  zoomImage: 'Screen magnifier image',
  loading: 'Loading…',
  fontSourceHost: 'The font list comes from the host (InstalledFontCollection), consistent with the Control Panel.',
  fontSourceBrowser: 'Currently in browser fallback mode, only probing candidate fonts that are available; in the host environment all system fonts are read.',
  noColorPicked: 'No color picked',
  fontCount: '{p0} fonts',
  content: 'content',
  readSystemFontsFailed: 'Failed to read system fonts; using the browser fallback',
  captureFailed: 'Screen capture failed',
  colorValue: 'color value',
  fontListLabel: 'font list',
  fontNameLabel: 'font name',
  copiedSuffix: '{p0}copied',
  copyFailed: 'Copy failed: {p0}',
  rulerHint: 'ruler is for eyeballing how many pixels it spans.',
  sampleText: 'I am the sample The quick brown fox 0123456789 ￥\\@#&',
  fontMicrosoftYaHei: 'Microsoft YaHei',
  fontSimSun: 'SimSun',
  fontSimHei: 'SimHei',
  fontKaiTi: 'KaiTi',
  fontFangSong: 'FangSong',
  fontDengXian: 'DengXian',
}

export default { zh, en }
