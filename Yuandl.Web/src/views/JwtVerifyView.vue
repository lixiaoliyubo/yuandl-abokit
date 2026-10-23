<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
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

const parsed = computed(() => (token.value.trim() ? parseJwt(token.value.trim().replace(/^Bearer\s+/i, '')) : null))

/** 头部 alg（决定走哪条验签路径） */
const headerAlg = computed(() => parsed.value?.alg ?? '')

const isAsymmetricAlg = computed(() => (ASYMMETRIC_ALGORITHMS as readonly string[]).includes(headerAlg.value))

/** 期望的 iss / aud（可选） */
const expectedIssuer = ref('')
const expectedAudience = ref('')
const clockSkew = ref(0)

const claims = computed<ClaimCheck[]>(() => {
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
    return { status: 'idle' as const, text: '等待输入 token' }
  }
  if (!parsed.value.ok) {
    return { status: 'fail' as const, text: parsed.value.error }
  }
  const claimFailed = claims.value.filter((claim) => claim.status === 'fail')
  if (outcome.value && !outcome.value.valid) {
    return { status: 'fail' as const, text: outcome.value.reason }
  }
  if (claimFailed.length > 0) {
    return { status: 'warn' as const, text: `签名通过，但声明有问题：${claimFailed.map((claim) => claim.name).join('、')}` }
  }
  if (outcome.value?.valid) {
    return { status: 'ok' as const, text: '签名有效，声明正常' }
  }
  return { status: 'idle' as const, text: '内容已解出；填入密钥或公钥后可验证签名' }
})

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
    ElMessage.info('请先粘贴 token')
    return
  }
  if (!keyText.value.trim()) {
    ElMessage.info('请填入密钥（HS）或公钥（PEM / JWK）')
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
        keySource: '对称密钥（ASCII）',
      }
    }
    if (outcome.value.valid) {
      ElMessage.success('签名有效')
    } else {
      ElMessage.warning(outcome.value.reason)
    }
  } catch (cause: unknown) {
    ElMessage.error(`验签失败：${toMessage(cause)}`)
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
    ElMessage.success('已取当前 token 的负载')
  } else {
    ElMessage.warning('当前 token 无法解析，先粘贴一个合法 token')
  }
}

async function runSign(): Promise<void> {
  if (!payloadDraft.value.trim()) {
    ElMessage.warning('请先填写负载（Payload）')
    return
  }
  if (!keyText.value) {
    ElMessage.warning('请填写密钥')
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
    ElMessage.success('已生成令牌并填入上方输入框，可直接验证签名')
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
  return cause instanceof Error ? cause.message : String(cause)
}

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
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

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
    ElMessage.error(`读取剪贴板失败：${toMessage(cause)}`)
  }
}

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
async function buildDemo(): Promise<void> {
  demoBusy.value = true
  try {
    const keys = await generateRsaKeyPair('RS256')
    keyText.value = keys.publicPem
    overrideAlg.value = 'RS256'
    // 用 HS 的签发函数造不出 RS 签名，这里退一步：造一个到期时间可见的 HS256 演示，
    // 并提示"RS 演示需要真实私钥"—— 避免给出一个假签名让用户误判工具能力。
    const created = await createJwt(
      JSON.stringify({ sub: 'demo-user', name: '演示账号', scope: 'read write' }),
      'demo-secret-key-at-least-32-bytes-long',
      'HS256',
    )
    if (created.ok) {
      token.value = created.token
      ElMessage.info('已生成一对 RSA 公钥 + 一个 HS256 演示 token；验签请把算法改成 HS256 并换对称密钥')
    }
  } catch (cause: unknown) {
    ElMessage.error(`生成失败：${toMessage(cause)}`)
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
    facts.push({ key: 'kid', value: header.kid, hint: '密钥编号 —— 验签时要按它选公钥' })
  }
  if (typeof header.typ === 'string') {
    facts.push({ key: 'typ', value: header.typ, hint: '令牌类型' })
  }
  if (header.alg === 'none') {
    facts.push({ key: 'alg', value: 'none', hint: '⚠️ 未签名！生产环境应拒绝' })
  }
  if (typeof header.jku === 'string' || typeof header.jwk === 'object') {
    facts.push({ key: 'jku/jwk', value: '内嵌密钥', hint: '⚠️ 头部自带密钥 —— 历史上有伪造攻击，不要无条件信任' })
  }
  return facts
})
</script>

<template>
  <div class="jwt-verify">
    <el-card shadow="never" class="input-card">
      <div class="token-row">
        <span class="field-label">Token</span>
        <el-input
          v-model="token"
          type="textarea"
          :rows="3"
          class="token-input"
          placeholder="粘贴 JWT（可带 Bearer 前缀）"
        />
      </div>
      <!-- 三段异色：肉眼就能看出 header / payload / signature 的分界 -->
      <div v-if="tokenSegments.length > 0" class="segments">
        <template v-for="(segment, index) in tokenSegments" :key="index">
          <span class="segment" :style="{ color: SEGMENT_COLORS[index] ?? 'inherit' }">{{ segment }}</span>
          <span v-if="index < tokenSegments.length - 1" class="dot">.</span>
        </template>
        <el-tag size="small" effect="plain" :type="tokenParts === 3 ? 'success' : 'warning'" class="seg-tag">
          {{ tokenParts }} 段
        </el-tag>
      </div>

      <div class="key-row">
        <span class="field-label">密钥 / 公钥</span>
        <el-input
          v-model="keyText"
          type="textarea"
          :rows="3"
          class="key-input"
          :placeholder="
            isAsymmetricAlg
              ? 'PEM 公钥（-----BEGIN PUBLIC KEY-----）或 JWK / JWKS JSON'
              : '对称密钥（HS256 至少 32 字节、HS384 48、HS512 64）'
          "
        />
      </div>
    </el-card>

    <el-tabs v-model="activeTab" class="jwt-tabs">
      <!-- ============================ 验签 ============================ -->
      <el-tab-pane label="验签" name="verify">
        <div class="tab-body">
          <el-card shadow="never" class="action-card">
            <div class="action-row">
              <span class="field-label">算法</span>
              <el-input v-model="overrideAlg" class="w-140" :placeholder="headerAlg || '用头部 alg'" clearable />
              <span class="field-hint">{{ ALG_HINT }}</span>

              <span class="field-label">允许时钟偏移</span>
              <el-input-number v-model="clockSkew" :min="0" :max="600" :step="30" controls-position="right" class="w-120" />
              <span class="field-hint">秒</span>

              <div class="action-right">
                <el-button size="small" text @click="pasteToken">粘贴</el-button>
                <el-button size="small" text :loading="demoBusy" @click="buildDemo">生成演示</el-button>
                <el-button size="small" text @click="clearAll">清空</el-button>
                <el-button type="primary" :loading="verifying" :disabled="!token || !keyText" @click="runVerify">
                  验证签名
                </el-button>
              </div>
            </div>

            <div class="claim-row">
              <span class="field-label">期望 iss</span>
              <el-input v-model="expectedIssuer" class="w-220" placeholder="留空则不校验" clearable />
              <span class="field-label">期望 aud</span>
              <el-input v-model="expectedAudience" class="w-220" placeholder="留空则不校验" clearable />
            </div>
          </el-card>

          <el-card shadow="never" class="verdict-card">
            <div class="verdict-row">
              <el-tag :type="STATUS_TYPE[overall.status]" size="large" effect="dark" class="verdict-tag">
                {{
                  overall.status === 'ok'
                    ? '通过'
                    : overall.status === 'warn'
                      ? '部分通过'
                      : overall.status === 'fail'
                        ? '不通过'
                        : '待验证'
                }}
              </el-tag>
              <span class="verdict-text">{{ overall.text }}</span>
              <el-tag v-if="outcome" size="small" effect="plain">
                {{ outcome.mode === 'hmac' ? '对称' : '非对称' }} · {{ outcome.algorithm }}
              </el-tag>
              <el-tag v-if="outcome?.keySource" size="small" effect="plain">{{ outcome.keySource }}</el-tag>
              <el-button
                size="small"
                text
                class="verdict-copy"
                :disabled="!parsed?.payload"
                @click="copyText(parsed?.payload ?? '', '载荷')"
              >
                复制载荷
              </el-button>
            </div>
          </el-card>

          <div class="panes">
            <el-card shadow="never" class="pane">
              <template #header>
                <div class="pane-header">
                  <span class="pane-title">头部 Header</span>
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
                  <span class="pane-title">载荷 Payload</span>
                  <span class="pane-note">声明检查不考虑签名</span>
                </div>
              </template>
              <CodeEditor class="editor" :model-value="parsed?.payload ?? ''" :language="'json'" readonly />
            </el-card>
          </div>

          <el-card v-if="claims.length > 0" shadow="never" class="claims-card">
            <template #header>
              <div class="pane-header">
                <span class="pane-title">声明检查</span>
                <span class="pane-note">时间按本机时区显示</span>
              </div>
            </template>
            <el-table :data="claims" class="yd-zebra" size="small" stripe>
              <el-table-column prop="name" label="声明" width="90">
                <template #default="{ row }"><code class="claim-name">{{ row.name }}</code></template>
              </el-table-column>
              <el-table-column label="状态" width="90" align="center">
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
                    {{ row.status === 'ok' ? '正常' : row.status === 'warn' ? '注意' : row.status === 'fail' ? '异常' : '缺失' }}
                  </el-tag>
                </template>
              </el-table-column>
              <el-table-column prop="value" label="值" min-width="220" show-overflow-tooltip />
              <el-table-column prop="message" label="说明" min-width="220" show-overflow-tooltip />
            </el-table>
          </el-card>

          <el-card v-else shadow="never" class="empty-card">
            <el-empty description="粘贴 token 后，头部/载荷与声明检查会立即显示；验签需要密钥或公钥" :image-size="70" />
            <div class="empty-hint">
              对称（HS*）用密钥；非对称（RS* / PS* / ES*）用 PEM 公钥或 JWKS 里的单个 JWK。 只解内容不验签时，密钥留空即可。
            </div>
          </el-card>
        </div>
      </el-tab-pane>

      <!-- ============================ 签发 ============================ -->
      <el-tab-pane label="签发 / 加密" name="sign">
        <div class="tab-body">
          <el-card shadow="never" class="action-card">
            <div class="action-row">
              <span class="field-label">签名算法</span>
              <el-select v-model="signAlgorithm" class="w-160">
                <el-option v-for="item in hmacAlgorithms" :key="item.id" :label="item.id" :value="item.id" />
              </el-select>
              <span class="field-hint">密钥需 ≥ {{ requiredKeyLength(signAlgorithm) }} 字节，当前 {{ keyText.length }} 字节</span>

              <div class="action-right">
                <el-button size="small" text :disabled="!parsed?.ok" @click="pullPayloadFromToken">取当前 token 负载</el-button>
                <el-button
                  type="success"
                  :loading="signBusy"
                  :disabled="!payloadDraft.trim() || !keyText"
                  @click="runSign"
                >
                  创建 Token
                </el-button>
              </div>
            </div>

            <el-alert
              v-if="signKeyTooShort"
              class="hint"
              type="warning"
              :closable="false"
              show-icon
              title="密钥长度不足"
              :description="`${signAlgorithm} 要求密钥至少 ${requiredKeyLength(signAlgorithm)} 字节，当前 ${keyText.length} 字节，签名会直接失败。`"
            />
          </el-card>

          <el-card shadow="never" class="sign-pane">
            <template #header>
              <div class="pane-header">
                <span class="pane-title">负载 Payload（签名时 nbf / exp / iat 会自动补上，exp = 当前 + 1 小时）</span>
                <span class="pane-note">必须是 JSON 对象</span>
              </div>
            </template>
            <CodeEditor v-model="payloadDraft" class="sign-editor" language="json" />
          </el-card>

          <el-card shadow="never" class="sign-pane">
            <template #header>
              <div class="pane-header">
                <span class="pane-title">生成结果</span>
                <el-button size="small" text :disabled="!token" @click="copyText(token, '令牌')">复制令牌</el-button>
              </div>
            </template>
            <div v-if="token" class="segments segments--flat">
              <template v-for="(segment, index) in tokenSegments" :key="index">
                <span class="segment" :style="{ color: SEGMENT_COLORS[index] ?? 'inherit' }">{{ segment }}</span>
                <span v-if="index < tokenSegments.length - 1" class="dot">.</span>
              </template>
            </div>
            <el-empty v-else description="点「创建 Token」后，结果会写回上方输入框并显示在这里" :image-size="60" />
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
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-hint {
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.token-input,
.key-input {
  flex: 1;
  min-width: 320px;

  :deep(textarea) {
    font-family: var(--el-font-family-mono, monospace);
    font-size: 12px;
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
  font-size: 11px;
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
    font-size: 12px;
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
  font-size: 13px;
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
  font-size: 13px;
  font-weight: 600;
}

.pane-note {
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 12px;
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
  font-size: 12px;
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
