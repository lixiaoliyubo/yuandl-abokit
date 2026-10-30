<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { ENCODINGS } from '@/utils/encoding'
import {
  DEMO_BATCH,
  detectTextEncoding,
  splitBatch,
  summarizeBatch,
  type DetectResult,
} from '@/utils/encodingDetect'
import { CopyDocument, Delete, Document, DocumentCopy, FolderOpened } from '@element-plus/icons-vue'
defineOptions({ name: "encoding-detect" });

/**
 * 文本编码批量探测
 * ----------------------------------------------------------------------------
 * 一次丢进来一批文本（一行一段 / 空行分段 / 逗号分隔），逐段判「最可能是什么编码」，
 * 并给出**依据**（命中了哪些判据）与**还原建议**（乱码链诊断）。
 *
 * 与「编码识别与修复」的分工写在那边的文件头：那个是单条深化（选编码、看字节、手工试），
 * 本页是批量自动判，适合「一堆导出文件里哪些是 GBK」这种扫一遍的场景。
 *
 * 判定逻辑全在 `utils/encodingDetect.ts`，页面只负责收集、展示、应用还原。
 */

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const { t } = useI18n()

const input = ref('')
const separator = ref<'blank' | 'line' | 'comma'>('blank')
/** 只显示疑似乱码的行 */
const onlySuspicious = ref(false)

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label?: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.encodingDetect.copied', { label: label ?? t('pages.encodingDetect.contentLabel') }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.encodingDetect.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* 探测                                                                        */
/* -------------------------------------------------------------------------- */

const segments = computed(() => splitBatch(input.value, separator.value))

const results = computed<DetectResult[]>(() => segments.value.map((segment) => detectTextEncoding(segment)))

const summary = computed(() => summarizeBatch(results.value))

const visibleResults = computed(() =>
  onlySuspicious.value
    ? results.value.filter((item) => item.chain && item.chain.afterScore - item.chain.beforeScore > 0.15)
    : results.value,
)

const confidenceText = computed<Record<DetectResult['confidence'], string>>(() => ({
  high: t('pages.encodingDetect.confidenceLevels.high'),
  medium: t('pages.encodingDetect.confidenceLevels.medium'),
  low: t('pages.encodingDetect.confidenceLevels.low'),
}))

const confidenceType: Record<DetectResult['confidence'], 'success' | 'warning' | 'info'> = {
  high: 'success',
  medium: 'warning',
  low: 'info',
}

/** 每段的最佳还原文本（无乱码链时用最高分候选的解码结果） */
function bestText(result: DetectResult): string {
  if (result.chain && result.chain.afterScore - result.chain.beforeScore > 0.15) {
    return result.chain.fixed
  }
  return result.candidates[0]?.decoded ?? result.text
}

/** 把全部结果按「最佳还原」拼回去，分隔符沿用原来的分段方式 */
function restoredAll(): string {
  return visibleResults.value.map((item) => bestText(item)).join(separator.value === 'line' ? '\n' : '\n\n')
}

/* -------------------------------------------------------------------------- */
/* 输入动作                                                                     */
/* -------------------------------------------------------------------------- */

function loadDemo(): void {
  input.value = DEMO_BATCH
  separator.value = 'blank'
  onlySuspicious.value = false
  ElMessage.success(t('pages.encodingDetect.demoLoaded'))
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    let text = ''
    if (nativeBridgeAvailable.value) {
      const clip = await hostApi.native.readClipboardText()
      text = clip.text ?? ''
    } else {
      text = await navigator.clipboard.readText()
    }
    if (!text.trim()) {
      ElMessage.info(t('pages.encodingDetect.clipboardEmpty'))
      return
    }
    input.value = text
  } catch (cause: unknown) {
    ElMessage.error(t('pages.encodingDetect.readClipboardFailed', { msg: toMessage(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.encodingDetect.pickTitle'),
      filter: pickFilter.value,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const read = await hostApi.file.readText(picked.paths[0])
    input.value = read.text
    ElMessage.success(
      t('pages.encodingDetect.loadedFile', { path: picked.paths[0], encoding: read.encoding }),
    )
  } catch (cause: unknown) {
    ElMessage.error(t('pages.encodingDetect.openFailed', { msg: toMessage(cause) }))
  }
}

/**
 * 原生「打开文件」对话框的过滤器。
 *
 * 🔴 `|` 是 vue-i18n 的复数分隔符 —— 词条里不能出现裸竖线，
 *    所以拆成「描述 / 通配符」四条词条，这里用 `join('|')` 拼回去。
 */
const pickFilter = computed(() =>
  [
    t('pages.encodingDetect.pickFilterText'),
    t('pages.encodingDetect.pickFilterTextPattern'),
    t('pages.encodingDetect.pickFilterAll'),
    t('pages.encodingDetect.pickFilterAllPattern'),
  ].join('|'),
)

const dropLoad = computed<DropLoadOptions>(() => ({
  exts: ['.txt', '.csv', '.log', '.json', '.md', '.tsv'],
  onLoad: (content) => {
    input.value = content
  },
  hintKey: 'pages.encodingDetect.dropHint',
}))

/** 直接拿某段按指定编码再解一次（用于「其实这个才是对的」的人工判定） */
function decodedBy(result: DetectResult, encoding: string): string {
  const item = result.candidates.find((candidate) => candidate.encoding === encoding)
  return item?.decoded ?? ''
}

/** 对照：把某段在指定编码下的解码结果显示出来 */
const compareEncoding = ref('gbk')
const compareIndex = ref(0)

const compareTarget = computed(() => results.value[compareIndex.value] ?? null)
const compareText = computed(() =>
  compareTarget.value ? decodedBy(compareTarget.value, compareEncoding.value) : '',
)

</script>

<template>
  <div class="encoding-detect" v-drop-load="dropLoad">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <span class="bar-label">{{ t('pages.encodingDetect.sectionLabel') }}</span>
        <el-radio-group v-model="separator" size="small">
          <el-radio-button value="blank">{{ t('pages.encodingDetect.separatorBlank') }}</el-radio-button>
          <el-radio-button value="line">{{ t('pages.encodingDetect.separatorLine') }}</el-radio-button>
          <el-radio-button value="comma">{{ t('pages.encodingDetect.separatorComma') }}</el-radio-button>
        </el-radio-group>

        <el-checkbox v-model="onlySuspicious" size="small">{{ t('pages.encodingDetect.onlySuspicious') }}</el-checkbox>

        <div class="bar-actions">
          <el-button size="small" :icon="Document" @click="loadDemo">{{ t('pages.encodingDetect.demo') }}</el-button>
          <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.encodingDetect.paste') }}</el-button>
          <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">{{
            t('pages.encodingDetect.openFile')
          }}</el-button>
          <el-button
            size="small"
            :disabled="results.length === 0"
            :icon="CopyDocument"
            @click="copyText(restoredAll(), t('pages.encodingDetect.restoredAllLabel'))"
          >
            {{ t('pages.encodingDetect.copyAllRestored') }}
          </el-button>
          <el-button size="small" :disabled="!input" :icon="Delete" @click="input = ''">{{ t('pages.encodingDetect.clear') }}</el-button>
        </div>
      </div>

      <div class="hint">
        {{ t('pages.encodingDetect.hintBefore') }}<strong>{{ t('pages.encodingDetect.hintStrong') }}</strong>{{
          t('pages.encodingDetect.hintAfter')
        }}
      </div>
    </el-card>

    <div class="summary-bar" v-if="results.length > 0">
      <el-tag size="small" effect="plain">{{ t('pages.encodingDetect.totalSegments', { count: summary.total }) }}</el-tag>
      <el-tag v-for="item in summary.byEncoding" :key="item.encoding" size="small" effect="plain">
        {{ t('pages.encodingDetect.encodingCount', { label: item.label, count: item.count }) }}
      </el-tag>
      <el-tag v-if="summary.suspicious > 0" size="small" type="warning" effect="plain">
        {{ t('pages.encodingDetect.suspiciousCount', { count: summary.suspicious }) }}
      </el-tag>
    </div>

    <div class="panes">
      <el-card shadow="never" class="pane input-pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.encodingDetect.inputTitle') }}</span>
            <span class="pane-actions">
              <el-tag v-if="input" size="small" effect="plain">{{
                t('pages.encodingDetect.charCount', { count: input.length })
              }}</el-tag>
            </span>
          </div>
        </template>
        <el-input
          v-model="input"
          type="textarea"
          resize="none"
          class="raw-input"
          :placeholder="t('pages.encodingDetect.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{
              t('pages.encodingDetect.resultTitle', { count: visibleResults.length })
            }}</span>
            <span class="pane-actions">
              <span class="mini-label">{{ t('pages.encodingDetect.compareDecode') }}</span>
              <el-select v-model="compareEncoding" size="small" class="w-140">
                <el-option v-for="item in ENCODINGS" :key="item.value" :label="item.label" :value="item.value" />
              </el-select>
              <el-input-number
                v-model="compareIndex"
                :min="0"
                :max="Math.max(0, results.length - 1)"
                size="small"
                controls-position="right"
                class="w-90"
              />
            </span>
          </div>
        </template>

        <el-empty v-if="visibleResults.length === 0" :description="t('pages.encodingDetect.emptyResult')" :image-size="70" />

        <div v-else class="result-list">
          <div v-for="(item, index) in visibleResults" :key="index" class="result-card">
            <div class="result-head">
              <span class="result-index">#{{ results.indexOf(item) + 1 }}</span>
              <el-tag size="small" :type="confidenceType[item.confidence]" effect="plain">
                {{ t('pages.encodingDetect.confidence', { level: confidenceText[item.confidence] }) }}
              </el-tag>
              <el-tag size="small" effect="plain">{{ item.candidates[0]?.label ?? t('pages.encodingDetect.unknown') }}</el-tag>
              <span class="result-verdict">{{ t(item.verdict.key, item.verdict.params ?? {}) }}</span>
            </div>

            <div class="result-body">
              <div class="result-origin">
                <span class="mini-label">{{ t('pages.encodingDetect.originLabel') }}</span>
                <code class="mono">{{ item.text }}</code>
              </div>

              <div v-if="item.chain && item.chain.afterScore - item.chain.beforeScore > 0.15" class="result-fixed">
                <span class="mini-label">{{
                  t('pages.encodingDetect.restoreSuggestion', {
                    from: item.chain.fromLabel,
                    to: item.chain.toLabel,
                  })
                }}</span>
                <code class="mono fixed">{{ item.chain.fixed }}</code>
                <el-button
                  size="small"
                  text
                  :icon="CopyDocument"
                  @click="copyText(item.chain.fixed, t('pages.encodingDetect.restoredLabel'))"
                >
                  {{ t('pages.encodingDetect.copy') }}
                </el-button>
              </div>

              <div class="result-reasons">
                <el-tag
                  v-for="(reason, reasonIndex) in item.candidates[0]?.reasons ?? []"
                  :key="reasonIndex"
                  size="small"
                  type="info"
                  effect="plain"
                >
                  {{ t(reason.key, reason.params ?? {}) }}
                </el-tag>
                <span class="score-note">{{
                  t('pages.encodingDetect.scoreValue', { score: ((item.candidates[0]?.score ?? 0) * 100).toFixed(0) })
                }}</span>
              </div>

              <el-collapse class="detail">
                <el-collapse-item :title="t('pages.encodingDetect.candidatesTitle')" :name="index">
                  <div class="cand-list">
                    <div v-for="candidate in item.candidates" :key="candidate.encoding" class="cand-row">
                      <span class="cand-label">{{ candidate.label }}</span>
                      <el-progress :percentage="Math.round(candidate.score * 100)" :stroke-width="8" :show-text="false" />
                      <span class="cand-score">{{ (candidate.score * 100).toFixed(0) }}</span>
                      <el-tag v-if="candidate.lossy" size="small" type="danger" effect="plain">{{
                        t('pages.encodingDetect.lossy')
                      }}</el-tag>
                    </div>
                  </div>
                </el-collapse-item>
              </el-collapse>
            </div>
          </div>
        </div>
      </el-card>
    </div>

    <el-card v-if="compareTarget" shadow="never" class="block">
      <div class="block-header">
        <span class="block-title">
          {{
            t('pages.encodingDetect.compareTitle', {
              index: compareIndex + 1,
              encoding: ENCODINGS.find((e) => e.value === compareEncoding)?.label,
            })
          }}
        </span>
        <span class="block-actions">
          <el-button size="small" text :icon="CopyDocument" @click="copyText(compareText, t('pages.encodingDetect.decodedLabel'))">{{
            t('pages.encodingDetect.copy')
          }}</el-button>
        </span>
      </div>
      <div class="compare-body">
        <code class="mono">{{ compareText || t('pages.encodingDetect.decodeEmpty') }}</code>
      </div>
      <div class="hint">
        {{ t('pages.encodingDetect.compareHintBefore') }}
        {{ t('pages.encodingDetect.compareHintAfter') }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.encoding-detect {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.bar-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.bar-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

.summary-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  flex-shrink: 0;
}

.panes {
  display: grid;
  grid-template-columns: minmax(280px, 0.9fr) minmax(0, 2fr);
  gap: 12px;
  flex: 1;
  min-height: 420px;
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
  gap: 10px;
  flex-wrap: wrap;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 6px;
}

.raw-input {
  flex: 1;
  min-height: 0;

  :deep(textarea) {
    height: 100%;
    font-family: 'Cascadia Mono', Consolas, monospace;
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}

.w-90 {
  width: 90px;
}

.w-140 {
  width: 140px;
}

.mini-label {
  flex-shrink: 0;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.result-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.result-card {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px 12px;
  background: var(--el-fill-color-lighter);
  border-radius: 6px;
}

.result-head {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.result-index {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.result-verdict {
  flex: 1;
  min-width: 160px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.result-body {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.result-origin,
.result-fixed {
  display: flex;
  align-items: baseline;
  gap: 8px;
  flex-wrap: wrap;
}

.mono {
  flex: 1;
  min-width: 0;
  font-family: 'Cascadia Mono', Consolas, monospace;
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  word-break: break-all;
  color: var(--el-text-color-primary);
}

.mono.fixed {
  color: var(--el-color-primary);
}

.result-reasons {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.score-note {
  font-size: var(--yd-font-xs);
  font-variant-numeric: tabular-nums;
  color: var(--el-text-color-placeholder);
}

.detail {
  border-top: none;

  :deep(.el-collapse-item__header) {
    height: 28px;
    font-size: var(--yd-font-xs);
    background: transparent;
  }

  :deep(.el-collapse-item__wrap) {
    background: transparent;
  }

  :deep(.el-collapse-item__content) {
    padding-bottom: 4px;
  }
}

.cand-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.cand-row {
  display: grid;
  grid-template-columns: 120px 1fr 40px 48px;
  align-items: center;
  gap: 8px;
}

.cand-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.cand-score {
  font-size: var(--yd-font-xs);
  font-variant-numeric: tabular-nums;
  text-align: right;
  color: var(--el-text-color-regular);
}

.block {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    padding: 12px 16px;
  }
}

.block-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.block-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
}

.block-actions {
  display: flex;
  gap: 6px;
}

.compare-body {
  padding: 10px 12px;
  background: var(--el-fill-color-light);
  border-radius: 6px;
}
</style>
