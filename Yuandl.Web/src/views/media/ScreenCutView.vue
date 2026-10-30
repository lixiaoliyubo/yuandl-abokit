<script setup lang="ts">

import { onMounted, onUnmounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'

import { HostCallError, hostApi, isDomainAvailable } from '@/api/host'
import { HostMessageNames, type ScreenCutDonePayload } from '@/api/messages'
import { onHostEvent, formatHostError } from '@/api/bridge'
import { DocumentChecked, FolderOpened, VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "mediaing-screencut" });

/**
 * 截图工具
 * ----------------------------------------------------------------------------
 *
 * 🔴 **链路分工**：全屏覆盖层、冻结快照、按选区抓屏、剪贴板**全部在宿主**
 * （Services/ScreenCut）；本页只做 —— 发起截图、显示成品、选文件 / 存文件。
 *
 * 🔴 **两段用户授权的裁剪**：
 *   · 「OCR 识别」按钮不再出现；
 *   · 右侧文本区（#2 分栏 / #3 文本框 / #4 字号缩放 / #5 右键菜单 / #6 TTS /
 *     #7 复制 / #8 移除换行 / #9 移除空格 / #20 内容控制工具栏可见性）：
 *     用户明确「文本区域不要了，只做截图」→ 整段移除，页面只剩图片区 + 三个按钮。
 *
 * 实现要点：
 *   · 选择/保存图片走 file 域的 PickOpen/ReadBase64/PickSave/WriteBase64；
 *   · 图片拖拽平移改为滚动容器内的按住拖动。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/screenCut.ts`
 *    的 `screenCut` 命名空间下。
 */

const { t } = useI18n()

const nativeBridgeAvailable = isDomainAvailable('native')

/** 左侧图片（data URL）；空表示还没有图 */
const imageUrl = ref('')
/** 成品图的自然尺寸（物理像素） */
const imageSize = ref<{ width: number; height: number } | null>(null)
/** 读取图片文件的在飞状态 */
const imageLoading = ref(false)

/** 截图会话在飞（防连点） */
const beginPending = ref(false)

const imageStage = ref<HTMLDivElement | null>(null)

/** 描述错误。 */
function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message
  return formatHostError(cause)
}

// ----------------------------------------------------------------------------
// 截图（宿主覆盖层）
// ----------------------------------------------------------------------------

async function onStartScreenCut(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.screenCut.noHostBridge'))
    return
  }

  beginPending.value = true
  try {
    await hostApi.screenCut.begin()
  } catch (cause) {
    ElMessage.error(describeError(cause))
  } finally {
    beginPending.value = false
  }
}

/** 响应屏幕剪切 Done 事件。 */
function onScreenCutDone(payload: ScreenCutDonePayload): void {
  // 完成 → 替换当前显示的图 + 提示；保存路径不回填图片
  if (payload.base64) {
    setImage(`data:image/png;base64,${payload.base64}`, payload.width, payload.height)
  }

  // 宿主只回 noticeKey + 参数，文案 100% 归前端词条
  const notice = payload.noticeKey
    ? t(`pages.screenCut.${payload.noticeKey}`, payload.noticeParams ?? {})
    : ''

  if (payload.canceled) {
    ElMessage.warning(notice || t('pages.screenCut.canceled'))
    return
  }

  if (payload.savedPath) {
    ElMessage.success(notice || t('pages.screenCut.savedTo', { path: payload.savedPath }))
    return
  }

  if (notice) {
    ElMessage.success(notice)
  }
}

/** 设置图片。 */
function setImage(url: string, width?: number, height?: number): void {
  imageUrl.value = url
  imageSize.value = width && height ? { width, height } : null
}

// ----------------------------------------------------------------------------
// 图片：选择文件 / 保存文件 / 拖拽平移
// ----------------------------------------------------------------------------

/**
 * 原生文件对话框的过滤器。
 *
 * 🔴 filter 串里的 `|` 必须在这里拼 —— 词条值里直接写 `|` 会被
 *    vue-i18n 当成复数分隔符，整条消息被截断成第一段。
 */
function imageFilter(): string {
  return [t('pages.screenCut.filterImages'), '*.png;*.jpg;*.jpeg;*.bmp', t('pages.screenCut.filterAll'), '*.*'].join('|')
}

/** 响应选择图片事件。 */
async function onSelectImage(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t('pages.screenCut.pickTitle'),
      filter: imageFilter(),
    })
    if (picked.canceled || picked.paths.length === 0) return

    imageLoading.value = true
    const data = await hostApi.file.readBase64(picked.paths[0])
    setImage(`data:${data.mimeType || 'image/png'};base64,${data.base64}`)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  } finally {
    imageLoading.value = false
  }
}

/** 响应保存图片事件。 */
async function onSaveImage(): Promise<void> {
  if (!imageUrl.value) {
    // 旧提示逐字：Notification.Error("友情提示", "图片无效")
    ElMessage.error(t('pages.screenCut.invalidImage'))
    return
  }

  try {
    const picked = await hostApi.file.pickSave({
      title: t('pages.screenCut.saveTitle'),
      filter: imageFilter(),
      fileName: `${Date.now()}.png`,
    })
    if (picked.canceled || !picked.path) return

    const base64 = imageUrl.value.slice(imageUrl.value.indexOf(',') + 1)
    await hostApi.file.writeBase64(picked.path, base64)
    ElMessage.success(t('pages.screenCut.saved'))
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

/** 按住左键拖动 = 平移滚动容器（旧 UIElementMoveManager.DragMove 的等价物） */
let panning = false
let panStart = { x: 0, y: 0, left: 0, top: 0 }

/** 响应图片鼠标 Down 事件。 */
function onImageMouseDown(event: MouseEvent): void {
  const stage = imageStage.value
  if (!stage) return

  panning = true
  panStart = {
    x: event.clientX,
    y: event.clientY,
    left: stage.scrollLeft,
    top: stage.scrollTop,
  }
  window.addEventListener('mousemove', onImageMouseMove)
  window.addEventListener('mouseup', onImageMouseUp)
}

/** 响应图片鼠标移动事件。 */
function onImageMouseMove(event: MouseEvent): void {
  if (!panning) return
  const stage = imageStage.value
  if (!stage) return

  stage.scrollLeft = panStart.left - (event.clientX - panStart.x)
  stage.scrollTop = panStart.top - (event.clientY - panStart.y)
}

/** 响应图片鼠标 Up 事件。 */
function onImageMouseUp(): void {
  panning = false
  window.removeEventListener('mousemove', onImageMouseMove)
  window.removeEventListener('mouseup', onImageMouseUp)
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(onHostEvent<ScreenCutDonePayload>(HostMessageNames.ScreenCutDone, onScreenCutDone))

  if (!nativeBridgeAvailable) return

  try {
    // 页面重挂时对齐：覆盖层若还开着，提示用户去屏幕上完成框选
    const state = await hostApi.screenCut.state()
    if (state.active) {
      ElMessage.info(t('pages.screenCut.overlayActive'))
    }
  } catch {
    // 状态查询失败不影响本页可用性
  }
})

onUnmounted(() => {
  for (const dispose of disposers) dispose()

  if (nativeBridgeAvailable) {
    void hostApi.screenCut.reset().catch(() => {})
  }
})
</script>

<template>
  <div class="screencut">
    <!-- 图片显示区（原始像素 1:1 + 可滚动 + 按住拖动平移） -->
    <section class="pane-image">
      <div ref="imageStage" class="image-stage" @mousedown="onImageMouseDown">
        <el-empty v-if="!imageUrl" class="empty" :description="t('pages.screenCut.emptyTitle')">
          <template #description>
            <p>{{ t('pages.screenCut.emptyTitle') }}</p>
            <p class="muted">{{ t('pages.screenCut.emptyHint') }}</p>
          </template>
        </el-empty>
        <img
          v-else
          :src="imageUrl"
          :alt="t('pages.screenCut.imageAlt')"
          draggable="false"
          class="image"
          :style="imageSize ? { width: `${imageSize.width}px` } : undefined"
        />
      </div>
    </section>

    <!-- 底部按钮（旧 80px 行）：OCR 识别按钮已随 PaddleOCRSharp 裁掉；
         右侧文本区已按用户授权整段移除（只做截图） -->
    <div class="screencut-actions">
      <el-button type="warning" :loading="imageLoading" :icon="FolderOpened" @click="onSelectImage">{{ t('pages.screenCut.pickFile') }}</el-button>
      <el-button type="danger" :icon="DocumentChecked" @click="onSaveImage">{{ t('pages.screenCut.saveFile') }}</el-button>
      <el-button type="primary" :loading="beginPending" :icon="VideoPlay" @click="onStartScreenCut">{{ t('pages.screenCut.start') }}</el-button>
    </div>
  </div>
</template>

<style scoped lang="scss">
.screencut {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.pane-image {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.image-stage {
  flex: 1;
  min-height: 0;
  overflow: auto;
  border: 1px solid var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
  display: flex;
  align-items: flex-start;
  justify-content: flex-start;
  cursor: grab;
}

.image-stage:active {
  cursor: grabbing;
}

/* 空态居中：stage 本身是 flex-start 对齐（1:1 图片平移需要顶左），空态用 margin:auto 居中 */
.empty {
  margin: auto;
}

.image {
  display: block;
  max-width: none;
  user-select: none;
}

.screencut-actions {
  flex: 0 0 auto;
  display: flex;
  justify-content: center;
  gap: 10px;
  padding: 6px 0 2px;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}
</style>
