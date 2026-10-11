<script setup lang="ts">
/**
 * 二维码 / 条形码
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Encoding/QRCodePage`（XAML 378 行 + cs 31 行 + VM 486 行，51 功能点）。
 *
 * 链路分工（README §6.54）：
 * - **宿主**：生成 / 识别 / 图片落盘 / 摄像头（ZXing + OpenCvSharp + 文件系统 + 远程库）；
 * - **前端**：模型与默认值、格式与纠错级别、颜色串规范化、两个转换器的往返、
 *   输入校验与提示文案（`utils/barcode.ts`，以 `tools/oracle-qrcode` 为基准逐条对齐）、
 *   预览图拖拽缩放（`composables/useElementDragZoom.ts`）。
 *
 * 🔴 旧版「保存 / 识别」的入库**从未成功过一次**：`ImgSource` 是 `varchar(255)`，
 * 往里塞 PNG 的 Base64 在 `STRICT_TRANS_TABLES` 下必抛 1406，又被旧全局异常处理静默吞掉。
 * 现在图落 `%LOCALAPPDATA%\Yuandl.DevTools\BarCode\`、库里只存相对路径 ——
 * 本页的所有 `imgSource`（模型里的）都是**内存里的 Base64**，落库用的是 `imgPath`（相对路径）。
 */
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { Delete, Picture, Refresh, VideoCamera } from '@element-plus/icons-vue'
import { ElMessage, ElNotification } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import { HostMessageNames, type BarcodeCameraFramePayload } from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import { useElementDragZoom } from '@/composables/useElementDragZoom'
import { isNullOrEmptyLegacy } from '@/utils/chat'
import {
  BARCODE_CODE_TYPES,
  BARCODE_IMAGE_FILTER,
  BARCODE_MESSAGES,
  BARCODE_OPEN_TITLE,
  BARCODE_SAVE_TITLE,
  BARCODE_TAB_LABELS,
  createBarcodeModel,
  encodeContentError,
  numberValidationError,
  pickerColorToArgb,
  toBarcodeInsertPayload,
  toBarcodeModel,
  toGenerateInput,
  type BarcodeModel,
  type BarcodeTab,
} from '@/utils/barcode'
import type { BarcodeInfoDto } from '@/types/host'

/**
 * 桥接可用性（与其它页面同名约定）。
 *
 * 本页对宿主的依赖是硬依赖，没有纯前端兜底：出图 / 识别（`ZXing`）、图片仓库、
 * 摄像头（`OpenCvSharp`）都在 `native` 域；选图 / 另存为在 `file` 域。
 * 缺任一个时只给提示，不做降级 —— 与旧版「必须连库 + 必须有 GDI+」的强依赖一致。
 */
const nativeBridgeAvailable = isDomainAvailable('native')
const fileBridgeAvailable = isDomainAvailable('file')

/* -------------------------------------------------------------------------- */
/* 状态                                                                        */
/* -------------------------------------------------------------------------- */

/**
 * 当前页签。
 *
 * 🔴 用**显式字符串名**而不是下标数字：`el-tabs` 在 pane 没写 `name` 时，由
 * `tab-nav` 在渲染过程中把 `pane.index` 赋成**字符串**（`` `${index}` ``），而
 * `active = currentName === (props.name ?? index)` 用的是 `===`。
 * 于是「`v-model` 给数字 0」永远不等于 `"0"` —— 配合 `lazy`，**首屏一个页签都不渲染**
 * （内容区空白，点一下页签才出来）。显式 `name` 从根上绕开这条内部约定。
 * 由 `tools/verify-qrcode.mjs` 的「首屏直接断言页签内容」用例抓到。
 */
const activeTab = ref<BarcodeTab>('bar')

/** 条形码 / 二维码 / 识别 三个页签的模型（对应旧 BarModel / QrModel / AzModel） */
const barModel = ref<BarcodeModel>(createBarcodeModel('bar'))
const qrModel = ref<BarcodeModel>(createBarcodeModel('qr'))
const azModel = ref<BarcodeModel>(createBarcodeModel('az'))

/** 可选格式清单（宿主给出，唯一来源是 ZXing 版本）与纠错级别（旧版顺序 M→L→H→Q） */
const formats = ref<string[]>([])
const errorLevels = ref<string[]>([])

/** 当前页签的历史行（旧 `Items`，按 CodeType 过滤） */
const rows = ref<BarcodeInfoDto[]>([])
/** 历史行缩略图（行 id → data URL） */
const thumbs = ref<Record<number, string>>({})
/** 选中行 id（旧 `SelectedItem`） */
const selectedId = ref<number | null>(null)

/** 输入框的非法标记（旧 `NumberValidationRule` 的红色错误态） */
const contentInvalid = ref(false)

/* -------------------------------------------------------------------------- */
/* 旧工具函数的对齐                                                            */
/* -------------------------------------------------------------------------- */

function messageOf(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

function notify(cause: unknown, action: string): void {
  ElMessage.error(describeDataError(cause, action))
}

/** 缺哪个域就提示哪个（沿用其它页面的文案口径） */
function requireBridge(domain: 'native' | 'file'): boolean {
  const ok = domain === 'native' ? nativeBridgeAvailable : fileBridgeAvailable
  if (!ok) ElMessage.warning('宿主桥接不可用')
  return ok
}

/** 旧 `IsNullOrEmpty()` 扩展的等价判断（含 "undefined"/"null"/"{}"/纯空白） */
function empty(value: string | null | undefined): boolean {
  return isNullOrEmptyLegacy(value)
}

/* -------------------------------------------------------------------------- */
/* 预览：两个页签各自的拖拽缩放（🔴 旧静态单例导致第二个图根本拖不动，这里各自独立） */
/* -------------------------------------------------------------------------- */

const barPreviewEl = ref<HTMLElement | null>(null)
const barCanvasEl = ref<HTMLElement | null>(null)
const qrPreviewEl = ref<HTMLElement | null>(null)
const qrCanvasEl = ref<HTMLElement | null>(null)

const barDrag = useElementDragZoom(barPreviewEl, () => barCanvasEl.value)
const qrDrag = useElementDragZoom(qrPreviewEl, () => qrCanvasEl.value)

/* -------------------------------------------------------------------------- */
/* 图片预览的解析                                                              */
/* -------------------------------------------------------------------------- */

/** 按 MIME 猜 `data:` 前缀（加载原图预览用；`file.readBase64` 已给出，这里兜底） */
function imageDataUrl(base64: string, mime = 'image/png'): string {
  return `data:${mime};base64,${base64}`
}

/**
 * 解析某个模型的预览图。
 *
 * 优先按 `imgPath` 去本地仓库取（历史行回填的情况）；
 * 取不到（别的机器写的行）且有内容时，按参数**实时重生成**一张 —— 这是本次迁移
 * 对「旧版入库从未成功」的兜底口径（经用户确认）。
 */
async function resolvePreview(model: BarcodeModel, tab: BarcodeTab): Promise<void> {
  if (model.imgPath) {
    try {
      const found = await hostApi.barcode.readImage(model.imgPath)
      if (found.found) {
        model.imgSource = found.base64
        return
      }
    } catch {
      // 取不到就走重生成；静默 —— 预览是尽力而为
    }
  }

  if (tab !== 'az' && !empty(model.content)) {
    try {
      const generated = await hostApi.barcode.generate(toGenerateInput(model, tab))
      if (generated.base64) model.imgSource = generated.base64
    } catch {
      // 同上
    }
  }
}

/* -------------------------------------------------------------------------- */
/* 历史记录                                                                    */
/* -------------------------------------------------------------------------- */

/** 旧 `InitData` 里的 `TabSelectedIndex switch`：按页签过滤历史行的 `CodeType` */
function codeTypeOfTab(tab: BarcodeTab): number {
  if (tab === 'bar') return BARCODE_CODE_TYPES.BarCode
  if (tab === 'qr') return BARCODE_CODE_TYPES.QrCode
  return BARCODE_CODE_TYPES.None
}

async function loadRows(): Promise<void> {
  try {
    const all = await hostApi.data.list<BarcodeInfoDto>(APP_TABLES.barCode)
    const codeType = codeTypeOfTab(activeTab.value)
    rows.value = all.filter((row) => row.codeType === codeType)
    // 旧 InitData 末尾 `SelectedItem = null`（setter 里 value == null 时**不**回填）
    selectedId.value = null
    thumbs.value = {}
    void loadThumbs()
  } catch (cause: unknown) {
    notify(cause, '加载历史记录')
  }
}

/** 逐行解析缩略图：先取本地仓库，取不到再按参数重生成（识别页签不重生成） */
async function loadThumbs(): Promise<void> {
  const current = rows.value
  for (const row of current) {
    if (thumbs.value[row.id]) continue

    if (row.imgSource) {
      try {
        const found = await hostApi.barcode.readImage(row.imgSource)
        if (found.found) {
          thumbs.value = { ...thumbs.value, [row.id]: imageDataUrl(found.base64) }
          continue
        }
      } catch {
        // 落到重生成
      }
    }

    if (row.codeType !== BARCODE_CODE_TYPES.None && row.content) {
      try {
        const generated = await hostApi.barcode.generate({
          content: row.content,
          format: row.barcodeType,
          foreground: row.foreground,
          background: row.background,
          width: row.width,
          height: row.height,
          margin: row.margin,
          errorLevel: row.codeType === BARCODE_CODE_TYPES.QrCode ? row.errorLevel ?? null : null,
          logoPath: null,
        })
        if (generated.base64) {
          thumbs.value = { ...thumbs.value, [row.id]: imageDataUrl(generated.base64) }
        }
      } catch {
        // 该行出不了图就不显示缩略图
      }
    }
  }
}

function rowOfSelected(): BarcodeInfoDto | null {
  if (selectedId.value === null) return null
  return rows.value.find((row) => row.id === selectedId.value) ?? null
}

/** 选中历史行 → 回填模型（旧 `SelectedItem` setter） */
async function onRowClick(row: BarcodeInfoDto): Promise<void> {
  selectedId.value = row.id

  const result = toBarcodeModel(row)
  if (!result.ok) {
    ElMessage.error(result.error)
    return
  }

  const model = result.model
  if (activeTab.value === 'bar') barModel.value = model
  else if (activeTab.value === 'qr') qrModel.value = model
  else azModel.value = model

  await resolvePreview(model, activeTab.value)
}

/* 右键删除（旧 ContextMenu 的「删除」MenuItem） */

const contextMenu = ref({ visible: false, x: 0, y: 0 })

/**
 * 打开右键菜单。
 *
 * 🔴 旧 XAML 把 `ContextMenu` 挂在**整个 `ListView`** 上（不是逐行），所以这里也挂在
 * 历史区容器上：右键任意位置都能出菜单，`DeleteItemCommand` 自己检查有没有选中项。
 * 对应 `.stop.prevent` 修饰符在模板上（模板根节点的 `@contextmenu` 负责关菜单，
 * 不 stop 的话菜单会被同一次右键立刻关掉）。
 *
 * 另外注意 WPF 的右键**不会**改变 `SelectedItem` —— 必须先左键选中再右键删，
 * 这里保持一致（`el-table` 的 `row-contextmenu` 首参是 row 而不是事件，故不使用）。
 */
function openContextMenu(event: MouseEvent): void {
  contextMenu.value = { visible: true, x: event.clientX, y: event.clientY }
}

function closeContextMenu(): void {
  contextMenu.value.visible = false
}

/**
 * 删除选中的历史行。
 *
 * 🔴 旧版**没有确认框**（右键 → 直接删），这里保持一致。
 * 额外做的一件事是顺手删掉本地图片文件（旧版没有本地文件可删）。
 */
async function deleteSelected(): Promise<void> {
  closeContextMenu()

  const row = rowOfSelected()
  if (!row) {
    ElNotification.warning({ title: BARCODE_MESSAGES.tipTitle, message: BARCODE_MESSAGES.needSelectRow })
    return
  }

  try {
    await hostApi.data.remove(APP_TABLES.barCode, row.id)
    if (row.imgSource) {
      void hostApi.barcode.deleteImage(row.imgSource).catch(() => undefined)
    }
    await loadRows()
  } catch (cause: unknown) {
    notify(cause, '删除历史记录')
  }
}

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

/** 当前页签对应的模型（用于读 content 判空） */
function modelOf(tab: BarcodeTab): BarcodeModel {
  return tab === 'bar' ? barModel.value : tab === 'qr' ? qrModel.value : azModel.value
}

/** 生成条码 / 生成二维码（转录旧 `OnEncodeQRCode`） */
async function encode(tab: BarcodeTab): Promise<void> {
  if (!requireBridge('native')) return

  const model = modelOf(tab)
  const tabIndex = tab === 'bar' ? 0 : 1

  // 旧版在 try 之前的四条长度校验（EAN_13 / EAN_8 / UPC_A / UPC_E）
  const lengthError = encodeContentError(tabIndex, model.barcodeType, model.content)
  if (lengthError) {
    ElNotification.warning({ title: BARCODE_MESSAGES.tipTitle, message: lengthError })
    return
  }

  // 旧版守卫：内容为空时什么都不做（不报错、不生成）
  if (tab === 'bar' && empty(model.content)) return
  if (tab === 'qr' && empty(model.content)) return

  try {
    const result = await hostApi.barcode.generate(toGenerateInput(model, tab))
    if (!result.base64) return
    model.imgSource = result.base64
  } catch (cause: unknown) {
    ElNotification.error({
      title: BARCODE_MESSAGES.errorTitle,
      message: BARCODE_MESSAGES.encodeFailed(messageOf(cause)),
    })
  }
}

/* -------------------------------------------------------------------------- */
/* 保存                                                                        */
/* -------------------------------------------------------------------------- */

/** 保存生成的图（转录旧 `OnSaveImage`；顺序：写文件 → 存图 → 入库 → 提示 → 刷新） */
async function saveImage(tab: 'bar' | 'qr'): Promise<void> {
  const model = modelOf(tab)
  // `empty()` 是旧 `IsNullOrEmpty` 的语义判断（含 "undefined"/"null"/"{}"），不是类型谓词，
  // 这里再显式收窄一次，下面的「另存为 → 落仓库」链路都要求 `string`
  const source = model.imgSource
  if (empty(source) || source === null) {
    ElNotification.warning({
      title: BARCODE_MESSAGES.tipTitle,
      message: BARCODE_MESSAGES.emptyImageSource,
    })
    return
  }
  if (!requireBridge('file') || !requireBridge('native')) return

  let target: string
  try {
    const picked = await hostApi.file.pickSave({
      title: BARCODE_SAVE_TITLE,
      filter: BARCODE_IMAGE_FILTER,
    })
    if (picked.canceled || !picked.path) return
    target = picked.path
  } catch (cause: unknown) {
    notify(cause, '打开保存对话框')
    return
  }

  try {
    await hostApi.barcode.saveToFile(source, target)

    // 🔴 旧版把 Base64 直接写库（必失败且静默）；现在图落本地仓库、库里只存相对路径
    const stored = await hostApi.barcode.storeImage(source)
    model.imgPath = stored.path

    await hostApi.data.insert(APP_TABLES.barCode, {
      ...toBarcodeInsertPayload(model),
      createTime: nowLocalIso(),
    })

    ElNotification.success({
      title: BARCODE_MESSAGES.tipTitle,
      // 🔴 旧版原文 "seve successful!"（save 拼错）照搬
      message: BARCODE_MESSAGES.saveSuccess(target),
    })
    await loadRows()
  } catch (cause: unknown) {
    notify(cause, '保存图片')
  }
}

/* -------------------------------------------------------------------------- */
/* 识别                                                                        */
/* -------------------------------------------------------------------------- */

/** 「加载图片」：选原图 → 记下路径 + 预览（转录旧 `OnSelectImage` 的非 logo 分支） */
async function loadDecodeImage(): Promise<void> {
  if (!requireBridge('file')) return
  try {
    const picked = await hostApi.file.pickOpen({
      title: BARCODE_OPEN_TITLE,
      filter: BARCODE_IMAGE_FILTER,
    })
    const path = picked.paths[0]
    if (picked.canceled || !path) return

    azModel.value.picUrl = path
    // 旧版这里是 `BitmapToBase64(new Bitmap(path))`（GDI+ 解码 → PNG）；
    // 前端没有 GDI+，改由 `file.readBase64` 取原图字节（PNG/JPG/BMP/GIF 浏览器都能显示）
    const file = await hostApi.file.readBase64(path)
    azModel.value.imgSource = file.base64
  } catch (cause: unknown) {
    notify(cause, '加载图片')
  }
}

/** 「上传Logo」：只记路径（按钮旁的缩略图用它预览） */
async function uploadLogo(): Promise<void> {
  if (!requireBridge('file')) return
  try {
    const picked = await hostApi.file.pickOpen({
      title: BARCODE_OPEN_TITLE,
      filter: BARCODE_IMAGE_FILTER,
    })
    const path = picked.paths[0]
    if (picked.canceled || !path) return

    qrModel.value.logoSource = path
    const file = await hostApi.file.readBase64(path)
    logoPreview.value = file.mimeType.startsWith('image/')
      ? imageDataUrl(file.base64, file.mimeType)
      : imageDataUrl(file.base64)
  } catch (cause: unknown) {
    notify(cause, '上传Logo')
  }
}

const logoPreview = ref<string | null>(null)

/** 「解析」（转录旧 `OnDecodeQRCode`） */
async function decode(): Promise<void> {
  const model = azModel.value
  if (!model.picUrl || model.picUrl.length <= 0) {
    ElNotification.warning({
      title: BARCODE_MESSAGES.tipTitle,
      message: BARCODE_MESSAGES.needSelectImage,
    })
    return
  }

  if (!requireBridge('native')) return

  try {
    const result = await hostApi.barcode.decode({ path: model.picUrl })

    // 旧版在识别之前就更新了预览 —— 识别失败时预览也已经在页面上
    model.imgSource = result.base64

    if (!result.found) {
      // 🔴 旧版此处访问 `result.BarcodeFormat` 抛 NRE 并被全局处理器吞掉：
      // 用户看到的是"图出来了、结果空着、没有任何提示"。这里显式提示（已登记）
      ElNotification.warning({ title: BARCODE_MESSAGES.tipTitle, message: BARCODE_MESSAGES.decodeNotFound })
      return
    }

    model.barcodeType = result.format
    model.content = result.text

    await hostApi.data.insert(APP_TABLES.barCode, {
      ...toBarcodeInsertPayload(model),
      createTime: nowLocalIso(),
    })
    await loadRows()
  } catch (cause: unknown) {
    notify(cause, '识别条码')
  }
}

/* -------------------------------------------------------------------------- */
/* 摄像头                                                                      */
/* -------------------------------------------------------------------------- */

const cameras = ref<string[]>([])
const cameraIndex = ref(0)
const cameraRunning = ref(false)
const camFrame = ref<string | null>(null)

let unsubscribeFrame: (() => void) | null = null

/** 「刷新摄像头」（转录旧 `OnReloadCaptureDevice`；返回的是 OpenCV 后端名而非设备名） */
async function reloadCameras(): Promise<void> {
  if (!requireBridge('native')) return
  try {
    const result = await hostApi.camera.devices()
    cameras.value = result.devices ?? []
    if (cameras.value.length === 0) {
      ElNotification.warning({
        title: BARCODE_MESSAGES.tipTitle,
        message: BARCODE_MESSAGES.noCameraFound,
      })
    } else if (cameraIndex.value >= cameras.value.length) {
      cameraIndex.value = 0
    }
  } catch (cause: unknown) {
    notify(cause, '刷新摄像头')
  }
}

/** 开 / 关摄像头（转录旧 `OnToggleCapture`） */
async function toggleCamera(): Promise<void> {
  if (cameraRunning.value) {
    await stopCamera()
    return
  }

  // 旧版 `CaptureDeviceIndex == -1` 的分支；下拉框没选时 index 为 -1
  if (cameraIndex.value < 0) {
    ElNotification.warning({
      title: BARCODE_MESSAGES.errorTitle,
      // 🔴 旧版原文就是「请选选择…」（多一个"选"），照搬
      message: BARCODE_MESSAGES.noCameraSelected,
    })
    return
  }

  if (!requireBridge('native')) return

  try {
    await hostApi.camera.start(cameraIndex.value)
    cameraRunning.value = true
  } catch (cause: unknown) {
    const code = cause instanceof Error && 'code' in cause ? String((cause as { code?: string }).code) : ''
    if (code === 'CameraUnavailable') {
      ElNotification.error({
        title: BARCODE_MESSAGES.cameraOpenFailedTitle,
        message: BARCODE_MESSAGES.cameraOpenFailed,
      })
      return
    }

    notify(cause, '打开摄像头')
  }
}

async function stopCamera(): Promise<void> {
  try {
    await hostApi.camera.stop()
  } catch {
    // 关不掉就当关掉了；页面卸载时宿主侧还会兜底
  } finally {
    cameraRunning.value = false
    camFrame.value = null
  }
}

function onCameraFrame(payload: BarcodeCameraFramePayload): void {
  camFrame.value = `data:image/jpeg;base64,${payload.base64}`
}

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                    */
/* -------------------------------------------------------------------------- */

watch(activeTab, async (tab, previous) => {
  // 旧版 TabSelectedIndex setter → InitData()；识别页签会先刷新摄像头
  if (tab === 'az' && previous !== 'az') {
    await reloadCameras()
  }
  // 🔴 资源收尾（旧版没有做）：离开识别页签就停采集，
  // 不然摄像头会一直亮着、帧还在往一个看不见的预览区推
  if (previous === 'az' && tab !== 'az' && cameraRunning.value) {
    await stopCamera()
  }
  await loadRows()
})

onMounted(async () => {
  unsubscribeFrame = onHostEvent<BarcodeCameraFramePayload>(
    HostMessageNames.BarcodeCameraFrame,
    onCameraFrame,
  )

  try {
    const catalog = await hostApi.barcode.formats()
    formats.value = catalog.formats
    errorLevels.value = catalog.errorLevels
  } catch (cause: unknown) {
    notify(cause, '加载格式清单')
  }

  await loadRows()
})

onBeforeUnmount(async () => {
  unsubscribeFrame?.()
  unsubscribeFrame = null
  if (cameraRunning.value) await stopCamera()
})

/* 模板用的只读别名 */
const barContent = computed({
  get: () => barModel.value.content,
  set: (value: string) => {
    barModel.value.content = value
    // 旧 `NumberValidationRule`：非法输入不落源（binding 不更新）。
    // 这里改为「始终更新模型、但标红并阻断生成」—— 避免旧版
    // 「输入 1a2 点生成，实际编码的是上一次合法内容」这种反直觉行为（已登记）
    contentInvalid.value = numberValidationError(value) !== null
  },
})
const qrContent = computed({
  get: () => qrModel.value.content,
  set: (value: string) => {
    qrModel.value.content = value
  },
})

/** 颜色选择器的 v-model（Element Plus 输出 → `#AARRGGBB`） */
function bindColor(model: BarcodeModel, key: 'foreground' | 'background') {
  return computed({
    get: () => model[key],
    set: (value: string | null) => {
      model[key] = pickerColorToArgb(value, model[key])
    },
  })
}
const qrForeground = bindColor(qrModel.value, 'foreground')
const qrBackground = bindColor(qrModel.value, 'background')
</script>

<template>
  <div class="qrcode-page" @click="closeContextMenu" @contextmenu="closeContextMenu">
    <!-- 浏览器里单跑 dev server 时的提示（本页没有纯前端兜底） -->
    <el-alert
      v-if="!nativeBridgeAvailable || !fileBridgeAvailable"
      class="bridge-alert"
      type="warning"
      show-icon
      :closable="false"
      title="宿主桥接不可用"
      :description="
        !nativeBridgeAvailable
          ? '出图 / 识别 / 摄像头需要 native 域桥接，请在桌面端打开本页。'
          : '选择图片 / 另存为需要 file 域桥接，请在桌面端打开本页。'
      "
    />

    <el-tabs v-model="activeTab" class="qrcode-tabs" type="border-card">
      <!-- ══════════════════════════ 生成(条形码) ══════════════════════════ -->
      <el-tab-pane :label="BARCODE_TAB_LABELS[0]" name="bar" lazy>
        <div class="encode-grid">
          <el-card shadow="never" class="params" header="条码参数设置">
            <div class="param-grid">
              <span class="param-label">格式</span>
              <el-select v-model="barModel.barcodeType" class="param-input" filterable>
                <el-option v-for="item in formats" :key="item" :value="item" :label="item" />
              </el-select>
              <span class="param-label">宽度</span>
              <el-input-number v-model="barModel.width" class="param-input" :min="100" :step="1" />
              <span class="param-label">高度</span>
              <el-input-number v-model="barModel.height" class="param-input" :min="20" :step="1" />
              <span class="param-label">边距</span>
              <el-input-number v-model="barModel.margin" class="param-input" :min="0" :step="1" />
            </div>

            <el-tooltip
              :content="BARCODE_MESSAGES.numericOnly"
              :disabled="!contentInvalid"
              placement="top"
            >
              <el-input
                v-model="barContent"
                class="content-input"
                :class="{ 'content-invalid': contentInvalid }"
                placeholder="请输入内容"
              />
            </el-tooltip>
          </el-card>

          <div class="preview-side">
            <div ref="barCanvasEl" class="preview-canvas">
              <img
                v-if="barModel.imgSource"
                ref="barPreviewEl"
                class="preview-image"
                :style="barDrag.style.value"
                :src="imageDataUrl(barModel.imgSource)"
                alt="条形码预览"
                v-on="barDrag.handlers"
              />
              <span v-else class="preview-empty">生成后在此显示</span>
            </div>

            <div class="preview-actions">
              <el-button type="primary" @click="encode('bar')">生成条码</el-button>
              <el-button type="success" @click="saveImage('bar')">保存</el-button>
            </div>
          </div>

          <el-card
            shadow="never"
            class="history"
            header="历史记录"
            @contextmenu.stop.prevent="openContextMenu"
          >
            <el-table
              :data="rows"
              size="small"
              height="100%"
              highlight-current-row
              empty-text="暂无历史记录"
              @row-click="onRowClick"
            >
              <el-table-column label="条码" width="170">
                <template #default="{ row }">
                  <img v-if="thumbs[row.id]" class="row-thumb" :src="thumbs[row.id]" alt="" />
                  <span v-else class="row-thumb-empty">—</span>
                </template>
              </el-table-column>
              <el-table-column prop="content" label="内容" min-width="140" show-overflow-tooltip />
              <el-table-column prop="width" label="宽度" width="70" />
              <el-table-column prop="height" label="高度" width="70" />
              <el-table-column prop="barcodeType" label="类型" width="110" />
              <el-table-column prop="margin" label="边距" width="60" />
              <el-table-column prop="background" label="背景色" width="100" />
              <el-table-column prop="foreground" label="前景色" width="100" />
            </el-table>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ══════════════════════════ 生成(二维码) ══════════════════════════ -->
      <el-tab-pane :label="BARCODE_TAB_LABELS[1]" name="qr" lazy>
        <div class="encode-grid">
          <el-card shadow="never" class="params" header="参数设置">
            <div class="param-grid">
              <span class="param-label">宽度</span>
              <el-input-number v-model="qrModel.width" class="param-input" :min="100" :step="1" />
              <span class="param-label">高度</span>
              <el-input-number v-model="qrModel.height" class="param-input" :min="20" :step="1" />
              <span class="param-label">边距</span>
              <el-input-number v-model="qrModel.margin" class="param-input" :min="0" :step="1" />
              <span class="param-label">容错等级</span>
              <el-select v-model="qrModel.errorLevel" class="param-input" clearable>
                <el-option
                  v-for="level in errorLevels"
                  :key="level"
                  :value="level"
                  :label="level"
                />
              </el-select>
              <span class="param-label">前景颜色</span>
              <el-color-picker v-model="qrForeground" show-alpha color-format="rgb" />
              <span class="param-label">背景颜色</span>
              <el-color-picker v-model="qrBackground" show-alpha color-format="rgb" />
            </div>

            <div class="logo-row">
              <el-button :icon="Picture" @click="uploadLogo">上传Logo</el-button>
              <div class="logo-preview">
                <img v-if="logoPreview" :src="logoPreview" alt="Logo 预览" />
                <span v-else>无 Logo</span>
              </div>
            </div>

            <el-input v-model="qrContent" class="content-input" placeholder="请输入内容" />
          </el-card>

          <div class="preview-side">
            <div ref="qrCanvasEl" class="preview-canvas">
              <img
                v-if="qrModel.imgSource"
                ref="qrPreviewEl"
                class="preview-image"
                :style="qrDrag.style.value"
                :src="imageDataUrl(qrModel.imgSource)"
                alt="二维码预览"
                v-on="qrDrag.handlers"
              />
              <span v-else class="preview-empty">生成后在此显示</span>
            </div>

            <div class="preview-actions">
              <el-button type="primary" @click="encode('qr')">生成</el-button>
              <el-button type="success" @click="saveImage('qr')">保存</el-button>
            </div>
          </div>

          <el-card
            shadow="never"
            class="history"
            header="历史记录"
            @contextmenu.stop.prevent="openContextMenu"
          >
            <el-table
              :data="rows"
              size="small"
              height="100%"
              highlight-current-row
              empty-text="暂无历史记录"
              @row-click="onRowClick"
            >
              <el-table-column label="二维码" width="170">
                <template #default="{ row }">
                  <img v-if="thumbs[row.id]" class="row-thumb" :src="thumbs[row.id]" alt="" />
                  <span v-else class="row-thumb-empty">—</span>
                </template>
              </el-table-column>
              <el-table-column prop="content" label="内容" min-width="140" show-overflow-tooltip />
              <el-table-column prop="width" label="宽度" width="70" />
              <el-table-column prop="height" label="高度" width="70" />
              <el-table-column prop="barcodeType" label="类型" width="110" />
              <el-table-column prop="margin" label="边距" width="60" />
              <el-table-column prop="background" label="背景色" width="100" />
              <el-table-column prop="foreground" label="前景色" width="100" />
            </el-table>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ══════════════════════════ 识别(条形码/二维码) ══════════════════════════ -->
      <el-tab-pane :label="BARCODE_TAB_LABELS[2]" name="az" lazy>
        <div class="decode-grid">
          <div class="decode-left">
            <el-card shadow="never" header="摄像头" class="camera-card">
              <div class="camera-row">
                <el-select
                  v-model="cameraIndex"
                  class="camera-select"
                  placeholder="未找到摄像头"
                  :disabled="cameras.length === 0"
                >
                  <el-option
                    v-for="(name, index) in cameras"
                    :key="index"
                    :value="index"
                    :label="name"
                  />
                </el-select>
                <el-button :icon="Refresh" @click="reloadCameras">刷新摄像头</el-button>
                <el-button
                  :type="cameraRunning ? 'danger' : 'success'"
                  :icon="VideoCamera"
                  @click="toggleCamera"
                >
                  {{ cameraRunning ? '关闭摄像头' : '打开摄像头' }}
                </el-button>
              </div>
            </el-card>

            <el-card shadow="never" header="图片预览" class="camera-preview">
              <img v-if="camFrame" :src="camFrame" class="cam-frame" alt="摄像头预览" />
              <span v-else class="preview-empty">未开启摄像头</span>
            </el-card>
          </div>

          <div class="decode-right">
            <el-card shadow="never" header="图片识别" class="decode-card">
              <div class="camera-row">
                <el-input :model-value="azModel.picUrl" readonly placeholder="尚未选择图片" />
                <el-button type="primary" @click="decode">解析</el-button>
                <el-button type="primary" @click="loadDecodeImage">加载图片</el-button>
              </div>
            </el-card>

            <div class="decode-image">
              <img
                v-if="azModel.imgSource"
                :src="imageDataUrl(azModel.imgSource)"
                alt="待识别图片"
              />
              <span v-else class="preview-empty">加载图片后在此显示</span>
            </div>

            <el-card shadow="never" header="识别结果" class="result-card">
              <div class="result-row">
                <span class="param-label">编码类型</span>
                <span class="result-format">{{ azModel.barcodeType }}</span>
              </div>
              <el-input
                :model-value="azModel.content"
                type="textarea"
                :rows="3"
                readonly
                placeholder="识别结果"
              />
            </el-card>
          </div>

          <el-card
            shadow="never"
            class="history"
            header="历史记录"
            @contextmenu.stop.prevent="openContextMenu"
          >
            <el-table
              :data="rows"
              size="small"
              height="100%"
              highlight-current-row
              empty-text="暂无历史记录"
              @row-click="onRowClick"
            >
              <el-table-column label="识别条码/二维码" width="170">
                <template #default="{ row }">
                  <img v-if="thumbs[row.id]" class="row-thumb" :src="thumbs[row.id]" alt="" />
                  <span v-else class="row-thumb-empty">—</span>
                </template>
              </el-table-column>
              <el-table-column prop="content" label="识别内容" min-width="180" show-overflow-tooltip />
              <el-table-column prop="barcodeType" label="识别类型" width="130" />
            </el-table>
          </el-card>
        </div>
      </el-tab-pane>
    </el-tabs>

    <!-- 右键菜单（旧 ContextMenu 的「删除」） -->
    <teleport to="body">
      <div
        v-if="contextMenu.visible"
        class="ctx-menu"
        :style="{ left: `${contextMenu.x}px`, top: `${contextMenu.y}px` }"
        @click.stop
        @contextmenu.prevent
      >
        <div class="ctx-item" @click="deleteSelected">
          <el-icon><Delete /></el-icon>
          <span>删除</span>
        </div>
      </div>
    </teleport>
  </div>
</template>

<style scoped lang="scss">
.qrcode-page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.bridge-alert {
  flex-shrink: 0;
  margin-bottom: 8px;
}

.qrcode-tabs {
  flex: 1;
  min-height: 0;

  :deep(.el-tabs__content) {
    height: calc(100% - 40px);
    padding: 10px;
  }

  :deep(.el-tab-pane) {
    height: 100%;
  }
}

/* 生成页签：左参数 / 右预览 / 下历史 */
.encode-grid {
  height: 100%;
  display: grid;
  grid-template-columns: 360px 1fr;
  grid-template-rows: minmax(0, 1fr) minmax(160px, 38%);
  gap: 10px;
}

.params {
  grid-column: 1;
  grid-row: 1;
  overflow: auto;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
}

.param-grid {
  display: grid;
  grid-template-columns: auto 1fr;
  align-items: center;
  gap: 10px 12px;
}

.param-label {
  font-size: 13px;
  color: var(--el-text-color-regular);
}

.param-input {
  width: 100%;
  max-width: 170px;
}

.content-input {
  margin-top: auto;
}

.content-invalid {
  :deep(.el-input__wrapper) {
    box-shadow: 0 0 0 1px var(--el-color-danger) inset;
  }
}

.logo-row {
  display: flex;
  align-items: center;
  gap: 12px;
}

.logo-preview {
  width: 44px;
  height: 44px;
  border: 1px dashed var(--el-border-color);
  border-radius: 4px;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: hidden;
  font-size: 12px;
  color: var(--el-text-color-secondary);

  img {
    width: 100%;
    height: 100%;
    object-fit: contain;
  }
}

.preview-side {
  grid-column: 2;
  grid-row: 1;
  display: flex;
  flex-direction: column;
  gap: 8px;
  min-height: 0;
}

.preview-canvas {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  position: relative;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background-image:
    linear-gradient(45deg, var(--el-fill-color-lighter) 25%, transparent 25%),
    linear-gradient(-45deg, var(--el-fill-color-lighter) 25%, transparent 25%),
    linear-gradient(45deg, transparent 75%, var(--el-fill-color-lighter) 75%),
    linear-gradient(-45deg, transparent 75%, var(--el-fill-color-lighter) 75%);
  background-size: 20px 20px;
  background-position: 0 0, 0 10px, 10px -10px, -10px 0;
}

.preview-image {
  position: absolute;
  top: 0;
  left: 0;
  max-width: 300px;
  max-height: 300px;
  cursor: all-scroll;
  touch-action: none;
  user-select: none;
  -webkit-user-drag: none;
}

.preview-empty {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.preview-actions {
  display: flex;
  gap: 10px;
}

.history {
  grid-column: 1 / -1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 0 12px 12px;
  }

  :deep(.el-table) {
    height: 100%;
  }
}

.row-thumb {
  max-width: 150px;
  max-height: 50px;
  display: block;
  margin: 4px auto;
}

.row-thumb-empty {
  display: block;
  text-align: center;
  color: var(--el-text-color-secondary);
}

/* 识别页签：左摄像头 / 右识别 / 下历史 */
.decode-grid {
  height: 100%;
  display: grid;
  grid-template-columns: 1fr 1fr;
  grid-template-rows: minmax(0, 1fr) minmax(140px, 32%);
  gap: 10px;
}

.decode-left,
.decode-right {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 0;
}

.camera-card :deep(.el-card__body),
.decode-card :deep(.el-card__body) {
  padding: 12px 16px;
}

.camera-row {
  display: flex;
  align-items: center;
  gap: 10px;

  .el-input,
  .camera-select {
    flex: 1;
    min-width: 0;
  }
}

.camera-preview {
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    height: calc(100% - 40px);
    display: flex;
    align-items: center;
    justify-content: center;
  }
}

.cam-frame {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
}

.decode-image {
  flex: 1;
  min-height: 0;
  position: relative;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  display: flex;
  align-items: center;
  justify-content: center;
  background-image:
    linear-gradient(45deg, var(--el-fill-color-lighter) 25%, transparent 25%),
    linear-gradient(-45deg, var(--el-fill-color-lighter) 25%, transparent 25%),
    linear-gradient(45deg, transparent 75%, var(--el-fill-color-lighter) 75%),
    linear-gradient(-45deg, transparent 75%, var(--el-fill-color-lighter) 75%);
  background-size: 20px 20px;
  background-position: 0 0, 0 10px, 10px -10px, -10px 0;

  img {
    max-width: 100%;
    max-height: 100%;
    object-fit: contain;
  }
}

.result-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
}

.result-row {
  display: flex;
  align-items: center;
  gap: 12px;
}

.result-format {
  font-size: 13px;
  font-weight: 600;
}

/* 右键菜单 */
.ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 120px;
  padding: 4px;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: 4px;
  box-shadow: var(--el-box-shadow-light);
}

.ctx-item {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 10px;
  border-radius: 3px;
  font-size: 13px;
  cursor: pointer;

  &:hover {
    background: var(--el-fill-color-light);
    color: var(--el-color-primary);
  }
}
</style>

<style>
/* 右键菜单 teleport 到 body —— 与 ColorPickerView 保持同一处理 */
.ctx-menu {
  color: var(--el-text-color-primary);
}
</style>
