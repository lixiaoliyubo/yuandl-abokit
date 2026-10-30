<script setup lang="ts">
/**
 * Kubernetes YAML 生成器 —— 纯前端：勾选资源、填表单，输出多文档 YAML，
 * 并对「名称合法性、Ingress 后端、端口映射」做基础校验。
 *
 * 🔴 校验只报**确定的问题**（名称非法、指向不存在的后端）与**值得确认的偏差**
 *    （targetPort ≠ containerPort 通常是刻意的端口映射），不拦着用户导出。
 * 🔴 Deployment 的 selector 与 Pod 模板标签统一取 `app: <名称>`：两者不一致是
 *    apply 阶段最常见的失败原因，表单里不给它分离的机会。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { CopyDocument, DocumentChecked } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-k8s-yaml' })

const { t } = useI18n()

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 可生成的资源类型 */
const KINDS = ['Deployment', 'Service', 'Ingress', 'ConfigMap'] as const
type Kind = (typeof KINDS)[number]

const kinds = ref<Kind[]>([...KINDS])

/* ---- 基本信息 ---- */
const name = ref('web')
const namespace = ref('default')
const image = ref('nginx:1.27')
const replicas = ref(2)
const containerPort = ref(80)
const envText = ref('TZ=Asia/Shanghai')

/* ---- Service ---- */
const serviceType = ref('ClusterIP')
const servicePort = ref(80)
const targetPort = ref(80)

/* ---- Ingress ---- */
const ingressHost = ref('example.com')
const ingressPath = ref('/')
const ingressBackend = ref('')

/* ---- ConfigMap ---- */
const configText = ref('LOG_LEVEL=info')

/** 一条校验结果 */
interface Issue {
  /** error 会拦住使用，warning 只提示 */
  level: 'error' | 'warning'
  /** 词条键 */
  key: string
  /** 插值参数 */
  params: Record<string, unknown>
}

/** 解析 `KEY=VALUE` 行（跳过空行与 # 注释） */
function parsePairs(text: string): Array<[string, string]> {
  const out: Array<[string, string]> = []
  for (const line of text.split('\n')) {
    const trimmed = line.trim()
    if (!trimmed || trimmed.startsWith('#')) continue
    const index = trimmed.indexOf('=')
    if (index <= 0) continue
    out.push([trimmed.slice(0, index).trim(), trimmed.slice(index + 1).trim()])
  }
  return out
}

/** 是否勾选了某类资源 */
function has(kind: Kind): boolean {
  return kinds.value.includes(kind)
}

/** metadata 块（命名空间为空时整行省略） */
function metadataLines(resourceName: string, withLabels: boolean): string[] {
  const lines = [`  name: ${resourceName}`]
  const ns = namespace.value.trim()
  if (ns) lines.push(`  namespace: ${ns}`)
  if (withLabels) {
    lines.push('  labels:', `    app: ${name.value.trim() || 'app'}`)
  }
  return lines
}

/** Deployment 文档 */
const deploymentDoc = computed(() => {
  const app = name.value.trim() || 'app'
  const lines = ['apiVersion: apps/v1', 'kind: Deployment', 'metadata:', ...metadataLines(app, true), 'spec:']
  lines.push(`  replicas: ${replicas.value}`)
  lines.push('  selector:', '    matchLabels:', `      app: ${app}`)
  lines.push('  template:', '    metadata:', '      labels:', `        app: ${app}`)
  lines.push('    spec:', '      containers:')
  lines.push(`        - name: ${app}`, `          image: ${image.value.trim() || 'nginx:latest'}`)
  lines.push('          ports:', `            - containerPort: ${containerPort.value}`)
  const env = parsePairs(envText.value)
  if (env.length > 0) {
    lines.push('          env:')
    for (const [key, value] of env) {
      lines.push(`            - name: ${key}`, `              value: "${value.replace(/"/g, '\\"')}"`)
    }
  }
  return lines.join('\n')
})

/** Service 文档 */
const serviceDoc = computed(() => {
  const app = name.value.trim() || 'app'
  const lines = ['apiVersion: v1', 'kind: Service', 'metadata:', ...metadataLines(app, false), 'spec:']
  lines.push(`  type: ${serviceType.value}`)
  lines.push('  selector:', `    app: ${app}`)
  lines.push('  ports:', '    - name: http', `      port: ${servicePort.value}`, `      targetPort: ${targetPort.value}`, '      protocol: TCP')
  return lines.join('\n')
})

/** Ingress 实际使用的后端服务名（留空则跟随名称） */
const backendName = computed(() => ingressBackend.value.trim() || name.value.trim() || 'app')

/** Ingress 文档 */
const ingressDoc = computed(() => {
  const app = name.value.trim() || 'app'
  const lines = ['apiVersion: networking.k8s.io/v1', 'kind: Ingress', 'metadata:', ...metadataLines(app, false), 'spec:']
  lines.push('  rules:', `    - host: ${ingressHost.value.trim() || 'example.com'}`, '      http:', '        paths:')
  lines.push(`          - path: ${ingressPath.value.trim() || '/'}`, '            pathType: Prefix')
  lines.push('            backend:', '              service:', `                name: ${backendName.value}`, '                port:')
  lines.push(`                  number: ${servicePort.value}`)
  return lines.join('\n')
})

/** ConfigMap 文档 */
const configMapDoc = computed(() => {
  const app = name.value.trim() || 'app'
  const lines = ['apiVersion: v1', 'kind: ConfigMap', 'metadata:', ...metadataLines(`${app}-config`, false)]
  const data = parsePairs(configText.value)
  if (data.length === 0) {
    lines.push('data: {}')
  } else {
    lines.push('data:')
    for (const [key, value] of data) {
      lines.push(`  ${key}: "${value.replace(/"/g, '\\"')}"`)
    }
  }
  return lines.join('\n')
})

/** 多文档 YAML（按 Deployment → Service → Ingress → ConfigMap 固定顺序） */
const yaml = computed(() => {
  const docs: string[] = []
  if (has('Deployment')) docs.push(deploymentDoc.value)
  if (has('Service')) docs.push(serviceDoc.value)
  if (has('Ingress')) docs.push(ingressDoc.value)
  if (has('ConfigMap')) docs.push(configMapDoc.value)
  return docs.length > 0 ? `${docs.join('\n---\n')}\n` : ''
})

/** 校验结果 */
const issues = computed<Issue[]>(() => {
  const list: Issue[] = []
  const value = name.value.trim()
  if (!value) {
    list.push({ level: 'error', key: 'checkEmptyName', params: {} })
  } else if (!/^[a-z0-9]([-a-z0-9]*[a-z0-9])?$/.test(value)) {
    list.push({ level: 'error', key: 'checkName', params: { value } })
  }

  if (has('Ingress') && !has('Service')) {
    list.push({ level: 'warning', key: 'checkNoService', params: {} })
  }
  if (has('Ingress') && has('Service') && backendName.value !== value) {
    list.push({ level: 'warning', key: 'checkIngressBackend', params: { backend: backendName.value, name: value } })
  }
  if (has('Deployment') && has('Service') && targetPort.value !== containerPort.value) {
    list.push({
      level: 'warning',
      key: 'checkTargetPort',
      params: { target: targetPort.value, port: containerPort.value },
    })
  }
  return list
})

/** 复制 YAML */
async function copyYaml(): Promise<void> {
  try {
    await navigator.clipboard.writeText(yaml.value)
    ElMessage.success(t('pages.k8sYaml.copied'))
  } catch (error) {
    ElMessage.error(t('pages.k8sYaml.copyFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}

/** 另存为 .yml */
async function saveYaml(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.k8sYaml.saveUnavailable'))
    return
  }
  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.k8sYaml.pickSaveTitle'),
      filter: [
        t('pages.k8sYaml.filterYamlDesc'),
        t('pages.k8sYaml.filterYamlPattern'),
        t('pages.k8sYaml.filterAllDesc'),
        t('pages.k8sYaml.filterAllPattern'),
      ].join('|'),
      fileName: `${name.value.trim() || 'app'}.yml`,
    })
    if (picked.canceled || !picked.path) return
    const written = await hostApi.file.writeText(picked.path, yaml.value)
    ElMessage.success(t('pages.k8sYaml.saved', { path: written.path }))
  } catch (error) {
    ElMessage.error(t('pages.k8sYaml.saveFailed', { msg: error instanceof Error ? error.message : String(error) }))
  }
}
</script>

<template>
  <div class="k8s-page">
    <div class="columns-wrap">
      <!-- 左：表单 -->
      <div class="col">
        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.k8sYaml.kinds') }}</span>
          </template>
          <el-checkbox-group v-model="kinds" size="small" class="kind-group">
            <el-checkbox v-for="kind in KINDS" :key="kind" :value="kind">{{ kind }}</el-checkbox>
          </el-checkbox-group>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.k8sYaml.basic') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.name') }}</span>
              <el-input v-model="name" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.namespace') }}</span>
              <el-input v-model="namespace" size="small" />
            </div>
            <template v-if="has('Deployment')">
              <div class="row">
                <span class="lb">{{ t('pages.k8sYaml.image') }}</span>
                <el-input v-model="image" size="small" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.k8sYaml.replicas') }}</span>
                <el-input-number v-model="replicas" :min="0" :max="50" size="small" controls-position="right" class="num" />
              </div>
              <div class="row">
                <span class="lb">{{ t('pages.k8sYaml.containerPort') }}</span>
                <el-input-number v-model="containerPort" :min="1" :max="65535" size="small" controls-position="right" class="num" />
              </div>
              <div class="row row-top">
                <span class="lb">{{ t('pages.k8sYaml.env') }}</span>
                <el-input v-model="envText" type="textarea" :rows="3" size="small" :placeholder="t('pages.k8sYaml.envHint')" />
              </div>
            </template>
          </div>
        </el-card>

        <el-card v-if="has('Service')" shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.k8sYaml.service') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.serviceType') }}</span>
              <el-select v-model="serviceType" size="small" class="sel">
                <el-option label="ClusterIP" value="ClusterIP" />
                <el-option label="NodePort" value="NodePort" />
                <el-option label="LoadBalancer" value="LoadBalancer" />
              </el-select>
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.servicePort') }}</span>
              <el-input-number v-model="servicePort" :min="1" :max="65535" size="small" controls-position="right" class="num" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.targetPort') }}</span>
              <el-input-number v-model="targetPort" :min="1" :max="65535" size="small" controls-position="right" class="num" />
            </div>
          </div>
        </el-card>

        <el-card v-if="has('Ingress')" shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.k8sYaml.ingress') }}</span>
          </template>
          <div class="rows">
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.ingressHost') }}</span>
              <el-input v-model="ingressHost" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.ingressPath') }}</span>
              <el-input v-model="ingressPath" size="small" />
            </div>
            <div class="row">
              <span class="lb">{{ t('pages.k8sYaml.ingressBackend') }}</span>
              <el-input v-model="ingressBackend" size="small" :placeholder="name" />
            </div>
          </div>
        </el-card>

        <el-card v-if="has('ConfigMap')" shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.k8sYaml.configMap') }}</span>
          </template>
          <div class="rows">
            <div class="row row-top">
              <span class="lb">{{ t('pages.k8sYaml.configData') }}</span>
              <el-input v-model="configText" type="textarea" :rows="3" size="small" :placeholder="t('pages.k8sYaml.configDataHint')" />
            </div>
          </div>
        </el-card>
      </div>

      <!-- 右：输出 + 校验 -->
      <div class="col">
        <el-card shadow="never" class="panel output-panel">
          <template #header>
            <div class="panel-header">
              <span class="panel-title">{{ t('pages.k8sYaml.output') }}</span>
              <span class="panel-actions">
                <el-button size="small" text :icon="CopyDocument" @click="copyYaml">{{ t('pages.k8sYaml.copy') }}</el-button>
                <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="DocumentChecked" @click="saveYaml">
                  {{ t('pages.k8sYaml.save') }}
                </el-button>
              </span>
            </div>
          </template>
          <div class="code-wrap">
            <CodeEditor :model-value="yaml" language="yaml" readonly />
          </div>
        </el-card>

        <el-card shadow="never" class="panel">
          <template #header>
            <span class="panel-title">{{ t('pages.k8sYaml.checkTitle') }}</span>
          </template>
          <div class="issues">
            <el-alert v-if="issues.length === 0" type="success" :closable="false" show-icon :title="t('pages.k8sYaml.checkOk')" />
            <el-alert
              v-for="(issue, index) in issues"
              :key="`${issue.key}-${index}`"
              :type="issue.level === 'error' ? 'error' : 'warning'"
              :closable="false"
              show-icon
              :title="t(`pages.k8sYaml.${issue.key}`, issue.params)"
            />
          </div>
        </el-card>
      </div>
    </div>

    <div class="note">
      <span class="note-title">{{ t('pages.k8sYaml.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.k8sYaml.noteNamespace') }}</li>
        <li>{{ t('pages.k8sYaml.noteLabels') }}</li>
        <li>{{ t('pages.k8sYaml.noteApply') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.k8s-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.columns-wrap {
  display: grid;
  grid-template-columns: minmax(320px, 400px) minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.panel {
  min-width: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.panel-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.panel-actions {
  display: flex;
  gap: 4px;
}

.panel-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.kind-group {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 16px;
}

.rows {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.row {
  display: flex;
  align-items: center;
  gap: 12px;
  min-height: 30px;
}

.row-top {
  align-items: flex-start;
}

.lb {
  flex: 0 0 88px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.sel {
  flex: 1;
  min-width: 0;
}

.num {
  width: 130px;
}

.output-panel {
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    padding-top: 0;
  }
}

.code-wrap {
  flex: 1;
  min-height: 420px;
}

.issues {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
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
