<script setup lang="ts">
import { computed, nextTick, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import {
  NodeTypeCode,
  methodColor,
  methodName,
  nodeTypeLabel,
  protocolOfCode,
  type ApiNodeModel,
  type ApiRequestModel,
} from '@/utils/apiClient/model'
import type { TreeModel } from '@/utils/apiClient/mapper'

/**
 * 资源树面板（清单 ②）
 * ----------------------------------------------------------------------------
 * 四层：工作区 → 集合 → 文件夹 → 请求。**请求是叶子节点**，与三层目录同树渲染，
 * 这样拖拽排序与"同级移动"只需要一套逻辑（旧版是两层 TreeView，请求挂在分组模板里，
 * 没有排序概念）。
 *
 * 数据来源：`RequestGroup_info`（节点，自引用树）+ `Request_info`（请求），
 * 两者在 `mapper.buildTree` 里装配 —— 本组件只负责渲染与交互，不碰持久化。
 */

const props = defineProps<{
  tree: TreeModel
  /** 当前选中的请求 Id（0 表示新建未保存的草稿） */
  selectedRequestId: number | null
  /** 当前选中的节点 Id */
  selectedNodeId: number | null
  loading: boolean
}>()

const emit = defineEmits<{
  (e: 'select-node', node: ApiNodeModel): void
  (e: 'select-request', request: ApiRequestModel): void
  (e: 'add-node', payload: { nodeType: number; parentId: number; name: string }): void
  (e: 'add-request', node: ApiNodeModel): void
  (e: 'add-sample-request', node: ApiNodeModel): void
  (e: 'rename-node', payload: { node: ApiNodeModel; name: string }): void
  (e: 'delete-node', node: ApiNodeModel): void
  (e: 'delete-request', request: ApiRequestModel): void
  (e: 'clone-request', request: ApiRequestModel): void
  (e: 'batch-delete', payload: { nodes: ApiNodeModel[]; requests: ApiRequestModel[] }): void
  (e: 'move', payload: {
    kind: 'node' | 'request'
    id: number
    parentId: number
    targetKind: 'node' | 'request'
    targetId: number
    dropType: 'before' | 'after' | 'inner'
  }): void
  (e: 'refresh'): void
}>()

/** el-tree 的行模型（目录节点与请求共用一套，见文件头注释） */
interface TreeRow {
  key: string
  kind: 'node' | 'request'
  label: string
  nodeType: number
  method: number
  protocol: number
  children?: TreeRow[]
  node?: ApiNodeModel
  request?: ApiRequestModel
}

const treeRef = ref()
const filterText = ref('')
const multiSelect = ref(false)
const checkedKeys = ref<string[]>([])

/** 右键/省略号菜单状态 */
const menuVisible = ref(false)
const menuX = ref(0)
const menuY = ref(0)
const menuTarget = ref<TreeRow | null>(null)
const renameValue = ref('')
const renameVisible = ref(false)
const renameTarget = ref<ApiNodeModel | null>(null)

function toRows(nodes: ApiNodeModel[]): TreeRow[] {
  return nodes.map((node) => ({
    key: `n:${node.id}`,
    kind: 'node' as const,
    label: node.name || '(未命名)',
    nodeType: node.nodeType,
    method: -1,
    protocol: -1,
    node,
    children: [
      ...toRows(node.children),
      ...node.requests.map<TreeRow>((request) => ({
        key: `r:${request.id}:${request.name}`,
        kind: 'request' as const,
        label: request.name || '(未命名请求)',
        nodeType: -1,
        method: request.method,
        protocol: request.protocol,
        request,
      })),
    ],
  }))
}

const rows = computed(() => toRows(props.tree.roots))

/** 全局配置行单独展示（不参与树）；只数启用的变量（未启用的不参与插值，数进去会误导） */
const globalVarCount = computed(
  () => (props.tree.globalNode?.vars ?? []).filter((item) => item.enabled && item.name).length,
)

const treeProps = {
  label: 'label',
  children: 'children',
}

function filterNode(value: string, data: TreeRow): boolean {
  if (!value) return true
  return data.label.toLowerCase().includes(value.toLowerCase())
}

/** 请求节点的类型色点（协议） */
function requestKindLabel(row: TreeRow): string {
  const protocol = protocolOfCode(row.protocol)
  if (protocol === 'websocket') return 'WS'
  if (protocol === 'graphql') return 'GQL'
  if (protocol === 'soap') return 'SOAP'
  if (protocol === 'grpc') return 'gRPC'
  return methodName(row.method)
}

function requestKindColor(row: TreeRow): string {
  const protocol = protocolOfCode(row.protocol)
  if (protocol === 'websocket') return 'var(--yd-proto-websocket)'
  if (protocol === 'graphql') return 'var(--yd-proto-graphql)'
  if (protocol === 'soap') return 'var(--yd-proto-soap)'
  if (protocol === 'grpc') return 'var(--yd-proto-grpc)'
  return methodColor(row.method)
}

function isRequestSelected(row: TreeRow): boolean {
  return row.kind === 'request' && row.request?.id === props.selectedRequestId
}

function isNodeSelected(row: TreeRow): boolean {
  return row.kind === 'node' && row.node?.id === props.selectedNodeId
}

function handleRowClick(row: TreeRow): void {
  if (row.kind === 'request' && row.request) {
    emit('select-request', row.request)
  } else if (row.node) {
    emit('select-node', row.node)
  }
}

/** 打开操作菜单（省略号按钮与右键共用） */
function openMenu(event: MouseEvent, row: TreeRow): void {
  event.stopPropagation()
  menuTarget.value = row
  menuX.value = Math.min(event.clientX, window.innerWidth - 200)
  menuY.value = Math.min(event.clientY, window.innerHeight - 260)
  menuVisible.value = true
}

function closeMenu(): void {
  menuVisible.value = false
  menuTarget.value = null
}

// ---- 菜单动作 -------------------------------------------------------------

function menuAddRequest(): void {
  const target = menuTarget.value
  closeMenu()
  if (!target) return
  // 请求只能挂在目录节点下；挂到请求上时向上找它所属的节点
  const owner = target.kind === 'node' ? target.node : ownerNodeOfRequest(target.request!)
  if (owner) emit('add-request', owner)
}

function menuAddSampleRequest(): void {
  const target = menuTarget.value
  closeMenu()
  if (!target) return
  const owner = target.kind === 'node' ? target.node : ownerNodeOfRequest(target.request!)
  if (owner) emit('add-sample-request', owner)
}

function ownerNodeOfRequest(request: ApiRequestModel): ApiNodeModel | null {
  return props.tree.all.find((node) => node.id === request.groupId) ?? null
}

function menuAddChild(nodeType: number): void {
  const target = menuTarget.value
  closeMenu()
  const owner = target?.kind === 'node' ? target.node : null
  const parentId = owner ? owner.id : 0
  const label = nodeTypeLabel(nodeType)
  emit('add-node', { nodeType, parentId, name: `新建${label}` })
}

/**
 * 工具栏「新建」——总是建顶层工作区。
 *
 * 不复用 `menuAddChild`：它读 `menuTarget`（右键菜单的落点），而工具栏点击时
 * `menuTarget` 是上一轮的残留值，会莫名其妙地建到某个旧节点下面。
 */
function toolbarAddWorkspace(): void {
  emit('add-node', {
    nodeType: NodeTypeCode.Workspace,
    parentId: 0,
    name: `新建${nodeTypeLabel(NodeTypeCode.Workspace)}`,
  })
}

function menuRename(): void {
  const target = menuTarget.value
  closeMenu()
  if (!target || target.kind !== 'node' || !target.node) return
  renameTarget.value = target.node
  renameValue.value = target.node.name
  renameVisible.value = true
}

async function confirmRename(): Promise<void> {
  const node = renameTarget.value
  const name = renameValue.value.trim()
  renameVisible.value = false
  if (!node || !name || name === node.name) return
  emit('rename-node', { node, name })
}

function menuDuplicate(): void {
  const target = menuTarget.value
  closeMenu()
  if (target?.kind === 'request' && target.request) {
    emit('clone-request', target.request)
  }
}

async function menuDelete(): Promise<void> {
  const target = menuTarget.value
  closeMenu()
  if (!target) return

  if (target.kind === 'request' && target.request) {
    // 文案逐字复刻旧版（`ApiClientPageViewModel.cs:663-671`）
    try {
      await ElMessageBox.confirm('您确定删除吗？', '友情提示', {
        confirmButtonText: '确定删除',
        cancelButtonText: '取消删除',
        type: 'warning',
      })
    } catch {
      return
    }

    emit('delete-request', target.request)
    return
  }

  if (target.node) {
    const hasChildren = target.node.children.length > 0 || target.node.requests.length > 0
    try {
      await ElMessageBox.confirm(
        // 旧版文案：'您确定删除吗？包括所有请求'（`ApiClientPageViewModel.cs:633`）
        hasChildren ? '您确定删除吗？包括所有请求' : '您确定删除吗？',
        '友情提示',
        { confirmButtonText: '确定删除', cancelButtonText: '取消删除', type: 'warning' },
      )
    } catch {
      return
    }

    emit('delete-node', target.node)
  }
}

// ---- 多选批量 -------------------------------------------------------------

function toggleMultiSelect(): void {
  multiSelect.value = !multiSelect.value
  checkedKeys.value = []
  nextTick(() => {
    if (!multiSelect.value) {
      treeRef.value?.setCheckedKeys([])
    }
  })
}

function onCheck(): void {
  const checked: TreeRow[] = treeRef.value?.getCheckedNodes(false) ?? []
  checkedKeys.value = checked.map((row) => row.key)
}

const checkedSummary = computed(() => {
  const rows = collectChecked()
  const nodes = rows.filter((row) => row.kind === 'node').length
  const requests = rows.filter((row) => row.kind === 'request').length
  return { nodes, requests, total: nodes + requests }
})

function collectChecked(): TreeRow[] {
  const checked: TreeRow[] = treeRef.value?.getCheckedNodes(false) ?? []
  return checked
}

/**
 * 批量删除。
 *
 * 🔴 这里**不弹确认框**：真正的删除量要算上每个节点下的子孙节点与请求（可能远多于
 * 勾选数），只有持有树模型的页面算得出来。确认放在 `ApiClientView.onBatchDelete` 里，
 * 文案才能给出准确的总数 —— 两处都弹会变成连续两个对话框。
 */
function batchDelete(): void {
  const rows = collectChecked()
  if (rows.length === 0) {
    ElMessage.warning('请先勾选要删除的节点或请求')
    return
  }

  const nodes = rows.filter((row) => row.kind === 'node' && row.node).map((row) => row.node!)
  const requests = rows.filter((row) => row.kind === 'request' && row.request).map((row) => row.request!)

  emit('batch-delete', { nodes, requests })
  treeRef.value?.setCheckedKeys([])
}

// ---- 拖拽排序 -------------------------------------------------------------

/**
 * 判断一次投放是否允许。
 *
 * 规则刻意保持**少而可预测**（层级是否合法交给页面侧的防环检查兜底）：
 * 1. 请求只能：投到另一个请求的前/后，或投进某个目录节点内部；
 * 2. 目录节点只能：投到另一个目录节点的前/后，或投进某个目录节点内部；
 * 3. 谁都不能投进「全局配置行」（它是单例，没有"子项"的概念）。
 *
 * 为什么不在这里做严格的「工作区 → 集合 → 文件夹」层级校验：用户经常需要先随手
 * 拖一下再整理，硬拦会让整棵树看起来"拖不动"；真正的危险只有一种 —— 把节点拖进
 * 自己的子孙里（子树会从树上脱落），那一处由页面的 `isDescendant` 拦住并给出提示。
 */
function allowDrop(
  draggingNode: { data: TreeRow },
  dropNode: { data: TreeRow },
  type: 'prev' | 'inner' | 'next',
): boolean {
  const dragged = draggingNode.data
  const target = dropNode.data

  // 全局配置行是单例，不接受投放
  if (target.kind === 'node' && target.node?.nodeType === NodeTypeCode.Global) return false

  if (type === 'inner') return target.kind === 'node'

  // 前后排序：请求只与请求排，节点只与节点排（跨类型排序会让同级列表语义混乱）
  return dragged.kind === target.kind
}

function allowDrag(draggingNode: { data: TreeRow }): boolean {
  // 多选模式下禁用拖拽，避免"勾选 + 拖动"两套语义冲突
  if (multiSelect.value) return false
  return draggingNode.data.kind === 'request' || !!draggingNode.data.node
}

function onDrop(
  draggingNode: { data: TreeRow },
  dropNode: { data: TreeRow },
  dropType: 'before' | 'after' | 'inner',
): void {
  const dragged = draggingNode.data
  const target = dropNode.data

  if (dragged.kind === 'node' && !dragged.node) return
  if (dragged.kind === 'request' && !dragged.request) return

  const id = dragged.kind === 'node' ? dragged.node!.id : dragged.request!.id
  const targetId = target.kind === 'node' ? (target.node?.id ?? 0) : (target.request?.id ?? 0)
  if (id <= 0 || targetId <= 0) return

  // 🔴 这里**不算序号**：算出最终顺序需要知道移动后完整的同级列表，
  // 而 `rows` 是从 props 派生的 computed，el-tree 的内部移动不会反映到它上面
  // （想靠它算必然算错）。所以只上报「拖了谁、放到谁的哪一侧」，由持有树的页面算顺序。
  emit('move', {
    kind: dragged.kind,
    id,
    parentId: dropType === 'inner' ? targetId : (target.kind === 'node' ? target.node?.parentId ?? 0 : 0),
    targetKind: target.kind,
    targetId,
    dropType,
  })
}
</script>

<template>
  <div class="tree-panel">
    <div class="tree-toolbar">
      <el-input v-model="filterText" placeholder="筛选名称" clearable size="small" />
      <div class="tree-actions">
        <!-- 空库时右键菜单无对象可点，必须有一个显式入口，否则新建不出第一个工作区 -->
        <el-button size="small" type="primary" plain @click="toolbarAddWorkspace">新建</el-button>
        <el-button size="small" @click="emit('refresh')">刷新</el-button>
        <el-button size="small" :type="multiSelect ? 'primary' : 'default'" @click="toggleMultiSelect">
          多选
        </el-button>
      </div>
    </div>

    <div v-if="multiSelect" class="batch-bar">
      <span>已选 {{ checkedSummary.nodes }} 节点 / {{ checkedSummary.requests }} 请求</span>
      <el-button size="small" type="danger" plain @click="batchDelete">删除所选</el-button>
    </div>

    <el-alert
      v-if="globalVarCount > 0 || tree.globalNode"
      class="global-hint"
      type="info"
      :closable="false"
      show-icon
      :title="`全局变量 ${globalVarCount} 项 · 全局环境 ${tree.globalNode?.environments.length ?? 0} 套`"
    />

    <div class="tree-body" v-loading="loading" @click="closeMenu">
      <el-tree
        ref="treeRef"
        :data="rows"
        :props="treeProps"
        node-key="key"
        :filter-node-method="filterNode"
        :show-checkbox="multiSelect"
        :default-expand-all="true"
        :expand-on-click-node="false"
        :draggable="!multiSelect"
        :allow-drop="allowDrop"
        :allow-drag="allowDrag"
        highlight-current
        @node-click="handleRowClick"
        @node-drop="onDrop"
        @check="onCheck"
        @node-contextmenu="(event: MouseEvent, data: TreeRow) => openMenu(event, data)"
      >
        <template #default="{ data }">
          <div
            class="tree-row"
            :class="{
              'is-node': data.kind === 'node',
              'is-selected': isRequestSelected(data) || isNodeSelected(data),
            }"
          >
            <span v-if="data.kind === 'request'" class="method-chip" :style="{ background: requestKindColor(data) }">
              {{ requestKindLabel(data) }}
            </span>
            <span v-else class="node-kind">{{ nodeTypeLabel(data.nodeType) }}</span>

            <span class="row-label" :title="data.label">{{ data.label }}</span>

            <el-button
              v-if="data.kind === 'node'"
              class="row-action"
              link
              size="small"
              @click.stop="(event: MouseEvent) => openMenu(event, data)"
            >
              ⋯
            </el-button>
            <el-button
              v-else
              class="row-action"
              link
              size="small"
              title="复制为新请求"
              @click.stop="data.request && emit('clone-request', data.request)"
            >
              ⧉
            </el-button>
          </div>
        </template>
      </el-tree>

      <el-empty v-if="rows.length === 0 && !loading" description="还没有任何工作区/集合" :image-size="70">
        <el-button type="primary" size="small" @click="emit('add-node', { nodeType: NodeTypeCode.Workspace, parentId: 0, name: '新建工作区' })">
          新建工作区
        </el-button>
      </el-empty>
    </div>

    <!-- 操作菜单：省略号按钮与右键共用一份 -->
    <div
      v-if="menuVisible && menuTarget"
      class="row-menu"
      :style="{ left: `${menuX}px`, top: `${menuY}px` }"
      @click.stop
    >
      <template v-if="menuTarget.kind === 'node'">
        <button type="button" class="row-menu__item" @click="menuAddRequest">新建请求</button>
        <button type="button" class="row-menu__item" @click="menuAddSampleRequest">新建示例请求（旧版默认头）</button>
        <div class="row-menu__sep" />
        <button type="button" class="row-menu__item" @click="menuAddChild(NodeTypeCode.Workspace)">新建工作区</button>
        <button type="button" class="row-menu__item" @click="menuAddChild(NodeTypeCode.Collection)">新建集合</button>
        <button type="button" class="row-menu__item" @click="menuAddChild(NodeTypeCode.Folder)">新建文件夹</button>
        <div class="row-menu__sep" />
        <button type="button" class="row-menu__item" @click="menuRename">重命名</button>
        <button type="button" class="row-menu__item is-danger" @click="menuDelete">删除</button>
      </template>
      <template v-else>
        <button type="button" class="row-menu__item" @click="menuAddRequest">在同节点新建请求</button>
        <button type="button" class="row-menu__item" @click="menuDuplicate">复制为新请求</button>
        <div class="row-menu__sep" />
        <button type="button" class="row-menu__item is-danger" @click="menuDelete">删除</button>
      </template>
    </div>

    <el-dialog v-model="renameVisible" title="重命名" width="360px" append-to-body>
      <el-input v-model="renameValue" maxlength="120" show-word-limit @keyup.enter="confirmRename" />
      <template #footer>
        <el-button @click="renameVisible = false">取消</el-button>
        <el-button type="primary" @click="confirmRename">确定</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.tree-panel {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-width: 0;
}

.tree-toolbar {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 10px 6px;
}

.tree-actions {
  display: flex;
  gap: 8px;

  .el-button {
    flex: 1;
    margin-left: 0;
  }
}

.batch-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin: 0 10px 6px;
  padding: 6px 10px;
  font-size: 12px;
  background: var(--el-fill-color-light);
  border-radius: var(--yd-radius);
}

.global-hint {
  margin: 0 10px 6px;
  width: auto;
}

.tree-body {
  position: relative;
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding-bottom: 16px;
}

.tree-row {
  display: flex;
  align-items: center;
  gap: 6px;
  width: 100%;
  min-width: 0;
  padding-right: 6px;
}

.method-chip {
  flex: none;
  min-width: 38px;
  padding: 0 5px;
  font-size: 10px;
  font-weight: 700;
  line-height: 16px;
  color: var(--yd-method-label);
  text-align: center;
  border-radius: 3px;
}

.node-kind {
  flex: none;
  padding: 0 5px;
  font-size: 10px;
  line-height: 16px;
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color);
  border-radius: 3px;
}

.row-label {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}

.row-action {
  flex: none;
  opacity: 0;
  transition: opacity 0.15s ease;
}

.tree-row:hover .row-action {
  opacity: 1;
}

.row-menu {
  position: fixed;
  z-index: 3000;
  min-width: 180px;
  padding: 4px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: var(--yd-radius);
  box-shadow: var(--el-box-shadow-light);
}

.row-menu__item {
  display: block;
  width: 100%;
  padding: 6px 10px;
  font: inherit;
  font-size: 13px;
  color: var(--el-text-color-primary);
  text-align: left;
  cursor: pointer;
  background: transparent;
  border: 0;
  border-radius: 4px;

  &:hover {
    background: var(--el-fill-color-light);
  }

  &.is-danger {
    color: var(--el-color-danger);
  }
}

.row-menu__sep {
  height: 1px;
  margin: 4px 6px;
  background: var(--el-border-color-lighter);
}
</style>
