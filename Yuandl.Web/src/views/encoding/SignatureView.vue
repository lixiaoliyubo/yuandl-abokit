<!--
  工具：签名验证（菜单：编码与加密）
  路由：/encoding/signature
  前后端链路：@/api/web
-->

<script setup lang="ts">
/**
 * RSA / ECDSA 签名验证（#36）。
 *
 * 加密操作走能力层 `@/api/web`：宿主内用 System.Security.Cryptography，浏览器内用
 * WebCrypto（行为对齐：RSA SHA-256 / PSS salt=摘要长；ECDSA 输出 DER；验签自动试
 * RSA PSS/PKCS1 与 ECDSA DER/裸 r||s）。数据文本 → UTF-8 → Base64。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { copyText as copyToClipboard, signatureGenerateKeyPair, signatureSign, signatureVerify } from '@/api/web'
import type { SignatureKeyPairDto } from '@/types/host'
import { CircleCheck, Delete, MagicStick } from '@element-plus/icons-vue'

defineOptions({ name: 'encoding-signature' })

const { t } = useI18n()

/* 密钥生成 */
const algo = ref<'rsa' | 'ec'>('rsa')
const rsaKeySize = ref(2048)
const ecCurve = ref('P-256')
const generating = ref(false)
const keyPair = ref<SignatureKeyPairDto | null>(null)

/** 按当前算法与参数生成密钥对（RSA 2048/3072/4096 或 EC 曲线），结果回填公钥私钥输入框由用户自行保存。 */
async function generate(): Promise<void> {
  generating.value = true
  try {
    keyPair.value = await signatureGenerateKeyPair({
      algo: algo.value,
      rsaKeySize: rsaKeySize.value,
      ecCurve: ecCurve.value,
    })
  } catch (error) {
    ElMessage.error(t('pages.signature.keyGenFailed', { msg: describeError(error) }))
  } finally {
    generating.value = false
  }
}

/* 签名 / 验签 */
const privateKeyInput = ref('')
const publicKeyInput = ref('')
const dataText = ref('')
const padding = ref<'pss' | 'pkcs1'>('pss')
const signatureInput = ref('')
const signing = ref(false)
const verifying = ref(false)

interface SignOutcome {
  /** 签名字节的 Base64（ECDSA 为 DER 编码，与宿主一致） */
  signatureBase64: string
  /** 同一份签名的十六进制串，便于比对 */
  signatureHex: string
  /** 密钥描述，形如 `RSA-2048` / `ECDSA-256` */
  keyInfo: string
  /** 实际使用的方案：`pss` / `pkcs1` / `asn1` */
  padding: string
}

interface VerifyOutcome {
  /** 是否验签通过 */
  valid: boolean
  /** 命中的方案（如 `rsa-pss`、`ecdsa-asn1`）；未通过时为空串 */
  matched: string
  /** 依次尝试过的方案列表，供用户判断失败原因 */
  tried: string[]
}

const signResult = ref<SignOutcome | null>(null)
const verifyResult = ref<VerifyOutcome | null>(null)

/** 数据 → Base64（UTF-8） */
function dataToBase64(): string {
  const bytes = new TextEncoder().encode(dataText.value)
  let binary = ''
  for (const byte of bytes) {
    binary += String.fromCharCode(byte)
  }

  return btoa(binary)
}

/** 输入签名 → Base64：`hex:` 前缀按十六进制，否则原样当 Base64 */
function normalizeSignature(): string {
  const text = signatureInput.value.trim()
  if (text.toLowerCase().startsWith('hex:')) {
    const hex = text.slice(4).replace(/\s+/g, '')
    let binary = ''
    for (let index = 0; index < hex.length; index += 2) {
      binary += String.fromCharCode(Number.parseInt(hex.slice(index, index + 2), 16))
    }

    return btoa(binary)
  }

  return text
}

/** 用私钥对当前文本签名：先把文本按 UTF-8 转 Base64 再交给宿主，签完把签名回填到验签输入框。 */
async function sign(): Promise<void> {
  verifyResult.value = null
  signing.value = true
  try {
    const result = await signatureSign({
      privateKey: privateKeyInput.value,
      dataBase64: dataToBase64(),
      padding: padding.value,
    })
    signResult.value = result
    signatureInput.value = result.signatureBase64
  } catch (error) {
    ElMessage.error(t('pages.signature.signFailed', { msg: describeError(error) }))
  } finally {
    signing.value = false
  }
}

/** 用公钥验签：签名支持 Base64 直填或 `hex:` 前缀的十六进制，验签前统一归一成 Base64。 */
async function verify(): Promise<void> {
  signResult.value = null
  verifying.value = true
  try {
    verifyResult.value = await signatureVerify({
      publicKey: publicKeyInput.value,
      dataBase64: dataToBase64(),
      signatureBase64: normalizeSignature(),
    })
  } catch (error) {
    ElMessage.error(t('pages.signature.verifyFailed', { msg: describeError(error) }))
  } finally {
    verifying.value = false
  }
}

/** 把任意异常统一转成可读文案。 */
function describeError(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

/** 复制文本到剪贴板并提示（密钥/签名都比较长，手选容易漏字符）。 */
async function copyText(text: string): Promise<void> {
  await copyToClipboard(text)
  ElMessage.success(t('pages.signature.copyDone'))
}

/** 清空所有输入与结果（密钥属敏感信息，提供一键抹除）。 */
function clearAll(): void {
  privateKeyInput.value = ''
  publicKeyInput.value = ''
  dataText.value = ''
  signatureInput.value = ''
  signResult.value = null
  verifyResult.value = null
}
</script>

<template>
  <div class="page">
    <!-- 密钥区 -->
    <el-card shadow="never" class="panel">
      <template #header>
        <div class="toolbar">
          
          <el-radio-group v-model="algo">
            <el-radio-button value="rsa">{{ t('pages.signature.algoRsa') }}</el-radio-button>
            <el-radio-button value="ec">{{ t('pages.signature.algoEc') }}</el-radio-button>
          </el-radio-group>
          <el-select v-if="algo === 'rsa'" v-model="rsaKeySize" class="small-select">
            <el-option :value="2048" label="RSA-2048" />
            <el-option :value="3072" label="RSA-3072" />
            <el-option :value="4096" label="RSA-4096" />
          </el-select>
          <el-select v-else v-model="ecCurve" class="small-select">
            <el-option value="P-256" label="P-256" />
            <el-option value="P-384" label="P-384" />
            <el-option value="P-521" label="P-521" />
          </el-select>
          <el-button type="primary" size="small" :loading="generating" :icon="MagicStick" @click="generate">
            {{ generating ? t('pages.signature.generating') : t('pages.signature.generate') }}
          </el-button>
        </div>
      </template>

      <template v-if="keyPair">
        <div class="key-grid">
          <div class="key-block">
            <div class="key-head">
              <span>{{ t('pages.signature.privatePem') }}</span>
              <el-button link size="small" @click="copyText(keyPair.privatePem)">⧉</el-button>
            </div>
            <pre class="key-text">{{ keyPair.privatePem }}</pre>
          </div>
          <div class="key-block">
            <div class="key-head">
              <span>{{ t('pages.signature.publicPem') }}</span>
              <el-button link size="small" @click="copyText(keyPair.publicPem)">⧉</el-button>
            </div>
            <pre class="key-text">{{ keyPair.publicPem }}</pre>
          </div>
          <div class="key-block">
            <div class="key-head">
              <span>{{ t('pages.signature.privateJwk') }}</span>
              <el-button link size="small" @click="copyText(keyPair.privateJwk)">⧉</el-button>
            </div>
            <pre class="key-text">{{ keyPair.privateJwk }}</pre>
          </div>
          <div class="key-block">
            <div class="key-head">
              <span>{{ t('pages.signature.publicJwk') }}</span>
              <el-button link size="small" @click="copyText(keyPair.publicJwk)">⧉</el-button>
            </div>
            <pre class="key-text">{{ keyPair.publicJwk }}</pre>
          </div>
        </div>
        <div class="use-row">
          <el-button size="small" @click="privateKeyInput = keyPair.privateJwk; publicKeyInput = keyPair.publicJwk">
            → {{ t('pages.signature.inputKey') }}
          </el-button>
        </div>
      </template>
      
    </el-card>

    <!-- 签名/验签区 -->
    <div class="columns">
      <el-card shadow="never" class="panel col">
        <template #header>
          <span class="panel-title">{{ t('pages.signature.dataLabel') }}</span>
        </template>
        <CodeEditor v-model="dataText" :language="null" />
        <div class="key-inputs">
          <div class="key-head"><span>{{ t('pages.signature.inputKey') }}</span></div>
          <CodeEditor v-model="privateKeyInput" :language="null" :placeholder="t('pages.signature.inputKey')" />
        </div>
        <div class="op-row">
          <el-select v-model="padding" class="small-select">
            <el-option value="pss" label="PSS" />
            <el-option value="pkcs1" label="PKCS#1" />
          </el-select>
          <el-button type="primary" size="small" :loading="signing" :disabled="!privateKeyInput || !dataText" @click="sign">
            {{ t('pages.signature.sign') }}
          </el-button>
          <el-button size="small" text :icon="Delete" @click="clearAll">{{ t('pages.signature.clear') }}</el-button>
        </div>
        <template v-if="signResult">
          <div class="result-title">{{ t('pages.signature.signatureResult') }}</div>
          <pre class="sig-text">{{ signResult.signatureBase64 }}</pre>
          <pre class="sig-text hex">{{ signResult.signatureHex }}</pre>
          <div class="key-info">{{ t('pages.signature.keyInfoLabel') }}: {{ signResult.keyInfo }} · {{ signResult.padding }}</div>
        </template>
      </el-card>

      <el-card shadow="never" class="panel col">
        <template #header>
          <span class="panel-title">{{ t('pages.signature.signatureLabel') }}</span>
        </template>
        <CodeEditor v-model="signatureInput" :language="null" />
        <div class="key-inputs">
          <div class="key-head"><span>{{ t('pages.signature.inputKey') }}</span></div>
          <CodeEditor v-model="publicKeyInput" :language="null" :placeholder="t('pages.signature.inputKey')" />
        </div>
        <div class="format-hint">{{ t('pages.signature.sigFormatHint') }}</div>
        <div class="op-row">
          <el-button
            type="primary"
            size="small"
            :loading="verifying"
            :disabled="!publicKeyInput || !dataText || !signatureInput"
            :icon="CircleCheck"
            @click="verify"
          >
            {{ t('pages.signature.verify') }}
          </el-button>
        </div>
        <template v-if="verifyResult">
          <el-alert
            :type="verifyResult.valid ? 'success' : 'error'"
            :title="verifyResult.valid ? t('pages.signature.valid') : t('pages.signature.invalid')"
            :closable="false"
            show-icon
          />
          <div class="key-info">
            {{ t('pages.signature.matchedLabel') }}: {{ verifyResult.matched || '—' }} ·
            {{ t('pages.signature.triedLabel') }}: {{ verifyResult.tried.join(', ') }}
          </div>
        </template>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.page {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-4);
  min-height: 0;
  height: 100%;
  overflow: auto;
}

.panel {
  min-height: 0;
}

.panel-title {
  font-weight: 600;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-3);
  flex-wrap: wrap;
}

.small-select {
  width: 140px;
}

.key-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--ydl-space-3);
}

.key-block {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  padding: var(--ydl-space-2);
  min-width: 0;
}

.key-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
  margin-bottom: var(--ydl-space-1);
}

.key-text {
  margin: 0;
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--ydl-font-xs);
  white-space: pre-wrap;
  word-break: break-all;
  max-height: 120px;
  overflow: auto;
  color: var(--el-text-color-regular);
}

.use-row {
  margin-top: var(--ydl-space-3);
}

.empty-line {
  color: var(--el-text-color-secondary);
  text-align: center;
  padding: var(--ydl-space-4) 0;
}

.columns {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--ydl-space-4);
  min-height: 0;
}

.col {
  min-width: 0;
}

.op-row {
  display: flex;
  align-items: center;
  gap: var(--ydl-space-2);
  margin: var(--ydl-space-3) 0;
  flex-wrap: wrap;
}

.result-title {
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);
  margin-bottom: var(--ydl-space-1);
}

.sig-text {
  margin: 0 0 var(--ydl-space-2);
  font-family: var(--el-font-family-mono, monospace);
  font-size: var(--ydl-font-xs);
  word-break: break-all;
  max-height: 90px;
  overflow: auto;
  background: var(--el-fill-color-light);
  border-radius: 4px;
  padding: var(--ydl-space-2);

  &.hex {
    color: var(--el-text-color-secondary);
  }
}

.key-inputs {
  margin-top: var(--ydl-space-3);
  display: flex;
  flex-direction: column;
  gap: var(--ydl-space-2);
}

.format-hint {
  margin: var(--ydl-space-2) 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}

.key-info {
  margin-top: var(--ydl-space-2);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  word-break: break-all;
}
</style>
