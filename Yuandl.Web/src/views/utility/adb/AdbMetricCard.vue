<!--
  子组件：设备指标卡
  用途：设备信息页的 4 张核心指标卡（系统版本 / 分辨率 / 电池 / 存储）
-->
<script setup lang="ts">
import type { Component } from "vue";

defineOptions({ name: "AdbMetricCard" });

const props = defineProps<{
  /** 指标标题 */
  label: string;
  /** 指标主值（父组件已格式化） */
  value: string;
  /** 指标副标题（可空） */
  sub?: string;
  /** 左侧图标组件 */
  icon: Component;
  /** 强调色标识 */
  tone?: "brand" | "success" | "warning" | "info";
}>();
</script>

<template>
  <div class="metric" :class="`metric--${props.tone ?? 'brand'}`">
    <div class="metric__icon">
      <el-icon><component :is="props.icon" /></el-icon>
    </div>
    <div class="metric__body">
      <div class="metric__label">{{ props.label }}</div>
      <div class="metric__value">{{ props.value }}</div>
      <div v-if="props.sub" class="metric__sub">{{ props.sub }}</div>
    </div>
  </div>
</template>

<style lang="scss" scoped>
// 指标卡保持紧凑：一行信息为主，避免占满首屏
.metric {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2) var(--ydl-space-3);
  background: var(--ydl-surface);
  border: 1px solid var(--ydl-surface-border);
  border-radius: var(--ydl-radius-lg);
  min-width: 0;
}

.metric__icon {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 26px;
  height: 26px;
  flex: none;
  border-radius: var(--ydl-radius-md);
  font-size: 14px;
  background: var(--ydl-surface-sunken);
  color: var(--el-color-primary);
}

.metric--success .metric__icon {
  color: var(--el-color-success);
}

.metric--warning .metric__icon {
  color: var(--el-color-warning);
}

.metric--info .metric__icon {
  color: var(--el-color-info);
}

.metric__body {
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 1px;
}

.metric__label {
  font-size: 12px;
  color: var(--ydl-text-secondary);
  line-height: 1.3;
}

.metric__value {
  font-size: 15px;
  font-weight: 600;
  color: var(--ydl-text-primary);
  line-height: 1.3;
  overflow-wrap: anywhere;
  word-break: break-word;
}

.metric__sub {
  font-size: 12px;
  color: var(--ydl-text-secondary);
  line-height: 1.3;
  overflow-wrap: anywhere;
  word-break: break-word;
}
</style>
