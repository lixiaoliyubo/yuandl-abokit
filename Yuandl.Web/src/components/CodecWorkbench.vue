<script setup lang="ts">
import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { CodecMode } from '@/utils/codec'
import { CopyDocument, Delete, DocumentCopy, FolderOpened, Top } from '@element-plus/icons-vue'
import { copyText } from '@/api/web'

/**
 * 编解码工作台（通用组件）
 * ----------------------------------------------------------------------------
 * URL / HTML / 字符串转义三个页面共用本组件，各页面只提供自己的转换函数。
 */

interface Props {
  /** 转换函数；抛出的错误会被捕获并展示 */
  transform: (input: string, mode: CodecMode) => string
  /** 编码方向按钮文案 */
  encodeLabel?: string
  /** 解码方向按钮文案 */
  decodeLabel?: string
  /** 输入框占位提示 */
  placeholder?: string
}

const props = defineProps<Props>()

const { t } = useI18n()

/**
 * 方向按钮 / 占位提示的取值。
 * 🔴 调用方（三个页面）传自己的措辞（"转义"/"反转义" vs "编码"/"解码"），
 *    没传时回落到组件自带的通用措辞 —— 都从词条表取，随界面语言切换。
 */
const encodeLabel = computed(() => props.encodeLabel ?? t('pages.codecWorkbench.encode'))
const decodeLabel = computed(() => props.decodeLabel ?? t('pages.codecWorkbench.decode'))
const placeholder = computed(() => props.placeholder ?? t('pages.codecWorkbench.placeholder'))

const mode = ref<CodecMode>('encode')
const input = ref('')
const output = ref('')
const error = ref('')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasOutput = computed(() => output.value.length > 0)

/** 输入或模式变化即重算 */
watch([input, mode], runTransform)

/** 运行转换。 */
function runTransform(): void {
  if (!input.value) {
    output.value = ''
    error.value = ''
    return
  }

  try {
    output.value = props.transform(input.value, mode.value)
    error.value = ''
  } catch (cause: unknown) {
    // 错误不能当结果返回 —— 否则用户无从分辨"解码成功但结果恰好是这句话"
    output.value = ''
    error.value = cause instanceof Error ? cause.message : String(cause)
  }
}

/** 复制输出。 */
async function copyOutput(): Promise<void> {
  if (!hasOutput.value) {
    return
  }

  try {
    if (nativeBridgeAvailable.value) {
      await copyText(output.value)
    } else {
      await navigator.clipboard.writeText(output.value)
    }
    ElMessage.success(t('pages.codecWorkbench.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.codecWorkbench.copyFailed', { msg: cause instanceof Error ? cause.message : String(cause) }))
  }
}

/** 粘贴输入。 */
async function pasteInput(): Promise<void> {
  try {
    if (nativeBridgeAvailable.value) {
      const result = await hostApi.native.readClipboardText()
      input.value = result.text
    } else {
      input.value = await navigator.clipboard.readText()
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.codecWorkbench.pasteFailed', { msg: cause instanceof Error ? cause.message : String(cause) }))
  }
}

/** 打开文件。 */
async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning(t('pages.codecWorkbench.notInHost'))
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.codecWorkbench.pickTextFile'),
      filter: t('pages.codecWorkbench.pickTextFilter'),
    })

    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(t('pages.codecWorkbench.readOk', { path: file.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.codecWorkbench.readFailed', { msg: cause instanceof Error ? cause.message : String(cause) }))
  }
}

/** 把结果回填到输入（连续操作如"解码再编码"时很省事） */
function useOutputAsInput(): void {
  input.value = output.value
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="codec" v-drop-load="dropLoad">
    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="mode">
          <el-radio-button value="encode">{{ encodeLabel }}</el-radio-button>
          <el-radio-button value="decode">{{ decodeLabel }}</el-radio-button>
        </el-radio-group>

        <div class="actions">
          <!-- 页面级动作条统一用默认尺寸（与其它页头部一致）；
               子面板头部（.pane-actions）的次级按钮才用 size="small" -->
          <el-button :disabled="!hasOutput" :icon="CopyDocument" @click="copyOutput">
            {{ $t('pages.codecWorkbench.copyResult') }}
          </el-button>
          <el-button :disabled="!hasOutput" :icon="Top" @click="useOutputAsInput">
            {{ $t('pages.codecWorkbench.resultToInput') }}
          </el-button>
          <el-button :disabled="!input && !output" :icon="Delete" @click="clearAll">
            {{ $t('pages.codecWorkbench.clear') }}
          </el-button>
        </div>
      </div>

      <div class="panes">
        <div class="pane">
          <div class="pane-header">
            <span class="pane-title">{{ $t('pages.codecWorkbench.input') }}</span>
            <span class="pane-actions">
              <el-button size="small" text :icon="DocumentCopy" @click="pasteInput">
                {{ $t('pages.codecWorkbench.paste') }}
              </el-button>
              <el-button
                size="small"
                text
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="openFile"
              >
                {{ $t('pages.codecWorkbench.openFile') }}
              </el-button>
            </span>
          </div>
          <el-input
            v-model="input"
            class="editor"
            type="textarea"
            resize="none"
            :placeholder="placeholder"
          />
        </div>

        <div class="pane">
          <div class="pane-header">
            <span class="pane-title">{{ $t('pages.codecWorkbench.result') }}</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">
                {{ $t('pages.codecWorkbench.charCount', { chars: output.length }) }}
              </el-tag>
            </span>
          </div>
          <el-input
            class="editor"
            type="textarea"
            resize="none"
            readonly
            :model-value="output"
            :placeholder="$t('pages.codecWorkbench.resultPlaceholder')"
          />
        </div>
      </div>

      <el-alert
        v-if="error"
        class="error"
        type="error"
        :closable="false"
        show-icon
        :title="$t('pages.codecWorkbench.convertFailed')"
        :description="error"
      />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.codec {
  height: 100%;

  /*
   * 🔴 卡片必须自己撑满，否则 .el-card 是内容自适应高度，
   *    body 的 height:100% 解析不出，输入框会缩成默认 2 行。
   */
  :deep(> .el-card) {
    height: 100%;
    display: flex;
    flex-direction: column;
  }

  :deep(> .el-card > .el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 14px;
    flex: 1;
    min-height: 0;
    box-sizing: border-box;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.actions {
  display: flex;
  gap: 8px;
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
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 6px;
  min-height: 24px;
}

.pane-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.pane-actions {
  display: flex;
  align-items: center;
  gap: 4px;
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

.error {
  flex-shrink: 0;
}
</style>
