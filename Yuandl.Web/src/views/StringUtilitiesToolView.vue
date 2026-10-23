<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  applyTransform,
  computeStatisticsFromLf,
  computeSelectionFromLf,
  type TextStatistics,
  type TransformOp,
} from '@/utils/stringUtils'
defineOptions({ name: "string-utilities" });

/**
 * 字符串工具
 * ----------------------------------------------------------------------------
 * 行为要点：
 * - 20 个命令：14 个大小写/命名转换 + 6 个排序（含「原始字符串」恢复）。
 * - **备份语义**：所有转换都基于「上一次用户输入」（`_textBackup`），而不是上一次转换结果。
 *   所以连点两个转换，第二个仍以原始输入为起点 —— 这里用 `backup` 保存用户输入、转换不更新它。
 * - 统计基于**当前文本框值**（`InputValue`），选择统计基于光标位置（`SelectionStart`）。
 * - 换行在 `<textarea>` 是 LF —— 内部逻辑统一走 LF（`utils/stringUtils.ts` 会转 CRLF 处理），
 *   结果显示回 textarea 时浏览器自动规范化。
 */

const TRANSFORM_BUTTONS: { label: string; op: TransformOp | null }[] = [
  { label: '原始字符串', op: null },
  { label: '句子首字母大写转换', op: 'sentenceCase' },
  { label: '小写转换', op: 'lowerCase' },
  { label: '大写转换（UPPER CASE）', op: 'upperCase' },
  { label: '单词首字母大写转换（Title Case）', op: 'titleCase' },
  { label: '驼峰式命名法转换（camelCase）', op: 'camelCase' },
  { label: '帕斯卡命名法转换（PascalCase）', op: 'pascalCase' },
  { label: '蛇形命名法转换（snake_case）', op: 'snakeCase' },
  { label: '常量大写转换（CONSTANT_CASE）', op: 'constantCase' },
  { label: '短横线命名法转换（kebab-case）', op: 'kebabCase' },
  { label: '变量字母大写转换（COBOL-CASE）', op: 'cobolCase' },
  { label: '变量首字母大写转换（Train-Case）', op: 'trainCase' },
  { label: '交替大小写转换（aLtErNaTiNg cAsE）', op: 'alternatingCase' },
  { label: '反式交替大小写转换（InVeRsE CaSe）', op: 'inverseCase' },
]

const SORT_BUTTONS: { label: string; op: TransformOp }[] = [
  { label: '按字母升序', op: 'alphabetize' },
  { label: '按字母降序', op: 'reverseAlphabetize' },
  { label: '按最后一个单词字母升序', op: 'alphabetizeLast' },
  { label: '按最后一个单词字母降序', op: 'reverseAlphabetizeLast' },
  { label: '反向', op: 'reverse' },
  { label: '随机', op: 'randomize' },
]

const inputValue = ref('')
const backup = ref('')
const selectionStart = ref(0)

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const statistics = computed<TextStatistics>(() => computeStatisticsFromLf(inputValue.value))
const selection = computed(() => computeSelectionFromLf(inputValue.value, selectionStart.value))

const canRestore = computed(() => backup.value.length > 0 && inputValue.value !== backup.value)

function onUserInput(event: Event): void {
  const value = (event.target as HTMLTextAreaElement).value
  inputValue.value = value
  backup.value = value
}

function updateSelection(event: Event): void {
  selectionStart.value = (event.target as HTMLTextAreaElement).selectionStart
}

function apply(op: TransformOp | null): void {
  if (op === null) {
    inputValue.value = backup.value
    return
  }
  // applyTransform 返回 CRLF，这里转回 LF 交给 textarea 显示
  inputValue.value = applyTransform(backup.value, op).replace(/\r\n/g, '\n')
}

async function copyText(): Promise<void> {
  if (!inputValue.value) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(inputValue.value)
    } else {
      await navigator.clipboard.writeText(inputValue.value)
    }
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function pasteText(): Promise<void> {
  try {
    const text = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
    inputValue.value = text
    backup.value = text
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { onLoad: (content) => { inputValue.value = content } }
</script>

<template>
  <div class="string-utils" v-drop-load="dropLoad">
    <el-card shadow="never" class="toolbar">
      <!-- 工具调色板统一用默认尺寸：与系统工具页 .tool-grid 一致 -->
      <div class="button-group">
        <el-button
          v-for="item in TRANSFORM_BUTTONS"
          :key="item.label"
          :disabled="item.op === null && !canRestore"
          @click="apply(item.op)"
        >
          {{ item.label }}
        </el-button>
      </div>

      <div class="sort-heading">排序行</div>
      <div class="button-group">
        <el-button v-for="item in SORT_BUTTONS" :key="item.label" @click="apply(item.op)">
          {{ item.label }}
        </el-button>
      </div>
    </el-card>

    <div class="workspace">
      <el-card shadow="never" class="input-pane">
        <template #header>
          <div class="pane-header">
            <span>字符串</span>
            <span class="actions">
              <el-button size="small" @click="pasteText">粘贴</el-button>
              <el-button size="small" @click="copyText">复制</el-button>
            </span>
          </div>
        </template>
        <textarea
          class="text-input"
          :value="inputValue"
          placeholder="在此输入文本…"
          @input="onUserInput"
          @click="updateSelection"
          @keyup="updateSelection"
          @select="updateSelection"
        />
      </el-card>

      <el-card shadow="never" class="stats-pane">
        <div class="stats-section">
          <div class="stats-title">选择</div>
          <div class="stats-grid">
            <span class="label">行：</span><span class="value">{{ selection.line }}</span>
            <span class="label">列：</span><span class="value">{{ selection.column }}</span>
            <span class="label">位置：</span><span class="value">{{ selectionStart }}</span>
          </div>
        </div>

        <div class="stats-section">
          <div class="stats-title">统计</div>
          <div class="stats-grid">
            <span class="label">字符：</span><span class="value">{{ statistics.characters }}</span>
            <span class="label">单词：</span><span class="value">{{ statistics.words }}</span>
            <span class="label">行：</span><span class="value">{{ statistics.lines }}</span>
            <span class="label">句子：</span><span class="value">{{ statistics.sentences }}</span>
            <span class="label">段落：</span><span class="value">{{ statistics.paragraphs }}</span>
            <span class="label">字节：</span><span class="value">{{ statistics.bytes }}</span>
          </div>
        </div>

        <div class="dist-section">
          <div class="stats-title">单词分布</div>
          <textarea class="dist-box" readonly :value="statistics.wordDistribution" />
        </div>

        <div class="dist-section">
          <div class="stats-title">字符分布</div>
          <textarea class="dist-box" readonly :value="statistics.characterDistribution" />
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped>
.string-utils {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  flex: none;
}

.button-group {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.sort-heading {
  margin: 12px 0 8px;
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.workspace {
  display: flex;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.input-pane {
  flex: 1;
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.input-pane :deep(.el-card__body) {
  flex: 1;
  display: flex;
  flex-direction: column;
  padding: 0;
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.text-input {
  flex: 1;
  min-height: 240px;
  resize: none;
  border: none;
  outline: none;
  padding: 12px;
  font-family: var(--el-font-family);
  font-size: 14px;
  line-height: 1.6;
  color: var(--el-text-color-primary);
  background: transparent;
}

.stats-pane {
  width: 240px;
  flex: none;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
}

.stats-title {
  font-size: 14px;
  font-weight: 600;
  margin-bottom: 6px;
}

.stats-grid {
  display: grid;
  grid-template-columns: auto 1fr;
  gap: 2px 8px;
  font-size: 13px;
}

.stats-grid .label {
  color: var(--el-text-color-secondary);
}

.stats-grid .value {
  text-align: right;
  font-variant-numeric: tabular-nums;
}

.dist-box {
  width: 100%;
  height: 96px;
  resize: none;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  padding: 6px 8px;
  font-size: 12px;
  line-height: 1.5;
  font-family: var(--el-font-family);
  color: var(--el-text-color-primary);
  background: var(--el-fill-color-light);
}
</style>
