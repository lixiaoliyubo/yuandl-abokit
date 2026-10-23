<script setup lang="ts">

import type { DropLoadOptions } from '@/directives/dropLoad'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
defineOptions({ name: "encoding-base64" });

/**
 * Base64 加密 / 解密
 * ----------------------------------------------------------------------------
 *
 * 实现要点：
 * - 编码只是 `Convert.ToBase64String` + UTF-8 → Web 侧 `TextEncoder` + `btoa` 完全等价；
 * - 类型判断不用 `data:` 前缀，改为**按 Base64 魔数嗅探**，
 *   更可靠（裸 Base64 也能预览）；
 * - "解密失败"明确报错，而非静默清空输入框；
 * - "图片转 Base64"需要读二进制文件 → 走桥接 `file.ReadBase64`。
 */

const input = ref('')
const imageBase64 = ref('')
const imageMime = ref('image/png')

const fileBridgeAvailable = computed(() => isDomainAvailable('file'))

/** 输入规模（字符数 / 估算字节数），给用户一个体量感知 */
const inputChars = computed(() => input.value.length)

const imageDataUrl = computed(() => {
  const raw = imageBase64.value.trim()
  if (!raw) {
    return ''
  }
  if (raw.startsWith('data:')) {
    return raw
  }
  const mime = imageMime.value || guessMimeFromBase64(raw) || 'image/png'
  return `data:${mime};base64,${raw}`
})

// ---------------------------------------------------------------------------
// 编解码（UTF-8 安全）
// ---------------------------------------------------------------------------
// 直接 btoa(中文) 会抛 InvalidCharacterError —— 必须先经 TextEncoder 转字节，
// 再逐字节转成二进制字符串。分块是为了避免超长文本触发参数数量上限。

const CHUNK_SIZE = 0x8000

function encodeBase64(text: string): string {
  const bytes = new TextEncoder().encode(text)
  let binary = ''
  for (let offset = 0; offset < bytes.length; offset += CHUNK_SIZE) {
    binary += String.fromCharCode(...bytes.subarray(offset, offset + CHUNK_SIZE))
  }
  return btoa(binary)
}

function decodeBase64(base64: string): string {
  const binary = atob(base64.trim())
  const bytes = new Uint8Array(binary.length)
  for (let index = 0; index < binary.length; index += 1) {
    bytes[index] = binary.charCodeAt(index)
  }
  // fatal: true —— 让"不是合法 UTF-8"直接抛错而不是静默产出替换字符
  return new TextDecoder('utf-8', { fatal: true }).decode(bytes)
}

/** 按 Base64 开头的魔数嗅探图片类型（比只看 data: 前缀可靠） */
function guessMimeFromBase64(base64: string): string | null {
  const head = base64.trim().slice(0, 32)
  if (head.startsWith('iVBORw0KGgo')) {
    return 'image/png'
  }
  if (head.startsWith('/9j/')) {
    return 'image/jpeg'
  }
  if (head.startsWith('R0lGOD')) {
    return 'image/gif'
  }
  if (head.startsWith('Qk')) {
    return 'image/bmp'
  }
  if (head.startsWith('UklGR')) {
    return 'image/webp'
  }
  return null
}

function formatBytes(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}

function errorText(error: unknown): string {
  return error instanceof Error ? error.message : String(error)
}

// ---------------------------------------------------------------------------
// 命令
// ---------------------------------------------------------------------------

function doEncode(): void {
  if (!input.value) {
    ElMessage.warning('输入框为空')
    return
  }
  input.value = encodeBase64(input.value)
  ElMessage.success('加密完成')
}

function doDecode(): void {
  if (!input.value.trim()) {
    ElMessage.warning('输入框为空')
    return
  }

  try {
    input.value = decodeBase64(input.value)
    ElMessage.success('解密完成')
  } catch {
    // 原实现此处静默清空输入框，用户不知道发生了什么 —— 改为明确报错且**保留原文**
    ElMessage.error('解密失败：不是合法的 Base64，或解码结果不是 UTF-8 文本')
  }
}

function doBase64ToImage(): void {
  const raw = input.value.trim()
  if (!raw) {
    ElMessage.warning('输入框为空')
    return
  }

  const mime = guessMimeFromBase64(raw)
  if (!mime && !raw.startsWith('data:image/')) {
    ElMessage.warning('未识别出图片格式（仅凭前若干字符判断）')
  }

  imageMime.value = mime ?? 'image/png'
  imageBase64.value = raw
}

async function doImageToBase64(): Promise<void> {
  if (!fileBridgeAvailable.value) {
    ElMessage.warning('当前不在宿主中，无法调用原生文件对话框')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      title: '选择图片',
      filter:
        '图片 (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp|所有文件 (*.*)|*.*',
    })

    if (picked.canceled || picked.paths.length === 0) {
      return
    }

    const file = await hostApi.file.readBase64(picked.paths[0])
    input.value = file.base64
    imageMime.value = file.mimeType
    imageBase64.value = file.base64

    ElMessage.success(`已读取 ${formatBytes(file.length)}（${file.mimeType}）`)
  } catch (error: unknown) {
    ElMessage.error(`读取图片失败：${errorText(error)}`)
  }
}

async function doCopy(): Promise<void> {
  if (!input.value) {
    ElMessage.warning('没有可复制的内容')
    return
  }

  try {
    // 优先走原生剪贴板（不受页面可见性/焦点限制）；不在宿主中则回退浏览器 API
    if (isDomainAvailable('native')) {
      await hostApi.native.copyText(input.value)
    } else {
      await navigator.clipboard.writeText(input.value)
    }
    ElMessage.success('复制成功')
  } catch (error: unknown) {
    ElMessage.error(`复制失败：${errorText(error)}`)
  }
}

function clearAll(): void {
  input.value = ''
  imageBase64.value = ''
}

// 拖入文件载入（v-drop-load，全局指令）：见 directives/dropLoad.ts
const dropLoad: DropLoadOptions = { onLoad: (content) => { input.value = content } }
</script>

<template>
  <div class="b64" v-drop-load="dropLoad">
    <el-card shadow="never">
      <div class="toolbar">
        <el-button type="primary" @click="doEncode">加密</el-button>
        <el-button type="success" @click="doDecode">解密</el-button>
        <el-button type="primary" plain @click="doBase64ToImage">Base64 转图片</el-button>
        <el-button
          type="success"
          plain
          :disabled="!fileBridgeAvailable"
          @click="doImageToBase64"
        >
          图片转 Base64
        </el-button>
        <el-button @click="doCopy">复制</el-button>
        <el-button text @click="clearAll">清空</el-button>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="card-title">文本 / Base64</span>
            <el-tag size="small" effect="plain">{{ inputChars }} 字符</el-tag>
          </div>
        </template>
        <el-input
          v-model="input"
          class="editor"
          type="textarea"
          resize="none"
          placeholder="输入要加密的文本，或粘贴 Base64 后点「解密」"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <span class="card-title">图片预览</span>
        </template>
        <div class="preview">
          <img v-if="imageDataUrl" :src="imageDataUrl" alt="Base64 图片预览" />
          <el-empty v-else description="暂无图片" :image-size="80" />
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.b64 {
  display: flex;
  flex-direction: column;
  gap: 16px;
  height: 100%;
}

.toolbar {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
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
}

.card-title {
  font-weight: 600;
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

.preview {
  flex: 1;
  min-height: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: auto;

  img {
    max-width: 100%;
    max-height: 100%;
    object-fit: contain;
  }
}
</style>
