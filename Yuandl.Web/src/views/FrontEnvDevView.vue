<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'

import { HostCallError, hostApi, isDomainAvailable } from '@/api/host'
import {
  HostMessageNames,
  type FrontEnvDevDonePayload,
  type FrontEnvDevLogPayload,
  type FrontEnvDevProgressPayload,
} from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import type { FrontEnvDevStepDto } from '@/types/host'

/**
 * 前端环境部署
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Debugging/FrontEnvDevPage`（xaml 73 + cs 38 + VM 762 行）。
 *
 * 🔴 **链路分工**：建目录 / 装 pnpm / 配 npm-pnpm 源 / 写机器级环境变量与系统 Path
 * **全部在宿主**（Services/FrontEnvDev）—— 都是系统边界操作，且写环境变量需要管理员。
 * 本页只做：选根目录、勾步骤、看进度与日志。
 *
 * 🔴 **与旧版的刻意差异**（登记在 README §6.63）：
 *   · 旧版"取消"按钮状态 bug（`finally` 里把 `CanCancel` 设回 `true`，部署完成后仍可点）
 *     → 新版把「可取消」严格绑定在"正在执行"上；
 *   · 进度改为**按步骤权重加权**（旧版忽略 `ProgressWeight`，按步骤序号）；
 *   · 每步的 2 秒"表演延迟"缩短为 300ms（不再假装在干活）；
 *   · `cmd.exe` 输出改用 **GBK(936)** 读取（旧版把 `StandardOutputEncoding` 注释掉导致中文乱码）；
 *   · 路径一律 `Path.Combine`（旧版字符串拼接依赖根目录带尾反斜杠）；
 *   · 旧的 WPF `MessageBox` 权限确认改由前端 `ElMessageBox`（保持"外壳原生、内容 Vue"分工）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 可用固定盘 */
const drives = ref<string[]>([])
/** 选中的根目录 */
const rootDir = ref('')
/** 部署步骤（描述来自宿主） */
const steps = ref<FrontEnvDevStepDto[]>([])
/** 勾选的步骤 Id（`el-checkbox` 的 `:value` 直接绑它，形态同 `FileSearchView` 的盘符勾选） */
const selectedStepIds = ref<string[]>([])
/** 是否管理员 */
const isAdmin = ref(true)
/** 使用的镜像源（展示用） */
const registry = ref('')

/** 部署进行中 */
const running = ref(false)
/** 进度百分比 */
const progressValue = ref(0)
/** 进度文本 */
const progressText = ref('准备就绪')
/** 当前步骤名 */
const currentStep = ref('未开始')

/** 日志（追加；不截断，与旧版一致） */
const logLines = ref<string[]>([])
const logBox = ref<HTMLDivElement | null>(null)

/**
 * 每步的执行态：`''` 未开始 / `'running'` 执行中 / `'done'` 成功 / `'failed'` 失败。
 *
 * 🔴 宿主只回推 `currentStep`（**步骤名**），这里按名反查 Id —— 不改消息契约的前提下，
 * 把"进度条数字"补成"每一步各自的状态"，让用户在 7 步里能一眼看到卡在哪一步。
 */
type StepState = '' | 'running' | 'done' | 'failed'
const stepStatus = reactive<Record<string, StepState>>({})

function resetStepStatus(): void {
  for (const key of Object.keys(stepStatus)) stepStatus[key] = ''
}

/** 把宿主的进度回推翻译成"上一步完成 + 本步进行中" */
function applyProgressToSteps(stepName: string, percent: number): void {
  const index = steps.value.findIndex((s) => s.name === stepName)

  // 进度 100% 且已不在 running 时由 onDone 收尾，这里只管过程
  if (index >= 0) {
    // 当前步之前的所有已勾选步骤 → 完成
    for (let i = 0; i < index; i++) {
      const step = steps.value[i]
      if (!step || !selectedStepIds.value.includes(step.id)) continue
      if (stepStatus[step.id] === 'running' || stepStatus[step.id] === '') {
        stepStatus[step.id] = 'done'
      }
    }
    stepStatus[steps.value[index]!.id] = percent >= 100 ? 'done' : 'running'
  }
}

function statusTagType(state: StepState): 'info' | 'primary' | 'success' | 'danger' {
  if (state === 'running') return 'primary'
  if (state === 'done') return 'success'
  if (state === 'failed') return 'danger'
  return 'info'
}

function statusTagText(state: StepState): string {
  if (state === 'running') return '执行中'
  if (state === 'done') return '已完成'
  if (state === 'failed') return '失败'
  return '等待'
}

const selectedCount = computed(() => selectedStepIds.value.length)
const canStart = computed(() => !running.value && rootDir.value !== '' && selectedCount.value > 0)

function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message
  return cause instanceof Error ? cause.message : String(cause)
}

// ----------------------------------------------------------------------------
// 日志
// ----------------------------------------------------------------------------

/** 宿主回推的 text 已含换行与 emoji 前缀，这里只做按行切分（保留视觉一致） */
function appendLog(text: string): void {
  const parts = text.split('\n')
  for (const part of parts) {
    if (part !== '') logLines.value.push(part)
  }
  void scrollLogToBottom()
}

async function scrollLogToBottom(): Promise<void> {
  await Promise.resolve()
  const box = logBox.value
  if (box) box.scrollTop = box.scrollHeight
}

// ----------------------------------------------------------------------------
// 开始 / 取消
// ----------------------------------------------------------------------------

async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('当前环境没有宿主桥接，环境部署不可用')
    return
  }
  if (!rootDir.value) {
    ElMessage.error('请选择部署根目录')
    return
  }
  if (selectedCount.value === 0) {
    ElMessage.error('请至少勾选一个部署步骤')
    return
  }

  // 非管理员：先落日志再弹确认（旧版是写日志 + WPF MessageBox；这里改前端弹窗）
  if (!isAdmin.value) {
    appendLog('⚠️ 警告：程序当前未以管理员权限运行！')
    appendLog('部分操作（如设置系统环境变量）需要管理员权限才能成功执行。')
    appendLog('建议：关闭程序，右键点击程序图标，选择"以管理员身份运行"。')
    appendLog('')

    const proceed = await ElMessageBox.confirm(
      '程序当前未以管理员身份运行，这可能导致环境变量设置失败。\n是否继续执行部署？',
      '权限提示',
      { type: 'warning', confirmButtonText: '继续执行', cancelButtonText: '取消' },
    ).then(
      () => true,
      () => false,
    )
    if (!proceed) {
      appendLog('❌ 部署操作已由用户取消。')
      return
    }
  }

  logLines.value = []
  progressValue.value = 0
  progressText.value = '准备中…'
  resetStepStatus()

  try {
    await hostApi.frontEnvDev.start({
      rootDir: rootDir.value,
      steps: selectedStepIds.value,
    })
    running.value = true
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onCancel(): Promise<void> {
  if (!running.value) return
  try {
    await hostApi.frontEnvDev.cancel()
    ElMessage.warning('已请求取消部署…')
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

// ----------------------------------------------------------------------------
// 消息回推
// ----------------------------------------------------------------------------

function onLog(payload: FrontEnvDevLogPayload): void {
  appendLog(payload.text)
}

function onProgress(payload: FrontEnvDevProgressPayload): void {
  progressValue.value = payload.percent
  progressText.value = payload.text
  currentStep.value = payload.currentStep
  applyProgressToSteps(payload.currentStep, payload.percent)
}

function onDone(payload: FrontEnvDevDonePayload): void {
  running.value = false
  if (payload.canceled) {
    progressText.value = '部署已取消'
    // 被取消时把"执行中"的那一步标回等待，避免留下一个永远转圈的步骤
    for (const key of Object.keys(stepStatus)) {
      if (stepStatus[key] === 'running') stepStatus[key] = ''
    }
    ElMessage.warning('部署已取消')
    return
  }
  if (!payload.success) {
    progressText.value = '部署失败'
    // 失败时把当前"执行中"的步骤标红 —— 用户一眼看出卡在哪一步
    for (const key of Object.keys(stepStatus)) {
      if (stepStatus[key] === 'running') stepStatus[key] = 'failed'
    }
    ElMessage.error(`环境部署过程中发生错误：${payload.message}`)
    return
  }
  progressText.value = '部署完成'
  progressValue.value = 100
  for (const key of Object.keys(stepStatus)) {
    if (stepStatus[key] === 'running') stepStatus[key] = 'done'
  }
  ElMessage.success('环境部署已完成！\n\n注意：环境变量设置需要重新启动命令行窗口才能生效。')
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<FrontEnvDevLogPayload>(HostMessageNames.FrontEnvDevLog, onLog))
  disposers.push(onHostEvent<FrontEnvDevProgressPayload>(HostMessageNames.FrontEnvDevProgress, onProgress))
  disposers.push(onHostEvent<FrontEnvDevDonePayload>(HostMessageNames.FrontEnvDevDone, onDone))

  if (!nativeBridgeAvailable) return

  try {
    const state = await hostApi.frontEnvDev.state()
    drives.value = state.drives
    rootDir.value = state.defaultRootDir || state.fallbackRootDir
    isAdmin.value = state.isAdmin
    registry.value = state.registry
    steps.value = state.steps
    // 默认全选（旧版所有步骤初值都是勾选态）
    selectedStepIds.value = state.steps.map((s) => s.id)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
})

onUnmounted(() => {
  for (const dispose of disposers) dispose()
  if (nativeBridgeAvailable) {
    void hostApi.frontEnvDev.reset().catch(() => {})
  }
})
</script>

<template>
  <div class="frontenv">
    <!-- 顶部：根目录 + 操作 -->
    <section class="toolbar">
      <div class="field">
        <label id="yd-root-dir-label" class="label" for="yd-root-dir">部署根目录</label>
        <el-select
          id="yd-root-dir"
          v-model="rootDir"
          class="drive-select"
          :disabled="running"
          aria-labelledby="yd-root-dir-label"
        >
          <el-option v-for="drive in drives" :key="drive" :label="drive" :value="drive" />
        </el-select>

        <el-tag :type="isAdmin ? 'success' : 'danger'" size="small" effect="plain">
          <el-icon v-if="isAdmin"><CircleCheck /></el-icon>
          <el-icon v-else><WarningFilled /></el-icon>
          <span class="tag-text">{{ isAdmin ? '管理员权限' : '非管理员' }}</span>
        </el-tag>

        <span class="spacer" />

        <el-button :disabled="!canStart" type="primary" @click="onStart">开始部署</el-button>
        <el-button :disabled="!running" type="danger" plain @click="onCancel">取消</el-button>
      </div>

      <el-alert
        v-if="!isAdmin"
        type="warning"
        :closable="false"
        show-icon
        title="未以管理员身份运行"
        description="设置系统环境变量与系统 Path 需要管理员权限。建议关闭程序，右键以管理员身份运行后再部署。"
      />
    </section>

    <!-- 进度 -->
    <section class="progress-card">
      <el-progress
        :percentage="progressValue"
        :stroke-width="22"
        :text-inside="true"
        :status="progressText === '部署失败' ? 'exception' : progressValue >= 100 ? 'success' : undefined"
        class="progress-bar"
      />
      <p class="progress-text">{{ progressText }}</p>
      <p class="current-step">当前步骤：{{ currentStep }}</p>
    </section>

    <!-- 步骤勾选 -->
    <section class="steps-card">
      <div class="steps-head">
        <span>部署步骤（可自由勾选）：</span>
        <span class="muted">
          共 {{ steps.length }} 步，已选 {{ selectedCount }} 步 · 镜像源 {{ registry }}
        </span>
      </div>
      <el-checkbox-group v-model="selectedStepIds" class="steps-group">
        <div v-for="step in steps" :key="step.id" class="step-item">
          <el-tooltip :content="step.arguments || step.name" placement="right">
            <el-checkbox :value="step.id" :disabled="running">
              {{ step.name }}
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
      <p class="warn">
        ⚠️ 部署会写入系统级环境变量与 Path，属不可撤销操作，请确认后再执行。部署完成后需重新启动命令行窗口才能生效。
      </p>
    </section>

    <!-- 日志 -->
    <section class="pane-log">
      <div ref="logBox" class="log-box">
        <p v-for="(line, index) in logLines" :key="index" class="log-line">{{ line }}</p>
        <p v-if="logLines.length === 0" class="muted">部署日志将显示在这里。</p>
      </div>
    </section>
  </div>
</template>

<style scoped>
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
  font-size: 13px;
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
  font-size: 15px;
  font-weight: 700;
}

.current-step {
  margin: 2px 0 0;
  color: var(--el-text-color-secondary);
  font-size: 12px;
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
  margin-bottom: 6px;
  font-size: 13px;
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
  font-size: 12px;
}

/* 🔴 日志区保留最小高度：上面三块都是内容驱动的固定高，
   120px 是"至少还能看到 6 行输出"的下限（旧版是按比例摊、会被压扁） */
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
  font-family: 'Cascadia Mono', Consolas, 'Courier New', monospace;
  font-size: 12px;
  line-height: 1.5;
}

.log-line {
  margin: 0;
  white-space: pre-wrap;
  word-break: break-all;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}

.log-box .muted {
  margin: 0;
}

/* 标签内 图标+文字 间距（el-tag 内 flex 排布） */
.tag-text {
  margin-left: 4px;
}
</style>
