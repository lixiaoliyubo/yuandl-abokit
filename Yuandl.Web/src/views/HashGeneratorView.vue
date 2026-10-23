<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import TotpPanel from '@/components/crypto/TotpPanel.vue'
import {
  checkHashes,
  computeAllHashes,
  computeByteHashes,
  computeTextByteHashes,
  type ByteHashResult,
  type HashCheckRow,
  type HashResult,
} from '@/utils/hash'
defineOptions({ name: "utility-hash" });

/**
 * 哈希生成器（两 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 哈希计算：输入即计算 + 对比表 + 校验（原有能力）。
 * Tab 2 TOTP 动态码：RFC 6238 动态验证码，见 TotpPanel。
 */

const activeTab = ref('hash')

const nativeBridgeAvailable = isDomainAvailable('native')
const fileBridgeAvailable = isDomainAvailable('file')

/** 可写入的两个目标字段。 */
type TargetField = 'input' | 'secretKey'

const input = ref('')
const secretKey = ref('')
const isHmac = ref(false)
const outputType = ref<'Hex' | 'Base64'>('Hex')
const isUppercase = ref(false)

const result = ref<HashResult>({ md5: '', sha1: '', sha256: '', sha384: '', sha512: '' })

const ALGORITHMS: { key: keyof HashResult; label: string }[] = [
  { key: 'md5', label: 'MD5' },
  { key: 'sha1', label: 'SHA1' },
  { key: 'sha256', label: 'SHA256' },
  { key: 'sha384', label: 'SHA384' },
  { key: 'sha512', label: 'SHA512' },
]

/** 文件过滤器。 */
const FILE_FILTER =
  '所有文件 (*.*)|*.*|文本文件 (*.txt)|*.txt|JavaScript 文件 (*.js)|*.js|TypeScript 文件 (*.ts)|*.ts|C# 文件 (*.cs)|*.cs|Java 文件 (*.java)|*.java|XML 文件 (*.xml)|*.xml|JSON 文件 (*.json)|*.json|Markdown 文件 (*.md)|*.md|SQL 文件 (*.sql)|*.sql'

let timer: ReturnType<typeof setTimeout> | null = null

function scheduleCompute(): void {
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => {
    void compute()
  }, 200)
}

async function compute(): Promise<void> {
  result.value = await computeAllHashes(input.value, secretKey.value, isHmac.value, outputType.value, isUppercase.value)
}

watch([input, secretKey, isHmac, outputType, isUppercase], scheduleCompute, { immediate: true })

function setField(field: TargetField, value: string): void {
  if (field === 'secretKey') {
    secretKey.value = value
  } else {
    input.value = value
  }
}

function fieldLabel(field: TargetField): string {
  return field === 'secretKey' ? '密钥' : '输入'
}

/** 粘贴：转录旧 `OnPasteButton`（读剪贴板并写回对应字段）。 */
async function pasteTo(field: TargetField): Promise<void> {
  try {
    if (nativeBridgeAvailable) {
      const r = await hostApi.native.readClipboardText()
      setField(field, r.text)
    } else {
      setField(field, await navigator.clipboard.readText())
    }
  } catch (cause: unknown) {
    ElMessage.error(`粘贴到${fieldLabel(field)}失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/**
 * 打开文件（选文件 → 读全文 → 写回对应字段）。
 * 编码沿用 `file.readText`（UTF-8 + BOM 自动识别）。
 */
async function openFileTo(field: TargetField): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({ title: '选择文件', filter: FILE_FILTER })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    setField(field, file.text)
    ElMessage.success(`已读取到${fieldLabel(field)}：${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取文件失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function copy(text: string): Promise<void> {
  if (!text) return
  try {
    // 与全工程一致走宿主桥接（`navigator.clipboard` 在宿主里还受文档焦点限制）
    if (nativeBridgeAvailable) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/* -------------------------------------------------------------------------- */
/* 对比表模式：全套哈希 + CRC32 + 文件字节哈希 + 校验                          */
/* -------------------------------------------------------------------------- */

/**
 * 模式二「对比表」的定位：
 *   · 一次列全（含 CRC32），每行可单独复制 —— 官网下载校验、发版公告都用得上；
 *   · 「打开文件」按**原始字节**算，不是按文本解码后算 —— 二进制文件才有意义；
 *   · 底部「校验」区：粘贴 `sha256sum` 格式或多行哈希，逐条判断是否匹配。
 */
const compareMode = ref(false)

/** 对比表的结果来源：文本 or 文件字节 */
const byteResult = ref<ByteHashResult | null>(null)
const hashSource = ref('')

/** 结果行（label + 值 + 位长说明） */
const byteRows = computed(() => {
  const r = byteResult.value
  if (!r) {
    return []
  }
  return [
    { key: 'md5', label: 'MD5', bits: '128 位', value: r.md5 },
    { key: 'sha1', label: 'SHA-1', bits: '160 位', value: r.sha1 },
    { key: 'sha256', label: 'SHA-256', bits: '256 位', value: r.sha256 },
    { key: 'sha384', label: 'SHA-384', bits: '384 位', value: r.sha384 },
    { key: 'sha512', label: 'SHA-512', bits: '512 位', value: r.sha512 },
    { key: 'crc32', label: 'CRC32', bits: '32 位校验和', value: r.crc32 },
  ]
})

let byteTimer: ReturnType<typeof setTimeout> | null = null

watch(
  [input, compareMode],
  () => {
    if (!compareMode.value) {
      return
    }
    if (byteTimer) clearTimeout(byteTimer)
    byteTimer = setTimeout(async () => {
      if (!input.value) {
        byteResult.value = null
        hashSource.value = ''
        return
      }
      try {
        byteResult.value = await computeTextByteHashes(input.value)
        hashSource.value = `文本（UTF-8 ${byteResult.value.size} 字节）`
      } catch (cause: unknown) {
        ElMessage.error(`计算失败：${cause instanceof Error ? cause.message : String(cause)}`)
      }
    }, 200)
  },
  { immediate: true },
)

/** 打开文件按字节算（走 readBase64 保证二进制不被文本解码损坏） */
async function openFileForBytes(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({ title: '选择文件（按原始字节计算）', filter: '所有文件 (*.*)|*.*' })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const base64 = await hostApi.file.readBase64(picked.paths[0])
    const binary = atob(base64.base64)
    const bytes = new Uint8Array(binary.length)
    for (let i = 0; i < binary.length; i++) {
      bytes[i] = binary.charCodeAt(i)
    }
    byteResult.value = await computeByteHashes(bytes)
    hashSource.value = `${picked.paths[0]}（${formatSize(bytes.length)}，${bytes.length} 字节）`
    ElMessage.success(`已按字节计算：${picked.paths[0]}`)
  } catch (cause: unknown) {
    ElMessage.error(`计算文件哈希失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 校验区 */
const expectedHashes = ref('')
const checkRows = computed<HashCheckRow[]>(() => checkHashes(expectedHashes.value, byteResult.value))
const allMatched = computed(
  () => checkRows.value.length > 0 && checkRows.value.every((row) => row.matched),
)

function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}
</script>

<template>
  <div class="hash-generator">
    <el-tabs v-model="activeTab">
      <el-tab-pane label="哈希计算" name="hash">
        <div class="tab-body">
        <el-card shadow="never">
      <div class="options">
        <el-radio-group v-model="compareMode">
          <el-radio-button :value="false">快速模式</el-radio-button>
          <el-radio-button :value="true">哈希对比表</el-radio-button>
        </el-radio-group>
        <template v-if="!compareMode">
          <el-checkbox v-model="isHmac">HMAC 模式</el-checkbox>
          <el-radio-group v-model="outputType">
            <el-radio-button value="Hex">Hex</el-radio-button>
            <el-radio-button value="Base64">Base64</el-radio-button>
          </el-radio-group>
          <el-checkbox v-model="isUppercase">大写</el-checkbox>
        </template>
        <el-tag v-else size="small" effect="plain">
          标准值（小写 hex，含 CRC32，不颠倒 SHA384/512）
        </el-tag>
      </div>
      <div class="io">
        <div class="field">
          <div class="field-header">
            <span class="field-title">输入</span>
            <span class="field-actions">
              <el-button size="small" text @click="pasteTo('input')">粘贴</el-button>
              <el-button
                v-if="compareMode"
                size="small"
                text
                :disabled="!fileBridgeAvailable"
                @click="openFileForBytes"
              >
                打开文件（按字节）
              </el-button>
              <el-button
                v-else
                size="small"
                text
                :disabled="!fileBridgeAvailable"
                @click="openFileTo('input')"
              >
                打开文件
              </el-button>
            </span>
          </div>
          <el-input
            v-model="input"
            type="textarea"
            :rows="6"
            :placeholder="
              compareMode
                ? '输入文本（实时算全套哈希），或点「打开文件（按字节）」对二进制文件计算'
                : '输入要计算哈希的文本'"
          />
        </div>
        <div v-if="isHmac && !compareMode" class="field">
          <div class="field-header">
            <span class="field-title">HMAC 密钥</span>
            <span class="field-actions">
              <el-button size="small" text @click="pasteTo('secretKey')">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFileTo('secretKey')">
                打开文件
              </el-button>
            </span>
          </div>
          <el-input v-model="secretKey" type="textarea" :rows="6" placeholder="HMAC 密钥" />
        </div>
      </div>
    </el-card>

    <!-- ============ 快速模式 ============ -->
    <el-card v-if="!compareMode" shadow="never">
      <div v-for="alg in ALGORITHMS" :key="alg.key" class="result-row">
        <span class="alg-label">{{ alg.label }}</span>
        <el-input :model-value="result[alg.key]" readonly class="alg-value" />
        <el-button size="small" @click="copy(result[alg.key])">复制</el-button>
      </div>
    </el-card>

    <!-- ============ 对比表模式 ============ -->
    <template v-else>
      <el-card shadow="never" class="compare-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">哈希对比表</span>
            <span class="card-actions">
              <el-tag v-if="hashSource" size="small" effect="plain">{{ hashSource }}</el-tag>
              <el-tag v-if="byteResult" size="small" effect="plain">
                {{ formatSize(byteResult.size) }} · 耗时 {{ byteResult.elapsed }} ms
              </el-tag>
              <el-button
                size="small"
                text
                :disabled="!byteRows.length"
                @click="copy(byteRows.map((r) => `${r.label}: ${r.value}`).join('\n'))"
              >
                复制全部
              </el-button>
            </span>
          </div>
        </template>

        <el-empty v-if="!byteRows.length" description="输入文本或打开文件后显示结果" :image-size="72" />
        <div v-else class="rows yd-zebra">
          <div v-for="row in byteRows" :key="row.key" class="row" @click="copy(row.value)">
            <span class="row-label">{{ row.label }}</span>
            <el-tag size="small" effect="plain" class="row-bits">{{ row.bits }}</el-tag>
            <span class="row-value mono">{{ row.value }}</span>
            <span class="row-len mono">{{ row.value.length }}</span>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="compare-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">校验</span>
            <span class="card-actions">
              <el-tag v-if="allMatched" type="success" effect="plain" size="small">全部匹配</el-tag>
              <el-tag
                v-else-if="checkRows.length"
                type="danger"
                effect="plain"
                size="small"
              >
                {{ checkRows.filter((r) => !r.matched).length }} 条不匹配
              </el-tag>
              <el-button size="small" text @click="expectedHashes = ''">清空</el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="expectedHashes"
          type="textarea"
          class="mono"
          :rows="4"
          resize="none"
          placeholder="粘贴期望的哈希值，每行一条（支持 sha256sum 的「hash  filename」格式）。按长度自动识别算法。"
        />
        <div v-if="checkRows.length" class="check-list">
          <div v-for="(row, index) in checkRows" :key="index" class="check-row">
            <el-tag size="small" :type="row.matched ? 'success' : 'danger'" effect="plain">
              {{ row.matched ? '匹配' : '不符' }}
            </el-tag>
            <span class="check-alg mono">{{ row.algorithm.toUpperCase() }}</span>
            <span class="check-value mono">{{ row.expected }}</span>
          </div>
        </div>
        <div class="hint">
          校验依赖上方已算出的结果；若粘贴的是文件哈希，请先用「打开文件（按字节）」载入该文件。
        </div>
      </el-card>
    </template>
        </div>
      </el-tab-pane>

      <el-tab-pane label="TOTP 动态码" name="totp" lazy>
        <TotpPanel />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped>
.hash-generator {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.tab-body {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding-top: 4px;
}

.options {
  display: flex;
  align-items: center;
  gap: 16px;
  margin-bottom: 10px;
}

.io {
  display: flex;
  gap: 10px;
}

.field {
  flex: 1;
  min-width: 0;
}

.field-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 4px;
}

.field-title {
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.field-actions {
  display: flex;
  gap: 4px;
}

.result-row {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 8px;
}

.result-row:last-child {
  margin-bottom: 0;
}

.alg-label {
  width: 70px;
  flex: none;
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.alg-value {
  flex: 1;
}

.alg-value :deep(input) {
  font-family: Consolas, monospace;
  font-size: 12px;
}

/* -------- 对比表模式 -------- */

.compare-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
  min-height: 24px;
}

.card-title {
  font-weight: 600;
}

.card-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.rows {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.row {
  display: grid;
  grid-template-columns: 76px 96px minmax(0, 1fr) 48px;
  gap: 10px;
  align-items: center;
  padding: 7px 12px;
  font-size: 12.5px;
  cursor: pointer;
}

.row-label {
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.row-bits {
  justify-self: start;
}

.row-value {
  font-size: 12px;
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.row-len {
  font-size: 11px;
  color: var(--el-text-color-secondary);
  text-align: right;
}

.check-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.check-row {
  display: grid;
  grid-template-columns: 56px 76px minmax(0, 1fr);
  gap: 10px;
  align-items: center;
  font-size: 12px;
}

.check-alg {
  color: var(--el-text-color-primary);
}

.check-value {
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.hint {
  font-size: 12px;
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.mono,
.mono :deep(.el-textarea__inner) {
  font-family: Consolas, monospace;
}
</style>
