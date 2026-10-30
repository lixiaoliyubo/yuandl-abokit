<script setup lang="ts">

/**
 * 取色工具
 * ----------------------------------------------------------------------------
 * 布局：顶栏（取色按钮 + 历史色板 + 设置按钮）→ 分隔线 →
 * 左侧调色板竖条（ColorPaletteEditor）+ 中部 14 格式行。
 *
 * ## 取色链路（宿主 ↔ 前端）
 *   点"取色" → `native.StartColorPicker`（宿主装 `WH_MOUSE_LL` 钩子 + 浮窗）
 *   → 移动中 `colorpicker.color` 持续回推，用作实时预览（取消时回滚到取色前颜色）
 *   → 左键 `colorpicker.done`：设当前色 + **剪贴板写 `Color.Name`（ARGB 十六进制小写串，
 *     不是英文色名 —— 预言机取证，需求卡 #7 写错了）** + 历史色板**追加**（不是置顶！）
 *   → 右键 `colorpicker.cancel`：仅恢复按钮。
 * 浮窗的 HEX/中文色名文本由前端算（`getColorText(c,'HEX')` / `replaceColorName('%Na',c)`，
 * 逻辑已在 `colorFormats.ts` 且过预言机）→ `native.UpdatePickerOverlay` 推回 HUD。
 *
 * ## 忠实保留的旧怪癖
 * - 取色成功的色 `ColorsHistory.Add`（**追加到末尾**），而控件确认/相近色的色走
 *   `SelectedColorChangedCommand`（去重置顶）—— 两条路径行为不同，照旧。
 * - 删除按 `IndexOf`（首次出现）取下标：历史里若有重复色（取色可产生），
 *   多选同色删除时下标会重复 → 重选位置偏移 —— 旧 quirk，照旧。
 * - "设置"按钮是空壳（`OnOpenSettings` 空方法），保留按钮不接行为。
 * - 初始化灌两条示例色（`A|R|G|B` 顺序），故空占位正常情况下不可见，删空才出现。
 */

import { computed, onMounted, onUnmounted, ref } from "vue";
import { ElMessage } from "element-plus";
import { useI18n } from "vue-i18n";

import { hostApi, isDomainAvailable } from "@/api/host";
import { HostMessageNames, type ColorPickerColorPayload } from "@/api/messages";
import { onHostEvent } from "@/api/bridge";
import ColorPaletteEditor from "@/components/ColorPaletteEditor.vue";
import {
  drawingColorName,
  getAllColorTexts,
  getColorText,
  replaceColorName,
  type ColorNameLocale,
} from "@/utils/colorFormats";
import {
  computeIndexToSelectAfterDeletion,
  createInitialHistory,
  exportToJson,
  exportToTxt,
  groupForExport,
  promoteColor,
  type GroupExportedColorsBy,
} from "@/utils/colorHistory";
import type { Rgb } from "@/utils/colorFormats";
import { FolderOpened } from '@element-plus/icons-vue';
import { copyText } from '@/api/web'
defineOptions({ name: "debugging-color-picker" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/colorPicker.ts`
 *    的 `colorPicker` 命名空间下。
 *
 * 🔴 颜色名**不入词条** —— 它是颜色本身的数据（中文名 / WPF 名 / hex / RGB），
 *    视图按当前语言挑一个显示（见 `colorNameLocale`）。
 */
const { t, locale } = useI18n();

/**
 * 「颜色名」用哪种语言显示。
 *
 * 🔴 `locale` 是响应式的（`useI18n()` 返回），切语言时这个 computed 会跟着重算 ——
 *    别在模块级放 `currentLocale` 变量（非响应式 → 切语言不刷新）。
 */
const colorNameLocale = computed<ColorNameLocale>(() =>
  locale.value === "en-US" ? "en-US" : "zh-CN",
);

const nativeBridgeAvailable = isDomainAvailable("native");

/* -------------------------------------------------------------------------- */
/* 状态（对齐旧 VM 字段）                                                       */
/* -------------------------------------------------------------------------- */

/** 历史色板（旧 `ColorsHistory`；初始灌两条示例色） */
const history = ref<Rgb[]>(createInitialHistory());

/** 当前选中色在历史里的下标（旧 `SelectedColorIndex`，-1 = 无） */
const selectedIndex = ref(0);

/** 当前色（旧 `SelectedColor` 初值 FromArgb(0,0,0,1)；初始化即被示例色覆盖） */
const selectedColor = ref<Rgb>(
  history.value[0] ?? { a: 255, r: 0, g: 0, b: 0 },
);

/** 取色按钮可用（旧 `IsEnabledButton`） */
const pickButtonEnabled = ref(true);

/** 多选集合（旧 ListView `SelectionMode="Extended"` 的 SelectedItems） */
const selectedSet = ref<Set<number>>(new Set([0]));

/** shift 连选的锚点 */
let anchorIndex = 0;

/* -------------------------------------------------------------------------- */
/* 14 格式行（旧 `SetupAvailableColorRepresentations` + `ColorFormatControl`）  */
/* -------------------------------------------------------------------------- */

/** 14 格式行（旧 `SetupAllColorRepresentations` 的 FormatName 顺序 = `FORMAT_KEYS`） */
const formatRows = computed(() =>
  getAllColorTexts(selectedColor.value, colorNameLocale.value),
);

/* -------------------------------------------------------------------------- */
/* 选中与当前色（旧 `SelectedColorIndex` setter / `OnSelectedColorChanged`）    */
/* -------------------------------------------------------------------------- */

/**
 * 旧 setter（**VM 侧赋值**路径，promote / 删除走这里）：赋下标；≥0 时把当前色指到
 * 历史里的那条。WPF 里给 `ListView.SelectedIndex` 赋值会**重置多选集合**
 * （SelectedIndex 是单值）—— 这里同步这个语义，否则 promote 之后残留的旧多选
 * 会让"删除"误删没选中的色。
 */
function applySelectedIndex(index: number): void {
  selectedIndex.value = index;
  if (index >= 0 && index < history.value.length) {
    selectedColor.value = history.value[index];
  }
  selectedSet.value = index >= 0 ? new Set([index]) : new Set();
}

/**
 * 用户点选路径：`SelectedIndex` 经双向绑定推回 VM（只跑 setter 的取色副作用），
 * **不重置多选集合** —— WPF 的 Ctrl+点选正是这样保住多选的。
 */
function followIndex(index: number): void {
  selectedIndex.value = index;
  if (index >= 0 && index < history.value.length) {
    selectedColor.value = history.value[index];
  }
}

/** 旧 `OnSelectedColorChanged`（控件确认 / 相近色走这里）：去重 → 置顶 → 选中 0 */
function onColorConfirmed(color: Rgb): void {
  const index = promoteColor(history.value, color);
  applySelectedIndex(index);
  scrollHistoryToStart();
}

/* -------------------------------------------------------------------------- */
/* 历史色板交互                                                                 */
/* -------------------------------------------------------------------------- */

const historyStrip = ref<HTMLElement | null>(null);

/** 将滚动历史转换为启动。 */
function scrollHistoryToStart(): void {
  historyStrip.value?.scrollTo({ left: 0, behavior: "smooth" });
}

/** 判断是否色块选中的。 */
function isSwatchSelected(index: number): boolean {
  return selectedSet.value.has(index);
}

/** 返回色块样式。 */
function swatchStyle(color: Rgb): string {
  return `rgba(${color.r}, ${color.g}, ${color.b}, ${(color.a / 255).toFixed(3)})`;
}

/** 单击（旧 Extended 选择：重置为单选并把当前色指过去） */
function onSwatchClick(index: number): void {
  selectedSet.value = new Set([index]);
  anchorIndex = index;
  followIndex(index);
}

/** Ctrl+单击（追加/移除选择；当前色跟随最后点击项，同 WPF Extended） */
function onSwatchCtrlClick(index: number): void {
  const next = new Set(selectedSet.value);
  if (next.has(index)) {
    next.delete(index);
  } else {
    next.add(index);
  }
  selectedSet.value = next;
  anchorIndex = index;
  followIndex(index);
}

/** Shift+单击（范围连选） */
function onSwatchShiftClick(index: number): void {
  const [from, to] =
    anchorIndex <= index ? [anchorIndex, index] : [index, anchorIndex];
  const next = new Set<number>();
  for (let i = from; i <= to; i++) next.add(i);
  selectedSet.value = next;
  followIndex(index);
}

/** 响应色块鼠标 Down 事件。 */
function onSwatchMouseDown(event: MouseEvent, index: number): void {
  if (event.shiftKey) {
    onSwatchShiftClick(index);
  } else if (event.ctrlKey || event.metaKey) {
    onSwatchCtrlClick(index);
  } else if (event.button === 0) {
    onSwatchClick(index);
  }
}

/* -------------------------------------------------------------------------- */
/* 右键菜单                                                                     */
/* -------------------------------------------------------------------------- */

const contextMenu = ref<{ visible: boolean; x: number; y: number }>({
  visible: false,
  x: 0,
  y: 0,
});

/** 打开上下文菜单。 */
function openContextMenu(event: MouseEvent): void {
  // 旧 ContextMenu 挂在整个 ListView 上，可见性只看历史数量（不看是否有选中项）
  if (history.value.length === 0) return;
  event.preventDefault();
  contextMenu.value = { visible: true, x: event.clientX, y: event.clientY };
}

/** 关闭上下文菜单。 */
function closeContextMenu(): void {
  contextMenu.value = { ...contextMenu.value, visible: false };
}

/** 按列表顺序取出选中色（WPF `SelectedItems` 的顺序即列表顺序） */
function selectedColorsInOrder(): Rgb[] {
  return [...selectedSet.value]
    .sort((a, b) => a - b)
    .map((i) => history.value[i])
    .filter(Boolean);
}

/** 旧 `OnDeleteColor` —— 🔴 `IndexOf`（首次出现）语义原样转录 */
function deleteSelected(): void {
  closeContextMenu();
  const colorsToRemove = selectedColorsInOrder();
  if (colorsToRemove.length === 0) return;

  const indicesToRemove = colorsToRemove.map((color) =>
    history.value.indexOf(color),
  );
  for (const color of colorsToRemove) {
    const index = history.value.indexOf(color);
    if (index !== -1) history.value.splice(index, 1);
  }

  const colorsCountBefore = colorsToRemove.length + history.value.length;
  const next = computeIndexToSelectAfterDeletion(
    colorsCountBefore,
    indicesToRemove,
  );
  // applySelectedIndex 内部会按旧 ListView 语义重置多选集合
  applySelectedIndex(next);
}

/** 旧 `ExportColors` —— 保存对话框 + 按扩展名写文件 */
async function exportSelected(method: GroupExportedColorsBy): Promise<void> {
  closeContextMenu();
  const colors = selectedColorsInOrder();

  try {
    const dict = groupForExport(colors, method);
    const save = await hostApi.file.pickSave({
      title: t("pages.colorPicker.saveTitle"),
      // 🔴 filter 串里的 `|` 必须在这里拼 —— 词条值里直接写 `|` 会被
      //    vue-i18n 当成复数分隔符，整条消息被截断成第一段。
      filter: [
        t("pages.colorPicker.pickFilterText"),
        "*.txt",
        t("pages.colorPicker.pickFilterJson"),
        "*.json",
      ].join("|"),
    });
    if (save.canceled || !save.path) return;

    const extension = save.path.slice(save.path.lastIndexOf(".")).toUpperCase();
    const content =
      extension === ".TXT"
        ? exportToTxt(dict)
        : extension === ".JSON"
          ? exportToJson(dict)
          : "";
    await hostApi.file.writeText(save.path, content);
    ElMessage.success(t("pages.colorPicker.exportOk"));
  } catch (cause) {
    if ((cause as { code?: string })?.code === "Canceled") return;
    ElMessage.error(
      t("pages.colorPicker.exportFailed", {
        msg: (cause as Error)?.message ?? String(cause),
      }),
    );
  }
}

/* -------------------------------------------------------------------------- */
/* 格式行复制（旧 `ColorFormatControl`）                                        */
/* -------------------------------------------------------------------------- */

async function copyFormatText(text: string): Promise<void> {
  try {
    await copyText(text);
    ElMessage.success(t("pages.colorPicker.copied"));
  } catch (cause) {
    ElMessage.error(
      t("pages.colorPicker.copyFailed", {
        msg: (cause as Error)?.message ?? String(cause),
      }),
    );
  }
}

/* -------------------------------------------------------------------------- */
/* 屏幕取色                                                                     */
/* -------------------------------------------------------------------------- */

/** 取色前的当前色（取消时回滚） */
let colorBeforePick: Rgb | null = null;

/** 启动选取。 */
function startPick(): void {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.colorPicker.bridgeUnavailable"));
    return;
  }
  if (!pickButtonEnabled.value) return;
  colorBeforePick = { ...selectedColor.value };
  pickButtonEnabled.value = false;
  hostApi.native.startColorPicker().catch((cause) => {
    pickButtonEnabled.value = true;
    colorBeforePick = null;
    ElMessage.error(
      t("pages.colorPicker.pickFailed", {
        msg: (cause as Error)?.message ?? String(cause),
      }),
    );
  });
}

/**
 * 把浮窗文案推回 HUD（HEX + 色名 —— 两者的计算都已过预言机）。
 *
 * 🔴 色名按当前界面语言显示（中文态中文名，英文态英文分桶名）——
 *    色名是「颜色本身的数据」，不进词条表，详见 `utils/colorFormats.ts`。
 */
async function pushOverlayText(color: Rgb): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    await hostApi.native.updatePickerOverlay(
      getColorText(color, "HEX", colorNameLocale.value),
      replaceColorName("%Na", color, colorNameLocale.value),
    );
  } catch {
    // HUD 文案是锦上添花，失败不打扰取色
  }
}

/** 取色成功（旧 `MouseColorChanged`） */
function onPickDone(payload: ColorPickerColorPayload): void {
  pickButtonEnabled.value = true;
  const color: Rgb = { a: payload.a, r: payload.r, g: payload.g, b: payload.b };
  selectedColor.value = color;

  // 🔴 剪贴板写 `System.Drawing.Color.Name` = ARGB 十六进制小写串
  void copyText(drawingColorName(color)).catch(() => {});

  // 历史色**追加**到末尾（不是置顶！置顶走确认命令）
  history.value.push(color);
}

/** 取色取消（旧 `CancelColorChanged` 只恢复按钮；这里额外回滚实时预览） */
function onPickCanceled(): void {
  pickButtonEnabled.value = true;
  if (colorBeforePick !== null) {
    selectedColor.value = colorBeforePick;
    colorBeforePick = null;
  }
}

/** 取色进行中的实时预览（增强，见文件头说明） */
function onPickColor(payload: ColorPickerColorPayload): void {
  const color: Rgb = { a: payload.a, r: payload.r, g: payload.g, b: payload.b };
  selectedColor.value = color;
  void pushOverlayText(color);
}

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                     */
/* -------------------------------------------------------------------------- */

const disposers: Array<() => void> = [];

onMounted(() => {
  disposers.push(
    onHostEvent<ColorPickerColorPayload>(
      HostMessageNames.ColorPickerColor,
      onPickColor,
    ),
    onHostEvent<ColorPickerColorPayload>(
      HostMessageNames.ColorPickerDone,
      onPickDone,
    ),
    onHostEvent(HostMessageNames.ColorPickerCancel, onPickCanceled),
  );
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();
  // 页面卸载时若仍在取色，交由宿主兜底（HideToTray / Exit 已取消会话）
  if (!pickButtonEnabled.value && nativeBridgeAvailable) {
    void hostApi.native.cancelColorPicker().catch(() => {});
  }
});

/** 空占位（旧数量=0 显示"还没有颜色"；初始化有示例色，删空才可见） */
const isHistoryEmpty = computed(() => history.value.length === 0);
</script>

<template>
  <div
    class="picker-page"
    @click="closeContextMenu"
    @contextmenu="closeContextMenu"
  >
    <!-- 顶栏：取色按钮 + 历史色板 + 设置 -->
    <div class="toolbar">
      <el-tooltip :content="t('pages.colorPicker.pickColor')" placement="bottom">
        <el-button
          type="primary"
          :disabled="!pickButtonEnabled"
          class="pick-button"
          :icon="FolderOpened"
          @click="startPick"
        >
          <span class="pick-icon">◉</span>
          <span>{{ t('pages.colorPicker.pickColor') }}</span>
        </el-button>
      </el-tooltip>

      <div
        ref="historyStrip"
        class="history-strip"
        :class="{ 'history-strip-disabled': !pickButtonEnabled }"
        @contextmenu.stop="openContextMenu"
      >
        <div
          v-for="(color, index) in history"
          :key="`${index}-${color.a}-${color.r}-${color.g}-${color.b}`"
          class="swatch-cell"
          :class="{ 'swatch-selected': isSwatchSelected(index) }"
          :style="{ '--swatch-color': swatchStyle(color) }"
          @mousedown="onSwatchMouseDown($event, index)"
        />
      </div>

      <!-- 旧 OnOpenSettings 空实现 —— 保留按钮、无行为 -->
      <el-tooltip :content="t('pages.colorPicker.openSettings')" placement="bottom">
        <el-button text class="settings-button" @click.stop>
          <span class="settings-icon">⚙</span>
        </el-button>
      </el-tooltip>
    </div>

    <div class="toolbar-divider" />

    <!-- 主体：调色板竖条 + 格式行 -->
    <div v-if="!isHistoryEmpty" class="body">
      <ColorPaletteEditor :color="selectedColor" @confirm="onColorConfirmed" />

      <div class="format-list">
        <div v-for="row in formatRows" :key="row.label" class="format-row">
          <span class="format-name" :title="row.label">{{ row.label }}</span>
          <span class="format-text" :title="row.text">{{ row.text }}</span>
          <el-button
            text
            size="small"
            class="copy-button"
            @click="copyFormatText(row.text)"
            >{{ t('pages.colorPicker.copy') }}</el-button
          >
        </div>
      </div>
    </div>

    <!-- 空占位（旧 numberInvertedToVisibilityConverter） -->
    <div v-if="isHistoryEmpty" class="empty-state">
      <span class="empty-icon">◉</span>
      <span class="empty-text">{{ t('pages.colorPicker.noColors') }}</span>
    </div>

    <!-- 右键菜单（旧 ContextMenu） -->
    <teleport to="body">
      <div
        v-if="contextMenu.visible"
        class="ctx-menu"
        :style="{ left: `${contextMenu.x}px`, top: `${contextMenu.y}px` }"
        @click.stop
        @contextmenu.prevent
      >
        <div class="ctx-item" @click="deleteSelected">
          <span>{{ t('pages.colorPicker.delete') }}</span>
        </div>
        <div class="ctx-sep" />
        <div class="ctx-item ctx-item-sub">
          <span>{{ t('pages.colorPicker.export') }}</span>
          <div class="ctx-submenu">
            <div class="ctx-item" @click="exportSelected('color')">
              {{ t('pages.colorPicker.groupByColor') }}
            </div>
            <div class="ctx-item" @click="exportSelected('format')">
              {{ t('pages.colorPicker.groupByFormat') }}
            </div>
          </div>
        </div>
      </div>
    </teleport>
  </div>
</template>

<style scoped lang="scss">
.picker-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: auto;
  background-color: var(--el-fill-color-blank);
  border: 1px solid var(--el-border-color-lighter);
}

.toolbar {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  min-height: 64px;
  padding: 16px 16px 0;
}

.pick-button {
  flex: none;
}

.pick-icon,
.empty-icon {
  margin-right: 6px;
  font-size: var(--yd-font-base);
}

.history-strip {
  display: flex;
  flex: 1 1 auto;
  align-items: center;
  gap: 2px;
  min-width: 0;
  height: 48px;
  padding: 2px 0;
  margin-top: 4px;
  overflow-x: auto;
  overflow-y: hidden;
}

.history-strip-disabled {
  opacity: 0.3;
}

.swatch-cell {
  position: relative;
  flex: none;
  width: 28px;
  height: 28px;
  cursor: pointer;
  border-radius: 50%;
}

/* 外圈 = 选中描边（旧 SelectionStroke：与本色列同色的 2px 圆环） */
.swatch-cell::before {
  content: "";
  position: absolute;
  inset: 0;
  border: 2px solid var(--swatch-color);
  border-radius: 50%;
  opacity: 0;
}

.swatch-cell::after {
  content: "";
  position: absolute;
  inset: 4px;
  background: var(--swatch-color);
  border: 1px solid var(--el-border-color);
  border-radius: 50%;
}

.swatch-selected::before {
  opacity: 1;
}

.swatch-cell:hover {
  opacity: 0.8;
}

.settings-button {
  flex: none;
  margin-top: 0;
  font-size: var(--yd-font-md);
}

.settings-icon {
  font-size: var(--yd-font-md);
}

.toolbar-divider {
  margin: 0 16px;
  border-top: 1px solid var(--el-border-color);
}

.body {
  display: flex;
  flex: 1 1 auto;
  align-items: stretch;
  gap: 24px;
  padding: 16px;
  min-height: 0;
}

.format-list {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  gap: 4px;
  min-width: 0;
}

.format-row {
  display: flex;
  align-items: center;
  gap: 10px;
  height: 34px;
  padding: 0 8px;
  border-radius: 4px;
}

.format-row:hover {
  background: var(--el-fill-color-light);
}

.format-name {
  flex: none;
  width: 72px;
  overflow: hidden;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.format-text {
  flex: 1 1 auto;
  overflow: hidden;
  font-family: Consolas, Menlo, monospace;
  font-size: var(--yd-font-xs);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.copy-button {
  flex: none;
  opacity: 0;
}

.format-row:hover .copy-button {
  opacity: 1;
}

.empty-state {
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 4px;
  color: var(--el-text-color-secondary);
}

.empty-icon {
  margin: 0;
  font-size: var(--yd-font-mega);
}

.empty-text {
  margin: 16px 24px;
  font-size: var(--yd-font-xs);
}

/* 右键菜单 */
.ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 140px;
  padding: 4px 0;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: 4px;
  box-shadow: var(--el-box-shadow-light);
}

.ctx-item {
  position: relative;
  padding: 6px 16px;
  font-size: var(--yd-font-xs);
  cursor: pointer;
}

.ctx-item:hover {
  background: var(--el-fill-color-light);
}

.ctx-sep {
  height: 1px;
  margin: 4px 0;
  border-top: 1px solid var(--el-border-color-lighter);
}

.ctx-submenu {
  display: none;
  position: absolute;
  top: -5px;
  left: 100%;
  min-width: 130px;
  padding: 4px 0;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: 4px;
  box-shadow: var(--el-box-shadow-light);
}

.ctx-item-sub:hover .ctx-submenu {
  display: block;
}
</style>

<style lang="scss">
/* 右键菜单 teleport 到 body，不能 scoped */
.ctx-menu {
  color: var(--el-text-color-primary);
}
</style>

