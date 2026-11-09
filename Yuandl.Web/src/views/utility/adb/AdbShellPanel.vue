<!--
  子组件：Shell 命令面板
  用途：Shell 标签页（常用命令、终端输出、命令输入、ADB 服务管理）
-->
<script setup lang="ts">
import { computed, nextTick, ref, watch } from "vue";
import { Delete, Monitor, Promotion, RefreshRight, VideoPlay } from "@element-plus/icons-vue";
import { hostApi } from "@/api/host";
import { formatHostError } from "@/api/bridge";
import type { AdbDevicePayload } from "@/api/messages";

defineOptions({ name: "AdbShellPanel" });

/** 组件属性 */
const props = defineProps<{
  /** 当前设备（未选择时为 null） */
  device: AdbDevicePayload | null;
  /** 已按当前语言渲染好的整段输出日志 */
  output: string;
  /** ADB 可执行文件路径 */
  adbPath: string;
}>();

const { t } = useI18n();

/** 命令输入框内容 */
const command = ref("");
/** 是否正在执行命令 */
const running = ref(false);
/** 清屏位置（截断显示 `output` 的前 N 个字符） */
const clearedLength = ref(0);
/** 终端滚动容器 */
const terminalRef = ref<HTMLElement | null>(null);

/** 设备是否可用 */
const available = computed(() => !!props.device && props.device.state === 2);

/** 当前可见的终端内容（清屏后只显示新增部分） */
const visibleOutput = computed(() => props.output.slice(clearedLength.value));

/** 常用命令定义（label 为 i18n 键） */
const quickCommands = [
  { label: "pages.adb.shell.cmdDeviceInfo", command: "getprop ro.product.model" },
  { label: "pages.adb.shell.cmdMemory", command: "cat /proc/meminfo | head -n 5" },
  { label: "pages.adb.shell.cmdBattery", command: "dumpsys battery" },
  { label: "pages.adb.shell.cmdPackages", command: "pm list packages | head -n 50" },
  { label: "pages.adb.shell.cmdCpu", command: "cat /proc/cpuinfo | head -n 20" },
  { label: "pages.adb.shell.cmdIp", command: "ip addr show wlan0" },
];

/** 滚动终端到底部 */
async function scrollToBottom(): Promise<void> {
  await nextTick();
  const terminal = terminalRef.value;
  if (terminal) terminal.scrollTop = terminal.scrollHeight;
}

/**
 * 执行 shell 命令。
 * @param value 命令文本；不传则取输入框内容
 */
async function execute(value?: string): Promise<void> {
  const text = (value ?? command.value).trim();
  if (!props.device || !text || running.value) return;
  running.value = true;
  try {
    await hostApi.adb.executeShell(props.device.id, text);
    if (value === undefined) command.value = "";
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  } finally {
    running.value = false;
    await scrollToBottom();
  }
}

/** 清空终端显示（只影响前端可见部分） */
function clearTerminal(): void {
  clearedLength.value = props.output.length;
}

/** 获取 ADB 版本 */
async function getVersion(): Promise<void> {
  try {
    await hostApi.adb.getVersion();
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 启动 ADB 服务 */
async function startServer(): Promise<void> {
  try {
    await hostApi.adb.startServer();
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

/** 关闭 ADB 服务 */
async function killServer(): Promise<void> {
  try {
    await hostApi.adb.killServer();
  } catch (cause) {
    ElMessage.warning(formatHostError(cause));
  }
}

// 输出变化时自动滚到底部
watch(
  () => props.output,
  () => {
    void scrollToBottom();
  },
);
</script>

<template>
  <div class="adb-panel shell">
    <!-- 常用命令（一行式操作区） -->
    <div class="adb-strip">
      <span class="adb-strip__title">{{ t("pages.adb.shell.commands") }}</span>
      <el-button
        v-for="item in quickCommands"
        :key="item.command"
        size="small"
        round
        :disabled="!available"
        @click="execute(item.command)"
      >
        {{ t(item.label) }}
      </el-button>
    </div>

    <!-- 终端输出（标题行 + 终端，不再套 card 的 head/body） -->
    <div class="terminal-card">
      <div class="terminal-card__head">
        <span class="adb-strip__title">{{ t("pages.adb.shell.output") }}</span>
        <span class="adb-strip__spacer" />
        <el-button size="small" text :icon="Delete" @click="clearTerminal">
          {{ t("pages.adb.shell.clear") }}
        </el-button>
      </div>
      <pre ref="terminalRef" class="terminal adb-mono">{{ visibleOutput }}</pre>
      <div class="input-line">
        <span class="input-line__prompt adb-mono">{{ t("pages.adb.shell.prompt") }} $</span>
        <el-input
          v-model="command"
          size="small"
          class="input-line__input adb-mono"
          :placeholder="t('pages.adb.shell.placeholder')"
          :disabled="!available"
          @keyup.enter="execute()"
        />
        <el-button
          size="small"
          type="primary"
          :icon="Promotion"
          :loading="running"
          :disabled="!available"
          @click="execute()"
        >
          {{ t("pages.adb.shell.execute") }}
        </el-button>
      </div>
    </div>

    <!-- ADB 服务（一行式操作区） -->
    <div class="adb-strip">
      <span class="adb-strip__title">{{ t("pages.adb.shell.service") }}</span>
      <span class="service-path adb-mono" :title="props.adbPath">{{ props.adbPath || "adb" }}</span>
      <span class="adb-strip__spacer" />
      <el-button size="small" :icon="Monitor" @click="getVersion">
        {{ t("pages.adb.shell.version") }}
      </el-button>
      <el-button size="small" :icon="VideoPlay" @click="startServer">
        {{ t("pages.adb.shell.startServer") }}
      </el-button>
      <el-button size="small" type="danger" plain :icon="RefreshRight" @click="killServer">
        {{ t("pages.adb.shell.stopServer") }}
      </el-button>
    </div>
  </div>
</template>

<style lang="scss" scoped>
@use "./adb-shared.scss" as *;

.shell {
  min-height: 0;
}

.terminal-card {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-height: 220px;
  background: var(--ydl-surface);
  border: 1px solid var(--ydl-surface-border);
  border-radius: var(--ydl-radius-xl);
  overflow: hidden;
}

.terminal-card__head {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border-bottom: 1px solid var(--ydl-surface-border);
  flex: none;
}

.terminal {
  flex: 1;
  min-height: 120px;
  margin: 0;
  padding: var(--ydl-space-3) var(--ydl-space-4);
  overflow: auto;
  background: var(--ydl-term-bg);
  color: var(--ydl-term-text);
  font-size: 11px;
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-all;
}

.input-line {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  padding: var(--ydl-space-2) var(--ydl-space-3);
  border-top: 1px solid var(--ydl-surface-border);
}

.input-line__prompt {
  font-size: 12px;
  color: var(--ydl-text-secondary);
  flex: none;
}

.input-line__input {
  flex: 1;
}

.service-path {
  font-size: 11px;
  color: var(--ydl-text-placeholder);
  max-width: 260px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
