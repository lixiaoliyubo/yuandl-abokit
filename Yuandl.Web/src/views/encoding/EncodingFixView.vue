<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  addBom,
  decodeBytes,
  diagnose,
  detectBomFromText,
  detectBomFromBytes,
  encodeText,
  guessEncoding,
  looksMojibake,
  stripBom,
  toHexDump,
  DEMO_MOJIBAKE as DEMO_JUNK,
  ENCODINGS,
  type FixCandidate,
} from '@/utils/encoding'
import {
  countConverted,
  inspectLineEndings,
  lineEndingLabelKey,
  normalizeLineEndings,
  type LineEndingKind,
} from '@/utils/lineEnding'
import { Check, CopyDocument, Delete, Document, Plus } from '@element-plus/icons-vue'
defineOptions({ name: "encoding-fix" });

/**
 * 编码识别与乱码修复
 * ----------------------------------------------------------------------------
 * 五个能力：
 *   1. **乱码修复** —— 粘贴乱码，自动给出「按什么编码还原」的候选列表，择优一键应用；
 *   2. **编码互转** —— 指定源编码与目标编码，做一次真正的转码（UTF-8 ↔ GBK ↔ Big5 …）；
 *   3. **BOM 处理** —— 检测 / 添加 / 移除 UTF-8 BOM（Excel 打开 CSV 乱码的高频原因）；
 *   4. **字节透视** —— 把文本转成十六进制字节视图，看编码到底是怎么排的；
 *   5. **换行符统一** —— 统计 CRLF / LF / CR 混排并统一（清单 ⑧.68，纯前端）。
 *
 * 拖入文件时若宿主在，用宿主的 `file.readText` 读（宿主按 BOM + 编码探测解码，比前端准）。
 */
const { t } = useI18n()

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const activeTab = ref<'repair' | 'convert' | 'bom' | 'hex' | 'newline'>('repair')
const error = ref('')

/**
 * 编码下拉的说明文字。
 * 🔴 `ENCODINGS` 常量在 `src/utils/encoding.ts` 里，**被未迁移页共用**
 *    （`EncodingDetectView`），故不改共享常量 —— 这里在页面内自建映射。
 */
const ENCODING_HINT_KEYS: Record<string, string> = {
  'utf-8': 'pages.encodingFix.encodingHints.utf8',
  'gbk': 'pages.encodingFix.encodingHints.gbk',
  'gb18030': 'pages.encodingFix.encodingHints.gb18030',
  'big5': 'pages.encodingFix.encodingHints.big5',
  'shift_jis': 'pages.encodingFix.encodingHints.shiftJis',
  'euc-kr': 'pages.encodingFix.encodingHints.eucKr',
  'windows-1252': 'pages.encodingFix.encodingHints.windows1252',
  'iso-8859-1': 'pages.encodingFix.encodingHints.iso88591',
}

/** 返回编码提示。 */
function encodingHint(value: string): string {
  const key = ENCODING_HINT_KEYS[value]
  return key ? t(key) : ''
}

/** 十六进制视图的截断提示（走词条） */
const hexOverflowNote = (total: number, shown: number): string =>
  t('pages.encodingFix.hexOverflow', { total, shown })

/** 候选的评分依据（多条用分隔符拼开；分隔符按语言分支） */
function reasonText(candidate: FixCandidate): string {
  return candidate.reasons
    .map((r) => t(`pages.encodingFix.reasons.${r.key}`, r.params ?? {}))
    .join(t('pages.encodingFix.reasonSeparator'))
}

/** 转换为消息。 */
function toMessage(cause: unknown): string {
  return formatHostError(cause)
}

/** 复制文本。 */
async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.encodingFix.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.encodingFix.copyFailed', { msg: toMessage(cause) }))
  }
}

/* -------------------------------------------------------------------------- */
/* Tab 1：乱码修复                                                              */
/* -------------------------------------------------------------------------- */

const source = ref('')
const appliedText = ref('')

const candidates = computed<FixCandidate[]>(() => diagnose(source.value))
const sourceIsMojibake = computed(() => looksMojibake(source.value))

/** 修复成功度用颜色表达：>0.7 绿、>0.4 黄、其余灰 */
function toneOf(score: number): 'success' | 'warning' | 'info' {
  if (score >= 0.7) return 'success'
  if (score >= 0.4) return 'warning'
  return 'info'
}

/** 应用候选。 */
function applyCandidate(candidate: FixCandidate): void {
  appliedText.value = candidate.text
  ElMessage.success(
    t('pages.encodingFix.applied', {
      from: candidate.fromEncoding,
      to: candidate.toEncoding,
    }),
  )
}

/** 加载垃圾文件示例。 */
function loadJunkDemo(): void {
  source.value = DEMO_JUNK
  appliedText.value = ''
}

/** 清空 Repair。 */
function clearRepair(): void {
  source.value = ''
  appliedText.value = ''
  error.value = ''
}

/* -------------------------------------------------------------------------- */
/* Tab 2：编码互转                                                              */
/* -------------------------------------------------------------------------- */

const convertInput = ref('')
const toEncoding = ref('gbk')
const byteLossless = ref(false)

const convertResult = computed(() => {
  if (!convertInput.value) {
    return { text: '', hex: '', byteCount: 0 }
  }
  const { bytes, lossless } = encodeText(convertInput.value, toEncoding.value)
  byteLossless.value = lossless
  const text = decodeBytes(bytes, toEncoding.value)
  return {
    text,
    hex: toHexDump(bytes, 256, hexOverflowNote),
    byteCount: bytes.length,
  }
})

/* -------------------------------------------------------------------------- */
/* Tab 3：BOM                                                                   */
/* -------------------------------------------------------------------------- */

const bomText = ref('')
const bomInfo = computed(() => detectBomFromText(bomText.value))
const bomBytesInfo = computed(() => {
  const bytes = new TextEncoder().encode(bomText.value)
  return { bom: detectBomFromBytes(bytes), length: bytes.length, hex: toHexDump(bytes, 64, hexOverflowNote) }
})

/** 移除 BOM。 */
function removeBom(): void {
  if (!bomInfo.value) {
    return
  }
  bomText.value = stripBom(bomText.value)
  ElMessage.success(t('pages.encodingFix.removedBom'))
}

/** 插入 BOM。 */
function insertBom(): void {
  if (bomInfo.value) {
    ElMessage.info(t('pages.encodingFix.bomPresent'))
    return
  }
  bomText.value = addBom(bomText.value)
  ElMessage.success(t('pages.encodingFix.addedBom'))
}

/* -------------------------------------------------------------------------- */
/* Tab 4：字节透视                                                              */
/* -------------------------------------------------------------------------- */

const hexInput = ref('')
const hexEncoding = ref('utf-8')

const hexBytes = computed(() => {
  const { bytes } = encodeText(hexInput.value, hexEncoding.value)
  return bytes
})

const hexDump = computed(() => toHexDump(hexBytes.value, 2048))

const guess = computed(() => (hexBytes.value.length ? guessEncoding(hexBytes.value) : []))

/* -------------------------------------------------------------------------- */
/* Tab 5：换行符统一                                                            */
/* -------------------------------------------------------------------------- */

const leText = ref('')
const leTarget = ref<LineEndingKind>('crlf')
const leAddTrailing = ref(false)

const leStats = computed(() => inspectLineEndings(leText.value))

/** 还需转换多少处（0 表示已经是目标形态） */
const lePending = computed(() => {
  const stats = leStats.value
  if (stats.total === 0) return 0
  // 开了「末尾补换行」但原文没有结尾换行时，这也是一处「待处理」——
  // 否则统一过一遍之后按钮会变灰，用户就再也没法补这个结尾换行了
  const needsTrailing = leAddTrailing.value && !stats.trailing ? 1 : 0
  return countConverted(stats, leTarget.value) + needsTrailing
})

/** 是否已经统一为目标形态（有换行且不再是混排、主导形态就是目标） */
const leDone = computed(
  () =>
    leStats.value.total > 0 &&
    !leStats.value.mixed &&
    leStats.value.dominant === leTarget.value &&
    lePending.value === 0,
)

/** 各类换行占比（进度条用，四舍五入到整数） */
function leRatio(count: number): number {
  const total = leStats.value.total
  return total === 0 ? 0 : Math.round((count / total) * 100)
}

/** 统计行（三种换行各一行，标签是协议名不翻译、序列用等宽字体展示转义形式） */
const leRows = computed(() => {
  const stats = leStats.value
  return [
    { kind: 'crlf', label: 'CRLF', sequence: '\\r\\n', count: stats.crlf, percent: leRatio(stats.crlf) },
    { kind: 'lf', label: 'LF', sequence: '\\n', count: stats.lf, percent: leRatio(stats.lf) },
    { kind: 'cr', label: 'CR', sequence: '\\r', count: stats.cr, percent: leRatio(stats.cr) },
  ]
})

/** 统一换行符（就地改写输入框，便于接着复制或再检查一次）。 */
function applyLineEnding(): void {
  if (!leText.value) {
    return
  }
  const converted = lePending.value
  leText.value = normalizeLineEndings(
    leText.value,
    leTarget.value,
    leAddTrailing.value,
  )
  ElMessage.success(t('pages.encodingFix.le.applied', { count: converted }))
}

/** 清空换行符页。 */
function clearLineEnding(): void {
  leText.value = ''
}

/** 填入混排示例（CRLF + LF + CR 三种混在一起，能直接看出检测效果）。 */
function loadLineEndingDemo(): void {
  leText.value = 'first\r\nsecond\nthird\r\nfourth\rfifth'
}

/* -------------------------------------------------------------------------- */
/* 拖入                                                                        */
/* -------------------------------------------------------------------------- */

function onDropLoad(content: string): void {
  source.value = content
  convertInput.value = content
  bomText.value = content
  hexInput.value = content
  leText.value = content
  appliedText.value = ''
  activeTab.value = 'repair'
}
</script>

<template>
  <div class="encoding" v-drop-load="{ onLoad: onDropLoad }">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="activeTab">
          <el-radio-button value="repair">{{ t('pages.encodingFix.tabRepair') }}</el-radio-button>
          <el-radio-button value="convert">{{ t('pages.encodingFix.tabConvert') }}</el-radio-button>
          <el-radio-button value="bom">{{ t('pages.encodingFix.tabBom') }}</el-radio-button>
          <el-radio-button value="hex">{{ t('pages.encodingFix.tabHex') }}</el-radio-button>
          <el-radio-button value="newline">{{ t('pages.encodingFix.tabNewline') }}</el-radio-button>
        </el-radio-group>
        <el-button v-if="activeTab === 'repair'" size="small" text :icon="Document" @click="loadJunkDemo">
          {{ t('pages.encodingFix.fillDemo') }}
        </el-button>
      </div>
    </el-card>

    <el-alert
      v-if="error"
      class="warn"
      type="warning"
      :closable="false"
      show-icon
      :title="error"
    />

    <!-- ==================== 乱码修复 ==================== -->
    <template v-if="activeTab === 'repair'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.encodingFix.mojibakeSource') }}</span>
            <span class="card-actions">
              <el-tag v-if="sourceIsMojibake" type="warning" effect="plain" size="small">
                {{ t('pages.encodingFix.mojibakeDetected') }}
              </el-tag>
              <el-tag v-else-if="source" type="success" effect="plain" size="small">
                {{ t('pages.encodingFix.mojibakeNotDetected') }}
              </el-tag>
              <el-button size="small" text :icon="Delete" @click="clearRepair">{{ t('pages.encodingFix.clear') }}</el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="source"
          type="textarea"
          class="mono"
          :rows="4"
          resize="none"
          :placeholder="t('pages.encodingFix.mojibakePlaceholder')"
        />
      </el-card>

      <div class="repair-body">
        <el-card shadow="never" class="cand-card">
          <template #header>
            <div class="card-header">
              <span class="card-title">{{ t('pages.encodingFix.candidatesTitle') }}</span>
              <span class="card-actions">
                <el-tag size="small" effect="plain">{{ t('pages.encodingFix.candidateCount', { count: candidates.length }) }}</el-tag>
              </span>
            </div>
          </template>

          <el-empty
            v-if="!candidates.length"
            :description="t('pages.encodingFix.candidatesEmpty')"
            :image-size="72"
          />
          <div v-else class="cand-list yd-zebra">
            <div
              v-for="(item, index) in candidates"
              :key="`${item.fromEncoding}-${item.toEncoding}-${index}`"
              class="cand"
              @click="applyCandidate(item)"
            >
              <div class="cand-head">
                <el-tag size="small" :type="toneOf(item.score)" effect="plain">
                  {{ Math.round(item.score * 100) }}%
                </el-tag>
                <span class="cand-route mono">
                  {{ item.fromEncoding }} → {{ item.toEncoding }}
                </span>
                <el-button size="small" text :icon="Check">{{ t('pages.encodingFix.apply') }}</el-button>
              </div>
              <div class="cand-preview">{{ item.text }}</div>
              <div class="cand-reason">{{ reasonText(item) }}</div>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="cand-card result-card">
          <template #header>
            <div class="card-header">
              <span class="card-title">{{ t('pages.encodingFix.resultTitle') }}</span>
              <span class="card-actions">
                <el-button
                  size="small"
                  text
                  :disabled="!appliedText"
                  :icon="CopyDocument"
                  @click="copyText(appliedText, t('pages.encodingFix.resultTitle'))"
                >
                  {{ t('pages.encodingFix.copy') }}
                </el-button>
              </span>
            </div>
          </template>
          <el-empty v-if="!appliedText" :description="t('pages.encodingFix.resultEmpty')" :image-size="72" />
          <div v-else class="applied selectable">{{ appliedText }}</div>
        </el-card>
      </div>
    </template>

    <!-- ==================== 编码互转 ==================== -->
    <template v-else-if="activeTab === 'convert'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.encodingFix.convertTitle') }}</span>
            <span class="card-actions">
              <el-tag v-if="convertResult.byteCount" size="small" effect="plain">
                {{ t('pages.encodingFix.bytes', { count: convertResult.byteCount }) }}
              </el-tag>
              <el-tag v-if="!byteLossless && convertInput" type="warning" effect="plain" size="small">
                {{ t('pages.encodingFix.lossyWarning') }}
              </el-tag>
            </span>
          </div>
        </template>

        <div class="convert-grid">
          <div class="convert-col">
            <div class="col-head">
              <span class="col-label">{{ t('pages.encodingFix.convertInputLabel') }}</span>
              <el-button size="small" text :icon="Delete" @click="convertInput = ''">{{ t('pages.encodingFix.clear') }}</el-button>
            </div>
            <el-input
              v-model="convertInput"
              type="textarea"
              class="mono"
              :rows="8"
              resize="none"
              :placeholder="t('pages.encodingFix.convertInputPlaceholder')"
            />
            <div class="hint">
              {{ t('pages.encodingFix.convertHint') }}
            </div>
          </div>

          <div class="convert-col">
            <div class="col-head">
              <span class="col-label">{{ t('pages.encodingFix.targetEncoding') }}</span>
              <el-select v-model="toEncoding" class="enc-select" size="default">
                <el-option
                  v-for="item in ENCODINGS"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                >
                  <span class="opt-label">{{ item.label }}</span>
                  <span class="opt-hint">{{ encodingHint(item.value) }}</span>
                </el-option>
              </el-select>
            </div>
            <el-input
              class="mono"
              type="textarea"
              :rows="8"
              resize="none"
              readonly
              :model-value="convertResult.text"
              :placeholder="t('pages.encodingFix.convertResultPlaceholder')"
            />
            <div class="hint">
              {{ t('pages.encodingFix.convertByteHint', { count: convertResult.byteCount }) }}
            </div>
          </div>
        </div>

        <div class="col-head">
          <span class="col-label">{{ t('pages.encodingFix.byteView') }}</span>
          <el-button
            size="small"
            text
            :disabled="!convertResult.hex"
            :icon="CopyDocument"
            @click="copyText(convertResult.hex, t('pages.encodingFix.byteView'))"
          >
            {{ t('pages.encodingFix.copy') }}
          </el-button>
        </div>
        <pre class="hex-dump mono selectable">{{ convertResult.hex || t('pages.encodingFix.noBytes') }}</pre>
      </el-card>
    </template>

    <!-- ==================== BOM ==================== -->
    <template v-else-if="activeTab === 'bom'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.encodingFix.bomTitle') }}</span>
            <span class="card-actions">
              <el-tag v-if="bomInfo" type="warning" effect="plain" size="small">
                {{ t('pages.encodingFix.hasBom', { name: bomInfo.name }) }}
              </el-tag>
              <el-tag v-else type="success" effect="plain" size="small">{{ t('pages.encodingFix.noBom') }}</el-tag>
              <el-button size="small" text :icon="Plus" @click="insertBom">{{ t('pages.encodingFix.addBom') }}</el-button>
              <el-button size="small" text :disabled="!bomInfo" :icon="Delete" @click="removeBom">
                {{ t('pages.encodingFix.removeBom') }}
              </el-button>
            </span>
          </div>
        </template>

        <el-input
          v-model="bomText"
          type="textarea"
          class="mono"
          :rows="7"
          resize="none"
          :placeholder="t('pages.encodingFix.bomPlaceholder')"
        />

        <div class="bom-facts">
          <div class="fact">
            <span class="fact-label">{{ t('pages.encodingFix.firstChar') }}</span>
            <span class="fact-value mono">
              {{
                bomInfo
                  ? 'U+FEFF (ZERO WIDTH NO-BREAK SPACE)'
                  : bomText
                    ? `U+${(bomText.codePointAt(0) ?? 0).toString(16).toUpperCase().padStart(4, '0')}`
                    : '—'
              }}
            </span>
          </div>
          <div class="fact">
            <span class="fact-label">{{ t('pages.encodingFix.reencodedBytes') }}</span>
            <span class="fact-value mono">{{ t('pages.encodingFix.bytes', { count: bomBytesInfo.length }) }}</span>
          </div>
          <div class="fact">
            <span class="fact-label">{{ t('pages.encodingFix.bomHeadDetect') }}</span>
            <span class="fact-value mono">
              {{ bomBytesInfo.bom ? `${bomBytesInfo.bom.name} BOM` : t('pages.encodingFix.noBom') }}
            </span>
          </div>
        </div>

        <pre class="hex-dump mono selectable">{{ bomBytesInfo.hex || t('pages.encodingFix.noContent') }}</pre>

        <div class="hint">
          {{ t('pages.encodingFix.bomHint') }}
        </div>
      </el-card>
    </template>

    <!-- ==================== 换行符统一（清单 ⑧.68） ==================== -->
    <template v-else-if="activeTab === 'newline'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.encodingFix.le.inputTitle') }}</span>
            <span class="card-actions">
              <el-button size="small" text :icon="Document" @click="loadLineEndingDemo">
                {{ t('pages.encodingFix.le.fillDemo') }}
              </el-button>
              <el-button size="small" text :disabled="!leText" :icon="Delete" @click="clearLineEnding">
                {{ t('pages.encodingFix.clear') }}
              </el-button>
            </span>
          </div>
        </template>

        <el-input
          v-model="leText"
          type="textarea"
          class="mono"
          :rows="6"
          resize="none"
          :placeholder="t('pages.encodingFix.le.placeholder')"
        />

        <div class="le-bar">
          <span class="le-bar-label">{{ t('pages.encodingFix.le.target') }}</span>
          <el-radio-group v-model="leTarget" size="small">
            <el-radio-button value="crlf">CRLF</el-radio-button>
            <el-radio-button value="lf">LF</el-radio-button>
            <el-radio-button value="cr">CR</el-radio-button>
          </el-radio-group>
          <el-switch v-model="leAddTrailing" :active-text="t('pages.encodingFix.le.addTrailing')" />
          <span class="le-bar-spacer" />
          <el-button
            type="primary"
            size="small"
            :disabled="!leText || lePending === 0"
            :icon="Check"
            @click="applyLineEnding"
          >
            {{ t('pages.encodingFix.le.apply') }}
          </el-button>
          <el-button
            size="small"
            text
            :disabled="!leText"
            :icon="CopyDocument"
            @click="copyText(leText, t('pages.encodingFix.le.inputTitle'))"
          >
            {{ t('pages.encodingFix.copy') }}
          </el-button>
        </div>
      </el-card>

      <el-card shadow="never" class="le-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.encodingFix.le.statsTitle') }}</span>
            <span class="card-actions">
              <el-tag v-if="leDone" type="success" effect="plain" size="small">
                {{ t('pages.encodingFix.le.done') }}
              </el-tag>
              <el-tag v-else-if="leStats.mixed" type="warning" effect="plain" size="small">
                {{ t('pages.encodingFix.le.mixed') }}
              </el-tag>
              <el-tag v-if="leText" size="small" effect="plain">
                {{ t('pages.encodingFix.le.lines', { count: leStats.lines }) }}
              </el-tag>
            </span>
          </div>
        </template>

        <el-empty
          v-if="!leText"
          :description="t('pages.encodingFix.le.empty')"
          :image-size="72"
        />
        <div v-else class="le-facts">
          <div v-for="row in leRows" :key="row.kind" class="le-fact">
            <span class="le-fact-label">
              <span class="mono">{{ row.label }}</span>
              <span class="le-fact-seq mono">{{ row.sequence }}</span>
            </span>
            <el-progress
              :percentage="row.percent"
              :show-text="false"
              :stroke-width="6"
              class="le-progress"
            />
            <span class="le-fact-count mono">{{ row.count }}</span>
            <span class="le-fact-percent">{{ row.percent }}%</span>
          </div>

          <div class="le-note">
            <span>
              {{ t('pages.encodingFix.le.dominant') }}
              <b>{{ t(lineEndingLabelKey(leStats.dominant)) }}</b>
            </span>
            <span>
              {{
                leStats.trailing
                  ? t('pages.encodingFix.le.trailingYes')
                  : t('pages.encodingFix.le.trailingNo')
              }}
            </span>
            <span v-if="lePending > 0" class="le-pending">
              {{ t('pages.encodingFix.le.pending', { count: lePending }) }}
            </span>
          </div>
        </div>
      </el-card>
    </template>

    <!-- ==================== 字节透视 ==================== -->
    <template v-else>
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">{{ t('pages.encodingFix.hexTitle') }}</span>
            <span class="card-actions">
              <el-select v-model="hexEncoding" class="enc-select" size="default">
                <el-option
                  v-for="item in ENCODINGS"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
              <el-tag size="small" effect="plain">{{ t('pages.encodingFix.bytes', { count: hexBytes.length }) }}</el-tag>
              <el-button
                size="small"
                text
                :disabled="!hexDump"
                :icon="CopyDocument"
                @click="copyText(hexDump, t('pages.encodingFix.hexTitle'))"
              >
                {{ t('pages.encodingFix.copy') }}
              </el-button>
            </span>
          </div>
        </template>

        <el-input
          v-model="hexInput"
          type="textarea"
          class="mono"
          :rows="4"
          resize="none"
          :placeholder="t('pages.encodingFix.hexPlaceholder')"
        />

        <pre class="hex-dump mono selectable">{{ hexDump || t('pages.encodingFix.noContent') }}</pre>
      </el-card>

      <el-card v-if="guess.length" shadow="never" class="guess-card">
        <template #header>
          <span class="card-title">{{ t('pages.encodingFix.guessTitle') }}</span>
        </template>
        <div class="guess-list yd-zebra">
          <div v-for="item in guess" :key="item.encoding" class="guess-row">
            <el-tag
              size="small"
              :type="item.score >= 0.7 ? 'success' : item.score >= 0.4 ? 'warning' : 'info'"
              effect="plain"
            >
              {{ Math.round(item.score * 100) }}%
            </el-tag>
            <span class="guess-label">{{ item.label }}</span>
            <span class="guess-value mono">{{ item.encoding }}</span>
            <el-tag v-if="item.lossy" size="small" type="danger" effect="plain">{{ t('pages.encodingFix.lossy') }}</el-tag>
            <span v-else class="guess-ok">{{ t('pages.encodingFix.lossless') }}</span>
          </div>
        </div>
      </el-card>
    </template>
  </div>
</template>

<style scoped lang="scss">
.encoding {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: auto;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 12px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.warn {
  flex-shrink: 0;
}

.input-card,
.cand-card,
.guess-card {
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

.hint {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-secondary);
}

.repair-body {
  display: grid;
  grid-template-columns: minmax(0, 1.3fr) minmax(0, 1fr);
  gap: 12px;
  align-items: start;
}

.cand-list {
  display: flex;
  flex-direction: column;
}

.cand {
  display: flex;
  flex-direction: column;
  gap: 5px;
  padding: 9px 12px;
  cursor: pointer;
  border-radius: 4px;
}

.cand-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.cand-route {
  flex: 1;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.cand-preview {
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-primary);
  word-break: break-all;
  max-height: 4.8em;
  overflow: hidden;
}

.cand-reason {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.result-card {
  position: sticky;
  top: 0;
}

.applied {
  padding: 10px 12px;
  font-size: var(--yd-font-xs);
  line-height: 1.8;
  white-space: pre-wrap;
  word-break: break-all;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  background-color: var(--el-fill-color-lighter);
}

.convert-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 14px;
}

.convert-col {
  display: flex;
  flex-direction: column;
  gap: 6px;
  min-width: 0;
}

.col-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  min-height: 24px;
  flex-wrap: wrap;
}

.col-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.enc-select {
  width: 240px;
}

.opt-label {
  margin-right: 8px;
}

.opt-hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.hex-dump {
  margin: 0;
  padding: 10px 12px;
  max-height: 320px;
  overflow: auto;
  font-size: var(--yd-font-xs);
  line-height: 1.65;
  color: var(--el-text-color-regular);
  background-color: var(--el-fill-color-lighter);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  white-space: pre;
}

.bom-facts {
  display: flex;
  gap: 24px;
  flex-wrap: wrap;
}

.fact {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.fact-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.fact-value {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-primary);
}

.guess-list {
  display: flex;
  flex-direction: column;
}

.guess-row {
  display: grid;
  grid-template-columns: 56px minmax(0, 1.6fr) minmax(0, 1fr) 110px;
  gap: 12px;
  align-items: center;
  padding: 6px 12px;
  font-size: var(--yd-font-xs);
}

.guess-label {
  color: var(--el-text-color-primary);
}

.guess-value {
  color: var(--el-text-color-regular);
}

.guess-ok {
  font-size: var(--yd-font-xs);
  color: var(--el-color-success);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);

  :deep(.el-textarea__inner) {
    font-family: var(--el-font-family-mono, monospace);
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}

/* ── 换行符统一（清单 ⑧.68）──────────────────────────────────────── */
.le-card {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
}

.le-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  padding-top: 10px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.le-bar-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.le-bar-spacer {
  flex: 1;
}

.le-facts {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.le-fact {
  display: grid;
  grid-template-columns: 120px minmax(0, 1fr) 64px 48px;
  gap: 12px;
  align-items: center;
}

.le-fact-label {
  display: flex;
  align-items: baseline;
  gap: 6px;
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.le-fact-seq {
  font-size: var(--yd-font-xs);
  font-weight: 400;
  color: var(--el-text-color-secondary);
}

.le-progress {
  min-width: 0;
}

.le-fact-count,
.le-fact-percent {
  font-size: var(--yd-font-xs);
  text-align: right;
  color: var(--el-text-color-regular);
}

.le-fact-percent {
  color: var(--el-text-color-secondary);
}

.le-note {
  display: flex;
  gap: 20px;
  flex-wrap: wrap;
  margin-top: 2px;
  padding-top: 8px;
  border-top: 1px dashed var(--el-border-color-lighter);
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.le-pending {
  color: var(--el-color-warning);
}
</style>
