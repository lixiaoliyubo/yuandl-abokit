/**
 * nineSlice 页的词条（中文 / English 成对）。
 *
 * 🔴 与其它页面一样：两种语言在同一文件里对照，改的时候不可能漏改一边。 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
      dropHint: "拖入图片到此处，或",
      pickImage: "选择图片",
      changeImage: "换图",
      top: "上",
      bottom: "下",
      left: "左",
      right: "右",
      originalSize: "原图 {w}×{h}",
      presetEven3x3: "均分 3×3",
      presetAvatarGrid: "头像九格（方形均分）",
      exportZip: "打包 zip 下载",
      exportDir: "导出到目录",
      cutInvalid: "切割线无效：相对边之和超过可用宽/高（中心格会为负）",
      pickImageFile: "请选择图片文件",
      pickExportDir: "选择导出目录",
      zippedOk: "已打包下载 9 张 PNG",
      exportedOk: "已导出 9 张到 {path}",
      cell1TopLeft: "1 左上",
      cell2TopCenter: "2 中上",
      cell3TopRight: "3 右上",
      cell4MiddleLeft: "4 左中",
      cell5Center: "5 中心",
      cell6MiddleRight: "6 右中",
      cell7BottomLeft: "7 左下",
      cell8BottomCenter: "8 中下",
      cell9BottomRight: "9 右下",
    } as const

const en: PageMessages<typeof zh> = {
      dropHint: "Drop an image here, or",
      pickImage: "Select image",
      changeImage: "Change image",
      top: "Top",
      bottom: "Bottom",
      left: "Left",
      right: "Right",
      originalSize: "Original {w}×{h}",
      presetEven3x3: "Even 3×3 split",
      presetAvatarGrid: "Avatar grid (square, even split)",
      exportZip: "Download as zip",
      exportDir: "Export to folder",
      cutInvalid: "Invalid cut lines: the opposite margins add up to more than the available width/height (the center cell would be negative)",
      pickImageFile: "Please select an image file",
      pickExportDir: "Select an export folder",
      zippedOk: "Packaged and downloaded 9 PNG files",
      exportedOk: "Exported 9 files to {path}",
      cell1TopLeft: "1 Top left",
      cell2TopCenter: "2 Top center",
      cell3TopRight: "3 Top right",
      cell4MiddleLeft: "4 Middle left",
      cell5Center: "5 Center",
      cell6MiddleRight: "6 Middle right",
      cell7BottomLeft: "7 Bottom left",
      cell8BottomCenter: "8 Bottom center",
      cell9BottomRight: "9 Bottom right",
    }

export default { zh, en }
