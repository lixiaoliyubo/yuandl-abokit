<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, nowLocalIso } from '@/api/appData'
import { HostCallError, formatHostError } from '@/api/bridge'
import type { ClipboardHistoryDto } from '@/types/host'
import { Camera, Delete, DocumentChecked, Refresh } from '@element-plus/icons-vue'
defineOptions({ name: "utility-clipboard" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/clipboardManager.ts` 的 `clipboardManager` 命名空间下。
 */
const { t } = useI18n()

/**
 * 远程库操作失败的话术。
 *
 * 🔴 不用 `api/appData.ts` 的 `describeDataError` —— 它是给尚未迁移的页面用的，
 *    文案写死在共享层（含中文），本页改走自己的词条。
 */
function dataError(cause: unknown, messageKey: string): string {
  const detail = formatHostError(cause)
  if (cause instanceof HostCallError) {
    if (cause.code === 'DbNotConfigured') {
      return t('pages.clipboardManager.dbNotConfigured', { msg: detail })
    }
    if (cause.code === 'UnknownTable') {
      return t('pages.clipboardManager.unknownTable', { msg: detail })
    }
  }
  return t(`pages.clipboardManager.${messageKey}`, { msg: detail })
}

/**
 * 剪贴板历史
 * ----------------------------------------------------------------------------
 * 核心是剪贴板历史（文本/图片）+ 搜索 + 复制回剪贴板。
 * 简化：文本自动轮询（500ms）；图片用「手动捕获」按钮（避免高频轮询截图的代价）。
 *
 * 🔴 持久化：落**远程库** `ClipboardHistory_Info`
 * （探测时库内有 140 行真实历史）。经宿主通用表桥接 `hostApi.data.*` 读写，
 * 不再使用浏览器 `localStorage`（远程库是唯一权威数据源）。
 * 历史上限 200 条沿用原语义：**保留最新 200 条，多出的最旧行同时从库里删掉**
 * （原实现是 `localStorage` 里 `slice(0, 200)`，库模式下必须显式删除才不会「删了又回来」）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/** 历史上限（沿用原实现） */
const MAX_HISTORY = 200
/** 文本轮询间隔，毫秒 */
const POLL_INTERVAL = 500

/**
 * 「监听剪贴板」开关的持久化键。
 *
 * 🔴 本页是**普通路由组件**（`App.vue` 里没有 `<keep-alive>`），每次离开都会
 *    `onBeforeUnmount` 销毁、切回来时重新 `setup()`。若不落盘，`ref(true)`
 *    会把用户刚关掉的开关又打开 —— 即"关掉监听 → 切页 → 切回仍开启"。
 *    与主题同一套做法：localStorage + try/catch 兜底（见 `stores/theme.ts`）。
 */
const LISTEN_STORAGE_KEY = 'yd-clipboard-listen'

/** 「自动捕获图片」开关持久化键（独立于文本监听：图片轮询走 Base64 传输，代价更高，默认关） */
const IMG_LISTEN_STORAGE_KEY = 'yd-clipboard-img-listen'

/** 读取 Stored Img 正在监听。 */
function readStoredImgListening(): boolean {
  try {
    return localStorage.getItem(IMG_LISTEN_STORAGE_KEY) === '1'
  } catch {
    return false
  }
}

/** 写入 Stored Img 正在监听。 */
function writeStoredImgListening(value: boolean): void {
  try {
    localStorage.setItem(IMG_LISTEN_STORAGE_KEY, value ? '1' : '0')
  } catch {
    /* 忽略 */
  }
}

/** 读取 Stored 正在监听。 */
function readStoredListening(): boolean {
  try {
    const raw = localStorage.getItem(LISTEN_STORAGE_KEY)
    if (raw === '0') return false
    if (raw === '1') return true
  } catch {
    /* localStorage 不可用 → 走默认开启 */
  }
  return true
}

/** 写入 Stored 正在监听。 */
function writeStoredListening(value: boolean): void {
  try {
    localStorage.setItem(LISTEN_STORAGE_KEY, value ? '1' : '0')
  } catch {
    /* 忽略：无持久化能力时降级为「本会话有效」 */
  }
}

const histories = ref<ClipboardHistoryDto[]>([])
const searchKeyword = ref('')
const isListening = ref(readStoredListening())
/** 自动捕获图片（独立开关 + 独立定时器） */
const isImgListening = ref(readStoredImgListening())
const loading = ref(false)

/** 异常转可读文本（宿主错误常带英文原文，原样透出给用户排查） */
function errorText(cause: unknown): string {
  return formatHostError(cause)
}

let lastText = ''
let lastImageBase64 = ''
let timer: ReturnType<typeof setInterval> | null = null
let imgTimer: ReturnType<typeof setInterval> | null = null
/** 轮询重入保护：插入是异步的，500ms 内可能再次触发 */
let polling = false
let imgPolling = false

// 开关变化即落盘，保证跨页面切换后状态一致
watch(isListening, (value) => {
  writeStoredListening(value)
  // 重新打开监听时，避免把"关闭期间复制的旧内容"补记一条：
  // 以当前剪贴板为基准重置去重基线
  if (value) {
    lastText = ''
    lastImageBase64 = ''
  }
})

watch(isImgListening, (value) => {
  writeStoredImgListening(value)
  if (value) lastImageBase64 = ''
})

/** 从远程库加载历史（新→旧） */
async function loadHistory(): Promise<void> {
  loading.value = true
  try {
    const rows = await hostApi.data.list<ClipboardHistoryDto>(APP_TABLES.clipboardHistory)
    histories.value = [...rows].sort((a, b) => b.id - a.id)
  } catch (cause: unknown) {
    histories.value = []
    ElMessage.error(dataError(cause, 'loadFailed'))
  } finally {
    loading.value = false
  }
}

/** 把超过上限的最旧行从库里删掉（返回是否成功） */
async function trimOverflow(): Promise<void> {
  if (histories.value.length <= MAX_HISTORY) return
  const overflow = histories.value.slice(MAX_HISTORY)
  histories.value = histories.value.slice(0, MAX_HISTORY)
  try {
    await hostApi.data.removeMany(
      APP_TABLES.clipboardHistory,
      overflow.map((h) => h.id),
    )
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'trimFailed'))
  }
}

/** 写入一条历史（落库 + 本地前插），失败时提示但不打断轮询 */
async function addHistory(contentType: 'Text' | 'Image', content: string, imageData: string): Promise<void> {
  const createTime = nowLocalIso()
  try {
    const id = await hostApi.data.insert(APP_TABLES.clipboardHistory, {
      contentType,
      content,
      imageData,
      createTime,
    })
    histories.value = [{ id, contentType, content, imageData, createTime }, ...histories.value]
    await trimOverflow()
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'recordFailed'))
  }
}

/** 轮询剪贴板。 */
async function pollClipboard(): Promise<void> {
  if (!nativeBridgeAvailable || !isListening.value || polling) return
  polling = true
  try {
    const r = await hostApi.native.readClipboardText()
    const text = r.text ?? ''
    if (text && text !== lastText) {
      lastText = text
      lastImageBase64 = ''
      await addHistory('Text', text, '')
    }
  } catch {
    /* 剪贴板被占用等异常忽略 */
  } finally {
    polling = false
  }
}

/** 图片自动轮询（2s 间隔，与文本 500ms 分开：Base64 传输代价高） */
async function pollImage(): Promise<void> {
  if (!nativeBridgeAvailable || !isImgListening.value || imgPolling) return
  imgPolling = true
  try {
    const r = await hostApi.native.readClipboardImage()
    const base64 = r.base64 ?? ''
    if (base64 && base64 !== lastImageBase64) {
      lastImageBase64 = base64
      lastText = ''
      await addHistory('Image', '', base64)
    }
  } catch {
    /* 剪贴板被占用等异常忽略 */
  } finally {
    imgPolling = false
  }
}

/** 截取图片。 */
async function captureImage(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.clipboardManager.bridgeUnavailable'))
    return
  }
  try {
    const r = await hostApi.native.readClipboardImage()
    const base64 = r.base64 ?? ''
    if (!base64) {
      ElMessage.warning(t('pages.clipboardManager.noImage'))
      return
    }
    if (base64 !== lastImageBase64) {
      lastImageBase64 = base64
      lastText = ''
      await addHistory('Image', '', base64)
      ElMessage.success(t('pages.clipboardManager.imageCaptured'))
    } else {
      ElMessage.info(t('pages.clipboardManager.imageUnchanged'))
    }
  } catch (cause: unknown) {
    ElMessage.error(t('pages.clipboardManager.captureFailed', { msg: errorText(cause) }))
  }
}

const filtered = computed(() => {
  const q = searchKeyword.value.trim().toLowerCase()
  if (!q) return histories.value
  return histories.value.filter(
    (h) => h.contentType === 'Text' && (h.content ?? '').toLowerCase().includes(q),
  )
})

/** 复制选中的。 */
async function copySelected(h: ClipboardHistoryDto): Promise<void> {
  try {
    if (h.contentType === 'Image' && h.imageData) {
      await hostApi.native.writeClipboardImage(h.imageData)
    } else {
      await hostApi.native.copyText(h.content ?? '')
    }
    ElMessage.success(t('pages.clipboardManager.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.clipboardManager.copyFailed', { msg: errorText(cause) }))
  }
}

/** 删除选中的。 */
async function deleteSelected(h: ClipboardHistoryDto): Promise<void> {
  try {
    await hostApi.data.remove(APP_TABLES.clipboardHistory, h.id)
    histories.value = histories.value.filter((x) => x.id !== h.id)
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'deleteFailed'))
  }
}

/** 清空全部。 */
async function clearAll(): Promise<void> {
  if (histories.value.length === 0) {
    ElMessage.info(t('pages.clipboardManager.noHistory'))
    return
  }
  try {
    await ElMessageBox.confirm(
      t('pages.clipboardManager.confirmClearMessage', { count: histories.value.length }),
      t('pages.clipboardManager.clearHistory'),
      {
        confirmButtonText: t('pages.clipboardManager.confirm'),
        cancelButtonText: t('pages.clipboardManager.cancel'),
        type: 'warning',
      },
    )
  } catch {
    return
  }

  const ids = histories.value.map((h) => h.id)
  try {
    await hostApi.data.removeMany(APP_TABLES.clipboardHistory, ids)
    histories.value = []
    ElMessage.success(t('pages.clipboardManager.cleared'))
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, 'clearFailed'))
  }
}

/** 把某条图片历史另存为 PNG 文件（系统另存为对话框） */
async function saveImage(h: ClipboardHistoryDto): Promise<void> {
  if (!h.imageData) return
  try {
    const pick = await hostApi.file.pickSave({
      title: t('pages.clipboardManager.saveTitle'),
      fileName: t('pages.clipboardManager.saveFileName', { stamp: Date.now() }),
      filter: t('pages.clipboardManager.saveFilter'),
    })
    if (pick.canceled || !pick.path) return
    await hostApi.file.writeBase64(pick.path, h.imageData)
    ElMessage.success(t('pages.clipboardManager.saved', { path: pick.path }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.clipboardManager.saveFailed', { msg: errorText(cause) }))
  }
}

onMounted(() => {
  void loadHistory()
  timer = setInterval(pollClipboard, POLL_INTERVAL)
  if (isImgListening.value) imgTimer = setInterval(pollImage, 2000)
})

watch(isImgListening, (v) => {
  if (v && !imgTimer) imgTimer = setInterval(pollImage, 2000)
  else if (!v && imgTimer) {
    clearInterval(imgTimer)
    imgTimer = null
  }
})

onBeforeUnmount(() => {
  if (timer) clearInterval(timer)
  if (imgTimer) clearInterval(imgTimer)
})
</script>

<template>
  <div class="clipboard-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-switch v-model="isListening" :active-text="$t('pages.clipboardManager.listenClipboard')" />
        <el-switch v-model="isImgListening" :active-text="$t('pages.clipboardManager.autoCaptureImage')" />
        <!-- 页面级动作条统一用默认尺寸：与其它页头部按钮一致 -->
        <el-button :icon="Camera" @click="captureImage">{{ $t('pages.clipboardManager.captureNow') }}</el-button>
        <el-button type="danger" :icon="Delete" @click="clearAll">{{ $t('pages.clipboardManager.clearHistory') }}</el-button>
        <el-button :loading="loading" :icon="Refresh" @click="loadHistory">{{ $t('pages.clipboardManager.refresh') }}</el-button>
        <el-input
          v-model="searchKeyword"
          :placeholder="$t('pages.clipboardManager.searchPlaceholder')"
          clearable
          class="search"
        />
        <span class="count">{{ $t('pages.clipboardManager.totalCount', { count: filtered.length }) }}</span>
      </div>
    </el-card>

    <div v-loading="loading" class="list">
      <div v-for="h in filtered" :key="h.id" class="item" @click="copySelected(h)">
        <template v-if="h.contentType === 'Image'">
          <img
            :src="`data:image/png;base64,${h.imageData ?? ''}`"
            class="thumb"
            :alt="$t('pages.clipboardManager.imageAlt')"
          />
          <span class="type">{{ $t('pages.clipboardManager.imageTypeTag') }}</span>
        </template>
        <template v-else>
          <span class="text">{{ h.content }}</span>
        </template>
        <span class="time">{{ h.createTime }}</span>
        <el-button v-if="h.contentType === 'Image'" size="small" text :icon="DocumentChecked" @click.stop="saveImage(h)">
          {{ $t('pages.clipboardManager.saveAs') }}
        </el-button>
        <el-button size="small" text type="danger" :icon="Delete" @click.stop="deleteSelected(h)">
          {{ $t('pages.clipboardManager.delete') }}
        </el-button>
      </div>
      <el-empty
        v-if="!loading && filtered.length === 0"
        :description="$t('pages.clipboardManager.emptyHistory')"
      />
    </div>
  </div>
</template>

<style scoped lang="scss">
.clipboard-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
}

.search {
  flex: 1;
  max-width: 320px;
  margin-left: auto;
}

.count {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.list {
  flex: 1;
  overflow: auto;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.item {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  cursor: pointer;
  transition: background 0.12s;
}

.item:hover {
  background: var(--el-fill-color-light);
}

.thumb {
  width: 32px;
  height: 32px;
  object-fit: cover;
  border-radius: 3px;
}

.text {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.type {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.time {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
  flex-shrink: 0;
}
</style>
