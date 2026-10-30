<script setup lang="ts">
/**
 * 剪贴板智能识别 —— 识别逻辑在 `utils/clipboardDetect.ts`，本页只负责读剪贴板与跳转。
 *
 * ## 为什么「打开工具」要先复制
 *
 * 目标页（JSON 格式化、JWT 解析…）都没有统一的预填入口，传 query 也没人读。
 * 与其让用户打开一个空页面再自己回来复制，不如**先写进剪贴板**、跳过去直接 Ctrl+V：
 * 行为可预期，且不依赖任何页面改造。
 *
 * 🔴 剪贴板只在这一页「点按钮」时读一次：不做 `window.focus` 轮询、不监听粘贴事件，
 *    否则用户切窗口时剪贴板里的密码也会被读进页面（并留在 DOM 里）。
 */
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isHostAvailable } from '@/api/host'
import { formatHostError } from '@/api/bridge'
import { detectClipboard } from '@/utils/clipboardDetect'
import type { ClipboardHit } from '@/utils/clipboardDetect'
import { CopyDocument, Delete, FolderOpened } from '@element-plus/icons-vue'

defineOptions({ name: 'utility-smart-paste' })

const { t } = useI18n()
const router = useRouter()

/** 剪贴板/粘贴内容 */
const text = ref('')

/** 读取中（宿主调用是异步的，防止连点） */
const busy = ref(false)

/** 识别结果（随内容即时更新） */
const hits = computed<ClipboardHit[]>(() => detectClipboard(text.value))

/** 内容字符数（提示用，不含换行） */
const charCount = computed(() => text.value.replace(/\s/g, '').length)

/**
 * 读取系统剪贴板。
 *
 * 优先走宿主（`native.ReadClipboardText`，WebView2 里 `navigator.clipboard` 可能被拒）；
 * 非桌面端再退到浏览器 API，仍失败就提示手动粘贴 —— 这条降级链保证纯前端也能用。
 */
async function readClipboard(): Promise<void> {
  if (busy.value) {
    return
  }
  busy.value = true
  try {
    if (isHostAvailable()) {
      const result = await hostApi.native.readClipboardText()
      text.value = result.text ?? ''
    } else {
      text.value = await navigator.clipboard.readText()
    }
    if (text.value.trim().length === 0) {
      ElMessage.info(t('pages.smartPaste.clipboardEmpty'))
    }
  } catch (error: unknown) {
    try {
      text.value = await navigator.clipboard.readText()
    } catch {
      ElMessage.error(
        t('pages.smartPaste.readFailed', { msg: formatHostError(error) }),
      )
    }
  } finally {
    busy.value = false
  }
}

/** 复制某条命中的载荷 */
async function copy(hit: ClipboardHit): Promise<void> {
  try {
    await navigator.clipboard.writeText(hit.payload)
    ElMessage.success(t('pages.smartPaste.copied'))
  } catch (error: unknown) {
    ElMessage.error(
      t('pages.smartPaste.copyFailed', {
        msg: error instanceof Error ? error.message : String(error),
      }),
    )
  }
}

/** 复制并跳到对应工具 */
async function openTool(hit: ClipboardHit): Promise<void> {
  if (!hit.route) {
    return
  }
  try {
    await navigator.clipboard.writeText(hit.payload)
    ElMessage.success(t('pages.smartPaste.openedHint'))
  } catch {
    // 复制失败不拦住跳转：用户仍可以自己选中复制
  }
  await router.push(hit.route)
}

/** 清空输入 */
function clear(): void {
  text.value = ''
}
</script>

<template>
  <div class="smart-paste-page">
    <el-card shadow="never" class="panel">
      <div class="toolbar">
        <el-button type="primary" size="small" :loading="busy" @click="readClipboard">
          {{ busy ? t('pages.smartPaste.reading') : t('pages.smartPaste.readClipboard') }}
        </el-button>
        <el-button size="small" text :disabled="text.length === 0" :icon="Delete" @click="clear">
          {{ t('pages.smartPaste.clear') }}
        </el-button>
        <span class="count">{{ t('pages.smartPaste.chars', { count: charCount }) }}</span>
        <span class="privacy">{{ t('pages.smartPaste.privacyNote') }}</span>
      </div>

      <el-input
        v-model="text"
        type="textarea"
        :rows="5"
        resize="vertical"
        :placeholder="t('pages.smartPaste.placeholder')"
        class="content-input"
      />
    </el-card>

    <el-card shadow="never" class="result-card">
      <template #header>
        <div class="result-head">
          <span class="result-title">{{ t('pages.smartPaste.resultTitle') }}</span>
          <span class="result-count">{{ hits.length }}</span>
        </div>
      </template>

      <el-empty
        v-if="hits.length === 0"
        :description="t('pages.smartPaste.noHit')"
        :image-size="72"
        class="empty"
      />

      <div v-else class="hit-list">
        <div v-for="hit in hits" :key="hit.kind" class="hit">
          <div class="hit-head">
            <span class="hit-kind">{{ t(`pages.smartPaste.kind.${hit.kind}`) }}</span>
            <div class="hit-actions">
              <el-button size="small" text :icon="CopyDocument" @click="copy(hit)">
                {{ t('pages.smartPaste.copy') }}
              </el-button>
              <el-button
                size="small"
                type="primary"
                plain
                :disabled="!hit.route"
                :icon="FolderOpened"
                @click="openTool(hit)"
              >
                {{ hit.route ? t('pages.smartPaste.openTool') : t('pages.smartPaste.noTool') }}
              </el-button>
            </div>
          </div>

          <div class="hit-value">{{ hit.payload }}</div>

          <div v-if="hit.details.length > 0" class="hit-details">
            <span v-for="item in hit.details" :key="item.label" class="detail">
              <span class="detail-label">{{ item.label }}</span>
              <span class="detail-value">{{ item.value }}</span>
            </span>
          </div>
        </div>
      </div>
    </el-card>

    <div class="note">
      <span class="note-title">{{ t('pages.smartPaste.noteTitle') }}</span>
      <ul class="note-list">
        <li>{{ t('pages.smartPaste.noteMulti') }}</li>
        <li>{{ t('pages.smartPaste.noteScore') }}</li>
        <li>{{ t('pages.smartPaste.noteCopy') }}</li>
      </ul>
    </div>
  </div>
</template>

<style scoped lang="scss">
.smart-paste-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.panel {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px 12px;
  }
}

.toolbar {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px 12px;
  margin-bottom: 8px;
}

.count {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.privacy {
  margin-left: auto;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.content-input {
  :deep(.el-textarea__inner) {
    font-family: var(--yd-font-mono);
    font-size: var(--yd-font-xs);
    line-height: 1.6;
  }
}

.result-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;

  :deep(.el-card__header) {
    padding: 8px 16px;
  }

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
    padding: 10px 16px 12px;
  }
}

.result-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.result-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.result-count {
  padding: 0 7px;
  border-radius: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color);
}

.empty {
  height: 100%;
  display: flex;
  flex-direction: column;
  justify-content: center;
}

.hit-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.hit {
  padding: 10px 12px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.hit-head {
  display: flex;
  align-items: center;
  gap: 10px;
}

.hit-kind {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.hit-actions {
  display: flex;
  gap: 6px;
  margin-left: auto;
}

.hit-value {
  margin-top: 6px;
  max-height: 84px;
  overflow: hidden;
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.6;
  color: var(--el-text-color-regular);
  white-space: pre-wrap;
  word-break: break-all;
}

.hit-details {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 14px;
  margin-top: 6px;
  font-size: var(--yd-font-xs);
}

.detail {
  display: inline-flex;
  align-items: baseline;
  gap: 5px;
}

.detail-label {
  font-family: var(--yd-font-mono);
  color: var(--el-text-color-placeholder);
}

.detail-value {
  color: var(--el-text-color-secondary);
  word-break: break-all;
}

.note {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.note-title {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  color: var(--el-text-color-secondary);
}

.note-list {
  margin: 0;
  padding-left: 18px;
  font-size: var(--yd-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}
</style>
