<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import type { CodecMode } from '@/utils/codec'

/**
 * 编解码工作台（通用组件）
 * ----------------------------------------------------------------------------
 * 三个迁移页面（URL / HTML / 字符串转义）在旧工程里是**三份几乎逐行相同**的
 * ViewModel + XAML，差异只有"调用哪个 Helper"。迁移时把这个共性抽成组件，
 * 各页面只提供自己的转换函数。
 */

interface Props {
  /** 转换函数；抛出的错误会被捕获并展示（而不是像旧实现那样把异常消息当结果返回） */
  transform: (input: string, mode: CodecMode) => string
  /** 编码方向按钮文案 */
  encodeLabel?: string
  /** 解码方向按钮文案 */
  decodeLabel?: string
  /** 输入框占位提示 */
  placeholder?: string
}

const props = withDefaults(defineProps<Props>(), {
  encodeLabel: '编码',
  decodeLabel: '解码',
  placeholder: '输入内容，自动转换',
})

const mode = ref<CodecMode>('encode')
const input = ref('')
const output = ref('')
const error = ref('')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasOutput = computed(() => output.value.length > 0)

/** 输入或模式变化即重算 —— 与旧实现"输入即转换"的体验一致 */
watch([input, mode], runTransform)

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
    // 旧实现把异常消息**当成结果**返回，用户无从分辨"解码成功但结果恰好是这句话"
    output.value = ''
    error.value = cause instanceof Error ? cause.message : String(cause)
  }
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
    ElMessage.success('已复制到剪贴板')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

async function pasteInput(): Promise<void> {
  try {
    if (nativeBridgeAvailable.value) {
      const result = await hostApi.native.readClipboardText()
      input.value = result.text
    } else {
      input.value = await navigator.clipboard.readText()
    }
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
      title: '选择文本文件',
      filter:
        '文本文件 (*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql)|*.txt;*.md;*.json;*.xml;*.js;*.ts;*.cs;*.sql|所有文件 (*.*)|*.*',
    })

    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readText(picked.paths[0])
    input.value = file.text
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取文件失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 把结果回填到输入 —— 旧版没有，但连续操作（如"解码再编码"）时很省事 */
function useOutputAsInput(): void {
  input.value = output.value
}

function clearAll(): void {
  input.value = ''
  output.value = ''
  error.value = ''
}
</script>

<template>
  <div class="codec">
    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="mode">
          <el-radio-button value="encode">{{ encodeLabel }}</el-radio-button>
          <el-radio-button value="decode">{{ decodeLabel }}</el-radio-button>
        </el-radio-group>

        <div class="actions">
          <el-button size="small" :disabled="!hasOutput" @click="copyOutput">
            复制结果
          </el-button>
          <el-button size="small" :disabled="!hasOutput" @click="useOutputAsInput">
            结果 → 输入
          </el-button>
          <el-button size="small" :disabled="!input && !output" @click="clearAll">
            清空
          </el-button>
        </div>
      </div>

      <div class="panes">
        <div class="pane">
          <div class="pane-header">
            <span class="pane-title">输入</span>
            <span class="pane-actions">
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button
                size="small"
                text
                :disabled="!fileBridgeAvailable"
                @click="openFile"
              >
                打开文件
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
            <span class="pane-title">结果</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">
                {{ output.length }} 字符
              </el-tag>
            </span>
          </div>
          <el-input
            class="editor"
            type="textarea"
            resize="none"
            readonly
            :model-value="output"
            placeholder="转换结果会显示在这里"
          />
        </div>
      </div>

      <el-alert
        v-if="error"
        class="error"
        type="error"
        :closable="false"
        show-icon
        title="转换失败"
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
  font-size: 13px;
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
    font-size: 12px;
    line-height: 1.6;
  }
}

.error {
  flex-shrink: 0;
}
</style>
