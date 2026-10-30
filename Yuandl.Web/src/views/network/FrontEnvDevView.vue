<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from "vue";
import { useI18n } from "vue-i18n";
import { ElMessage, ElMessageBox } from "element-plus";

import { HostCallError, hostApi, isDomainAvailable } from "@/api/host";
import {
  HostMessageNames,
  type FrontEnvDevDonePayload,
  type FrontEnvDevLogPayload,
  type FrontEnvDevProgressPayload,
} from "@/api/messages";
import { onHostEvent, formatHostError } from "@/api/bridge";
import { hasMessage } from "@/locales";
import type { FrontEnvDevStepDto } from "@/types/host";
import { usePageLoading } from '@/composables/usePageLoading'
import { VideoPause, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-front-env" });

/**
 * 前端环境部署
 * ----------------------------------------------------------------------------
 *
 * 🔴 **链路分工**：建目录 / 装 pnpm / 配 npm-pnpm 源 / 写机器级环境变量与系统 Path
 * **全部在宿主**（Services/FrontEnvDev）—— 都是系统边界操作，且写环境变量需要管理员。
 * 本页只做：选根目录、勾步骤、看进度与日志。
 *
 * 🔴 **行为要点**：
 *   · 「可取消」严格绑定在"正在执行"上；
 *   · 进度**按步骤权重加权**；
 *   · 每步 300ms 表演延迟；
 *   · `cmd.exe` 输出用 **GBK(936)** 读取（避免中文乱码）；
 *   · 路径一律 `Path.Combine`；
 *   · 权限确认由前端 `ElMessageBox`（保持"外壳原生、内容 Vue"分工）。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t } = useI18n();

/** 可用固定盘 */
const drives = ref<string[]>([]);
/** 选中的根目录 */
const rootDir = ref("");
/** 部署步骤（描述来自宿主） */
const steps = ref<FrontEnvDevStepDto[]>([]);
/** 勾选的步骤 Id（`el-checkbox` 的 `:value` 直接绑它，形态同 `FileSearchView` 的盘符勾选） */
const selectedStepIds = ref<string[]>([]);
/** 是否管理员 */
const isAdmin = ref(true);
/** 使用的镜像源（展示用） */
const registry = ref("");

/** 部署进行中 */
const running = ref(false);
/** 进度百分比 */
const progressValue = ref(0);
/**
 * 🔴 **进度状态独立成字段** —— 进度文案经 `t()` 取值后**不能再与中文字面量比较**，
 *    所以「部署失败」这类判断改由 `progressState` 驱动（文案与进度条状态都用它）。
 */
type ProgressState =
  "ready" | "preparing" | "running" | "canceled" | "failed" | "done";
const PROGRESS_TEXT_KEY: Record<ProgressState, string> = {
  ready: "pages.frontEnvDev.progressReady",
  preparing: "pages.frontEnvDev.progressPreparing",
  running: "pages.frontEnvDev.progressRunning",
  canceled: "pages.frontEnvDev.doneCanceled",
  failed: "pages.frontEnvDev.progressFailed",
  done: "pages.frontEnvDev.progressDone",
};
const progressState = ref<ProgressState>("ready");
/** 宿主回推的进度文本（由步骤标识本地化后拼出）；为空时回落到本地化的状态文案 */
const hostProgressText = ref("");
/** 当前步骤 Id（宿主回推的受控标识符；为空时显示「未开始」） */
const currentStepId = ref("");

/** 步骤 Id → 词条路径（`create-dirs` → `pages.frontEnvDev.steps.createDirs`）。 */
function stepKey(id: string): string {
  const camel = id.replace(/-([a-z])/g, (_match, char: string) =>
    char.toUpperCase(),
  );
  return `pages.frontEnvDev.steps.${camel}`;
}

/** 渲染步骤名（词条缺失时回落到受控 Id，绝不回落到宿主中文）。 */
function stepName(id: string): string {
  const key = `${stepKey(id)}.name`;
  return id && hasMessage(key) ? t(key) : id;
}

/** 渲染步骤提示（命令行 / 操作简述）。 */
function stepHint(id: string): string {
  const key = `${stepKey(id)}.hint`;
  return id && hasMessage(key) ? t(key) : id;
}

/** 把词条参数里的 `stepId` 换成当前语言的步骤名。 */
function localizeParams(
  params?: Record<string, string> | null,
): Record<string, string> {
  const result: Record<string, string> = { ...(params ?? {}) };
  if (result.stepId) {
    result.step = stepName(result.stepId);
    delete result.stepId;
  }
  return result;
}

/** 当前步骤的显示名。 */
const currentStepLabel = computed(() =>
  currentStepId.value ? stepName(currentStepId.value) : "",
);

const progressText = computed(
  () => hostProgressText.value || t(PROGRESS_TEXT_KEY[progressState.value]),
);
const progressStatus = computed<"success" | "exception" | undefined>(() => {
  if (progressState.value === "failed") return "exception";
  return progressValue.value >= 100 ? "success" : undefined;
});

/** 日志（追加；不截断） */
const logLines = ref<string[]>([]);
const logBox = ref<HTMLDivElement | null>(null);

/**
 * 每步的执行态：`''` 未开始 / `'running'` 执行中 / `'done'` 成功 / `'failed'` 失败。
 *
 * 🔴 宿主只回推 `stepId`（受控标识符），这里按 Id 反查下标 —— 步骤名已完全本地化，
 *    任何语言下都不会因为文案变化而断链。
 */
type StepState = "" | "running" | "done" | "failed";
const stepStatus = reactive<Record<string, StepState>>({});

/** 重置步骤状态。 */
function resetStepStatus(): void {
  for (const key of Object.keys(stepStatus)) stepStatus[key] = "";
}

/** 把宿主的进度回推翻译成"上一步完成 + 本步进行中" */
function applyProgressToSteps(stepId: string, percent: number): void {
  const index = steps.value.findIndex((s) => s.id === stepId);

  // 进度 100% 且已不在 running 时由 onDone 收尾，这里只管过程
  if (index >= 0) {
    // 当前步之前的所有已勾选步骤 → 完成
    for (let i = 0; i < index; i++) {
      const step = steps.value[i];
      if (!step || !selectedStepIds.value.includes(step.id)) continue;
      if (stepStatus[step.id] === "running" || stepStatus[step.id] === "") {
        stepStatus[step.id] = "done";
      }
    }
    stepStatus[steps.value[index]!.id] = percent >= 100 ? "done" : "running";
  }
}

/** 返回状态标签类型。 */
function statusTagType(
  state: StepState,
): "info" | "primary" | "success" | "danger" {
  if (state === "running") return "primary";
  if (state === "done") return "success";
  if (state === "failed") return "danger";
  return "info";
}

/** 返回状态标签文本。 */
function statusTagText(state: StepState): string {
  if (state === "running") return t("pages.frontEnvDev.statusRunning");
  if (state === "done") return t("pages.frontEnvDev.statusDone");
  if (state === "failed") return t("pages.frontEnvDev.statusFailed");
  return t("pages.frontEnvDev.statusWaiting");
}

const selectedCount = computed(() => selectedStepIds.value.length);
const canStart = computed(
  () => !running.value && rootDir.value !== "" && selectedCount.value > 0,
);

/** 描述错误。 */
function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message;
  return formatHostError(cause);
}

// ----------------------------------------------------------------------------
// 日志
// ----------------------------------------------------------------------------

/** 宿主回推的 text 已含换行与 emoji 前缀，这里只做按行切分（保留视觉一致） */
function appendLog(text: string): void {
  const parts = text.split("\n");
  for (const part of parts) {
    if (part !== "") logLines.value.push(part);
  }
  void scrollLogToBottom();
}

/** 将滚动记录转换为 Bottom。 */
async function scrollLogToBottom(): Promise<void> {
  await Promise.resolve();
  const box = logBox.value;
  if (box) box.scrollTop = box.scrollHeight;
}

// ----------------------------------------------------------------------------
// 开始 / 取消
// ----------------------------------------------------------------------------

async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.frontEnvDev.noHost"));
    return;
  }
  if (!rootDir.value) {
    ElMessage.error(t("pages.frontEnvDev.needRootDir"));
    return;
  }
  if (selectedCount.value === 0) {
    ElMessage.error(t("pages.frontEnvDev.needStep"));
    return;
  }

  // 非管理员：先落日志再弹确认
  if (!isAdmin.value) {
    appendLog(t("pages.frontEnvDev.adminLogWarn"));
    appendLog(t("pages.frontEnvDev.adminLogNeed"));
    appendLog(t("pages.frontEnvDev.adminLogAdvice"));
    appendLog("");

    const proceed = await ElMessageBox.confirm(
      t("pages.frontEnvDev.adminConfirmBody"),
      t("pages.frontEnvDev.adminConfirmTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.frontEnvDev.adminConfirmOk"),
        cancelButtonText: t("pages.frontEnvDev.adminConfirmCancel"),
      },
    ).then(
      () => true,
      () => false,
    );
    if (!proceed) {
      appendLog(t("pages.frontEnvDev.canceledLog"));
      return;
    }
  }

  logLines.value = [];
  progressValue.value = 0;
  progressState.value = "preparing";
  hostProgressText.value = "";
  resetStepStatus();

  try {
    await hostApi.frontEnvDev.start({
      rootDir: rootDir.value,
      steps: selectedStepIds.value,
    });
    running.value = true;
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/** 响应取消事件。 */
async function onCancel(): Promise<void> {
  if (!running.value) return;
  try {
    await hostApi.frontEnvDev.cancel();
    ElMessage.warning(t("pages.frontEnvDev.cancelRequested"));
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

// ----------------------------------------------------------------------------
// 消息回推
// ----------------------------------------------------------------------------

/** 把宿主回推的一行日志渲染成可显示文本。 */
function renderLog(payload: FrontEnvDevLogPayload): string {
  if (payload.messageKey) {
    return hasMessage(payload.messageKey)
      ? t(payload.messageKey, localizeParams(payload.messageParams))
      : payload.messageKey;
  }
  // 工具原始输出：按约定豁免翻译
  return payload.detail ?? "";
}

/**
 * 响应宿主回推的一条日志。
 * @param payload 日志载荷（词条键 + 参数或原文）
 */
function onLog(payload: FrontEnvDevLogPayload): void {
  const line = renderLog(payload);
  if (line) appendLog(line);
}

/** 响应进度事件。 */
function onProgress(payload: FrontEnvDevProgressPayload): void {
  progressValue.value = payload.percent;
  hostProgressText.value = t("pages.frontEnvDev.progressStep", {
    step: stepName(payload.stepId),
    index: payload.stepIndex,
    total: payload.stepTotal,
  });
  currentStepId.value = payload.stepId;
  progressState.value = "running";
  applyProgressToSteps(payload.stepId, payload.percent);
}

/** 响应 Done 事件。 */
function onDone(payload: FrontEnvDevDonePayload): void {
  running.value = false;
  if (payload.canceled) {
    progressState.value = "canceled";
    hostProgressText.value = "";
    // 被取消时把"执行中"的那一步标回等待，避免留下一个永远转圈的步骤
    for (const key of Object.keys(stepStatus)) {
      if (stepStatus[key] === "running") stepStatus[key] = "";
    }
    ElMessage.warning(t("pages.frontEnvDev.doneCanceled"));
    return;
  }
  if (!payload.success) {
    progressState.value = "failed";
    hostProgressText.value = "";
    // 失败时把当前"执行中"的步骤标红 —— 用户一眼看出卡在哪一步
    for (const key of Object.keys(stepStatus)) {
      if (stepStatus[key] === "running") stepStatus[key] = "failed";
    }
    const reason = payload.messageKey
      ? hasMessage(payload.messageKey)
        ? t(payload.messageKey, localizeParams(payload.messageParams))
        : payload.messageKey
      : "";
    ElMessage.error(t("pages.frontEnvDev.deployError", { msg: reason }));
    return;
  }
  progressState.value = "done";
  hostProgressText.value = "";
  progressValue.value = 100;
  for (const key of Object.keys(stepStatus)) {
    if (stepStatus[key] === "running") stepStatus[key] = "done";
  }
  ElMessage.success(t("pages.frontEnvDev.doneSuccess"));
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = [];

const { pageLoading, markLoaded } = usePageLoading()
onMounted(async () => {
  try {
    disposers.push(
      onHostEvent<FrontEnvDevLogPayload>(HostMessageNames.FrontEnvDevLog, onLog),
    );
    disposers.push(
      onHostEvent<FrontEnvDevProgressPayload>(
        HostMessageNames.FrontEnvDevProgress,
        onProgress,
      ),
    );
    disposers.push(
      onHostEvent<FrontEnvDevDonePayload>(
        HostMessageNames.FrontEnvDevDone,
        onDone,
      ),
    );

    if (!nativeBridgeAvailable) return;

    try {
      const state = await hostApi.frontEnvDev.state();
      drives.value = state.drives;
      rootDir.value = state.defaultRootDir || state.fallbackRootDir;
      isAdmin.value = state.isAdmin;
      registry.value = state.registry;
      steps.value = state.steps;
      // 默认全选
      selectedStepIds.value = state.steps.map((s) => s.id);
    } catch (cause) {
      ElMessage.error(describeError(cause));
    }
  } finally {
    markLoaded()
  }
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();
  if (nativeBridgeAvailable) {
    void hostApi.frontEnvDev.reset().catch(() => {});
  }
});
</script>

<template>
  <div v-loading="pageLoading" class="frontenv">
    <!-- 顶部：根目录 + 操作 -->
    <section class="toolbar">
      <div class="field">
        <label id="yd-root-dir-label" class="label" for="yd-root-dir">{{
          t("pages.frontEnvDev.rootDirLabel")
        }}</label>
        <el-select
          id="yd-root-dir"
          v-model="rootDir"
          class="drive-select"
          :disabled="running"
          aria-labelledby="yd-root-dir-label"
        >
          <el-option
            v-for="drive in drives"
            :key="drive"
            :label="drive"
            :value="drive"
          />
        </el-select>

        <el-tag
          :type="isAdmin ? 'success' : 'danger'"
          size="small"
          effect="plain"
        >
          <el-icon v-if="isAdmin"><CircleCheck /></el-icon>
          <el-icon v-else><WarningFilled /></el-icon>
          <span class="tag-text">{{
            isAdmin
              ? t("pages.frontEnvDev.admin")
              : t("pages.frontEnvDev.nonAdmin")
          }}</span>
        </el-tag>

        <span class="spacer" />

        <el-button :disabled="!canStart" type="primary" :icon="VideoPlay" @click="onStart">{{
          t("pages.frontEnvDev.startDeploy")
        }}</el-button>
        <el-button :disabled="!running" type="danger" plain :icon="VideoPause" @click="onCancel">{{
          t("pages.frontEnvDev.adminConfirmCancel")
        }}</el-button>
      </div>

      <el-alert
        v-if="!isAdmin"
        type="warning"
        :closable="false"
        show-icon
        :title="t('pages.frontEnvDev.notAdminTitle')"
        :description="t('pages.frontEnvDev.notAdminDesc')"
      />
    </section>

    <!-- 进度 -->
    <section class="progress-card">
      <el-progress
        :percentage="progressValue"
        :stroke-width="22"
        :text-inside="true"
        :status="progressStatus"
        class="progress-bar"
      />
      <p class="progress-text">{{ progressText }}</p>
      <p class="current-step">
        {{
          t("pages.frontEnvDev.currentStep", {
            step: currentStepLabel || t("pages.frontEnvDev.stepNotStarted"),
          })
        }}
      </p>
    </section>

    <!-- 步骤勾选 -->
    <section class="steps-card">
      <div class="steps-head">
        <span>{{ t("pages.frontEnvDev.stepsTitle") }}</span>
        <span class="muted">
          {{
            t("pages.frontEnvDev.stepsSummary", {
              total: steps.length,
              selected: selectedCount,
              registry,
            })
          }}
        </span>
      </div>
      <el-checkbox-group v-model="selectedStepIds" class="steps-group yd-zebra">
        <div v-for="step in steps" :key="step.id" class="step-item">
          <el-tooltip :content="stepHint(step.id)" placement="right">
            <el-checkbox :value="step.id" :disabled="running">
              {{ stepName(step.id) }}
            </el-checkbox>
          </el-tooltip>
          <el-tag
            v-if="running || stepStatus[step.id]"
            :type="statusTagType(stepStatus[step.id])"
            size="small"
            effect="plain"
            class="step-state"
          >
            {{ statusTagText(stepStatus[step.id]) }}
          </el-tag>
        </div>
      </el-checkbox-group>
      <p class="warn">{{ t("pages.frontEnvDev.warnText") }}</p>
    </section>

    <!-- 日志 -->
    <section class="pane-log">
      <div ref="logBox" class="log-box">
        <p v-for="(line, index) in logLines" :key="index" class="log-line">
          {{ line }}
        </p>
        <p v-if="logLines.length === 0" class="muted">
          {{ t("pages.frontEnvDev.logEmpty") }}
        </p>
      </div>
    </section>
  </div>
</template>

<style scoped lang="scss">
.frontenv {
  display: flex;
  flex-direction: column;
  gap: var(--yd-gap);
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex: 0 0 auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.field {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  padding: var(--yd-pad);
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  background: var(--yd-surface);
}

.label {
  color: var(--el-text-color-regular);
  font-size: var(--yd-font-xs);
}

.drive-select {
  width: 140px;
}

.spacer {
  flex: 1 1 auto;
}

.progress-card {
  flex: 0 0 auto;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 14px var(--yd-pad) 8px;
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  background: var(--yd-surface);
}

.progress-bar {
  width: 100%;
}

.progress-text {
  margin: 10px 0 0;
  font-size: var(--yd-font-base);
  font-weight: 700;
}

.current-step {
  margin: 2px 0 0;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

/* 步骤卡：本身可滚动，避免步骤多时把下面的日志区挤没 */
.steps-card {
  flex: 0 1 auto;
  min-height: 0;
  overflow: auto;
  padding: var(--yd-pad);
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  background: var(--yd-surface);
}

.steps-head {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 12px;
  /* 🔴 英文的「N steps in total, N selected · registry <url>」比中文长得多 —— 窄屏必须允许换行 */
  flex-wrap: wrap;
  margin-bottom: 6px;
  font-size: var(--yd-font-xs);
}

.steps-group {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

/* 步骤行：左勾选框 + 右状态标签 */
.step-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 26px;
}

.step-state {
  flex: 0 0 auto;
  margin-left: auto;
}

.warn {
  margin: 8px 0 0;
  color: var(--el-color-danger);
  font-size: var(--yd-font-xs);
}

/* 🔴 日志区保留最小高度：上面三块都是内容驱动的固定高，
   120px 是"至少还能看到 6 行输出"的下限 */
.pane-log {
  flex: 1 1 auto;
  min-height: 160px;
  border: 1px solid var(--yd-surface-border);
  border-radius: 8px;
  overflow: hidden;
  background: var(--yd-surface);
}

.log-box {
  height: 100%;
  overflow: auto;
  padding: 8px var(--yd-pad);
  background: var(--yd-surface-sunken);
  font-family: "Cascadia Mono", Consolas, "Courier New", monospace;
  font-size: var(--yd-font-xs);
  line-height: 1.5;
}

.log-line {
  margin: 0;
  white-space: pre-wrap;
  word-break: break-all;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.log-box .muted {
  margin: 0;
}

/* 标签内 图标+文字 间距（el-tag 内 flex 排布） */
.tag-text {
  margin-left: 4px;
}
</style>
