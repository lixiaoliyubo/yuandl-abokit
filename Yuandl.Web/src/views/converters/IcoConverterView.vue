<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, onBeforeUnmount, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi } from '@/api/host'
import { extractDropFiles, hasDropFiles, resolveDroppedFilePaths } from '@/api/drop'
import {
  ICO_OPEN_FILTER,
  ICO_SAVE_FILTER,
  ICO_SIZES,
  base64ToBytes,
  bytesToBase64,
  encodeIco,
  fileNameOf,
  isSupportedImagePath,
  rasterizeToPng,
  replaceExtension,
} from '@/utils/ico'
import { DocumentChecked, FolderOpened, Switch } from '@element-plus/icons-vue'
defineOptions({ name: "converters-ico" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/icoConverter.ts` 的 `icoConverter` 命名空间下。
 */
const { t } = useI18n()

/**
 * Ico 转换
 * ----------------------------------------------------------------------------
 *
 * **"怎么转"整个在前端**：ICO 容器拼装是纯字节逻辑（`@/utils/ico`），缩放与 PNG 编码走
 * canvas —— 都不触碰系统边界，搬去 C# 只会多两次桥接往返。宿主只提供三件前端做不到的事：
 * 系统文件对话框（`file.pickOpen` / `file.pickSave`）、读文件字节（`file.readBase64`）、
 * 写文件字节（`file.writeBase64`）。
 *
 * 逐字节基准见 `tools/oracle-ico`（**原样编译旧 `IconManager.cs`**）+ `tools/test-ico.mjs`。
 */

const imagePath = ref('')
const selectedSize = ref<number | null>(null)
const previewUrl = ref('')
const busy = ref(false)

// ---------------------------------------------------------------------------
// 预览的拖拽 / 滚轮缩放
// （左键拖动 + 滚轮缩放，下限 0.5、上限"缩放后不超过容器"）。用 CSS transform 实现。
// ---------------------------------------------------------------------------

const stageRef = ref<HTMLElement | null>(null)
const imageRef = ref<HTMLImageElement | null>(null)
const scale = ref(1)
const offset = reactive({ x: 0, y: 0 })
let dragging = false
let dragOrigin = { x: 0, y: 0 }

const imageStyle = computed(() => `transform: translate(${offset.x}px, ${offset.y}px) scale(${scale.value})`)

/** 重置视图。 */
function resetView(): void {
  scale.value = 1
  offset.x = 0
  offset.y = 0
}

/** 响应图片鼠标 Down 事件。 */
function onImageMouseDown(event: MouseEvent): void {
  dragging = true
  dragOrigin = { x: event.clientX - offset.x, y: event.clientY - offset.y }
  window.addEventListener('mousemove', onWindowMouseMove)
  window.addEventListener('mouseup', onWindowMouseUp)
}

/** 响应窗口鼠标移动事件。 */
function onWindowMouseMove(event: MouseEvent): void {
  if (!dragging) {
    return
  }
  offset.x = event.clientX - dragOrigin.x
  offset.y = event.clientY - dragOrigin.y
}

/** 响应窗口鼠标 Up 事件。 */
function onWindowMouseUp(): void {
  dragging = false
  window.removeEventListener('mousemove', onWindowMouseMove)
  window.removeEventListener('mouseup', onWindowMouseUp)
}

/** 响应滚动事件。 */
function onWheel(event: WheelEvent): void {
  const stage = stageRef.value
  const image = imageRef.value
  if (!stage || !image || !image.offsetWidth || !image.offsetHeight) {
    return
  }

  // delta 系数取 0.001；
  // WPF 的 e.Delta 向上滚为正，浏览器的 deltaY 向下滚为正 —— 取反才是同一方向。
  const delta = -event.deltaY * 0.001
  const next = scale.value + delta
  if (next < 0.5) {
    return
  }

  // 上限："缩放后不超过容器"
  const maxScale = Math.max(1, Math.min(stage.clientWidth / image.offsetWidth, stage.clientHeight / image.offsetHeight))
  if (next > maxScale) {
    return
  }

  // 以鼠标位置为锚点缩放
  const rect = stage.getBoundingClientRect()
  const anchorX = event.clientX - rect.left - offset.x
  const anchorY = event.clientY - rect.top - offset.y
  const ratio = next / scale.value
  offset.x -= anchorX * (ratio - 1)
  offset.y -= anchorY * (ratio - 1)
  scale.value = next
}

// ---------------------------------------------------------------------------
// 拖拽投放（路径只能由宿主回填，见 README §6.48）
// 高亮用**嵌套计数**：dragenter/dragleave 会随子元素穿梭成对触发，
// 只用一个布尔会在进出子元素时闪烁。
// ---------------------------------------------------------------------------

const dragDepth = ref(0)
const dragOver = computed(() => dragDepth.value > 0)

/** 响应拖拽回车事件。 */
function onDragEnter(event: DragEvent): void {
  if (!hasDropFiles(event)) {
    return
  }
  dragDepth.value += 1
}

/** 响应拖拽超出事件。 */
function onDragOver(event: DragEvent): void {
  if (hasDropFiles(event)) {
    event.preventDefault()
  }
}

/** 响应拖拽离开事件。 */
function onDragLeave(): void {
  if (dragDepth.value > 0) {
    dragDepth.value -= 1
  }
}

/** 响应丢弃事件。 */
async function onDrop(event: DragEvent): Promise<void> {
  const wasOver = dragDepth.value > 0
  dragDepth.value = 0
  if (!wasOver) {
    return
  }

  event.preventDefault()

  const files = extractDropFiles(event)
  if (!files.length) {
    return
  }

  const paths = await resolveDroppedFilePaths(files)
  const path = paths[0]
  if (!path) {
    return
  }

  // 只接受这四种格式，其余弹警告
  if (!isSupportedImagePath(path)) {
    ElMessage.warning(t('pages.icoConverter.unsupportedFormat'))
    return
  }

  // 还要求文件存在，不存在时**静默返回**（不提示）
  const info = await hostApi.file.exists(path)
  if (!info.exists) {
    return
  }

  await loadImage(path)
}

// ---------------------------------------------------------------------------
// 载入 / 转换
// ---------------------------------------------------------------------------

/**
 * 异常转可读文本。
 *
 * 🔴 `utils/ico.ts` 抛出的错误用**词条 key** 作 message（如
 *    `pages.icoConverter.errPngEncodeFailed`）—— 这里按 key 翻译，
 *    其余异常（宿主返回的原始原因）原样透出给用户排查。
 */
function describe(cause: unknown): string {
  const message = formatHostError(cause)
  return message.startsWith('pages.') ? t(message) : message
}

/** 加载图片。 */
async function loadImage(path: string): Promise<void> {
  try {
    const result = await hostApi.file.readBase64(path)
    imagePath.value = result.path
    previewUrl.value = `data:${result.mimeType};base64,${result.base64}`
    resetView()
  } catch (cause) {
    ElMessage.error(t('pages.icoConverter.failed', { msg: describe(cause) }))
  }
}

/** 响应选择图片事件。 */
async function onSelectImage(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.icoConverter.pickImageTitle'),
      filter: ICO_OPEN_FILTER,
    })
    if (picked.canceled || !picked.paths?.length) {
      return
    }
    await loadImage(picked.paths[0]!)
  } catch (cause) {
    ElMessage.error(t('pages.icoConverter.failed', { msg: describe(cause) }))
  }
}

/** 响应路径提交事件。 */
async function onPathCommit(): Promise<void> {
  const path = imagePath.value.trim()
  if (!path) {
    previewUrl.value = ''
    return
  }
  if (!isSupportedImagePath(path)) {
    ElMessage.warning(t('pages.icoConverter.unsupportedFormat'))
    return
  }
  await loadImage(path)
}

/** 转换到目标位置。 */
async function convertInto(targetPath: string): Promise<void> {
  const size = selectedSize.value
  if (!size) {
    return
  }

  busy.value = true
  try {
    const source = await hostApi.file.readBase64(imagePath.value)
    const blob = new Blob([base64ToBytes(source.base64)], { type: source.mimeType || 'image/png' })
    const png = await rasterizeToPng(blob, size)
    const ico = encodeIco(png, size)

    const written = await hostApi.file.writeBase64(targetPath, bytesToBase64(ico))

    // 落盘字节数必须与内存里的一致 —— 少写一个字节的 ICO 是打不开的
    if (written.length !== ico.length) {
      throw new Error(
        t('pages.icoConverter.byteMismatch', { written: written.length, expected: ico.length }),
      )
    }

    ElMessage.success(t('pages.icoConverter.converted', { path: written.path }))
  } catch (cause) {
    // 失败时如实报错
    ElMessage.error(t('pages.icoConverter.failed', { msg: describe(cause) }))
  } finally {
    busy.value = false
  }
}

/** "转换"：输出到**源图同目录同名** `.ico`。 */
async function onConvert(): Promise<void> {
  if (!imagePath.value) {
    ElMessage.warning(t('pages.icoConverter.pickFileFirst'))
    return
  }
  if (!selectedSize.value) {
    ElMessage.warning(t('pages.icoConverter.pickSizeFirst'))
    return
  }
  await convertInto(replaceExtension(imagePath.value, '.ico'))
}

/** 响应保存 As 事件。 */
async function onSaveAs(): Promise<void> {
  if (!imagePath.value) {
    ElMessage.warning(t('pages.icoConverter.pickFileFirst'))
    return
  }
  if (!selectedSize.value) {
    ElMessage.warning(t('pages.icoConverter.pickSizeFirst'))
    return
  }

  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.icoConverter.saveIcoTitle'),
      filter: ICO_SAVE_FILTER,
      fileName: replaceExtension(fileNameOf(imagePath.value), '.ico'),
    })
    if (picked.canceled || !picked.path) {
      return
    }
    await convertInto(picked.path)
  } catch (cause) {
    ElMessage.error(t('pages.icoConverter.failed', { msg: describe(cause) }))
  }
}

onBeforeUnmount(() => {
  window.removeEventListener('mousemove', onWindowMouseMove)
  window.removeEventListener('mouseup', onWindowMouseUp)
})
</script>

<template>
  <div class="ico">
    <el-card shadow="never" class="ico__toolbar">
      <div class="ico__bar">
        <el-input
          v-model="imagePath"
          class="ico__path"
          :placeholder="$t('pages.icoConverter.pathPlaceholder')"
          clearable
          @change="onPathCommit"
        />
        <el-button type="warning" :icon="FolderOpened" @click="onSelectImage">{{ $t('pages.icoConverter.pickImage') }}</el-button>
        <el-select v-model="selectedSize" class="ico__size" :placeholder="$t('pages.icoConverter.sizeSelect')">
          <el-option v-for="size in ICO_SIZES" :key="size" :label="`${size}x${size}`" :value="size" />
        </el-select>
        <el-button type="primary" :loading="busy" :icon="Switch" @click="onConvert">{{ $t('pages.icoConverter.convert') }}</el-button>
        <el-button :disabled="busy" :icon="DocumentChecked" @click="onSaveAs">{{ $t('pages.icoConverter.saveAs') }}</el-button>
      </div>
    </el-card>

    <div
      ref="stageRef"
      class="ico__stage"
      :class="{ 'is-over': dragOver, 'is-empty': !previewUrl }"
      @dragenter="onDragEnter"
      @dragover="onDragOver"
      @dragleave="onDragLeave"
      @drop="onDrop"
    >
      <img
        v-if="previewUrl"
        ref="imageRef"
        class="ico__image"
        :src="previewUrl"
        :style="imageStyle"
        :alt="$t('pages.icoConverter.previewAlt')"
        @mousedown.prevent="onImageMouseDown"
        @wheel.prevent="onWheel"
      />
      <div v-else class="ico__hint">
        <p>{{ $t('pages.icoConverter.dropHint') }}</p>
        <p class="ico__hint-sub">{{ $t('pages.icoConverter.dropHintSub') }}</p>
      </div>
    </div>

    <div class="ico__status">
      <span v-if="previewUrl" class="ico__status-item">
        {{ $t('pages.icoConverter.statusSize', { size: selectedSize ? `${selectedSize}x${selectedSize}` : $t('pages.icoConverter.sizeUnset') }) }}
      </span>
      <span v-if="previewUrl" class="ico__status-item">
        {{ $t('pages.icoConverter.statusZoom', { scale: Math.round(scale * 100) }) }}
      </span>
      <span v-if="previewUrl" class="ico__status-item">
        {{ $t('pages.icoConverter.statusOutput', { path: replaceExtension(imagePath, '.ico') }) }}
      </span>
    </div>
  </div>
</template>

<style scoped lang="scss">
.ico {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.ico__bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.ico__path {
  width: 320px;
}

.ico__size {
  width: 150px;
}

/* 预览区：虚线边框 + 棋盘底纹 */
.ico__stage {
  position: relative;
  flex: 1;
  min-height: 0;
  overflow: hidden;
  border: 4px dashed var(--el-border-color);
  border-radius: 6px;
  background-color: var(--el-fill-color-blank);
  background-image:
    linear-gradient(45deg, var(--el-fill-color) 25%, transparent 25%, transparent 75%, var(--el-fill-color) 75%),
    linear-gradient(45deg, var(--el-fill-color) 25%, transparent 25%, transparent 75%, var(--el-fill-color) 75%);
  background-size: 20px 20px;
  background-position:
    0 0,
    10px 10px;
  transition: border-color 0.15s, background-color 0.15s;
}

.ico__stage.is-over {
  border-color: var(--el-color-primary);
  background-color: var(--el-color-primary-light-9);
}

.ico__stage.is-empty {
  display: flex;
  align-items: center;
  justify-content: center;
}

.ico__hint {
  text-align: center;
  color: var(--el-text-color-secondary);
  user-select: none;
}

.ico__hint p {
  margin: 0;
}

.ico__hint-sub {
  margin-top: 6px !important;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

/* 原始尺寸，最大 300×300 */
.ico__image {
  position: absolute;
  top: 40px;
  left: 40px;
  max-width: 300px;
  max-height: 300px;
  transform-origin: 0 0;
  cursor: move;
  user-select: none;
  -webkit-user-drag: none;
}

.ico__status {
  display: flex;
  gap: 16px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  min-height: 18px;
}

.ico__status-item {
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
</style>
