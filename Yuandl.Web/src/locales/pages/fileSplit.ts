/**
 * fileSplit 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 文件名 / 路径 / 分片大小是**数据**，不翻译；
 * - `errors.*` 是宿主切分 / 合并失败时的词条（宿主只回 key + 参数）。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  errors: {
    sourceRequired: "请先选择要切分的源文件",
    sourceNotExist: "源文件不存在或已被移动",
    sourceEmpty: "源文件为空，无需切分",
    countOutOfRange: "份数需在 {min}–{max} 之间",
    partRequired: "请先选择任一分片文件",
    partDirMissing: "分片所在目录不存在",
    notPartGroup: "该文件不属于任何分片组（找不到 .partN 或清单）",
    partMissing: "缺少分片：{name}",
    outputConflict: "输出路径与某个分片同名，请换一个输出文件名",
  },
} as const

const en: PageMessages<typeof zh> = {
  errors: {
    sourceRequired: "Pick the source file to split first",
    sourceNotExist: "The source file does not exist or has been moved",
    sourceEmpty: "The source file is empty, so there is nothing to split",
    countOutOfRange: "The part count must be between {min} and {max}",
    partRequired: "Pick one of the part files first",
    partDirMissing: "The directory of the part file does not exist",
    notPartGroup:
      "This file does not belong to any part group (neither .partN nor a manifest was found)",
    partMissing: "Missing part: {name}",
    outputConflict:
      "The output path has the same name as one of the parts; choose another output file name",
  },
}

export default { zh, en }
