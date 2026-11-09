<!--
  子组件：设备信息面板
  用途：设备信息标签页（横幅 + 4 张指标卡 + 标识表 + 更多信息）
-->
<script setup lang="ts">
import { computed, ref } from "vue";
import {
  Cellphone,
  Coin,
  Cpu,
  Monitor,
  Box,
} from "@element-plus/icons-vue";
import type { AdbDevicePayload } from "@/api/messages";
import AdbMetricCard from "./AdbMetricCard.vue";

defineOptions({ name: "AdbDeviceInfoPanel" });

/** 组件属性 */
const props = defineProps<{
  /** 当前设备（未选择时为 null） */
  device: AdbDevicePayload | null;
}>();

const { t } = useI18n();

/** 是否展开「更多信息」 */
const moreExpanded = ref(false);

/**
 * 把字节数格式化成人类可读文本（B/KB/MB/GB/TB）。
 * 宿主只回原始字节数，单位拼接由前端负责。
 */
function formatSize(bytes: number): string {
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = Number.isFinite(bytes) && bytes > 0 ? bytes : 0;
  let order = 0;
  while (value >= 1024 && order < units.length - 1) {
    value /= 1024;
    order += 1;
  }
  return `${value.toFixed(order === 0 ? 0 : 2)} ${units[order]}`;
}

/** 设备是否在线（2 = 在线） */
const isOnline = computed(() => props.device?.state === 2);

/** 是否为无线调试连接 */
const isWireless = computed(() => !!props.device?.id.includes(":"));

/** 连接方式文案 */
const connectionText = computed(() =>
  isWireless.value
    ? t("pages.adb.info.connectionWireless")
    : t("pages.adb.info.connectionUsb"),
);

/** 系统版本主值（Android 13 这类展示） */
const systemValue = computed(() => {
  const version = props.device?.androidVersion || props.device?.version || "—";
  return `Android ${version}`;
});

/** 系统版本副值（API Level） */
const systemSub = computed(() => `API ${props.device?.apiLevel || "—"}`);

/** 分辨率主值 */
const screenValue = computed(() => props.device?.resolution || "—");

/** 分辨率副值（dpi） */
const screenSub = computed(() =>
  t("pages.adb.info.densityValue", { dpi: props.device?.density || 0 }),
);

/** 电池电量主值 */
const batteryValue = computed(
  () => `${props.device?.batteryLevel ?? 0}%`,
);

/** 电池状态副值 */
const batterySub = computed(() => {
  const map: Record<string, string> = {
    Charging: "pages.adb.info.charging",
    Discharging: "pages.adb.info.discharging",
    NotCharging: "pages.adb.info.notCharging",
    Full: "pages.adb.info.full",
  };
  const key = map[props.device?.batteryStatus ?? ""];
  return key ? t(key) : t("pages.adb.info.batteryUnknown");
});

/** 存储主值（已用 / 总量） */
const storageValue = computed(() =>
  t("pages.adb.info.storageValue", {
    used: formatSize(props.device?.usedStorage ?? 0),
    total: formatSize(props.device?.totalStorage ?? 0),
  }),
);

/** 存储副值（可用空间） */
const storageSub = computed(() =>
  formatSize(props.device?.availableStorage ?? 0),
);

/** CPU 文案：型号（N 核） */
const cpuText = computed(() => {
  const model = props.device?.cpuModel || "—";
  const cores = props.device?.cpuCores ?? 0;
  return `${model}${cores > 0 ? ` (${cores})` : ""}`;
});

/** 内存文案：总量 / 可用 */
const memoryText = computed(
  () =>
    `${formatSize(props.device?.totalMemory ?? 0)} / ${formatSize(
      props.device?.availableMemory ?? 0,
    )}`,
);

/** 系统属性键值对（过滤空值） */
const propertyRows = computed(() =>
  Object.entries(props.device?.properties ?? {}).filter(
    ([, value]) => !!value,
  ),
);
</script>

<template>
  <div v-if="!props.device" class="adb-panel">
    <div class="adb-card">
      <div class="adb-empty">
        <el-icon class="adb-empty__icon"><Cellphone /></el-icon>
        {{ t("pages.adb.info.noDevice") }}
      </div>
    </div>
  </div>

  <div v-else class="adb-panel adb-scroll">
    <!-- 设备横幅 -->
    <div class="banner">
      <div class="banner__icon">
        <el-icon><Cellphone /></el-icon>
      </div>
      <div class="banner__main">
        <div class="banner__title">
          <el-tag
            :type="isOnline ? 'success' : 'info'"
            size="small"
            effect="light"
          >
            {{ isOnline ? t("pages.adb.info.connected") : t("pages.adb.info.disconnected") }}
          </el-tag>
          <span class="banner__model">
            {{ props.device.displayName || props.device.model || props.device.name }}
          </span>
        </div>
        <div class="banner__meta">
          <span>{{ connectionText }}</span>
          <span class="banner__sep">·</span>
          <span>{{ props.device.serialNumber || props.device.id }}</span>
        </div>
      </div>
      <div class="banner__status" :class="{ 'banner__status--bad': !props.device.isConnected }">
        <span class="adb-dot" :class="{ 'adb-dot--online': props.device.isConnected }" />
        {{ props.device.isConnected ? t("pages.adb.info.adbOk") : t("pages.adb.info.adbBad") }}
      </div>
    </div>

    <!-- 指标卡 -->
    <div class="metrics">
      <AdbMetricCard
        :label="t('pages.adb.info.systemVersion')"
        :value="systemValue"
        :sub="systemSub"
        :icon="Box"
        tone="brand"
      />
      <AdbMetricCard
        :label="t('pages.adb.info.screen')"
        :value="screenValue"
        :sub="screenSub"
        :icon="Monitor"
        tone="info"
      />
      <AdbMetricCard
        :label="t('pages.adb.info.battery')"
        :value="batteryValue"
        :sub="batterySub"
        :icon="Coin"
        tone="success"
      />
      <AdbMetricCard
        :label="t('pages.adb.info.storage')"
        :value="storageValue"
        :sub="storageSub"
        :icon="Cpu"
        tone="warning"
      />
    </div>

    <!-- 设备标识（无边框分区，避免只有标题的 head + body 双层） -->
    <div class="adb-section">
      <div class="adb-section__head">
        <span class="adb-strip__title">{{ t("pages.adb.info.identifier") }}</span>
      </div>
      <div class="ident-grid">
        <div class="ident-cell">
          <div class="ident-cell__label">{{ t("pages.adb.info.manufacturer") }}</div>
          <div class="ident-cell__value">{{ props.device.manufacturer || "—" }}</div>
        </div>
        <div class="ident-cell">
          <div class="ident-cell__label">{{ t("pages.adb.info.model") }}</div>
          <div class="ident-cell__value">{{ props.device.model || "—" }}</div>
        </div>
        <div class="ident-cell">
          <div class="ident-cell__label">{{ t("pages.adb.info.serialNumber") }}</div>
          <div class="ident-cell__value adb-mono">
            {{ props.device.serialNumber || props.device.id }}
          </div>
        </div>
        <div class="ident-cell">
          <div class="ident-cell__label">{{ t("pages.adb.info.connection") }}</div>
          <div class="ident-cell__value">{{ connectionText }}</div>
        </div>
      </div>
    </div>

    <!-- 更多信息（标题行即折叠按钮，无卡片外框） -->
    <div class="adb-section">
      <button class="more-head" type="button" @click="moreExpanded = !moreExpanded">
        <span class="adb-strip__title">{{ t("pages.adb.info.moreInfo") }}</span>
        <el-icon class="more-arrow" :class="{ 'more-arrow--open': moreExpanded }">
          <Cpu />
        </el-icon>
      </button>
      <div v-if="moreExpanded" class="more-body">
        <div class="more-row">
          <span class="more-row__label">{{ t("pages.adb.info.cpu") }}</span>
          <span class="more-row__value">{{ cpuText }}</span>
        </div>
        <div class="more-row">
          <span class="more-row__label">{{ t("pages.adb.info.memory") }}</span>
          <span class="more-row__value">{{ memoryText }}</span>
        </div>
        <div class="more-row">
          <span class="more-row__label">{{ t("pages.adb.info.mac") }}</span>
          <span class="more-row__value adb-mono">{{ props.device.macAddress || "—" }}</span>
        </div>
        <div v-if="propertyRows.length" class="props">
          <div class="props__title">{{ t("pages.adb.info.properties") }}</div>
          <div v-for="[key, value] in propertyRows" :key="key" class="props__row">
            <span class="props__key adb-mono">{{ key }}</span>
            <span class="props__value adb-mono">{{ value }}</span>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style lang="scss" scoped>
@use "./adb-shared.scss" as *;

.banner {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-3);
  padding: var(--ydl-space-4);
  background: linear-gradient(
    120deg,
    var(--el-color-primary-light-9),
    var(--ydl-surface)
  );
  border: 1px solid var(--ydl-surface-border);
  border-radius: var(--ydl-radius-xl);
}

.banner__icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  flex: none;
  border-radius: var(--ydl-radius-lg);
  background: var(--el-color-primary);
  color: var(--ydl-text-inverted);
  font-size: 22px;
}

.banner__main {
  min-width: 0;
  flex: 1;
}

.banner__title {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  min-width: 0;
}

.banner__model {
  font-size: 16px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.banner__meta {
  margin-top: 4px;
  font-size: 12px;
  color: var(--ydl-text-secondary);
  display: flex;
  gap: var(--ydl-space-1);
}

.banner__sep {
  color: var(--ydl-text-disabled);
}

.banner__status {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  font-size: 12px;
  color: var(--el-color-success);
  flex: none;
}

.banner__status--bad {
  color: var(--el-color-danger);
}

.metrics {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: var(--ydl-space-3);
}

.ident-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--ydl-space-3) var(--ydl-space-4);
}

.ident-cell {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: var(--ydl-space-3);
  border-radius: var(--ydl-radius-lg);
  background: var(--ydl-surface-sunken);
  min-width: 0;
}

.ident-cell__label {
  font-size: 12px;
  color: var(--ydl-text-secondary);
}

.ident-cell__value {
  font-size: 13px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  overflow-wrap: anywhere;
  word-break: break-word;
}

.more-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: var(--ydl-space-2) var(--ydl-space-3);
  background: var(--ydl-surface-sunken);
  border: none;
  border-radius: var(--ydl-radius-lg);
  cursor: pointer;
}

.more-arrow {
  color: var(--ydl-text-placeholder);
  transition: transform 0.2s ease;
}

.more-arrow--open {
  transform: rotate(180deg);
}

.more-body {
  padding: 0 var(--ydl-space-2);
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.more-row {
  display: flex;
  align-items: baseline;
  gap: var(--ydl-space-3);
  font-size: 13px;
}

.more-row__label {
  width: 72px;
  flex: none;
  color: var(--ydl-text-secondary);
}

.more-row__value {
  color: var(--ydl-text-primary);
  word-break: break-all;
}

.props {
  margin-top: var(--ydl-space-2);
  border-top: 1px dashed var(--ydl-surface-border);
  padding-top: var(--ydl-space-3);
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.props__title {
  font-size: 12px;
  font-weight: 600;
  color: var(--ydl-text-secondary);
  margin-bottom: 4px;
}

.props__row {
  display: flex;
  gap: var(--ydl-space-3);
  font-size: 11px;
}

.props__key {
  width: 220px;
  flex: none;
  color: var(--ydl-text-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.props__value {
  color: var(--ydl-text-regular);
  word-break: break-all;
}

@media (max-width: 1200px) {
  .metrics {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
</style>
