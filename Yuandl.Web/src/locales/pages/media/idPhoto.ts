/**
 * idPhoto 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 🔴 转义提醒：字面花括号写成 `\\{` `\\}`（源码两个反斜杠），
 *    否则 vue-i18n 会当占位符解析并**静默吞掉**后半段。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {

  step1: '① 载入照片（拖入或点选；全部在本机处理，不上传）',
  selectPhoto: '选择照片',
  dragHint: '拖入照片后：拖拽移动、滚轮缩放对齐到框内',
  step2: '② 对齐与换底',
  resetPos: '重置位置',
  scrollDragHint: '滚轮缩放 · 拖拽移动',
  spec: '规格',
  bgColor: '底色',
  custom: '自定义',
  simpleReplace: '简易换底（替换接近底色的像素，适合纯色背景）',
  targetBgColor: '被替换的原底色',
  setWhite: '设为白色',
  tolerance: '容差',
  toleranceTip: '先调「被替换的原底色」为照片背景色，再加大容差至边缘干净；头发丝边缘可能有杂色，属简易算法正常现象',
  oneClickMatte: '一键抠除背景（从画面边缘扩散，纯前端）',
  matteTolerance: '抠图容差',
  matteTip: '从四条边向内的连通域判定：只抠「与背景连成一片」的像素， 不会误伤衣服上颜色接近背景的区域。边缘不干净就加大容差； 人物某块被误抠说明它和背景颜色太接近，可换一张对比更强的照片。',
  step3: '③ 导出',
  // 🔴 右括号在词条里（模板不再硬编码）—— 否则中英混用全角/半角括号
  downloadSingle: '下载单张（{p0}）',
  copyToClipboard: '复制到剪贴板',
  downloadSixInch: '下载六寸排版（一行四张含裁切线）',
  photoPlaceholder: '照片将显示在这里',
  size1in: '一寸 295×413',
  size2in: '二寸 413×579',
  sizeSmall2in: '小二寸 413×531',
  sizeVisa: '签证 35×45mm (413×531)',
  sizeBig1in: '大一寸 390×567',
  bgWhite: '白底',
  bgBlue: '蓝底',
  bgRed: '红底',
  bgGradient: '渐变蓝',
  cannotReadPixels: '无法读取图像像素，抠图不可用',
  selectImageFile: '请选择图片文件',
  imageLoadFailed: '图片加载失败',
  exportFailed: '导出失败',
  copiedToClipboard: '已复制到剪贴板',
  copyFailedUseDownload: '复制失败（可改用下载）',
  matteHint: '人物某块被误抠说明它和背景颜色太接近，可换一张对比更强的照片。',
  bgRemoved: '已抠除背景（{p0}% 像素，{p1} ms）',
  idPhotoFile: '证件照_{p0}.png',
  printFile: '六寸排版_{p0}张.png',
  printDone: '已生成六寸排版 {p0} 张（含裁切虚线）',
}

const en: PageMessages<typeof zh> = {

  step1: '① Load a photo (drag it in or pick it; everything is processed locally, nothing is uploaded)',
  selectPhoto: 'Select photo',
  dragHint: 'After dragging a photo in: drag to move, scroll to zoom and align it inside the frame',
  step2: '② Align and change the background',
  resetPos: 'Reset position',
  scrollDragHint: 'Scroll to zoom · drag to move',
  spec: 'Specification',
  bgColor: 'Background color',
  custom: 'Custom',
  simpleReplace: 'Simple background replacement (replaces pixels close to the background color, good for solid backgrounds)',
  targetBgColor: 'Background color to replace',
  setWhite: 'Set to white',
  tolerance: 'Tolerance',
  toleranceTip: 'First set the "background color to replace" to the photo background, then raise the tolerance until the edges are clean; stray colors along hair strands are normal for this simple algorithm',
  oneClickMatte: 'One-click background removal (spreads inward from the frame edges, pure front-end)',
  matteTolerance: 'Matting tolerance',
  matteTip: 'Connectivity is judged inward from the four edges: only pixels "connected to the background" are removed,  so areas on the clothing that are close in color to the background are not harmed. If the edge is not clean, raise the tolerance; if part of the subject was removed, its color is too close to the background — try a photo with stronger contrast.',
  step3: '③ Export',
  downloadSingle: 'Download one ({p0})',
  copyToClipboard: 'Copy to clipboard',
  downloadSixInch: 'Download the 6-inch layout (4 per row with cut lines)',
  photoPlaceholder: 'The photo shows up here',
  size1in: '1 inch 295×413',
  size2in: '2 inch 413×579',
  sizeSmall2in: 'Small 2 inch 413×531',
  sizeVisa: 'Visa 35×45mm (413×531)',
  sizeBig1in: 'Big 1 inch 390×567',
  // 🔴 英文用短词（色块只有 52px 宽，"White background" 会折行溢出）
  bgWhite: 'White',
  bgBlue: 'Blue',
  bgRed: 'Red',
  bgGradient: 'Gradient',
  cannotReadPixels: 'Cannot read the image pixels, background removal is unavailable',
  selectImageFile: 'Please select an image file',
  imageLoadFailed: 'Image failed to load',
  exportFailed: 'Export failed',
  copiedToClipboard: 'Copied to the clipboard',
  copyFailedUseDownload: 'Copy failed (use download instead)',
  matteHint: 'If part of the subject is mistakenly removed, its color is too close to the background — try a photo with stronger contrast.',
  bgRemoved: 'Background removed ({p0}% of pixels, {p1} ms)',
  idPhotoFile: 'id-photo_{p0}.png',
  printFile: 'six-inch-layout_{p0}.png',
  printDone: 'Generated {p0} six-inch layouts (with crop guides)',
}

export default { zh, en }
