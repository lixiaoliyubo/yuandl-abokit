<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage, ElMessageBox } from "element-plus";
import { Clock, Close, Coin, Delete, Download, Finished, MagicStick, Plus, Promotion } from "@element-plus/icons-vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, HostCallError, formatHostError } from "@/api/bridge";
import { APP_TABLES, nowLocalIso } from "@/api/appData";
import {
  HostMessageNames,
  type ApiClientResponsePayload,
  type ApiClientWsPayload,
} from "@/api/messages";
import type {
  ApiFormRow,
  ApiHttpResponse,
  ApiRequestBody,
  ApiRequestCookie,
  ApiSendRequest,
  RequestGroupDto,
  RequestInfoDto,
} from "@/types/host";
import ApiTreePanel from "@/components/apiclient/ApiTreePanel.vue";
import ApiRequestPanel from "@/components/apiclient/ApiRequestPanel.vue";
import ApiResponsePanel from "@/components/apiclient/ApiResponsePanel.vue";
import ApiVariablePanel from "@/components/apiclient/ApiVariablePanel.vue";
import ApiCodegenPanel from "@/components/apiclient/ApiCodegenPanel.vue";
import ApiHistoryPanel from "@/components/apiclient/ApiHistoryPanel.vue";
import ApiCurlImportDialog from "@/components/apiclient/ApiCurlImportDialog.vue";
import {
  NodeTypeCode,
  bodyKindOfCode,
  codeOfBodyKind,
  createEmptyRequest,
  createNodeDraft,
  createRow,
  methodColor,
  methodName,
  nodeTypeLabelKey,
  protocolOfCode,
  appendAuthQuery,
  authHeaderRows,
  LEGACY_DEFAULT_HEADERS,
  type ApiHistoryEntry,
  type ApiNodeModel,
  type ApiRequestModel,
} from "@/utils/apiClient/model";
import type { CurlParseResult } from "@/utils/curlParser";
import {
  ancestorsOf,
  buildTree,
  cloneRequestDraft,
  collectionOf,
  nodeToDto,
  requestToDto,
  type TreeModel,
} from "@/utils/apiClient/mapper";
import {
  collectScopes,
  describeVariables,
  interpolate,
  interpolateRows,
  isRowSendable,
  mergeScopes,
} from "@/utils/apiClient/variables";
import type { EffectiveRequest } from "@/utils/apiClient/codegen";
import { mimeForExtension } from "@/utils/mimeType";
defineOptions({ name: "debugging-api-client" });

/**
 * API 客户端（Postman / Bruno 级）
 * ----------------------------------------------------------------------------
 *
 * ## 架构说明
 * - **数据落远程库**（D2 决策）：资源树与请求使用 `RequestGroup_info` /
 *   `Request_info` 两张表，只做了最小 DDL 扩列（`tools/migrate-apiclient-ddl.py`）。
 *   用新增的 `ParentId` / `NodeType` 两列把「一层分组 + 分组下请求」升格为**四层树**
 *   （工作区 / 集合 / 文件夹 / 请求）；`NodeType` 的默认值 `0`
 *   正好是「文件夹」，所以现有库行**一行都不用改**就获得了正确语义。
 * - 「发送」的 HTTP 引擎下沉到宿主
 *   `ApiHttpEngine`。**根本理由是同源策略**：页面源是 `https://app.yuandl/`，
 *   前端 `fetch` 任意第三方接口会被 CORS 拦死；此外代理（含 SOCKS）、关闭 SSL 校验、
 *   客户端证书、原始字节正文、精确 TTFB 全是进程级能力，浏览器里做不到。
 * - 响应区是 Text / Html / Cookie / Response 四视图，外加「时间线」。
 *
 * ## 数据流向
 * ```
 *  DB ──hostApi.data.list──► groups / requests (DTO)
 *                                │ buildTree
 *                                ▼
 *                          tree (ApiNodeModel / ApiRequestModel)
 *                                │ 用户在面板上**直接改模型对象**
 *                                ▼
 *        requestToDto / nodeToDto ──hostApi.data.update──► DB
 *                                │
 *                    interpolate │ (变量插值在前端做，宿主只见最终值)
 *                                ▼
 *                   hostApi.apiClient.httpSend ──► ApiHttpEngine
 *                                │
 *              apiclient.response (按 taskId 配对) ──► 响应面板 + 写历史
 * ```
 */
const nativeBridgeAvailable = isDomainAvailable("native");

/** 单集合历史条数上限（超出裁掉最旧的；历史列是 mediumtext，不宜无限增长） */
const HISTORY_LIMIT = 100;

const { t, te } = useI18n();

/**
 * 远程库操作失败的话术。
 *
 * 🔴 不用 `api/appData.ts` 的 `describeDataError` —— 它是给尚未迁移的页面用的，
 *    话术写死在共享层（含中文），本页改走自己的词条（与 Chat 页同一范式）。
 */
function dataError(cause: unknown, messageKey: string): string {
  const detail = formatHostError(cause);
  if (cause instanceof HostCallError) {
    if (cause.code === "DbNotConfigured") {
      return t("pages.apiClient.dbNotConfigured", { msg: detail });
    }
    if (cause.code === "UnknownTable") {
      return t("pages.apiClient.unknownTable", { msg: detail });
    }
  }
  return t(messageKey, { msg: detail });
}

const loading = ref(false);
const saving = ref(false);

/** 树的两个数据源（DTO 原形，结构变动后重新装配 `tree`） */
const groups = ref<RequestGroupDto[]>([]);
const requests = ref<RequestInfoDto[]>([]);

/**
 * 装配好的树。
 *
 * 🔴 这是 `ref` 而不是 `computed`：面板会**直接改写**树里的 `ApiRequestModel` /
 * `ApiNodeModel` 对象（见 `ApiRequestPanel` 文件头）。若用 computed 依赖
 * `groups`/`requests`，任何一次 DTO 变动都会重建全部模型对象，用户正在编辑的
 * 内容会被上一份 DTO 覆盖掉。所以只在「结构变了」时显式 `rebuild()`。
 */
const tree = ref<TreeModel>({ roots: [], globalNode: null, all: [] });

const selectedNodeId = ref<number | null>(null);
/** 当前打开的请求（`id === 0` 表示新建、尚未落库的草稿） */
const selectedRequest = ref<ApiRequestModel | null>(null);

const response = ref<ApiHttpResponse | null>(null);
const sending = ref(false);
/** 在飞请求的任务号（宿主回推时用它配对） */
const pendingTaskId = ref("");

/** 工具抽屉：vars 变量 / code 代码 / history 历史（Bruno 不让它们常驻占宽） */
type DrawerKind = "vars" | "code" | "history";
const drawerKind = ref<DrawerKind>("vars");
const drawerVisible = ref(false);
const drawerTitle = computed(() => {
  switch (drawerKind.value) {
    case "code":
      return t("pages.apiClient.drawerTitleCode");
    case "history":
      return t("pages.apiClient.drawerTitleHistory");
    default:
      return t("pages.apiClient.drawerTitleVars");
  }
});

/** 打开抽屉。 */
function openDrawer(kind: DrawerKind): void {
  drawerKind.value = kind;
  drawerVisible.value = true;
}

// ---------------------------------------------------------------------------
// 请求页签（Bruno 的多页签）
// ---------------------------------------------------------------------------
/**
 * 已打开的请求页签（存 Id，渲染时回树里找模型 —— rebuild 后对象身份会变，
 * 存对象会拿到一份"死"模型）。
 *
 * 🔴 只增不清：切换/关闭都由用户显式操作。刷新（rebuild）后若某个 Id 已不存在，
 * 渲染时会被 `openTabModels` 过滤掉，不留死页签。
 */
const openTabIds = ref<number[]>([]);

/** 页签的渲染模型（过滤掉已不存在于树里的请求 + 新建未落库的草稿） */
const openTabs = computed(() => {
  const result: Array<{ id: number; name: string; method: number }> = [];
  for (const id of openTabIds.value) {
    const model = findRequestById(id);
    if (model) result.push({ id, name: model.name, method: model.method });
  }
  return result;
});

/** 按 Id 找请求模型（跨节点找，页签不关心它挂在哪个集合下） */
function findRequestById(id: number): ApiRequestModel | null {
  if (!id) return null;
  for (const node of tree.value.all) {
    const found = node.requests.find((item) => item.id === id);
    if (found) return found;
  }
  return null;
}

/** 点页签：切过去（切走前先落库，与点树的同一套纪律） */
async function activateTab(id: number): Promise<void> {
  if (selectedRequest.value?.id === id) return;
  const model = findRequestById(id);
  if (!model) return;
  await onSelectRequest(model);
}

/** 关页签：先落库再关；关掉的是当前页签时，激活相邻页签（没有则清空） */
async function closeTab(id: number): Promise<void> {
  const index = openTabIds.value.indexOf(id);
  if (index < 0) return;

  if (selectedRequest.value?.id === id) {
    await saveIfDirty();
    await flushSidePanelSave();
    const neighborId =
      openTabIds.value[index + 1] ?? openTabIds.value[index - 1] ?? 0;
    selectedRequest.value = neighborId ? findRequestById(neighborId) : null;
    selectedNodeId.value = selectedRequest.value?.groupId ?? null;
    response.value = null;
    wsMessages.value = [];
  }

  openTabIds.value = openTabIds.value.filter((item) => item !== id);
}

/** 新建请求时挂载的目标节点（选中节点 → 任一集合 → 第一个根节点） */
function targetNodeForCreate(): ApiNodeModel | null {
  return (
    tree.value.all.find((node) => node.id === selectedNodeId.value) ??
    tree.value.all.find((node) => node.nodeType === NodeTypeCode.Collection) ??
    tree.value.roots[0] ??
    null
  );
}

/** 页签栏的「+」：在当前选中的集合里新建请求并开页签 */
async function addTabRequest(): Promise<void> {
  const target = targetNodeForCreate();
  if (!target) {
    ElMessage.warning(t("pages.apiClient.warnNoCollection"));
    return;
  }
  await onAddRequest(target);
}

// ---------------------------------------------------------------------------
// 可拖分隔条
// ---------------------------------------------------------------------------
/** 请求区占工作区高度的百分比（持久化到 localStorage，下次进来保持用户的习惯） */
const SPLIT_KEY = "apiclient.splitPct";
const splitPct = ref(Number(localStorage.getItem(SPLIT_KEY)) || 42);

/** 拖动进行中的标记（onBeforeUnmount 时移除全局监听） */
let splitDragging = false;

/** 启动拆分拖拽。 */
function startSplitDrag(event: MouseEvent): void {
  event.preventDefault();
  splitDragging = true;
  document.addEventListener("mousemove", onSplitDrag);
  document.addEventListener("mouseup", endSplitDrag);
  document.body.style.cursor = "row-resize";
  document.body.style.userSelect = "none";
}

/** 响应拆分拖拽事件。 */
function onSplitDrag(event: MouseEvent): void {
  if (!splitDragging) return;
  const main = document.querySelector(".apiclient__main");
  if (!main) return;
  const rect = main.getBoundingClientRect();
  const offset = event.clientY - rect.top;
  // 🔴 首尾各留 10%：拖没了请求区或响应区都算"把界面拖坏了"，直接夹住
  const pct = Math.min(80, Math.max(10, (offset / rect.height) * 100));
  splitPct.value = Math.round(pct);
}

/** 处理 end Split 拖拽。 */
function endSplitDrag(): void {
  splitDragging = false;
  document.removeEventListener("mousemove", onSplitDrag);
  document.removeEventListener("mouseup", endSplitDrag);
  document.body.style.cursor = "";
  document.body.style.userSelect = "";
  localStorage.setItem(SPLIT_KEY, String(splitPct.value));
}

/** WebSocket 会话 */
const wsSessionId = ref("");
const wsConnected = ref(false);
interface WsMessage {
  id: number;
  direction: "in" | "out" | "system";
  text: string;
  binary: boolean;
  at: string;
}
const wsMessages = ref<WsMessage[]>([]);
const wsInput = ref("");
let wsSeq = 0;

const unsubscribers: Array<() => void> = [];

// ---------------------------------------------------------------------------
// 派生状态
// ---------------------------------------------------------------------------
/** 当前请求所属的节点（决定环境 / Cookie / 节点变量的作用域） */
const ownerNode = computed<ApiNodeModel | null>(() => {
  if (selectedRequest.value) {
    return (
      tree.value.all.find(
        (node) => node.id === selectedRequest.value?.groupId,
      ) ?? null
    );
  }
  if (selectedNodeId.value === null) return null;
  return (
    tree.value.all.find((node) => node.id === selectedNodeId.value) ?? null
  );
});

/** 当前请求的祖先链（从外到内），用于变量作用域与环境继承 */
const ancestors = computed<ApiNodeModel[]>(() => {
  const groupId = selectedRequest.value?.groupId ?? selectedNodeId.value;
  if (groupId === null || groupId === undefined) return [];
  return ancestorsOf(tree.value, groupId);
});

/** 起作用的环境名（取最内层定义过环境的祖先的 activeEnv） */
const activeEnv = computed(() => {
  for (let i = ancestors.value.length - 1; i >= 0; i--) {
    const node = ancestors.value[i];
    if (node.environments.length > 0) return node.activeEnv;
  }
  return "";
});

/** 作用域链（低 → 高） */
const scopes = computed(() =>
  collectScopes(
    ancestors.value,
    selectedRequest.value,
    tree.value.globalNode,
    activeEnv.value,
  ),
);

/** 合并后的扁平变量表 */
const mergedVariables = computed(() => mergeScopes(scopes.value));

/** 「插入变量」面板用的清单（带来源层） */
const variables = computed(() => describeVariables(scopes.value));

// ---------------------------------------------------------------------------
// 加载与装配
// ---------------------------------------------------------------------------
/** 按 DTO 重新装配树（只在结构变动后调用） */
function rebuild(): void {
  tree.value = buildTree(groups.value, requests.value);
}

/**
 * 确保「全局配置单例行」存在。
 *
 * 全局变量 / 全局 Cookie / 全局环境都挂在这一行上，没有它这些能力就是灰的。
 * 因此在加载时**幂等**地补一行（只在与全局无关的字段上给默认值），
 * 而不是等用户点按钮时才创建 —— 少一个「为什么新建按钮是灰的」的困惑。
 */
async function ensureGlobalNode(rows: RequestGroupDto[]): Promise<void> {
  if (rows.some((row) => row.nodeType === NodeTypeCode.Global)) return;

  const draft = createNodeDraft(
    NodeTypeCode.Global,
    0,
    t("pages.apiClient.globalNodeName"),
  );
  const id = await hostApi.data.insert<Partial<RequestGroupDto>>(
    APP_TABLES.apiNode,
    draft,
  );
  groups.value.push({ ...draft, id });
}

/**
 * 从库里加载。
 *
 * @param keepSelection 是否按 Id 恢复原选中项（结构变动后为 `true`）
 */
async function load(keepSelection = true): Promise<void> {
  loading.value = true;
  try {
    const [groupRows, requestRows] = await Promise.all([
      hostApi.data.list<RequestGroupDto>(APP_TABLES.apiNode),
      hostApi.data.list<RequestInfoDto>(APP_TABLES.apiRequest),
    ]);

    groups.value = groupRows;
    requests.value = requestRows;

    await ensureGlobalNode(groupRows);
    rebuild();
    restoreSelection(keepSelection);
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errLoadData"));
  } finally {
    loading.value = false;
  }
}

/** 按 Id 把选中态重新对到新装配的模型对象上（对象身份在 rebuild 后会变） */
function restoreSelection(keep: boolean): void {
  const previousRequestId = keep ? (selectedRequest.value?.id ?? 0) : 0;
  const previousNodeId = keep ? selectedNodeId.value : null;

  if (previousRequestId > 0) {
    for (const node of tree.value.all) {
      const found = node.requests.find((item) => item.id === previousRequestId);
      if (found) {
        selectedRequest.value = found;
        selectedNodeId.value = node.id;
        return;
      }
    }
  }

  if (previousNodeId !== null) {
    const found = tree.value.all.find((node) => node.id === previousNodeId);
    if (found) {
      selectedNodeId.value = found.id;
      selectedRequest.value = null;
      return;
    }
  }

  // 无有效选中项：默认落到根节点上（若树里连根都没有，就保持空）
  selectedRequest.value = null;
  selectedNodeId.value = tree.value.roots[0]?.id ?? null;
}

// ---------------------------------------------------------------------------
// 保存
// ---------------------------------------------------------------------------
/**
 * 把当前请求落库（`id === 0` 走插入，否则走更新）。
 *
 * @returns 是否落库成功
 */
async function saveRequest(): Promise<boolean> {
  const request = selectedRequest.value;
  if (!request) return true;

  saving.value = true;
  try {
    const dto = requestToDto(request);
    if (request.id > 0) {
      await hostApi.data.update<Partial<RequestInfoDto>>(
        APP_TABLES.apiRequest,
        dto,
      );
    } else {
      const id = await hostApi.data.insert<Partial<RequestInfoDto>>(
        APP_TABLES.apiRequest,
        dto,
      );
      request.id = id;
      // 同步回 DTO 源，避免「保存后刷新又变回未保存」
      requests.value = [...requests.value, { ...(dto as RequestInfoDto), id }];
    }

    dirty.value = false;
    ElMessage.success(t("pages.apiClient.msgSaved"));
    return true;
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errSaveRequest"));
    return false;
  } finally {
    saving.value = false;
  }
}

/** 节点改名 / 改变量后落库 */
async function saveNode(node: ApiNodeModel): Promise<boolean> {
  try {
    await hostApi.data.update<Partial<RequestGroupDto>>(
      APP_TABLES.apiNode,
      nodeToDto(node),
    );
    return true;
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errSaveNode"));
    return false;
  }
}

/** 当前请求是否有未保存改动 */
const dirty = ref(false);

/**
 * 切换选中项前先把改动存掉。
 *
 * 为什么不做「每次输入自动存」：请求体可能几十 KB，每次敲键都过一遍跨进程桥接
 * 会明显卡顿（且 SQLite/TiDB 侧写放大）。这里用「切走即存」+ 显式保存按钮，
 * 兼顾不丢数据与不卡输入。
 */
async function saveIfDirty(): Promise<void> {
  if (!dirty.value) return;
  await saveRequest();
}

// ---------------------------------------------------------------------------
// 选中
// ---------------------------------------------------------------------------
async function onSelectNode(node: ApiNodeModel): Promise<void> {
  await saveIfDirty();
  // ownerNode 要变了，先把侧栏对旧节点的改动落库，否则会被算到新节点头上
  await flushSidePanelSave();
  selectedNodeId.value = node.id;
}

/** 响应选择请求事件。 */
async function onSelectRequest(request: ApiRequestModel): Promise<void> {
  if (selectedRequest.value?.id === request.id) return;
  await saveIfDirty();
  await flushSidePanelSave();
  selectedRequest.value = request;
  selectedNodeId.value = request.groupId;
  // 打开成页签（Bruno：点树里的请求 = 开一个页签，重复点击 = 激活已有页签）
  if (request.id > 0 && !openTabIds.value.includes(request.id)) {
    openTabIds.value = [...openTabIds.value, request.id];
  }
  response.value = null;
  wsMessages.value = [];
}

// ---------------------------------------------------------------------------
// 树操作
// ---------------------------------------------------------------------------
async function onAddNode(payload: {
  nodeType: number;
  parentId: number;
  name: string;
}): Promise<void> {
  try {
    const draft = createNodeDraft(
      payload.nodeType,
      payload.parentId,
      payload.name,
    );
    const id = await hostApi.data.insert<Partial<RequestGroupDto>>(
      APP_TABLES.apiNode,
      draft,
    );
    groups.value.push({ ...draft, id });
    rebuild();
    selectedNodeId.value = id;
    ElMessage.success(
      t("pages.apiClient.msgNodeCreated", {
        type: t(nodeTypeLabelKey(payload.nodeType)),
      }),
    );
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errAddNode"));
  }
}

/**
 * 把一个请求草稿插入库并选中它（新建请求与 cURL 导入共用）。
 *
 * 🔴 抽出来是为了让「新建」只有一条落库路径 —— 否则 cURL 导入会再抄一遍
 *    insert / rebuild / 开页签 / 清脏标记，两处必然慢慢走样。
 *
 * @param node 挂载的节点
 * @param draft 请求草稿
 */
async function insertRequest(
  node: ApiNodeModel,
  draft: ApiRequestModel,
): Promise<void> {
  const dto = requestToDto(draft);
  const id = await hostApi.data.insert<Partial<RequestInfoDto>>(
    APP_TABLES.apiRequest,
    dto,
  );
  requests.value.push({ ...(dto as RequestInfoDto), id });

  rebuild();
  const created = tree.value.all
    .find((item) => item.id === node.id)
    ?.requests.find((item) => item.id === id);
  if (created) {
    selectedRequest.value = created;
    selectedNodeId.value = node.id;
    dirty.value = false;
    response.value = null;
    // 新建的请求立即开成页签（`addTabRequest` / 树右键两条路都走这里）
    if (id > 0 && !openTabIds.value.includes(id)) {
      openTabIds.value = [...openTabIds.value, id];
    }
  }
}

/**
 * 新建请求。
 *
 * @param node 挂载的节点
 * @param sample 是否带入 9 个预置请求头
 */
async function onAddRequest(node: ApiNodeModel, sample = false): Promise<void> {
  try {
    const draft = createEmptyRequest(
      node.id,
      0,
      t("pages.apiClient.defaultRequestName"),
    );
    if (sample) {
      // 预置的 9 个头（含 baidu 专用的 Host / referer）—— 保留为**可选**入口，
      // 不让每个新请求都被三个错头污染
      draft.headers = LEGACY_DEFAULT_HEADERS.map((row) => ({ ...row }));
      draft.url = "https://www.baidu.com";
      draft.name = t("pages.apiClient.sampleRequestName");
    }

    await insertRequest(node, draft);
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errAddRequest"));
  }
}

/** 响应重命名节点事件。 */
async function onRenameNode(payload: {
  node: ApiNodeModel;
  name: string;
}): Promise<void> {
  const dto = groups.value.find((row) => row.id === payload.node.id);
  if (dto) dto.name = payload.name;
  payload.node.name = payload.name;
  await saveNode(payload.node);
}

/** 收集一个节点下的全部子孙节点 Id（含自身）——删除要连子孙一起删，否则会留下孤儿 */
function descendantNodeIds(root: ApiNodeModel): number[] {
  const ids: number[] = [root.id];
  const stack: ApiNodeModel[] = [...root.children];
  while (stack.length > 0) {
    const node = stack.pop()!;
    ids.push(node.id);
    stack.push(...node.children);
  }
  return ids;
}

/** 收集一棵子树下全部请求 Id */
function descendantRequestIds(roots: ApiNodeModel[]): number[] {
  const ids: number[] = [];
  const stack: ApiNodeModel[] = [...roots];
  while (stack.length > 0) {
    const node = stack.pop()!;
    ids.push(...node.requests.map((item) => item.id).filter((id) => id > 0));
    stack.push(...node.children);
  }
  return ids;
}

/** 响应删除节点事件。 */
async function onDeleteNode(node: ApiNodeModel): Promise<void> {
  try {
    await saveIfDirty();

    const nodeIds = descendantNodeIds(node);
    const requestIds = descendantRequestIds([node]);

    // 先删请求再删节点：外键不在库里（两张表是独立表），但先删「叶子」语义更清楚
    if (requestIds.length > 0)
      await hostApi.data.removeMany(APP_TABLES.apiRequest, requestIds);
    await hostApi.data.removeMany(APP_TABLES.apiNode, nodeIds);

    // 被删的正好含当前选中项 → 清空选中，避免面板继续编辑一个已不存在的对象
    if (
      selectedRequest.value &&
      requestIds.includes(selectedRequest.value.id)
    ) {
      selectedRequest.value = null;
      response.value = null;
      dirty.value = false;
    }
    if (
      selectedNodeId.value !== null &&
      nodeIds.includes(selectedNodeId.value)
    ) {
      selectedNodeId.value = null;
    }

    await load();
    ElMessage.success(t("pages.apiClient.msgDeleted"));
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errDeleteNode"));
  }
}

/** 响应删除请求事件。 */
async function onDeleteRequest(request: ApiRequestModel): Promise<void> {
  try {
    await hostApi.data.remove(APP_TABLES.apiRequest, request.id);
    requests.value = requests.value.filter((row) => row.id !== request.id);

    if (selectedRequest.value?.id === request.id) {
      selectedRequest.value = null;
      response.value = null;
      dirty.value = false;
    }

    rebuild();
    ElMessage.success(t("pages.apiClient.msgDeleted"));
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errDeleteRequest"));
  }
}

/** 响应克隆请求事件。 */
async function onCloneRequest(request: ApiRequestModel): Promise<void> {
  try {
    await saveIfDirty();
    const draft = cloneRequestDraft(
      request,
      request.groupId,
      t("pages.apiClient.msgCopySuffix"),
    );
    const dto = requestToDto(draft);
    const id = await hostApi.data.insert<Partial<RequestInfoDto>>(
      APP_TABLES.apiRequest,
      dto,
    );
    requests.value.push({ ...(dto as RequestInfoDto), id });
    rebuild();

    const created = tree.value.all
      .find((item) => item.id === request.groupId)
      ?.requests.find((item) => item.id === id);
    if (created) {
      selectedRequest.value = created;
      dirty.value = false;
    }

    ElMessage.success(t("pages.apiClient.msgCopied"));
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errCloneRequest"));
  }
}

/** 响应批量删除事件。 */
async function onBatchDelete(payload: {
  nodes: ApiNodeModel[];
  requests: ApiRequestModel[];
}): Promise<void> {
  const requestIds = [
    ...payload.requests.map((item) => item.id).filter((id) => id > 0),
    ...descendantRequestIds(payload.nodes),
  ];
  // 节点之间可能有祖先关系，去重避免同一 Id 重复下发
  const nodeIds = [...new Set(payload.nodes.flatMap(descendantNodeIds))];

  if (requestIds.length === 0 && nodeIds.length === 0) return;

  try {
    await ElMessageBox.confirm(
      t("pages.apiClient.confirmBatchDeleteBody", {
        nodes: payload.nodes.length,
        requests: payload.requests.length,
      }),
      t("pages.apiClient.confirmTitle"),
      {
        confirmButtonText: t("pages.apiClient.confirmOk"),
        cancelButtonText: t("pages.apiClient.confirmCancel"),
        type: "warning",
      },
    );
  } catch {
    return;
  }

  try {
    await saveIfDirty();
    if (requestIds.length > 0)
      await hostApi.data.removeMany(APP_TABLES.apiRequest, requestIds);
    if (nodeIds.length > 0)
      await hostApi.data.removeMany(APP_TABLES.apiNode, nodeIds);

    if (
      selectedRequest.value &&
      requestIds.includes(selectedRequest.value.id)
    ) {
      selectedRequest.value = null;
      response.value = null;
      dirty.value = false;
    }
    if (
      selectedNodeId.value !== null &&
      nodeIds.includes(selectedNodeId.value)
    ) {
      selectedNodeId.value = null;
    }

    await load();
    ElMessage.success(
      t("pages.apiClient.msgBatchDeleted", {
        nodes: nodeIds.length,
        requests: requestIds.length,
      }),
    );
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errBatchDelete"));
  }
}

/** 判断 `candidateId` 是否是 `ancestorId` 的子孙（拖拽防环） */
function isDescendant(ancestorId: number, candidateId: number): boolean {
  const ancestor = tree.value.all.find((node) => node.id === ancestorId);
  if (!ancestor) return false;
  return descendantNodeIds(ancestor).includes(candidateId);
}

/**
 * 处理拖拽移动。
 *
 * 序号策略：**把目标层级的所有兄弟重排一遍**（步长 10），而不是只给被移动项算一个
 * 中间值。理由：只算中间值在多级拖拽后会产生小数/相等值，界面上就会出现「顺序
 * 看着对、重启后变了」。重排一次的代价只是几条 UPDATE，换来顺序完全确定。
 */
async function onMove(payload: {
  kind: "node" | "request";
  id: number;
  targetKind: "node" | "request";
  targetId: number;
  dropType: "before" | "after" | "inner";
}): Promise<void> {
  try {
    await saveIfDirty();

    if (payload.kind === "node") {
      const moved = tree.value.all.find((node) => node.id === payload.id);
      if (!moved) return;

      const targetNode =
        payload.targetKind === "node"
          ? tree.value.all.find((node) => node.id === payload.targetId)
          : tree.value.all.find((node) =>
              node.requests.some((item) => item.id === payload.targetId),
            );
      if (!targetNode) return;

      // 🔴 防环：不能把节点拖进自己的子孙里，否则这棵子树会从树上脱落（谁也不再引用它）
      if (
        payload.dropType === "inner" &&
        isDescendant(moved.id, targetNode.id)
      ) {
        ElMessage.warning(t("pages.apiClient.warnMoveIntoSelf"));
        return;
      }

      const newParentId =
        payload.dropType === "inner" ? targetNode.id : targetNode.parentId;
      // 防环的第二种形态：拖到自己的直接父级「里面」= 原地不动，直接忽略
      if (newParentId === moved.parentId && payload.dropType === "inner")
        return;

      const siblings = groups.value
        .filter((row) => row.parentId === newParentId && row.id !== moved.id)
        .sort((a, b) => (a.sort ?? 0) - (b.sort ?? 0) || a.id - b.id);

      const insertAt = indexForDrop(siblings, payload, (row) => row.id);
      siblings.splice(insertAt, 0, { id: moved.id } as RequestGroupDto);

      await hostApi.data.update<Partial<RequestGroupDto>>(APP_TABLES.apiNode, {
        id: moved.id,
        parentId: newParentId,
      });

      await renumber(
        siblings.map((row) => row.id),
        (id, sort) =>
          hostApi.data.update<Partial<RequestGroupDto>>(APP_TABLES.apiNode, {
            id,
            sort,
          }),
      );
    } else {
      const moved = requests.value.find((row) => row.id === payload.id);
      if (!moved) return;

      const targetRequest =
        payload.targetKind === "request"
          ? requests.value.find((row) => row.id === payload.targetId)
          : undefined;
      const targetNode = tree.value.all.find(
        (node) =>
          node.id ===
          (targetRequest ? targetRequest.groupId : payload.targetId),
      );
      if (!targetNode) return;

      const newGroupId =
        payload.dropType === "inner" || !targetRequest
          ? targetNode.id
          : targetRequest.groupId;

      const siblings = requests.value
        .filter((row) => row.groupId === newGroupId && row.id !== moved.id)
        .sort((a, b) => (a.sort ?? 0) - (b.sort ?? 0) || a.id - b.id);

      const insertAt = indexForDrop(siblings, payload, (row) => row.id);
      siblings.splice(insertAt, 0, { id: moved.id } as RequestInfoDto);

      await hostApi.data.update<Partial<RequestInfoDto>>(
        APP_TABLES.apiRequest,
        {
          id: moved.id,
          groupId: newGroupId,
        },
      );

      await renumber(
        siblings.map((row) => row.id),
        (id, sort) =>
          hostApi.data.update<Partial<RequestInfoDto>>(APP_TABLES.apiRequest, {
            id,
            sort,
          }),
      );
    }

    await load();
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errMoveNode"));
  }
}

/** 算出插入下标（`before` → 目标之前，`after`/`inner` → 目标之后，找不到则追加到末尾） */
function indexForDrop<T>(
  siblings: T[],
  payload: { targetId: number; dropType: "before" | "after" | "inner" },
  idOf: (item: T) => number,
): number {
  if (payload.dropType === "inner") return siblings.length;
  const index = siblings.findIndex((item) => idOf(item) === payload.targetId);
  if (index < 0) return siblings.length;
  return payload.dropType === "before" ? index : index + 1;
}

/** 按步长 10 重排一组同级节点的 `sort`（顺序完全确定，不产生相等值） */
async function renumber(
  ids: number[],
  write: (id: number, sort: number) => Promise<number>,
): Promise<void> {
  await Promise.all(ids.map((id, index) => write(id, (index + 1) * 10)));
}

// ---------------------------------------------------------------------------
// 请求组装
// ---------------------------------------------------------------------------
/** 请求体 Content-Type（raw / binary 用） */
function contentTypeOf(
  request: ApiRequestModel,
  kind: string,
  protocol: string,
): string {
  if (request.contentType) return request.contentType;
  if (protocol === "graphql") return "application/json";
  if (protocol === "soap") return "text/xml; charset=utf-8";
  if (kind === "binary") {
    const path = request.binaryFile;
    const dot = path.lastIndexOf(".");
    return dot < 0
      ? "application/octet-stream"
      : mimeForExtension(path.slice(dot));
  }
  return "application/json";
}

/** 表行 → 引擎的表单行（`valueType === 2` 是文件） */
function toFormRow(row: {
  key: string;
  value: string;
  valueType: number;
}): ApiFormRow {
  return {
    key: row.key,
    value: row.value,
    isFile: row.valueType === 2,
    enabled: true,
  };
}

/**
 * 取本次请求生效的 Cookie（全局 + 节点级）。
 *
 * 域过滤：`domain` 留空视为「所有域都带」；否则按「主机名以该域结尾」匹配
 * （去掉前导 `.`，这样 `.example.com` 与默认域都能正确匹配子域）。
 */
function effectiveCookies(request: ApiRequestModel): ApiRequestCookie[] {
  const host = hostOf(interpolate(request.url, mergedVariables.value).text);
  const sources = [
    ...(tree.value.globalNode?.cookies ?? []),
    ...(ownerNode.value?.cookies ?? []),
  ];

  return sources
    .filter((cookie) => cookie.name.trim().length > 0)
    .filter((cookie) => {
      const domain = cookie.domain.replace(/^\./, "").toLowerCase();
      if (!domain) return true;
      return (
        host.toLowerCase() === domain ||
        host.toLowerCase().endsWith(`.${domain}`)
      );
    })
    .map((cookie) => ({
      name: cookie.name,
      value: cookie.value,
      domain: cookie.domain,
      path: cookie.path || "/",
    }));
}

/** 从 URL 里取主机名（取不到回空串） */
function hostOf(url: string): string {
  try {
    return new URL(url).hostname;
  } catch {
    // 未插值完的 URL（含 `{{}}`）解析失败属正常，按「无主机」处理
    return "";
  }
}

/** 组装「已完成变量插值的有效请求」（发送与代码生成共用同一份） */
const effectiveRequest = computed<EffectiveRequest | null>(() => {
  const request = selectedRequest.value;
  if (!request) return null;

  const values = mergedVariables.value;
  const protocol = protocolOfCode(request.protocol);
  const kind = bodyKindOfCode(request.dataFormat);

  const headerRows = interpolateRows(
    request.headers.filter(isRowSendable),
    values,
  ).rows;
  const cookies = effectiveCookies(request);

  // 认证（Bruno 的 Auth 页签）：值同样允许引用变量，先插值再组装
  const auth = request.auth;
  const authRows = authHeaderRows({
    ...auth,
    token: interpolate(auth.token, values).text,
    username: interpolate(auth.username, values).text,
    password: interpolate(auth.password, values).text,
    value: interpolate(auth.value, values).text,
  });
  // API Key 走查询参数时追加到 URL（先插值 URL，再拼参数）
  const authedUrl = appendAuthQuery(interpolate(request.url, values).text, {
    ...auth,
    value: interpolate(auth.value, values).text,
    key: interpolate(auth.key, values).text,
  });

  return {
    // GraphQL / SOAP 走 POST（宿主也会按协议强制）；REST 用用户选的方法
    method: protocol === "rest" ? methodName(request.method) : "POST",
    url: authedUrl,
    protocol,
    headers: [
      ...headerRows.map((row) => ({ key: row.key, value: row.value })),
      ...authRows,
    ],
    cookieHeader: cookies
      .map((cookie) => `${cookie.name}=${cookie.value}`)
      .join("; "),
    bodyKind: kind,
    bodyText: interpolate(request.raw, values).text,
    contentType: contentTypeOf(request, kind, protocol),
    urlencodedRows: interpolateRows(
      request.xFormData.filter(isRowSendable),
      values,
    ).rows.map(toFormRow),
    formRows: interpolateRows(
      request.formData.filter(isRowSendable),
      values,
    ).rows.map(toFormRow),
    binaryFile: request.binaryFile,
    options: request.options,
  };
});

/** 插值后仍未解析到的变量名（提示用户「这个变量没定义」，而不是静默发出去） */
const missingVariables = computed<string[]>(() => {
  const request = selectedRequest.value;
  if (!request) return [];

  const values = mergedVariables.value;
  const found = new Set<string>();

  const url = interpolate(request.url, values);
  url.missing.forEach((name) => found.add(name));

  for (const group of [
    request.headers,
    request.params,
    request.formData,
    request.xFormData,
  ]) {
    for (const name of interpolateRows(group.filter(isRowSendable), values)
      .missing)
      found.add(name);
  }

  for (const name of interpolate(request.raw, values).missing) found.add(name);
  return [...found];
});

/** 代码生成面板的提示（curl 表达不了 gRPC / WebSocket） */
const codegenHint = computed(() => {
  const request = selectedRequest.value;
  if (!request) return undefined;
  const protocol = protocolOfCode(request.protocol);
  if (protocol === "grpc") {
    return t("pages.apiClient.codegenHintGrpc");
  }
  if (protocol === "websocket") {
    return t("pages.apiClient.codegenHintWs");
  }
  return undefined;
});

// ---------------------------------------------------------------------------
// 发送
// ---------------------------------------------------------------------------
/** 把有效请求转成宿主能吃的发送包 */
function toSendRequest(eff: EffectiveRequest): ApiSendRequest {
  const body: ApiRequestBody = (() => {
    switch (eff.bodyKind) {
      case "raw":
        return {
          kind: "raw",
          text: eff.bodyText,
          contentType: eff.contentType,
        };
      case "urlencoded":
        return { kind: "urlencoded", rows: eff.urlencodedRows };
      case "formdata":
        return { kind: "formdata", rows: eff.formRows };
      case "binary":
        return {
          kind: "binary",
          filePath: eff.binaryFile,
          fileContentType: eff.contentType,
        };
      default:
        return { kind: "none" };
    }
  })();

  return {
    // 宿主只认这三种（WebSocket / gRPC 走各自的通道），类型上就限定死了
    protocol:
      eff.protocol === "graphql"
        ? "graphql"
        : eff.protocol === "soap"
          ? "soap"
          : "rest",
    method: eff.method,
    url: eff.url,
    headers: eff.headers.map((header) => ({
      key: header.key,
      value: header.value,
      enabled: true,
    })),
    cookies: effectiveCookies(selectedRequest.value!),
    body,
    // 超时由宿主用逐请求的 CancellationToken 实现，所以这里可以放心传 options
    options: selectedRequest.value?.options,
  };
}

/** 发送数据。 */
async function send(): Promise<void> {
  const request = selectedRequest.value;
  const eff = effectiveRequest.value;
  if (!request || !eff) {
    ElMessage.warning(t("pages.apiClient.warnSelectRequest"));
    return;
  }

  const protocol = protocolOfCode(request.protocol);
  if (protocol === "grpc") {
    ElMessage.warning(t("pages.apiClient.warnGrpcUnsupported"));
    return;
  }
  if (protocol === "websocket") {
    await toggleWebSocket();
    return;
  }
  if (!eff.url.trim()) {
    ElMessage.warning(t("pages.apiClient.warnNoUrl"));
    return;
  }
  if (missingVariables.value.length > 0) {
    // 未定义变量会被原样发出（`{{baseUrl}}` 当字面量），这里先提醒一次而不是静默失败
    try {
      await ElMessageBox.confirm(
        t("pages.apiClient.confirmMissingVarsBody", {
          names: missingVariables.value.join(
            t("pages.apiClient.listSeparator"),
          ),
        }),
        t("pages.apiClient.confirmTitle"),
        {
          confirmButtonText: t("pages.apiClient.confirmMissingVarsOk"),
          cancelButtonText: t("pages.apiClient.confirmMissingVarsCancel"),
          type: "warning",
        },
      );
    } catch {
      return;
    }
  }

  // 发送前先落库：万一请求把应用打崩，草稿也不会丢
  if (dirty.value) await saveRequest();

  response.value = null;
  sending.value = true;

  try {
    const { taskId } = await hostApi.apiClient.httpSend(toSendRequest(eff));
    pendingTaskId.value = taskId;
  } catch (cause: unknown) {
    sending.value = false;
    ElMessage.error(
      t("pages.apiClient.errSendFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 取消。 */
async function cancel(): Promise<void> {
  if (!pendingTaskId.value) return;
  try {
    await hostApi.apiClient.httpCancel(pendingTaskId.value);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.apiClient.errCancelFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

// ---------------------------------------------------------------------------
// WebSocket
// ---------------------------------------------------------------------------
function appendWs(
  direction: WsMessage["direction"],
  text: string,
  binary = false,
): void {
  wsSeq += 1;
  wsMessages.value.push({
    id: wsSeq,
    direction,
    text,
    binary,
    at: nowLocalIso(),
  });
}

/**
 * 渲染宿主回推的 WebSocket 事件文案。
 *
 * 宿主只回 `messageKey + 参数`（文案归前端）；没有 key 时用本地兜底词条，
 * `text` 恒为数据（消息正文 / 异常原文），不翻译。
 */
function renderWsText(
  messageKey: string | null | undefined,
  params: Record<string, unknown> | null | undefined,
  fallback: string,
): string {
  if (messageKey && te(messageKey)) {
    return t(messageKey, params ?? {});
  }
  return fallback;
}

/** 切换 Web Socket。 */
async function toggleWebSocket(): Promise<void> {
  const request = selectedRequest.value;
  if (!request) return;

  if (wsSessionId.value) {
    try {
      await hostApi.apiClient.wsClose(wsSessionId.value);
    } catch (cause: unknown) {
      ElMessage.error(
        t("pages.apiClient.errWsDisconnectFailed", {
          msg: formatHostError(cause),
        }),
      );
    }
    return;
  }

  const values = mergedVariables.value;
  const url = interpolate(request.url, values).text;
  if (!/^wss?:\/\//i.test(url)) {
    ElMessage.warning(t("pages.apiClient.warnWsScheme"));
    return;
  }

  const headers = interpolateRows(
    request.headers.filter(isRowSendable),
    values,
  ).rows.map((row) => `${row.key}:${row.value}`);

  try {
    wsMessages.value = [];
    const state = await hostApi.apiClient.wsOpen(
      url,
      headers,
      request.options.ignoreSslErrors ?? false,
      request.options.proxyUrl ?? "",
    );
    wsSessionId.value = state.sessionId;
    wsConnected.value = state.connected;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.apiClient.errWsConnectFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

/** 发送工作区消息。 */
async function sendWsMessage(): Promise<void> {
  const text = wsInput.value;
  if (!text || !wsSessionId.value) return;

  try {
    await hostApi.apiClient.wsSend(wsSessionId.value, text, false);
    appendWs("out", text);
    wsInput.value = "";
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.apiClient.errWsSendFailed", {
        msg: formatHostError(cause),
      }),
    );
  }
}

// ---------------------------------------------------------------------------
// 历史
// ---------------------------------------------------------------------------
/**
 * 记录一条历史到**所属集合**。
 *
 * 只写 `historyJson` 一列（宿主 `Update` 是 PATCH 语义：只覆盖 JSON 里真出现的键），
 * 不整行重写 —— 否则要为历史落库把请求的全部列都组装一遍，既慢又容易误伤。
 */
async function recordHistory(result: ApiHttpResponse): Promise<void> {
  const request = selectedRequest.value;
  if (!request) return;

  const owner = collectionOf(tree.value, request.groupId);
  if (!owner) return;

  const entry: ApiHistoryEntry = {
    id: `h-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 7)}`,
    at: nowLocalIso(),
    method: methodName(request.method),
    // 优先记最终 URL（跟过跳的更有参考价值）
    url: result.finalUrl || request.url,
    protocol: protocolOfCode(request.protocol),
    statusCode: result.statusCode,
    ok: result.ok,
    totalMs: result.totalMs,
    sizeBytes: result.sizeBytes,
  };
  if (result.errorCode) entry.errorCode = result.errorCode;

  const next = [entry, ...owner.history].slice(0, HISTORY_LIMIT);
  owner.history = next;

  try {
    await hostApi.data.update<Partial<RequestGroupDto>>(APP_TABLES.apiNode, {
      id: owner.id,
      historyJson: JSON.stringify(next),
    });
  } catch (cause: unknown) {
    // 历史落库失败**不能**影响响应展示（用户要的是结果，不是历史），只提示一次
    ElMessage.warning(dataError(cause, "pages.apiClient.errSaveHistory"));
  }
}

/** 历史条目 → 载入面板（把方法 / URL / 协议还原到当前请求草稿上） */
function onOpenHistory(entry: ApiHistoryEntry): void {
  if (!selectedRequest.value) {
    ElMessage.info(t("pages.apiClient.warnHistoryNeedsRequest"));
    return;
  }

  selectedRequest.value.url = entry.url;
  selectedRequest.value.name = selectedRequest.value.name || entry.url;
  const method = METHOD_CODES[entry.method.toUpperCase()];
  if (method !== undefined) selectedRequest.value.method = method;

  dirty.value = true;
  drawerVisible.value = false;
  ElMessage.success(t("pages.apiClient.msgHistoryLoaded"));
}

/** 方法名 → 枚举序号（历史条目里存的是字符串） */
const METHOD_CODES: Record<string, number> = {
  GET: 0,
  POST: 1,
  PATCH: 2,
  DELETE: 3,
  PUT: 4,
  OPTIONS: 5,
  HEAD: 7,
};

/** 清空历史。 */
async function clearHistory(): Promise<void> {
  const owner = ownerNode.value;
  if (!owner) return;

  owner.history = [];
  try {
    await hostApi.data.update<Partial<RequestGroupDto>>(APP_TABLES.apiNode, {
      id: owner.id,
      historyJson: null,
    });
    ElMessage.success(t("pages.apiClient.msgHistoryCleared"));
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errClearHistory"));
  }
}

/** 移除历史。 */
async function removeHistory(id: string): Promise<void> {
  const owner = ownerNode.value;
  if (!owner) return;

  const next = owner.history.filter((entry) => entry.id !== id);
  owner.history = next;
  try {
    await hostApi.data.update<Partial<RequestGroupDto>>(APP_TABLES.apiNode, {
      id: owner.id,
      historyJson: next.length ? JSON.stringify(next) : null,
    });
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errDeleteHistory"));
  }
}

// ---------------------------------------------------------------------------
// 导入 cURL（清单 ⑧.64）
// ---------------------------------------------------------------------------
/** 导入对话框可见性 */
const curlVisible = ref(false);

/**
 * URL → 请求名（取路径末段，退化到主机名）。
 *
 * 从 cURL 粘进来的命令通常没有名字，用末段比「新请求」更好认；
 * 解析不了（未插值的 `{{baseUrl}}`）就退回词条默认名。
 */
function nameFromUrl(url: string): string {
  const fallback = t("pages.apiClientCurl.defaultRequestName");
  try {
    const parsed = new URL(url);
    const segments = parsed.pathname.split("/").filter(Boolean);
    return segments[segments.length - 1] || parsed.hostname || fallback;
  } catch {
    return fallback;
  }
}

/**
 * 把 cURL 解析结果写进请求草稿。
 *
 * 覆盖模式与新建模式共用：只动「cURL 能表达的那几项」，请求名 / 分组 / 文档 /
 * 请求级变量原样保留 —— 用户点「导入」是为了换请求内容，不是重置整条请求。
 *
 * 🔴 选项采用「只会打开、不会重置」的合并方式：cURL 没写 `--location` 不代表用户
 *    想关掉之前勾的「跟随重定向」，写 `false` 会把已有配置静默清掉。
 */
function applyParsedCurl(
  request: ApiRequestModel,
  result: CurlParseResult,
): void {
  request.url = result.url;

  const methodCode = METHOD_CODES[result.method.toUpperCase()];
  if (methodCode !== undefined) request.method = methodCode;

  request.headers = result.headers.map((item) => createRow(item.key, item.value));
  request.dataFormat = codeOfBodyKind(result.bodyKind);
  request.raw = result.raw;
  request.contentType = result.contentType;
  request.xFormData = result.urlencoded.map((row) =>
    createRow(row.key, row.value),
  );
  request.formData = result.formFields.map((row) =>
    // valueType 2 = File（与 C# ValueTypeEnum 一致）
    createRow(row.key, row.value, row.isFile ? 2 : 1),
  );
  request.binaryFile = result.binaryFile;

  if (result.basicAuth) {
    request.auth = {
      ...request.auth,
      kind: "basic",
      username: result.basicAuth.username,
      password: result.basicAuth.password,
    };
  }

  const options = result.options;
  request.options = {
    ...request.options,
    ...(options.followRedirects ? { followRedirects: true } : {}),
    ...(options.ignoreSslErrors ? { ignoreSslErrors: true } : {}),
    ...(options.proxyUrl ? { proxyUrl: options.proxyUrl } : {}),
    ...(options.timeoutMs > 0 ? { timeoutMs: options.timeoutMs } : {}),
    ...(options.maxRedirects > 0 ? { maxRedirects: options.maxRedirects } : {}),
  };
}

/** 导入对话框确认：按用户选的目标覆盖当前请求或新建 */
async function onCurlImport(payload: {
  overlay: boolean;
  result: CurlParseResult;
}): Promise<void> {
  if (payload.overlay && selectedRequest.value) {
    applyParsedCurl(selectedRequest.value, payload.result);
    dirty.value = true;
    ElMessage.success(t("pages.apiClientCurl.msgImported"));
    return;
  }

  const target = targetNodeForCreate();
  if (!target) {
    ElMessage.warning(t("pages.apiClientCurl.errNoTarget"));
    return;
  }

  try {
    const draft = createEmptyRequest(
      target.id,
      0,
      nameFromUrl(payload.result.url),
    );
    applyParsedCurl(draft, payload.result);
    await insertRequest(target, draft);
    ElMessage.success(
      t("pages.apiClientCurl.msgImportedNew", { name: draft.name }),
    );
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, "pages.apiClient.errAddRequest"));
  }
}

// ---------------------------------------------------------------------------
// 生命周期
// ---------------------------------------------------------------------------
onMounted(async () => {
  await load(false);

  unsubscribers.push(
    onHostEvent<ApiClientResponsePayload>(
      HostMessageNames.ApiClientResponse,
      (payload) => {
        // 按 taskId 配对：取消后宿主仍会回推一条，所以不能只靠「有没有在飞」判断
        if (!payload || payload.taskId !== pendingTaskId.value) return;

        sending.value = false;
        pendingTaskId.value = "";
        response.value = payload.response;

        if (payload.response.errorCode === "Canceled") {
          ElMessage.info(t("pages.apiClient.msgRequestCanceled"));
        }

        void recordHistory(payload.response);
      },
    ),
  );

  unsubscribers.push(
    onHostEvent<ApiClientWsPayload>(HostMessageNames.ApiClientWs, (payload) => {
      if (!payload || payload.sessionId !== wsSessionId.value) return;

      switch (payload.kind) {
        case "open":
          wsConnected.value = true;
          appendWs(
            "system",
            renderWsText(
              payload.messageKey,
              payload.messageParams,
              payload.text || t("pages.apiClient.msgWsConnected"),
            ),
          );
          break;
        case "message":
          appendWs("in", payload.text ?? "", payload.extra?.binary === true);
          break;
        case "close":
          wsConnected.value = false;
          wsSessionId.value = "";
          appendWs(
            "system",
            renderWsText(
              payload.messageKey,
              payload.messageParams,
              payload.text || t("pages.apiClient.msgWsClosed"),
            ),
          );
          break;
        case "error": {
          wsConnected.value = false;
          // 无 key 时 text 是宿主异常原文（数据），套进错误模板显示
          const detail = renderWsText(
            payload.messageKey,
            payload.messageParams,
            payload.text ?? "",
          );
          appendWs("system", t("pages.apiClient.msgWsError", { text: detail }));
          ElMessage.error(t("pages.apiClient.errWsFailed", { text: detail }));
          break;
        }
      }
    }),
  );
});

onBeforeUnmount(() => {
  for (const unsubscribe of unsubscribers) unsubscribe();
  unsubscribers.length = 0;

  // 分隔条若正在拖，先把挂在 document 上的监听摘掉（否则离开页面后仍会响应鼠标）
  endSplitDrag();

  // 侧栏改动还在防抖窗口里 → 先把最后一次落库，再让宿主收摊
  if (sideSaveTimer !== null) clearTimeout(sideSaveTimer);
  void flushSidePanelSave();

  // 🔴 页面卸载必须让宿主收摊：在飞请求的 CancellationToken 会一直挂着，
  // WebSocket 长连接更会一直占着句柄。`reset` 一次把两者都清掉。
  void hostApi.apiClient.reset();
});

/** 新建请求（请求面板的空白态入口） */
function createFirstRequest(): void {
  const target =
    ownerNode.value ??
    tree.value.roots[0] ??
    tree.value.all.find((node) => node.nodeType !== NodeTypeCode.Global);
  if (!target) {
    ElMessage.warning(t("pages.apiClient.warnNoWorkspace"));
    return;
  }
  void onAddRequest(target);
}

// ---------------------------------------------------------------------------
// 侧栏改动落库（防抖）
// ---------------------------------------------------------------------------
/**
 * 侧栏（变量 / 环境 / Cookie）每次输入都会报 `dirty`。
 *
 * 🔴 必须防抖：那几张表是**逐字符**触发 `@input` 的，直接落库会让「打十个字
 * 就发十次跨进程写 + 十次远程库 UPDATE」。600ms 是「停手即存」与「不打断输入」
 * 的折中；切走页面（`onBeforeUnmount`）时再补一次强制保存，不丢最后一次改动。
 */
let sideSaveTimer: ReturnType<typeof setTimeout> | null = null;
const sideDirty = ref(false);

/** 响应节点脏的事件。 */
function onNodeDirty(): void {
  sideDirty.value = true;
  if (sideSaveTimer !== null) clearTimeout(sideSaveTimer);
  sideSaveTimer = setTimeout(() => {
    sideSaveTimer = null;
    void flushSidePanelSave();
  }, 600);
}

/**
 * 把侧栏的改动落库。
 *
 * 🔴 这里**同时存两行**：侧栏既可能改到当前节点（节点变量 / 环境 / 集合 Cookie），
 * 也可能改到全局行（全局变量 / 全局 Cookie），而面板只报「有改动」不报"改了哪一行"
 * —— 让 30 多处内联输入各自判断归属既脆又啰嗦。代价是每次多一次 PATCH
 * （远程库约几十毫秒，且只在停手 600ms 后发生一次），换掉一个容易错的隐式约定。
 *
 * 两行都为空时不发请求；`id` 相同（选中的正好是全局行）时只存一次。
 */
async function flushSidePanelSave(): Promise<void> {
  if (!sideDirty.value) return;

  const node = ownerNode.value;
  const global = tree.value.globalNode;
  sideDirty.value = false;

  const targets = [node, global].filter(
    (item): item is ApiNodeModel => !!item && item.id > 0,
  );
  const unique = targets.filter(
    (item, index) => targets.indexOf(item) === index,
  );

  if (unique.length === 0) return;

  const results = await Promise.all(unique.map((item) => saveNode(item)));
  // 有任一失败就把标记放回去，避免「静默丢失」——用户再动一下就会重试
  if (results.some((ok) => !ok)) sideDirty.value = true;
}
</script>

<template>
  <div class="apiclient">
    <!-- ── 左：资源树（Bruno 的 Collections 侧栏）────────────────── -->
    <div class="apiclient__tree">
      <ApiTreePanel
        :tree="tree"
        :selected-request-id="selectedRequest?.id ?? null"
        :selected-node-id="selectedNodeId"
        :loading="loading"
        @select-node="onSelectNode"
        @select-request="onSelectRequest"
        @add-node="onAddNode"
        @add-request="(node) => onAddRequest(node)"
        @add-sample-request="(node) => onAddRequest(node, true)"
        @rename-node="onRenameNode"
        @delete-node="onDeleteNode"
        @delete-request="onDeleteRequest"
        @clone-request="onCloneRequest"
        @batch-delete="onBatchDelete"
        @move="onMove"
        @refresh="load()"
      />
    </div>

    <!-- ── 右：工作区 ─────────────────────────────────────────── -->
    <div class="apiclient__main">
      <el-alert
        v-if="!nativeBridgeAvailable"
        class="apiclient__warn"
        type="warning"
        :closable="false"
        show-icon
        :title="t('pages.apiClient.alertNoHost')"
      />

      <!-- 页签栏：已打开的请求（Bruno 的多页签）+ 右侧工具图标 -->
      <div class="apiclient__tabbar">
        <div class="apiclient__tabs">
          <div
            v-for="tab in openTabs"
            :key="tab.id"
            class="apiclient__tab"
            :class="{ 'is-active': tab.id === selectedRequest?.id }"
            :title="tab.name"
            @click="activateTab(tab.id)"
          >
            <span
              class="apiclient__tab-method"
              :style="{ color: methodColor(tab.method) }"
            >
              {{ methodName(tab.method) }}
            </span>
            <span class="apiclient__tab-name">{{
              tab.name || t("pages.apiClient.tabUnnamed")
            }}</span>
            <span
              v-if="tab.id === selectedRequest?.id && dirty"
              class="apiclient__tab-dirty"
              :title="t('pages.apiClient.tabDirtyTitle')"
            />
            <el-icon class="apiclient__tab-close" @click.stop="closeTab(tab.id)"
              ><Close
            /></el-icon>
          </div>
          <el-tooltip
            :content="t('pages.apiClient.tipAddInCollection')"
            placement="bottom"
          >
            <el-icon class="apiclient__tab-add" @click="addTabRequest"
              ><Plus
            /></el-icon>
          </el-tooltip>
          <span v-if="openTabs.length === 0" class="apiclient__tabs-empty">{{
            t("pages.apiClient.emptySelectRequest")
          }}</span>
        </div>

        <span class="apiclient__spacer" />

        <div class="apiclient__tabtools">
          <el-tooltip
            :content="t('pages.apiClient.tipImportCurl')"
            placement="bottom"
          >
            <el-icon class="apiclient__tool" @click="curlVisible = true">
              <Download />
            </el-icon>
          </el-tooltip>
          <el-tooltip
            :content="t('pages.apiClient.tipSave')"
            placement="bottom"
          >
            <el-icon
              class="apiclient__tool"
              :class="{ 'is-disabled': !dirty }"
              @click="saveRequest"
            >
              <Finished />
            </el-icon>
          </el-tooltip>
          <el-tooltip
            :content="t('pages.apiClient.drawerTitleVars')"
            placement="bottom"
          >
            <el-icon class="apiclient__tool" @click="openDrawer('vars')"
              ><Coin
            /></el-icon>
          </el-tooltip>
          <el-tooltip
            :content="t('pages.apiClient.drawerTitleCode')"
            placement="bottom"
          >
            <el-icon class="apiclient__tool" @click="openDrawer('code')"
              ><Promotion
            /></el-icon>
          </el-tooltip>
          <el-tooltip
            :content="t('pages.apiClient.drawerTitleHistory')"
            placement="bottom"
          >
            <el-icon class="apiclient__tool" @click="openDrawer('history')"
              ><Clock
            /></el-icon>
          </el-tooltip>
        </div>
      </div>

      <div class="apiclient__request" :style="{ flexBasis: `${splitPct}%` }">
        <ApiRequestPanel
          v-if="selectedRequest"
          :request="selectedRequest"
          :sending="sending"
          :ws-connected="wsConnected"
          :variables="variables"
          :missing-variables="missingVariables"
          @dirty="dirty = true"
          @send="send"
          @cancel="cancel"
          @ws-toggle="toggleWebSocket"
        />
        <el-empty
          v-else
          :description="t('pages.apiClient.emptySelectOrCreate')"
        >
          <el-button type="primary" :icon="MagicStick" @click="createFirstRequest">{{
            t("pages.apiClient.btnCreateRequest")
          }}</el-button>
        </el-empty>
      </div>

      <!-- 可拖分隔条（Bruno 拖它调请求/响应的高度比） -->
      <div
        class="apiclient__splitter"
        :title="t('pages.apiClient.titleSplitter')"
        @mousedown="startSplitDrag"
      />

      <!-- 响应区：WebSocket 会话换成消息流控制台 -->
      <div class="apiclient__response">
        <template
          v-if="
            selectedRequest &&
            protocolOfCode(selectedRequest.protocol) === 'websocket'
          "
        >
          <div class="wsconsole">
            <div class="wsconsole__bar">
              <span class="wsconsole__dot" :class="{ 'is-on': wsConnected }" />
              <span>{{
                wsConnected
                  ? t("pages.apiClient.msgWsConnected")
                  : t("pages.apiClient.wsDisconnected")
              }}</span>
              <span class="wsconsole__meta">
                {{ t("pages.apiClient.wsSent") }}
                {{ wsMessages.filter((m) => m.direction === "out").length }} ·
                {{ t("pages.apiClient.wsReceived") }}
                {{ wsMessages.filter((m) => m.direction === "in").length }}
              </span>
              <span class="apiclient__spacer" />
              <el-button link size="small" :icon="Delete" @click="wsMessages = []">{{
                t("pages.apiClient.wsClear")
              }}</el-button>
            </div>

            <div class="wsconsole__log">
              <div
                v-for="message in wsMessages"
                :key="message.id"
                class="wsconsole__row"
                :class="`is-${message.direction}`"
              >
                <span class="wsconsole__dir">
                  {{
                    message.direction === "out"
                      ? t("pages.apiClient.wsDirOut")
                      : message.direction === "in"
                        ? t("pages.apiClient.wsDirIn")
                        : t("pages.apiClient.wsDirSystem")
                  }}
                </span>
                <span class="wsconsole__text mono">{{ message.text }}</span>
                <span v-if="message.binary" class="wsconsole__tag">Base64</span>
                <span class="wsconsole__time">{{ message.at.slice(11) }}</span>
              </div>
              <el-empty
                v-if="!wsMessages.length"
                :image-size="50"
                :description="t('pages.apiClient.wsEmpty')"
              />
            </div>

            <div class="wsconsole__input">
              <el-input
                v-model="wsInput"
                :placeholder="t('pages.apiClient.wsPlaceholder')"
                :disabled="!wsConnected"
                @keyup.enter="sendWsMessage"
              />
              <el-button
                type="primary"
                :disabled="!wsConnected || !wsInput"
                :icon="Promotion"
                @click="sendWsMessage"
              >
                {{ t("pages.apiClient.wsSend") }}
              </el-button>
            </div>
          </div>
        </template>
        <ApiResponsePanel v-else :response="response" :sending="sending" />
      </div>

      <!-- 底部状态栏（Bruno 的底部信息条） -->
      <div class="apiclient__statusbar">
        <template v-if="selectedRequest">
          <span
            class="apiclient__status-method"
            :style="{ color: methodColor(selectedRequest.method) }"
          >
            {{ methodName(selectedRequest.method) }}
          </span>
          <span class="apiclient__status-url mono">{{
            selectedRequest.url || t("pages.apiClient.statusNoUrl")
          }}</span>
          <span v-if="dirty" class="apiclient__status-dirty">{{
            t("pages.apiClient.statusUnsaved")
          }}</span>
        </template>
        <span v-else class="apiclient__status-url">{{
          t("pages.apiClient.statusTitle")
        }}</span>

        <span class="apiclient__spacer" />

        <span class="apiclient__status-meta">{{
          t("pages.apiClient.statusVariables", {
            count: mergedVariables.length,
          })
        }}</span>
        <span class="apiclient__status-meta">{{
          t("pages.apiClient.statusHistory", {
            count: ownerNode?.history.length ?? 0,
          })
        }}</span>
        <span class="apiclient__status-meta">{{
          t("pages.apiClient.statusTabs", { count: openTabs.length })
        }}</span>
      </div>
    </div>

    <!-- ── 抽屉：变量 / 代码 / 历史（Bruno 把这类工具放侧栏/弹层，不常驻占宽）── -->
    <el-drawer
      v-model="drawerVisible"
      :title="drawerTitle"
      direction="rtl"
      :size="drawerKind === 'code' ? 560 : 480"
      :append-to-body="true"
      :destroy-on-close="false"
    >
      <div class="apiclient__drawer-body">
        <ApiVariablePanel
          v-show="drawerKind === 'vars'"
          :global-node="tree.globalNode"
          :owner-node="ownerNode"
          :scopes="scopes"
          @dirty="onNodeDirty"
        />
        <ApiCodegenPanel
          v-show="drawerKind === 'code'"
          :request="effectiveRequest"
          :hint="codegenHint"
        />
        <ApiHistoryPanel
          v-show="drawerKind === 'history'"
          :history="ownerNode?.history ?? []"
          :limit="HISTORY_LIMIT"
          @open="onOpenHistory"
          @remove="removeHistory"
          @clear="clearHistory"
        />
      </div>
    </el-drawer>

    <!-- ── 导入 cURL：粘贴 → 解析 → 覆盖当前请求或新建（清单 ⑧.64）── -->
    <ApiCurlImportDialog
      v-model="curlVisible"
      :has-request="selectedRequest !== null"
      @apply="onCurlImport"
    />
  </div>
</template>

<style scoped lang="scss">
.apiclient {
  display: flex;
  gap: 10px;
  height: 100%;
  min-height: 0;

  &__tree {
    width: 290px;
    flex: none;
    min-height: 0;
    // 区域区分：浅底 + 轻边框 + 小圆角，不刻意（无阴影）
    background: var(--el-bg-color-overlay);
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    padding: 8px;
    display: flex;
    flex-direction: column;
    overflow: hidden;
  }

  &__main {
    flex: 1;
    min-width: 0;
    min-height: 0;
    display: flex;
    flex-direction: column;
    background: var(--el-bg-color-overlay);
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
    padding: 0 10px 6px;
    overflow: hidden;
  }

  // ── 页签栏 ────────────────────────────────────────────────
  &__tabbar {
    display: flex;
    align-items: center;
    gap: 8px;
    flex: none;
    min-height: 40px;
    border-bottom: 1px solid var(--el-border-color-lighter);
    margin: 0 -10px 8px;
    padding: 0 10px;
  }

  &__tabs {
    display: flex;
    align-items: center;
    gap: 2px;
    min-width: 0;
    overflow-x: auto;
    scrollbar-width: none;

    &::-webkit-scrollbar {
      display: none;
    }
  }

  &__tabs-empty {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
  }

  &__tab {
    display: flex;
    align-items: center;
    gap: 6px;
    flex: none;
    max-width: 200px;
    padding: 6px 8px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-regular);
    cursor: pointer;
    border-radius: 6px 6px 0 0;
    border-bottom: 2px solid transparent;

    &:hover {
      background: var(--el-fill-color-light);
    }

    &.is-active {
      border-bottom-color: var(--el-color-primary);
      color: var(--el-text-color-primary);
      background: var(--el-fill-color-light);
    }
  }

  &__tab-method {
    font-size: var(--yd-font-xs);
    font-weight: 700;
    letter-spacing: 0.3px;
  }

  &__tab-name {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__tab-dirty {
    flex: none;
    width: 6px;
    height: 6px;
    border-radius: 50%;
    background: var(--el-color-warning);
  }

  &__tab-close {
    flex: none;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
    border-radius: 3px;

    &:hover {
      color: var(--el-text-color-primary);
      background: var(--el-fill-color);
    }
  }

  &__tab-add {
    flex: none;
    margin-left: 4px;
    font-size: var(--yd-font-base);
    color: var(--el-text-color-secondary);
    cursor: pointer;
    border-radius: 4px;

    &:hover {
      color: var(--el-color-primary);
      background: var(--el-fill-color);
    }
  }

  &__tabtools {
    display: flex;
    align-items: center;
    gap: 4px;
    flex: none;
  }

  &__tool {
    padding: 5px;
    font-size: var(--yd-font-base);
    color: var(--el-text-color-secondary);
    cursor: pointer;
    border-radius: 4px;

    &:hover {
      color: var(--el-color-primary);
      background: var(--el-fill-color);
    }

    // 「保存」没东西可存时给灰态，但保留 hover 提示（比 disabled 的按钮更省地方）
    &.is-disabled {
      color: var(--el-text-color-placeholder);
      cursor: not-allowed;

      &:hover {
        color: var(--el-text-color-placeholder);
        background: transparent;
      }
    }
  }

  // ── 分隔条 ────────────────────────────────────────────────
  &__splitter {
    flex: none;
    height: 6px;
    margin: 2px 0;
    cursor: row-resize;
    border-radius: 3px;

    &:hover {
      background: var(--el-fill-color);
    }
  }

  &__spacer {
    flex: 1;
  }

  &__warn {
    margin: 8px 0;
    flex: none;
  }

  &__request {
    flex: 0 0 auto;
    min-height: 0;
    overflow: auto;
    display: flex;
    flex-direction: column;
  }

  &__response {
    flex: 1;
    min-height: 120px;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    // 响应区与请求区做极浅底色差异（编辑区白底 / 响应区浅灰底），分割自然
    margin-top: 8px;
    padding: 8px;
    background: var(--el-fill-color-lighter);
    border: 1px solid var(--el-border-color-lighter);
    border-radius: 6px;
  }

  // ── 底部状态栏 ────────────────────────────────────────────
  &__statusbar {
    display: flex;
    align-items: center;
    gap: 10px;
    flex: none;
    min-height: 28px;
    margin-top: 4px;
    padding: 4px 8px;
    font-size: var(--yd-font-xs);
    border-top: 1px solid var(--el-border-color-lighter);
    color: var(--el-text-color-secondary);
    background: var(--el-fill-color-light);
    border-radius: 6px;
  }

  &__status-method {
    font-weight: 700;
    letter-spacing: 0.3px;
  }

  &__status-url {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    max-width: 55%;
  }

  &__status-dirty {
    color: var(--el-color-warning);
  }

  &__status-meta {
    flex: none;
  }

  // 抽屉里的面板需要撑满抽屉高度（变量面板有三段滚动区）
  &__drawer-body {
    height: 100%;
    overflow: hidden;

    > * {
      height: 100%;
    }
  }
}

.wsconsole {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;

  &__bar {
    display: flex;
    align-items: center;
    gap: 8px;
    font-size: var(--yd-font-xs);
    padding-bottom: 6px;
    flex: none;
  }

  &__dot {
    width: 8px;
    height: 8px;
    border-radius: 50%;
    background: var(--el-text-color-placeholder);

    &.is-on {
      background: var(--yd-status-ok);
      box-shadow: 0 0 0 3px var(--yd-status-ok-bg);
    }
  }

  &__meta {
    color: var(--el-text-color-secondary);
  }

  &__log {
    flex: 1;
    min-height: 0;
    overflow: auto;
    background: var(--el-fill-color-light);
    border-radius: 6px;
    padding: 6px 8px;
  }

  &__row {
    display: flex;
    align-items: baseline;
    gap: 8px;
    padding: 2px 0;
    font-size: var(--yd-font-xs);

    &.is-out .wsconsole__dir {
      color: var(--el-color-primary);
    }

    &.is-in .wsconsole__dir {
      color: var(--yd-status-ok);
    }

    &.is-system .wsconsole__text {
      color: var(--el-text-color-secondary);
      font-style: italic;
    }
  }

  &__dir {
    flex: none;
    width: 52px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__text {
    flex: 1;
    min-width: 0;
    word-break: break-all;
    white-space: pre-wrap;
  }

  &__tag {
    flex: none;
    font-size: var(--yd-font-xs);
    padding: 0 4px;
    border-radius: 3px;
    background: var(--el-fill-color);
    color: var(--el-text-color-secondary);
  }

  &__time {
    flex: none;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
  }

  &__input {
    display: flex;
    gap: 8px;
    margin-top: 8px;
    flex: none;
  }
}
</style>
