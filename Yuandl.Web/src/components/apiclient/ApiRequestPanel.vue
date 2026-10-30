<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { Check, Connection, Delete, FolderOpened, Plus, Promotion, VideoPause, WarningFilled } from '@element-plus/icons-vue'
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
 *
 * 🔴 词条在 `pages.apiClientRequest.*`（本面板专属）；
 *    「变量类型」等与变量面板共用的词条在 `pages.apiClientVariable.*`。
 */

const { t } = useI18n()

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
  variables: Array<{
    name: string
    value: string
    sourceKey: string
    sourceParams?: Record<string, string>
  }>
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

/**
 * 认证方案候选（与 `AuthKind` 一一对应）。
 *
 * 🔴 `labelKey` / `hintKey` 存**词条 key** 而不是现成文案 —— 由 `t()` 取值。
 */
const AUTH_KINDS: Array<{ value: AuthKind; labelKey: string; hintKey: string }> = [
  {
    value: 'none',
    labelKey: 'pages.apiClientRequest.authNone',
    hintKey: 'pages.apiClientRequest.authNoneHintShort',
  },
  {
    value: 'bearer',
    labelKey: 'pages.apiClientRequest.authBearer',
    hintKey: 'pages.apiClientRequest.authBearerHint',
  },
  {
    value: 'basic',
    labelKey: 'pages.apiClientRequest.authBasic',
    hintKey: 'pages.apiClientRequest.authBasicHintShort',
  },
  {
    value: 'apikey',
    labelKey: 'pages.apiClientRequest.authApiKey',
    hintKey: 'pages.apiClientRequest.authApiKeyHint',
  },
]

/** Bearer / Basic 恒走请求头；只有 API Key 让用户选放哪（与 Bruno 一致） */
const authKind = computed<AuthKind>(() => props.request?.auth.kind ?? 'none')

/** 响应鉴权种类改变事件。 */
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

/** 处理回车批量 Edit。 */
function enterBulkEdit(): void {
  bulkText.value = rowsOf('params').map((row) => `${row.key}: ${row.value}`).join('\n')
  bulkEdit.value = true
}

/** 应用批量编辑。 */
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

const protocolHint = computed(() => {
  const found = PROTOCOLS.find((p) => p.value === protocol.value)
  return found ? t(found.hintKey) : ''
})

const isGrpc = computed(() => protocol.value === 'grpc')

const bodyKinds = computed(() => {
  if (protocol.value === 'graphql') {
    return [{ value: 'raw' as BodyKind, label: t('pages.apiClientRequest.bodyKindGraphql') }]
  }
  if (protocol.value === 'soap') {
    return [{ value: 'raw' as BodyKind, label: t('pages.apiClientRequest.bodyKindSoap') }]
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

/** 响应方法改变事件。 */
function onMethodChange(): void {
  emit('dirty')
}

/** 响应请求体种类改变事件。 */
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

/** 返回行。 */
function rowsOf(field: RowField) {
  return props.request ? props.request[field] : []
}

/** 添加行。 */
function addRow(field: RowField): void {
  const request = props.request
  if (!request) return
  request[field].push(createRow())
  emit('dirty')
}

/** 移除行。 */
function removeRow(field: RowField, index: number): void {
  const request = props.request
  if (!request) return
  request[field].splice(index, 1)
  emit('dirty')
}

/** 表头全选：按表批量置勾选态 */
function toggleAll(field: RowField, checked: boolean): void {
  const request = props.request
  if (!request) return
  for (const row of request[field]) {
    row.isCheck = checked
  }

  emit('dirty')
}

/** 返回勾选。 */
function allChecked(field: RowField): boolean {
  const rows = rowsOf(field)
  return rows.length > 0 && rows.every((row) => row.isCheck)
}

/** 返回勾选。 */
function someChecked(field: RowField): boolean {
  return rowsOf(field).some((row) => row.isCheck)
}

// ---- 文件选择 / 拖拽投放 --------------------------------------------------

/**
 * 原生文件对话框的 filter 串。
 *
 * 🔴 vue-i18n 把竖线 `|` 当**复数分隔符** —— 词条里直接写 `|` 会被静默截断
 *    （用户选不到正确文件类型，属于功能损坏）。故词条拆成「描述 / 匹配式」
 *    两条**无竖线**的，这里用 `join('|')` 拼回去。
 */
function filterAll(): string {
  return [t('pages.apiClientRequest.filterAllDesc'), t('pages.apiClientRequest.filterAllPattern')].join(
    '|',
  )
}

/** 过滤证书。 */
function filterCert(): string {
  return [
    t('pages.apiClientRequest.filterCertDesc'),
    t('pages.apiClientRequest.filterCertPattern'),
    t('pages.apiClientRequest.filterAllDesc'),
    t('pages.apiClientRequest.filterAllPattern'),
  ].join('|')
}

/** 过滤客户端证书。 */
function filterClientCert(): string {
  return [
    t('pages.apiClientRequest.filterClientCertDesc'),
    t('pages.apiClientRequest.filterClientCertPattern'),
    t('pages.apiClientRequest.filterAllDesc'),
    t('pages.apiClientRequest.filterAllPattern'),
  ].join('|')
}

/** 选取到目标位置。 */
async function pickFileInto(target: { value: string }): Promise<void> {
  const result = await hostApi.file.pickOpen({
    title: t('pages.apiClientRequest.pickFileTitle'),
    filter: filterAll(),
  })
  if (result.canceled || result.paths.length === 0) return
  target.value = result.paths[0]
  emit('dirty')
}

/** 选取表单数据文件。 */
async function pickFormDataFile(index: number): Promise<void> {
  const request = props.request
  if (!request) return
  const result = await hostApi.file.pickOpen({
    title: t('pages.apiClientRequest.pickFileTitle'),
    filter: filterAll(),
  })
  if (result.canceled || result.paths.length === 0) return
  request.formData[index].value = result.paths[0]
  emit('dirty')
}

/** 上限 256MB（与宿主一致） */
const MAX_UPLOAD_BYTES = 256 * 1024 * 1024

/** 应用二进制路径。 */
async function applyBinaryPath(path: string): Promise<void> {
  const request = props.request
  if (!request) return

  const info = await hostApi.file.getInfo(path)
  if (info.size > MAX_UPLOAD_BYTES) {
    ElMessage.error(
      t('pages.apiClientRequest.errFileTooLarge', {
        mb: MAX_UPLOAD_BYTES / 1024 / 1024,
      }),
    )
    return
  }

  request.binaryFile = path
  emit('dirty')
}

/** 响应拖拽回车事件。 */
function onDragEnter(): void {
  dragDepth.value += 1
  dragActive.value = true
}

/** 响应拖拽超出事件。 */
function onDragOver(event: DragEvent): void {
  if (hasDropFiles(event)) {
    event.preventDefault()
  }
}

/** 响应拖拽离开事件。 */
function onDragLeave(): void {
  // 嵌套计数而非布尔：拖过子元素时 dragleave 会先于 dragenter 触发，
  // 用布尔会让高亮闪烁（证书页踩过，见 README §6.48）
  dragDepth.value = Math.max(0, dragDepth.value - 1)
  if (dragDepth.value === 0) dragActive.value = false
}

/** 响应丢弃事件。 */
async function onDrop(event: DragEvent): Promise<void> {
  dragDepth.value = 0
  dragActive.value = false
  if (!hasDropFiles(event)) return
  event.preventDefault()

  const files = extractDropFiles(event)
  if (files.length === 0) return
  const paths = await resolveDroppedFilePaths(files)
  if (paths.length === 0) {
    ElMessage.error(t('pages.apiClientRequest.errDropPath'))
    return
  }

  await applyBinaryPath(paths[0])
}

/** 清空二进制。 */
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

/** 自动推断 binary 的 Content-Type */
const binaryContentType = computed(() => {
  const path = props.request?.binaryFile ?? ''
  if (!path) return ''
  const dot = path.lastIndexOf('.')
  if (dot < 0) return 'application/octet-stream'
  return mimeForExtension(path.slice(dot))
})

/** 选取 Ca 文件。 */
function pickCaFile(): void {
  if (!props.request) return
  void (async () => {
    const result = await hostApi.file.pickOpen({
      title: t('pages.apiClientRequest.pickCaTitle'),
      filter: filterCert(),
    })
    if (result.canceled || result.paths.length === 0) return
    props.request.options.caCertificatePath = result.paths[0]
    emit('dirty')
  })()
}

/** 选取客户端证书文件。 */
function pickClientCertFile(): void {
  if (!props.request) return
  void (async () => {
    const result = await hostApi.file.pickOpen({
      title: t('pages.apiClientRequest.pickClientCertTitle'),
      filter: filterClientCert(),
    })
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
      <el-select
        v-model="request.protocol"
        class="protocol-select"
        size="small"
        @change="onProtocolChange"
      >
        <el-option v-for="item in PROTOCOLS" :key="item.value" :label="item.label" :value="item.code">
          <span>{{ item.label }}</span>
          <span class="option-hint">{{ t(item.hintKey) }}</span>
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
            <span class="url-append">{{ t('pages.apiClientRequest.btnAddVariable') }}</span>
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item v-for="item in variables" :key="item.name" :command="item.name">
                  <span class="var-name">{{ item.name }}</span>
                  <span class="var-source">{{ t(item.sourceKey, item.sourceParams ?? {}) }}</span>
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </template>
      </el-input>

      <el-tooltip v-if="missingVariables.length > 0" placement="bottom">
        <template #content>
          <div>{{ t('pages.apiClientRequest.missingVarsTip') }}</div>
          <div>{{ missingVariables.join(t('pages.apiClient.listSeparator')) }}</div>
        </template>
        <el-icon class="url-warn"><WarningFilled /></el-icon>
      </el-tooltip>

      <el-button v-if="!isWebSocket" class="send-btn" type="primary" :loading="sending" :icon="Promotion" @click="emit('send')">
        {{ sending ? t('pages.apiClientRequest.btnSending') : t('pages.apiClientRequest.btnSend') }}
      </el-button>
      <el-button v-else :type="wsConnected ? 'danger' : 'primary'" :icon="Connection" @click="emit('ws-toggle')">
        {{ wsConnected ? t('pages.apiClientRequest.btnDisconnect') : t('pages.apiClientRequest.btnConnect') }}
      </el-button>

      <el-button v-if="sending" :icon="VideoPause" @click="emit('cancel')">{{ t('pages.apiClientRequest.btnStop') }}</el-button>
    </div>

    <div class="url-meta">
      <span class="hint">{{ protocolHint }}</span>
      <el-tag v-for="name in missingVariables" :key="name" type="warning" size="small" effect="plain">
        {{ t('pages.apiClientRequest.undefinedVar', { name }) }}
      </el-tag>
    </div>

    <el-alert
      v-if="isGrpc"
      class="grpc-note"
      type="warning"
      :closable="false"
      show-icon
      :title="t('pages.apiClientRequest.alertGrpcTitle')"
      :description="t('pages.apiClientRequest.alertGrpcDesc')"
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
                {{ t('pages.apiClientRequest.selectAll') }}
              </el-checkbox>
              <el-button size="small" link type="primary" :icon="Plus" @click="addRow('params')">{{
                t('pages.apiClientRequest.btnAddRow')
              }}</el-button>
            </div>
            <div class="grid-body">
              <div v-for="(row, index) in request.params" :key="`param-${index}`" class="grid-row">
                <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
                <el-input
                  v-model="row.key"
                  size="small"
                  :placeholder="t('pages.apiClientRequest.placeholderName')"
                  @input="emit('dirty')"
                />
                <el-input
                  v-model="row.value"
                  size="small"
                  :placeholder="t('pages.apiClientRequest.placeholderValue')"
                  @input="emit('dirty')"
                />
                <el-input
                  v-model="row.description"
                  size="small"
                  :placeholder="t('pages.apiClientRequest.placeholderDescription')"
                  @input="emit('dirty')"
                />
                <el-button link type="danger" :icon="Delete" @click="removeRow('params', index)">{{
                  t('pages.apiClientRequest.btnDelete')
                }}</el-button>
              </div>
              <el-empty
                v-if="request.params.length === 0"
                :description="t('pages.apiClientRequest.emptyParams')"
                :image-size="50"
              />
            </div>
          </div>
        </template>
        <template v-else>
          <div class="grid-section">
            <span>
              {{ t('pages.apiClientRequest.bulkEditTitle')
              }}<code>{{ t('pages.apiClientRequest.bulkEditFormat') }}</code
              >{{ t('pages.apiClientRequest.bulkEditTitleEnd') }}
            </span>
            <el-button link size="small" type="primary" :icon="Check" @click="applyBulkEdit">{{
              t('pages.apiClientRequest.btnApply')
            }}</el-button>
            <el-button link size="small" @click="bulkEdit = false">{{
              t('pages.apiClientRequest.btnCancel')
            }}</el-button>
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
          :title="t('pages.apiClientRequest.bodyNoBody')"
        />

        <!-- raw -->
        <div v-if="activeRequestBodyKind === 'raw'" class="raw-block">
          <div class="grid-head">
            <el-input v-model="request.contentType" size="small" class="content-type" placeholder="Content-Type" @input="emit('dirty')" />
            <el-dropdown v-if="variables.length > 0" trigger="click" @command="(name: string) => insertVariable(name, 'raw')">
              <el-button link type="primary" size="small" :icon="Plus">{{
                t('pages.apiClientRequest.btnInsertVariable')
              }}</el-button>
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
              {{ t('pages.apiClientRequest.selectAll') }}
            </el-checkbox>
            <el-button size="small" link type="primary" :icon="Plus" @click="addRow('formData')">{{
              t('pages.apiClientRequest.btnAddRow')
            }}</el-button>
          </div>
          <div class="grid-body">
            <div v-for="(row, index) in request.formData" :key="`form-${index}`" class="grid-row">
              <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
              <el-input
                v-model="row.key"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderName')"
                @input="emit('dirty')"
              />
              <el-select v-model="row.valueType" size="small" class="type-select" @change="emit('dirty')">
                <el-option :label="t('pages.apiClientRequest.valueTypeText')" :value="1" />
                <el-option :label="t('pages.apiClientRequest.valueTypeFile')" :value="2" />
              </el-select>
              <el-input
                v-model="row.value"
                size="small"
                :readonly="row.valueType === 2"
                :placeholder="
                  row.valueType === 2
                    ? t('pages.apiClientRequest.placeholderPickFile')
                    : t('pages.apiClientRequest.placeholderValue')
                "
                @input="emit('dirty')"
              />
              <el-button v-if="row.valueType === 2" size="small" :icon="FolderOpened" @click="pickFormDataFile(index)">{{
                t('pages.apiClientRequest.btnPick')
              }}</el-button>
              <el-input
                v-model="row.description"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderDescription')"
                @input="emit('dirty')"
              />
              <el-button link type="danger" :icon="Delete" @click="removeRow('formData', index)">{{
                t('pages.apiClientRequest.btnDelete')
              }}</el-button>
            </div>
            <el-empty
              v-if="request.formData.length === 0"
              :description="t('pages.apiClientRequest.emptyFormItems')"
              :image-size="50"
            />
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
              {{ t('pages.apiClientRequest.selectAll') }}
            </el-checkbox>
            <el-button size="small" link type="primary" :icon="Plus" @click="addRow('xFormData')">{{
              t('pages.apiClientRequest.btnAddRow')
            }}</el-button>
          </div>
          <div class="grid-body">
            <div v-for="(row, index) in request.xFormData" :key="`xform-${index}`" class="grid-row">
              <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
              <el-input
                v-model="row.key"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderName')"
                @input="emit('dirty')"
              />
              <el-input
                v-model="row.value"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderValue')"
                @input="emit('dirty')"
              />
              <el-input
                v-model="row.description"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderDescription')"
                @input="emit('dirty')"
              />
              <el-button link type="danger" :icon="Delete" @click="removeRow('xFormData', index)">{{
                t('pages.apiClientRequest.btnDelete')
              }}</el-button>
            </div>
            <el-empty
              v-if="request.xFormData.length === 0"
              :description="t('pages.apiClientRequest.emptyFormItems')"
              :image-size="50"
            />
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
              <p>{{ t('pages.apiClientRequest.dropzoneHint') }}</p>
              <el-button size="small" :icon="FolderOpened" @click="pickFileInto({ get value() { return request!.binaryFile }, set value(v: string) { request!.binaryFile = v; emit('dirty') } })">
                {{ t('pages.apiClientRequest.dropzonePick') }}
              </el-button>
              <p class="dropzone__hint">{{ t('pages.apiClientRequest.dropzoneLimit') }}</p>
            </div>
            <div v-else class="dropzone__file">
              <el-icon><Document /></el-icon>
              <span class="mono file-path">{{ request.binaryFile }}</span>
              <el-tag size="small" type="info">{{ binaryContentType }}</el-tag>
              <el-button size="small" link type="danger" :icon="Delete" @click="clearBinary">{{
                t('pages.apiClientRequest.btnClear')
              }}</el-button>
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
              {{ t('pages.apiClientRequest.selectAll') }}
            </el-checkbox>
            <el-button size="small" link type="primary" :icon="Plus" @click="addRow('headers')">{{
              t('pages.apiClientRequest.btnAddRow')
            }}</el-button>
            <el-button
              size="small"
              link
              :icon="Delete"
              @click="request.headers = []; emit('dirty')"
            >
              {{ t('pages.apiClientRequest.btnClearAll') }}
            </el-button>
          </div>
          <div class="grid-body">
            <div v-for="(row, index) in request.headers" :key="`header-${index}`" class="grid-row">
              <el-checkbox v-model="row.isCheck" @change="emit('dirty')" />
              <el-input
                v-model="row.key"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderName')"
                @input="emit('dirty')"
              />
              <el-input
                v-model="row.value"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderValue')"
                @input="emit('dirty')"
              />
              <el-input
                v-model="row.description"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderDescription')"
                @input="emit('dirty')"
              />
              <el-button link type="danger" :icon="Delete" @click="removeRow('headers', index)">{{
                t('pages.apiClientRequest.btnDelete')
              }}</el-button>
            </div>
            <el-empty
              v-if="request.headers.length === 0"
              :description="t('pages.apiClientRequest.emptyHeaders')"
              :image-size="50"
            />
          </div>
        </div>
      </el-tab-pane>

      <!-- Auth（Bruno 的 Auth 页签；发送时由页面把方案翻译成请求头 / 查询参数） -->
      <el-tab-pane name="auth">
        <template #label>Auth</template>
        <div class="auth-block">
          <div class="grid-section"><span>{{ t('pages.apiClientRequest.authScheme') }}</span></div>
          <el-radio-group :model-value="authKind" size="small" @change="(v: string | number | boolean | undefined) => onAuthKindChange(v as AuthKind)">
            <el-radio-button v-for="item in AUTH_KINDS" :key="item.value" :value="item.value">{{
              t(item.labelKey)
            }}</el-radio-button>
          </el-radio-group>
          <p class="auth-hint">{{ AUTH_KINDS.find((k) => k.value === authKind) ? t(AUTH_KINDS.find((k) => k.value === authKind)!.hintKey) : '' }}</p>

          <!-- Bearer -->
          <div v-if="authKind === 'bearer'" class="auth-fields">
            <label class="field">
              <span>{{ t('pages.apiClientRequest.authToken') }}</span>
              <el-input
                v-model="request.auth.token"
                class="mono"
                size="small"
                :placeholder="t('pages.apiClientRequest.authTokenPlaceholder')"
                @input="emit('dirty')"
              />
            </label>
          </div>

          <!-- Basic -->
          <div v-else-if="authKind === 'basic'" class="auth-fields">
            <label class="field">
              <span>{{ t('pages.apiClientRequest.authUsername') }}</span>
              <el-input v-model="request.auth.username" size="small" @input="emit('dirty')" />
            </label>
            <label class="field">
              <span>{{ t('pages.apiClientRequest.authPassword') }}</span>
              <el-input v-model="request.auth.password" size="small" type="password" show-password @input="emit('dirty')" />
            </label>
            <p class="auth-hint">{{ t('pages.apiClientRequest.authBasicHint') }}</p>
          </div>

          <!-- API Key -->
          <div v-else-if="authKind === 'apikey'" class="auth-fields">
            <label class="field">
              <span>{{ t('pages.apiClientRequest.authKeyName') }}</span>
              <el-input v-model="request.auth.key" size="small" placeholder="X-Api-Key" @input="emit('dirty')" />
            </label>
            <label class="field">
              <span>{{ t('pages.apiClientRequest.placeholderValue') }}</span>
              <el-input
                v-model="request.auth.value"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderValuePlaceholder')"
                @input="emit('dirty')"
              />
            </label>
            <label class="field field--switch">
              <span>{{ t('pages.apiClientRequest.authPutTo') }}</span>
              <el-radio-group v-model="request.auth.addTo" size="small" @change="emit('dirty')">
                <el-radio-button value="header">{{
                  t('pages.apiClientRequest.authPutToHeader')
                }}</el-radio-button>
                <el-radio-button value="query">{{
                  t('pages.apiClientRequest.authPutToQuery')
                }}</el-radio-button>
              </el-radio-group>
            </label>
          </div>
          <p v-else class="auth-hint">{{ t('pages.apiClientRequest.authNoneHint') }}</p>
        </div>
      </el-tab-pane>



      <!-- 请求级变量 -->
      <el-tab-pane name="vars">
        <template #label>{{ t('pages.apiClientRequest.tabVars') }}</template>
        <div class="grid-block">
          <div class="grid-head">
            <span class="hint">{{ t('pages.apiClientRequest.varsHint') }}</span>
            <el-button
              size="small"
              link
              type="primary"
              :icon="Plus"
              @click="request.vars.push({ name: '', value: '', type: 'string', enabled: true }); emit('dirty')"
            >
              {{ t('pages.apiClientRequest.btnAdd') }}
            </el-button>
          </div>
          <div class="grid-body">
            <div v-for="(item, index) in request.vars" :key="`rv-${index}`" class="grid-row">
              <el-checkbox v-model="item.enabled" @change="emit('dirty')" />
              <el-input
                v-model="item.name"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderVarName')"
                @input="emit('dirty')"
              />
              <el-select v-model="item.type" size="small" class="type-select" @change="emit('dirty')">
                <el-option :label="t('pages.apiClientVariable.varTypeString')" value="string" />
                <el-option :label="t('pages.apiClientVariable.varTypeNumber')" value="number" />
                <el-option :label="t('pages.apiClientVariable.varTypeBoolean')" value="boolean" />
                <el-option :label="t('pages.apiClientVariable.varTypeSecret')" value="secret" />
              </el-select>
              <el-input
                v-model="item.value"
                size="small"
                :placeholder="t('pages.apiClientRequest.placeholderValue')"
                @input="emit('dirty')"
              />
              <el-button link type="danger" :icon="Delete" @click="request.vars.splice(index, 1); emit('dirty')">{{
                t('pages.apiClientRequest.btnDelete')
              }}</el-button>
            </div>
            <el-empty
              v-if="request.vars.length === 0"
              :description="t('pages.apiClientRequest.emptyRequestVars')"
              :image-size="50"
            />
          </div>
        </div>
      </el-tab-pane>

      <!-- 引擎选项（清单 ①.8） -->
      <el-tab-pane name="options">
        <template #label>{{ t('pages.apiClientRequest.tabOptions') }}</template>
        <div class="options-grid">
          <label class="field">
            <span>{{ t('pages.apiClientRequest.optTimeout') }}</span>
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
            <span>{{ t('pages.apiClientRequest.optMaxRedirects') }}</span>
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
            <span>{{ t('pages.apiClientRequest.optFollowRedirects') }}</span>
            <el-switch v-model="request.options.followRedirects" @change="emit('dirty')" />
          </label>
          <label class="field field--switch">
            <span>{{ t('pages.apiClientRequest.optDecompress') }}</span>
            <el-switch v-model="request.options.decompress" @change="emit('dirty')" />
          </label>
          <label class="field field--switch">
            <span>{{ t('pages.apiClientRequest.optIgnoreSsl') }}</span>
            <el-switch v-model="request.options.ignoreSslErrors" @change="emit('dirty')" />
          </label>

          <label class="field field--wide">
            <span>{{ t('pages.apiClientRequest.optProxy') }}</span>
            <el-input v-model="request.options.proxyUrl" size="small" placeholder="socks5://127.0.0.1:1080" @input="emit('dirty')" />
          </label>
          <label class="field">
            <span>{{ t('pages.apiClientRequest.optProxyUser') }}</span>
            <el-input v-model="request.options.proxyUserName" size="small" @input="emit('dirty')" />
          </label>
          <label class="field">
            <span>{{ t('pages.apiClientRequest.optProxyPassword') }}</span>
            <el-input v-model="request.options.proxyPassword" size="small" type="password" show-password @input="emit('dirty')" />
          </label>

          <label class="field field--wide">
            <span>{{ t('pages.apiClientRequest.optCaCert') }}</span>
            <div class="field-row">
              <el-input v-model="request.options.caCertificatePath" size="small" readonly />
              <el-button size="small" :icon="FolderOpened" @click="pickCaFile">{{
                t('pages.apiClientRequest.btnPick')
              }}</el-button>
            </div>
          </label>
          <label class="field field--wide">
            <span>{{ t('pages.apiClientRequest.optClientCert') }}</span>
            <div class="field-row">
              <el-input v-model="request.options.clientCertificatePath" size="small" readonly />
              <el-button size="small" :icon="FolderOpened" @click="pickClientCertFile">{{
                t('pages.apiClientRequest.btnPick')
              }}</el-button>
            </div>
          </label>
          <label class="field field--wide">
            <span>{{ t('pages.apiClientRequest.optClientCertPassword') }}</span>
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
        <template #label>{{ t('pages.apiClientRequest.tabDoc') }}</template>
        <el-input
          v-model="request.doc"
          class="raw-textarea"
          type="textarea"
          :rows="12"
          :placeholder="t('pages.apiClientRequest.docPlaceholder')"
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
  font-size: var(--yd-font-xs);
  color: var(--el-color-primary);
  cursor: pointer;
  white-space: nowrap;
}

.url-warn {
  flex: none;
  font-size: var(--yd-font-md);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.url-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  padding: 6px 12px 0;

  .hint {
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}
</style>
