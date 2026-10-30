<script setup lang="ts">
/**
 * 二维码 / 条形码
 * ----------------------------------------------------------------------------
 *
 * 链路分工：
 * - **宿主**：生成 / 识别 / 图片落盘 / 摄像头（ZXing + OpenCvSharp + 文件系统 + 远程库）；
 * - **前端**：模型与默认值、格式与纠错级别、颜色串规范化、两个转换器的往返、
 *   输入校验与提示文案（`utils/barcode.ts`，以 `tools/oracle-qrcode` 为基准逐条对齐）、
 *   预览图拖拽缩放（`composables/useElementDragZoom.ts`）。
 *
 * 🔴 图片落 `%LOCALAPPDATA%\Yuandl.DevTools\BarCode\`、库里只存相对路径
 * （`ImgSource` 列是 `varchar(255)`，塞不下 PNG 的 Base64）——
 * 本页的所有 `imgSource`（模型里的）都是**内存里的 Base64**，落库用的是 `imgPath`（相对路径）。
 */
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { Delete, DocumentChecked, Picture, Refresh, VideoCamera } from "@element-plus/icons-vue";
import { ElMessage, ElNotification } from "element-plus";
import { hostApi, isDomainAvailable } from "@/api/host";
import { APP_TABLES, nowLocalIso } from "@/api/appData";
import { HostCallError } from "@/api/host";
import {
  HostMessageNames,
  type BarcodeCameraFramePayload,
} from "@/api/messages";
import { formatHostError, onHostEvent } from "@/api/bridge";
import { useElementDragZoom } from "@/composables/useElementDragZoom";
import { isNullOrEmptyLegacy } from "@/utils/chat";
import {
  BARCODE_CODE_TYPES,
  BARCODE_IMAGE_FILTER_DESC_KEYS,
  BARCODE_IMAGE_FILTER_PATTERNS,
  BARCODE_MESSAGE_KEYS,
  BARCODE_OPEN_TITLE_KEY,
  BARCODE_SAVE_TITLE_KEY,
  BARCODE_TAB_LABEL_KEYS,
  createBarcodeModel,
  encodeContentError,
  numberValidationError,
  pickerColorToArgb,
  toBarcodeInsertPayload,
  toBarcodeModel,
  toGenerateInput,
  type BarcodeModel,
  type BarcodeTab,
} from "@/utils/barcode";
import type { BarcodeInfoDto } from "@/types/host";
import { usePageLoading } from '@/composables/usePageLoading'
defineOptions({ name: "encoding-qrcode" });

/**
 * 桥接可用性（与其它页面同名约定）。
 *
 * 本页对宿主的依赖是硬依赖，没有纯前端兜底：出图 / 识别（`ZXing`）、图片仓库、
 * 摄像头（`OpenCvSharp`）都在 `native` 域；选图 / 另存为在 `file` 域。
 * 缺任一个时只给提示，不做降级（强依赖）。
 */
const nativeBridgeAvailable = isDomainAvailable("native");
const fileBridgeAvailable = isDomainAvailable("file");

const { t } = useI18n();

/**
 * 图片对话框的过滤器。
 *
 * 🔴 原生 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的复数分隔符
 *    → 描述存词条、通配符是纯数据，这里再拼回去。
 */
const imageFilter = computed(() =>
  BARCODE_IMAGE_FILTER_DESC_KEYS.flatMap((key, index) => [
    t(key),
    BARCODE_IMAGE_FILTER_PATTERNS[index],
  ]).join("|"),
);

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
const activeTab = ref<BarcodeTab>("bar");

/** 条形码 / 二维码 / 识别 三个页签的模型（对应旧 BarModel / QrModel / AzModel） */
const barModel = ref<BarcodeModel>(createBarcodeModel("bar"));
const qrModel = ref<BarcodeModel>(createBarcodeModel("qr"));
const azModel = ref<BarcodeModel>(createBarcodeModel("az"));

/** 可选格式清单（宿主给出，唯一来源是 ZXing 版本）与纠错级别（顺序 M→L→H→Q） */
const formats = ref<string[]>([]);
const errorLevels = ref<string[]>([]);

/** 当前页签的历史行（旧 `Items`，按 CodeType 过滤） */
const rows = ref<BarcodeInfoDto[]>([]);
/** 历史行缩略图（行 id → data URL） */
const thumbs = ref<Record<number, string>>({});
/** 选中行 id（旧 `SelectedItem`） */
const selectedId = ref<number | null>(null);

/** 输入框的非法标记（旧 `NumberValidationRule` 的红色错误态） */
const contentInvalid = ref(false);

/* -------------------------------------------------------------------------- */
/* 旧工具函数的对齐                                                            */
/* -------------------------------------------------------------------------- */

/**
 * 远程库操作失败的话术。
 *
 * 🔴 不用 `api/appData.ts` 的 `describeDataError` —— 它是给尚未迁移的页面用的，
 *    话术写死在共享层（含中文），本页改走自己的词条。
 */
function notify(cause: unknown, actionKey: string): void {
  const detail = formatHostError(cause);
  if (cause instanceof HostCallError) {
    if (cause.code === "DbNotConfigured") {
      ElMessage.error(t("pages.qrCode.err.dbNotConfigured", { msg: detail }));
      return;
    }
    if (cause.code === "UnknownTable") {
      ElMessage.error(t("pages.qrCode.err.unknownTable", { msg: detail }));
      return;
    }
  }
  ElMessage.error(
    t("pages.qrCode.err.actionFailed", { action: t(actionKey), msg: detail }),
  );
}

/** 缺哪个域就提示哪个（沿用其它页面的文案口径） */
function requireBridge(domain: "native" | "file"): boolean {
  const ok = domain === "native" ? nativeBridgeAvailable : fileBridgeAvailable;
  if (!ok) ElMessage.warning(t("pages.qrCode.bridgeTitle"));
  return ok;
}

/** 旧 `IsNullOrEmpty()` 扩展的等价判断（含 "undefined"/"null"/"{}"/纯空白） */
function empty(value: string | null | undefined): boolean {
  return isNullOrEmptyLegacy(value);
}

/* -------------------------------------------------------------------------- */
/* 预览：两个页签各自的拖拽缩放（🔴 旧静态单例导致第二个图根本拖不动，这里各自独立） */
/* -------------------------------------------------------------------------- */

const barPreviewEl = ref<HTMLElement | null>(null);
const barCanvasEl = ref<HTMLElement | null>(null);
const qrPreviewEl = ref<HTMLElement | null>(null);
const qrCanvasEl = ref<HTMLElement | null>(null);

const barDrag = useElementDragZoom(barPreviewEl, () => barCanvasEl.value);
const qrDrag = useElementDragZoom(qrPreviewEl, () => qrCanvasEl.value);

/* -------------------------------------------------------------------------- */
/* 图片预览的解析                                                              */
/* -------------------------------------------------------------------------- */

/** 按 MIME 猜 `data:` 前缀（加载原图预览用；`file.readBase64` 已给出，这里兜底） */
function imageDataUrl(base64: string, mime = "image/png"): string {
  return `data:${mime};base64,${base64}`;
}

/**
 * 解析某个模型的预览图。
 *
 * 优先按 `imgPath` 去本地仓库取（历史行回填的情况）；
 * 取不到（别的机器写的行）且有内容时，按参数**实时重生成**一张 —— 作为兜底口径（经用户确认）。
 */
async function resolvePreview(
  model: BarcodeModel,
  tab: BarcodeTab,
): Promise<void> {
  if (model.imgPath) {
    try {
      const found = await hostApi.barcode.readImage(model.imgPath);
      if (found.found) {
        model.imgSource = found.base64;
        return;
      }
    } catch {
      // 取不到就走重生成；静默 —— 预览是尽力而为
    }
  }

  if (tab !== "az" && !empty(model.content)) {
    try {
      const generated = await hostApi.barcode.generate(
        toGenerateInput(model, tab),
      );
      if (generated.base64) model.imgSource = generated.base64;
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
  if (tab === "bar") return BARCODE_CODE_TYPES.BarCode;
  if (tab === "qr") return BARCODE_CODE_TYPES.QrCode;
  return BARCODE_CODE_TYPES.None;
}

/** 加载行。 */
async function loadRows(): Promise<void> {
  try {
    const all = await hostApi.data.list<BarcodeInfoDto>(APP_TABLES.barCode);
    const codeType = codeTypeOfTab(activeTab.value);
    rows.value = all.filter((row) => row.codeType === codeType);
    // 旧 InitData 末尾 `SelectedItem = null`（setter 里 value == null 时**不**回填）
    selectedId.value = null;
    thumbs.value = {};
    void loadThumbs();
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.loadHistory");
  }
}

/** 逐行解析缩略图：先取本地仓库，取不到再按参数重生成（识别页签不重生成） */
async function loadThumbs(): Promise<void> {
  const current = rows.value;
  for (const row of current) {
    if (thumbs.value[row.id]) continue;

    if (row.imgSource) {
      try {
        const found = await hostApi.barcode.readImage(row.imgSource);
        if (found.found) {
          thumbs.value = {
            ...thumbs.value,
            [row.id]: imageDataUrl(found.base64),
          };
          continue;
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
          errorLevel:
            row.codeType === BARCODE_CODE_TYPES.QrCode
              ? (row.errorLevel ?? null)
              : null,
          logoPath: null,
        });
        if (generated.base64) {
          thumbs.value = {
            ...thumbs.value,
            [row.id]: imageDataUrl(generated.base64),
          };
        }
      } catch {
        // 该行出不了图就不显示缩略图
      }
    }
  }
}

/** 返回行选中的。 */
function rowOfSelected(): BarcodeInfoDto | null {
  if (selectedId.value === null) return null;
  return rows.value.find((row) => row.id === selectedId.value) ?? null;
}

/** 选中历史行 → 回填模型（旧 `SelectedItem` setter） */
async function onRowClick(row: BarcodeInfoDto): Promise<void> {
  selectedId.value = row.id;

  const result = toBarcodeModel(row);
  if (!result.ok) {
    ElMessage.error(t(result.errorKey, result.errorParams ?? {}));
    return;
  }

  const model = result.model;
  if (activeTab.value === "bar") barModel.value = model;
  else if (activeTab.value === "qr") qrModel.value = model;
  else azModel.value = model;

  await resolvePreview(model, activeTab.value);
}

/* 右键删除（旧 ContextMenu 的「删除」MenuItem） */

const contextMenu = ref({ visible: false, x: 0, y: 0 });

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
  contextMenu.value = { visible: true, x: event.clientX, y: event.clientY };
}

/** 关闭上下文菜单。 */
function closeContextMenu(): void {
  contextMenu.value.visible = false;
}

/**
 * 删除选中的历史行。
 *
 * 🔴 **没有确认框**（右键 → 直接删）。
 * 额外顺手删掉本地图片文件。
 */
async function deleteSelected(): Promise<void> {
  closeContextMenu();

  const row = rowOfSelected();
  if (!row) {
    ElNotification.warning({
      title: t(BARCODE_MESSAGE_KEYS.tipTitle),
      message: t(BARCODE_MESSAGE_KEYS.needSelectRow),
    });
    return;
  }

  try {
    await hostApi.data.remove(APP_TABLES.barCode, row.id);
    if (row.imgSource) {
      void hostApi.barcode.deleteImage(row.imgSource).catch(() => undefined);
    }
    await loadRows();
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.deleteHistory");
  }
}

/* -------------------------------------------------------------------------- */
/* 生成                                                                        */
/* -------------------------------------------------------------------------- */

/** 当前页签对应的模型（用于读 content 判空） */
function modelOf(tab: BarcodeTab): BarcodeModel {
  return tab === "bar"
    ? barModel.value
    : tab === "qr"
      ? qrModel.value
      : azModel.value;
}

/** 生成条码 / 生成二维码（转录旧 `OnEncodeQRCode`） */
async function encode(tab: BarcodeTab): Promise<void> {
  if (!requireBridge("native")) return;

  const model = modelOf(tab);
  const tabIndex = tab === "bar" ? 0 : 1;

  // 四条长度校验（EAN_13 / EAN_8 / UPC_A / UPC_E）
  const lengthError = encodeContentError(
    tabIndex,
    model.barcodeType,
    model.content,
  );
  if (lengthError) {
    ElNotification.warning({
      title: t(BARCODE_MESSAGE_KEYS.tipTitle),
      message: t(lengthError),
    });
    return;
  }

  // 守卫：内容为空时什么都不做（不报错、不生成）
  if (tab === "bar" && empty(model.content)) return;
  if (tab === "qr" && empty(model.content)) return;

  try {
    const result = await hostApi.barcode.generate(toGenerateInput(model, tab));
    if (!result.base64) return;
    model.imgSource = result.base64;
  } catch (cause: unknown) {
    ElNotification.error({
      title: t(BARCODE_MESSAGE_KEYS.errorTitle),
      message: t("pages.qrCode.msg.encodeFailed", {
        msg: formatHostError(cause),
      }),
    });
  }
}

/* -------------------------------------------------------------------------- */
/* 保存                                                                        */
/* -------------------------------------------------------------------------- */

/** 保存生成的图（转录旧 `OnSaveImage`；顺序：写文件 → 存图 → 入库 → 提示 → 刷新） */
async function saveImage(tab: "bar" | "qr"): Promise<void> {
  const model = modelOf(tab);
  // `empty()` 是旧 `IsNullOrEmpty` 的语义判断（含 "undefined"/"null"/"{}"），不是类型谓词，
  // 这里再显式收窄一次，下面的「另存为 → 落仓库」链路都要求 `string`
  const source = model.imgSource;
  if (empty(source) || source === null) {
    ElNotification.warning({
      title: t(BARCODE_MESSAGE_KEYS.tipTitle),
      message: t(BARCODE_MESSAGE_KEYS.emptyImageSource),
    });
    return;
  }
  if (!requireBridge("file") || !requireBridge("native")) return;

  let target: string;
  try {
    const picked = await hostApi.file.pickSave({
      title: t(BARCODE_SAVE_TITLE_KEY),
      filter: imageFilter.value,
    });
    if (picked.canceled || !picked.path) return;
    target = picked.path;
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.openSaveDialog");
    return;
  }

  try {
    await hostApi.barcode.saveToFile(source, target);

    // 图落本地仓库、库里只存相对路径
    const stored = await hostApi.barcode.storeImage(source);
    model.imgPath = stored.path;

    await hostApi.data.insert(APP_TABLES.barCode, {
      ...toBarcodeInsertPayload(model),
      createTime: nowLocalIso(),
    });

    ElNotification.success({
      title: t(BARCODE_MESSAGE_KEYS.tipTitle),
      message: t("pages.qrCode.msg.saveSuccess", { path: target }),
    });
    await loadRows();
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.saveImage");
  }
}

/* -------------------------------------------------------------------------- */
/* 识别                                                                        */
/* -------------------------------------------------------------------------- */

/** 「加载图片」：选原图 → 记下路径 + 预览（转录旧 `OnSelectImage` 的非 logo 分支） */
async function loadDecodeImage(): Promise<void> {
  if (!requireBridge("file")) return;
  try {
    const picked = await hostApi.file.pickOpen({
      title: t(BARCODE_OPEN_TITLE_KEY),
      filter: imageFilter.value,
    });
    const path = picked.paths[0];
    if (picked.canceled || !path) return;

    azModel.value.picUrl = path;
    // 前端没有 GDI+，用 `file.readBase64` 取原图字节（PNG/JPG/BMP/GIF 浏览器都能显示）
    const file = await hostApi.file.readBase64(path);
    azModel.value.imgSource = file.base64;
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.loadImage");
  }
}

/** 「上传Logo」：只记路径（按钮旁的缩略图用它预览） */
async function uploadLogo(): Promise<void> {
  if (!requireBridge("file")) return;
  try {
    const picked = await hostApi.file.pickOpen({
      title: t(BARCODE_OPEN_TITLE_KEY),
      filter: imageFilter.value,
    });
    const path = picked.paths[0];
    if (picked.canceled || !path) return;

    qrModel.value.logoSource = path;
    const file = await hostApi.file.readBase64(path);
    logoPreview.value = file.mimeType.startsWith("image/")
      ? imageDataUrl(file.base64, file.mimeType)
      : imageDataUrl(file.base64);
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.uploadLogo");
  }
}

const logoPreview = ref<string | null>(null);

/** 「解析」（转录旧 `OnDecodeQRCode`） */
async function decode(): Promise<void> {
  const model = azModel.value;
  if (!model.picUrl || model.picUrl.length <= 0) {
    ElNotification.warning({
      title: t(BARCODE_MESSAGE_KEYS.tipTitle),
      message: t(BARCODE_MESSAGE_KEYS.needSelectImage),
    });
    return;
  }

  if (!requireBridge("native")) return;

  try {
    const result = await hostApi.barcode.decode({ path: model.picUrl });

    // 识别之前就更新预览 —— 识别失败时预览也已经在页面上
    model.imgSource = result.base64;

    if (!result.found) {
      // 🔴 未找到时显式提示，避免"图出来了、结果空着、没有任何提示"
      ElNotification.warning({
        title: t(BARCODE_MESSAGE_KEYS.tipTitle),
        message: t(BARCODE_MESSAGE_KEYS.decodeNotFound),
      });
      return;
    }

    model.barcodeType = result.format;
    model.content = result.text;

    await hostApi.data.insert(APP_TABLES.barCode, {
      ...toBarcodeInsertPayload(model),
      createTime: nowLocalIso(),
    });
    await loadRows();
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.decode");
  }
}

/* -------------------------------------------------------------------------- */
/* 摄像头                                                                      */
/* -------------------------------------------------------------------------- */

const cameras = ref<string[]>([]);
const cameraIndex = ref(0);
const cameraRunning = ref(false);
const camFrame = ref<string | null>(null);

let unsubscribeFrame: (() => void) | null = null;

/** 「刷新摄像头」（转录旧 `OnReloadCaptureDevice`；返回的是 OpenCV 后端名而非设备名） */
async function reloadCameras(): Promise<void> {
  if (!requireBridge("native")) return;
  try {
    const result = await hostApi.camera.devices();
    cameras.value = result.devices ?? [];
    if (cameras.value.length === 0) {
      ElNotification.warning({
        title: t(BARCODE_MESSAGE_KEYS.tipTitle),
        message: t(BARCODE_MESSAGE_KEYS.noCameraFound),
      });
    } else if (cameraIndex.value >= cameras.value.length) {
      cameraIndex.value = 0;
    }
  } catch (cause: unknown) {
    notify(cause, "pages.qrCode.action.reloadCamera");
  }
}

/** 开 / 关摄像头（转录旧 `OnToggleCapture`） */
async function toggleCamera(): Promise<void> {
  if (cameraRunning.value) {
    await stopCamera();
    return;
  }

  // 下拉框没选时 index 为 -1
  if (cameraIndex.value < 0) {
    ElNotification.warning({
      title: t(BARCODE_MESSAGE_KEYS.errorTitle),
      message: t(BARCODE_MESSAGE_KEYS.noCameraSelected),
    });
    return;
  }

  if (!requireBridge("native")) return;

  try {
    await hostApi.camera.start(cameraIndex.value);
    cameraRunning.value = true;
  } catch (cause: unknown) {
    const code =
      cause instanceof Error && "code" in cause
        ? String((cause as { code?: string }).code)
        : "";
    if (code === "CameraUnavailable") {
      ElNotification.error({
        title: t(BARCODE_MESSAGE_KEYS.cameraOpenFailedTitle),
        message: t(BARCODE_MESSAGE_KEYS.cameraOpenFailed),
      });
      return;
    }

    notify(cause, "pages.qrCode.action.openCamera");
  }
}

/** 停止摄像头。 */
async function stopCamera(): Promise<void> {
  try {
    await hostApi.camera.stop();
  } catch {
    // 关不掉就当关掉了；页面卸载时宿主侧还会兜底
  } finally {
    cameraRunning.value = false;
    camFrame.value = null;
  }
}

/** 响应摄像头帧事件。 */
function onCameraFrame(payload: BarcodeCameraFramePayload): void {
  camFrame.value = `data:image/jpeg;base64,${payload.base64}`;
}

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                    */
/* -------------------------------------------------------------------------- */

watch(activeTab, async (tab, previous) => {
  // 切到识别页签时先刷新摄像头
  if (tab === "az" && previous !== "az") {
    await reloadCameras();
  }
  // 🔴 资源收尾：离开识别页签就停采集，
  // 不然摄像头会一直亮着、帧还在往一个看不见的预览区推
  if (previous === "az" && tab !== "az" && cameraRunning.value) {
    await stopCamera();
  }
  await loadRows();
});

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    unsubscribeFrame = onHostEvent<BarcodeCameraFramePayload>(
      HostMessageNames.BarcodeCameraFrame,
      onCameraFrame,
    );

    try {
      const catalog = await hostApi.barcode.formats();
      formats.value = catalog.formats;
      errorLevels.value = catalog.errorLevels;
    } catch (cause: unknown) {
      notify(cause, "pages.qrCode.action.loadFormats");
    }

    await loadRows();
  } finally {
    markLoaded()
  }
});

onBeforeUnmount(async () => {
  unsubscribeFrame?.();
  unsubscribeFrame = null;
  if (cameraRunning.value) await stopCamera();
});

/* 模板用的只读别名 */
const barContent = computed({
  get: () => barModel.value.content,
  set: (value: string) => {
    barModel.value.content = value;
    // 旧 `NumberValidationRule`：非法输入不落源（binding 不更新）。
    // 这里改为「始终更新模型、但标红并阻断生成」—— 避免
    // 「输入 1a2 点生成，实际编码的是上一次合法内容」这种反直觉行为
    contentInvalid.value = numberValidationError(value) !== null;
  },
});
const qrContent = computed({
  get: () => qrModel.value.content,
  set: (value: string) => {
    qrModel.value.content = value;
  },
});

/** 颜色选择器的 v-model（Element Plus 输出 → `#AARRGGBB`） */
function bindColor(model: BarcodeModel, key: "foreground" | "background") {
  return computed({
    get: () => model[key],
    set: (value: string | null) => {
      model[key] = pickerColorToArgb(value, model[key]);
    },
  });
}
const qrForeground = bindColor(qrModel.value, "foreground");
const qrBackground = bindColor(qrModel.value, "background");
</script>

<template>
  <div
    v-loading="pageLoading"
    class="qrcode-page"
    @click="closeContextMenu"
    @contextmenu="closeContextMenu"
  >
    <!-- 浏览器里单跑 dev server 时的提示（本页没有纯前端兜底） -->
    <el-alert
      v-if="!nativeBridgeAvailable || !fileBridgeAvailable"
      class="bridge-alert"
      type="warning"
      show-icon
      :closable="false"
      :title="t('pages.qrCode.bridgeTitle')"
      :description="
        !nativeBridgeAvailable
          ? t('pages.qrCode.bridgeDescNative')
          : t('pages.qrCode.bridgeDescFile')
      "
    />

    <el-tabs v-model="activeTab" class="qrcode-tabs" type="border-card">
      <!-- ══════════════════════════ 生成(条形码) ══════════════════════════ -->
      <el-tab-pane :label="t(BARCODE_TAB_LABEL_KEYS[0])" name="bar" lazy>
        <div class="encode-grid">
          <el-card
            shadow="never"
            class="params"
            :header="t('pages.qrCode.paramsTitleBar')"
          >
            <div class="param-grid">
              <span class="param-label">{{
                t("pages.qrCode.labelFormat")
              }}</span>
              <el-select
                v-model="barModel.barcodeType"
                class="param-input"
                filterable
              >
                <el-option
                  v-for="item in formats"
                  :key="item"
                  :value="item"
                  :label="item"
                />
              </el-select>
              <span class="param-label">{{
                t("pages.qrCode.labelWidth")
              }}</span>
              <el-input-number
                v-model="barModel.width"
                class="param-input"
                :min="100"
                :step="1"
              />
              <span class="param-label">{{
                t("pages.qrCode.labelHeight")
              }}</span>
              <el-input-number
                v-model="barModel.height"
                class="param-input"
                :min="20"
                :step="1"
              />
              <span class="param-label">{{
                t("pages.qrCode.labelMargin")
              }}</span>
              <el-input-number
                v-model="barModel.margin"
                class="param-input"
                :min="0"
                :step="1"
              />
            </div>

            <el-tooltip
              :content="t(BARCODE_MESSAGE_KEYS.numericOnly)"
              :disabled="!contentInvalid"
              placement="top"
            >
              <el-input
                v-model="barContent"
                class="content-input"
                :class="{ 'content-invalid': contentInvalid }"
                :placeholder="t('pages.qrCode.placeholderContent')"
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
                :alt="t('pages.qrCode.altBar')"
                v-on="barDrag.handlers"
              />
              <span v-else class="preview-empty">{{
                t("pages.qrCode.previewEmpty")
              }}</span>
            </div>

            <div class="preview-actions">
              <el-button type="primary" @click="encode('bar')">{{
                t("pages.qrCode.btnEncodeBar")
              }}</el-button>
              <el-button type="success" :icon="DocumentChecked" @click="saveImage('bar')">{{
                t("pages.qrCode.btnSave")
              }}</el-button>
            </div>
          </div>

          <el-card
            shadow="never"
            class="history"
            :header="t('pages.qrCode.historyTitle')"
            @contextmenu.stop.prevent="openContextMenu"
          >
            <el-table
              :data="rows"
              size="small"
              height="100%"
              highlight-current-row
              :empty-text="t('pages.qrCode.historyEmpty')"
              @row-click="onRowClick"
            >
              <el-table-column
                :label="t('pages.qrCode.colBarcode')"
                width="170"
              >
                <template #default="{ row }">
                  <img
                    v-if="thumbs[row.id]"
                    class="row-thumb"
                    :src="thumbs[row.id]"
                    alt=""
                  />
                  <span v-else class="row-thumb-empty">—</span>
                </template>
              </el-table-column>
              <el-table-column
                prop="content"
                :label="t('pages.qrCode.colContent')"
                min-width="140"
                show-overflow-tooltip
              />
              <el-table-column
                prop="width"
                :label="t('pages.qrCode.labelWidth')"
                width="70"
              />
              <el-table-column
                prop="height"
                :label="t('pages.qrCode.labelHeight')"
                width="70"
              />
              <el-table-column
                prop="barcodeType"
                :label="t('pages.qrCode.colType')"
                width="110"
              />
              <el-table-column
                prop="margin"
                :label="t('pages.qrCode.labelMargin')"
                width="60"
              />
              <el-table-column
                prop="background"
                :label="t('pages.qrCode.colBackground')"
                width="100"
              />
              <el-table-column
                prop="foreground"
                :label="t('pages.qrCode.colForeground')"
                width="100"
              />
            </el-table>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ══════════════════════════ 生成(二维码) ══════════════════════════ -->
      <el-tab-pane :label="t(BARCODE_TAB_LABEL_KEYS[1])" name="qr" lazy>
        <div class="encode-grid">
          <el-card
            shadow="never"
            class="params"
            :header="t('pages.qrCode.paramsTitleQr')"
          >
            <div class="param-grid">
              <span class="param-label">{{
                t("pages.qrCode.labelWidth")
              }}</span>
              <el-input-number
                v-model="qrModel.width"
                class="param-input"
                :min="100"
                :step="1"
              />
              <span class="param-label">{{
                t("pages.qrCode.labelHeight")
              }}</span>
              <el-input-number
                v-model="qrModel.height"
                class="param-input"
                :min="20"
                :step="1"
              />
              <span class="param-label">{{
                t("pages.qrCode.labelMargin")
              }}</span>
              <el-input-number
                v-model="qrModel.margin"
                class="param-input"
                :min="0"
                :step="1"
              />
              <span class="param-label">{{
                t("pages.qrCode.labelErrorLevel")
              }}</span>
              <el-select
                v-model="qrModel.errorLevel"
                class="param-input"
                clearable
              >
                <el-option
                  v-for="level in errorLevels"
                  :key="level"
                  :value="level"
                  :label="level"
                />
              </el-select>
              <span class="param-label">{{
                t("pages.qrCode.labelForeground")
              }}</span>
              <el-color-picker
                v-model="qrForeground"
                show-alpha
                color-format="rgb"
              />
              <span class="param-label">{{
                t("pages.qrCode.labelBackground")
              }}</span>
              <el-color-picker
                v-model="qrBackground"
                show-alpha
                color-format="rgb"
              />
            </div>

            <div class="logo-row">
              <el-button :icon="Picture" @click="uploadLogo">{{
                t("pages.qrCode.btnUploadLogo")
              }}</el-button>
              <div class="logo-preview">
                <img
                  v-if="logoPreview"
                  :src="logoPreview"
                  :alt="t('pages.qrCode.altLogo')"
                />
                <span v-else>{{ t("pages.qrCode.noLogo") }}</span>
              </div>
            </div>

            <el-input
              v-model="qrContent"
              class="content-input"
              :placeholder="t('pages.qrCode.placeholderContent')"
            />
          </el-card>

          <div class="preview-side">
            <div ref="qrCanvasEl" class="preview-canvas">
              <img
                v-if="qrModel.imgSource"
                ref="qrPreviewEl"
                class="preview-image"
                :style="qrDrag.style.value"
                :src="imageDataUrl(qrModel.imgSource)"
                :alt="t('pages.qrCode.altQr')"
                v-on="qrDrag.handlers"
              />
              <span v-else class="preview-empty">{{
                t("pages.qrCode.previewEmpty")
              }}</span>
            </div>

            <div class="preview-actions">
              <el-button type="primary" @click="encode('qr')">{{
                t("pages.qrCode.btnEncodeQr")
              }}</el-button>
              <el-button type="success" :icon="DocumentChecked" @click="saveImage('qr')">{{
                t("pages.qrCode.btnSave")
              }}</el-button>
            </div>
          </div>

          <el-card
            shadow="never"
            class="history"
            :header="t('pages.qrCode.historyTitle')"
            @contextmenu.stop.prevent="openContextMenu"
          >
            <el-table
              :data="rows"
              size="small"
              height="100%"
              highlight-current-row
              :empty-text="t('pages.qrCode.historyEmpty')"
              @row-click="onRowClick"
            >
              <el-table-column :label="t('pages.qrCode.colQrcode')" width="170">
                <template #default="{ row }">
                  <img
                    v-if="thumbs[row.id]"
                    class="row-thumb"
                    :src="thumbs[row.id]"
                    alt=""
                  />
                  <span v-else class="row-thumb-empty">—</span>
                </template>
              </el-table-column>
              <el-table-column
                prop="content"
                :label="t('pages.qrCode.colContent')"
                min-width="140"
                show-overflow-tooltip
              />
              <el-table-column
                prop="width"
                :label="t('pages.qrCode.labelWidth')"
                width="70"
              />
              <el-table-column
                prop="height"
                :label="t('pages.qrCode.labelHeight')"
                width="70"
              />
              <el-table-column
                prop="barcodeType"
                :label="t('pages.qrCode.colType')"
                width="110"
              />
              <el-table-column
                prop="margin"
                :label="t('pages.qrCode.labelMargin')"
                width="60"
              />
              <el-table-column
                prop="background"
                :label="t('pages.qrCode.colBackground')"
                width="100"
              />
              <el-table-column
                prop="foreground"
                :label="t('pages.qrCode.colForeground')"
                width="100"
              />
            </el-table>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ══════════════════════════ 识别(条形码/二维码) ══════════════════════════ -->
      <el-tab-pane :label="t(BARCODE_TAB_LABEL_KEYS[2])" name="az" lazy>
        <div class="decode-grid">
          <div class="decode-left">
            <el-card
              shadow="never"
              :header="t('pages.qrCode.cameraTitle')"
              class="camera-card"
            >
              <div class="camera-row">
                <el-select
                  v-model="cameraIndex"
                  class="camera-select"
                  :placeholder="t('pages.qrCode.cameraPlaceholder')"
                  :disabled="cameras.length === 0"
                >
                  <el-option
                    v-for="(name, index) in cameras"
                    :key="index"
                    :value="index"
                    :label="name"
                  />
                </el-select>
                <el-button :icon="Refresh" @click="reloadCameras">{{
                  t("pages.qrCode.btnReloadCamera")
                }}</el-button>
                <el-button
                  :type="cameraRunning ? 'danger' : 'success'"
                  :icon="VideoCamera"
                  @click="toggleCamera"
                >
                  {{
                    cameraRunning
                      ? t("pages.qrCode.btnCloseCamera")
                      : t("pages.qrCode.btnOpenCamera")
                  }}
                </el-button>
              </div>
            </el-card>

            <el-card
              shadow="never"
              :header="t('pages.qrCode.cameraPreviewTitle')"
              class="camera-preview"
            >
              <img
                v-if="camFrame"
                :src="camFrame"
                class="cam-frame"
                :alt="t('pages.qrCode.altCameraFrame')"
              />
              <span v-else class="preview-empty">{{
                t("pages.qrCode.cameraOff")
              }}</span>
            </el-card>
          </div>

          <div class="decode-right">
            <el-card
              shadow="never"
              :header="t('pages.qrCode.decodeTitle')"
              class="decode-card"
            >
              <div class="camera-row">
                <el-input
                  :model-value="azModel.picUrl"
                  readonly
                  :placeholder="t('pages.qrCode.placeholderNoImage')"
                />
                <el-button type="primary" @click="decode">{{
                  t("pages.qrCode.btnDecode")
                }}</el-button>
                <!-- 载入图片是解析的前置步骤（次操作）：降为描边，避免与「解析」抢视觉 -->
                <el-button type="primary" plain @click="loadDecodeImage">{{
                  t("pages.qrCode.btnLoadImage")
                }}</el-button>
              </div>
            </el-card>

            <div class="decode-image">
              <img
                v-if="azModel.imgSource"
                :src="imageDataUrl(azModel.imgSource)"
                :alt="t('pages.qrCode.altPendingImage')"
              />
              <span v-else class="preview-empty">{{
                t("pages.qrCode.imageEmpty")
              }}</span>
            </div>

            <el-card
              shadow="never"
              :header="t('pages.qrCode.placeholderResult')"
              class="result-card"
            >
              <div class="result-row">
                <span class="param-label">{{
                  t("pages.qrCode.labelCodeType")
                }}</span>
                <span class="result-format">{{ azModel.barcodeType }}</span>
              </div>
              <el-input
                :model-value="azModel.content"
                type="textarea"
                :rows="3"
                readonly
                :placeholder="t('pages.qrCode.placeholderResult')"
              />
            </el-card>
          </div>

          <el-card
            shadow="never"
            class="history"
            :header="t('pages.qrCode.historyTitle')"
            @contextmenu.stop.prevent="openContextMenu"
          >
            <el-table
              :data="rows"
              size="small"
              height="100%"
              highlight-current-row
              :empty-text="t('pages.qrCode.historyEmpty')"
              @row-click="onRowClick"
            >
              <el-table-column
                :label="t('pages.qrCode.colDecoded')"
                width="170"
              >
                <template #default="{ row }">
                  <img
                    v-if="thumbs[row.id]"
                    class="row-thumb"
                    :src="thumbs[row.id]"
                    alt=""
                  />
                  <span v-else class="row-thumb-empty">—</span>
                </template>
              </el-table-column>
              <el-table-column
                prop="content"
                :label="t('pages.qrCode.colDecodedContent')"
                min-width="180"
                show-overflow-tooltip
              />
              <el-table-column
                prop="barcodeType"
                :label="t('pages.qrCode.colDecodedType')"
                width="130"
              />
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
          <span>{{ t("pages.qrCode.menuDelete") }}</span>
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  background-position:
    0 0,
    0 10px,
    10px -10px,
    -10px 0;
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
  font-size: var(--yd-font-xs);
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
  background-position:
    0 0,
    0 10px,
    10px -10px,
    -10px 0;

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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  cursor: pointer;

  &:hover {
    background: var(--el-fill-color-light);
    color: var(--el-color-primary);
  }
}
</style>

<style lang="scss">
/* 右键菜单 teleport 到 body —— 与 ColorPickerView 保持同一处理 */
.ctx-menu {
  color: var(--el-text-color-primary);
}
</style>

