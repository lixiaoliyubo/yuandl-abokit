/**
 * permissionCalc 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（表头 / 按钮 / 提示）与「特殊位说明」「常用权限速查」的描述在本文件；
 * - `setuid` / `setgid` / `sticky` / `r` `w` `x` / `755` 这些是 **Unix 技术名词与码值**，
 *   属于「被展示的数据」，不翻译、不入词条；
 * - 视图里的 `SPECIALS` / `COMMON` 常量只存词条 key（`descKey`），渲染时再 `t()` 取值。
 */

import type { PageMessages } from '../../catalog-types/types'

const zh = {
  cardTitle: "勾选权限（点选即得数字与符号形式）",
  reverseFromNumber: "反推数字：",
  permRead: "读 r (4)",
  permWrite: "写 w (2)",
  permExecute: "执行 x (1)",
  labelPermission: "权限",
  labelOwner: "属主 u",
  labelGroup: "属组 g",
  labelOther: "其他 o",
  labelNumeric: "数字形式",
  labelSymbolic: "符号形式",
  labelCommand: "命令",
  copy: "复制",
  copied: "已复制",
  copyFailed: "复制失败",
  specialsTitle: "特殊位说明",
  commonTitle: "常用权限速查",
  labelUsage: "用途",
  tipClickRow: "点击行可回填到上方计算",
  setuidDesc: "执行时以文件属主身份运行",
  setgidDesc: "目录内新建文件继承目录属组",
  stickyDesc: "目录内仅属主可删除自己的文件（如 /tmp）",
  common755: "目录 / 可执行脚本：属主全权，其他人只读+进入",
  common644: "普通文件：属主读写，其他人只读",
  common700: "私有目录 / 私钥：仅属主可访问",
  common600: "私钥文件：仅属主读写",
  common664: "协作文件：属组可写",
  common777: "完全开放（不推荐，安全风险）",
  common1777: "共享临时目录（如 /tmp，带 sticky）",
  common4755: "setuid 可执行：以属主身份运行",
} as const

const en: PageMessages<typeof zh> = {
  cardTitle: "Tick permissions (each click updates the numeric and symbolic forms)",
  reverseFromNumber: "Reverse from number:",
  permRead: "Read r (4)",
  permWrite: "Write w (2)",
  permExecute: "Execute x (1)",
  labelPermission: "Permission",
  labelOwner: "Owner u",
  labelGroup: "Group g",
  labelOther: "Other o",
  labelNumeric: "Numeric",
  labelSymbolic: "Symbolic",
  labelCommand: "Command",
  copy: "Copy",
  copied: "Copied",
  copyFailed: "Copy failed",
  specialsTitle: "Special bits",
  commonTitle: "Common permissions",
  labelUsage: "Usage",
  tipClickRow: "Click a row to fill it back into the calculator above",
  setuidDesc: "Runs with the identity of the file owner",
  setgidDesc: "New files in the directory inherit the directory's group",
  stickyDesc: "Only the owner can delete their own files in the directory (e.g. /tmp)",
  common755: "Directory / executable script: full control for the owner, read + traverse for others",
  common644: "Regular file: read/write for the owner, read-only for others",
  common700: "Private directory / private key: owner-only access",
  common600: "Private key file: read/write for the owner only",
  common664: "Shared file: group-writable",
  common777: "Fully open (not recommended — security risk)",
  common1777: "Shared temporary directory (e.g. /tmp, with sticky)",
  common4755: "setuid executable: runs with the owner's identity",
}

export default { zh, en }
