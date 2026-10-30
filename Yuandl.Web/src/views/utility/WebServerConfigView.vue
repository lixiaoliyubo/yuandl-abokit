<script setup lang="ts">
/**
 * Nginx / Caddy 配置生成与校验（§2.7）。
 *
 * 生成：表单（computed）→ nginx server 块 / Caddyfile 文本。
 * 校验两级：
 * 1. 宿主真校验（native.WebServerValidate，nginx -t / caddy validate 子进程）—— 装了引擎才可用；
 * 2. 前端结构校验（括号配对 + 指令白名单）—— 兜底，纯函数。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import type { WebServerDetectDto, WebServerValidateResultDto } from '@/types/host'
import { CircleCheck, DocumentChecked } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-web-server-config' })

const { t } = useI18n()

/* ---- 表单 ---- */
const engine = ref<'nginx' | 'caddy'>('nginx')
const domain = ref('example.com')
const httpPort = ref(80)
const tlsPort = ref(443)
const upstream = ref('http://127.0.0.1:8080')
const tlsEnabled = ref(true)
const gzipEnabled = ref(true)
const cacheEnabled = ref(true)
const spaFallback = ref(true)
const headersText = ref('')

/** 检测结果（装了哪个引擎） */
const detect = ref<WebServerDetectDto | null>(null)

onMounted(async () => {
  try {
    detect.value = await hostApi.native.webServerDetect()
  } catch {
    detect.value = { nginxPath: null, caddyPath: null }
  }
})

/** 取已探测到的引擎可执行文件路径；未安装或尚未探测完返回 null（据此决定走真校验还是纯前端兜底）。 */
function enginePath(name: 'nginx' | 'caddy'): string | null {
  if (!detect.value) {
    return null
  }

  return name === 'nginx' ? detect.value.nginxPath : detect.value.caddyPath
}

/* ---- 配置生成 ---- */

const nginxConfig = computed(() => {
  const lines: string[] = []
  lines.push(`server {`)
  lines.push(`    listen ${httpPort.value};`)
  if (tlsEnabled.value) {
    lines.push(`    listen ${tlsPort.value} ssl;`)
    lines.push(`    server_name ${domain.value};`)
  }

  lines.push(`    server_name ${domain.value};`)
  lines.push(``)
  if (gzipEnabled.value) {
    lines.push(`    gzip on;`)
    lines.push(`    gzip_types text/css application/javascript application/json image/svg+xml;`)
    lines.push(``)
  }

  if (cacheEnabled.value) {
    lines.push(`    location /assets/ {`)
    lines.push(`        expires 30d;`)
    lines.push(`        add_header Cache-Control "public, immutable";`)
    lines.push(`    }`)
    lines.push(``)
  }

  lines.push(`    location / {`)
  if (spaFallback.value) {
    lines.push(`        try_files $uri $uri/ /index.html;`)
  }

  lines.push(`        proxy_pass ${upstream.value};`)
  lines.push(`        proxy_http_version 1.1;`)
  lines.push(`        proxy_set_header Host $host;`)
  for (const line of customHeaders()) {
    lines.push(`        proxy_set_header ${line};`)
  }

  lines.push(`    }`)
  lines.push(`}`)
  return lines.join('\n')
})

const caddyConfig = computed(() => {
  const lines: string[] = []
  // Caddy：域名即自动 HTTPS；关自动 TLS 时用 :port 形式
  const site = tlsEnabled.value ? domain.value : `:${httpPort.value}`
  lines.push(`${site} {`)
  if (!tlsEnabled.value || tlsPort.value !== 443) {
    lines.push(`    :${tlsEnabled.value ? tlsPort.value : httpPort.value}`)
  }

  lines.push(`    reverse_proxy ${upstream.value} {`)
  for (const line of customHeaders()) {
    // Caddy 头写法：header_up X-Real-IP {remote_host}
    lines.push(`        header_up ${line.replace('$remote_addr', '{remote_host}')}`)
  }

  lines.push(`    }`)
  lines.push(``)
  if (gzipEnabled.value) {
    lines.push(`    encode gzip`)
  }

  if (cacheEnabled.value) {
    lines.push(`    @assets path /assets/*`)
    lines.push(`    header @assets Cache-Control "public, immutable"`)
  }

  if (spaFallback.value) {
    lines.push(`    try_files {path} /index.html`)
  }

  lines.push(`}`)
  return lines.join('\n')
})

/** 自定义响应头文本域 → 去空行去首尾空白的行数组（`add_header` 逐行生成用）。 */
function customHeaders(): string[] {
  return headersText.value
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.length > 0)
}

const configText = computed(() => (engine.value === 'nginx' ? nginxConfig.value : caddyConfig.value))

/* ---- 结构校验（纯前端兜底） ---- */

/** nginx 常用指令白名单（生成器覆盖到的范围；不在名单的一律报错，防误配静默通过） */
const NGINX_DIRECTIVES = new Set([
  'server', 'listen', 'server_name', 'location', 'proxy_pass', 'proxy_http_version',
  'proxy_set_header', 'gzip', 'gzip_types', 'expires', 'add_header', 'try_files',
  'root', 'index', 'return', 'rewrite', 'ssl_certificate', 'ssl_certificate_key',
])

const structResult = ref<string | null>(null)

/**
 * 纯前端结构校验（引擎没装时的兜底）：nginx 查大括号配对 + 指令白名单，Caddyfile 只查括号配对。
 * 返回 null 表示通过，否则返回可直接展示的错误文案。
 */
function structuralCheck(): string | null {
  if (engine.value === 'nginx') {
    // 大括号配对
    let depth = 0
    const lines = nginxConfig.value.split('\n')
    lines.forEach((line, index) => {
      depth += (line.match(/{/g) ?? []).length - (line.match(/}/g) ?? []).length
      if (depth < 0) {
        structResult.value = t('pages.webServerConfig.structFailed', {
          msg: `line ${index + 1}`,
        })
      }
    })
    if (depth !== 0) {
      return t('pages.webServerConfig.braceMismatch', { expected: String(depth) })
    }

    // 指令白名单（块开头与简单指令都要命中）
    for (let index = 0; index < lines.length; index += 1) {
      const line = lines[index].trim()
      if (line.length === 0 || line.startsWith('#')) {
        continue
      }

      const directive = line.split(/[\s{;]/)[0]
      if (directive && !NGINX_DIRECTIVES.has(directive)) {
        return t('pages.webServerConfig.unknownDirective', { line: String(index + 1), directive })
      }
    }

    return null
  }

  // Caddyfile：只查大括号配对（指令集大，白名单只列本生成器可能产出的）
  const depth = (caddyConfig.value.match(/{/g) ?? []).length - (caddyConfig.value.match(/}/g) ?? []).length
  if (depth !== 0) {
    return t('pages.webServerConfig.braceMismatch', { expected: String(-depth) })
  }

  return null
}

/* ---- 校验动作 ---- */
const validating = ref(false)
const hostResult = ref<WebServerValidateResultDto | null>(null)
const structNote = ref<string | null>(null)

/** 校验配置：引擎已安装就交给宿主跑官方 `-t` 真校验，没装则退化为纯前端结构校验。 */
async function validate(): Promise<void> {
  hostResult.value = null
  structNote.value = null
  validating.value = true
  try {
    const installed = enginePath(engine.value) !== null
    if (installed) {
      hostResult.value = await hostApi.native.webServerValidate(engine.value, configText.value)
      return
    }

    const problem = structuralCheck()
    structNote.value = problem ?? t('pages.webServerConfig.structOk')
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  } finally {
    validating.value = false
  }
}

/** 另存配置文件：默认文件名按引擎给成 `nginx.conf` / `Caddyfile`，用户可改路径与名字。 */
async function saveConfig(): Promise<void> {
  try {
    const defaultName = engine.value === 'nginx' ? 'nginx.conf' : 'Caddyfile'
    const picked = await hostApi.file.pickSave({
      title: t('pages.webServerConfig.saveTitle'),
      fileName: defaultName,
    })
    if (!picked?.path) {
      return
    }

    await hostApi.file.writeText(picked.path, configText.value)
    ElMessage.success(picked.path)
  } catch (error) {
    ElMessage.error(error instanceof Error ? error.message : String(error))
  }
}
</script>

<template>
  <div class="page">
    <div class="columns">
      <!-- 表单 -->
      <el-card shadow="never" class="panel col">
        <template #header>
          <div class="toolbar">
            <span class="panel-title">{{ t('pages.webServerConfig.title') }}</span>
            <el-radio-group v-model="engine" size="small">
              <el-radio-button value="nginx">Nginx</el-radio-button>
              <el-radio-button value="caddy">Caddy</el-radio-button>
            </el-radio-group>
          </div>
        </template>

        <el-form label-width="140px" label-position="right" size="small">
          <el-form-item :label="t('pages.webServerConfig.domainLabel')">
            <el-input v-model="domain" :placeholder="t('pages.webServerConfig.domainPlaceholder')" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.portLabel')">
            <el-input-number v-model="httpPort" :min="1" :max="65535" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.tlsLabel')">
            <el-switch v-model="tlsEnabled" />
            <el-input-number v-if="tlsEnabled" v-model="tlsPort" :min="1" :max="65535" class="tls-port" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.upstreamLabel')">
            <el-input v-model="upstream" :placeholder="t('pages.webServerConfig.upstreamPlaceholder')" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.gzipLabel')">
            <el-switch v-model="gzipEnabled" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.cacheLabel')">
            <el-switch v-model="cacheEnabled" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.spaLabel')">
            <el-switch v-model="spaFallback" />
          </el-form-item>
          <el-form-item :label="t('pages.webServerConfig.headersLabel')">
            <el-input v-model="headersText" type="textarea" :rows="3" :placeholder="t('pages.webServerConfig.headersPlaceholder')" />
          </el-form-item>
        </el-form>

        <div class="detect-row" v-if="detect">
          <span class="detect-label">{{ t('pages.webServerConfig.detectLabel') }}:</span>
          <el-tag size="small" :type="enginePath('nginx') ? 'success' : 'info'" disable-transitions>
            Nginx {{ enginePath('nginx') ? t('pages.webServerConfig.found') : t('pages.webServerConfig.notFound') }}
          </el-tag>
          <el-tag size="small" :type="enginePath('caddy') ? 'success' : 'info'" disable-transitions>
            Caddy {{ enginePath('caddy') ? t('pages.webServerConfig.found') : t('pages.webServerConfig.notFound') }}
          </el-tag>
        </div>
      </el-card>

      <!-- 输出 + 校验 -->
      <el-card shadow="never" class="panel col">
        <template #header>
          <div class="toolbar">
            <span class="panel-title">{{ t('pages.webServerConfig.outputTitle') }}</span>
            <el-button size="small" type="primary" :loading="validating" :icon="CircleCheck" @click="validate">
              {{ validating ? t('pages.webServerConfig.validating') : t('pages.webServerConfig.validate') }}
            </el-button>
            <el-button size="small" :icon="DocumentChecked" @click="saveConfig">{{ t('pages.webServerConfig.save') }}</el-button>
          </div>
        </template>

        <CodeEditor v-model="configText" :language="null" readonly />

        <template v-if="hostResult">
          <el-alert
            v-if="hostResult.available"
            :type="hostResult.ok ? 'success' : 'error'"
            :title="hostResult.ok ? t('pages.webServerConfig.validateOk') : t('pages.webServerConfig.validateFailed')"
            :closable="false"
            show-icon
            class="result-alert"
          />
          <el-alert
            v-else
            :type="'warning'"
            :title="t('pages.webServerConfig.notInstalled', { engine: hostResult.engine })"
            :closable="false"
            show-icon
            class="result-alert"
          />
          <pre v-if="hostResult.output" class="validator-output">{{ hostResult.output }}</pre>
        </template>
        <el-alert
          v-else-if="structNote"
          :type="structNote === t('pages.webServerConfig.structOk') ? 'success' : 'error'"
          :title="structNote"
          :closable="false"
          show-icon
          class="result-alert"
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.columns {
  display: grid;
  grid-template-columns: minmax(360px, 5fr) minmax(0, 7fr);
  gap: var(--yd-space-4);
  min-height: 0;
  flex: 1;
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;
  min-width: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    min-height: 0;
    flex: 1;
    overflow: auto;
  }
}

.panel-title {
  font-weight: 600;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-3);
  flex-wrap: wrap;
}

.tls-port {
  margin-left: var(--yd-space-3);
}

.detect-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  margin-top: var(--yd-space-3);
  flex-wrap: wrap;
}

.detect-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.result-alert {
  margin-top: var(--yd-space-3);
}

.validator-output {
  margin: var(--yd-space-2) 0 0;
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  white-space: pre-wrap;
  word-break: break-all;
  background: var(--el-fill-color-light);
  border-radius: 4px;
  padding: var(--yd-space-2);
  max-height: 160px;
  overflow: auto;
}
</style>
