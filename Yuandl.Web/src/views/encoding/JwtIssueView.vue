<script setup lang="ts">
/**
 * JWT 签发器（#40）。
 *
 * 与「JWT 工具」页的分工：
 * - 本页是**造 token**的专用工作台：算法可选 HS/RS/PS/ES，header 与 claims 可逐项编辑，
 *   `exp` 由「有效期 + 单位」换算，`kid` 可填（多密钥轮换时的必需项）；
 * - 签名之后一键交接到验签页（sessionStorage 一次性传递 token + 密钥），
 *   不用复制粘贴两次。
 *
 * 签名路径：
 * - HS256/384/512 → 浏览器 `crypto.subtle`（`utils/jwt.ts` 的 `signJwtHmac`）；
 * - RS / PS / ES → 宿主 `native.JwtSign`（私钥只过桥、不进浏览器 JS 变量之外的地方）。
 */
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi } from '@/api/host'
import { formatHostError, isDomainAvailable } from '@/api/bridge'
import {
  encodeJwtSegment,
  formatNewtonsoftJson,
  parseJwt,
  signJwtHmac,
  type JwtParseResult,
} from '@/utils/jwt'
import { CopyDocument, FolderOpened, MagicStick, RefreshLeft } from '@element-plus/icons-vue'

defineOptions({ name: 'encoding-jwt-issue' })

const { t, locale } = useI18n()
const router = useRouter()

/** 验签页读取的一次性交接键（与 `JwtVerifyView` 保持一致） */
const HANDOFF_KEY = 'yuandl-jwt-issue-handoff'

const hostAvailable = computed(() => isDomainAvailable('native'))

/* -------------------------------------------------------------------------- */
/* 算法                                                                        */
/* -------------------------------------------------------------------------- */

interface AlgorithmGroup {
  readonly labelKey: string
  readonly items: readonly string[]
}

const ALGORITHM_GROUPS: readonly AlgorithmGroup[] = [
  { labelKey: 'pages.jwtIssue.algorithmHmac', items: ['HS256', 'HS384', 'HS512'] },
  { labelKey: 'pages.jwtIssue.algorithmRsa', items: ['RS256', 'RS384', 'RS512', 'PS256', 'PS384', 'PS512'] },
  { labelKey: 'pages.jwtIssue.algorithmEc', items: ['ES256', 'ES384', 'ES512'] },
]

const algorithm = ref('HS256')
const isHmac = computed(() => algorithm.value.startsWith('HS'))

/** 默认 header（切算法时只改 alg，保留用户加的其它字段） */
const DEFAULT_HEADER = '{\n  "alg": "HS256",\n  "typ": "JWT"\n}'
const DEFAULT_PAYLOAD = '{\n  "sub": "user-123",\n  "role": "admin"\n}'

const headerText = ref(DEFAULT_HEADER)
const payloadText = ref(DEFAULT_PAYLOAD)

/* -------------------------------------------------------------------------- */
/* 快捷 claims                                                                 */
/* -------------------------------------------------------------------------- */

const claimIssuer = ref('')
const claimSubject = ref('')
const claimAudience = ref('')
const claimKid = ref('')

type ExpiryUnit = 'never' | 'minutes' | 'hours' | 'days'
const expiryAmount = ref(60)
const expiryUnit = ref<ExpiryUnit>('minutes')

const EXPIRY_UNITS: readonly ExpiryUnit[] = ['never', 'minutes', 'hours', 'days']

/** 有效期换算成秒；`never` 返回 0（表示不加 exp） */
function expirySeconds(): number {
  const unitFactor: Record<ExpiryUnit, number> = { never: 0, minutes: 60, hours: 3600, days: 86400 }
  const amount = Number(expiryAmount.value)
  if (!Number.isFinite(amount) || amount <= 0) {
    return 0
  }

  return Math.round(amount * unitFactor[expiryUnit.value])
}

/* -------------------------------------------------------------------------- */
/* 密钥                                                                        */
/* -------------------------------------------------------------------------- */

const secret = ref('')
const privateKey = ref('')
const publicKey = ref('')

const generatingKeyPair = ref(false)

/** 生成随机共享密钥：48 字节 → Base64URL，64 字符，HS512 也够 */
function generateSecret(): void {
  const bytes = new Uint8Array(48)
  crypto.getRandomValues(bytes)
  let binary = ''
  for (const byte of bytes) {
    binary += String.fromCharCode(byte)
  }

  secret.value = btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
  ElMessage.success(t('pages.jwtIssue.randomSecret'))
}

/**
 * 生成非对称密钥对（复用签名验签页的宿主实现）。
 *
 * ES* 算法按对应曲线生成（ES256→P-256 …），生成后私钥/公钥都填回本页，
 * 公钥同时带到验签页，用户不用再去别处复制。
 */
async function generateKeyPair(): Promise<void> {
  if (!hostAvailable.value) {
    ElMessage.warning(t('pages.jwtIssue.hostUnavailable'))
    return
  }

  generatingKeyPair.value = true
  try {
    const curve = algorithm.value === 'ES384' ? 'P-384' : algorithm.value === 'ES512' ? 'P-521' : 'P-256'
    const pair = await hostApi.native.signatureGenerateKeyPair(
      algorithm.value.startsWith('ES') ? { algo: 'ec', ecCurve: curve } : { algo: 'rsa', rsaKeySize: 2048 },
    )
    privateKey.value = pair.privatePem
    publicKey.value = pair.publicPem
    ElMessage.success(t('pages.jwtIssue.keyPairGenerated'))
  } catch (error) {
    ElMessage.error(t('pages.jwtIssue.keyPairFailed', { msg: formatHostError(error) }))
  } finally {
    generatingKeyPair.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 签名                                                                        */
/* -------------------------------------------------------------------------- */

const signing = ref(false)
const token = ref('')
const signedMeta = ref<{ algorithm: string; keyInfo: string } | null>(null)

/** 安全解析 JSON 对象（数组/标量不算） */
function parseObject(text: string): Record<string, unknown> | null {
  const value: unknown = JSON.parse(text)
  if (value === null || typeof value !== 'object' || Array.isArray(value)) {
    return null
  }

  return value as Record<string, unknown>
}

/** 把快捷 claims 合并进 payload（留空的不覆盖用户手写内容） */
function mergeClaims(payload: Record<string, unknown>): Record<string, unknown> {
  const merged: Record<string, unknown> = { ...payload }
  if (claimIssuer.value.trim()) {
    merged.iss = claimIssuer.value.trim()
  }

  if (claimSubject.value.trim()) {
    merged.sub = claimSubject.value.trim()
  }

  if (claimAudience.value.trim()) {
    merged.aud = claimAudience.value.trim()
  }

  if (claimKid.value.trim()) {
    merged.kid = claimKid.value.trim()
  }

  const seconds = expirySeconds()
  if (seconds > 0) {
    merged.exp = Math.floor(Date.now() / 1000) + seconds
  }

  return merged
}

/** 生成 token */
async function sign(): Promise<void> {
  let header: Record<string, unknown> | null
  try {
    header = parseObject(headerText.value)
  } catch (error) {
    ElMessage.error(t('pages.jwtIssue.headerInvalid', { msg: toMessage(error) }))
    return
  }

  if (!header) {
    ElMessage.error(t('pages.jwtIssue.headerInvalid', { msg: 'not an object' }))
    return
  }

  let payloadSource: Record<string, unknown> | null
  try {
    payloadSource = parseObject(payloadText.value)
  } catch (error) {
    ElMessage.error(t('pages.jwtIssue.payloadInvalid', { msg: toMessage(error) }))
    return
  }

  if (!payloadSource) {
    ElMessage.error(t('pages.jwtIssue.payloadInvalid', { msg: 'not an object' }))
    return
  }

  if (isHmac.value && !secret.value) {
    ElMessage.warning(t('pages.jwtIssue.secretRequired'))
    return
  }

  if (!isHmac.value) {
    if (!hostAvailable.value) {
      ElMessage.warning(t('pages.jwtIssue.hostUnavailable'))
      return
    }

    if (!privateKey.value.trim()) {
      ElMessage.warning(t('pages.jwtIssue.privateKeyRequired'))
      return
    }
  }

  // header.alg 永远以选择框为准：手改 header 后忘了改 alg 是最常见的坑
  const signingHeader: Record<string, unknown> = { ...header, alg: algorithm.value }
  const signingInput = `${encodeJwtSegment(signingHeader)}.${encodeJwtSegment(mergeClaims(payloadSource))}`

  signing.value = true
  try {
    if (isHmac.value) {
      const result = await signJwtHmac(signingInput, secret.value, algorithm.value)
      if (!result.ok) {
        ElMessage.error(result.error)
        return
      }

      token.value = `${signingInput}.${result.signature}`
      signedMeta.value = { algorithm: algorithm.value, keyInfo: t('pages.jwtIssue.algorithmHmac') }
    } else {
      const result = await hostApi.native.jwtSign({
        signingInput,
        algorithm: algorithm.value,
        privateKey: privateKey.value,
      })
      token.value = `${signingInput}.${result.signature}`
      signedMeta.value = { algorithm: result.algorithm, keyInfo: result.keyInfo }
    }

    ElMessage.success(
      t('pages.jwtIssue.signed', {
        algorithm: signedMeta.value.algorithm,
        keyInfo: signedMeta.value.keyInfo,
      }),
    )
  } catch (error) {
    ElMessage.error(t('pages.jwtIssue.generateFailed', { msg: formatHostError(error) }))
  } finally {
    signing.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 结果展示与交接                                                               */
/* -------------------------------------------------------------------------- */

/**
 * 解码预览。
 *
 * 🔴 `parseJwt` 内部错误文案走 `translate()` 快照，切语言不会自动更新 ——
 * 这里显式依赖 `locale` 触发重算。
 */
const preview = computed<JwtParseResult | null>(() => {
  void locale.value
  return token.value ? parseJwt(token.value) : null
})

/** 输出长度（字符数） */
const tokenLength = computed(() => token.value.length)

/** 统一取消息文本 */
function toMessage(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

/** 复制文本（宿主可用时走宿主剪贴板，避免 WebView2 权限差异） */
async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }

  try {
    if (hostAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }

    ElMessage.success(t('pages.jwtIssue.copied', { label }))
  } catch (error) {
    ElMessage.error(toMessage(error))
  }
}

/** 交接到验签页：token + 对应密钥一次性传递 */
async function openVerify(): Promise<void> {
  if (!token.value) {
    return
  }

  sessionStorage.setItem(
    HANDOFF_KEY,
    JSON.stringify({
      token: token.value,
      key: isHmac.value ? secret.value : publicKey.value,
      mode: isHmac.value ? 'hmac' : 'asymmetric',
    }),
  )
  await router.push('/encoding/jwt')
}

/** 恢复默认 header（保留当前 alg） */
function resetHeader(): void {
  headerText.value = formatNewtonsoftJson({ alg: algorithm.value, typ: 'JWT' })
}

/** 切算法时同步 header.alg；顺手把不匹配的密钥提示出来（不清空，用户可能想切回去） */
watch(algorithm, (next) => {
  try {
    const header = parseObject(headerText.value)
    if (header) {
      header.alg = next
      headerText.value = formatNewtonsoftJson(header)
    }
  } catch {
    // header 本来就不是合法 JSON：不动它，让用户在签名时报错看到具体原因
  }
})
</script>

<template>
  <div class="page">
    <div class="layout">
      <!-- 左：配置 -->
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="toolbar">
            <span class="panel-title">{{ t('pages.jwtIssue.title') }}</span>
            <span class="subtitle">{{ t('pages.jwtIssue.subtitle') }}</span>
          </div>
        </template>

        <div class="section">
          <div class="section-head">
            <span class="section-title">{{ t('pages.jwtIssue.algorithm') }}</span>
            <el-select v-model="algorithm" size="small" class="algo-select">
              <el-option-group
                v-for="group in ALGORITHM_GROUPS"
                :key="group.labelKey"
                :label="t(group.labelKey)"
              >
                <el-option v-for="item in group.items" :key="item" :label="item" :value="item" />
              </el-option-group>
            </el-select>
          </div>
        </div>

        <div class="section">
          <div class="section-head">
            <span class="section-title">{{ t('pages.jwtIssue.headerLabel') }}</span>
            <el-button link size="small" :icon="RefreshLeft" @click="resetHeader">{{ t('pages.jwtIssue.headerReset') }}</el-button>
          </div>
          <div class="code-wrap code-wrap-header">
            <CodeEditor v-model="headerText" language="json" />
          </div>
        </div>

        <div class="section">
          <div class="section-head">
            <span class="section-title">{{ t('pages.jwtIssue.payloadLabel') }}</span>
          </div>
          <div class="code-wrap code-wrap-payload">
            <CodeEditor v-model="payloadText" language="json" />
          </div>
        </div>

        <div class="section">
          <div class="section-head">
            <span class="section-title">{{ t('pages.jwtIssue.claimsTitle') }}</span>
          </div>
          <div class="claim-grid">
            <el-input v-model="claimIssuer" size="small" clearable :placeholder="t('pages.jwtIssue.claimIssuer')" />
            <el-input v-model="claimSubject" size="small" clearable :placeholder="t('pages.jwtIssue.claimSubject')" />
            <el-input v-model="claimAudience" size="small" clearable :placeholder="t('pages.jwtIssue.claimAudience')" />
            <el-input v-model="claimKid" size="small" clearable :placeholder="t('pages.jwtIssue.claimKid')" />
            <div class="expiry">
              <span class="expiry-label">{{ t('pages.jwtIssue.claimExpires') }}</span>
              <el-input-number
                v-model="expiryAmount"
                size="small"
                :min="1"
                :max="525600"
                :disabled="expiryUnit === 'never'"
                controls-position="right"
                class="expiry-amount"
              />
              <el-select v-model="expiryUnit" size="small" class="expiry-unit">
                <el-option
                  v-for="unit in EXPIRY_UNITS"
                  :key="unit"
                  :value="unit"
                  :label="
                    unit === 'never'
                      ? t('pages.jwtIssue.expiresNever')
                      : t(`pages.jwtIssue.expires${unit.charAt(0).toUpperCase()}${unit.slice(1)}`)
                  "
                />
              </el-select>
            </div>
          </div>
          <div class="hint">{{ t('pages.jwtIssue.claimsHint') }}</div>
        </div>

        <div class="section">
          <div class="section-head">
            <span class="section-title">
              {{ isHmac ? t('pages.jwtIssue.secretLabel') : t('pages.jwtIssue.privateKeyLabel') }}
            </span>
            <el-button v-if="isHmac" link size="small" :icon="MagicStick" @click="generateSecret">
              {{ t('pages.jwtIssue.secretGenerate') }}
            </el-button>
            <el-button v-else link size="small" :loading="generatingKeyPair" :icon="MagicStick" @click="generateKeyPair">
              {{ t('pages.jwtIssue.keyPairGenerate') }}
            </el-button>
          </div>

          <el-input
            v-if="isHmac"
            v-model="secret"
            type="password"
            show-password
            size="small"
            :placeholder="t('pages.jwtIssue.secretPlaceholder')"
          />
          <template v-else>
            <el-input
              v-model="privateKey"
              type="textarea"
              :rows="5"
              resize="none"
              :placeholder="t('pages.jwtIssue.privateKeyPlaceholder')"
            />
            <div class="section-head public-head">
              <span class="section-title">{{ t('pages.jwtIssue.publicKeyLabel') }}</span>
              <el-button link size="small" :disabled="!publicKey" :icon="CopyDocument" @click="copyText(publicKey, t('pages.jwtIssue.publicKeyLabel'))">
                {{ t('pages.jwtIssue.publicKeyCopy') }}
              </el-button>
            </div>
            <el-input v-model="publicKey" type="textarea" :rows="4" resize="none" readonly />
          </template>

          <div class="hint">{{ isHmac ? t('pages.jwtIssue.secretHint') : '' }}</div>
        </div>
      </el-card>

      <!-- 右：结果 -->
      <el-card shadow="never" class="panel result-panel">
        <template #header>
          <div class="toolbar">
            <span class="panel-title">{{ t('pages.jwtIssue.outputLabel') }}</span>
            <div class="toolbar-actions">
              <el-button type="primary" size="small" :loading="signing" @click="sign">
                {{ signing ? t('pages.jwtIssue.signing') : t('pages.jwtIssue.sign') }}
              </el-button>
              <el-button size="small" :disabled="!token" :icon="CopyDocument" @click="copyText(token, t('pages.jwtIssue.outputLabel'))">
                {{ t('pages.jwtIssue.copyToken') }}
              </el-button>
              <el-button size="small" :disabled="!token" :icon="FolderOpened" @click="openVerify">
                {{ t('pages.jwtIssue.openVerify') }}
              </el-button>
            </div>
          </div>
        </template>

        <div v-if="!token" class="empty">{{ t('pages.jwtIssue.outputEmpty') }}</div>
        <template v-else>
          <div class="meta-row">
            <el-tag size="small" type="info" disable-transitions>{{ signedMeta?.algorithm }}</el-tag>
            <span class="meta-text">{{ signedMeta?.keyInfo }}</span>
            <span class="meta-text">{{ t('pages.jwtIssue.metaLength') }}: {{ tokenLength }}</span>
          </div>
          <div class="code-wrap code-wrap-token">
            <CodeEditor :model-value="token" :language="null" readonly />
          </div>

          <div class="preview-title">{{ t('pages.jwtIssue.previewTitle') }}</div>
          <div v-if="preview?.ok" class="preview-block">
            <div class="preview-label">Header</div>
            <div class="code-wrap code-wrap-preview">
              <CodeEditor :model-value="preview.header" language="json" readonly />
            </div>
            <div class="preview-label">Payload</div>
            <div class="code-wrap code-wrap-preview">
              <CodeEditor :model-value="preview.payload" language="json" readonly />
            </div>
          </div>
          <div v-else class="empty small">{{ preview?.error }}</div>
        </template>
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

.layout {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: minmax(0, 1.05fr) minmax(0, 1fr);
  gap: var(--yd-space-3);
}

.panel {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
    display: flex;
    flex-direction: column;
    gap: var(--yd-space-3);
  }
}

.result-panel {
  :deep(.el-card__body) {
    gap: var(--yd-space-2);
  }
}

.panel-title {
  font-weight: 600;
}

.subtitle {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  margin-left: auto;
  max-width: 60%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
  flex-wrap: wrap;
}

.toolbar-actions {
  margin-left: auto;
  display: flex;
  gap: var(--yd-space-2);
}

.section {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.section-head {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.section-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.algo-select {
  width: 200px;
  margin-left: auto;
}

.code-wrap {
  min-height: 0;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
}

.code-wrap-header {
  height: 108px;
}

.code-wrap-payload {
  height: 180px;
}

.code-wrap-token {
  height: 120px;
}

.code-wrap-preview {
  height: 132px;
}

.claim-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--yd-space-2);
}

.expiry {
  grid-column: 1 / -1;
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.expiry-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.expiry-amount {
  width: 130px;
}

.expiry-unit {
  width: 130px;
}

.public-head {
  margin-top: var(--yd-space-1);
}

.hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.empty {
  margin: auto;
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-sm);
}

.empty.small {
  margin: var(--yd-space-3) auto;
}

.meta-row {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.meta-text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.preview-title {
  margin-top: var(--yd-space-1);
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.preview-block {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.preview-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

@media (max-width: 1180px) {
  .layout {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
