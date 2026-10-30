<script setup lang="ts">
/**
 * AI 正则生成（P0，方案 §5.3）。
 *
 * 输入：一句需求 + 可选示例文本。
 * 输出：正则（含 flags）、逐段解释、应匹配 / 不应匹配的用例。
 *
 * 🔴 **本页直接验用例**：把模型给的 cases 用 `new RegExp` 跑一遍，与 `shouldMatch` 对比，
 * 不一致就标红 —— 模型自述"能匹配"不算数，得真跑一遍。编译失败时不臆造结论，只提示去测试页手工调。
 */
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import AiPanel from '@/components/ai/AiPanel.vue'
import { useAiModel, useAiTask } from '@/composables/useAiTask'
import { normalizeRegex } from '@/utils/aiFormatters'
import { CopyDocument, Delete, FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'ai-regex' })

const { t } = useI18n()
const router = useRouter()

/** 需求描述 */
const requirement = ref('')
/** 示例文本（可选） */
const sample = ref('')

const { running, raw, elapsedMs, truncated, errorCode, errorDetail, run, stop, reset } = useAiTask()
const { platform, model } = useAiModel()

/** 结构化结果；生成中不解析（半截 JSON 必然失败） */
const parsed = computed(() => (running.value ? null : normalizeRegex(raw.value)))

/** 正则主体与标志位 */
const pattern = computed(() => parsed.value?.value.pattern ?? '')
const flags = computed(() => parsed.value?.value.flags ?? '')

/** 编译结果：`re` 为空且 `error` 为真表示正则非法 */
const compiled = computed<{ re: RegExp | null; error: boolean }>(() => {
  if (!pattern.value) return { re: null, error: false }
  try {
    return { re: new RegExp(pattern.value, flags.value), error: false }
  } catch {
    return { re: null, error: true }
  }
})

/** 用例表：附带"实际结果"与是否与期望一致 */
const caseRows = computed(() =>
  (parsed.value?.value.cases ?? []).map((item) => {
    let actual: boolean | null = null
    if (compiled.value.re) {
      // 带 g 标志的 RegExp 有 lastIndex 状态，逐条测试前必须归零
      compiled.value.re.lastIndex = 0
      actual = compiled.value.re.test(item.input)
    }
    return { ...item, actual, pass: actual === null ? null : actual === item.shouldMatch }
  }),
)

/** 结果区状态文字 */
const meta = computed(() => {
  if (!parsed.value) return ''
  const parts: string[] = []
  if (elapsedMs.value > 0) {
    parts.push(t('pages.aiPanel.metaElapsed', { sec: (elapsedMs.value / 1000).toFixed(1) }))
  }
  if (truncated.value) parts.push(t('pages.aiPanel.metaTruncated'))
  return parts.join(' · ')
})

/** 能否发起 */
const canRun = computed(() => requirement.value.trim().length > 0 && model.value.length > 0)

/**
 * 发起生成。
 */
async function runTask(): Promise<void> {
  await run({
    tool: 'regex',
    platform: platform.value,
    model: model.value,
    text: requirement.value,
    context: sample.value,
  })
}

/**
 * 复制正则（带分隔符，可直接粘进代码）。
 * @param text 待复制内容
 */
async function copyPattern(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.aiPanel.copied'))
}

/**
 * 清空输入并复位结果。
 */
function clear(): void {
  requirement.value = ''
  sample.value = ''
  reset()
}

/**
 * 到「正则表达式」页手工调试（本页不做替换 / 分组详情等高级测试）。
 */
function openTester(): void {
  void router.push('/string/regex')
}
</script>

<template>
  <div class="page">
    <AiPanel
      :title="t('pages.aiRegex.title')"
      :subtitle="t('pages.aiRegex.subtitle')"
      :running="running"
      :can-run="canRun"
      :raw="raw"
      :structured="!!parsed?.structured"
      :error-code="errorCode"
      :error-detail="errorDetail"
      :meta="meta"
      :empty-hint="t('pages.aiRegex.subtitle')"
      @run="runTask"
      @stop="stop"
    >
      <el-card shadow="never" class="panel">
        <template #header>
          <div class="bar">
            <span class="panel-title">{{ t('pages.aiRegex.requirementLabel') }}</span>
            <el-button size="small" text :icon="Delete" @click="clear">{{ t('pages.aiPanel.clear') }}</el-button>
          </div>
        </template>

        <el-input
          v-model="requirement"
          type="textarea"
          :rows="4"
          resize="none"
          :placeholder="t('pages.aiRegex.requirementPlaceholder')"
        />

        <div class="sample-head">{{ t('pages.aiRegex.sampleLabel') }}</div>
        <el-input
          v-model="sample"
          type="textarea"
          :rows="4"
          resize="none"
          :placeholder="t('pages.aiRegex.samplePlaceholder')"
        />
      </el-card>

      <template #result>
        <div class="result">
          <div v-if="!pattern" class="muted">{{ t('pages.aiRegex.noPattern') }}</div>

          <template v-else>
            <div class="pattern-block">
              <div class="pattern-head">
                <span>{{ t('pages.aiRegex.patternLabel') }}</span>
                <div class="pattern-actions">
                  <el-tag v-if="parsed?.value.flavor" size="small" effect="plain">
                    {{ parsed.value.flavor }}
                  </el-tag>
                  <el-tag v-if="flags" size="small" effect="plain">{{ t('pages.aiRegex.flagsLabel') }}: {{ flags }}</el-tag>
                  <el-button size="small" text type="primary" :icon="CopyDocument" @click="copyPattern(`/${pattern}/${flags}`)">
                    {{ t('pages.aiRegex.copyPattern') }}
                  </el-button>
                  <el-button size="small" text :icon="FolderOpened" @click="openTester">{{ t('pages.aiRegex.openTester') }}</el-button>
                </div>
              </div>
              <pre class="pattern">/{{ pattern }}/{{ flags }}</pre>
            </div>

            <el-alert v-if="compiled.error" type="warning" :title="t('pages.aiRegex.invalidPattern')" :closable="false" show-icon />

            <div v-if="parsed?.value.explanation.length" class="block">
              <div class="block-title">{{ t('pages.aiRegex.explanationTitle') }}</div>
              <el-table :data="parsed.value.explanation" size="small" border class="table">
                <el-table-column prop="part" :label="t('pages.aiRegex.partCol')" width="200">
                  <template #default="{ row }">
                    <code class="mono">{{ row.part }}</code>
                  </template>
                </el-table-column>
                <el-table-column prop="meaning" :label="t('pages.aiRegex.meaningCol')" />
              </el-table>
            </div>

            <div v-if="caseRows.length" class="block">
              <div class="block-title">{{ t('pages.aiRegex.casesTitle') }}</div>
              <el-table :data="caseRows" size="small" border class="table">
                <el-table-column :label="t('pages.aiRegex.caseInput')" min-width="200">
                  <template #default="{ row }">
                    <code class="mono">{{ row.input }}</code>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.aiRegex.caseExpect')" width="110" align="center">
                  <template #default="{ row }">
                    {{ row.shouldMatch ? t('pages.aiRegex.caseMatch') : t('pages.aiRegex.caseNoMatch') }}
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.aiRegex.caseActual')" width="110" align="center">
                  <template #default="{ row }">
                    <span v-if="row.actual === null">—</span>
                    <span v-else>{{ row.actual ? t('pages.aiRegex.caseMatch') : t('pages.aiRegex.caseNoMatch') }}</span>
                  </template>
                </el-table-column>
                <el-table-column :label="t('pages.aiRegex.casePass')" width="100" align="center">
                  <template #default="{ row }">
                    <el-tag v-if="row.pass === true" type="success" size="small" effect="light">
                      {{ t('pages.aiRegex.casePass') }}
                    </el-tag>
                    <el-tag v-else-if="row.pass === false" type="danger" size="small" effect="light">
                      {{ t('pages.aiRegex.caseFail') }}
                    </el-tag>
                    <span v-else>—</span>
                  </template>
                </el-table-column>
                <el-table-column prop="note" min-width="160" />
              </el-table>
            </div>

            <div v-if="parsed?.value.caveats.length" class="block">
              <div class="block-title">{{ t('pages.aiRegex.caveatsTitle') }}</div>
              <ul class="tail-list">
                <li v-for="(item, index) in parsed.value.caveats" :key="index">{{ item }}</li>
              </ul>
            </div>
          </template>
        </div>
      </template>
    </AiPanel>
  </div>
</template>

<style scoped lang="scss">
.page {
  height: 100%;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.panel {
  min-height: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.panel-title {
  font-weight: 600;
}

.sample-head {
  margin: var(--yd-space-3) 0 var(--yd-space-2);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.result {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-3);
}

.muted {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}

.pattern-block {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
  background: var(--el-bg-color);
}

.pattern-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: var(--yd-space-2);
  padding: 4px var(--yd-space-3);
  background: var(--el-fill-color-light);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.pattern-actions {
  display: flex;
  align-items: center;
  gap: var(--yd-space-2);
}

.pattern {
  margin: 0;
  padding: var(--yd-space-3);
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-sm);
  line-height: 1.6;
  white-space: pre-wrap;
  word-break: break-all;
  color: var(--el-text-color-primary);
}

.block {
  display: flex;
  flex-direction: column;
  gap: var(--yd-space-2);
}

.block-title {
  font-size: var(--yd-font-sm);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.table {
  width: 100%;
}

.mono {
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
}

.tail-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-sm);
  line-height: 1.7;
  color: var(--el-text-color-regular);
}
</style>
