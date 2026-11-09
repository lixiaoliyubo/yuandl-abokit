<!--
  子组件：文件管理面板
  用途：文件管理标签页（设备目录 ⇄ 电脑目录，上传/下载/新建/删除/重命名）
-->
<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import {
  ArrowUp,
  Delete,
  Document,
  Download,
  EditPen,
  Folder,
  FolderAdd,
  FolderOpened,
  Refresh,
  Upload,
} from "@element-plus/icons-vue";
import { hostApi } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { AdbDeviceFilePayload, AdbDevicePayload } from "@/api/messages";
import type { FileEntry } from "@/types/host";
import {
  formatSize,
  joinDevicePath,
  parentDevicePath,
} from "./adb-utils";

defineOptions({ name: "AdbFilePanel" });

/** 组件属性 */
const props = defineProps<{
  /** 当前设备（未选择时为 null） */
  device: AdbDevicePayload | null;
}>();

const { t } = useI18n();

/** 设备侧当前路径与输入框 */
const devicePath = ref("/sdcard");
const devicePathInput = ref("/sdcard");
/** 设备目录项 */
const deviceEntries = ref<AdbDeviceFilePayload[]>([]);
/** 设备侧当前选中项 */
const deviceSelected = ref<AdbDeviceFilePayload | null>(null);
/** 设备目录加载态 */
const deviceLoading = ref(false);

/** 电脑侧当前路径与输入框 */
const pcPath = ref("");
const pcPathInput = ref("");
/** 电脑目录项 */
const pcEntries = ref<FileEntry[]>([]);
/** 电脑侧当前选中项 */
const pcSelected = ref<FileEntry | null>(null);
/** 电脑目录加载态 */
const pcLoading = ref(false);

/** 设备是否可用 */
const available = computed(() => !!props.device && props.device.state === 2);

/** 设备路径面包屑（按 `/` 逐级累计） */
const breadcrumbs = computed(() => {
  const segments = devicePath.value.split("/").filter(Boolean);
  return segments.map((segment, index) => ({
    label: segment,
    path: `/${segments.slice(0, index + 1).join("/")}`,
  }));
});

/**
 * 加载设备目录。
 * @param path 目标目录；不传则重新加载当前目录
 */
async function loadDevice(path = devicePath.value): Promise<void> {
  if (!props.device || !available.value) {
    deviceEntries.value = [];
    return;
  }
  deviceLoading.value = true;
  try {
    const result = await hostApi.adb.listFiles(props.device.id, path);
    devicePath.value = result.path || path;
    devicePathInput.value = devicePath.value;
    deviceEntries.value = result.entries;
    deviceSelected.value = null;
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    deviceLoading.value = false;
  }
}

/**
 * 加载电脑目录。
 * @param path 目标目录
 */
async function loadPc(path = pcPath.value): Promise<void> {
  if (!path) return;
  pcLoading.value = true;
  try {
    const result = await hostApi.file.list(path);
    pcPath.value = result.path || path;
    pcPathInput.value = pcPath.value;
    pcEntries.value = result.entries;
    pcSelected.value = null;
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    pcLoading.value = false;
  }
}

/** 回车跳转设备目录 */
async function goDevicePath(): Promise<void> {
  const target = devicePathInput.value.trim() || "/sdcard";
  await loadDevice(target);
}

/** 回车跳转电脑目录 */
async function goPcPath(): Promise<void> {
  const target = pcPathInput.value.trim();
  if (target) await loadPc(target);
}

/** 双击设备目录项：目录则进入，文件则仅选中 */
async function onDeviceDblClick(entry: AdbDeviceFilePayload): Promise<void> {
  if (!entry.isDirectory) return;
  await loadDevice(joinDevicePath(devicePath.value, entry.name));
}

/** 双击电脑目录项：目录则进入 */
async function onPcDblClick(entry: FileEntry): Promise<void> {
  if (!entry.isDirectory) return;
  await loadPc(entry.fullPath);
}

/** 选择电脑目录（系统对话框） */
async function choosePcFolder(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title: t("pages.adb.files.chooseFolder"),
      initialDirectory: pcPath.value || undefined,
    });
    if (picked.canceled || !picked.path) return;
    await loadPc(picked.path);
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 在设备当前目录新建文件夹 */
async function createFolder(): Promise<void> {
  if (!props.device) return;
  try {
    const result = await ElMessageBox.prompt(
      t("pages.adb.files.folderName"),
      t("pages.adb.files.newFolderTitle"),
      {
        inputPattern: /\S+/,
        inputErrorMessage: t("pages.adb.files.namePlaceholder"),
      },
    );
    const name = result.value.trim();
    await hostApi.adb.createFolder(
      props.device.id,
      joinDevicePath(devicePath.value, name),
    );
    ElMessage.success(t("pages.adb.files.created"));
    await loadDevice();
  } catch (cause) {
    // 用户取消 prompt 时 cause 为 "cancel"，不提示
    if (cause !== "cancel") ElMessage.warning(formatHostError(cause));
  }
}

/** 删除设备侧选中项 */
async function deleteSelected(): Promise<void> {
  if (!props.device || !deviceSelected.value) {
    ElMessage.warning(t("pages.adb.files.selectFirst"));
    return;
  }
  try {
    await ElMessageBox.confirm(
      t("pages.adb.files.confirmDelete", { name: deviceSelected.value.name }),
      t("pages.adb.files.deleteTitle"),
      { type: "warning" },
    );
    await hostApi.adb.deletePath(
      props.device.id,
      joinDevicePath(devicePath.value, deviceSelected.value.name),
    );
    ElMessage.success(t("pages.adb.files.deleted"));
    await loadDevice();
  } catch (cause) {
    if (cause !== "cancel") ElMessage.warning(formatHostError(cause));
  }
}

/** 重命名设备侧选中项 */
async function renameSelected(): Promise<void> {
  if (!props.device || !deviceSelected.value) {
    ElMessage.warning(t("pages.adb.files.selectFirst"));
    return;
  }
  try {
    const oldName = deviceSelected.value.name;
    const result = await ElMessageBox.prompt(
      t("pages.adb.files.namePlaceholder"),
      t("pages.adb.files.renameTitle"),
      { inputValue: oldName, inputPattern: /\S+/ },
    );
    const newName = result.value.trim();
    if (newName === oldName) return;
    await hostApi.adb.renamePath(
      props.device.id,
      joinDevicePath(devicePath.value, oldName),
      joinDevicePath(devicePath.value, newName),
    );
    ElMessage.success(t("pages.adb.files.renamed"));
    await loadDevice();
  } catch (cause) {
    if (cause !== "cancel") ElMessage.warning(formatHostError(cause));
  }
}

/** 把设备侧选中文件下载到电脑当前目录 */
async function downloadSelected(): Promise<void> {
  if (!props.device || !deviceSelected.value) {
    ElMessage.warning(t("pages.adb.files.selectFirst"));
    return;
  }
  if (!pcPath.value) {
    ElMessage.warning(t("pages.adb.files.chooseFolder"));
    return;
  }
  try {
    const target = `${pcPath.value}\\${deviceSelected.value.name}`;
    await hostApi.adb.pull(
      props.device.id,
      target,
      joinDevicePath(devicePath.value, deviceSelected.value.name),
    );
    ElMessage.success(t("pages.adb.files.downloaded", { path: target }));
    await loadPc();
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 把电脑侧选中文件上传到设备当前目录 */
async function uploadSelected(): Promise<void> {
  if (!props.device || !pcSelected.value) {
    ElMessage.warning(t("pages.adb.files.selectFirst"));
    return;
  }
  try {
    await hostApi.adb.push(
      props.device.id,
      pcSelected.value.fullPath,
      joinDevicePath(devicePath.value, pcSelected.value.name),
    );
    ElMessage.success(t("pages.adb.files.uploaded"));
    await loadDevice();
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

// 设备切换时重置设备目录
watch(
  () => props.device?.id,
  () => {
    devicePath.value = "/sdcard";
    devicePathInput.value = "/sdcard";
    deviceSelected.value = null;
    if (available.value) void loadDevice("/sdcard");
    else deviceEntries.value = [];
  },
);

onMounted(async () => {
  // 电脑侧默认落在桌面，取不到则回落到用户目录
  try {
    const desktop = await hostApi.file.getSpecialFolder("Desktop");
    await loadPc(desktop.path);
  } catch {
    try {
      const profile = await hostApi.file.getSpecialFolder("UserProfile");
      await loadPc(profile.path);
    } catch {
      // 取不到特殊目录就留空，等用户手动选择
    }
  }
  if (available.value) await loadDevice("/sdcard");
});
</script>

<template>
  <div v-if="!props.device" class="adb-panel">
    <div class="adb-card">
      <div class="adb-empty">
        <el-icon class="adb-empty__icon"><FolderOpened /></el-icon>
        {{ t("pages.adb.files.noDevice") }}
      </div>
    </div>
  </div>

  <div v-else class="file-grid">
    <!-- 设备文件 -->
    <div class="adb-card file-col">
      <div class="adb-card__head">
        <span class="adb-card__title">{{ t("pages.adb.files.deviceTitle") }}</span>
        <span class="adb-card__spacer" />
        <el-tooltip :content="t('pages.adb.files.up')" placement="top">
          <el-button
            text
            circle
            size="small"
            :icon="ArrowUp"
            :disabled="!available"
            @click="loadDevice(parentDevicePath(devicePath))"
          />
        </el-tooltip>
        <el-tooltip :content="t('pages.adb.files.refresh')" placement="top">
          <el-button
            text
            circle
            size="small"
            :icon="Refresh"
            :loading="deviceLoading"
            :disabled="!available"
            @click="loadDevice()"
          />
        </el-tooltip>
      </div>

      <div class="path-bar">
        <el-input
          v-model="devicePathInput"
          size="small"
          class="path-input adb-mono"
          :placeholder="t('pages.adb.files.pathPlaceholder')"
          :disabled="!available"
          @keyup.enter="goDevicePath"
        />
      </div>

      <div class="crumb">
        <button class="crumb__item" type="button" @click="loadDevice('/sdcard')">
          sdcard
        </button>
        <template v-for="crumb in breadcrumbs" :key="crumb.path">
          <span class="crumb__sep">/</span>
          <button class="crumb__item" type="button" @click="loadDevice(crumb.path)">
            {{ crumb.label }}
          </button>
        </template>
      </div>

      <div class="adb-toolbar file-toolbar">
        <el-button size="small" :icon="FolderAdd" :disabled="!available" @click="createFolder">
          {{ t("pages.adb.files.newFolder") }}
        </el-button>
        <el-button
          size="small"
          :icon="EditPen"
          :disabled="!deviceSelected"
          @click="renameSelected"
        >
          {{ t("pages.adb.files.rename") }}
        </el-button>
        <el-button
          size="small"
          type="danger"
          plain
          :icon="Delete"
          :disabled="!deviceSelected"
          @click="deleteSelected"
        >
          {{ t("pages.adb.files.delete") }}
        </el-button>
        <el-button
          size="small"
          type="primary"
          plain
          :icon="Download"
          :disabled="!deviceSelected || deviceSelected.isDirectory"
          @click="downloadSelected"
        >
          {{ t("pages.adb.files.download") }}
        </el-button>
      </div>

      <div class="adb-scroll file-list">
        <button
          v-for="entry in deviceEntries"
          :key="entry.name"
          class="file-row"
          :class="{ 'file-row--active': deviceSelected?.name === entry.name }"
          type="button"
          @click="deviceSelected = entry"
          @dblclick="onDeviceDblClick(entry)"
        >
          <el-icon class="file-row__icon" :class="{ 'file-row__icon--dir': entry.isDirectory }">
            <Folder v-if="entry.isDirectory" />
            <Document v-else />
          </el-icon>
          <span class="file-row__name">{{ entry.name }}</span>
          <span class="file-row__size">
            {{ entry.isDirectory ? "—" : formatSize(entry.size) }}
          </span>
        </button>
        <div v-if="deviceEntries.length === 0" class="adb-empty">
          {{ deviceLoading ? t("pages.adb.files.loading") : t("pages.adb.files.empty") }}
        </div>
      </div>
    </div>

    <!-- 电脑文件 -->
    <div class="adb-card file-col">
      <div class="adb-card__head">
        <span class="adb-card__title">{{ t("pages.adb.files.pcTitle") }}</span>
        <span class="adb-card__spacer" />
        <el-button size="small" :icon="FolderOpened" @click="choosePcFolder">
          {{ t("pages.adb.files.chooseFolder") }}
        </el-button>
        <el-tooltip :content="t('pages.adb.files.refresh')" placement="top">
          <el-button
            text
            circle
            size="small"
            :icon="Refresh"
            :loading="pcLoading"
            @click="loadPc()"
          />
        </el-tooltip>
      </div>

      <div class="path-bar">
        <el-input
          v-model="pcPathInput"
          size="small"
          class="path-input adb-mono"
          :placeholder="t('pages.adb.files.pathPlaceholder')"
          @keyup.enter="goPcPath"
        />
      </div>

      <div class="adb-toolbar file-toolbar">
        <el-button
          size="small"
          type="primary"
          :icon="Upload"
          :disabled="!pcSelected || pcSelected.isDirectory || !available"
          @click="uploadSelected"
        >
          {{ t("pages.adb.files.upload") }}
        </el-button>
      </div>

      <div class="adb-scroll file-list">
        <button
          v-for="entry in pcEntries"
          :key="entry.fullPath"
          class="file-row"
          :class="{ 'file-row--active': pcSelected?.fullPath === entry.fullPath }"
          type="button"
          @click="pcSelected = entry"
          @dblclick="onPcDblClick(entry)"
        >
          <el-icon class="file-row__icon" :class="{ 'file-row__icon--dir': entry.isDirectory }">
            <Folder v-if="entry.isDirectory" />
            <Document v-else />
          </el-icon>
          <span class="file-row__name">{{ entry.name }}</span>
          <span class="file-row__size">
            {{ entry.isDirectory ? "—" : formatSize(entry.size) }}
          </span>
        </button>
        <div v-if="pcEntries.length === 0" class="adb-empty">
          {{ pcLoading ? t("pages.adb.files.loading") : t("pages.adb.files.empty") }}
        </div>
      </div>
    </div>
  </div>
</template>

<style lang="scss" scoped>
@use "./adb-shared.scss" as *;

.file-grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: var(--ydl-space-3);
  min-height: 0;
  height: 100%;
}

.file-col {
  min-height: 0;
}

.path-bar {
  padding: var(--ydl-space-2) var(--ydl-space-3) 0;
}

.path-input :deep(.el-input__inner) {
  font-size: 12px;
}

.crumb {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 2px;
  padding: var(--ydl-space-1) var(--ydl-space-3) 0;
}

.crumb__item {
  border: none;
  background: transparent;
  color: var(--ydl-text-secondary);
  font-size: 11px;
  cursor: pointer;
  padding: 1px 3px;
  border-radius: var(--ydl-radius-xs);
}

.crumb__item:hover {
  background: var(--ydl-surface-sunken);
  color: var(--el-color-primary);
}

.crumb__sep {
  font-size: 11px;
  color: var(--ydl-text-disabled);
}

.file-toolbar {
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border-bottom: 1px solid var(--ydl-surface-border);
}

.file-toolbar :deep(.el-button) {
  margin-left: 0;
}

.file-list {
  flex: 1;
  min-height: 0;
  padding: var(--ydl-space-1) var(--ydl-space-2) var(--ydl-space-2);
}

.file-row {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  width: 100%;
  padding: 6px var(--ydl-space-2);
  border: 1px solid transparent;
  border-radius: var(--ydl-radius-md);
  background: transparent;
  cursor: pointer;
  text-align: left;
}

.file-row:hover {
  background: var(--ydl-surface-sunken);
}

.file-row--active {
  background: var(--el-color-primary-light-9);
  border-color: var(--el-color-primary-light-7);
}

.file-row__icon {
  font-size: 15px;
  color: var(--ydl-text-placeholder);
  flex: none;
}

.file-row__icon--dir {
  color: var(--el-color-warning);
}

.file-row__name {
  flex: 1;
  min-width: 0;
  font-size: 12px;
  color: var(--ydl-text-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.file-row__size {
  flex: none;
  font-size: 11px;
  color: var(--ydl-text-placeholder);
}

@media (max-width: 1000px) {
  .file-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
