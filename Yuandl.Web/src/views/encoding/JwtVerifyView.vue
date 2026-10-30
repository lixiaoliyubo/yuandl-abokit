<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onMounted, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'
import CodeEditor from '@/components/CodeEditor.vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  ASYMMETRIC_ALGORITHMS,
  JWT_ALGORITHMS,
  checkClaims,
  createJwt,
  generateRsaKeyPair,
  parseJwt,
  requiredKeyLength,
  verifyJwt,
  verifyJwtAsymmetric,
  type AsymmetricVerifyResult,
  type ClaimCheck,
} from '@/utils/jwt'
import { CircleCheck, CopyDocument, Delete, DocumentCopy, FolderOpened, MagicStick } from '@element-plus/icons-vue'
defineOptions({ name: "encoding-jwt" });

/**
 * JWT 工具（验签 + 签发，原「JWT 解密/加密」与「JWT 验签」两页合并）
 * ----------------------------------------------------------------------------
 * 两页原先各有一份 token 输入框和头部/载荷展示，来回切很别扭：
 * 签发完想看对不对得复制粘贴到另一个页面，验签时看到过期又想去改 payload 重签。
 * 合并后共用同一个 token，两个 Tab 只是「动作」不同：
 *
 *   · 验签：给定 token + 密钥/公钥，分别给出「签名 / 声明 / 格式」三个结论
 *     —— 它们经常不是同一个答案（签名对但已过期是最常见的排查结论）。
 *   · 签发：改 payload + 密钥生成新 token，写回同一个 token 输入框，切回验签即可复核。
 *
 * HS 系列走 `verifyJwt`（精确复刻 .NET IdentityModel 的密钥长度下限行为，
 * 用来对照服务端会不会认）；RS/PS/ES 走 WebCrypto 原生实现（PEM 公钥或 JWK/JWKS）。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const { t, locale } = useI18n()
const router = useRouter()

/** 当前 Tab：验签 / 签发 */
const activeTab = ref<'verify' | 'sign'>('verify')

const token = ref('')
const keyText = ref('')
const overrideAlg = ref('')

/** 验签结果（对称或非对称，统一成这个形状展示） */
interface VerifyOutcome {
  mode: 'hmac' | 'asymmetric'
  valid: boolean
  reason: string
  algorithm: string
  keySource: string
}

const outcome = ref<VerifyOutcome | null>(null)
const verifying = ref(false)

/**
 * 接收「JWT 签发器」的交接（token + 对应密钥）。
 *
 * 用 sessionStorage 而不是 query：token 可以上千字符，放进 URL 既难看也会进历史记录；
 * 而 `router.push` 后本页是**同一个文档内**的组件切换，sessionStorage 足够。
 * 读到即删，避免下次进页面又被旧 token 覆盖。
 */
onMounted(() => {
  const raw = sessionStorage.getItem('yuandl-jwt-issue-handoff')
  if (!raw) {
    return
  }

  sessionStorage.removeItem('yuandl-jwt-issue-handoff')
  try {
    const handoff = JSON.parse(raw) as { token?: string; key?: string }
    if (handoff.token) {
      token.value = handoff.token
    }

    if (handoff.key) {
      keyText.value = handoff.key
    }

    activeTab.value = 'verify'
  } catch {
    // 交接内容损坏就当没传：用户仍可手动粘贴
  }
})

/**
 * 解析当前 token。
 *
 * 🔴 `parseJwt` 里的错误文案走 `translate()`（一次性快照），
 *    所以这里显式依赖 `locale` —— 切语言时重新解析，错误文案跟着变。
 */
const parsed = computed(() => {
  void locale.value
  return token.value.trim() ? parseJwt(token.value.trim().replace(/^Bearer\s+/i, '')) : null
})

/** 头部 alg（决定走哪条验签路径） */
const headerAlg = computed(() => parsed.value?.alg ?? '')

const isAsymmetricAlg = computed(() => (ASYMMETRIC_ALGORITHMS as readonly string[]).includes(headerAlg.value))

/** 期望的 iss / aud（可选） */
const expectedIssuer = ref('')
const expectedAudience = ref('')
const clockSkew = ref(0)

/**
 * 声明检查。
 *
 * 🔴 `checkClaims` 里的说明文案走 `translate()`（一次性快照），
 *    所以这里显式依赖 `locale` —— 切语言时重新检查，文案跟着变。
 */
const claims = computed<ClaimCheck[]>(() => {
  void locale.value
  const payload = parsed.value?.payloadObject
  if (!payload) {
    return []
  }
  return checkClaims(payload, {
    expectedIssuer: expectedIssuer.value || undefined,
    expectedAudience: expectedAudience.value || undefined,
    clockSkewSeconds: clockSkew.value,
  })
})

/** 总体结论：签名 + 声明里最严重的状态 */
const overall = computed(() => {
  if (!parsed.value) {
    return { status: 'idle' as const, text: t('pages.jwtVerify.overallIdle') }
  }
  if (!parsed.value.ok) {
    return { status: 'fail' as const, text: parsed.value.error }
  }
  const claimFailed = claims.value.filter((claim) => claim.status === 'fail')
  if (outcome.value && !outcome.value.valid) {
    return { status: 'fail' as const, text: outcome.value.reason }
  }
  if (claimFailed.length > 0) {
    return {
      status: 'warn' as const,
      text: t('pages.jwtVerify.overallClaimIssue', {
        names: claimFailed.map((claim) => claim.name).join(locale.value === 'en-US' ? ', ' : '、'),
      }),
    }
  }
  if (outcome.value?.valid) {
    return { status: 'ok' as const, text: t('pages.jwtVerify.overallValid') }
  }
  return { status: 'idle' as const, text: t('pages.jwtVerify.overallParsed') }
})

/** 结论标签文案（与 overall.status 对应） */
const verdictLabel = computed(() => {
  switch (overall.value.status) {
    case 'ok':
      return t('pages.jwtVerify.verdictOk')
    case 'warn':
      return t('pages.jwtVerify.verdictPartial')
    case 'fail':
      return t('pages.jwtVerify.verdictFail')
    default:
      return t('pages.jwtVerify.verdictIdle')
  }
})

/** 声明检查表的状态列文案 */
function claimStatusLabel(status: ClaimCheck['status']): string {
  switch (status) {
    case 'ok':
      return t('pages.jwtVerify.statusOk')
    case 'warn':
      return t('pages.jwtVerify.statusWarn')
    case 'fail':
      return t('pages.jwtVerify.statusFail')
    default:
      return t('pages.jwtVerify.statusAbsent')
  }
}

/* -------------------------------------------------------------------------- */
/* 彩色分段预览（原 JwtCheckView 保留）                                          */
/* -------------------------------------------------------------------------- */

const SEGMENT_COLORS = ['var(--yd-jwt-segment-1)', 'var(--yd-jwt-segment-2)', 'var(--yd-jwt-segment-3)']
const tokenSegments = computed(() => {
  const raw = token.value.trim().replace(/^Bearer\s+/i, '')
  return raw ? raw.split('.') : []
})
const tokenParts = computed(() => tokenSegments.value.length)

/* -------------------------------------------------------------------------- */
/* 验签                                                                        */
/* -------------------------------------------------------------------------- */

async function runVerify(): Promise<void> {
  const raw = token.value.trim().replace(/^Bearer\s+/i, '')
  if (!raw) {
    ElMessage.info(t('pages.jwtVerify.needToken'))
    return
  }
  if (!keyText.value.trim()) {
    ElMessage.info(t('pages.jwtVerify.needKey'))
    return
  }
  verifying.value = true
  outcome.value = null
  try {
    if (isAsymmetricAlg.value || keyText.value.trim().startsWith('-----BEGIN') || keyText.value.trim().startsWith('{')) {
      const result: AsymmetricVerifyResult = await verifyJwtAsymmetric(raw, keyText.value, overrideAlg.value || undefined)
      outcome.value = {
        mode: 'asymmetric',
        valid: result.valid,
        reason: result.reason,
        algorithm: result.algorithm,
        keySource: result.keySource,
      }
    } else {
      const result = await verifyJwt(raw, keyText.value)
      outcome.value = {
        mode: 'hmac',
        valid: result.valid,
        reason: result.reason,
        algorithm: headerAlg.value || 'HS?',
        keySource: t('pages.jwtVerify.keySourceHmac'),
      }
    }
    if (outcome.value.valid) {
      ElMessage.success(t('pages.jwtVerify.signValid'))
    } else {
      ElMessage.warning(outcome.value.reason)
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jwtVerify.verifyFailed', { msg: toMessage(cause) }))
  } finally {
    verifying.value = false
  }
}

/** token 或密钥变了就清掉上一次结论，避免"改了内容但还显示有效" */
watch([token, keyText, overrideAlg], () => {
  outcome.value = null
})

/* -------------------------------------------------------------------------- */
/* 签发（原 JwtCheckView「创建Token」）                                          */
/* -------------------------------------------------------------------------- */

/** 签发用的负载，默认取当前 token 解出来的（切 Tab 时同步） */
const payloadDraft = ref('')
const signAlgorithm = ref('HS256')
const signBusy = ref(false)

/** 只允许对称算法签发：WebCrypto 能签 RS/ES，但需要私钥，本工具不代管私钥 */
const hmacAlgorithms = computed(() => JWT_ALGORITHMS.filter((item) => item.hmac))
const signKeyTooShort = computed(() => keyText.value.length < requiredKeyLength(signAlgorithm.value))

/** 从当前 token 拉取 payload 作为签发起点 */
function pullPayloadFromToken(): void {
  if (parsed.value?.ok) {
    payloadDraft.value = parsed.value.payload
    ElMessage.success(t('pages.jwtVerify.payloadTaken'))
  } else {
    ElMessage.warning(t('pages.jwtVerify.tokenUnparsable'))
  }
}

/** 运行签名。 */
async function runSign(): Promise<void> {
  if (!payloadDraft.value.trim()) {
    ElMessage.warning(t('pages.jwtVerify.needPayload'))
    return
  }
  if (!keyText.value) {
    ElMessage.warning(t('pages.jwtVerify.needSecret'))
    return
  }
  signBusy.value = true
  try {
    const result = await createJwt(payloadDraft.value, keyText.value, signAlgorithm.value)
    if (!result.ok) {
      ElMessage.error(result.error)
      return
    }
    token.value = result.token
    activeTab.value = 'verify'
    ElMessage.success(t('pages.jwtVerify.tokenCreated'))
  } finally {
    signBusy.value = false
  }
}

/** 切到签发 Tab 时，若还没编辑过负载，就把当前 token 的负载带过来 */
watch(activeTab, (tab) => {
  if (tab === 'sign' && !payloadDraft.value.trim() && parsed.value?.ok) {
    payloadDraft.value = parsed.value.payload
  }
})

/* -------------------------------------------------------------------------- */
/* 辅助动作                                                                     */
/* -------------------------------------------------------------------------- */

function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.jwtVerify.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jwtVerify.copyFailed', { msg: toMessage(cause) }))
  }
}

/** 粘贴令牌。 */
async function pasteToken(): Promise<void> {
  try {
    let text = ''
    if (nativeBridgeAvailable.value) {
      const clip = await hostApi.native.readClipboardText()
      text = clip.text ?? ''
    } else {
      text = await navigator.clipboard.readText()
    }
    token.value = text.trim()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jwtVerify.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

/** 跳到「JWT 签发器」（需要改 header / 选 RS·ES 算法时用它） */
function goIssuer(): void {
  void router.push('/encoding/jwt-issue')
}

/** 清空全部。 */
function clearAll(): void {
  token.value = ''
  keyText.value = ''
  outcome.value = null
  expectedIssuer.value = ''
  expectedAudience.value = ''
  payloadDraft.value = ''
}

/** 现场生成一对 RSA 密钥并签一个演示 token —— 用来确认"工具本身没坏" */
const demoBusy = ref(false)
/** 构建示例。 */
async function buildDemo(): Promise<void> {
  demoBusy.value = true
  try {
    const keys = await generateRsaKeyPair('RS256')
    keyText.value = keys.publicPem
    overrideAlg.value = 'RS256'
    // 用 HS 的签发函数造不出 RS 签名，这里退一步：造一个到期时间可见的 HS256 演示，
    // 并提示"RS 演示需要真实私钥"—— 避免给出一个假签名让用户误判工具能力。
    const created = await createJwt(
      JSON.stringify({ sub: 'demo-user', name: t('pages.jwtVerify.demoAccount'), scope: 'read write' }),
      'demo-secret-key-at-least-32-bytes-long',
      'HS256',
    )
    if (created.ok) {
      token.value = created.token
      ElMessage.info(t('pages.jwtVerify.demoGenerated'))
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.jwtVerify.generateFailed', { msg: toMessage(cause) }))
  } finally {
    demoBusy.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 展示                                                                        */
/* -------------------------------------------------------------------------- */

const ALG_HINT = computed(() => {
  const list = JWT_ALGORITHMS.filter(
    (item) => item.id.startsWith('HS') || item.id.startsWith('RS') || item.id.startsWith('PS') || item.id.startsWith('ES'),
  )
  return list.map((item) => item.id).join(' / ')
})

const STATUS_TYPE: Record<'ok' | 'warn' | 'fail' | 'idle', 'success' | 'warning' | 'danger' | 'info'> = {
  ok: 'success',
  warn: 'warning',
  fail: 'danger',
  idle: 'info',
}

/** 头部里值得单独提的字段（都是排查攻击面的入口） */
const headerFacts = computed(() => {
  const header = parsed.value?.headerObject
  if (!header) {
    return []
  }
  const facts: Array<{ key: string; value: string; hint: string }> = []
  if (typeof header.kid === 'string') {
    facts.push({ key: 'kid', value: header.kid, hint: t('pages.jwtVerify.factKid') })
  }
  if (typeof header.typ === 'string') {
    facts.push({ key: 'typ', value: header.typ, hint: t('pages.jwtVerify.factTyp') })
  }
  if (header.alg === 'none') {
    facts.push({ key: 'alg', value: 'none', hint: t('pages.jwtVerify.factAlgNone') })
  }
  if (typeof header.jku === 'string' || typeof header.jwk === 'object') {
    facts.push({
      key: 'jku/jwk',
      value: t('pages.jwtVerify.factEmbeddedKeyValue'),
      hint: t('pages.jwtVerify.factEmbeddedKey'),
    })
  }
  return facts
})
</script>

<template>
  <div class="jwt-verify">
    <el-card shadow="never" class="input-card">
      <div class="token-row">
        <span class="field-label">{{ t('pages.jwtVerify.tokenLabel') }}</span>
        <el-input
          v-model="token"
          type="textarea"
          :rows="3"
          class="token-input"
          :placeholder="t('pages.jwtVerify.tokenPlaceholder')"
        />
      </div>
      <!-- 三段异色：肉眼就能看出 header / payload / signature 的分界 -->
      <div v-if="tokenSegments.length > 0" class="segments">
        <template v-for="(segment, index) in tokenSegments" :key="index">
          <span class="segment" :style="{ color: SEGMENT_COLORS[index] ?? 'inherit' }">{{ segment }}</span>
          <span v-if="index < tokenSegments.length - 1" class="dot">.</span>
        </template>
        <el-tag size="small" effect="plain" :type="tokenParts === 3 ? 'success' : 'warning'" class="seg-tag">
          {{ t('pages.jwtVerify.segmentCount', { count: tokenParts }) }}
        </el-tag>
      </div>

      <div class="key-row">
        <span class="field-label">{{ t('pages.jwtVerify.keyLabel') }}</span>
        <el-input
          v-model="keyText"
          type="textarea"
          :rows="3"
          class="key-input"
          :placeholder="
            isAsymmetricAlg
              ? t('pages.jwtVerify.keyPlaceholderAsym')
              : t('pages.jwtVerify.keyPlaceholderHmac')
          "
        />
      </div>
    </el-card>

    <el-tabs v-model="activeTab" class="jwt-tabs">
      <!-- ============================ 验签 ============================ -->
      <el-tab-pane :label="t('pages.jwtVerify.tabVerify')" name="verify">
        <div class="tab-body">
          <el-card shadow="never" class="action-card">
            <div class="action-row">
              <span class="field-label">{{ t('pages.jwtVerify.algLabel') }}</span>
              <el-input v-model="overrideAlg" class="w-140" :placeholder="headerAlg || t('pages.jwtVerify.algPlaceholder')" clearable />
              <span class="field-hint">{{ ALG_HINT }}</span>

              <span class="field-label">{{ t('pages.jwtVerify.clockSkewLabel') }}</span>
              <el-input-number v-model="clockSkew" :min="0" :max="600" :step="30" controls-position="right" class="w-120" />
              <span class="field-hint">{{ t('pages.jwtVerify.secondsUnit') }}</span>

              <div class="action-right">
                <el-button size="small" text :icon="DocumentCopy" @click="pasteToken">{{ t('pages.jwtVerify.paste') }}</el-button>
                <el-button size="small" text :loading="demoBusy" :icon="MagicStick" @click="buildDemo">{{ t('pages.jwtVerify.buildDemo') }}</el-button>
                <el-button size="small" text :icon="FolderOpened" @click="goIssuer">{{ t('pages.jwtVerify.openIssuer') }}</el-button>
                <el-button size="small" text :icon="Delete" @click="clearAll">{{ t('pages.jwtVerify.clear') }}</el-button>
                <el-button type="primary" :loading="verifying" :disabled="!token || !keyText" :icon="CircleCheck" @click="runVerify">
                  {{ t('pages.jwtVerify.verify') }}
                </el-button>
              </div>
            </div>

            <div class="claim-row">
              <span class="field-label">{{ t('pages.jwtVerify.expectedIss') }}</span>
              <el-input v-model="expectedIssuer" class="w-220" :placeholder="t('pages.jwtVerify.leaveBlankToSkip')" clearable />
              <span class="field-label">{{ t('pages.jwtVerify.expectedAud') }}</span>
              <el-input v-model="expectedAudience" class="w-220" :placeholder="t('pages.jwtVerify.leaveBlankToSkip')" clearable />
            </div>
          </el-card>

          <el-card shadow="never" class="verdict-card">
            <div class="verdict-row">
              <el-tag :type="STATUS_TYPE[overall.status]" size="large" effect="dark" class="verdict-tag">
                {{ verdictLabel }}
              </el-tag>
              <span class="verdict-text">{{ overall.text }}</span>
              <el-tag v-if="outcome" size="small" effect="plain">
                {{ outcome.mode === 'hmac' ? t('pages.jwtVerify.modeSymmetric') : t('pages.jwtVerify.modeAsymmetric') }} · {{ outcome.algorithm }}
              </el-tag>
              <el-tag v-if="outcome?.keySource" size="small" effect="plain">{{ outcome.keySource }}</el-tag>
              <el-button
                size="small"
                text
                class="verdict-copy"
                :disabled="!parsed?.payload"
                :icon="CopyDocument"
                @click="copyText(parsed?.payload ?? '', t('pages.jwtVerify.payloadLabel'))"
              >
                {{ t('pages.jwtVerify.copyPayload') }}
              </el-button>
            </div>
          </el-card>

          <div class="panes">
            <el-card shadow="never" class="pane">
              <template #header>
                <div class="pane-header">
                  <span class="pane-title">{{ t('pages.jwtVerify.headerTitle') }}</span>
                  <span v-if="headerAlg" class="pane-note">alg = {{ headerAlg }}</span>
                </div>
              </template>
              <CodeEditor class="editor" :model-value="parsed?.header ?? ''" :language="'json'" readonly />
              <div v-if="headerFacts.length > 0" class="facts">
                <div v-for="fact in headerFacts" :key="fact.key" class="fact-line">
                  <code class="fact-key">{{ fact.key }}</code>
                  <span class="fact-value">{{ fact.value }}</span>
                  <span class="fact-hint">{{ fact.hint }}</span>
                </div>
              </div>
            </el-card>

            <el-card shadow="never" class="pane">
              <template #header>
                <div class="pane-header">
                  <span class="pane-title">{{ t('pages.jwtVerify.payloadTitle') }}</span>
                  <span class="pane-note">{{ t('pages.jwtVerify.payloadNote') }}</span>
                </div>
              </template>
              <CodeEditor class="editor" :model-value="parsed?.payload ?? ''" :language="'json'" readonly />
            </el-card>
          </div>

          <el-card v-if="claims.length > 0" shadow="never" class="claims-card">
            <template #header>
              <div class="pane-header">
                <span class="pane-title">{{ t('pages.jwtVerify.claimsTitle') }}</span>
                <span class="pane-note">{{ t('pages.jwtVerify.claimsNote') }}</span>
              </div>
            </template>
            <el-table :data="claims" class="yd-zebra" size="small" stripe>
              <el-table-column prop="name" :label="t('pages.jwtVerify.colClaim')" width="90">
                <template #default="{ row }"><code class="claim-name">{{ row.name }}</code></template>
              </el-table-column>
              <el-table-column :label="t('pages.jwtVerify.colStatus')" width="90" align="center">
                <template #default="{ row }">
                  <el-tag
                    size="small"
                    :type="
                      row.status === 'ok'
                        ? 'success'
                        : row.status === 'warn'
                          ? 'warning'
                          : row.status === 'fail'
                            ? 'danger'
                            : 'info'
                    "
                    effect="plain"
                  >
                    {{ claimStatusLabel(row.status) }}
                  </el-tag>
                </template>
              </el-table-column>
              <el-table-column prop="value" :label="t('pages.jwtVerify.colValue')" min-width="220" show-overflow-tooltip />
              <el-table-column prop="message" :label="t('pages.jwtVerify.colMessage')" min-width="220" show-overflow-tooltip />
            </el-table>
          </el-card>

          <el-card v-else shadow="never" class="empty-card">
            <el-empty :description="t('pages.jwtVerify.emptyDescription')" :image-size="70" />
            <div class="empty-hint">
              {{ t('pages.jwtVerify.emptyHint') }}
            </div>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ============================ 签发 ============================ -->
      <el-tab-pane :label="t('pages.jwtVerify.tabSign')" name="sign">
        <div class="tab-body">
          <el-card shadow="never" class="action-card">
            <div class="action-row">
              <span class="field-label">{{ t('pages.jwtVerify.signAlgLabel') }}</span>
              <el-select v-model="signAlgorithm" class="w-160">
                <el-option v-for="item in hmacAlgorithms" :key="item.id" :label="item.id" :value="item.id" />
              </el-select>
              <span class="field-hint">{{ t('pages.jwtVerify.keyLengthHint', { required: requiredKeyLength(signAlgorithm), current: keyText.length }) }}</span>

              <div class="action-right">
                <el-button size="small" text :disabled="!parsed?.ok" @click="pullPayloadFromToken">{{ t('pages.jwtVerify.pullPayload') }}</el-button>
                <el-button
                  type="success"
                  :loading="signBusy"
                  :disabled="!payloadDraft.trim() || !keyText"
                  :icon="MagicStick"
                  @click="runSign"
                >
                  {{ t('pages.jwtVerify.createToken') }}
                </el-button>
              </div>
            </div>

            <el-alert
              v-if="signKeyTooShort"
              class="hint"
              type="warning"
              :closable="false"
              show-icon
              :title="t('pages.jwtVerify.shortKeyTitle')"
              :description="t('pages.jwtVerify.shortKeyDesc', { alg: signAlgorithm, required: requiredKeyLength(signAlgorithm), current: keyText.length })"
            />
          </el-card>

          <el-card shadow="never" class="sign-pane">
            <template #header>
              <div class="pane-header">
                <span class="pane-title">{{ t('pages.jwtVerify.signPayloadTitle') }}</span>
                <span class="pane-note">{{ t('pages.jwtVerify.mustBeJsonObject') }}</span>
              </div>
            </template>
            <CodeEditor v-model="payloadDraft" class="sign-editor" language="json" />
          </el-card>

          <el-card shadow="never" class="sign-pane">
            <template #header>
              <div class="pane-header">
                <span class="pane-title">{{ t('pages.jwtVerify.resultTitle') }}</span>
                <el-button size="small" text :disabled="!token" :icon="CopyDocument" @click="copyText(token, t('pages.jwtVerify.tokenLabelForCopy'))">{{ t('pages.jwtVerify.copyToken') }}</el-button>
              </div>
            </template>
            <div v-if="token" class="segments segments--flat">
              <template v-for="(segment, index) in tokenSegments" :key="index">
                <span class="segment" :style="{ color: SEGMENT_COLORS[index] ?? 'inherit' }">{{ segment }}</span>
                <span v-if="index < tokenSegments.length - 1" class="dot">.</span>
              </template>
            </div>
            <el-empty v-else :description="t('pages.jwtVerify.resultEmpty')" :image-size="60" />
          </el-card>
        </div>
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
.jwt-verify {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.input-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.token-row,
.key-row,
.action-row,
.claim-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.field-label {
  flex-shrink: 0;
  width: 78px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.token-input,
.key-input {
  flex: 1;
  min-width: 320px;

  :deep(textarea) {
    font-family: var(--el-font-family-mono, monospace);
    font-size: var(--yd-font-xs);
  }
}

/* 三段异色预览 */
.segments {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0;
  max-height: 72px;
  padding: 6px 8px;
  border-radius: 4px;
  background: var(--el-fill-color-light);
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  word-break: break-all;
  overflow: auto;
}

.segments--flat {
  max-height: 160px;
}

.dot {
  color: var(--el-text-color-placeholder);
}

.seg-tag {
  margin-left: auto;
  flex-shrink: 0;
}

.jwt-tabs {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-tabs__content) {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
}

.tab-body {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.action-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.action-right {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.w-120 {
  width: 120px;
}

.w-140 {
  width: 140px;
}

.w-160 {
  width: 160px;
}

.w-220 {
  width: 220px;
}

.hint {
  :deep(.el-alert__description) {
    margin-top: 2px;
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}

.verdict-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.verdict-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.verdict-tag {
  font-weight: 600;
}

.verdict-text {
  flex: 1;
  min-width: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.verdict-copy {
  flex-shrink: 0;
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  min-height: 260px;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    flex: 1;
    min-height: 0;
    padding: 10px 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-note {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.editor {
  flex: 1;
  min-height: 160px;
}

.facts {
  display: flex;
  flex-direction: column;
  gap: 4px;
  flex-shrink: 0;
}

.fact-line {
  display: flex;
  align-items: baseline;
  gap: 8px;
  font-size: var(--yd-font-xs);
}

.fact-key {
  flex-shrink: 0;
  font-family: var(--el-font-family-mono, monospace);
  font-weight: 600;
  color: var(--el-color-primary);
}

.fact-value {
  overflow: hidden;
  color: var(--el-text-color-primary);
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 200px;
}

.fact-hint {
  color: var(--el-text-color-placeholder);
}

.claims-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 8px 12px;
  }
}

.claim-name {
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.empty-card {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 8px;
    flex: 1;
    min-height: 0;
  }
}

.empty-hint {
  max-width: 560px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-placeholder);
  text-align: center;
}

.sign-pane {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 12px;
  }
}

.sign-editor {
  min-height: 220px;
}
</style>
