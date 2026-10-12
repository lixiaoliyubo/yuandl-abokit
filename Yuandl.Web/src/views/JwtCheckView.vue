<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { JWT_ALGORITHMS, createJwt, parseJwt, requiredKeyLength, verifyJwt } from '@/utils/jwt'

/**
 * JWT 解密/加密
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Encoding/JwtCheckPage`（XAML 74 + VM 417 行）。
 *
 * 布局与旧版一致：上方「签名算法 / 校验 / 创建Token」，左侧令牌输入，
 * 右侧 头部 / 负载 / 密钥 三个框（**负载框是「创建Token」的输入**，头部框只用于显示）。
 *
 * 与旧版的三处差异（详见 `utils/jwt.ts` 头注释与 README §6.20）：
 *   · 旧版默认密钥 `your-256-bit-secret` 只有 19 字节，达不到 HS256 的 32 字节下限
 *     → 旧版「校验」**恒报签名无效**、「创建Token」必抛异常。本页给出**明确的密钥长度提示**。
 *   · `exp` 超过 2^31-1（2038-01-19）的令牌，旧版会误判"缺少过期时间"；本页按真实 `exp` 判定。
 *   · 负载里的嵌套声明，旧版渲染成空数组；本页按原样显示。
 *
 * 旧版的彩色令牌显示（头/负载/签名三段异色）在这里保留为输入框下方的**彩色分段预览**。
 */

/** 旧 VM 的默认值，逐字照抄 */
const DEFAULT_TOKEN =
  'eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIiwiZmFtaWx5X25hbWUiOiJKb2huIERvZSIsImp0aSI6IjE1MTYyMzkwMjIiLCJuYmYiOjE3MjU5Nzg1MDcsImV4cCI6MTcyNTk4MjEwNywiaWF0IjoxNzI1OTc4NTA3fQ.5KVN4PGD_CptXkAH25jufQVN8gaXin8ONNKNY3mPG1s'
const DEFAULT_PAYLOAD = `{
  "sub": "1234567890",
  "family_name": "John Doe",
  "jti": "1516239022",
  "nbf": 1725978507,
  "exp": 1725982107,
  "iat": 1725978507
}`

const algorithm = ref('HS256')
const token = ref(DEFAULT_TOKEN)
const secretKey = ref('your-256-bit-secret')
const payload = ref(DEFAULT_PAYLOAD)
const header = ref('')

/** 旧版 InfoBar 的三态 */
const message = ref('')
const messageType = ref<'success' | 'error' | 'warning'>('success')
const showMessage = ref(false)

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasToken = computed(() => token.value.length > 0)
const hasPayload = computed(() => payload.value.trim().length > 0)

/** 旧版 `UpdateRichTextBoxColors` 的三段配色（已 token 化，见 _themes.scss） */
const SEGMENT_COLORS = [
  'var(--yd-jwt-segment-1)',
  'var(--yd-jwt-segment-2)',
  'var(--yd-jwt-segment-3)',
]
const tokenSegments = computed(() => token.value.split('.'))

const tokenParts = computed(() => token.value.split('.').length)
/** 密钥是否够当前算法用（旧版没有这个提示，但它决定了「校验」永远不会成功） */
const secretTooShort = computed(() => secretKey.value.length < requiredKeyLength(algorithm.value))

let hideTimer: ReturnType<typeof setTimeout> | undefined

function flash(text: string, type: 'success' | 'error' | 'warning'): void {
  message.value = text
  messageType.value = type
  showMessage.value = true
  if (hideTimer) {
    clearTimeout(hideTimer)
  }
  // 旧版是 3 秒后自动收起
  hideTimer = setTimeout(() => {
    showMessage.value = false
  }, 3000)
}

/** 与旧版 `OnTextChanged` 一致：先清空头/负载，再尝试解析 */
function refreshFromToken(): void {
  header.value = ''
  if (!token.value) {
    return
  }
  const parsed = parseJwt(token.value)
  if (!parsed.ok) {
    ElMessage.error(parsed.error)
    return
  }
  header.value = parsed.header
  payload.value = parsed.payload
}

watch(token, refreshFromToken, { immediate: true })

async function onCheck(): Promise<void> {
  if (!hasToken.value) {
    return
  }

  const parsed = parseJwt(token.value)
  if (!parsed.ok) {
    ElMessage.error(parsed.error)
    return
  }

  const result = await verifyJwt(token.value, secretKey.value)
  // 旧版文案：`该 {typ} 签名有效. 算法是: {alg}`
  const prefix = `该 ${parsed.typ} 签名${result.valid ? '有效' : '无效'}. 算法是: ${parsed.alg}`
  flash(result.valid ? prefix : `${prefix}（${result.reason}）`, result.valid ? 'success' : 'error')
}

async function onCreate(): Promise<void> {
  if (!hasPayload.value) {
    ElMessage.warning('请先填写负载（Payload）')
    return
  }

  const result = await createJwt(payload.value, secretKey.value, algorithm.value)
  if (!result.ok) {
    ElMessage.error(result.error)
    return
  }

  token.value = result.token
  if (hideTimer) {
    clearTimeout(hideTimer)
  }
  ElMessage.success('已生成令牌')
}

async function copyToken(): Promise<void> {
  if (!hasToken.value) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(token.value)
    } else {
      await navigator.clipboard.writeText(token.value)
    }
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function clearToken(): void {
  token.value = ''
  header.value = ''
}
</script>

<template>
  <div class="jwt-check">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">签名算法</span>
        <el-select v-model="algorithm" class="w-200" placeholder="-=签名算法=-">
          <el-option
            v-for="item in JWT_ALGORITHMS"
            :key="item.id"
            :label="item.hmac ? item.id : `${item.id}（需非对称密钥，本页不支持）`"
            :value="item.id"
            :disabled="!item.hmac"
          />
        </el-select>

        <el-button type="primary" :disabled="!hasToken" @click="onCheck">校验</el-button>
        <el-button type="success" :disabled="!hasPayload" @click="onCreate">创建Token</el-button>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button text :disabled="!hasToken" @click="copyToken">复制令牌</el-button>
          <el-button text :disabled="!token && !header" @click="clearToken">清空</el-button>
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="secretTooShort"
      class="hint"
      type="warning"
      :closable="false"
      show-icon
      title="密钥长度不足"
      :description="`${algorithm} 要求密钥至少 ${requiredKeyLength(algorithm)} 字节，当前 ${secretKey.length} 字节。旧版默认的 your-256-bit-secret 只有 19 字节，因此旧版「校验」永远报签名无效、「创建Token」直接抛异常。`"
    />

    <el-alert
      v-if="showMessage"
      class="hint"
      :type="messageType"
      :closable="false"
      show-icon
      title="友情提示"
      :description="message"
    />

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">JWT 令牌</span>
            <span class="pane-actions">
              <el-tag v-if="hasToken" size="small" effect="plain" :type="tokenParts === 3 ? 'success' : 'warning'">
                {{ tokenParts }} 段
              </el-tag>
            </span>
          </div>
        </template>
        <el-input
          v-model="token"
          class="editor"
          type="textarea"
          resize="none"
          spellcheck="false"
          placeholder="粘贴 JWT 令牌（header.payload.signature）"
        />
        <div class="segments">
          <template v-for="(segment, index) in tokenSegments" :key="index">
            <span class="segment" :style="{ color: SEGMENT_COLORS[index] ?? 'inherit' }">{{ segment }}</span>
            <span v-if="index < tokenSegments.length - 1" class="dot">.</span>
          </template>
        </div>
      </el-card>

      <div class="right">
        <el-card shadow="never" class="pane">
          <template #header>
            <div class="pane-header"><span class="pane-title">头部 / Header</span></div>
          </template>
          <el-input
            class="editor"
            type="textarea"
            resize="none"
            readonly
            :model-value="header"
            placeholder="解析结果"
          />
        </el-card>

        <el-card shadow="never" class="pane">
          <template #header>
            <div class="pane-header"><span class="pane-title">负载 / Payload（「创建Token」的输入）</span></div>
          </template>
          <el-input v-model="payload" class="editor" type="textarea" resize="none" spellcheck="false" />
        </el-card>

        <el-card shadow="never" class="pane secret">
          <template #header>
            <div class="pane-header"><span class="pane-title">密钥 / SecretKey</span></div>
          </template>
          <el-input v-model="secretKey" class="editor" type="textarea" resize="none" spellcheck="false" />
        </el-card>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.jwt-check {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.options {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.option-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.option-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 4px;
  margin-left: auto;
}

.w-200 {
  width: 200px;
}

.hint {
  flex-shrink: 0;

  :deep(.el-alert__description) {
    margin-top: 2px;
    font-size: 12px;
    line-height: 1.6;
  }
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.right {
  display: grid;
  grid-template-rows: 1fr 1.4fr 0.8fr;
  gap: 12px;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
  white-space: nowrap;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.editor {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
    font-family: var(--el-font-family-mono, monospace);
    font-size: 12px;
    line-height: 1.6;
  }
}

/* 旧版富文本框的彩色分段预览 */
.segments {
  flex-shrink: 0;
  padding: 6px 8px;
  border-radius: 4px;
  background: var(--el-fill-color-light);
  font-family: var(--el-font-family-mono, monospace);
  font-size: 11px;
  line-height: 1.5;
  word-break: break-all;
  max-height: 72px;
  overflow: auto;
}

.dot {
  color: var(--el-text-color-placeholder);
}
</style>
