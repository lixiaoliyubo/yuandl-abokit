<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { WarningFilled } from '@element-plus/icons-vue'
import { hostApi } from '@/api/host'
import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import { mimeForExtension } from '@/utils/mimeType'
import type { HeaderParamsDto } from '@/types/host'
import {
  BodyKindCode,
  HTTP_METHODS,
  PROTOCOLS,
  bodyKindOfCode,
  codeOfBodyKind,
  createRow,
  methodName,
  protocolOfCode,
  type ApiRequestModel,
  type AuthKind,
  type BodyKind,
} from '@/utils/apiClient/model'

/**
 * 请求编辑面板（清单 ①.2～①.8）
 * ----------------------------------------------------------------------------
 * 🔴 **本组件直接改写传入的 `request` 对象**（而非逐字段 emit）。
 * 理由：这里有 4 张可增删行的表格 + 十余个标量字段 + 一组引擎选项，
 * 逐字段走 `emit('update', {…})` 会写出几十个几乎相同的转发分支，
 * 且每次输入都要造一个新对象（编辑器里打字会明显卡）。
 * 父组件持有的是 `ref<ApiRequestModel>`，子组件改它即可触发响应式更新；
 * 改动后调 `emit('dirty')` 让父组件记脏、提示未保存。
 */

const props = defineProps<{
  /**
   * 当前请求。
   *
   * 🔴 类型是**非空**（不是 `ApiRequestModel | null`）：调用方 `ApiClientView` 用
   * `v-if="selectedRequest"` 保证挂载时一定有值。写成可空会让模板里几十处
   * `request.xxx` 全部变成「可能为 null」——vue-tsc 在**每个**单元格作用域里
   * 都要报一次，而真正为空的场景（无选中）本来就该由调用方展示空态。
   */
  request: ApiRequestModel
  /** 当前请求是否正在发送 */
  sending: boolean
  /** WebSocket 会话是否已连接 */
  wsConnected: boolean
  /** 可用变量（已按作用域优先级合并，含来源层说明） */
  variables: Array<{ name: string; value: string; source: string }>
  /** 插值后 URL 上仍未解析到的变量名 */
  missingVariables: string[]
}>()

const emit = defineEmits<{
  (e: 'dirty'): void
  (e: 'send'): void
  (e: 'cancel'): void
  (e: 'ws-toggle'): void
}>()

const activeTab = ref('params')
const bodyTab = ref<BodyKind>('none')
const dragDepth = ref(0)
const dragActive = ref(false)
const variableMenuVisible = ref(false)

// ---- 认证（Bruno 的 Auth 页签）--------------------------------------------

/** 认证方案候选（与 `AuthKind` 一一对应；`authLabel` 给下拉用） */
const AUTH_KINDS: Array<{ value: AuthKind; label: string; hint: string }> = [
  { value: 'none', label: '无认证', hint: '不附加任何凭据' },
  { value: 'bearer', label: 'Bearer Token', hint: 'Authorization: Bearer <token>' },
  { value: 'basic', label: 'Basic Auth', hint: 'Authorization: Basic Base64(用户名:口令)' },
  { value: 'apikey', label: 'API Key', hint: '自定义头或查询参数' },
]

/** Bearer / Basic 恒走请求头；只有 API Key 让用户选放哪（与 Bruno 一致） */
const authKind = computed<AuthKind>(() => props.request?.auth.kind ?? 'none')

function onAuthKindChange(kind: AuthKind): void {
  const request = props.request
  if (!request) return
  request.auth.kind = kind
  emit('dirty')
}

// ---- Params 的 Bulk Edit --------------------------------------------------

/**
 * Params 的批量编辑模式。
 *
 * Bruno 的做法：表格与多行文本**双向**可切，一行一条 `名: 值`，粘贴一堆 cURL 参数时
 * 比逐格填快得多。解析规则刻意宽松：`:` 缺省整行当名称、值里的 `:` 原样保留
 * （URL / JWT 里冒号很常见，不能拿第一个冒号切完就丢）。
 */
const bulkEdit = ref(false)
const bulkText = ref('')

function enterBulkEdit(): void {
  bulkText.value = rowsOf('params').map((row) => `${row.key}: ${row.value}`).join('\n')
  bulkEdit.value = true
}

function applyBulkEdit(): void {
  const request = props.request
  if (!request) return

  const rows: HeaderParamsDto[] = []
  for (const line of bulkText.value.split(/\r?\n/)) {
    const text = line.trim()
    if (!text) continue
    const colon = text.indexOf(':')
    const key = colon < 0 ? text : text.slice(0, colon).trim()
    const value = colon < 0 ? '' : text.slice(colon + 1).trim()
    if (!key) continue
    rows.push(createRow(key, value))
  }

  request.params = rows
  bulkEdit.value = false
  emit('dirty')
}

/** 当前协议名 */
const protocol = computed(() => protocolOfCode(props.request?.protocol ?? 0))

/** REST 才让用户选 HTTP 方法；GraphQL / SOAP 恒 POST（宿主也会强制） */
const methodEditable = computed(() => protocol.value === 'rest')

/** WebSocket 用「连接/断开」替代「发送」 */
const isWebSocket = computed(() => protocol.value === 'websocket')

const activeRequestBodyKind = computed<BodyKind>(() => bodyKindOfCode(props.request?.dataFormat ?? 0))

const protocolHint = computed(() => PROTOCOLS.find((p) => p.value === protocol.value)?.hint ?? '')

const isGrpc = computed(() => protocol.value === 'grpc')

const bodyKinds = computed(() => {
  if (protocol.value === 'graphql') {
    return [{ value: 'raw' as BodyKind, label: 'GraphQL 查询' }]
  }
  if (protocol.value === 'soap') {
    return [{ value: 'raw' as BodyKind, label: 'SOAP 信封' }]
  }
  return [
    { value: 'none' as BodyKind, label: 'none' },
    { value: 'formdata' as BodyKind, label: 'form-data' },
    { value: 'urlencoded' as BodyKind, label: 'x-www-form-urlencoded' },
    { value: 'raw' as BodyKind, label: 'raw' },
    { value: 'binary' as BodyKind, label: 'binary' },
  ]
})

/** 切协议时同步两处派生状态（Body 形态、方法），避免出现"协议是 GraphQL 但 body 是 binary"的非法组合 */
function onProtocolChange(): void {
  const request = props.request
  if (!request) return

  const next = protocolOfCode(request.protocol)
  if (next === 'graphql' || next === 'soap') {
    request.dataFormat = BodyKindCode.Raw
    if (!request.contentType) {
      request.contentType = next === 'graphql' ? 'application/json' : 'text/xml; charset=utf-8'
    }
  } else if (next === 'websocket' || next === 'grpc') {
    request.dataFormat = BodyKindCode.None
  }

  bodyTab.value = bodyKindOfCode(request.dataFormat)
  emit('dirty')
}

function onMethodChange(): void {
  emit('dirty')
}

function onBodyKindChange(kind: BodyKind): void {
  const request = props.request
  if (!request) return
  request.dataFormat = codeOfBodyKind(kind)
  bodyTab.value = kind
  if (kind === 'raw' && !request.contentType) {
    request.contentType = protocol.value === 'soap' ? 'text/xml; charset=utf-8' : 'application/json'
  }

  emit('dirty')
}

// ---- 表格行操作 -----------------------------------------------------------

type RowField = 'headers' | 'params' | 'formData' | 'xFormData'

function rowsOf(field: RowField) {
  return props.request ? props.request[field] : []
}

function addRow(field: RowField): void {
  const request = props.request
  if (!request) return
  request[field].push(createRow())
  emit('dirty')
}

function removeRow(field: RowField, index: number): void {
  const request = props.request
  if (!request) return
  request[field].splice(index, 1)
  emit('dirty')
}

/** 表头全选：复刻旧版行为（`ApiClientPageViewModel.cs:181-203`，按表批量置勾选态） */
function toggleAll(field: RowField, checked: boolean): void {
  const request = props.request
  if (!request) return
  for (const row of request[field]) {
    row.isCheck = checked
  }

  emit('dirty')
}

function allChecked(field: RowField): boolean {
  const rows = rowsOf(field)
  return rows.length > 0 && rows.every((row) => row.isCheck)
}

function someChecked(field: RowField): boolean {
  return rowsOf(field).some((row) => row.isCheck)
}

// ---- 文件选择 / 拖拽投放 --------------------------------------------------

async function pickFileInto(target: { value: string }): Promise<void> {
  const result = await hostApi.file.pickOpen({ title: '选择文件', filter: '所有文件 (*.*)|*.*' })
  if (result.canceled || result.paths.length === 0) return
  target.value = result.paths[0]
  emit('dirty')
}

async function pickFormDataFile(index: number): Promise<void> {
  const request = props.request
  if (!request) return
  const result = await hostApi.file.pickOpen({ title: '选择文件', filter: '所有文件 (*.*)|*.*' })
  if (result.canceled || result.paths.length === 0) return
  request.formData[index].value = result.paths[0]
  emit('dirty')
}

/** 旧版上限 3500KB（`ApiClientPageViewModel.cs:531`），此处放宽到 256MB 与宿主一致 */
const MAX_UPLOAD_BYTES = 256 * 1024 * 1024

async function applyBinaryPath(path: string): Promise<void> {
  const request = props.request
  if (!request) return

  const info = await hostApi.file.getInfo(path)
  if (info.size > MAX_UPLOAD_BYTES) {
    ElMessage.error(`文件超过 ${MAX_UPLOAD_BYTES / 1024 / 1024} MB 上限`)
    return
  }

  request.binaryFile = path
  emit('dirty')
}

function onDragEnter(): void {
  dragDepth.value += 1
  dragActive.value = true
}

function onDragOver(event: DragEvent): void {
  if (hasDropFiles(event)) {
    event.preventDefault()
  }
}

function onDragLeave(): void {
  // 嵌套计数而非布尔：拖过子元素时 dragleave 会先于 dragenter 触发，
  // 用布尔会让高亮闪烁（证书页踩过，见 README §6.48）
  dragDepth.value = Math.max(0, dragDepth.value - 1)
  if (dragDepth.value === 0) dragActive.value = false
}

async function onDrop(event: DragEvent): Promise<void> {
  dragDepth.value = 0
  dragActive.value = false
  if (!hasDropFiles(event)) return
  event.preventDefault()

  const files = extractDropFiles(event)
  if (files.length === 0) return
  const paths = await resolveDroppedFilePaths(files)
  if (paths.length === 0) {
    ElMessage.error('未能取得拖入文件的路径')
    return
  }

  await applyBinaryPath(paths[0])
}

function clearBinary(): void {
  const request = props.request
  if (!request) return
  request.binaryFile = ''
  emit('dirty')
}

// ---- 变量 ----------------------------------------------------------------

function insertVariable(name: string, target: 'url' | 'raw'): void {
  const request = props.request
  if (!request) return
  const token = `{{${name}}}`
  if (target === 'url') {
    request.url = `${request.url}${token}`
  } else {
    request.raw = `${request.raw}${token}`
  }

  variableMenuVisible.value = false
  emit('dirty')
}

/** 自动推断 binary 的 Content-Type —— 转录自旧版 ApiClientPageViewModel.cs:286-374 的内联 switch */
const binaryContentType = computed(() => {
  const path = props.request?.binaryFile ?? ''
  if (!path) return ''
  const dot = path.lastIndexOf('.')
  if (dot < 0) return 'application/octet-stream'
  return mimeForExtension(path.slice(dot))
})

function pickCaFile(): void {
  if (!props.request) return
  void (async () => {
    const result = await hostApi.file.pickOpen({ title: '选择根 CA 证书', filter: '证书 (*.pem;*.crt;*.cer;*.pfx)|*.pem;*.crt;*.cer;*.pfx|所有文件 (*.*)|*.*' })
    if (result.canceled || result.paths.length === 0) return
    props.request.options.caCertificatePath = result.paths[0]
    emit('dirty')
  })()
}

function pickClientCertFile(): void {
  if (!props.request) return
  void (async () => {
    const result = await hostApi.file.pickOpen({ title: '选择客户端证书', filter: '证书 (*.pfx;*.p12;*.pem)|*.pfx;*.p12;*.pem|所有文件 (*.*)|*.*' })
    if (result.canceled || result.paths.length === 0) return
    props.request.options.clientCertificatePath = result.paths[0]
    emit('dirty')
  })()
}
</script>

<template>
  <div class="request-panel">
    <!-- 协议 + 方法 + URL + 发送（Bruno：方法名用方法色，Send 是唯一实心主按钮） -->
    <div class="url-bar">
      <el-select v-model="request.protocol" class="protocol-select" size="small" @change="onProtocolChange">
        <el-option v-for="item in PROTOCOLS" :key="item.value" :label="item.label" :value="item.code">
          <span>{{ item.label }}</span>
          <span class="option-hint">{{ item.hint }}</span>
        </el-option>
      </el-select>

      <el-select
        v-model="request.method"
        class="method-select"
        :class="`method-select--${methodName(request.method).toLowerCase()}`"
        size="small"
        :disabled="!methodEditable"
        @change="onMethodChange"
      >
        <el-option v-for="item in HTTP_METHODS" :key="item.code" :label="item.name" :value="item.code">
          <span :style="{ color: item.color, fontWeight: 600 }">{{ item.name }}</span>
        </el-option>
      </el-select>

      <el-input
        v-model="request.url"
        class="url-input"
        size="small"
        :placeholder="isWebSocket ? 'ws://127.0.0.1:8080/ws' : 'https://api.example.com/{{version}}/users'"
        @input="emit('dirty')"
      >
        <template v-if="variables.length > 0" #append>
          <el-dropdown trigger="click" @command="(name: string) => insertVariable(name, 'url')">
            <span class="url-append">+变量</span>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item v-for="item in variables" :key="item.name" :command="item.name">
                  <span class="var-name">{{ item.name }}</span>
                  <span class="var-source">{{ item.source }}</span>
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </template>
      </el-input>

      <el-tooltip v-if="missingVariables.length > 0" placement="bottom">
        <template #content>
          <div>这些变量没有定义，将以原样发出（不做替换）：</div>
          <div>{{ missingVariables.join('、') }}</div>
        </template>
        <el-icon class="url-warn"><WarningFilled /></el-icon>
      </el-tooltip>

      <el-button v-if="!isWebSocket" class="send-btn" type="primary" :loading="sending" @click="emit('send')">
        {{ sending ? '发送中' : 'Send' }}
      </el-button>
      <el-button v-else :type="wsConnected ? 'danger' : 'primary'" @click="emit('ws-toggle')">
        {{ wsConnected ? '断开' : '连接' }}
      </el-button>

      <el-button v-if="sending" @click="emit('cancel')">停止</el-button>
    </div>

    <div class="url-meta">
      <span class="hint">{{ protocolHint }}</span>
      <el-tag v-for="name in missingVariables" :key="name" type="warning" size="small" effect="plain">
        未定义变量 {{ name }}
      </el-tag>
    </div>

    <el-alert
      v-if="isGrpc"
      class="grpc-note"
      type="warning"
      :closable="false"
      show-icon
      title="gRPC 协议已不再支持"
      description="本工具不做 gRPC 引擎（不引 Grpc.Net.Client、不做动态 protobuf 编解码），协议下拉里也已移除该项。这条请求来自旧数据（Protocol = 4），请把协议改成 REST / GraphQL / SOAP / WebSocket 后再发送。"
    />

    <el-tabs v-model="activeTab" class="editor-tabs">
      <!-- Params（Bruno：Query 段 + Bulk Edit；Path 参数用 URL 里的 {{变量}} 表达，不单设一段） -->
      <el-tab-pane name="params">
        <template #label>Params<el-badge v-if="request.params.length" :value="request.params.filter((r) => r.isCheck).length" class="tab-badge" /></template>
        <template v-if="!bulkEdit">
          <div class="grid-section">
            <span>Query</span>
            <el-button link size="small" type="primary" @click="enterBulkEdit">Bulk Edit</el-button>
          </div>
          <div class="grid-block">
            <div class="grid-head">
              <el-checkbox
                :model-value="allChecked('params')"
                :indeterminate="someChecked('params') && !allChecked('params')"
                @change="(value: boolean) => toggleAll('params', value)"
              >
                全选
              </el-checkbox>
              <el-button size="small" link type="primary" @click="addRow('params')">添加一行</el-button>
            </div>
            <div class="grid-body">
              <div v-for="(row, index) in request.params" :key="`param-${index}`" class="grid-row">
                <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
                <el-input v-model="row.key" size="small" placeholder="名称" @input="emit('dirty')" />
                <el-input v-model="row.value" size="small" placeholder="值" @input="emit('dirty')" />
                <el-input v-model="row.description" size="small" placeholder="描述" @input="emit('dirty')" />
                <el-button link type="danger" @click="removeRow('params', index)">删除</el-button>
              </div>
              <el-empty v-if="request.params.length === 0" description="暂无查询参数" :image-size="50" />
            </div>
          </div>
        </template>
        <template v-else>
          <div class="grid-section">
            <span>Bulk Edit（一行一条，格式 <code>名称: 值</code>）</span>
            <el-button link size="small" type="primary" @click="applyBulkEdit">应用</el-button>
            <el-button link size="small" @click="bulkEdit = false">取消</el-button>
          </div>
          <el-input
            v-model="bulkText"
            class="bulk-textarea mono"
            type="textarea"
            :rows="10"
            placeholder="q: bruno&#10;order: desc&#10;sort: stars"
          />
        </template>
      </el-tab-pane>

      <!-- Body -->
      <el-tab-pane name="body">
        <template #label>Body</template>
        <el-radio-group
          :model-value="activeRequestBodyKind"
          size="small"
          class="body-kinds"
          @change="(value: string | number | boolean | undefined) => onBodyKindChange(value as BodyKind)"
        >
          <el-radio-button v-for="item in bodyKinds" :key="item.value" :value="item.value">
            {{ item.label }}
          </el-radio-button>
        </el-radio-group>

        <el-alert
          v-if="activeRequestBodyKind === 'none'"
          class="body-hint"
          type="info"
          :closable="false"
          title="This request does not have a body"
        />

        <!-- raw -->
        <div v-if="activeRequestBodyKind === 'raw'" class="raw-block">
          <div class="grid-head">
            <el-input v-model="request.contentType" size="small" class="content-type" placeholder="Content-Type" @input="emit('dirty')" />
            <el-dropdown v-if="variables.length > 0" trigger="click" @command="(name: string) => insertVariable(name, 'raw')">
              <el-button link type="primary" size="small">插入变量</el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item v-for="item in variables" :key="item.name" :command="item.name">
                    <span class="var-name">{{ item.name }}</span>
                    <span class="var-value">{{ item.value }}</span>
                  </el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
          </div>
          <el-input
            v-model="request.raw"
            class="raw-textarea mono"
            type="textarea"
            :rows="10"
            :placeholder="protocol === 'graphql' ? 'query { user(id: 1) { id name } }' : protocol === 'soap' ? '<soap:Envelope>…</soap:Envelope>' : '{\n  &quot;key&quot;: &quot;value&quot;\n}'"
            @input="emit('dirty')"
          />
        </div>

        <!-- form-data -->
        <div v-else-if="activeRequestBodyKind === 'formdata'" class="grid-block">
          <div class="grid-head">
            <el-checkbox
              :model-value="allChecked('formData')"
              :indeterminate="someChecked('formData') && !allChecked('formData')"
              @change="(value: boolean) => toggleAll('formData', value)"
            >
              全选
            </el-checkbox>
            <el-button size="small" link type="primary" @click="addRow('formData')">添加一行</el-button>
          </div>
          <div class="grid-body">
            <div v-for="(row, index) in request.formData" :key="`form-${index}`" class="grid-row">
              <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
              <el-input v-model="row.key" size="small" placeholder="名称" @input="emit('dirty')" />
              <el-select v-model="row.valueType" size="small" class="type-select" @change="emit('dirty')">
                <el-option label="文本" :value="1" />
                <el-option label="文件" :value="2" />
              </el-select>
              <el-input
                v-model="row.value"
                size="small"
                :readonly="row.valueType === 2"
                :placeholder="row.valueType === 2 ? '（点击选择文件）' : '值'"
                @input="emit('dirty')"
              />
              <el-button v-if="row.valueType === 2" size="small" @click="pickFormDataFile(index)">选择…</el-button>
              <el-input v-model="row.description" size="small" placeholder="描述" @input="emit('dirty')" />
              <el-button link type="danger" @click="removeRow('formData', index)">删除</el-button>
            </div>
            <el-empty v-if="request.formData.length === 0" description="暂无表单项" :image-size="50" />
          </div>
        </div>

        <!-- x-www-form-urlencoded -->
        <div v-else-if="activeRequestBodyKind === 'urlencoded'" class="grid-block">
          <div class="grid-head">
            <el-checkbox
              :model-value="allChecked('xFormData')"
              :indeterminate="someChecked('xFormData') && !allChecked('xFormData')"
              @change="(value: boolean) => toggleAll('xFormData', value)"
            >
              全选
            </el-checkbox>
            <el-button size="small" link type="primary" @click="addRow('xFormData')">添加一行</el-button>
          </div>
          <div class="grid-body">
            <div v-for="(row, index) in request.xFormData" :key="`xform-${index}`" class="grid-row">
              <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
              <el-input v-model="row.key" size="small" placeholder="名称" @input="emit('dirty')" />
              <el-input v-model="row.value" size="small" placeholder="值" @input="emit('dirty')" />
              <el-input v-model="row.description" size="small" placeholder="描述" @input="emit('dirty')" />
              <el-button link type="danger" @click="removeRow('xFormData', index)">删除</el-button>
            </div>
            <el-empty v-if="request.xFormData.length === 0" description="暂无表单项" :image-size="50" />
          </div>
        </div>

        <!-- binary -->
        <div v-else-if="activeRequestBodyKind === 'binary'" class="binary-block">
          <div
            class="dropzone"
            :class="{ 'is-active': dragActive }"
            @dragenter.prevent="onDragEnter"
            @dragover="onDragOver"
            @dragleave.prevent="onDragLeave"
            @drop="onDrop"
          >
            <div v-if="!request.binaryFile" class="dropzone__empty">
              <p>将文件拖到此处，或</p>
              <el-button size="small" @click="pickFileInto({ get value() { return request!.binaryFile }, set value(v: string) { request!.binaryFile = v; emit('dirty') } })">
                点击选择文件
              </el-button>
              <p class="dropzone__hint">上限 256 MB；Content-Type 按扩展名自动推断</p>
            </div>
            <div v-else class="dropzone__file">
              <el-icon><Document /></el-icon>
              <span class="mono file-path">{{ request.binaryFile }}</span>
              <el-tag size="small" type="info">{{ binaryContentType }}</el-tag>
              <el-button size="small" link type="danger" @click="clearBinary">清除</el-button>
            </div>
          </div>
        </div>
      </el-tab-pane>

      <!-- Headers -->
      <el-tab-pane name="headers">
        <template #label>Headers<el-badge v-if="request.headers.length" :value="request.headers.filter((r) => r.isCheck).length" class="tab-badge" /></template>
        <div class="grid-block">
          <div class="grid-head">
            <el-checkbox
              :model-value="allChecked('headers')"
              :indeterminate="someChecked('headers') && !allChecked('headers')"
              @change="(value: boolean) => toggleAll('headers', value)"
            >
              全选
            </el-checkbox>
            <el-button size="small" link type="primary" @click="addRow('headers')">添加一行</el-button>
            <el-button
              size="small"
              link
              @click="request.headers = []; emit('dirty')"
            >
              清空
            </el-button>
          </div>
          <div class="grid-body">
            <div v-for="(row, index) in request.headers" :key="`header-${index}`" class="grid-row">
              <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
              <el-input v-model="row.key" size="small" placeholder="名称" @input="emit('dirty')" />
              <el-input v-model="row.value" size="small" placeholder="值" @input="emit('dirty')" />
              <el-input v-model="row.description" size="small" placeholder="描述" @input="emit('dirty')" />
              <el-button link type="danger" @click="removeRow('headers', index)">删除</el-button>
            </div>
            <el-empty v-if="request.headers.length === 0" description="暂无请求头" :image-size="50" />
          </div>
        </div>
      </el-tab-pane>

      <!-- Auth（Bruno 的 Auth 页签；发送时由页面把方案翻译成请求头 / 查询参数） -->
      <el-tab-pane name="auth">
        <template #label>Auth</template>
        <div class="auth-block">
          <div class="grid-section"><span>认证方案</span></div>
          <el-radio-group :model-value="authKind" size="small" @change="(v: string | number | boolean | undefined) => onAuthKindChange(v as AuthKind)">
            <el-radio-button v-for="item in AUTH_KINDS" :key="item.value" :value="item.value">{{ item.label }}</el-radio-button>
          </el-radio-group>
          <p class="auth-hint">{{ AUTH_KINDS.find((k) => k.value === authKind)?.hint }}</p>

          <!-- Bearer -->
          <div v-if="authKind === 'bearer'" class="auth-fields">
            <label class="field">
              <span>Token</span>
              <el-input
                v-model="request.auth.token"
                class="mono"
                size="small"
                placeholder="eyJhbGciOiJIUzI1NiIs…（可引用 {{变量}}）"
                @input="emit('dirty')"
              />
            </label>
          </div>

          <!-- Basic -->
          <div v-else-if="authKind === 'basic'" class="auth-fields">
            <label class="field">
              <span>用户名</span>
              <el-input v-model="request.auth.username" size="small" @input="emit('dirty')" />
            </label>
            <label class="field">
              <span>口令</span>
              <el-input v-model="request.auth.password" size="small" type="password" show-password @input="emit('dirty')" />
            </label>
            <p class="auth-hint">发送时按 Base64(用户名:口令) 组成 Authorization 头；任一字段为空则不附加</p>
          </div>

          <!-- API Key -->
          <div v-else-if="authKind === 'apikey'" class="auth-fields">
            <label class="field">
              <span>参数名</span>
              <el-input v-model="request.auth.key" size="small" placeholder="X-Api-Key" @input="emit('dirty')" />
            </label>
            <label class="field">
              <span>值</span>
              <el-input v-model="request.auth.value" size="small" placeholder="（可引用 {{变量}}）" @input="emit('dirty')" />
            </label>
            <label class="field field--switch">
              <span>放到</span>
              <el-radio-group v-model="request.auth.addTo" size="small" @change="emit('dirty')">
                <el-radio-button value="header">请求头</el-radio-button>
                <el-radio-button value="query">查询参数</el-radio-button>
              </el-radio-group>
            </label>
          </div>
          <p v-else class="auth-hint">不附加任何认证凭据；认证值同样支持插值</p>
        </div>
      </el-tab-pane>



      <!-- 请求级变量 -->
      <el-tab-pane name="vars">
        <template #label>变量</template>
        <div class="grid-block">
          <div class="grid-head">
            <span class="hint">请求级变量优先级最高，会覆盖集合 / 环境 / 全局的同名变量</span>
            <el-button
              size="small"
              link
              type="primary"
              @click="request.vars.push({ name: '', value: '', type: 'string', enabled: true }); emit('dirty')"
            >
              添加
            </el-button>
          </div>
          <div class="grid-body">
            <div v-for="(item, index) in request.vars" :key="`rv-${index}`" class="grid-row">
              <el-checkbox v-model="item.enabled" @change="emit('dirty')" />
              <el-input v-model="item.name" size="small" placeholder="变量名" @input="emit('dirty')" />
              <el-select v-model="item.type" size="small" class="type-select" @change="emit('dirty')">
                <el-option label="字符串" value="string" />
                <el-option label="数字" value="number" />
                <el-option label="布尔" value="boolean" />
                <el-option label="密文" value="secret" />
              </el-select>
              <el-input v-model="item.value" size="small" placeholder="值" @input="emit('dirty')" />
              <el-button link type="danger" @click="request.vars.splice(index, 1); emit('dirty')">删除</el-button>
            </div>
            <el-empty v-if="request.vars.length === 0" description="暂无请求级变量" :image-size="50" />
          </div>
        </div>
      </el-tab-pane>

      <!-- 引擎选项（清单 ①.8） -->
      <el-tab-pane name="options">
        <template #label>选项</template>
        <div class="options-grid">
          <label class="field">
            <span>超时（毫秒）</span>
            <el-input-number
              v-model="request.options.timeoutMs"
              :min="100"
              :max="600000"
              :step="1000"
              size="small"
              controls-position="right"
              @change="emit('dirty')"
            />
          </label>
          <label class="field">
            <span>最大重定向跳数</span>
            <el-input-number
              v-model="request.options.maxRedirects"
              :min="0"
              :max="50"
              size="small"
              controls-position="right"
              :disabled="request.options.followRedirects === false"
              @change="emit('dirty')"
            />
          </label>
          <label class="field field--switch">
            <span>跟随重定向</span>
            <el-switch v-model="request.options.followRedirects" @change="emit('dirty')" />
          </label>
          <label class="field field--switch">
            <span>自动解压 gzip/deflate/br</span>
            <el-switch v-model="request.options.decompress" @change="emit('dirty')" />
          </label>
          <label class="field field--switch">
            <span>关闭 SSL 证书校验</span>
            <el-switch v-model="request.options.ignoreSslErrors" @change="emit('dirty')" />
          </label>

          <label class="field field--wide">
            <span>代理（支持 http:// / https:// / socks4:// / socks5://）</span>
            <el-input v-model="request.options.proxyUrl" size="small" placeholder="socks5://127.0.0.1:1080" @input="emit('dirty')" />
          </label>
          <label class="field">
            <span>代理用户名</span>
            <el-input v-model="request.options.proxyUserName" size="small" @input="emit('dirty')" />
          </label>
          <label class="field">
            <span>代理口令</span>
            <el-input v-model="request.options.proxyPassword" size="small" type="password" show-password @input="emit('dirty')" />
          </label>

          <label class="field field--wide">
            <span>自定义根 CA（PEM / PFX，用于私有 CA 签发的服务端证书）</span>
            <div class="field-row">
              <el-input v-model="request.options.caCertificatePath" size="small" readonly />
              <el-button size="small" @click="pickCaFile">选择…</el-button>
            </div>
          </label>
          <label class="field field--wide">
            <span>客户端证书（PFX / PEM）</span>
            <div class="field-row">
              <el-input v-model="request.options.clientCertificatePath" size="small" readonly />
              <el-button size="small" @click="pickClientCertFile">选择…</el-button>
            </div>
          </label>
          <label class="field field--wide">
            <span>客户端证书口令</span>
            <el-input
              v-model="request.options.clientCertificatePassword"
              size="small"
              type="password"
              show-password
              @input="emit('dirty')"
            />
          </label>
        </div>
      </el-tab-pane>

      <!-- 文档（清单 ⑨.1 的请求级部分） -->
      <el-tab-pane name="doc">
        <template #label>文档</template>
        <el-input
          v-model="request.doc"
          class="raw-textarea"
          type="textarea"
          :rows="12"
          placeholder="支持 Markdown，随请求一起保存"
          @input="emit('dirty')"
        />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
.request-panel {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

.url-bar {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 10px 12px 0;
}

.protocol-select {
  width: 130px;
  flex: none;
}

.method-select {
  width: 104px;
  flex: none;

  // 方法名用方法色（Bruno 的视觉锚点之一：一眼分清 GET / POST / DELETE）
  // ⚠️ 用 `:deep` 打进 Element Plus 的 input 内层，外层盒子仍是组件默认描边。
  // 禁用态（非 REST 协议）也照常着色 —— 禁用只是不可改，颜色本身仍是有效信息。
  //
  // 🔴 收敛：$color 由 HEX 改为 var() 字符串 —— SCSS 只把它当字符串原样输出，
  //    编译后得到 `color: var(--yd-method-get)`，主题切换由 CSS 变量接管。
  //    CSS 变量不能参与 SCSS 编译期逻辑（条件/函数），但作为「值」传递完全合法。
  //    故循环结构不动，只换色值 + 用 `#{}` 插值避免 Sass 对 var() 做求值尝试。
  @each $name, $color in (get, 'var(--yd-method-get)'), (post, 'var(--yd-method-post)'),
    (put, 'var(--yd-method-put)'), (delete, 'var(--yd-method-delete)'),
    (patch, 'var(--yd-method-patch)'), (head, 'var(--yd-method-head)'),
    (options, 'var(--yd-method-options)')
  {
    &--#{$name} {
      :deep(.el-input__inner) {
        color: #{$color};
        font-weight: 600;
        letter-spacing: 0.3px;
      }
    }
  }
}

.url-input {
  flex: 1;
  min-width: 0;

  // 「+变量」挂在输入框 append 槽上（Bruno 的变量下拉就在 URL 旁，不占第二行）
  :deep(.el-input-group__append) {
    padding: 0 8px;
    background: transparent;
  }
}

.url-append {
  font-size: 12px;
  color: var(--el-color-primary);
  cursor: pointer;
  white-space: nowrap;
}

.url-warn {
  flex: none;
  font-size: 16px;
  color: var(--el-color-warning);
  cursor: help;
}

.send-btn {
  // Bruno 的 Send 是整条 URL 栏里唯一的实心按钮，加一点最小宽度让它更"可点"
  min-width: 84px;
}

// 段标题（Query / Bulk Edit / 认证方案）：比 grid-head 更轻的一行
.grid-section {
  display: flex;
  gap: 10px;
  align-items: center;
  margin-top: 2px;
  font-size: 12px;
  font-weight: 600;
  color: var(--el-text-color-secondary);

  code {
    padding: 0 4px;
    font-weight: 400;
    background: var(--el-fill-color-light);
    border-radius: 3px;
  }
}

.bulk-textarea {
  margin-top: 4px;
}

// 认证（Bruno 的 Auth 页签）
.auth-block {
  display: flex;
  flex-direction: column;
  gap: 10px;
  max-width: 640px;
}

.auth-fields {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.auth-hint {
  margin: 0;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.url-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  padding: 6px 12px 0;

  .hint {
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.grpc-note {
  margin: 8px 12px 0;
  width: auto;
}

.editor-tabs {
  flex: 1;
  min-height: 0;
  padding: 0 12px 12px;

  :deep(.el-tabs__content) {
    height: calc(100% - 40px);
    overflow: auto;
  }
}

.option-hint {
  margin-left: 8px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.tab-badge {
  margin-left: 6px;

  :deep(.el-badge__content) {
    transform: none;
    position: static;
  }
}

.grid-block {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.grid-head {
  display: flex;
  align-items: center;
  gap: 12px;
}

.grid-body {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.grid-row {
  display: flex;
  gap: 6px;
  align-items: center;

  > .el-input {
    flex: 1;
    min-width: 0;
  }
}

.type-select {
  width: 84px;
  flex: none;
}

.body-kinds {
  margin-bottom: 8px;
}

.body-hint {
  margin: 4px 0;
  width: auto;
}

.raw-block {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.content-type {
  max-width: 320px;
}

.raw-textarea {
  :deep(textarea) {
    font-family: 'Cascadia Mono', Consolas, 'Courier New', monospace;
    font-size: 12px;
    line-height: 1.6;
  }
}

.binary-block {
  padding-top: 4px;
}

.dropzone {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 140px;
  padding: 16px;
  text-align: center;
  border: 1px dashed var(--el-border-color);
  border-radius: var(--yd-radius);
  transition:
    border-color 0.15s ease,
    background 0.15s ease;

  &.is-active {
    background: var(--el-color-primary-light-9);
    border-color: var(--el-color-primary);
  }
}

.dropzone__empty p {
  margin: 4px 0;
  color: var(--el-text-color-secondary);
}

.dropzone__hint {
  font-size: 12px;
}

.dropzone__file {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;

  .file-path {
    max-width: 460px;
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }
}

.options-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px 16px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;

  > span {
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }

  &--switch {
    flex-direction: row;
    align-items: center;
    justify-content: space-between;
  }

  &--wide {
    grid-column: 1 / -1;
  }
}

.field-row {
  display: flex;
  gap: 8px;

  .el-input {
    flex: 1;
  }
}

.var-name {
  min-width: 120px;
  font-family: 'Cascadia Mono', Consolas, monospace;
}

.var-value {
  margin-left: 12px;
  color: var(--el-text-color-secondary);
}

.var-source {
  margin-left: 12px;
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}
</style>
