<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'

/**
 * 证书解析
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Encoding/CertificatePage`（XAML + VM 360 行 + CertificateHelper）。
 * 证书解码（X509Certificate2 + ASN.1 扩展解析）在 C# 侧（`file.DecodeCertificate` / `file.ParseCertificateFile`），
 * 前端只做参数收集与结果展示（「加密证书」边界 → 走桥接）。
 *
 * 两个入口（「打开证书文件」按钮 / 拖拽投放）走同一条 C# 路径，与旧实现一致
 * （旧版两个命令都调 `QueueNewConversionFromImageToBase64`）。
 */

const fileBridgeAvailable = isDomainAvailable('file')

/** 旧 `CertificatePageViewModel.AllowedFileExtensions`：`.cer;.crt;.pfx;.pem` */
const ALLOWED_EXTENSIONS = ['.cer', '.crt', '.pfx', '.pem']

const inputValue = ref('')
const passwordValue = ref('')
const outputValue = ref('')
const certificateFile = ref('')

/** 拖拽进入的嵌套层数（dragenter/dragleave 在子元素间穿梭会成对增减，须计数而非布尔） */
const dragDepth = ref(0)
const dragActive = computed(() => dragDepth.value > 0)

let timer: ReturnType<typeof setTimeout> | null = null

function errorText(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

function extensionOf(fileName: string): string {
  const dot = fileName.lastIndexOf('.')
  return dot < 0 ? '' : fileName.slice(dot).toLowerCase()
}

function scheduleDecode(): void {
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => {
    void decode()
  }, 200)
}

async function decode(): Promise<void> {
  if (!inputValue.value) {
    outputValue.value = ''
    return
  }
  try {
    const result = await hostApi.file.decodeCertificate(inputValue.value, passwordValue.value)
    outputValue.value = result.decoded
  } catch (cause: unknown) {
    outputValue.value = `解码失败：${errorText(cause)}`
  }
}

watch([inputValue, passwordValue], scheduleDecode)

/** 读取并解码指定路径的证书（两个入口共用） */
async function loadCertificateFile(path: string): Promise<void> {
  certificateFile.value = path
  const result = await hostApi.file.parseCertificateFile(path)
  inputValue.value = result.raw ?? ''
  outputValue.value = result.decoded
}

async function onOpenFile(): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择证书文件',
      filter:
        '证书文件 (*.crt;*.cer;*.pfx;*.pem)|*.crt;*.cer;*.pfx;*.pem|所有文件 (*.*)|*.*',
    })
    if (picked.canceled || !picked.paths.length) return
    await loadCertificateFile(picked.paths[0])
  } catch (cause: unknown) {
    ElMessage.error(`打开证书失败：${errorText(cause)}`)
  }
}

// ---------------------------------------------------------------------------
// 拖拽投放（迁移自旧 `CertificatePage.xaml` 的 `AllowDrop` + Drop 事件触发
// `DropFilesRectangleCommand`；旧实现只取第一个文件 —— 这里保持一致）
// ---------------------------------------------------------------------------

function onDragEnter(event: DragEvent): void {
  if (!hasDropFiles(event)) return
  dragDepth.value += 1
}

function onDragOver(event: DragEvent): void {
  if (!hasDropFiles(event)) return
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = 'copy'
  }
  dragDepth.value = Math.max(dragDepth.value, 1)
}

function onDragLeave(): void {
  // 不判 hasDropFiles：离开时 types 未必还在，判了会让计数卡住、高亮不灭
  dragDepth.value = Math.max(0, dragDepth.value - 1)
}

async function onDrop(event: DragEvent): Promise<void> {
  dragDepth.value = 0

  const files = extractDropFiles(event)
  if (!files.length) return

  const file = files[0]
  const extension = extensionOf(file.name)
  if (!ALLOWED_EXTENSIONS.includes(extension)) {
    ElMessage.error(
      `无法加载证书：不支持的文件类型 "${extension || file.name}"（仅支持 ${ALLOWED_EXTENSIONS.join(' / ')}）`,
    )
    return
  }

  if (!fileBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  const paths = await resolveDroppedFilePaths([file])
  if (!paths.length) {
    ElMessage.error('无法获取拖入文件的路径，请改用「选择一个证书文件」按钮')
    return
  }

  try {
    await loadCertificateFile(paths[0])
  } catch (cause: unknown) {
    ElMessage.error(`无法加载证书：${errorText(cause)}`)
  }
}

async function copy(text: string): Promise<void> {
  if (!text) return
  try {
    await hostApi.native.copyText(text)
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${errorText(cause)}`)
  }
}

async function paste(): Promise<void> {
  try {
    inputValue.value = (await hostApi.native.readClipboardText()).text
  } catch (cause: unknown) {
    ElMessage.error(`粘贴失败：${errorText(cause)}`)
  }
}
</script>

<template>
  <div class="certificate">
    <el-card shadow="never">
      <!-- 拖拽投放区：对应旧版 `AllowDrop` 的虚线矩形 + 整块铺满的按钮 -->
      <div
        class="drop-zone"
        :class="{ 'is-active': dragActive }"
        @dragenter.prevent="onDragEnter"
        @dragover.prevent="onDragOver"
        @dragleave="onDragLeave"
        @drop.prevent="onDrop"
      >
        <el-button class="drop-button" @click="onOpenFile">选择一个证书文件 CER PFX PEM</el-button>
        <span class="drop-hint">
          或将证书文件（{{ ALLOWED_EXTENSIONS.join(' / ') }}）拖拽到此区域
        </span>
      </div>

      <div v-if="certificateFile" class="file-path" :title="certificateFile">
        {{ certificateFile }}
      </div>

      <div class="io">
        <el-input v-model="inputValue" type="textarea" :rows="8" placeholder="粘贴证书内容（Base64 或 PEM 格式）" />
        <el-input v-model="passwordValue" type="password" :rows="8" placeholder="PFX 私钥密码（可选）" />
      </div>
      <div class="actions">
        <el-button size="small" @click="paste">粘贴</el-button>
        <el-button size="small" @click="copy(inputValue)">复制输入</el-button>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="output-header">
          <span>证书详情</span>
          <el-button size="small" @click="copy(outputValue)">复制</el-button>
        </div>
      </template>
      <el-input v-model="outputValue" type="textarea" :rows="16" readonly class="output" placeholder="解码后的证书详情将显示在这里" />
    </el-card>
  </div>
</template>

<style scoped>
.certificate {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.drop-zone {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  min-height: 140px;
  margin-bottom: 10px;
  border: 2px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  transition: border-color 0.2s, background-color 0.2s;
}

.drop-zone.is-active {
  border-color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

.drop-button {
  min-width: 260px;
  height: 40px;
}

.drop-hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.file-path {
  margin-bottom: 10px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.io {
  display: flex;
  gap: 10px;
}

.io > * {
  flex: 1;
  min-width: 0;
}

.actions {
  margin-top: 8px;
  display: flex;
  gap: 8px;
}

.output-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.output :deep(textarea) {
  font-family: Consolas, monospace;
  font-size: 12px;
}
</style>
