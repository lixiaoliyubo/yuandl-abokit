<script setup lang="ts">
import { ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { computeAllHashes, type HashResult } from '@/utils/hash'

/**
 * 哈希生成器
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Utility/HashGeneratorPage`（XAML + VM 320 行）。
 * 输入即计算（对齐旧版 QueueHashCalculation）。
 *
 * 本轮（#155）补齐旧页的 4 个按钮：「粘贴」「打开文件」在「输入」与「密钥」两框**各一组**，
 * 分别写回各自字段（对应旧 `CommandParameter="Input"` / `"SecretKey"`）。
 * 密钥区那一组只在 HMAC 模式下出现 —— 与旧版密钥区默认 `Collapsed`、
 * 由 `IsUsingHmacToggleSwitch_Checked` 控制可见性的行为一致。
 */

const nativeBridgeAvailable = isDomainAvailable('native')
const fileBridgeAvailable = isDomainAvailable('file')

/** 可写入的两个目标字段（对齐旧版按 tag 分发）。 */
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

/** 旧版 OpenFileDialog 的过滤器（顺序与文案照抄）。 */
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
 * 打开文件：转录旧 `OnOpenFileButton`（选文件 → 读全文 → 写回对应字段）。
 * 编码沿用既有 `file.readText`（UTF-8 + BOM 自动识别），与旧版 `File.ReadAllText` 默认行为一致。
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
</script>

<template>
  <div class="hash-generator">
    <el-card shadow="never">
      <div class="options">
        <el-checkbox v-model="isHmac">HMAC 模式</el-checkbox>
        <el-radio-group v-model="outputType">
          <el-radio-button value="Hex">Hex</el-radio-button>
          <el-radio-button value="Base64">Base64</el-radio-button>
        </el-radio-group>
        <el-checkbox v-model="isUppercase">大写</el-checkbox>
      </div>
      <div class="io">
        <div class="field">
          <div class="field-header">
            <span class="field-title">输入</span>
            <span class="field-actions">
              <el-button size="small" text @click="pasteTo('input')">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFileTo('input')">
                打开文件
              </el-button>
            </span>
          </div>
          <el-input v-model="input" type="textarea" :rows="6" placeholder="输入要计算哈希的文本" />
        </div>
        <div v-if="isHmac" class="field">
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

    <el-card shadow="never">
      <div v-for="alg in ALGORITHMS" :key="alg.key" class="result-row">
        <span class="alg-label">{{ alg.label }}</span>
        <el-input :model-value="result[alg.key]" readonly class="alg-value" />
        <el-button size="small" @click="copy(result[alg.key])">复制</el-button>
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.hash-generator {
  display: flex;
  flex-direction: column;
  gap: 12px;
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
</style>
