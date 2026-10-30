<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { parseCron, type CronErrorCode, type CronLocale } from '@/utils/cronExpression'
import { cronErrorMessage } from '@/components/cron/cronMessages'
import CronBuilderPanel from '@/components/cron/CronBuilderPanel.vue'
import { CopyDocument, Delete, DocumentCopy } from '@element-plus/icons-vue'
defineOptions({ name: "encoding-cron" });

/**
 * Cron 表达式解析（两 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 反解（原能力）：中文描述 + 下 N 次执行时间。
 * Tab 2 构建（CronBuilderPanel）：点选字段正向生成表达式 + 预览。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，
 *    词条在 `locales/pages/cronParser.ts` 的 `cronParser` 命名空间下。
 */

const { t, locale } = useI18n()

const activeTab = ref('parse')

const INCLUDE_SECONDS_EXAMPLE = '* * * * * *'
const LIMIT_OPTIONS = ['5', '10', '25', '50', '100'] as const

/**
 * 常用表达式速查。
 *
 * 每一条都在**当前模式**下可直接用：6 段（含秒）与 5 段（标准）分开维护，
 * 不能靠"自动补 0"糊过去 —— 补错位置会把"每天 9 点"变成"每秒"。
 *
 * 🔴 名称与提示是界面文案，存**词条 key**（`labelKey` / `hintKey`），视图里用 `t()` 取值。
 */
interface CronPreset {
  labelKey: string
  /** 6 段写法（含秒） */
  withSeconds: string
  /** 5 段写法（标准） */
  withoutSeconds: string
  hintKey: string
}

const CRON_PRESETS: readonly CronPreset[] = [
  { labelKey: 'pages.cronParser.presetEveryMinute', withSeconds: '0 * * * * *', withoutSeconds: '* * * * *', hintKey: 'pages.cronParser.presetEveryMinuteHint' },
  { labelKey: 'pages.cronParser.presetEvery5Minutes', withSeconds: '0 */5 * * * *', withoutSeconds: '*/5 * * * *', hintKey: 'pages.cronParser.presetEvery5MinutesHint' },
  { labelKey: 'pages.cronParser.presetHourly', withSeconds: '0 0 * * * *', withoutSeconds: '0 * * * *', hintKey: 'pages.cronParser.presetHourlyHint' },
  { labelKey: 'pages.cronParser.presetDailyMidnight', withSeconds: '0 0 0 * * *', withoutSeconds: '0 0 * * *', hintKey: 'pages.cronParser.presetDailyMidnightHint' },
  { labelKey: 'pages.cronParser.presetDaily9', withSeconds: '0 0 9 * * *', withoutSeconds: '0 9 * * *', hintKey: 'pages.cronParser.presetDaily9Hint' },
  { labelKey: 'pages.cronParser.presetDaily930', withSeconds: '0 30 9 * * *', withoutSeconds: '30 9 * * *', hintKey: 'pages.cronParser.presetDaily930Hint' },
  { labelKey: 'pages.cronParser.presetWeekdays9', withSeconds: '0 0 9 * * MON-FRI', withoutSeconds: '0 9 * * MON-FRI', hintKey: 'pages.cronParser.presetWeekdays9Hint' },
  { labelKey: 'pages.cronParser.presetMonday8', withSeconds: '0 0 8 * * MON', withoutSeconds: '0 8 * * MON', hintKey: 'pages.cronParser.presetMonday8Hint' },
  { labelKey: 'pages.cronParser.presetMonthly1', withSeconds: '0 0 0 1 * *', withoutSeconds: '0 0 1 * *', hintKey: 'pages.cronParser.presetMonthly1Hint' },
  { labelKey: 'pages.cronParser.presetQuarterly', withSeconds: '0 0 0 1 1,4,7,10 *', withoutSeconds: '0 0 1 1,4,7,10 *', hintKey: 'pages.cronParser.presetQuarterlyHint' },
  { labelKey: 'pages.cronParser.presetYearlyJan1', withSeconds: '0 0 0 1 1 *', withoutSeconds: '0 0 1 1 *', hintKey: 'pages.cronParser.presetYearlyJan1Hint' },
]

const cronExpression = ref(INCLUDE_SECONDS_EXAMPLE)
const includeSeconds = ref(true)
const outputLimit = ref<string>('5')
const dateFormat = ref('yyyy-MM-dd ddd HH:mm:ss')

const description = ref('')
const output = ref('')
const error = ref('')
/** 失败分类（决定标题用哪句词条）；成功时为 null */
const errorCode = ref<CronErrorCode | null>(null)

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasExpression = computed(() => cronExpression.value.length > 0)
const hasDescription = computed(() => description.value.length > 0)
const hasOutput = computed(() => output.value.length > 0)
/** 格式串无效时给用户一个显式标记 */
const isOutputFormatInvalid = computed(() => errorCode.value === 'invalidDateFormat')
const errorTitle = computed(() =>
  isOutputFormatInvalid.value
    ? t('pages.cronParser.errInvalidFormat')
    : t('pages.cronParser.errUnparsableTitle'),
)

/**
 * 工具层要的语言。
 *
 * 🔴 `locale` 是响应式的 —— 切语言会重新解析（描述与日期都跟着换语言）。
 *    工具层不读全局语言，所以这里把值显式传下去。
 */
const cronLocale = computed<CronLocale>(() => (locale.value === 'en-US' ? 'en-US' : 'zh-CN'))

/** 运行目标。 */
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
    new Date(),
    cronLocale.value,
  )

  description.value = result.description
  output.value = result.schedule
  errorCode.value = result.ok ? null : result.errorCode
  error.value = result.ok ? '' : cronErrorMessage(result, t)
}

// 🔴 依赖里带上 `locale`：切语言后描述与日期要按新语言重算
watch([cronExpression, includeSeconds, outputLimit, dateFormat, locale], run, { immediate: true })

/** 复制文本。 */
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
    ElMessage.success(t('pages.cronParser.copied'))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.cronParser.copyFailed', {
        msg: formatHostError(cause),
      }),
    )
  }
}

/** 粘贴表达式。 */
async function pasteExpression(): Promise<void> {
  try {
    cronExpression.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.cronParser.pasteFailed', {
        msg: formatHostError(cause),
      }),
    )
  }
}

/** 清空表达式。 */
function clearExpression(): void {
  cronExpression.value = ''
  description.value = ''
  output.value = ''
  error.value = ''
  errorCode.value = null
}

/** 点速查项：按当前「含秒 / 标准」模式填对应写法 */
function applyPreset(preset: CronPreset): void {
  cronExpression.value = includeSeconds.value ? preset.withSeconds : preset.withoutSeconds
}
</script>

<template>
  <div class="cron-parser">
    <el-tabs v-model="activeTab">
      <el-tab-pane :label="t('pages.cronParser.tabParse')" name="parse">
        <div class="tab-body">
    <el-card shadow="never" class="options">
      <div class="option-grid">
        <div class="option-item">
          <span class="option-label">{{ t('pages.cronParser.cronModeLabel') }}</span>
          <el-switch
            v-model="includeSeconds"
            :active-text="t('pages.cronParser.withSeconds')"
            :inactive-text="t('pages.cronParser.standardMode')"
            inline-prompt
          />
        </div>

        <div class="option-item">
          <span class="option-label">{{ t('pages.cronParser.nextDateLabel') }}</span>
          <el-select
            v-model="outputLimit"
            class="w-100"
            :placeholder="t('pages.cronParser.limitPlaceholder')"
          >
            <el-option v-for="item in LIMIT_OPTIONS" :key="item" :label="item" :value="item" />
          </el-select>
        </div>

        <div class="option-item grow">
          <span class="option-label">{{ t('pages.cronParser.formatLabel') }}</span>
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
      :title="errorTitle"
      :description="error"
    />

    <el-card shadow="never" class="block">
      <template #header>
        <div class="block-header">
          <span class="block-title">{{ t('pages.cronParser.expressionTitle') }}</span>
          <span class="block-actions">
            <el-button size="small" text :icon="DocumentCopy" @click="pasteExpression">{{ t('pages.cronParser.paste') }}</el-button>
            <el-button size="small" text :disabled="!cronExpression" :icon="Delete" @click="clearExpression">
              {{ t('pages.cronParser.clear') }}
            </el-button>
          </span>
        </div>
      </template>
      <el-input
        v-model="cronExpression"
        class="mono"
        :placeholder="t('pages.cronParser.expressionPlaceholder')"
        spellcheck="false"
      />
      <div class="presets">
        <span class="presets-label">{{ t('pages.cronParser.presetsLabel') }}</span>
        <el-button
          v-for="preset in CRON_PRESETS"
          :key="preset.labelKey"
          size="small"
          text
          :title="`${t(preset.hintKey)} · ${includeSeconds ? preset.withSeconds : preset.withoutSeconds}`"
          @click="applyPreset(preset)"
        >
          {{ t(preset.labelKey) }}
        </el-button>
      </div>
    </el-card>

    <el-card shadow="never" class="block">
      <template #header>
        <div class="block-header">
          <span class="block-title">{{ t('pages.cronParser.descriptionTitle') }}</span>
          <el-button size="small" text :disabled="!hasDescription" :icon="CopyDocument" @click="copyText(description)">
            {{ t('pages.cronParser.copy') }}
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
        :placeholder="t('pages.cronParser.descriptionPlaceholder')"
      />
    </el-card>

    <el-card shadow="never" class="block grow">
      <template #header>
        <div class="block-header">
          <span class="block-title">{{ t('pages.cronParser.nextDateLabel') }}</span>
          <span class="block-actions">
            <el-tag v-if="hasOutput" size="small" effect="plain">
              {{ t('pages.cronParser.countUnit', { count: output.split('\r\n').length }) }}
            </el-tag>
            <el-button size="small" text :disabled="!hasOutput" :icon="CopyDocument" @click="copyText(output)">
              {{ t('pages.cronParser.copy') }}
            </el-button>
          </span>
        </div>
      </template>
      <el-input
        class="mono grow-input"
        type="textarea"
        resize="none"
        readonly
        :model-value="output"
        :placeholder="t('pages.cronParser.schedulePlaceholder')"
      />
    </el-card>
        </div>
      </el-tab-pane>

      <el-tab-pane :label="t('pages.cronParser.tabBuild')" name="build" lazy>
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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
    font-size: var(--yd-font-xs);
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
