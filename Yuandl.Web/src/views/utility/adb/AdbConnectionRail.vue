<!--
  子组件：ADB 连接栏
  用途：左侧设备连接区（连接方式、设备列表、ADB 服务入口）
-->
<script setup lang="ts">
import { computed, ref } from "vue";
import { ArrowRight, Connection, Link, Refresh, Setting, Warning } from "@element-plus/icons-vue";
import type { AdbDevicePayload } from "@/api/messages";

defineOptions({ name: "AdbConnectionRail" });

/** 组件属性 */
const props = defineProps<{
  /** 设备列表 */
  devices: AdbDevicePayload[];
  /** 当前选中设备序列号 */
  selectedId: string;
  /** ADB 服务是否可用（有设备或检测到 adb 路径） */
  serviceReady: boolean;
  /** ADB 可执行文件路径 */
  adbPath: string;
  /** 环境安装是否进行中 */
  installRunning: boolean;
}>();

/** 组件事件 */
const emit = defineEmits<{
  /** 选择设备 */
  (e: "select", deviceId: string): void;
  /** 刷新设备 */
  (e: "refresh"): void;
  /** 检查环境 */
  (e: "checkEnvironment"): void;
  /** 安装环境（进行中时为取消） */
  (e: "installEnvironment"): void;
  /** 打开 ADB 设置 */
  (e: "openSettings"): void;
  /** 打开帮助与诊断 */
  (e: "openDiagnostics"): void;
}>();

const { t } = useI18n();

/** 连接方式：USB（本地序列号）/ 无线调试（ip:port 序列号） */
const mode = ref<"usb" | "wireless">("usb");

/** 是否为无线调试设备（adb 序列号形如 192.168.1.5:5555） */
function isWireless(device: AdbDevicePayload): boolean {
  return device.id.includes(":");
}

/** USB 设备列表 */
const usbDevices = computed(() => props.devices.filter((d) => !isWireless(d)));

/** 无线调试设备列表 */
const wirelessDevices = computed(() => props.devices.filter(isWireless));

/** 当前连接方式对应的设备列表 */
const visibleDevices = computed(() =>
  mode.value === "usb" ? usbDevices.value : wirelessDevices.value,
);

/** 在线状态（2 = 在线） */
function isOnline(device: AdbDevicePayload): boolean {
  return device.state === 2;
}

/** 设备显示名称 */
function deviceName(device: AdbDevicePayload): string {
  return device.displayName || device.name || device.id;
}

/** ADB 服务状态文案 */
const serviceText = computed(() =>
  props.serviceReady
    ? t("pages.adb.layout.serviceRunning")
    : t("pages.adb.layout.serviceUnknown"),
);
</script>

<template>
  <aside class="rail">
    <!-- 品牌块 -->
    <div class="rail__brand">
      <div class="rail__brand-icon">
        <el-icon><Link /></el-icon>
      </div>
      <div class="rail__brand-text">
        <div class="rail__brand-title">{{ t("pages.adb.layout.brandTitle") }}</div>
        <div class="rail__brand-sub">{{ t("pages.adb.layout.brandSubtitle") }}</div>
      </div>
    </div>

    <!-- 连接方式 -->
    <div class="rail__section-label">{{ t("pages.adb.layout.connectionMode") }}</div>
    <div class="rail__modes">
      <button
        class="rail__mode"
        :class="{ 'rail__mode--active': mode === 'usb' }"
        type="button"
        @click="mode = 'usb'"
      >
        <el-icon><Connection /></el-icon>
        <span>{{ t("pages.adb.layout.modeUsb") }}</span>
        <span class="rail__mode-count">{{ usbDevices.length }}</span>
        <el-icon v-if="mode === 'usb'" class="rail__mode-arrow"><ArrowRight /></el-icon>
      </button>
      <button
        class="rail__mode"
        :class="{ 'rail__mode--active': mode === 'wireless' }"
        type="button"
        @click="mode = 'wireless'"
      >
        <el-icon><Connection /></el-icon>
        <span>{{ t("pages.adb.layout.modeWireless") }}</span>
        <span class="rail__mode-count">{{ wirelessDevices.length }}</span>
        <el-icon v-if="mode === 'wireless'" class="rail__mode-arrow"><ArrowRight /></el-icon>
      </button>
    </div>

    <!-- 设备列表 -->
    <div class="rail__list-head">
      <span class="rail__section-label">{{ t("pages.adb.layout.deviceList") }}</span>
      <el-tooltip :content="t('pages.adb.layout.refresh')" placement="top">
        <el-button
          text
          circle
          size="small"
          :icon="Refresh"
          @click="emit('refresh')"
        />
      </el-tooltip>
    </div>
    <div class="rail__devices adb-scroll">
      <button
        v-for="device in visibleDevices"
        :key="device.id"
        class="rail__device"
        :class="{ 'rail__device--active': device.id === props.selectedId }"
        type="button"
        @click="emit('select', device.id)"
      >
        <span class="adb-dot" :class="{ 'adb-dot--online': isOnline(device) }" />
        <span class="rail__device-text">
          <span class="rail__device-name">{{ deviceName(device) }}</span>
          <span class="rail__device-id adb-mono">{{ device.id }}</span>
        </span>
      </button>
      <div v-if="visibleDevices.length === 0" class="rail__empty">
        {{ t("pages.adb.layout.noDevices") }}
      </div>
    </div>

    <!-- 底部：服务状态与入口 -->
    <div class="rail__footer">
      <div class="rail__service">
        <span
          class="adb-dot"
          :class="{ 'adb-dot--online': props.serviceReady }"
        />
        <span class="rail__service-name">{{ t("pages.adb.layout.adbService") }}</span>
        <span class="rail__service-state">{{ serviceText }}</span>
      </div>
      <div class="rail__path adb-mono" :title="props.adbPath">
        {{ props.adbPath || "—" }}
      </div>
      <div class="rail__actions">
        <button class="rail__action" type="button" @click="emit('openSettings')">
          <el-icon><Setting /></el-icon>
          <span>{{ t("pages.adb.layout.adbSettings") }}</span>
        </button>
        <button
          class="rail__action"
          type="button"
          @click="emit('openDiagnostics')"
        >
          <el-icon><Warning /></el-icon>
          <span>{{ t("pages.adb.layout.helpDiagnostics") }}</span>
        </button>
      </div>
    </div>
  </aside>
</template>

<style lang="scss" scoped>
@use "./adb-shared.scss" as *;

.rail {
  display: flex;
  flex-direction: column;
  width: 192px;
  flex: none;
  min-height: 0;
  padding: var(--ydl-space-3);
  gap: var(--ydl-space-2);
  background: var(--ydl-surface);
  border-right: 1px solid var(--ydl-surface-border);
  overflow: hidden;
}

.rail__brand {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2) var(--ydl-space-1) var(--ydl-space-3);
}

.rail__brand-icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 30px;
  flex: none;
  border-radius: var(--ydl-radius-lg);
  background: var(--el-color-primary);
  color: var(--ydl-text-inverted);
  font-size: 16px;
}

.rail__brand-text {
  min-width: 0;
}

.rail__brand-title {
  font-size: 14px;
  font-weight: 700;
  color: var(--ydl-text-primary);
  line-height: 1.2;
}

.rail__brand-sub {
  font-size: 11px;
  color: var(--ydl-text-secondary);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.rail__section-label {
  font-size: 11px;
  font-weight: 600;
  letter-spacing: 0.04em;
  color: var(--ydl-text-placeholder);
  padding: 0 var(--ydl-space-1);
}

.rail__modes {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.rail__mode {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  width: 100%;
  padding: var(--ydl-space-2);
  border: none;
  border-radius: var(--ydl-radius-lg);
  background: transparent;
  color: var(--ydl-text-regular);
  font-size: 12px;
  cursor: pointer;
  text-align: left;
  transition: background 0.15s ease, color 0.15s ease;
}

.rail__mode:hover {
  background: var(--ydl-surface-sunken);
}

.rail__mode--active {
  background: var(--el-color-primary-light-9);
  color: var(--el-color-primary);
  font-weight: 600;
}

.rail__mode span:nth-child(2) {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rail__mode-count {
  font-size: 11px;
  padding: 0 6px;
  border-radius: var(--ydl-radius-full);
  background: var(--ydl-surface-sunken);
  color: var(--ydl-text-secondary);
}

.rail__mode-arrow {
  font-size: 11px;
  color: var(--el-color-primary);
}

.rail__list-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding-right: var(--ydl-space-1);
  margin-top: var(--ydl-space-1);
}

.rail__devices {
  flex: 1;
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-height: 0;
}

.rail__device {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2);
  border: 1px solid transparent;
  border-radius: var(--ydl-radius-lg);
  background: transparent;
  cursor: pointer;
  text-align: left;
  transition: background 0.15s ease, border-color 0.15s ease;
}

.rail__device:hover {
  background: var(--ydl-surface-sunken);
}

.rail__device--active {
  background: var(--el-color-primary-light-9);
  border-color: var(--el-color-primary-light-7);
}

.rail__device-text {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.rail__device-name {
  font-size: 12px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rail__device-id {
  font-size: 10px;
  color: var(--ydl-text-placeholder);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rail__empty {
  padding: var(--ydl-space-3) var(--ydl-space-1);
  font-size: 12px;
  color: var(--ydl-text-placeholder);
}

.rail__footer {
  border-top: 1px solid var(--ydl-surface-border);
  padding-top: var(--ydl-space-2);
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.rail__service {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: 0 var(--ydl-space-1);
}

.rail__service-name {
  font-size: 12px;
  color: var(--ydl-text-regular);
}

.rail__service-state {
  margin-left: auto;
  font-size: 11px;
  color: var(--ydl-text-secondary);
}

.rail__path {
  font-size: 10px;
  color: var(--ydl-text-placeholder);
  padding: 0 var(--ydl-space-1);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rail__actions {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.rail__action {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  width: 100%;
  padding: var(--ydl-space-2);
  border: none;
  border-radius: var(--ydl-radius-lg);
  background: transparent;
  color: var(--ydl-text-secondary);
  font-size: 12px;
  cursor: pointer;
  text-align: left;
}

.rail__action:hover {
  background: var(--ydl-surface-sunken);
  color: var(--ydl-text-primary);
}
</style>
