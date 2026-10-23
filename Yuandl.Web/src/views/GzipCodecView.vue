<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { gzipCompress, gzipDecompress, compressionPercentage } from '@/utils/gzipCodec'
defineOptions({ name: "encoding-gzip" });

/**
 * GZip 压缩 / 解压
 * ----------------------------------------------------------------------------
 *
 * 输入即转换；压缩结果是 **GZip 字节的 Base64**。
 * 实现用浏览器原生的 `CompressionStream` / `DecompressionStream`，零依赖。
 *
 * 两点说明：
 *   · 空输入不产出"空串的 gzip"；
 *   · 显示压缩率。
 */

const isCompressMode = ref(true)
const input = ref('')
const output = ref('')
const ratio = ref<number | null>(null)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

watch([input, isCompressMode], run)

async function run(): Promise<void> {
  if (!input.value) {
    output.value = ''
    ratio.value = null
    return
  }

  if (isCompressMode.value) {
    const result = await gzipCompress(input.value)
    output.value = result
    ratio.value = compressionPercentage(input.value.length, result.length)
    return
  }

  const result = await gzipDecompress(input.value)
  output.value = result
  ratio.value = compressionPercentage(result.length, input.value.length)
}

async function copyOutput(): Promise<void> {
  if (!hasOutput.value) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(output.value)
    } else {
      await navigator.clipboard.writeText(output.value)
    }
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择文件',
      filter: '所有文件 (*.*)|*.*|文本文件 (*.txt)|*.txt|JSON 文件 (*.json)|*.json',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function useOutputAsInput(): void {
  if (hasOutput.value) {
    input.value = output.value
  }
}

function clearAll(): void {
  input.value = ''
  output.value = ''
  ratio.value = null
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="gzip-codec" v-drop-load="dropLoad">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <span class="option-label">模式</span>
        <el-radio-group v-model="isCompressMode">
          <el-radio-button :value="true">压缩</el-radio-button>
          <el-radio-button :value="false">解压缩</el-radio-button>
        </el-radio-group>

        <el-tag v-if="isCompressMode" size="small" effect="plain">
          输出为 GZip 字节的 Base64
        </el-tag>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button text :disabled="!hasOutput" @click="useOutputAsInput">结果 → 输入</el-button>
          <el-button text :disabled="!input && !output" @click="clearAll">清空</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ isCompressMode ? '原文' : 'Base64（GZip 数据）' }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ input.length }} 字符</el-tag>
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="input"
          class="editor"
          type="textarea"
          resize="none"
          :placeholder="isCompressMode ? '输入待压缩的文本' : '粘贴 GZip 数据的 Base64'"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ isCompressMode ? 'Base64（GZip 数据）' : '解压结果' }}</span>
            <span class="pane-actions">
              <el-tag
                v-if="ratio !== null && hasOutput"
                size="small"
                :type="ratio >= 0 ? 'success' : 'warning'"
                effect="plain"
              >
                {{ isCompressMode ? '压缩率' : '体积变化' }} {{ ratio.toFixed(2) }}%
              </el-tag>
              <el-button size="small" text :disabled="!hasOutput" @click="copyOutput">复制</el-button>
            </span>
          </div>
        </template>
        <el-input
          class="editor"
          type="textarea"
          resize="none"
          readonly
          :model-value="output"
          placeholder="结果显示在这里"
        />
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.gzip-codec {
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

.option-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.option-label {
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.option-actions {
  display: flex;
  gap: 4px;
  margin-left: auto;
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  min-height: 24px;
}

.pane-title {
  font-weight: 600;
  white-space: nowrap;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-wrap: wrap;
  justify-content: flex-end;
}

.editor {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
    font-family: var(--el-font-family-mono, monospace);
    font-size: 12px;
    line-height: 1.6;
  }
}
</style>
