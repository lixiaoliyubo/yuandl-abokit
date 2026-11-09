<!--
  子组件：应用管理面板
  用途：应用管理标签页（搜索 / 系统应用开关 / 启动停止清数据卸载 / APK 安装）
-->
<script setup lang="ts">
import { computed, reactive, ref, watch } from "vue";
import {
  Box,
  ChatDotSquare,
  MoreFilled,
  Refresh,
  Search,
  Upload,
} from "@element-plus/icons-vue";
import { hostApi } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { AdbApkPayload, AdbDevicePayload } from "@/api/messages";

defineOptions({ name: "AdbAppsPanel" });

/** 组件属性 */
const props = defineProps<{
  /** 当前设备（未选择时为 null） */
  device: AdbDevicePayload | null;
  /** 应用列表（父组件持有，刷新结果会回写） */
  apps: AdbApkPayload[];
  /** 是否显示系统应用 */
  showSystemApps: boolean;
  /** 安装是否进行中 */
  installRunning: boolean;
}>();

/** 组件事件 */
const emit = defineEmits<{
  /** 系统应用开关变化 */
  (e: "update:showSystemApps", value: boolean): void;
  /** 应用列表刷新完成 */
  (e: "update:apps", value: AdbApkPayload[]): void;
}>();

const { t } = useI18n();

/** 搜索关键字 */
const keyword = ref("");
/** 是否正在刷新列表 */
const loading = ref(false);
/** 待安装的 APK 路径 */
const apkPath = ref("");
/** 是否覆盖安装 */
const reinstall = ref(false);
/** 是否正在安装 */
const installing = ref(false);
/** 应用图标缓存：图标路径 → dataUrl（后台补全后路径会变，按路径缓存才能刷新） */
const iconCache = reactive<Record<string, string>>({});

/** 设备是否可用 */
const available = computed(() => !!props.device && props.device.state === 2);

/** 过滤后的应用列表 */
const filteredApps = computed(() => {
  const key = keyword.value.trim().toLowerCase();
  if (!key) return props.apps;
  return props.apps.filter(
    (app) =>
      app.appName.toLowerCase().includes(key) ||
      app.packageName.toLowerCase().includes(key),
  );
});

/**
 * 加载应用图标（宿主返回本地文件路径，需转成 dataUrl 才能显示）。
 * @param app 应用信息
 */
async function loadIcon(app: AdbApkPayload): Promise<void> {
  const icon = app.icon;
  if (!icon || iconCache[icon]) return;
  try {
    // 宿主可能直接返回 dataUrl / 裸 base64，也可能返回本地绝对路径
    if (icon.startsWith("data:")) {
      iconCache[icon] = icon;
      return;
    }
    if (icon.includes("/") || icon.includes("\\") || icon.includes(":")) {
      const result = await hostApi.file.readBase64(icon);
      iconCache[icon] = `data:${result.mimeType};base64,${result.base64}`;
      return;
    }
    iconCache[icon] = `data:image/png;base64,${icon}`;
  } catch {
    // 图标读不到就留空，不影响主流程
  }
}

/**
 * 刷新应用列表。
 * @param showSystem 是否包含系统应用；默认取当前开关值（切换开关时需显式传入）
 */
async function refreshApps(showSystem = props.showSystemApps): Promise<void> {
  if (!props.device || loading.value) return;
  loading.value = true;
  try {
    const result = await hostApi.adb.refreshApps(props.device.id, showSystem);
    emit("update:apps", result.apps);
    // 预加载前若干个图标，避免整屏空白
    result.apps.slice(0, 40).forEach((app) => void loadIcon(app));
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    loading.value = false;
  }
}

/** 切换系统应用显示（切换后自动按新值刷新） */
async function toggleSystem(value: boolean): Promise<void> {
  emit("update:showSystemApps", value);
  await refreshApps(value);
}

/** 选择待安装的 APK */
async function chooseApk(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.adb.apps.chooseApk"),
      filter: "APK (*.apk)|*.apk|所有文件 (*.*)|*.*",
    });
    if (picked.canceled || picked.paths.length === 0) return;
    apkPath.value = picked.paths[0];
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 安装 APK 到当前设备 */
async function installApk(): Promise<void> {
  if (!props.device || !apkPath.value || installing.value) return;
  installing.value = true;
  try {
    await hostApi.adb.installApk(props.device.id, apkPath.value, reinstall.value);
    ElMessage.success(t("pages.adb.apps.installDone"));
    await refreshApps();
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    installing.value = false;
  }
}

/** 应用操作命令的合法取值 */
type AppCommand = "start" | "stop" | "clear" | "uninstall";

/**
 * 下拉菜单命令入口（把模板里的字符串收敛成联合类型）。
 * @param app 目标应用
 * @param command 下拉菜单命令
 */
async function handleCommand(app: AdbApkPayload, command: string): Promise<void> {
  await onAppCommand(app, command as AppCommand);
}

/** 执行应用操作（启动 / 停止 / 清数据 / 卸载） */
async function onAppCommand(
  app: AdbApkPayload,
  command: AppCommand,
): Promise<void> {
  if (!props.device) return;
  try {
    if (command === "uninstall") {
      await ElMessageBox.confirm(
        t("pages.adb.apps.confirmUninstall", { name: app.appName }),
        t("pages.adb.apps.uninstall"),
        { type: "warning" },
      );
      await hostApi.adb.uninstallApk(props.device.id, app.packageName);
      ElMessage.success(t("pages.adb.apps.uninstallDone"));
    } else if (command === "clear") {
      await ElMessageBox.confirm(
        t("pages.adb.apps.confirmClear", { name: app.appName }),
        t("pages.adb.apps.clear"),
        { type: "warning" },
      );
      await hostApi.adb.appAction(props.device.id, app.packageName, "clear");
    } else {
      await hostApi.adb.appAction(props.device.id, app.packageName, command);
    }
    await refreshApps();
  } catch (cause) {
    if (cause !== "cancel") ElMessage.warning(formatHostError(cause));
  }
}

/** 应用图标地址（触发懒加载） */
function iconSrc(app: AdbApkPayload): string {
  const icon = app.icon;
  if (!icon) return "";
  const cached = iconCache[icon];
  if (cached) return cached;
  void loadIcon(app);
  return "";
}

// 设备切换时清空搜索与图标缓存，并自动刷新一次（首次挂载也执行）
watch(
  () => props.device?.id,
  () => {
    keyword.value = "";
    Object.keys(iconCache).forEach((key) => delete iconCache[key]);
    // 已有该设备的应用数据时不重复刷新（切标签页会重建本组件）
    if (available.value && props.apps.length === 0) void refreshApps();
  },
  { immediate: true },
);

// 后台补全完成后图标才可用，列表变化时补载图标
watch(
  () => props.apps,
  (apps) => {
    apps.slice(0, 80).forEach((app) => void loadIcon(app));
  },
);
</script>

<template>
  <div v-if="!props.device" class="adb-panel">
    <div class="adb-card">
      <div class="adb-empty">
        <el-icon class="adb-empty__icon"><Box /></el-icon>
        {{ t("pages.adb.apps.noDevice") }}
      </div>
    </div>
  </div>

  <div v-else class="adb-panel apps">
    <div class="adb-card apps-card">
      <div class="apps-toolbar">
        <el-input
          v-model="keyword"
          size="small"
          class="search"
          :prefix-icon="Search"
          :placeholder="t('pages.adb.apps.search')"
          clearable
        />
        <el-switch
          :model-value="props.showSystemApps"
          size="small"
          :active-text="t('pages.adb.apps.showSystem')"
          @update:model-value="toggleSystem"
        />
        <el-button
          size="small"
          :icon="Refresh"
          :loading="loading"
          :disabled="!available"
          @click="refreshApps"
        >
          {{ t('pages.adb.apps.refresh') }}
        </el-button>
        <el-button size="small" type="primary" plain :icon="Upload" @click="chooseApk">
          {{ t('pages.adb.apps.install') }}
        </el-button>
        <span class="count">
          {{ t('pages.adb.apps.count', { count: filteredApps.length }) }}
        </span>
      </div>

      <div class="adb-scroll app-list">
        <div
          v-for="app in filteredApps"
          :key="app.packageName"
          class="app-row"
        >
          <img v-if="iconSrc(app)" class="app-row__icon" :src="iconSrc(app)" alt="" />
          <div v-else class="app-row__icon app-row__icon--empty">
            <el-icon><Box /></el-icon>
          </div>
          <div class="app-row__main">
            <div class="app-row__name">
              {{ app.appName }}
              <el-tag v-if="app.isSystem" size="small" type="info" effect="plain">
                {{ t('pages.adb.apps.system') }}
              </el-tag>
            </div>
            <div class="app-row__package adb-mono">{{ app.packageName }}</div>
          </div>
          <div class="app-row__version">
            {{ t('pages.adb.apps.version', { version: app.versionName || '—' }) }}
          </div>
          <el-dropdown
            trigger="click"
            :disabled="!available"
            @command="handleCommand(app, $event)"
          >
            <el-button size="small" text :icon="MoreFilled" />
            <template #dropdown>
              <el-dropdown-menu>
                <el-dropdown-item command="start">{{ t('pages.adb.apps.start') }}</el-dropdown-item>
                <el-dropdown-item command="stop">{{ t('pages.adb.apps.stop') }}</el-dropdown-item>
                <el-dropdown-item command="clear">{{ t('pages.adb.apps.clear') }}</el-dropdown-item>
                <el-dropdown-item command="uninstall" divided>
                  {{ t('pages.adb.apps.uninstall') }}
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>
        </div>
        <div v-if="filteredApps.length === 0" class="adb-empty">
          <el-icon class="adb-empty__icon"><ChatDotSquare /></el-icon>
          {{ loading ? t('pages.adb.apps.loading') : t('pages.adb.apps.empty') }}
        </div>
      </div>
    </div>

    <!-- 底部安装条（一行式操作区，不再套卡片） -->
    <div class="adb-strip install-bar">
      <div class="install-bar__label">{{ t('pages.adb.apps.installBar') }}</div>
      <el-input
        v-model="apkPath"
        size="small"
        class="install-bar__path adb-mono"
        :placeholder="t('pages.adb.apps.apkPath')"
        readonly
      />
      <el-button size="small" @click="chooseApk">
        {{ t('pages.adb.apps.chooseApk') }}
      </el-button>
      <el-checkbox v-model="reinstall" size="small">
        {{ t('pages.adb.apps.reinstall') }}
      </el-checkbox>
      <el-button
        size="small"
        type="primary"
        :loading="installing || props.installRunning"
        :disabled="!available || !apkPath"
        @click="installApk"
      >
        {{ t('pages.adb.apps.doInstall') }}
      </el-button>
    </div>
  </div>
</template>

<style lang="scss" scoped>
@use "./adb-shared.scss" as *;

.apps {
  min-height: 0;
  // 面板内整体不滚动：列表区域自己滚，安装条固定在底部
  overflow: hidden;
}

.apps-card {
  flex: 1 1 auto;
  min-height: 0;
}

.apps-toolbar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border-bottom: 1px solid var(--ydl-surface-border);
  flex: none;
}

.apps-toolbar :deep(.el-button + .el-button) {
  margin-left: 0;
}

.search {
  width: 240px;
  flex: none;
}

.count {
  margin-left: auto;
  font-size: 12px;
  color: var(--ydl-text-secondary);
}

.app-list {
  flex: 1;
  min-height: 0;
  padding: var(--ydl-space-1) var(--ydl-space-2) var(--ydl-space-2);
}

.app-row {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-3);
  padding: 8px var(--ydl-space-2);
  border-radius: var(--ydl-radius-md);
}

.app-row:hover {
  background: var(--ydl-surface-sunken);
}

.app-row__icon {
  width: 30px;
  height: 30px;
  flex: none;
  border-radius: var(--ydl-radius-md);
  object-fit: cover;
}

.app-row__icon--empty {
  display: flex;
  align-items: center;
  justify-content: center;
  background: var(--ydl-surface-sunken);
  color: var(--ydl-text-placeholder);
}

.app-row__main {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.app-row__name {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  font-size: 13px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.app-row__package {
  font-size: 11px;
  color: var(--ydl-text-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.app-row__version {
  flex: none;
  font-size: 12px;
  color: var(--ydl-text-secondary);
}

.install-bar {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  flex: none;
}

.install-bar__label {
  font-size: 13px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  flex: none;
}

.install-bar__path {
  flex: 1;
  min-width: 160px;
}

@media (max-width: 900px) {
  .search {
    width: 160px;
  }
}
</style>
