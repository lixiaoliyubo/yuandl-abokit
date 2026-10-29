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
  profileTitle: "方案",
  profileHint:
    "把当前 hosts 存成命名快照（存数据表 HostsProfile_Info，多机可复用）；切换时一键写回并刷新 DNS 缓存",
  profilePlaceholder: "选择方案",
  profileSave: "存为方案",
  profileApply: "应用",
  profilePreview: "预览",
  profileDelete: "删除",
  profilePreviewTitle: "方案「{name}」",
  profilePreviewEmpty: "（空方案，没有任何内容）",
  profileEmpty: "还没有方案",
  profileSavedAt: "保存于 {time}",
  profileMeta: "{active} 条生效 · {lines} 行",
  profileSaveTitle: "存为方案",
  profileSaveBody: "给当前 hosts 起一个方案名（同名会覆盖）：",
  profileSaved: "已保存方案「{name}」（{count} 条生效映射）",
  profileOverwritten: "已覆盖方案「{name}」（{count} 条生效映射）",
  profileTableMissing: "方案表还没建",
  profileTableMissingHint:
    "方案存在数据表 HostsProfile_Info 里。请在数据库执行一次 docs/sql/2026-10-29-hosts-profile.sql 建表，然后点「重新加载」；本地覆盖模式下会自动建表。",
  profileApplied: "已应用方案「{name}」（{count} 条生效映射）",
  profileApplyTitle: "应用方案",
  profileApplyBody: "将用方案「{name}」覆盖当前 hosts，未保存的编辑会丢失。确定继续？",
  profileDeleteTitle: "删除方案",
  profileDeleteBody: "确定删除方案「{name}」？此操作不可撤销。",
  profileDeleted: "已删除方案「{name}」",
  errProfileList: "读取方案列表失败：{msg}",
  errProfileRead: "读取方案内容失败：{msg}",
  errProfileSave: "保存方案失败：{msg}",
  errProfileApply: "应用方案失败：{msg}",
  errProfileDelete: "删除方案失败：{msg}",
  errors: {
    contentRequired: "hosts 内容不能为空",
    profileNameInvalid: "方案名不合法：只能包含中英文、数字、空格、下划线、点与连字符（1-64 字符）",
    profileIdInvalid: "方案标识不合法（缺少主键）",
    profileNotFound: "方案「{name}」不存在",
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
  profileTitle: "Profiles",
  profileHint:
    "Save the current hosts as a named snapshot (stored in the HostsProfile_Info table, reusable across machines); applying one writes it back and flushes the DNS cache",
  profilePlaceholder: "Select a profile",
  profileSave: "Save as profile",
  profileApply: "Apply",
  profilePreview: "Preview",
  profileDelete: "Delete",
  profilePreviewTitle: "Profile “{name}”",
  profilePreviewEmpty: "(empty profile, no content)",
  profileEmpty: "No profiles yet",
  profileSavedAt: "Saved {time}",
  profileMeta: "{active} active · {lines} lines",
  profileSaveTitle: "Save as profile",
  profileSaveBody: "Name this snapshot of the current hosts (an existing name is overwritten):",
  profileSaved: "Saved profile “{name}” ({count} active mappings)",
  profileOverwritten: "Overwrote profile “{name}” ({count} active mappings)",
  profileTableMissing: "The profile table does not exist yet",
  profileTableMissingHint:
    "Profiles live in the HostsProfile_Info table. Run docs/sql/2026-10-29-hosts-profile.sql once, then hit “Reload”; local override mode creates the table automatically.",
  profileApplied: "Applied profile “{name}” ({count} active mappings)",
  profileApplyTitle: "Apply profile",
  profileApplyBody:
    "Profile “{name}” will overwrite the current hosts; unsaved edits are lost. Continue?",
  profileDeleteTitle: "Delete profile",
  profileDeleteBody: "Delete profile “{name}”? This cannot be undone.",
  profileDeleted: "Deleted profile “{name}”",
  errProfileList: "Failed to load profiles: {msg}",
  errProfileRead: "Failed to read the profile content: {msg}",
  errProfileSave: "Failed to save the profile: {msg}",
  errProfileApply: "Failed to apply the profile: {msg}",
  errProfileDelete: "Failed to delete the profile: {msg}",
  errors: {
    contentRequired: "The hosts content cannot be empty",
    profileNameInvalid:
      "Invalid profile name: use letters, digits, spaces, underscores, dots and hyphens only (1-64 characters)",
    profileIdInvalid: "Invalid profile identifier (missing primary key)",
    profileNotFound: "Profile “{name}” does not exist",
  },
};

export default { zh, en };

