<script setup lang="ts">
/**
 * 鼠标键盘录制
 * ----------------------------------------------------------------------------
 * 页面定位：全局录制鼠标 / 键盘操作生成脚本 → 存库 → 可按脚本回放（可倒计时 / 循环），
 * 支持「开始 / 停止」两个页面级快捷键。
 *
 * ## 职责划分（按本工程搬运判据）
 * - **宿主**：全局低层钩子（`WH_MOUSE_LL` / `WH_KEYBOARD_LL`）装/卸、事件捕获、
 *   `SendInput` 回放、窗口最小化 —— 全是浏览器沙箱之外的能力。
 * - **前端（本文件）**：脚本列表的增删改查（走 `Mock_Acttion` 表的泛型 CRUD）、
 *   编辑态、快捷键对话框、所有"友情提示"文案。
 *
 * ## 页面级快捷键（对应 `Keyboard_Info` 表）
 * 快捷键比对依赖宿主侧的全局键盘钩子，
 * 所以这里复用概览页那套「宿主 `HomeDescribeShortcut` 做键名换算与校验」的基础设施
 * （键名/文本/有效性只在宿主算，避免两份实现漂移）。
 *
 * 🔴 **两处有意保留的语义**：
 * 1. 「循环执行」「倒计时」两个复选框只当输入框的启用开关；
 *    `loopEnabled` / `delayEnabled` 只做 UI 开关，
 *    它们的布尔值明确放在前端状态里。
 * 2. 快捷键种子写入发生在页面初始化时（首次进页面即写库）。
 *
 * ## 页面卸载
 * 🔴 组件是**每次路由切换重建**的（无 `<keep-alive>`），而录制会话是宿主级单例。
 * 卸载时必须 `mouseKeyReset()` 把钩子摘掉、窗口还原 —— 否则用户离开页面后
 * 低层钩子仍在偷偷记录他的一切键盘输入。
 */

import { computed, onMounted, onUnmounted, ref } from "vue";
import { ElMessage } from "element-plus";

import { hostApi, isDomainAvailable } from "@/api/host";
import { onHostEvent, formatHostError } from "@/api/bridge";
import { APP_TABLES, describeDataError } from "@/api/appData";
import {
  HostMessageNames,
  type MouseKeyDonePayload,
  type MouseKeyHotkeyPayload,
  type MouseKeyProgressPayload,
} from "@/api/messages";
import ShortcutKeys from "@/components/ShortcutKeys.vue";
import type { HomeShortcutDescription, ShortcutKeyPress } from "@/types/host";
import {
  countActionableLines,
  formatRemainingSeconds,
  previewScript,
} from "@/utils/mouseKey";
import { useI18n } from "vue-i18n";
import { Delete, DocumentChecked, Plus, Refresh, RefreshLeft, VideoPause } from '@element-plus/icons-vue';

const { t, te } = useI18n();
defineOptions({ name: "management-mouse-key" });

const nativeBridgeAvailable = isDomainAvailable("native");

/* -------------------------------------------------------------------------- */
/* 数据模型                                                                     */
/* -------------------------------------------------------------------------- */

/**
 * 脚本行（对应宿主 `Mock_Acttion` 表）。
 *
 * 🔴 `Id` 是自增主键：插入后宿主会**回读真实行**，所以新增保存后必须用返回值刷新列表，
 * 不能拿本地对象里的 `id` 当准（那是 0）。
 */
interface MockActionRow {
  id: number;
  actionName: string;
  currentScript: string;
  startTime: number;
  count: number;
}

/** 页面快捷键行（`Keyboard_Info` 表的三元定位：PageType + ActionType + KeyType）。 */
interface KeyboardRow {
  id: number;
  value: string;
  defaultValue: string;
  pageTitle: string;
  pageType: string;
  actionType: string;
  isSystem: boolean;
  status: boolean;
  keyType: number;
}

/** 本页在 `Keyboard_Info` 里的页面标识。 */
const PAGE_TYPE = "MouseKeyPage";

/** 快捷键归属类型：`Page`（旧 `ShortcutKeyTypeEnum.Page`）。 */
const KEY_TYPE_PAGE = 0;

/* -------------------------------------------------------------------------- */
/* 状态                                                                         */
/* -------------------------------------------------------------------------- */

/** 脚本列表（旧 `Items`）。 */
const items = ref<MockActionRow[]>([]);

/** 当前编辑的脚本（旧 `SelectedItem`，是 `Items` 里那条的**拷贝**）。 */
const selectedItem = ref<MockActionRow | null>(null);

/** 列表里选中的主键（-1 = 未选中）。 */
const selectedId = ref(-1);

/** 录制中（旧 `IsStart`）。 */
const isStart = ref(false);

/** 回放中（旧 `IsRun`）。 */
const isRun = ref(false);

/** 剩余倒计时秒（旧 `LoopDown`）。 */
const loopDown = ref(0);

/** 当前第几轮（回推事件里有）。 */
const currentLoop = ref(0);

/** 录制选项（旧 `RecordKeyboard` / `RecordMouse` / `HideWin`）。 */
const recordKeyboard = ref(true);
const recordMouse = ref(true);
const hideWin = ref(true);

/**
 * 「循环执行」「倒计时」两个复选框。
 *
 * 两个复选框只当各自输入框的 `IsEnabled` 开关
 * —— 保留该语义（见文件头差异说明）。
 */
const loopEnabled = ref(false);
const delayEnabled = ref(false);

const loading = ref(false);

/* -------------------------------------------------------------------------- */
/* 快捷键                                                                       */
/* -------------------------------------------------------------------------- */

/** 开始 / 停止快捷键的**原始 JSON 文本**（`HotkeyCode` 的序列化形态）。 */
const startShortcutJson = ref("");
const stopShortcutJson = ref("");

/** 对话框状态。 */
const shortcutDialogVisible = ref(false);
const shortcutTarget = ref<"start" | "stop">("start");
const shortcutDescription = ref<HomeShortcutDescription | null>(null);
const shortcutPress = ref<ShortcutKeyPress | null>(null);
const shortcutSaving = ref(false);

/** 旧 `ShortcutControl.OnKeyboardPressed` 的「无效快捷键」条件。 */
const shortcutInvalid = computed(() => {
  const desc = shortcutDescription.value;
  if (!desc) {
    return false;
  }
  // 🔴 系统保留组合单独提示「被系统占用」，不再混进笼统的「无效快捷键」
  if (desc.systemReserved) {
    return false;
  }
  return desc.hasMainKey && !desc.accessible && !desc.valid;
});

/**
 * 系统占用原因文案。
 *
 * 🔴 原因清单放在 `pages.common.shortcutReserved` —— 与概览页共用同一份，
 *    两边的宿主判定本来就是同一个（`HotkeyCode.GetSystemReservedReason`）。
 */
const shortcutReservedReason = computed(() => {
  const key = shortcutDescription.value?.reservedKey;
  if (!key) {
    return "";
  }

  const path = `pages.common.shortcutReserved.reasons.${key}`;
  const text = t(path);

  return text === path ? t("pages.common.shortcutReserved.fallback") : text;
});

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                     */
/* -------------------------------------------------------------------------- */

const disposers: Array<() => void> = [];

onMounted(async () => {
  disposers.push(
    onHostEvent<MouseKeyProgressPayload>(
      HostMessageNames.MouseKeyProgress,
      onProgress,
    ),
    onHostEvent<MouseKeyDonePayload>(HostMessageNames.MouseKeyDone, onPlayDone),
    onHostEvent<MouseKeyHotkeyPayload>(
      HostMessageNames.MouseKeyHotkey,
      onMouseKeyHotkey,
    ),
  );

  // 会话是宿主级单例，页面却是重建的 —— 先对齐真实状态，免得界面显示t('pages.mouseKey.idle')而实际在录
  await syncSessionState();
  await loadItems();
  await loadShortcuts();
  await refreshShortcutTexts();
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();

  // 🔴 必须收干净：钩子留着会继续记录用户的一切键盘输入，窗口也可能停在最小化态
  if (nativeBridgeAvailable) {
    void hostApi.native.mouseKeyReset().catch(() => {});
  }
});

/** 同步会话状态。 */
async function syncSessionState(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    const state = await hostApi.native.mouseKeyState();
    isStart.value = state.recording;
    isRun.value = state.playing;
  } catch {
    // 状态对齐是增强，失败不打断页面
  }
}

/* -------------------------------------------------------------------------- */
/* 脚本列表（旧 `Init` / `OnListBoxChanged` / `OnResetBtn`）                     */
/* -------------------------------------------------------------------------- */

async function loadItems(): Promise<void> {
  loading.value = true;
  try {
    const rows = await hostApi.data.list<MockActionRow>(APP_TABLES.mockAction);
    // 无 ORDER BY 时不保证顺序，但实践中按主键序返回。
    // 这里显式按 Id 排，让"新加的排最后"成为确定行为。
    items.value = [...rows].sort((a, b) => a.id - b.id);
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t("pages.mouseKey.loadScripts")));
  } finally {
    loading.value = false;
  }
}

/**
 * 选中一行（旧 `OnListBoxChanged`）。
 *
 * 选中项**拷贝**成可编辑对象，改动不直接落到列表里 —— 保存才回写。
 * `selectedItem` 始终是副本。
 */
function onSelectRow(row: MockActionRow): void {
  selectedId.value = row.id;
  selectedItem.value = {
    id: row.id,
    actionName: row.actionName,
    currentScript: row.currentScript,
    startTime: row.startTime,
    count: row.count,
  };
}

/** 响应重置事件。 */
async function onReset(): Promise<void> {
  selectedItem.value = null;
  selectedId.value = -1;
  await loadItems();
}

/* -------------------------------------------------------------------------- */
/* 保存 / 删除（旧 `OnSaveBtn` / `OnDeleteBtn`）                                 */
/* -------------------------------------------------------------------------- */

/**
 * 保存（旧 `OnSaveBtn`）。
 *
 * 三条校验的文案**逐字照抄**（标题都是"友情提示"）：
 * 无选中 → t('pages.mouseKey.nothingToSave')；脚本为空 → 同一个文案；
 * 名称为空 → t('pages.mouseKey.emptyName')。
 */
async function onSave(): Promise<void> {
  const item = selectedItem.value;
  if (item === null) {
    ElMessage.warning({
      message: t("pages.mouseKey.nothingToSave"),
      grouping: true,
    });
    return;
  }

  if (item.currentScript.trim().length === 0) {
    ElMessage.warning({
      message: t("pages.mouseKey.nothingToSave"),
      grouping: true,
    });
    return;
  }

  if (item.actionName.trim().length === 0) {
    ElMessage.warning({
      message: t("pages.mouseKey.emptyName"),
      grouping: true,
    });
    return;
  }

  const payload = {
    actionName: item.actionName,
    currentScript: item.currentScript,
    startTime: item.startTime,
    count: item.count,
  };

  try {
    if (item.id > 0) {
      // 主键从 `row.id` 取
      await hostApi.data.update(APP_TABLES.mockAction, {
        ...payload,
        id: item.id,
      });
    } else {
      // 🔴 自增主键必须回读真实行，
      // 本地对象上的 0 不是主键
      await hostApi.data.insert(APP_TABLES.mockAction, payload);
    }

    await onReset();
    ElMessage.success({ message: t("pages.mouseKey.saveOk"), grouping: true });
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t("pages.mouseKey.saveScript")));
  }
}

/** 响应删除事件。 */
async function onDelete(): Promise<void> {
  const item = selectedItem.value;
  if (item === null) {
    ElMessage.warning({
      message: t("pages.mouseKey.selectRowFirst"),
      grouping: true,
    });
    return;
  }

  try {
    const removed = await hostApi.data.remove(APP_TABLES.mockAction, item.id);
    if (removed > 0) {
      await onReset();
      ElMessage.success({
        message: t("pages.mouseKey.deleteOk"),
        grouping: true,
      });
      return;
    }

    ElMessage.error({
      message: t("pages.mouseKey.deleteFailed"),
      grouping: true,
    });
  } catch (cause: unknown) {
    ElMessage.error({
      message: describeDataError(cause, t("pages.mouseKey.deleteFailed")),
      grouping: true,
    });
  }
}

/** 响应创建 New 事件。 */
async function onCreateNew(): Promise<void> {
  selectedId.value = -1;
  selectedItem.value = {
    id: 0,
    actionName: "",
    currentScript: "",
    startTime: 0,
    count: 1,
  };
}

/* -------------------------------------------------------------------------- */
/* 录制（旧 `OnStartBtn`）                                                      */
/* -------------------------------------------------------------------------- */

/**
 * 开始 / 停止录制。
 *
 * 开始时清空编辑区，脚本往里攒；
 * 停止时把攒好的脚本留在编辑区，等用户命名后保存。
 */
async function onToggleRecord(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.mouseKey.bridgeNeededRecord"));
    return;
  }

  if (isStart.value) {
    await stopRecord();
    return;
  }

  // 开始：清空编辑区（旧 379 行 `SelectedItem = new ObMockActtion()`）
  await onCreateNew();

  try {
    await hostApi.native.startMouseKeyRecord(
      recordKeyboard.value,
      recordMouse.value,
      hideWin.value,
    );
    isStart.value = true;
    ElMessage.success({
      message: t("pages.mouseKey.recordingStarted"),
      grouping: true,
    });
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
  }
}

/** 停止记录。 */
async function stopRecord(): Promise<void> {
  try {
    const result = await hostApi.native.stopMouseKeyRecord(hideWin.value);
    isStart.value = false;

    if (selectedItem.value !== null) {
      selectedItem.value.currentScript = result.script;
    }

    if (result.script.trim().length === 0) {
      ElMessage.warning({
        message: t("pages.mouseKey.nothingRecorded"),
        grouping: true,
      });
    }
  } catch (cause: unknown) {
    isStart.value = false;
    ElMessage.error(t("pages.mouseKey.stopFailed", { p0: messageOf(cause) }));
  }
}

/**
 * 宿主回推：录制「开始/停止」全局热键命中（`mousekey.hotkey`）。
 *
 * 🔴 与旧 `Hook_KeyboardPressed` 对齐：start 与 stop **都**走同一个 toggle ——
 * 按「开始」键开始录制，录制中再按「开始」或「停止」都停止。
 * 之所以放这里而不是在宿主直接开录：录制会话的状态机、窗口隐藏、脚本攒取
 * 全部由页面里的 `onToggleRecord` 编排，宿主只负责"把按键翻成动作回推过来"。
 */
function onMouseKeyHotkey(payload: MouseKeyHotkeyPayload): void {
  // 🔴 start / stop 两个键都走同一个 toggle，故 action 不影响分支；
  //    保留参数是为将来可能需要区分（如"停止键在未录制时不动作"）。这里显式标记消费。
  void payload;

  // 录制/回放都由同一个入口编排；回放中不响应录制快捷键，避免状态打架
  if (isRun.value) {
    return;
  }

  void onToggleRecord();
}

/* -------------------------------------------------------------------------- */
/* 回放（旧 `OnRun`）                                                           */
/* -------------------------------------------------------------------------- */

/**
 * 执行 / 停止（旧 `OnRun`）。
 *
 * 未选中时提示t('pages.mouseKey.selectRowFirst')；已在跑则再次点击 = 取消。
 */
async function onToggleRun(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.mouseKey.bridgeNeededReplay"));
    return;
  }

  if (isRun.value) {
    await hostApi.native.cancelMouseKeyPlayback().catch(() => {});
    // 🔴 取消**不会**回 `mousekey.done`，界面自己收状态
    isRun.value = false;
    loopDown.value = 0;
    currentLoop.value = 0;
    return;
  }

  const item = selectedItem.value;
  if (item === null) {
    ElMessage.warning({
      message: t("pages.mouseKey.selectRowFirst"),
      grouping: true,
    });
    return;
  }

  if (item.currentScript.trim().length === 0) {
    ElMessage.warning({
      message: t("pages.mouseKey.nothingToRun"),
      grouping: true,
    });
    return;
  }

  const count = loopEnabled.value ? Math.max(1, item.count) : 1;
  const startTime = delayEnabled.value ? Math.max(0, item.startTime) : 0;

  try {
    await hostApi.native.playMouseKeyScript(
      item.currentScript,
      count,
      startTime,
    );
    isRun.value = true;
    loopDown.value = startTime;
    currentLoop.value = 0;
  } catch (cause: unknown) {
    ElMessage.error(t("pages.mouseKey.execFailed", { p0: messageOf(cause) }));
  }
}

/** 响应进度事件。 */
function onProgress(payload: MouseKeyProgressPayload): void {
  loopDown.value = payload.remainSeconds;
  // 倒计时阶段 loop=0，正式回放阶段才带上轮次
  currentLoop.value = payload.loop;

  // 兜底：宿主在跑但界面还没进入t('pages.mouseKey.executing')（例如页面刚重建）
  if (!isRun.value) {
    isRun.value = true;
  }
}

/** 响应播放 Done 事件。 */
function onPlayDone(payload: MouseKeyDonePayload): void {
  isRun.value = false;
  loopDown.value = 0;
  currentLoop.value = 0;

  if (payload.ok) {
    ElMessage.success({
      message: t("pages.mouseKey.execDone"),
      grouping: true,
    });
    return;
  }

  ElMessage.error({
    message: t("pages.mouseKey.execFailed", {
      p0: payload.message ?? t("pages.mouseKey.unknownReason"),
    }),
    grouping: true,
  });
}

/* -------------------------------------------------------------------------- */
/* 快捷键（旧 `InitKeyboard` / `UpdateableData`）                                */
/* -------------------------------------------------------------------------- */

/**
 * 默认快捷键。
 *
 * 默认键使用真正的虚拟键码：`VK_OEM_MINUS(0xBD=189)` = `-` 键、`VK_OEM_PLUS(0xBB=187)` = `=` 键，
 * 即 Win+Alt+`-` 开始、Win+Alt+`=` 停止 —— 普通字符键，不撞系统保留键，RegisterHotKey 可注册。
 */
const DEFAULT_START_SHORTCUT = {
  win: true,
  ctrl: false,
  alt: true,
  shift: false,
  code: 189,
  key: "",
};
const DEFAULT_STOP_SHORTCUT = {
  win: true,
  ctrl: false,
  alt: true,
  shift: false,
  code: 187,
  key: "",
};

/**
 * 载入页面快捷键（旧 `InitKeyboard`）。
 *
 * 🔴 首次进页面若库里没有记录，就写入两条默认值；
 * 若改成"只读不写"，用户第一次改快捷键时会查不到行而静默失败。
 */
async function loadShortcuts(): Promise<void> {
  try {
    const rows = await hostApi.data.list<KeyboardRow>(APP_TABLES.keyboardInfo);
    const mine = rows.filter(
      (row) =>
        row.pageType === PAGE_TYPE &&
        row.keyType === KEY_TYPE_PAGE &&
        row.status,
    );

    if (mine.length === 0) {
      // 首次进入：播种默认值
      await hostApi.data.insert(APP_TABLES.keyboardInfo, {
        value: JSON.stringify(DEFAULT_START_SHORTCUT),
        defaultValue: JSON.stringify(DEFAULT_START_SHORTCUT),
        pageTitle: t("pages.mouseKey.mouseKeyRecord"),
        pageType: PAGE_TYPE,
        actionType: "start",
        isSystem: true,
        status: true,
        keyType: KEY_TYPE_PAGE,
      });
      await hostApi.data.insert(APP_TABLES.keyboardInfo, {
        value: JSON.stringify(DEFAULT_STOP_SHORTCUT),
        defaultValue: JSON.stringify(DEFAULT_STOP_SHORTCUT),
        pageTitle: t("pages.mouseKey.mouseKeyRecord"),
        pageType: PAGE_TYPE,
        actionType: "stop",
        isSystem: true,
        status: true,
        keyType: KEY_TYPE_PAGE,
      });

      startShortcutJson.value = JSON.stringify(DEFAULT_START_SHORTCUT);
      stopShortcutJson.value = JSON.stringify(DEFAULT_STOP_SHORTCUT);
      void rebuildHotkeys();
      return;
    }

    // 按 ActionType 精确取 start / stop
    const start = mine.find((row) => row.actionType === "start") ?? mine[0];
    const stop =
      mine.find((row) => row.actionType === "stop") ?? mine[mine.length - 1];

    startShortcutJson.value = start?.value ?? "";
    stopShortcutJson.value = stop?.value ?? "";

    // 载入后也要重建：启动时库里可能还没数据，宿主没注册上，这里补一次
    void rebuildHotkeys();
  } catch (cause: unknown) {
    // 快捷键是增强功能：库不可用不该让整个页面报错
    console.warn(t("pages.mouseKey.loadHotkeyFailed"), cause);
  }
}

/**
 * 让宿主重读 `Keyboard_Info` 重建全局热键注册。
 *
 * 🔴 静默失败：快捷键是增强功能，注册不上只是"按组合键没反应"，不该弹错打断页面。
 * 被占用等**需要用户知道**的情况由 `saveShortcut` 里单独提示，这里只负责补注册。
 */
async function rebuildHotkeys(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    await hostApi.native.refreshMouseKeyHotkeys();
  } catch {
    // 宿主未就绪 / 数据库未配置等，静默
  }
}

/** 打开快捷键对话框。 */
function openShortcutDialog(target: "start" | "stop"): void {
  shortcutTarget.value = target;
  shortcutPress.value = null;
  shortcutDescription.value = null;
  shortcutDialogVisible.value = true;

  // 打开时以库里已保存的那组为初始态（旧 `ShortcutDialog_Opened`）
  void describeShortcut(
    target === "start" ? startShortcutJson.value : stopShortcutJson.value,
  );
  window.addEventListener("keydown", onShortcutKeyDown, true);
}

/** 关闭快捷键对话框。 */
function closeShortcutDialog(): void {
  window.removeEventListener("keydown", onShortcutKeyDown, true);
  shortcutDialogVisible.value = false;
  shortcutDescription.value = null;
  shortcutPress.value = null;
}

/** 描述快捷键。 */
async function describeShortcut(
  input: ShortcutKeyPress | string,
): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    shortcutDescription.value = await hostApi.home.describeShortcut(input);
  } catch (cause: unknown) {
    ElMessage.error(t("pages.mouseKey.parseFailed", { p0: messageOf(cause) }));
  }
}

/**
 * 快捷键对话框期间的按键捕获。
 *
 * 这里刻意复用概览页那套（`HomeView.onDialogKeyDown`）—— 同一件事在两页各写一份
 * 就会漂移。差异说明见那里：新版只在本窗口有焦点时收得到按键，属**收窄**。
 */
function onShortcutKeyDown(event: KeyboardEvent): void {
  event.preventDefault();
  event.stopPropagation();

  const code = event.keyCode > 0 ? event.keyCode : 0;
  const press: ShortcutKeyPress = {
    win: event.metaKey || code === 91 || code === 92,
    ctrl: event.ctrlKey,
    alt: event.altKey,
    shift: event.shiftKey,
    code:
      code === 16 || code === 17 || code === 18 || code === 91 || code === 92
        ? 0
        : code,
  };

  // 🔴 只按修饰键或只按主键都不构成有效组合：
  //    没有「至少一个修饰键 + 有主键」时不写入，交给界面提示"无效快捷键"
  const hasModifier = press.ctrl || press.alt || press.shift || press.win;
  if (!hasModifier || !press.code) {
    shortcutPress.value = null;
    return;
  }

  shortcutPress.value = press;
  void describeShortcut(press);
}

/** 重置快捷键对话框。 */
function resetShortcutDialog(): void {
  shortcutPress.value = null;
  void describeShortcut(
    shortcutTarget.value === "start"
      ? startShortcutJson.value
      : stopShortcutJson.value,
  );
}

/**
 * 保存快捷键（旧 `UpdateableData`）。
 *
 * 🔴 只更新 `Value` 一列 —— 与概览页保存快捷键时"只提交三列"同一个理由：
 * 一把梭写整行会让未提交的列以默认值落库。
 */
async function saveShortcut(): Promise<void> {
  const press = shortcutPress.value;
  const desc = shortcutDescription.value;

  if (!nativeBridgeAvailable || !press || !desc?.savable) {
    return;
  }

  // 🔴 系统级保留组合（Ctrl+Shift+Esc / Alt+Tab / Win+E…）：不能占用电脑自己的快捷键。
  //    这一页的快捷键存的是 `Keyboard_Info` 表（不走概览页的 `HomeSetShortcut`），
  //    所以宿主那道闸门兜不到这里 —— 保存前自己拦一道。
  if (desc.systemReserved) {
    ElMessage.error(t("pages.mouseKey.systemReservedHotkey"));
    return;
  }

  shortcutSaving.value = true;
  try {
    const rows = await hostApi.data.list<KeyboardRow>(APP_TABLES.keyboardInfo);
    const actionType = shortcutTarget.value;
    const row = rows.find(
      (r) =>
        r.pageType === PAGE_TYPE &&
        r.actionType === actionType &&
        r.keyType === KEY_TYPE_PAGE,
    );

    if (!row) {
      ElMessage.error(t("pages.mouseKey.hotkeyRecordMissing"));
      return;
    }

    const value = JSON.stringify({
      win: press.win,
      ctrl: press.ctrl,
      alt: press.alt,
      shift: press.shift,
      code: press.code,
      key: "",
    });
    await hostApi.data.update(APP_TABLES.keyboardInfo, { ...row, value });

    if (actionType === "start") {
      startShortcutJson.value = value;
    } else {
      stopShortcutJson.value = value;
    }

    // 写库后重建全局热键注册，让新组合立即生效（否则要重启宿主才认新键）
    try {
      const rebuilt = await hostApi.native.refreshMouseKeyHotkeys();
      // 注册失败要**提示用户**：组合键可能被系统/其它程序占用，静默会让用户以为生效了。
      // 宿主只回词条键 + 参数，占用数由参数判断，不再按文案做字符串匹配。
      const summaryKey = rebuilt.summaryKey ?? "";
      const summaryParams = rebuilt.summaryParams ?? {};
      if (summaryKey && Number(summaryParams.blocked ?? 0) > 0) {
        ElMessage.warning({
          message: te(summaryKey) ? t(summaryKey, summaryParams) : summaryKey,
          grouping: true,
        });
      }
    } catch {
      // 重建失败不阻断保存成功；快捷键已落库，下次进页面/重启会补上
    }

    closeShortcutDialog();
    ElMessage.success({
      message: t("pages.mouseKey.hotkeySaved"),
      grouping: true,
    });
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t("pages.mouseKey.saveHotkey")));
  } finally {
    shortcutSaving.value = false;
  }
}

/** 快捷键摘要文案（`Ctrl + Alt + A` 那种），由宿主算好的 `text` 拼。 */
const startShortcutText = ref("");
const stopShortcutText = ref("");

/** 刷新快捷键文本。 */
async function refreshShortcutTexts(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    const [start, stop] = await Promise.all([
      startShortcutJson.value
        ? hostApi.home.describeShortcut(startShortcutJson.value)
        : null,
      stopShortcutJson.value
        ? hostApi.home.describeShortcut(stopShortcutJson.value)
        : null,
    ]);
    startShortcutText.value = start?.text ?? "";
    stopShortcutText.value = stop?.text ?? "";
  } catch {
    // 展示增强，失败静默
  }
}

/* -------------------------------------------------------------------------- */
/* 派生                                                                         */
/* -------------------------------------------------------------------------- */

/** 脚本列表为空（旧 `ListBox` 的 `PlaceholderText=t('pages.mouseKey.scriptList')` 的显示条件）。 */
const itemsEmpty = computed(() => items.value.length === 0);

/** 当前脚本的行数统计与预览。 */
const scriptPreview = computed(() =>
  previewScript(selectedItem.value?.currentScript ?? ""),
);
const actionableLineCount = computed(() =>
  countActionableLines(selectedItem.value?.currentScript ?? ""),
);

/** 顶部状态标签。 */
const statusLabel = computed(() => {
  if (isStart.value) {
    return { text: t("pages.mouseKey.recording"), type: "danger" as const };
  }
  if (isRun.value) {
    return { text: t("pages.mouseKey.executing"), type: "warning" as const };
  }
  return { text: t("pages.mouseKey.idle"), type: "info" as const };
});

/** 返回消息。 */
function messageOf(cause: unknown): string {
  return formatHostError(cause);
}
</script>

<template>
  <div class="mousekey">
    <!-- 顶部状态条 -->
    <el-card shadow="never" class="mousekey__bar">
      <div class="mousekey__bar-inner">
        <el-tag :type="statusLabel.type" size="small" effect="dark">{{
          statusLabel.text
        }}</el-tag>
        <span class="mousekey__hint"
          >{{ t("pages.mouseKey.total") }} {{ items.length
          }}{{ t("pages.mouseKey.scriptCount")
          }}{{ t("pages.mouseKey.thisScript")
          }}<template v-if="isRun && currentLoop > 0"
            >{{ t("pages.mouseKey.loopLabel") }} {{ currentLoop
            }}{{ t("pages.mouseKey.loopRound") }}</template
          >
        </span>
        <span class="mousekey__spacer" />
        <!-- 页面级状态条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button :loading="loading" :icon="Refresh" @click="loadItems">{{
          t("pages.mouseKey.refresh")
        }}</el-button>
      </div>
    </el-card>

    <div class="mousekey__body">
      <!-- 左栏：录制 + 脚本列表 -->
      <div class="mousekey__col">
        <el-card shadow="never" class="mousekey__card">
          <template #header>
            <span class="mousekey__card-title">{{
              t("pages.mouseKey.record")
            }}</span>
          </template>

          <div class="mousekey__checks">
            <el-checkbox v-model="recordKeyboard" :disabled="isStart">{{
              t("pages.mouseKey.recordKeyboard")
            }}</el-checkbox>
            <el-checkbox v-model="recordMouse" :disabled="isStart">{{
              t("pages.mouseKey.recordMouse")
            }}</el-checkbox>
            <el-checkbox v-model="hideWin" :disabled="isStart">{{
              t("pages.mouseKey.hideWindow")
            }}</el-checkbox>
            <el-button
              type="primary"
              :loading="isStart && false"
              :icon="VideoPause"
              @click="onToggleRecord"
            >
              {{
                isStart
                  ? t("pages.mouseKey.stopExec")
                  : t("pages.mouseKey.startNow")
              }}
            </el-button>
          </div>

          <div class="mousekey__shortcuts">
            <div class="mousekey__shortcut-row">
              <span class="mousekey__shortcut-label">{{
                t("pages.mouseKey.startShortcutLabel")
              }}</span>
              <el-button size="small" @click="openShortcutDialog('start')">
                {{ startShortcutText || t("pages.mouseKey.notSet") }}
              </el-button>
            </div>
            <div class="mousekey__shortcut-row">
              <span class="mousekey__shortcut-label">{{
                t("pages.mouseKey.stopShortcutLabel")
              }}</span>
              <el-button size="small" @click="openShortcutDialog('stop')">
                {{ stopShortcutText || t("pages.mouseKey.notSet") }}
              </el-button>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="mousekey__card mousekey__card--list">
          <template #header>
            <span class="mousekey__card-title">{{
              t("pages.mouseKey.scriptList")
            }}</span>
            <el-button
              size="small"
              text
              type="primary"
              class="mousekey__card-action"
              :icon="Plus"
              @click="onCreateNew"
              >{{ t("pages.mouseKey.newScript") }}
            </el-button>
          </template>

          <div class="mousekey__list yd-zebra">
            <el-empty
              v-if="itemsEmpty"
              :description="t('pages.mouseKey.scriptList')"
              :image-size="60"
            />
            <div
              v-for="row in items"
              :key="row.id"
              class="mousekey__list-row"
              :class="{ 'is-active': row.id === selectedId }"
              @click="onSelectRow(row)"
            >
              <span class="mousekey__list-name">{{
                row.actionName || t("pages.mouseKey.unnamed")
              }}</span>
              <span class="mousekey__list-meta"
                >{{ countActionableLines(row.currentScript)
                }}{{ t("pages.mouseKey.lineCount") }}</span
              >
            </div>
          </div>
        </el-card>
      </div>

      <!-- 右栏：添加 / 修改 -->
      <el-card shadow="never" class="mousekey__card mousekey__card--editor">
        <template #header>
          <span class="mousekey__card-title">{{
            t("pages.mouseKey.editSection")
          }}</span>
        </template>

        <!-- 🔴 未选中行时整块不渲染：v-model="selectedItem!.xxx" 的 `!` 只是 TS 断言，
             运行时 selectedItem 为 null 会在渲染期抛 TypeError，令本卡片挂载失败（e2e 实测）。 -->
        <el-empty
          v-if="selectedItem === null"
          :description="t('pages.mouseKey.noScriptSelected')"
          :image-size="60"
        />
        <div v-else class="mousekey__editor" :class="{ 'is-disabled': isRun }">
          <el-input
            v-model="selectedItem.currentScript"
            type="textarea"
            :rows="10"
            resize="none"
            :placeholder="t('pages.mouseKey.currentScriptPlaceholder')"
            :disabled="isRun || selectedItem === null"
            class="mousekey__script"
          />

          <div class="mousekey__field">
            <span class="mousekey__field-label">{{
              t("pages.mouseKey.scriptNameLabel")
            }}</span>
            <el-input
              v-model="selectedItem.actionName"
              :placeholder="t('pages.mouseKey.scriptNamePlaceholder')"
              :disabled="isRun || selectedItem === null"
              class="mousekey__name-input"
            />
          </div>

          <div class="mousekey__field">
            <el-checkbox v-model="loopEnabled" :disabled="isRun">{{
              t("pages.mouseKey.loopEnabled")
            }}</el-checkbox>
            <span class="mousekey__field-label">{{
              t("pages.mouseKey.loopCountLabel")
            }}</span>
            <el-input-number
              v-model="selectedItem.count"
              :min="1"
              :disabled="isRun || !loopEnabled || selectedItem === null"
              controls-position="right"
              class="mousekey__num-input"
            />
          </div>

          <div class="mousekey__field">
            <el-checkbox v-model="delayEnabled" :disabled="isRun">{{
              t("pages.mouseKey.delayEnabled")
            }}</el-checkbox>
            <span class="mousekey__field-label">{{
              t("pages.mouseKey.execTimeLabel")
            }}</span>
            <el-input-number
              v-model="selectedItem.startTime"
              :min="0"
              :disabled="isRun || !delayEnabled || selectedItem === null"
              controls-position="right"
              class="mousekey__num-input"
            />
            <span class="mousekey__field-label">{{
              t("pages.mouseKey.seconds")
            }}</span>
          </div>

          <div class="mousekey__actions">
            <el-button :disabled="isRun" :icon="RefreshLeft" @click="onReset">{{
              t("pages.mouseKey.reset")
            }}</el-button>
            <el-button type="danger" :disabled="isRun" :icon="Delete" @click="onDelete">{{
              t("pages.mouseKey.delete")
            }}</el-button>
            <el-button type="success" :disabled="isRun" :icon="DocumentChecked" @click="onSave">{{
              t("pages.mouseKey.save")
            }}</el-button>
            <el-tooltip
              :content="t('pages.mouseKey.execScriptTip')"
              placement="top"
            >
              <el-button type="primary" :icon="VideoPause" @click="onToggleRun">
                {{
                  isRun ? t("pages.mouseKey.stop") : t("pages.mouseKey.exec")
                }}
              </el-button>
            </el-tooltip>
          </div>

          <!-- 剩余时间 -->
          <div v-if="isRun" class="mousekey__remaining">
            <span class="mousekey__field-label">{{
              t("pages.mouseKey.remainingLabel")
            }}</span>
            <span class="mousekey__remaining-value">{{
              formatRemainingSeconds(loopDown)
            }}</span>
          </div>

          <div v-if="scriptPreview.length > 0" class="mousekey__preview">
            <div class="mousekey__preview-head">
              {{ t("pages.mouseKey.previewTitle") }} {{ scriptPreview.length
              }}{{ t("pages.mouseKey.actionableRows")
              }}{{ t("pages.mouseKey.lineCount") }} {{ actionableLineCount
              }}{{ t("pages.mouseKey.actionableRowsEnd") }}）
            </div>
            <div class="mousekey__preview-body">
              <div
                v-for="line in scriptPreview"
                :key="line.index"
                class="mousekey__preview-row"
              >
                <span class="mousekey__preview-index">{{ line.index }}</span>
                <span
                  class="mousekey__preview-kind"
                  :class="`is-${line.kind.toLowerCase() || 'unknown'}`"
                >
                  {{ line.kind || "?" }}
                </span>
                <span class="mousekey__preview-label">{{ line.label }}</span>
                <span class="mousekey__preview-detail">{{ line.detail }}</span>
              </div>
            </div>
          </div>
        </div>
      </el-card>
    </div>

    <!-- 快捷键对话框（对应旧 `ShortcutControl` + `ShortcutDialogContentControl`） -->
    <el-dialog
      v-model="shortcutDialogVisible"
      :title="
        shortcutTarget === 'start'
          ? t('pages.mouseKey.startShortcutTitle')
          : t('pages.mouseKey.stopShortcutTitle')
      "
      width="550px"
      align-center
      :close-on-click-modal="false"
      @closed="closeShortcutDialog"
    >
      <div class="hotkey-dialog">
        <p class="hotkey-dialog__hint">{{ t("pages.mouseKey.hotkeyHint") }}</p>

        <div class="hotkey-dialog__keys">
          <ShortcutKeys
            v-if="shortcutDescription && shortcutDescription.keys.length > 0"
            :keys="shortcutDescription.keys"
            size="large"
          />
          <span v-else class="hotkey-dialog__empty">{{
            t("pages.mouseKey.waitingKey")
          }}</span>
        </div>

        <el-alert
          v-if="shortcutInvalid"
          type="error"
          :closable="false"
          show-icon
          :title="t('pages.mouseKey.invalidHotkey')"
        />
        <el-alert
          v-if="shortcutDescription?.systemReserved"
          type="error"
          :closable="false"
          show-icon
          :title="t('pages.mouseKey.systemReservedHotkey')"
          :description="shortcutReservedReason"
        />
        <el-alert
          v-if="shortcutDescription?.ignored"
          type="warning"
          :closable="false"
          show-icon
          :title="t('pages.home.globalHookActive')"
        />
        <el-alert
          v-if="shortcutDescription?.altGr"
          type="warning"
          :closable="false"
          show-icon
          :title="t('pages.mouseKey.altGrConflict')"
        />

        <p class="hotkey-dialog__tip">
          {{ t("pages.mouseKey.onlyWithPrefix") }} <strong>Windows</strong
          >{{ t("pages.mouseKey.keyAnd") }}<strong>Ctrl</strong>、<strong
            >Alt</strong
          >{{ t("pages.mouseKey.or") }} <strong>Shift</strong
          >{{ t("pages.mouseKey.prefixEnd") }}。
        </p>
        <p v-if="shortcutDescription?.text" class="hotkey-dialog__target">
          {{ t("pages.mouseKey.current")
          }}<span class="mono">{{ shortcutDescription.text }}</span>
        </p>
      </div>

      <template #footer>
        <el-button :disabled="shortcutSaving" :icon="RefreshLeft" @click="resetShortcutDialog">{{
          t("pages.mouseKey.reset")
        }}</el-button>
        <el-button :disabled="shortcutSaving" @click="closeShortcutDialog">{{
          t("pages.mouseKey.cancel")
        }}</el-button>
        <el-button
          type="primary"
          :loading="shortcutSaving"
          :disabled="!shortcutDescription?.savable || !shortcutPress"
          :icon="DocumentChecked"
          @click="saveShortcut"
          >{{ t("pages.mouseKey.save") }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.mousekey {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.mousekey__bar {
  flex-shrink: 0;
}

.mousekey__bar-inner {
  display: flex;
  align-items: center;
  gap: 12px;
}

.mousekey__hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.mousekey__spacer {
  flex: 1 1 0;
  min-width: 0;
}

// 两栏：左 55 / 右 45（旧 Grid 的 `55*` / `45*`）
.mousekey__body {
  display: flex;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.mousekey__col {
  flex: 55 1 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.mousekey__card--editor {
  flex: 45 1 0;
  min-width: 0;
}

// el-card 默认是内容自适应高度；要让它撑满并让内部滚动区正确收缩，
// 必须自己写 height:100% + flex 列，且 body 加 min-height:0。
.mousekey__card {
  display: flex;
  flex-direction: column;

  :deep(> .el-card__header) {
    flex-shrink: 0;
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 10px 14px;
  }

  :deep(> .el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 12px 14px;
    overflow: hidden;
  }
}

.mousekey__card--list {
  flex: 1;
  min-height: 0;
}

.mousekey__card--editor {
  height: 100%;
}

.mousekey__card-title {
  font-size: var(--yd-font-base);
  font-weight: 600;
}

.mousekey__card-action {
  margin-left: auto;
}

.mousekey__checks {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 12px;
  flex-shrink: 0;
}

.mousekey__shortcuts {
  margin-top: 10px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-lighter);
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex-shrink: 0;
}

.mousekey__shortcut-row {
  display: flex;
  align-items: center;
  gap: 8px;
}

.mousekey__shortcut-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  flex-shrink: 0;
}

// 脚本列表必须能滚动：给它 flex:1 + min-height:0，否则 200px 内容会顶开卡片
.mousekey__list {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
}

.mousekey__list-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 6px 10px;
  cursor: pointer;
  font-size: var(--yd-font-xs);
  border-bottom: 1px solid var(--el-border-color-lighter);

  &:last-child {
    border-bottom: none;
  }

  &:hover {
    // 与斑马纹区分开的悬停档位（详见 styles/_base.scss 的 .yd-zebra 说明）
    background: var(--el-fill-color);
  }

  &.is-active {
    background: var(--el-color-primary-light-9);
    color: var(--el-color-primary);
  }
}

.mousekey__list-name {
  flex: 1 1 0;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.mousekey__list-meta {
  flex-shrink: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.mousekey__editor {
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex: 1;
  min-height: 0;
  overflow-y: auto;

  // 旧 XAML：运行中整块 StackPanel IsEnabled=False
  &.is-disabled :deep(.el-button),
  &.is-disabled :deep(.el-checkbox),
  &.is-disabled :deep(.el-input),
  &.is-disabled :deep(.el-input-number) {
    pointer-events: none;
  }

  &.is-disabled {
    opacity: 0.6;
  }
}

.mousekey__script {
  flex-shrink: 0;

  :deep(.el-textarea__inner) {
    font-family: var(--yd-font-mono, monospace);
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}

.mousekey__field {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
  flex-wrap: wrap;
}

.mousekey__field-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  flex-shrink: 0;
}

.mousekey__name-input {
  width: 240px;
}

.mousekey__num-input {
  width: 110px;
}

.mousekey__actions {
  display: flex;
  justify-content: flex-end;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
  flex-wrap: wrap;

  .el-button + .el-button {
    margin-left: 0;
  }
}

.mousekey__remaining {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-shrink: 0;
}

.mousekey__remaining-value {
  font-size: var(--yd-font-base);
  font-weight: 600;
  color: var(--el-color-warning);
}

.mousekey__preview {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
  flex-shrink: 0;
}

.mousekey__preview-head {
  padding: 6px 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color-lighter);
}

.mousekey__preview-body {
  max-height: 160px;
  overflow-y: auto;
}

.mousekey__preview-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 3px 10px;
  font-size: var(--yd-font-xs);
  font-family: var(--yd-font-mono, monospace);

  &:nth-child(even) {
    background: var(--el-fill-color-lighter);
  }
}

.mousekey__preview-index {
  width: 32px;
  flex-shrink: 0;
  text-align: right;
  color: var(--el-text-color-placeholder);
}

.mousekey__preview-kind {
  width: 68px;
  flex-shrink: 0;
  font-weight: 600;

  &.is-mouse {
    color: var(--el-color-primary);
  }

  &.is-keyboard {
    color: var(--el-color-success);
  }

  &.is-unknown {
    color: var(--el-color-danger);
  }
}

.mousekey__preview-label {
  flex-shrink: 0;
}

.mousekey__preview-detail {
  color: var(--el-text-color-secondary);
}

.hotkey-dialog {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.hotkey-dialog__hint {
  margin: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hotkey-dialog__keys {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 62px;
  border: 1px dashed var(--el-border-color);
  border-radius: 4px;
}

.hotkey-dialog__empty {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.hotkey-dialog__tip,
.hotkey-dialog__target {
  margin: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  line-height: 1.7;
}

.mono {
  font-family: var(--yd-font-mono, monospace);
}
</style>

