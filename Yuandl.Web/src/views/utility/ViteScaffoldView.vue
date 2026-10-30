<script setup lang="ts">
/**
 * Vite 项目一键搭建（#60）—— 向导参数全部在宿主侧落地，页面只负责收集与展示。
 *
 * 交互是「一次发起 + 事件回推」：`start` 返回 taskId 后，日志与终态都由宿主推过来。
 * 因此这里有两处必须小心：
 * 1. 先置 `running` 再 `await start`：宿主可能在校验通过的瞬间就推第一条日志，
 *    若等 invoke 返回才允许接收，开头几行会丢；
 * 2. 日志按 taskId 过滤：上一轮任务迟到的消息不能落到新一轮的日志里。
 */
import { computed, nextTick, onMounted, onUnmounted, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isHostAvailable, onHostEvent, viteScaffold } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { HostMessageNames } from '@/api/messages'
import { ensureDependencies } from '@/composables/useDependencyGuard'
import type {
  ViteScaffoldDonePayload,
  ViteScaffoldEnvResult,
  ViteScaffoldLogPayload,
} from '@/types/host'
import { CopyDocument, Delete, FolderOpened, Refresh, VideoPlay } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-vite-scaffold' })

const { t } = useI18n()

/** 模板类型 */
type Template = 'vue' | 'react'
/** 样式语言 */
type CssLanguage = 'css' | 'scss' | 'less'
/** 包管理器 */
type Manager = 'npm' | 'pnpm' | 'yarn'

/** 一条日志 */
interface LogLine {
  id: number
  time: string
  level: string
  text: string
}

/** 附加项定义（`vueOnly` 的在 React 模板下不可选） */
const ADDONS: Array<{ id: string; labelKey: string; vueOnly: boolean }> = [
  { id: 'element-plus', labelKey: 'addonElementPlus', vueOnly: true },
  { id: 'pinia', labelKey: 'addonPinia', vueOnly: true },
  { id: 'router', labelKey: 'addonRouter', vueOnly: true },
  { id: 'axios', labelKey: 'addonAxios', vueOnly: false },
  { id: 'eslint', labelKey: 'addonEslint', vueOnly: false },
  { id: 'vitest', labelKey: 'addonVitest', vueOnly: false },
]

/** 环境探测结果 */
const env = ref<ViteScaffoldEnvResult | null>(null)
/** 环境探测中 */
const envLoading = ref(false)

/** 父目录 */
const parentDir = ref('')
/** 目录名 */
const projectName = ref('my-app')
/** 模板 */
const template = ref<Template>('vue')
/** 是否 TypeScript */
const typeScript = ref(true)
/** 样式语言 */
const cssLanguage = ref<CssLanguage>('scss')
/** 是否使用 script setup */
const scriptSetup = ref(true)
/** 勾选的附加项 */
const addons = ref<string[]>(['element-plus', 'pinia', 'router', 'axios', 'eslint', 'vitest'])
/** 包管理器 */
const packageManager = ref<Manager>('npm')
/** 是否 git init */
const gitInit = ref(true)
/** 是否安装依赖 */
const installDeps = ref(true)
/** 是否生成 .env 系列 */
const genEnv = ref(true)
/** 是否生成 .gitignore */
const genGitignore = ref(true)
/** 是否生成 .editorconfig */
const genEditorconfig = ref(true)

/** 是否有任务在跑 */
const running = ref(false)
/** 当前（或刚结束）的任务 id */
const taskId = ref('')
/** 日志 */
const logs = ref<LogLine[]>([])
/** 日志容器（自动滚到底） */
const logBox = ref<HTMLElement | null>(null)
/** 日志自增 id */
let nextLogId = 1

/** 目录名规则：与宿主保持一致，前端先挡一次（给即时反馈） */
const NAME_PATTERN = /^[a-z0-9][a-z0-9._-]{0,63}$/

/** 目录名是否合法 */
const nameValid = computed(() => NAME_PATTERN.test(projectName.value.trim()))

/** 目标完整路径（仅展示） */
const finalPath = computed(() => {
  const parent = parentDir.value.trim().replace(/[\\/]+$/, '')
  const name = projectName.value.trim()
  if (!parent || !name) {
    return ''
  }
  return `${parent}\\${name}`
})

/** 可用的包管理器（未安装的置灰） */
const managers = computed(() => env.value?.managers ?? [])

/** 某个包管理器是否可用 */
function managerAvailable(id: Manager): boolean {
  return managers.value.some((item) => item.id === id)
}

/** Node 是否可用 */
const nodeAvailable = computed(() => env.value?.nodeAvailable === true)

/** 能否开始 */
const canStart = computed(
  () =>
    !running.value &&
    parentDir.value.trim().length > 0 &&
    nameValid.value &&
    (!installDeps.value || (nodeAvailable.value && managerAvailable(packageManager.value))),
)

/** 记录一条日志 */
function pushLog(level: string, text: string): void {
  if (!text) {
    return
  }

  const now = new Date()
  const time = `${String(now.getHours()).padStart(2, '0')}:${String(now.getMinutes()).padStart(2, '0')}:${String(now.getSeconds()).padStart(2, '0')}`
  logs.value.push({ id: nextLogId, time, level, text })
  nextLogId += 1

  // 长任务日志可能几千行：留最近 1000 行，避免 DOM 无限增长
  if (logs.value.length > 1000) {
    logs.value.splice(0, logs.value.length - 1000)
  }
}

/** 日志变化后滚到底 */
watch(
  () => logs.value.length,
  async () => {
    await nextTick()
    const box = logBox.value
    if (box) {
      box.scrollTop = box.scrollHeight
    }
  },
)

/** 探测本机环境 */
async function detectEnv(): Promise<void> {
  if (!isHostAvailable()) {
    return
  }

  envLoading.value = true
  try {
    const result = await viteScaffold.detect()
    env.value = result
    // 默认选中首个可用的包管理器（用户没装 npm 之外的也能直接用）
    if (!managerAvailable(packageManager.value)) {
      const first = result.managers[0]
      if (first) {
        packageManager.value = first.id as Manager
      }
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  } finally {
    envLoading.value = false
  }
}

/** 选父目录 */
async function pickFolder(): Promise<void> {
  if (!isHostAvailable()) {
    ElMessage.warning(t('pages.viteScaffold.hostUnavailable'))
    return
  }

  try {
    const picked = await hostApi.file.pickFolder({ title: t('pages.viteScaffold.parentDir') })
    if (picked?.path) {
      parentDir.value = picked.path
    }
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 切换模板时清掉 Vue 专属附加项，避免把 Element Plus 装进 React 工程 */
watch(template, (value) => {
  if (value !== 'react') {
    return
  }
  addons.value = addons.value.filter((id) => !ADDONS.find((item) => item.id === id)?.vueOnly)
})

/** 开始搭建 */
async function start(): Promise<void> {
  if (!canStart.value || !isHostAvailable()) {
    if (!isHostAvailable()) {
      ElMessage.warning(t('pages.viteScaffold.hostUnavailable'))
    }
    return
  }

  // 缺依赖引导（B3 #12）：node 必需；包管理器至少要有一个（用户选中的那个优先检查）。
  const depsReady = await ensureDependencies(['node'])
    && await ensureDependencies([packageManager.value])
  if (!depsReady) {
    return
  }

  running.value = true
  taskId.value = ''
  logs.value = []

  try {
    const started = await viteScaffold.start({
      parentDirectory: parentDir.value.trim(),
      projectName: projectName.value.trim(),
      template: template.value,
      typeScript: typeScript.value,
      cssLanguage: cssLanguage.value,
      scriptSetup: scriptSetup.value,
      addons: addons.value,
      packageManager: packageManager.value,
      gitInit: gitInit.value,
      installDependencies: installDeps.value,
      generateEnvFiles: genEnv.value,
      generateGitignore: genGitignore.value,
      generateEditorconfig: genEditorconfig.value,
    })
    taskId.value = started.taskId
  } catch (error) {
    running.value = false
    ElMessage.error(formatHostError(error))
  }
}

/** 取消任务 */
async function cancel(): Promise<void> {
  try {
    await viteScaffold.cancel()
    ElMessage.warning(t('pages.viteScaffold.cancelRequested'))
  } catch (error) {
    ElMessage.error(formatHostError(error))
  }
}

/** 日志文本：词条键由前端渲染，原始输出原样展示 */
function logText(payload: ViteScaffoldLogPayload): string {
  if (payload.messageKey) {
    return t(payload.messageKey, payload.messageParams ?? {})
  }
  return payload.detail ?? ''
}

/** 宿主日志回推 */
function onLog(payload: ViteScaffoldLogPayload): void {
  // 任务 id 尚未落地时（首条日志早于 invoke 返回）也接收，避免吞掉开头几步
  if (payload.taskId && taskId.value && payload.taskId !== taskId.value) {
    return
  }
  pushLog(payload.level, logText(payload))
}

/** 宿主终态回推 */
function onDone(payload: ViteScaffoldDonePayload): void {
  if (payload.taskId && taskId.value && payload.taskId !== taskId.value) {
    return
  }

  running.value = false
  taskId.value = payload.taskId

  if (payload.canceled) {
    ElMessage.warning(t('pages.viteScaffold.canceledToast'))
    return
  }

  if (!payload.success) {
    const reason = payload.messageKey
      ? t(payload.messageKey, payload.messageParams ?? {})
      : ''
    ElMessage.error(reason ? `${t('pages.viteScaffold.failed')}：${reason}` : t('pages.viteScaffold.failed'))
    return
  }

  ElMessage.success(t('pages.viteScaffold.success', { path: payload.directory }))
}

/** 复制日志 */
async function copyLog(): Promise<void> {
  if (logs.value.length === 0) {
    return
  }

  const text = logs.value.map((line) => `[${line.time}] ${line.text}`).join('\n')
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success(t('pages.viteScaffold.copied'))
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}

/** 卸载句柄 */
const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<ViteScaffoldLogPayload>(HostMessageNames.ViteScaffoldLog, onLog))
  disposers.push(onHostEvent<ViteScaffoldDonePayload>(HostMessageNames.ViteScaffoldDone, onDone))
  await detectEnv()
})

onUnmounted(() => {
  disposers.forEach((dispose) => dispose())
  disposers.length = 0
})
</script>

<template>
  <div class="scaffold-page">
    <div class="split">
      <el-card shadow="never" class="panel form-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.viteScaffold.title') }}</span>
            <span class="panel-subtitle">{{ t('pages.viteScaffold.subtitle') }}</span>
          </div>
        </template>

        <div class="form-body">
          <el-alert
            v-if="env && !env.nodeAvailable"
            type="warning"
            :closable="false"
            show-icon
            :title="t('pages.viteScaffold.envMissing')"
            class="alert"
          />

          <div class="env-bar">
            <span class="env-item">
              <span class="env-label">{{ t('pages.viteScaffold.envNode') }}</span>
              <span class="env-value">{{ env?.nodeVersion || '—' }}</span>
            </span>
            <span class="env-item">
              <span class="env-label">{{ t('pages.viteScaffold.envManagers') }}</span>
              <span class="env-value">
                {{ managers.map((item) => `${item.id} ${item.version}`).join(' · ') || '—' }}
              </span>
            </span>
            <el-button size="small" text :loading="envLoading" :icon="Refresh" @click="detectEnv">
              {{ t('pages.viteScaffold.envRefresh') }}
            </el-button>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.viteScaffold.targetTitle') }}</div>
            <div class="field-row">
              <el-input
                v-model="parentDir"
                :placeholder="t('pages.viteScaffold.parentDirPlaceholder')"
                class="parent-input"
              >
                <template #prepend>{{ t('pages.viteScaffold.parentDir') }}</template>
              </el-input>
              <el-button :icon="FolderOpened" @click="pickFolder">{{ t('pages.viteScaffold.pickFolder') }}</el-button>
            </div>
            <div class="field-row">
              <el-input v-model="projectName" class="name-input" :placeholder="t('pages.viteScaffold.projectNamePlaceholder')">
                <template #prepend>{{ t('pages.viteScaffold.projectName') }}</template>
              </el-input>
              <span v-if="!nameValid" class="field-error">{{ t('pages.viteScaffold.projectNameHint') }}</span>
              <span v-else-if="finalPath" class="field-path">
                {{ t('pages.viteScaffold.finalPath') }}：{{ finalPath }}
              </span>
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.viteScaffold.templateTitle') }}</div>
            <div class="field-row">
              <el-radio-group v-model="template" size="small">
                <el-radio-button value="vue">{{ t('pages.viteScaffold.templateVue') }}</el-radio-button>
                <el-radio-button value="react">{{ t('pages.viteScaffold.templateReact') }}</el-radio-button>
              </el-radio-group>

              <span class="switch-item">
                <el-switch v-model="typeScript" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.typeScript') }}</span>
              </span>

              <span class="switch-item">
                <span class="switch-label">{{ t('pages.viteScaffold.cssLanguage') }}</span>
                <el-select v-model="cssLanguage" size="small" class="css-select">
                  <el-option label="CSS" value="css" />
                  <el-option label="SCSS" value="scss" />
                  <el-option label="Less" value="less" />
                </el-select>
              </span>

              <span v-if="template === 'vue'" class="switch-item">
                <el-switch v-model="scriptSetup" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.scriptSetup') }}</span>
              </span>
            </div>
            <div class="section-hint">
              {{ t('pages.viteScaffold.typeScriptHint') }} · {{ t('pages.viteScaffold.scriptSetupHint') }}
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.viteScaffold.addonsTitle') }}</div>
            <el-checkbox-group v-model="addons" class="addon-group">
              <el-checkbox
                v-for="item in ADDONS"
                :key="item.id"
                :value="item.id"
                :disabled="item.vueOnly && template === 'react'"
              >
                {{ t(`pages.viteScaffold.${item.labelKey}`) }}
              </el-checkbox>
            </el-checkbox-group>
            <div v-if="template === 'react'" class="section-hint">
              {{ t('pages.viteScaffold.addonsVueOnlyHint') }}
            </div>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.viteScaffold.managerTitle') }}</div>
            <el-radio-group v-model="packageManager" size="small">
              <el-radio-button
                v-for="item in ['npm', 'pnpm', 'yarn'] as Manager[]"
                :key="item"
                :value="item"
                :disabled="!managerAvailable(item)"
              >
                {{ item }}
              </el-radio-button>
            </el-radio-group>
          </div>

          <el-divider class="divider" />

          <div class="section">
            <div class="section-title">{{ t('pages.viteScaffold.extrasTitle') }}</div>
            <div class="switch-grid">
              <span class="switch-item">
                <el-switch v-model="installDeps" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.installDeps') }}</span>
              </span>
              <span class="switch-item">
                <el-switch v-model="gitInit" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.gitInit') }}</span>
              </span>
              <span class="switch-item">
                <el-switch v-model="genEnv" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.genEnv') }}</span>
              </span>
              <span class="switch-item">
                <el-switch v-model="genGitignore" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.genGitignore') }}</span>
              </span>
              <span class="switch-item">
                <el-switch v-model="genEditorconfig" size="small" />
                <span class="switch-label">{{ t('pages.viteScaffold.genEditorconfig') }}</span>
              </span>
            </div>
            <div class="section-hint">{{ t('pages.viteScaffold.installDepsHint') }}</div>
          </div>

          <div class="note">
            <span class="note-title">{{ t('pages.viteScaffold.noteTitle') }}</span>
            <ul class="note-list">
              <li>{{ t('pages.viteScaffold.noteSafe') }}</li>
              <li>{{ t('pages.viteScaffold.noteInstall') }}</li>
              <li>{{ t('pages.viteScaffold.noteGit') }}</li>
              <li>{{ t('pages.viteScaffold.noteGenerated') }}</li>
            </ul>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="panel log-panel">
        <template #header>
          <div class="panel-header">
            <span class="panel-title">{{ t('pages.viteScaffold.logTitle') }}</span>
            <div class="log-actions">
              <el-button size="small" text :disabled="logs.length === 0" :icon="CopyDocument" @click="copyLog">
                {{ t('pages.viteScaffold.copyLog') }}
              </el-button>
              <el-button size="small" text :disabled="logs.length === 0" :icon="Delete" @click="logs = []">
                {{ t('pages.viteScaffold.clearLog') }}
              </el-button>
              <el-button v-if="running" size="small" type="warning" plain @click="cancel">
                {{ t('pages.viteScaffold.cancel') }}
              </el-button>
              <el-button v-else size="small" type="primary" :disabled="!canStart" :icon="VideoPlay" @click="start">
                {{ t('pages.viteScaffold.start') }}
              </el-button>
            </div>
          </div>
        </template>

        <div ref="logBox" class="log-box">
          <div v-if="logs.length === 0" class="log-empty">{{ t('pages.viteScaffold.logEmpty') }}</div>
          <div v-for="line in logs" :key="line.id" class="log-line" :class="`is-${line.level}`">
            <span class="log-time">{{ line.time }}</span>
            <span class="log-text">{{ line.text }}</span>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.scaffold-page {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.split {
  display: grid;
  grid-template-columns: minmax(380px, 460px) minmax(0, 1fr);
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;
  min-width: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    padding: 12px 16px;
  }
}

.form-panel {
  :deep(.el-card__body) {
    overflow-y: auto;
    display: block;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px 12px;
  min-height: 24px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.panel-subtitle {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.form-body {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.alert {
  margin-bottom: 4px;
}

.env-bar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 18px;
}

.env-item {
  display: flex;
  align-items: baseline;
  gap: 6px;
}

.env-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.env-value {
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-primary);
}

.section {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.section-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 12px;
}

.parent-input {
  flex: 1;
  min-width: 200px;
}

.name-input {
  width: 260px;
  flex-shrink: 0;
}

.field-error {
  font-size: var(--yd-font-xs);
  color: var(--el-color-warning);
}

.field-path {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  word-break: break-all;
}

.switch-item {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.switch-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.css-select {
  width: 100px;
}

.switch-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
  gap: 8px 16px;
}

.addon-group {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 16px;
}

.section-hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.divider {
  margin: 2px 0;
}

.log-panel {
  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
  }
}

.log-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-left: auto;
}

.log-box {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-blank);
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.log-empty {
  color: var(--el-text-color-placeholder);
}

.log-line {
  display: flex;
  gap: 10px;
  white-space: pre-wrap;
  word-break: break-all;
}

.log-time {
  flex-shrink: 0;
  color: var(--el-text-color-placeholder);
}

.log-text {
  color: var(--el-text-color-regular);
}

.log-line.is-warn .log-text {
  color: var(--el-color-warning);
}

.log-line.is-error .log-text {
  color: var(--el-color-danger);
}

.note {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin-top: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
