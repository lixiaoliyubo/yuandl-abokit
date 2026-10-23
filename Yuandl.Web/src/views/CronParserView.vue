<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { parseCron } from '@/utils/cronExpression'
import CronBuilderPanel from '@/components/cron/CronBuilderPanel.vue'
defineOptions({ name: "encoding-cron" });

/**
 * Cron 表达式解析（两 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 反解（原能力）：中文描述 + 下 N 次执行时间。
 * Tab 2 构建（CronBuilderPanel）：点选字段正向生成表达式 + 预览。
 */

const activeTab = ref('parse')

const INCLUDE_SECONDS_EXAMPLE = '* * * * * *'
const LIMIT_OPTIONS = ['5', '10', '25', '50', '100'] as const

/**
 * 常用表达式速查。
 *
 * 每一条都在**当前模式**下可直接用：6 段（含秒）与 5 段（标准）分开维护，
 * 不能靠"自动补 0"糊过去 —— 补错位置会把"每天 9 点"变成"每秒"。
 */
interface CronPreset {
  label: string
  /** 6 段写法（含秒） */
  withSeconds: string
  /** 5 段写法（标准） */
  withoutSeconds: string
  hint: string
}

const CRON_PRESETS: readonly CronPreset[] = [
  { label: '每分钟', withSeconds: '0 * * * * *', withoutSeconds: '* * * * *', hint: '整分执行' },
  { label: '每 5 分钟', withSeconds: '0 */5 * * * *', withoutSeconds: '*/5 * * * *', hint: '0/5/10…分' },
  { label: '每小时整点', withSeconds: '0 0 * * * *', withoutSeconds: '0 * * * *', hint: '每小时第 0 分' },
  { label: '每天 0 点', withSeconds: '0 0 0 * * *', withoutSeconds: '0 0 * * *', hint: '凌晨零点' },
  { label: '每天 9 点', withSeconds: '0 0 9 * * *', withoutSeconds: '0 9 * * *', hint: '上班时间' },
  { label: '每天 9:30', withSeconds: '0 30 9 * * *', withoutSeconds: '30 9 * * *', hint: '半小时偏移' },
  { label: '工作日 9 点', withSeconds: '0 0 9 * * MON-FRI', withoutSeconds: '0 9 * * MON-FRI', hint: '周一至周五' },
  { label: '每周一 8 点', withSeconds: '0 0 8 * * MON', withoutSeconds: '0 8 * * MON', hint: '周报 / 周会' },
  { label: '每月 1 号 0 点', withSeconds: '0 0 0 1 * *', withoutSeconds: '0 0 1 * *', hint: '月初结算' },
  { label: '每季度首日', withSeconds: '0 0 0 1 1,4,7,10 *', withoutSeconds: '0 0 1 1,4,7,10 *', hint: '1/4/7/10 月 1 号' },
  { label: '每年 1 月 1 日', withSeconds: '0 0 0 1 1 *', withoutSeconds: '0 0 1 1 *', hint: '跨年任务' },
]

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
/** 格式串无效时给用户一个显式标记 */
const isOutputFormatInvalid = computed(() => error.value === '输出日期时间格式无效')

function run(): void {
  // 表达式为空时**保留上一次结果**，不做任何清理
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

/** 点速查项：按当前「含秒 / 标准」模式填对应写法 */
function applyPreset(preset: CronPreset): void {
  cronExpression.value = includeSeconds.value ? preset.withSeconds : preset.withoutSeconds
}
</script>

<template>
  <div class="cron-parser">
    <el-tabs v-model="activeTab">
      <el-tab-pane label="解析" name="parse">
        <div class="tab-body">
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
      <div class="presets">
        <span class="presets-label">常用：</span>
        <el-button
          v-for="preset in CRON_PRESETS"
          :key="preset.label"
          size="small"
          text
          :title="`${preset.hint} · ${includeSeconds ? preset.withSeconds : preset.withoutSeconds}`"
          @click="applyPreset(preset)"
        >
          {{ preset.label }}
        </el-button>
      </div>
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
      </el-tab-pane>

      <el-tab-pane label="构建" name="build" lazy>
        <CronBuilderPanel />
      </el-tab-pane>
    </el-tabs>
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

.tab-body {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding-top: 4px;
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

/* 常用表达式速查：紧跟在输入框下方，一行内自动换行 */
.presets {
  display: flex;
  align-items: center;
  gap: 2px;
  flex-wrap: wrap;
  margin-top: 6px;
}

.presets-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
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
