/**
 * apiClient 页「资源树面板」（ApiTreePanel）的词条（中文 / English 成对）。
 * 🔴 两种语言在同一文件里对照，改的时候不可能漏改一边。
 *
 *    `PageMessages<typeof zh>` 在编译期保证 `en` 与 `zh` 同构。
 *
 * 结构说明：
 * - 节点类型名（工作区 / 集合 / 文件夹 / 全局）放在**主视图**的
 *   `pages.apiClient.*` —— 主视图的「已新建 XX」也要用同一组词条，
 *   由 `utils/apiClient/model.ts` 的 `nodeTypeLabelKey()` 产出 key；
 * - 「新建 XX」是**节点名**（数据），但由本 UI 生成，故也走词条。
 */

import type { PageMessages } from '../catalog-types/types'

const zh = {
  placeholderFilter: "筛选名称",
  btnCreate: "新建",
  btnRefresh: "刷新",
  btnMultiSelect: "多选",
  batchSummary: "已选 {nodes} 节点 / {requests} 请求",
  btnDeleteSelected: "删除所选",
  globalHint: "全局变量 {vars} 项 · 全局环境 {envs} 套",
  emptyTree: "还没有任何工作区/集合",
  btnNewWorkspace: "新建工作区",
  menuNewRequest: "新建请求",
  menuNewSampleRequest: "新建示例请求（旧版默认头）",
  menuNewCollection: "新建集合",
  menuNewFolder: "新建文件夹",
  menuDelete: "删除",
  menuNewRequestSameNode: "在同节点新建请求",
  menuDuplicate: "复制为新请求",
  dialogRenameTitle: "重命名",
  btnCancel: "取消",
  btnOk: "确定",
  nodeUnnamed: "(未命名)",
  requestUnnamed: "(未命名请求)",
  newNodePrefix: "新建{type}",
  confirmTitle: "友情提示",
  confirmOk: "确定删除",
  confirmCancel: "取消删除",
  confirmDeleteNode: "您确定删除吗？",
  confirmDeleteNodeWithChildren: "您确定删除吗？包括所有请求",
  warnSelectNothing: "请先勾选要删除的节点或请求",
} as const

const en: PageMessages<typeof zh> = {
  placeholderFilter: "Filter by name",
  btnCreate: "Create",
  btnRefresh: "Refresh",
  btnMultiSelect: "Multi-select",
  batchSummary: "{nodes} node(s) / {requests} request(s) selected",
  btnDeleteSelected: "Delete the selected",
  globalHint: "{vars} global variable(s) · {envs} global environment(s)",
  emptyTree: "No workspace or collection yet",
  btnNewWorkspace: "New workspace",
  menuNewRequest: "New request",
  menuNewSampleRequest: "New sample request (legacy default headers)",
  menuNewCollection: "New collection",
  menuNewFolder: "New folder",
  menuDelete: "Delete",
  menuNewRequestSameNode: "New request in the same node",
  menuDuplicate: "Copy as a new request",
  dialogRenameTitle: "Rename",
  btnCancel: "Cancel",
  btnOk: "OK",
  nodeUnnamed: "(unnamed)",
  requestUnnamed: "(unnamed request)",
  newNodePrefix: "New {type}",
  confirmTitle: "Friendly reminder",
  confirmOk: "Delete",
  confirmCancel: "Cancel",
  confirmDeleteNode: "Are you sure you want to delete it?",
  confirmDeleteNodeWithChildren: "Are you sure you want to delete it, including all requests?",
  warnSelectNothing: "Select the nodes or requests to delete first",
}

export default { zh, en }
