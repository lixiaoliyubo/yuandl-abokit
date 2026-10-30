<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { gzipCompress, gzipDecompress, compressionPercentage, INVALID_GZIP } from '@/utils/gzipCodec'
import { CopyDocument, Delete, DocumentCopy, FolderOpened, Top } from '@element-plus/icons-vue'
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

const { t } = useI18n()

const isCompressMode = ref(true)
const input = ref('')
const output = ref('')
const ratio = ref<number | null>(null)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => input.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

/**
 * 原生文件对话框的 filter。
 *
 * 🔴 宿主要求「描述|通配符」交替的格式，而 `|` 又是 vue-i18n 的复数分隔符 ——
 *    所以词条里**不存 `|`**，这里用 `join('|')` 拼回去。
 */
const pickFilter = computed(() =>
  [
    t('pages.gzipCodec.pickFilterAll'), t('pages.gzipCodec.pickFilterAllPattern'),
    t('pages.gzipCodec.pickFilterText'), t('pages.gzipCodec.pickFilterTextPattern'),
    t('pages.gzipCodec.pickFilterJson'), t('pages.gzipCodec.pickFilterJsonPattern'),
  ].join('|'),
)

watch([input, isCompressMode], run)

/** 运行目标。 */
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
  // 解压失败：工具返回的是占位串（不是抛异常）—— 这里换成译文提示
  if (result === INVALID_GZIP) {
    output.value = ''
    ratio.value = null
    ElMessage.error(t('pages.gzipCodec.invalidGzip'))
    return
  }
  output.value = result
  ratio.value = compressionPercentage(result.length, input.value.length)
}

/** 复制输出。 */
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
    ElMessage.success(t('pages.gzipCodec.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.gzipCodec.copyFailed', { msg: formatHostError(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    input.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(t('pages.gzipCodec.pasteFailed', { msg: formatHostError(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.gzipCodec.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.gzipCodec.pickTitle'),
      filter: pickFilter.value,
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.gzipCodec.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.gzipCodec.readFailed', { msg: formatHostError(cause) }))
  }
}

/** 使用输出 As 输入。 */
function useOutputAsInput(): void {
  if (hasOutput.value) {
    input.value = output.value
  }
}

/** 清空全部。 */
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
        <span class="option-label">{{ t('pages.gzipCodec.mode') }}</span>
        <el-radio-group v-model="isCompressMode">
          <el-radio-button :value="true">{{ t('pages.gzipCodec.compress') }}</el-radio-button>
          <el-radio-button :value="false">{{ t('pages.gzipCodec.decompress') }}</el-radio-button>
        </el-radio-group>

        <el-tag v-if="isCompressMode" size="small" effect="plain">
          {{ t('pages.gzipCodec.outputIsBase64') }}
        </el-tag>

        <div class="option-actions">
          <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
          <el-button text :disabled="!hasOutput" :icon="Top" @click="useOutputAsInput">{{ t('pages.gzipCodec.resultToInput') }}</el-button>
          <el-button text :disabled="!input && !output" :icon="Delete" @click="clearAll">{{ t('pages.gzipCodec.clear') }}</el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ isCompressMode ? t('pages.gzipCodec.plainText') : t('pages.gzipCodec.base64Data') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ t('pages.gzipCodec.charCount', { count: input.length }) }}</el-tag>
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">{{ t('pages.gzipCodec.paste') }}</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" :icon="FolderOpened" @click="openFile">
                {{ t('pages.gzipCodec.openFile') }}
              </el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="input"
          class="editor"
          type="textarea"
          resize="none"
          :placeholder="isCompressMode ? t('pages.gzipCodec.inputPlaceholderCompress') : t('pages.gzipCodec.inputPlaceholderDecompress')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ isCompressMode ? t('pages.gzipCodec.base64Data') : t('pages.gzipCodec.decompressResult') }}</span>
            <span class="pane-actions">
              <el-tag
                v-if="ratio !== null && hasOutput"
                size="small"
                :type="ratio >= 0 ? 'success' : 'warning'"
                effect="plain"
              >
                {{ isCompressMode ? t('pages.gzipCodec.ratioCompress') : t('pages.gzipCodec.ratioDecompress') }} {{ ratio.toFixed(2) }}%
              </el-tag>
              <el-button size="small" text :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">{{ t('pages.gzipCodec.copy') }}</el-button>
            </span>
          </div>
        </template>
        <el-input
          class="editor"
          type="textarea"
          resize="none"
          readonly
          :model-value="output"
          :placeholder="t('pages.gzipCodec.outputPlaceholder')"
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
  font-size: var(--yd-font-xs);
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
  /* 英文标题更长（如 Base64 (GZip data)）—— 允许折行，别把动作条挤出去 */
  min-width: 0;
  word-break: break-word;
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
  flex-wrap: wrap;
  justify-content: flex-end;
  flex-shrink: 0;
}

.editor {
  flex: 1;
  min-height: 0;

  :deep(.el-textarea__inner) {
    height: 100%;
    font-family: var(--el-font-family-mono, monospace);
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}
</style>
