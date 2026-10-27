/**
 * hashList 页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 表头 / 提示）在本文件；
 * - 导出的 CSV 的**列名与文件名**也走词条 —— 它们是用户要拿给别人看的产物，
 *   在英文态下留中文列名会显得没做完；
 * - 哈希值 / 文件路径 / 算法名是**数据**，不翻译。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  pickDir: "选择目录",
  recursive: "含子目录",
  patternPlaceholder: "文件名筛选，如 *.zip（可空）",
  algorithm: "算法",
  maxFileSize: "单文件上限",
  start: "开始计算",
  tip: "浏览器拖拽拿不到目录的完整路径（安全沙箱），请用系统对话框选择目录；哈希在宿主侧流式计算，1MB 缓冲顺序读，不阻塞界面",
  summary: "{count} 个文件 · 共 {size} · 耗时 {elapsed}s",
  skipped: "{count} 个跳过/失败",
  copyAll: "复制全部（校验格式）",
  exportCsv: "导出 CSV",
  onlyColumn: "仅 {alg} 列",
  allColumns: "全部算法列",
  moreErrors: "…等 {count} 条",
  colName: "文件名",
  colSize: "大小",
  emptyHint:
    "选择目录后开始生成哈希清单；发布安装包核对场景建议导出全部算法列的 CSV 随包发布",
  pickDirTitle: "选择要生成哈希清单的目录",
  pickDirFailed: "打开目录对话框失败：{msg}",
  dropNotSupported:
    "浏览器安全模型拿不到拖入项的完整路径，请用「选择目录」按钮（系统对话框）",
  needDir: "请先选择目录",
  needAlgorithm: "至少选择一种算法",
  noFiles: "目录中没有可处理的文件",
  computed: "已计算 {count} 个文件（{size}，{elapsed}s）",
  scanFailed: "扫描失败：{msg}",
  copyHashDone: "已复制（sha256sum 校验格式：哈希 *文件名）",
  copyFailed: "复制失败",
  copyBulkDone: "已复制 {count} 行（{alg} 校验格式）",
  csvHeaderPath: "相对路径",
  csvHeaderSize: "大小(字节)",
  csvFileName: "哈希清单_{alg}_{date}.csv",
  /** 宿主回推的跳过 / 失败原因（按词条键渲染） */
  errors: {
    fileTooLarge: "{path}：超过单文件上限 {maxBytes} 字节，跳过",
    fileFailed: "{path}：{detail}",
  },
} as const;

const en: PageMessages<typeof zh> = {
  pickDir: "Pick folder",
  recursive: "Include subdirectories",
  patternPlaceholder: "Filter, e.g. *.zip (optional)",
  algorithm: "Algorithms",
  maxFileSize: "Max size per file",
  start: "Start",
  tip: "The browser cannot read the full path of a dropped folder (security sandbox), so use the system dialog; hashes are computed streamingly on the host side with a 1MB buffer, without blocking the UI",
  summary: "{count} files · {size} total · {elapsed}s",
  skipped: "{count} skipped/failed",
  copyAll: "Copy all (checksum format)",
  exportCsv: "Export CSV",
  onlyColumn: "{alg} column only",
  allColumns: "All algorithm columns",
  moreErrors: "…and {count} more",
  colName: "File name",
  colSize: "Size",
  emptyHint:
    "Pick a folder to generate a hash manifest; for release checks, export the CSV with every algorithm column and ship it alongside the package",
  pickDirTitle: "Pick the folder to build the hash manifest for",
  pickDirFailed: "Could not open the folder dialog: {msg}",
  dropNotSupported:
    "The browser security model cannot read the full path of a dropped item; use the Pick folder button (system dialog)",
  needDir: "Pick a folder first",
  needAlgorithm: "Pick at least one algorithm",
  noFiles: "No processable files in the folder",
  computed: "Hashed {count} files ({size}, {elapsed}s)",
  scanFailed: "Scan failed: {msg}",
  copyHashDone: "Copied (sha256sum checksum format: hash *filename)",
  copyFailed: "Copy failed",
  copyBulkDone: "Copied {count} lines ({alg} checksum format)",
  csvHeaderPath: "Relative path",
  csvHeaderSize: "Size (bytes)",
  csvFileName: "HashManifest_{alg}_{date}.csv",
  errors: {
    fileTooLarge: "{path}: exceeds the {maxBytes}-byte per-file limit, skipped",
    fileFailed: "{path}: {detail}",
  },
};

export default { zh, en };

