<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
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
import { CopyDocument, Delete, DocumentCopy, FolderOpened } from '@element-plus/icons-vue'
defineOptions({ name: "utility-hash" });

/**
 * 哈希生成器（两 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 哈希计算：输入即计算 + 对比表 + 校验（原有能力）。
 * Tab 2 TOTP 动态码：RFC 6238 动态验证码，见 TotpPanel。
 */

const { t } = useI18n()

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

/**
 * 文件过滤器。
 * 🔴 `|` 是 vue-i18n 的复数分隔符 —— 词条里存整条 filter 会被静默截断，
 *    所以这里只存**描述**（走词条），通配符是纯数据，直接内联。
 */
const FILE_FILTER_PARTS: { descKey: string; pattern: string }[] = [
  { descKey: 'pages.hashGenerator.filterAll', pattern: '*.*' },
  { descKey: 'pages.hashGenerator.filterText', pattern: '*.txt' },
  { descKey: 'pages.hashGenerator.filterJs', pattern: '*.js' },
  { descKey: 'pages.hashGenerator.filterTs', pattern: '*.ts' },
  { descKey: 'pages.hashGenerator.filterCs', pattern: '*.cs' },
  { descKey: 'pages.hashGenerator.filterJava', pattern: '*.java' },
  { descKey: 'pages.hashGenerator.filterXml', pattern: '*.xml' },
  { descKey: 'pages.hashGenerator.filterJson', pattern: '*.json' },
  { descKey: 'pages.hashGenerator.filterMd', pattern: '*.md' },
  { descKey: 'pages.hashGenerator.filterSql', pattern: '*.sql' },
]
const fileFilter = computed(() =>
  FILE_FILTER_PARTS.map((p) => `${t(p.descKey)}|${p.pattern}`).join('|'),
)
const allFilesFilter = computed(() =>
  [t('pages.hashGenerator.filterAll'), '*.*'].join('|'),
)

let timer: ReturnType<typeof setTimeout> | null = null

/** 调度计算。 */
function scheduleCompute(): void {
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => {
    void compute()
  }, 200)
}

/** 计算。 */
async function compute(): Promise<void> {
  result.value = await computeAllHashes(input.value, secretKey.value, isHmac.value, outputType.value, isUppercase.value)
}

watch([input, secretKey, isHmac, outputType, isUppercase], scheduleCompute, { immediate: true })

/** 设置字段。 */
function setField(field: TargetField, value: string): void {
  if (field === 'secretKey') {
    secretKey.value = value
  } else {
    input.value = value
  }
}

/** 返回字段标签。 */
function fieldLabel(field: TargetField): string {
  return field === 'secretKey' ? t('pages.hashGenerator.fieldSecretKey') : t('pages.hashGenerator.fieldInput')
}

/** 粘贴到目标位置。 */
async function pasteTo(field: TargetField): Promise<void> {
  try {
    if (nativeBridgeAvailable) {
      const r = await hostApi.native.readClipboardText()
      setField(field, r.text)
    } else {
      setField(field, await navigator.clipboard.readText())
    }
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.hashGenerator.pasteFailed', {
        field: fieldLabel(field),
        msg: formatHostError(cause),
      }),
    )
  }
}

/**
 * 打开文件（选文件 → 读全文 → 写回对应字段）。
 * 编码沿用 `file.readText`（UTF-8 + BOM 自动识别）。
 */
async function openFileTo(field: TargetField): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t('pages.hashGenerator.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.hashGenerator.pickFileTitle'),
      filter: fileFilter.value,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    setField(field, file.text)
    ElMessage.success(
      t('pages.hashGenerator.readDone', { field: fieldLabel(field), path: file.path }),
    )
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.hashGenerator.readFailed', {
        msg: formatHostError(cause),
      }),
    )
  }
}

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  if (!text) return
  try {
    // 与全工程一致走宿主桥接（`navigator.clipboard` 在宿主里还受文档焦点限制）
    if (nativeBridgeAvailable) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.hashGenerator.copied'))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.hashGenerator.copyFailed', {
        msg: formatHostError(cause),
      }),
    )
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
    { key: 'md5', label: 'MD5', bits: t('pages.hashGenerator.bits128'), value: r.md5 },
    { key: 'sha1', label: 'SHA-1', bits: t('pages.hashGenerator.bits160'), value: r.sha1 },
    { key: 'sha256', label: 'SHA-256', bits: t('pages.hashGenerator.bits256'), value: r.sha256 },
    { key: 'sha384', label: 'SHA-384', bits: t('pages.hashGenerator.bits384'), value: r.sha384 },
    { key: 'sha512', label: 'SHA-512', bits: t('pages.hashGenerator.bits512'), value: r.sha512 },
    { key: 'crc32', label: 'CRC32', bits: t('pages.hashGenerator.bitsCrc32'), value: r.crc32 },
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
        hashSource.value = t('pages.hashGenerator.sourceText', { size: byteResult.value.size })
      } catch (cause: unknown) {
        ElMessage.error(
          t('pages.hashGenerator.calcFailed', {
            msg: formatHostError(cause),
          }),
        )
      }
    }, 200)
  },
  { immediate: true },
)

/** 打开文件按字节算（走 readBase64 保证二进制不被文本解码损坏） */
async function openFileForBytes(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t('pages.hashGenerator.notInHost'))
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.hashGenerator.pickFileBytesTitle'),
      filter: allFilesFilter.value,
    })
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
    hashSource.value = t('pages.hashGenerator.sourceFile', {
      path: picked.paths[0],
      size: formatSize(bytes.length),
      bytes: bytes.length,
    })
    ElMessage.success(t('pages.hashGenerator.byteCalcDone', { path: picked.paths[0] }))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.hashGenerator.fileHashFailed', {
        msg: formatHostError(cause),
      }),
    )
  }
}

/** 校验区 */
const expectedHashes = ref('')
const checkRows = computed<HashCheckRow[]>(() => checkHashes(expectedHashes.value, byteResult.value))
const allMatched = computed(
  () => checkRows.value.length > 0 && checkRows.value.every((row) => row.matched),
)

/** 格式化尺寸。 */
function formatSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}
</script>

<template>
  <div class="hash-generator">
    <el-tabs v-model="activeTab">
      <el-tab-pane :label="t('pages.hashGenerator.tabHash')" name="hash">
        <div class="tab-body">
        <el-card shadow="never">
      <div class="options">
        <el-radio-group v-model="compareMode">
          <el-radio-button :value="false">{{ t('pages.hashGenerator.quickMode') }}</el-radio-button>
          <el-radio-button :value="true">{{ t('pages.hashGenerator.compareTable') }}</el-radio-button>
        </el-radio-group>
        <template v-if="!compareMode">
          <el-checkbox v-model="isHmac">{{ t('pages.hashGenerator.hmacMode') }}</el-checkbox>
          <el-radio-group v-model="outputType">
            <el-radio-button value="Hex">Hex</el-radio-button>
            <el-radio-button value="Base64">Base64</el-radio-button>
          </el-radio-group>
          <el-checkbox v-model="isUppercase">{{ t('pages.hashGenerator.uppercase') }}</el-checkbox>
        </template>
        <el-tag v-else size="small" effect="plain">
          {{ t('pages.hashGenerator.standardNote') }}
        </el-tag>
      </div>
      <div class="io">
        <div class="field">
          <div class="field-header">
            <span class="field-title">{{ t('pages.hashGenerator.fieldInput') }}</span>
            <span class="field-actions">
              <el-button size="small" text :icon="DocumentCopy" @click="pasteTo('input')">{{ t('pages.hashGenerator.paste') }}</el-button>
              <el-button
                v-if="compareMode"
                size="small"
                text
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="openFileForBytes"
              >
                {{ t('pages.hashGenerator.openFileBytes') }}
              </el-button>
              <el-button
                v-else
                size="small"
                text
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="openFileTo('input')"
              >
                {{ t('pages.hashGenerator.openFile') }}
              </el-button>
            </span>
          </div>
          <el-input
            v-model="input"
            type="textarea"
            :rows="6"
            :placeholder="
              compareMode
                ? t('pages.hashGenerator.placeholderCompare')
                : t('pages.hashGenerator.placeholderInput')
            "
          />
        </div>
        <div v-if="isHmac && !compareMode" class="field">
          <div class="field-header">
            <span class="field-title">{{ t('pages.hashGenerator.hmacSecretKey') }}</span>
            <span class="field-actions">
              <el-button size="small" text :icon="DocumentCopy" @click="pasteTo('secretKey')">{{ t('pages.hashGenerator.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFileTo('secretKey')">
                {{ t('pages.hashGenerator.openFile') }}
              </el-button>
            </span>
          </div>
          <el-input v-model="secretKey" type="textarea" :rows="6" :placeholder="t('pages.hashGenerator.hmacSecretKey')" />
        </div>
      </div>
    </el-card>

    <!-- ============ 快速模式 ============ -->
    <el-card v-if="!compareMode" shadow="never">
      <div v-for="alg in ALGORITHMS" :key="alg.key" class="result-row">
        <span class="alg-label">{{ alg.label }}</span>
        <el-input :model-value="result[alg.key]" readonly class="alg-value" />
        <el-button size="small" :icon="CopyDocument" @click="copy(result[alg.key])">{{ t('pages.hashGenerator.copy') }}</el-button>
      </div>
    </el-card>

    <!-- ============ 对比表模式 ============ -->
    <template v-else>
      <el-card shadow="never" class="compare-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.hashGenerator.compareTable') }}</span>
            <span class="card-actions">
              <el-tag v-if="hashSource" size="small" effect="plain">{{ hashSource }}</el-tag>
              <el-tag v-if="byteResult" size="small" effect="plain">
                {{ formatSize(byteResult.size) }} · {{ t('pages.hashGenerator.elapsed', { ms: byteResult.elapsed }) }}
              </el-tag>
              <el-button
                size="small"
                text
                :disabled="!byteRows.length"
                @click="copy(byteRows.map((r) => `${r.label}: ${r.value}`).join('\n'))"
              >
                {{ t('pages.hashGenerator.copyAll') }}
              </el-button>
            </span>
          </div>
        </template>

        <el-empty v-if="!byteRows.length" :description="t('pages.hashGenerator.emptyCompare')" :image-size="72" />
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
            <span class="card-title">{{ t('pages.hashGenerator.verify') }}</span>
            <span class="card-actions">
              <el-tag v-if="allMatched" type="success" effect="plain" size="small">{{ t('pages.hashGenerator.allMatched') }}</el-tag>
              <el-tag
                v-else-if="checkRows.length"
                type="danger"
                effect="plain"
                size="small"
              >
                {{ t('pages.hashGenerator.mismatchCount', { count: checkRows.filter((r) => !r.matched).length }) }}
              </el-tag>
              <el-button size="small" text :icon="Delete" @click="expectedHashes = ''">{{ t('pages.hashGenerator.clear') }}</el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="expectedHashes"
          type="textarea"
          class="mono"
          :rows="4"
          resize="none"
          :placeholder="t('pages.hashGenerator.verifyPlaceholder')"
        />
        <div v-if="checkRows.length" class="check-list">
          <div v-for="(row, index) in checkRows" :key="index" class="check-row">
            <el-tag size="small" :type="row.matched ? 'success' : 'danger'" effect="plain">
              {{ row.matched ? t('pages.hashGenerator.matched') : t('pages.hashGenerator.notMatched') }}
            </el-tag>
            <span class="check-alg mono">{{ row.algorithm.toUpperCase() }}</span>
            <span class="check-value mono">{{ row.expected }}</span>
          </div>
        </div>
        <div class="hint">
          {{ t('pages.hashGenerator.verifyHint') }}
        </div>
      </el-card>
    </template>
        </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.hashGenerator.tabTotp')" name="totp" lazy>
        <TotpPanel />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.alg-value {
  flex: 1;
}

.alg-value :deep(input) {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.row-len {
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
}

.check-alg {
  color: var(--el-text-color-primary);
}

.check-value {
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.mono,
.mono :deep(.el-textarea__inner) {
  font-family: Consolas, monospace;
}
</style>
