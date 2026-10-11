<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { formatCss, packAdvCss, packCss } from '@/utils/cssFormat'

/**
 * CSS 格式化 / 压缩
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/DataFormat/CssFormatPage`
 * （XAML 75 + VM 155 + `CssPageHelper` 100 行）。
 *
 * 三个操作、三个开关，与旧版一致：
 *   · **格式化** —— 美化排版（缩进恒为一个制表符，旧版没有缩进宽度选项）
 *   · **压缩**   —— 去掉空白与注释
 *   · **完全压缩** —— 更激进，连最后一条声明的分号也去不掉（旧实现如此）
 *
 * 开关：删除注释 / 属性转小写 / 横向排列。
 *
 * ⚠️ 旧版有个"输入即镜像到输出"的行为（`TextChanged` 里直接把输入赋给输出），
 *    首屏会让两个框显示相同内容，容易误以为已经转换过 —— 这里**去掉了**，
 *    输出框在按下按钮前保持为空。
 */

const cssText = ref('')
const output = ref('')

const removeComments = ref(false)
const toLowerCase = ref(true)
const horizontal = ref(false)

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))
const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))
const hasInput = computed(() => cssText.value.trim().length > 0)
const hasOutput = computed(() => output.value.length > 0)

const SAMPLE_CSS = `/* 卡片样式 */
.card, .panel { MARGIN: 0; }
.card { COLOR: #333; padding: 12px 16px; border-radius: 6px; }
.card:hover { box-shadow: 0 2px 8px rgba(0,0,0,.12); }
@media (max-width: 600px) {
  .card { padding: 8px; }
}`

function toMessage(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

function run(action: 'format' | 'pack' | 'packAdv'): void {
  if (!hasInput.value) {
    ElMessage.warning('请输入 CSS 内容')
    return
  }

  try {
    output.value =
      action === 'format'
        ? formatCss(cssText.value, removeComments.value, horizontal.value, toLowerCase.value)
        : action === 'pack'
          ? packCss(cssText.value, toLowerCase.value, removeComments.value)
          : packAdvCss(cssText.value)

    ElMessage.success(
      action === 'format' ? '格式化完成' : action === 'pack' ? '压缩完成' : '完全压缩完成',
    )
  } catch (cause: unknown) {
    ElMessage.error(`处理失败：${toMessage(cause)}`)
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
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${toMessage(cause)}`)
  }
}

async function pasteInput(): Promise<void> {
  try {
    cssText.value = nativeBridgeAvailable.value
      ? (await hostApi.native.readClipboardText()).text
      : await navigator.clipboard.readText()
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${toMessage(cause)}`)
  }
}

async function openFile(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择 CSS 文件',
      filter: 'CSS 文件 (*.css)|*.css|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || picked.paths.length === 0) {
      return
    }
    const file = await hostApi.file.readText(picked.paths[0])
    cssText.value = file.text
    ElMessage.success(`已读取 ${file.path}`)
  } catch (cause: unknown) {
    ElMessage.error(`读取失败：${toMessage(cause)}`)
  }
}

function useOutputAsInput(): void {
  if (hasOutput.value) {
    cssText.value = output.value
  }
}

function clearAll(): void {
  cssText.value = ''
  output.value = ''
}
</script>

<template>
  <div class="css-format">
    <el-card shadow="never" class="options">
      <div class="option-row">
        <el-checkbox v-model="removeComments">删除注释</el-checkbox>
        <el-checkbox v-model="toLowerCase">属性转小写</el-checkbox>
        <el-checkbox v-model="horizontal">横向排列</el-checkbox>

        <el-divider direction="vertical" />

        <el-button size="small" type="primary" :disabled="!hasInput" @click="run('format')">
          格式化
        </el-button>
        <el-button size="small" type="primary" plain :disabled="!hasInput" @click="run('pack')">
          压缩
        </el-button>
        <el-button size="small" type="warning" plain :disabled="!hasInput" @click="run('packAdv')">
          完全压缩
        </el-button>

        <div class="option-actions">
          <el-button size="small" text :disabled="!hasOutput" @click="copyOutput">复制</el-button>
          <el-button size="small" text :disabled="!hasOutput" @click="useOutputAsInput">
            结果 → 输入
          </el-button>
          <el-button size="small" text :disabled="!cssText && !output" @click="clearAll">
            清空
          </el-button>
        </div>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">输入 CSS</span>
            <span class="pane-actions">
              <el-tag v-if="hasInput" size="small" effect="plain">{{ cssText.length }} 字符</el-tag>
              <el-button size="small" text @click="cssText = SAMPLE_CSS">示例</el-button>
              <el-button size="small" text @click="pasteInput">粘贴</el-button>
              <el-button size="small" text :disabled="!fileBridgeAvailable" @click="openFile">
                打开文件
              </el-button>
            </span>
          </div>
        </template>
        <el-input
          v-model="cssText"
          class="editor"
          type="textarea"
          resize="none"
          placeholder="粘贴 CSS，选择开关后点击「格式化」/「压缩」/「完全压缩」"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">结果</span>
            <span class="pane-actions">
              <el-tag v-if="hasOutput" size="small" effect="plain">{{ output.length }} 字符</el-tag>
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
.css-format {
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
  gap: 10px;
  flex-wrap: wrap;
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
