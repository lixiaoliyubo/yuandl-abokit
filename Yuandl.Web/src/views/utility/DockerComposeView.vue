<script setup lang="ts">
/**
 * Docker Compose 片段生成 —— 纯前端，生成与校验都在 `utils/composeTemplates.ts`。
 *
 * 版式：上面是服务列表（`el-collapse`，一行一个服务，展开改参数），下面是只读输出。
 * 服务多的时候上方区域自己滚，输出区始终可见 —— 边改边看 yml 是这个工具的主要用法。
 *
 * 🔴 列表字段（端口 / 卷）用**逗号分隔的单行输入**，拆分时**保留空项**：
 *    一 trim 一过滤，用户敲完逗号就没了，第二个值永远输不进去。
 *    空项在生成与校验时都会被跳过，所以不影响结果。
 */
import { computed, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import {
  COMPOSE_PRESETS,
  createServiceFromPreset,
  generateCompose,
  validateCompose,
} from '@/utils/composeTemplates'
import type {
  ComposeEnvVar,
  ComposeIssue,
  ComposePreset,
  ComposeProject,
  ComposeRestart,
  ComposeService,
} from '@/utils/composeTemplates'
import { CopyDocument, Delete, DocumentChecked, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-docker-compose' })

const { t } = useI18n()

/** 重启策略选项（Compose 字面量，不翻译） */
const RESTART_OPTIONS: ComposeRestart[] = ['no', 'always', 'on-failure', 'unless-stopped']

/** 问题码 → 词条键 */
const ISSUE_KEYS: Record<string, string> = {
  noServices: 'issueNoServices',
  serviceNameEmpty: 'issueServiceNameEmpty',
  serviceNameInvalid: 'issueServiceNameInvalid',
  serviceDuplicate: 'issueServiceDuplicate',
  imageEmpty: 'issueImageEmpty',
  portInvalid: 'issuePortInvalid',
  portRange: 'issuePortRange',
  portConflict: 'issuePortConflict',
  volumeInvalid: 'issueVolumeInvalid',
  volumeNameInvalid: 'issueVolumeNameInvalid',
  envKeyInvalid: 'issueEnvKeyInvalid',
  healthcheckEmpty: 'issueHealthcheckEmpty',
  healthcheckMissing: 'issueHealthcheckMissing',
  dependsMissing: 'issueDependsMissing',
  dependsCycle: 'issueDependsCycle',
}

/** 新建一份默认编排（MySQL + Redis 是最常见的组合） */
function createDefaultProject(): ComposeProject {
  const mysql = COMPOSE_PRESETS.find((preset) => preset.id === 'mysql')!
  const redis = COMPOSE_PRESETS.find((preset) => preset.id === 'redis')!
  return {
    name: 'local-dev',
    services: [createServiceFromPreset(mysql, 'mysql'), createServiceFromPreset(redis, 'redis')],
  }
}

/** 编排模型 */
const project = reactive<ComposeProject>(createDefaultProject())

/** 展开中的服务（按索引，与列表同步增减） */
const activeNames = ref<string[]>(['0', '1'])

/** 校验问题 */
const issues = computed(() => validateCompose(project))

/** 严重问题数（决定输出区是否提示「先修再保存」） */
const errorCount = computed(() => issues.value.filter((item) => item.level === 'error').length)

/** 生成结果 */
const code = computed(() => generateCompose(project))

/** 列表字段 → 单行文本 */
function listText(items: string[]): string {
  return items.join(', ')
}

/**
 * 单行文本 → 列表字段。
 *
 * 🔴 保留空项：`3306:3306, ` 末尾的空串必须留着，否则用户无法接着输入第二个端口。
 */
function splitList(text: string): string[] {
  return text.split(',').map((item) => item.trim())
}

/** 环境变量 → 多行文本（`KEY=VALUE`，值为空时只写 KEY） */
function envText(items: ComposeEnvVar[]): string {
  return items.map((item) => (item.value.length > 0 ? `${item.key}=${item.value}` : item.key)).join('\n')
}

/** 多行文本 → 环境变量（同样保留空行，避免输入时光标跳动） */
function splitEnv(text: string): ComposeEnvVar[] {
  return text.split(/\r?\n/).map((line) => {
    const index = line.indexOf('=')
    return index < 0
      ? { key: line.trim(), value: '' }
      : { key: line.slice(0, index).trim(), value: line.slice(index + 1).trim() }
  })
}

/** 生成一个不重复的服务名（`mysql` → `mysql2` → `mysql3`） */
function uniqueName(base: string): string {
  const used = new Set(project.services.map((service) => service.name.trim()))
  if (!used.has(base)) {
    return base
  }
  let index = 2
  while (used.has(`${base}${index}`)) {
    index += 1
  }
  return `${base}${index}`
}

/** 从预设追加一个服务 */
function addService(preset: ComposePreset): void {
  project.services.push(createServiceFromPreset(preset, uniqueName(preset.id)))
  activeNames.value = [String(project.services.length - 1)]
}

/** 删除服务，并顺手把其它服务里指向它的依赖清掉 */
function removeService(index: number): void {
  const removed = project.services[index]
  project.services.splice(index, 1)
  if (!removed) {
    return
  }
  for (const service of project.services) {
    service.dependsOn = service.dependsOn.filter((item) => item !== removed.name)
  }
  // 索引位移后重新对齐展开项，避免「删了第 0 个，展开的是原来的第 1 个」
  activeNames.value = activeNames.value
    .map((name) => Number(name))
    .filter((value) => value !== index)
    .map((value) => (value > index ? value - 1 : value))
    .map((value) => String(value))
}

/** 可选依赖（排除自己，避免一眼就成环） */
function dependencyOptions(current: ComposeService): string[] {
  return project.services
    .map((service) => service.name.trim())
    .filter((name) => name.length > 0 && name !== current.name.trim())
}

/** 一条问题的展示文本 */
function issueText(issue: ComposeIssue): string {
  const key = ISSUE_KEYS[issue.code] ?? 'issueTitle'
  const message = t(`pages.dockerCompose.${key}`)
  if (!issue.service && !issue.detail) {
    return message
  }
  const parts = [issue.service, issue.detail].filter(
    (item): item is string => typeof item === 'string' && item.length > 0,
  )
  return `${message} — ${parts.join(' ')}`
}

/** 恢复默认编排 */
function reset(): void {
  const fresh = createDefaultProject()
  project.name = fresh.name
  project.services.splice(0, project.services.length, ...fresh.services)
  activeNames.value = ['0', '1']
}

/** 复制生成结果 */
async function copy(): Promise<void> {
  try {
    await navigator.clipboard.writeText(code.value)
    ElMessage.success(t('pages.dockerCompose.copied'))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.dockerCompose.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 保存到磁盘（桌面端走宿主另存对话框） */
async function save(): Promise<void> {
  if (!isHostAvailable()) {
    ElMessage.warning(t('pages.dockerCompose.hostUnavailable'))
    return
  }

  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.dockerCompose.saveTitle'),
      fileName: 'docker-compose.yml',
      filter: t('pages.dockerCompose.filterYaml'),
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, code.value)
    ElMessage.success(t('pages.dockerCompose.saved', { path: picked.path }))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.dockerCompose.saveFailed', { msg: formatHostError(error) }),
    )
  }
}
</script>

<template>
  <div class="compose-page">
    <el-card shadow="never" class="panel">
      <div class="toolbar">
        <span class="label">{{ t('pages.dockerCompose.projectName') }}</span>
        <el-input v-model="project.name" size="small" class="proj-input" clearable />
        <span class="label preset-label">{{ t('pages.dockerCompose.presetLabel') }}</span>
        <div class="presets">
          <el-button
            v-for="preset in COMPOSE_PRESETS"
            :key="preset.id"
            size="small"
            plain
            @click="addService(preset)"
          >
            {{ preset.title }}
          </el-button>
        </div>
        <el-button text size="small" class="reset" :icon="RefreshLeft" @click="reset">
          {{ t('pages.dockerCompose.reset') }}
        </el-button>
      </div>
      <div class="hint">{{ t('pages.dockerCompose.projectNameHint') }}</div>
      <div class="hint">{{ t('pages.dockerCompose.presetHint') }}</div>

      <el-alert
        v-if="issues.length > 0"
        type="warning"
        :closable="false"
        show-icon
        class="issues"
        :title="t('pages.dockerCompose.issueTitle')"
      >
        <ul class="issue-list">
          <li v-for="(issue, index) in issues" :key="index">{{ issueText(issue) }}</li>
        </ul>
      </el-alert>

      <el-empty
        v-if="project.services.length === 0"
        :description="t('pages.dockerCompose.serviceEmpty')"
        :image-size="72"
      />

      <el-collapse v-else v-model="activeNames" class="svc-list">
        <el-collapse-item
          v-for="(service, index) in project.services"
          :key="index"
          :name="String(index)"
        >
          <template #title>
            <div class="svc-head">
              <span class="svc-name">{{ service.name || t('pages.dockerCompose.unnamed') }}</span>
              <span class="svc-image">{{ service.image }}</span>
              <el-button
                link
                type="danger"
                size="small"
                class="svc-remove"
                :icon="Delete"
                @click.stop="removeService(index)"
              >
                {{ t('pages.dockerCompose.remove') }}
              </el-button>
            </div>
          </template>

          <div class="svc-grid">
            <div class="field">
              <span class="label">{{ t('pages.dockerCompose.serviceName') }}</span>
              <el-input v-model="service.name" size="small" />
            </div>
            <div class="field">
              <span class="label">{{ t('pages.dockerCompose.image') }}</span>
              <el-input v-model="service.image" size="small" />
            </div>
            <div class="field">
              <span class="label">{{ t('pages.dockerCompose.containerName') }}</span>
              <el-input v-model="service.containerName" size="small" placeholder="—" />
            </div>
            <div class="field">
              <span class="label">{{ t('pages.dockerCompose.restart') }}</span>
              <el-select v-model="service.restart" size="small">
                <el-option
                  v-for="item in RESTART_OPTIONS"
                  :key="item"
                  :label="item"
                  :value="item"
                />
              </el-select>
            </div>
            <div class="field">
              <span class="label">{{ t('pages.dockerCompose.ports') }}</span>
              <el-input
                :model-value="listText(service.ports)"
                size="small"
                placeholder="3306:3306"
                @update:model-value="(value: string) => (service.ports = splitList(value))"
              />
            </div>
            <div class="field">
              <span class="label">{{ t('pages.dockerCompose.volumes') }}</span>
              <el-input
                :model-value="listText(service.volumes)"
                size="small"
                placeholder="mysql-data:/var/lib/mysql"
                @update:model-value="(value: string) => (service.volumes = splitList(value))"
              />
            </div>
            <div class="field wide">
              <span class="label">{{ t('pages.dockerCompose.environment') }}</span>
              <el-input
                :model-value="envText(service.environment)"
                type="textarea"
                :rows="3"
                resize="vertical"
                :placeholder="'MYSQL_ROOT_PASSWORD=root'"
                @update:model-value="(value: string) => (service.environment = splitEnv(value))"
              />
            </div>
            <div class="field wide">
              <span class="label">{{ t('pages.dockerCompose.command') }}</span>
              <el-input v-model="service.command" size="small" placeholder="—" />
            </div>
            <div class="field wide">
              <span class="label">{{ t('pages.dockerCompose.dependsOn') }}</span>
              <el-select
                v-model="service.dependsOn"
                multiple
                size="small"
                collapse-tags
                :placeholder="'—'"
              >
                <el-option
                  v-for="item in dependencyOptions(service)"
                  :key="item"
                  :label="item"
                  :value="item"
                />
              </el-select>
            </div>
            <div class="field wide">
              <div class="health-head">
                <el-switch v-model="service.healthcheck.enabled" size="small" />
                <span class="label">{{ t('pages.dockerCompose.healthcheck') }}</span>
              </div>
              <div v-if="service.healthcheck.enabled" class="health-grid">
                <div class="field wide">
                  <span class="label">{{ t('pages.dockerCompose.healthcheckTest') }}</span>
                  <el-input v-model="service.healthcheck.test" size="small" />
                  <div class="hint">{{ t('pages.dockerCompose.healthcheckTestHint') }}</div>
                </div>
                <div class="field">
                  <span class="label">{{ t('pages.dockerCompose.interval') }}</span>
                  <el-input v-model="service.healthcheck.interval" size="small" />
                </div>
                <div class="field">
                  <span class="label">{{ t('pages.dockerCompose.timeout') }}</span>
                  <el-input v-model="service.healthcheck.timeout" size="small" />
                </div>
                <div class="field">
                  <span class="label">{{ t('pages.dockerCompose.retries') }}</span>
                  <el-input-number
                    v-model="service.healthcheck.retries"
                    :min="1"
                    :max="50"
                    size="small"
                    controls-position="right"
                    class="num"
                  />
                </div>
              </div>
            </div>
            <div class="hint wide">{{ t('pages.dockerCompose.portsHint') }}</div>
            <div class="hint wide">{{ t('pages.dockerCompose.volumesHint') }}</div>
            <div class="hint wide">{{ t('pages.dockerCompose.environmentHint') }}</div>
            <div class="hint wide">{{ t('pages.dockerCompose.dependsOnHint') }}</div>
          </div>
        </el-collapse-item>
      </el-collapse>
    </el-card>

    <el-card shadow="never" class="out-card">
      <template #header>
        <div class="out-head">
          <span class="out-title">{{ t('pages.dockerCompose.outputTitle') }}</span>
          <span class="out-hint">{{ t('pages.dockerCompose.outputHint') }}</span>
          <span v-if="errorCount > 0" class="out-error">{{ errorCount }}</span>
          <div class="out-actions">
            <el-button size="small" :icon="CopyDocument" @click="copy">{{ t('pages.dockerCompose.copy') }}</el-button>
            <el-button type="primary" size="small" :icon="DocumentChecked" @click="save">
              {{ t('pages.dockerCompose.save') }}
            </el-button>
          </div>
        </div>
      </template>

      <div class="editor-wrap">
        <CodeEditor :model-value="code" language="yaml" readonly />
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.compose-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
    padding: 10px 16px 12px;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 10px;
}

.presets {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.preset-label {
  margin-left: 8px;
}

.proj-input {
  width: 160px;
}

.reset {
  margin-left: auto;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.hint {
  margin-top: 4px;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.issues {
  margin-top: 10px;
}

.issue-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.svc-list {
  margin-top: 8px;
  border-top: none;

  :deep(.el-collapse-item__header) {
    height: 40px;
    line-height: 40px;
  }

  :deep(.el-collapse-item__content) {
    padding-bottom: 6px;
  }
}

.svc-head {
  display: flex;
  align-items: center;
  gap: 12px;
  width: 100%;
  min-width: 0;
  padding-right: 8px;
}

.svc-name {
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.svc-image {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.svc-remove {
  margin-left: auto;
}

.svc-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: 10px 20px;
  padding: 4px 4px 8px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.field.wide {
  grid-column: 1 / -1;
}

.health-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.health-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(160px, 1fr));
  gap: 10px 16px;
  margin-top: 6px;
  padding: 8px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.num {
  width: 100%;
}

.out-card {
  flex-shrink: 0;
  height: 34vh;
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__header) {
    padding: 8px 16px;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding: 8px 16px 12px;
  }
}

.out-head {
  display: flex;
  align-items: center;
  gap: 10px;
}

.out-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.out-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.out-error {
  padding: 0 6px;
  border-radius: 8px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-color-danger);
  background: var(--el-color-danger-light-9);
}

.out-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.editor-wrap {
  flex: 1;
  min-height: 120px;
  min-width: 0;
}

:deep(.el-empty) {
  padding: 20px 0;
}
</style>
