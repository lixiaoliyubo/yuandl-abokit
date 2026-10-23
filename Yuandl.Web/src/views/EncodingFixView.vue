<script setup lang="ts">

import { computed, ref } from 'vue'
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
defineOptions({ name: "encoding-fix" });

/**
 * 编码识别与乱码修复
 * ----------------------------------------------------------------------------
 * 四个能力：
 *   1. **乱码修复** —— 粘贴乱码，自动给出「按什么编码还原」的候选列表，择优一键应用；
 *   2. **编码互转** —— 指定源编码与目标编码，做一次真正的转码（UTF-8 ↔ GBK ↔ Big5 …）；
 *   3. **BOM 处理** —— 检测 / 添加 / 移除 UTF-8 BOM（Excel 打开 CSV 乱码的高频原因）；
 *   4. **字节透视** —— 把文本转成十六进制字节视图，看编码到底是怎么排的。
 *
 * 拖入文件时若宿主在，用宿主的 `file.readText` 读（宿主按 BOM + 编码探测解码，比前端准）。
 */
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const activeTab = ref<'repair' | 'convert' | 'bom' | 'hex'>('repair')
const error = ref('')

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

async function copyText(text: string, label = '内容'): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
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

function applyCandidate(candidate: FixCandidate): void {
  appliedText.value = candidate.text
  ElMessage.success(`已应用：${candidate.fromEncoding} → ${candidate.toEncoding}`)
}

function loadJunkDemo(): void {
  source.value = DEMO_JUNK
  appliedText.value = ''
}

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
    hex: toHexDump(bytes, 256),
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
  return { bom: detectBomFromBytes(bytes), length: bytes.length, hex: toHexDump(bytes, 64) }
})

function removeBom(): void {
  if (!bomInfo.value) {
    return
  }
  bomText.value = stripBom(bomText.value)
  ElMessage.success('已移除 BOM')
}

function insertBom(): void {
  if (bomInfo.value) {
    ElMessage.info('文本已带 BOM')
    return
  }
  bomText.value = addBom(bomText.value)
  ElMessage.success('已添加 UTF-8 BOM')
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
/* 拖入                                                                        */
/* -------------------------------------------------------------------------- */

function onDropLoad(content: string): void {
  source.value = content
  convertInput.value = content
  bomText.value = content
  hexInput.value = content
  appliedText.value = ''
  activeTab.value = 'repair'
}
</script>

<template>
  <div class="encoding" v-drop-load="{ onLoad: onDropLoad }">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="activeTab">
          <el-radio-button value="repair">乱码修复</el-radio-button>
          <el-radio-button value="convert">编码互转</el-radio-button>
          <el-radio-button value="bom">BOM 处理</el-radio-button>
          <el-radio-button value="hex">字节透视</el-radio-button>
        </el-radio-group>
        <el-button v-if="activeTab === 'repair'" size="small" text @click="loadJunkDemo">
          填入示例乱码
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
            <span class="card-title">乱码原文</span>
            <span class="card-actions">
              <el-tag v-if="sourceIsMojibake" type="warning" effect="plain" size="small">
                检测到乱码特征
              </el-tag>
              <el-tag v-else-if="source" type="success" effect="plain" size="small">
                未检测到乱码特征
              </el-tag>
              <el-button size="small" text @click="clearRepair">清空</el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="source"
          type="textarea"
          class="mono"
          :rows="4"
          resize="none"
          placeholder="粘贴显示成「浣犲ソ」或「ä½ å¥½」的乱码文本，或直接拖入文件"
        />
      </el-card>

      <div class="repair-body">
        <el-card shadow="never" class="cand-card">
          <template #header>
            <div class="card-header">
              <span class="card-title">修复候选（按可信度排序）</span>
              <span class="card-actions">
                <el-tag size="small" effect="plain">{{ candidates.length }} 个</el-tag>
              </span>
            </div>
          </template>

          <el-empty
            v-if="!candidates.length"
            description="粘贴乱码后自动列出修复方案"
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
                <el-button size="small" text>应用</el-button>
              </div>
              <div class="cand-preview">{{ item.text }}</div>
              <div class="cand-reason">{{ item.reason }}</div>
            </div>
          </div>
        </el-card>

        <el-card shadow="never" class="cand-card result-card">
          <template #header>
            <div class="card-header">
              <span class="card-title">修复结果</span>
              <span class="card-actions">
                <el-button
                  size="small"
                  text
                  :disabled="!appliedText"
                  @click="copyText(appliedText, '修复结果')"
                >
                  复制
                </el-button>
              </span>
            </div>
          </template>
          <el-empty v-if="!appliedText" description="点击左侧任一候选应用" :image-size="72" />
          <div v-else class="applied selectable">{{ appliedText }}</div>
        </el-card>
      </div>
    </template>

    <!-- ==================== 编码互转 ==================== -->
    <template v-else-if="activeTab === 'convert'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">转码</span>
            <span class="card-actions">
              <el-tag v-if="convertResult.byteCount" size="small" effect="plain">
                {{ convertResult.byteCount }} 字节
              </el-tag>
              <el-tag v-if="!byteLossless && convertInput" type="warning" effect="plain" size="small">
                有字符无法用目标编码表示
              </el-tag>
            </span>
          </div>
        </template>

        <div class="convert-grid">
          <div class="convert-col">
            <div class="col-head">
              <span class="col-label">输入文本（已正确显示）</span>
              <el-button size="small" text @click="convertInput = ''">清空</el-button>
            </div>
            <el-input
              v-model="convertInput"
              type="textarea"
              class="mono"
              :rows="8"
              resize="none"
              placeholder="输入要转码的文本"
            />
            <div class="hint">
              若输入本身是乱码，先去「乱码修复」把它还原成正确文本，再来这里转码。
            </div>
          </div>

          <div class="convert-col">
            <div class="col-head">
              <span class="col-label">目标编码</span>
              <el-select v-model="toEncoding" class="enc-select" size="default">
                <el-option
                  v-for="item in ENCODINGS"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                >
                  <span class="opt-label">{{ item.label }}</span>
                  <span class="opt-hint">{{ item.hint }}</span>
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
              placeholder="转码结果"
            />
            <div class="hint">
              字节长度 {{ convertResult.byteCount }}；UTF-8 中文 3 字节、GBK 中文 2 字节。
            </div>
          </div>
        </div>

        <div class="col-head">
          <span class="col-label">字节视图</span>
          <el-button
            size="small"
            text
            :disabled="!convertResult.hex"
            @click="copyText(convertResult.hex, '字节视图')"
          >
            复制
          </el-button>
        </div>
        <pre class="hex-dump mono selectable">{{ convertResult.hex || '（无）' }}</pre>
      </el-card>
    </template>

    <!-- ==================== BOM ==================== -->
    <template v-else-if="activeTab === 'bom'">
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">BOM 状态</span>
            <span class="card-actions">
              <el-tag v-if="bomInfo" type="warning" effect="plain" size="small">
                携带 {{ bomInfo.name }} BOM
              </el-tag>
              <el-tag v-else type="success" effect="plain" size="small">无 BOM</el-tag>
              <el-button size="small" text @click="insertBom">添加 UTF-8 BOM</el-button>
              <el-button size="small" text :disabled="!bomInfo" @click="removeBom">
                移除 BOM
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
          placeholder="粘贴文本，或拖入文件后查看其 BOM 状态"
        />

        <div class="bom-facts">
          <div class="fact">
            <span class="fact-label">字符串首字符</span>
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
            <span class="fact-label">重新编码后字节</span>
            <span class="fact-value mono">{{ bomBytesInfo.length }} 字节</span>
          </div>
          <div class="fact">
            <span class="fact-label">字节头识别</span>
            <span class="fact-value mono">
              {{ bomBytesInfo.bom ? `${bomBytesInfo.bom.name} BOM` : '无 BOM' }}
            </span>
          </div>
        </div>

        <pre class="hex-dump mono selectable">{{ bomBytesInfo.hex || '（无内容）' }}</pre>

        <div class="hint">
          CSV 被 Excel 打开中文乱码，最常见原因是**编码是 UTF-8 但没有 BOM** ——
          Excel 会按系统 ANSI（GBK）解释。点「添加 UTF-8 BOM」再另存为 .csv 即可。
        </div>
      </el-card>
    </template>

    <!-- ==================== 字节透视 ==================== -->
    <template v-else>
      <el-card shadow="never" class="input-card">
        <template #header>
          <div class="card-header">
            <span class="card-title">文本 → 字节</span>
            <span class="card-actions">
              <el-select v-model="hexEncoding" class="enc-select" size="default">
                <el-option
                  v-for="item in ENCODINGS"
                  :key="item.value"
                  :label="item.label"
                  :value="item.value"
                />
              </el-select>
              <el-tag size="small" effect="plain">{{ hexBytes.length }} 字节</el-tag>
              <el-button
                size="small"
                text
                :disabled="!hexDump"
                @click="copyText(hexDump, '十六进制视图')"
              >
                复制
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
          placeholder="输入任意文本"
        />

        <pre class="hex-dump mono selectable">{{ hexDump || '（无内容）' }}</pre>
      </el-card>

      <el-card v-if="guess.length" shadow="never" class="guess-card">
        <template #header>
          <span class="card-title">编码猜测（对上面的字节）</span>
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
            <el-tag v-if="item.lossy" size="small" type="danger" effect="plain">有损</el-tag>
            <span v-else class="guess-ok">可无损解码</span>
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
  font-size: 12px;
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
  font-size: 12px;
  color: var(--el-text-color-regular);
}

.cand-preview {
  font-size: 13.5px;
  line-height: 1.6;
  color: var(--el-text-color-primary);
  word-break: break-all;
  max-height: 4.8em;
  overflow: hidden;
}

.cand-reason {
  font-size: 11.5px;
  color: var(--el-text-color-secondary);
}

.result-card {
  position: sticky;
  top: 0;
}

.applied {
  padding: 10px 12px;
  font-size: 13.5px;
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
  font-size: 13px;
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
  font-size: 11px;
  color: var(--el-text-color-secondary);
}

.hex-dump {
  margin: 0;
  padding: 10px 12px;
  max-height: 320px;
  overflow: auto;
  font-size: 12px;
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
  font-size: 11.5px;
  color: var(--el-text-color-secondary);
}

.fact-value {
  font-size: 12.5px;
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
  font-size: 12.5px;
}

.guess-label {
  color: var(--el-text-color-primary);
}

.guess-value {
  color: var(--el-text-color-regular);
}

.guess-ok {
  font-size: 11.5px;
  color: var(--el-color-success);
}

.mono {
  font-family: var(--el-font-family-mono, monospace);

  :deep(.el-textarea__inner) {
    font-family: var(--el-font-family-mono, monospace);
    font-size: 13px;
    line-height: 1.6;
  }
}
</style>
