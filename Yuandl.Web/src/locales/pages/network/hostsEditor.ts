/**
 * Hosts 编辑器页的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 界面文案（按钮 / 表头 / 提示 / 弹窗）在本文件；
 * - hosts 文件路径、IP、域名、备注是**被展示的数据**，不翻译、不入词条。
 */

import type { PageMessages } from "../../catalog-types/types";

const zh = {
  reload: "重新加载",
  addMapping: "新增映射",
  tagWritable: "宿主可直接写入",
  tagUac: "保存时将弹 UAC 授权",
  activeCount: "生效 {active} / 共 {total}",
  saveAndFlush: "保存并刷新 DNS",
  colEnabled: "生效",
  colIp: "IP",
  colDomain: "域名",
  colComment: "备注",
  commentPlaceholder: "可选",
  rawHeader: "hosts 原文（条目行之外的内容：注释块、空行等保存时原样保留）",
  rebuildFromRaw: "从原文重建表格",
  saveRaw: "保存上方原文（不做表格解析）",
  rawHint:
    "表格编辑会以「新增映射」后的表格为准；直接改原文请用此按钮，两种方式二选一",
  errRead: "读取 hosts 失败：{msg}",
  confirmBody:
    "将写入 {path}（{count} 条生效映射）。保存后 DNS 解析立即受影响，确定继续？",
  confirmTitle: "保存 hosts",
  confirmOk: "保存",
  confirmCancel: "取消",
  warnFlush: "已保存，但 flushdns 异常：{msg}",
  successFlushed: "已保存并刷新 DNS 缓存",
  successSaved: "已保存",
  errSave: "保存失败：{msg}",
  errors: {
    contentRequired: "hosts 内容不能为空",
  },
} as const;

const en: PageMessages<typeof zh> = {
  reload: "Reload",
  addMapping: "Add mapping",
  tagWritable: "Host can write directly",
  tagUac: "UAC prompt on save",
  activeCount: "{active} active / {total} total",
  saveAndFlush: "Save and flush DNS",
  colEnabled: "Enabled",
  colIp: "IP",
  colDomain: "Domain",
  colComment: "Comment",
  commentPlaceholder: "Optional",
  rawHeader:
    "hosts raw text (anything outside entry lines — comment blocks, blank lines — is kept as-is on save)",
  rebuildFromRaw: "Rebuild table from raw text",
  saveRaw: "Save the raw text above (no table parsing)",
  rawHint:
    "Table edits apply to the table after “Add mapping”; to edit the raw text directly use this button — pick one of the two",
  errRead: "Failed to read hosts: {msg}",
  confirmBody:
    "About to write to {path} ({count} active mappings). DNS resolution changes immediately after saving. Continue?",
  confirmTitle: "Save hosts",
  confirmOk: "Save",
  confirmCancel: "Cancel",
  warnFlush: "Saved, but flushdns reported an issue: {msg}",
  successFlushed: "Saved and DNS cache flushed",
  successSaved: "Saved",
  errSave: "Save failed: {msg}",
  errors: {
    contentRequired: "The hosts content cannot be empty",
  },
};

export default { zh, en };

