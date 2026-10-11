<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { parseCron } from '@/utils/cronExpression'

/**
 * Cron 表达式解析
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Encoding/CronParserToolPage`（XAML 178 + VM 217 行）。
 *
 * 选项与旧版一致：**含秒模式**（默认开）、**输出条数**（5/10/25/50/100，默认 5）、
 * **输出日期时间格式**（默认 `yyyy-MM-dd ddd HH:mm:ss`）。默认表达式 `* * * * * *`。
 *
 * **输入即解析**（与旧版一致）——`表达式`/`含秒`/`条数`/`格式` 任一变化都会重算。
 * 表达式清空时**保留上一次结果**（旧版 VM 就是这么 early-return 的）。
 *
 * 与旧版的一处 UI 差异：旧版每次失败都弹一个 Toast（边打字边弹，很吵），
 * 这里改为**内联提示条**。文案本身按旧版行为区分了原因（旧版把所有失败都报成
 * "输出日期时间格式无效"，见 `utils/cronExpression.ts` 头注释）。
 */

const INCLUDE_SECONDS_EXAMPLE = '* * * * * *'
const LIMIT_OPTIONS = ['5', '10', '25', '50', '100'] as const

const cronExpression = ref(INCLUDE_SECONDS_EXAMPLE)
const includeSeconds = ref(true)
const outputLimit = ref<string>('5')
const dateFormat = ref('yyyy-MM-dd ddd HH:mm:ss')

const description = ref('')
const output = ref('')
const error = ref('')

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasExpression = computed(() => cronExpression.value.length > 0)
const hasDescription = computed(() => description.value.length > 0)
const hasOutput = computed(() => output.value.length > 0)
/** 旧版的 `IsOutputFormatInvalid`：格式串无效时给用户一个显式标记 */
const isOutputFormatInvalid = computed(() => error.value === '输出日期时间格式无效')

function run(): void {
  // 与旧版一致：表达式为空时**保留上一次结果**，不做任何清理
  if (!hasExpression.value) {
    return
  }

  const limit = Number.parseInt(outputLimit.value, 10) || 5
  const result = parseCron(
    cronExpression.value,
    dateFormat.value,
    includeSeconds.value,
    limit,
  )

  description.value = result.description
  output.value = result.schedule
  error.value = result.ok ? '' : result.error
}

watch([cronExpression, includeSeconds, outputLimit, dateFormat], run, { immediate: true })

async function copyText(text: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function pasteExpression(): Promise<void> {
  try {
    cronExpression.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function clearExpression(): void {
  cronExpression.value = ''
  description.value = ''
  output.value = ''
  error.value = ''
}
</script>

<template>
  <div class="cron-parser">
    <el-card shadow="never" class="options">
      <div class="option-grid">
        <div class="option-item">
          <span class="option-label">Cron 模式</span>
          <el-switch
            v-model="includeSeconds"
            active-text="包括秒数（6 段）"
            inactive-text="标准模式（5 段）"
            inline-prompt
          />
        </div>

        <div class="option-item">
          <span class="option-label">下一个预定日期</span>
          <el-select v-model="outputLimit" class="w-100" placeholder="输出条数">
            <el-option v-for="item in LIMIT_OPTIONS" :key="item" :label="item" :value="item" />
          </el-select>
        </div>

        <div class="option-item grow">
          <span class="option-label">输出格式</span>
          <el-input v-model="dateFormat" class="format-input" placeholder="yyyy-MM-dd ddd HH:mm:ss" />
        </div>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="error"
      type="warning"
      :closable="false"
      show-icon
      :title="isOutputFormatInvalid ? '输出日期时间格式无效' : '无法解析该 Cron 表达式'"
      :description="error"
    />

    <el-card shadow="never" class="block">
      <template #header>
        <div class="block-header">
          <span class="block-title">要解析的 Cron 表达式</span>
          <span class="block-actions">
            <el-button size="small" text @click="pasteExpression">粘贴</el-button>
            <el-button size="small" text :disabled="!cronExpression" @click="clearExpression">
              清空
            </el-button>
          </span>
        </div>
      </template>
      <el-input
        v-model="cronExpression"
        class="mono"
        placeholder="例如：0 0 9 * * MON-FRI"
        spellcheck="false"
      />
    </el-card>

    <el-card shadow="never" class="block">
      <template #header>
        <div class="block-header">
          <span class="block-title">描述</span>
          <el-button size="small" text :disabled="!hasDescription" @click="copyText(description)">
            复制
          </el-button>
        </div>
      </template>
      <el-input
        class="mono"
        type="textarea"
        resize="none"
        readonly
        :rows="2"
        :model-value="description"
        placeholder="人类可读的描述"
      />
    </el-card>

    <el-card shadow="never" class="block grow">
      <template #header>
        <div class="block-header">
          <span class="block-title">下一个预定日期</span>
          <span class="block-actions">
            <el-tag v-if="hasOutput" size="small" effect="plain">
              {{ output.split('\r\n').length }} 条
            </el-tag>
            <el-button size="small" text :disabled="!hasOutput" @click="copyText(output)">复制</el-button>
          </span>
        </div>
      </template>
      <el-input
        class="mono grow-input"
        type="textarea"
        resize="none"
        readonly
        :model-value="output"
        placeholder="接下来的执行时间"
      />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.cron-parser {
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

.option-grid {
  display: flex;
  align-items: center;
  gap: 20px;
  flex-wrap: wrap;
}

.option-item {
  display: flex;
  align-items: center;
  gap: 8px;

  &.grow {
    flex: 1;
    min-width: 240px;
  }
}

.option-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
  white-space: nowrap;
}

.w-100 {
  width: 100px;
}

.format-input {
  flex: 1;
  min-width: 200px;
}

.error {
  flex-shrink: 0;
}

.block {
  flex-shrink: 0;

  &.grow {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
      display: flex;
      flex-direction: column;
    }
  }
}

.block-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.block-title {
  font-weight: 600;
}

.block-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.mono {
  :deep(.el-input__inner),
  :deep(.el-textarea__inner) {
    font-family: var(--el-font-family-mono, monospace);
    font-size: 13px;
  }
}

.grow-input {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
    line-height: 1.7;
  }
}
</style>
