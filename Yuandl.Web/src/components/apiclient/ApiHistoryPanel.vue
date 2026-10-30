<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { ElMessageBox } from 'element-plus'
import { HTTP_METHODS, methodColor, type ApiHistoryEntry } from '@/utils/apiClient/model'
import { formatBytes, formatDuration } from '@/utils/apiClient/response'
import { Delete } from '@element-plus/icons-vue'

/**
 * 请求历史面板（清单 ①.9：单集合独立请求历史）
 * ----------------------------------------------------------------------------
 * 历史按**集合**粒度存放（落在 `RequestGroup_info.historyJson`），不是全局一锅端：
 * 一个集合的接口往往有共用的鉴权与域名，把十几个集合的历史混在一起会让
 * 「上次那个 401 是怎么发的」变得无从查起。
 *
 * 🔴 历史里存的是**最终 URL 与状态**，不存请求体与响应体。
 * 理由：一次响应可能几十兆（这正是本项目要有"大小"指标的原因），把正文塞进
 * 一个 `mediumtext` 历史列里，几十条就能把这一列撑爆，而且每次读写整列都要
 * 传输全量 JSON。要看内容就重发一次（历史条目的价值是"记起发过什么"）。
 *
 * 🔴 词条在 `pages.apiClientHistory.*`（本面板专属）。
 *    历史条目里的 URL / 方法 / 状态码是**数据**，不翻译。
 */
const { t } = useI18n()

const props = defineProps<{
  history: ApiHistoryEntry[]
  /** 历史上限（由页面传入，落库时按此裁剪） */
  limit: number
}>()

const emit = defineEmits<{
  (e: 'open', entry: ApiHistoryEntry): void
  (e: 'remove', id: string): void
  (e: 'clear'): void
}>()

const keyword = ref('')
/** 只看失败的（排错时最常用） */
const onlyFailures = ref(false)

const filtered = computed(() => {
  const needle = keyword.value.trim().toLowerCase()
  return props.history.filter((entry) => {
    if (onlyFailures.value && entry.ok && entry.statusCode < 400) return false
    if (!needle) return true
    return (
      entry.url.toLowerCase().includes(needle) ||
      entry.method.toLowerCase().includes(needle) ||
      String(entry.statusCode).includes(needle)
    )
  })
})

/** 统计：总数 / 失败数（放在头部，一眼看出这个集合的健康度） */
const stats = computed(() => {
  const total = props.history.length
  const failed = props.history.filter((entry) => !entry.ok || entry.statusCode >= 400).length
  return { total, failed }
})

/** 确认清空。 */
async function confirmClear(): Promise<void> {
  if (props.history.length === 0) return
  try {
    await ElMessageBox.confirm(
      t('pages.apiClientHistory.confirmClearBody', { count: props.history.length }),
      t('pages.apiClientHistory.confirmTitle'),
      {
        confirmButtonText: t('pages.apiClientHistory.confirmOk'),
        cancelButtonText: t('pages.apiClientHistory.confirmCancel'),
        type: 'warning',
      },
    )
  } catch {
    return
  }

  emit('clear')
}

/** 时间戳 → 紧凑显示（同一天只显示时分秒，跨天带日期） */
function whenLabel(at: string): string {
  const date = new Date(at)
  if (Number.isNaN(date.getTime())) return at
  const pad = (n: number): string => String(n).padStart(2, '0')
  const time = `${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`
  const now = new Date()
  const sameDay =
    date.getFullYear() === now.getFullYear() &&
    date.getMonth() === now.getMonth() &&
    date.getDate() === now.getDate()
  return sameDay ? time : `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())} ${time}`
}

/** 状态码语义色（沿用响应面板的同一对语义色） */
function statusColor(entry: ApiHistoryEntry): string {
  if (!entry.ok) return 'var(--yd-status-error)'
  if (entry.statusCode >= 200 && entry.statusCode < 300) return 'var(--yd-status-ok)'
  if (entry.statusCode >= 300 && entry.statusCode < 400) return 'var(--yd-status-warn)'
  return 'var(--yd-status-error)'
}

/** 方法名（历史里存的是字符串，这里只做配色映射） */
function methodTint(entry: ApiHistoryEntry): string {
  const found = HTTP_METHODS.find((item) => item.name === entry.method.toUpperCase())
  return found?.color ?? methodColor(0)
}
</script>

<template>
  <div class="history">
    <div class="history__bar">
      <el-input
        v-model="keyword"
        size="small"
        :placeholder="t('pages.apiClientHistory.placeholderFilter')"
        clearable
        class="history__search"
      />
      <el-checkbox v-model="onlyFailures" size="small">{{
        t('pages.apiClientHistory.chkOnlyFailures')
      }}</el-checkbox>
      <span class="history__stats">
        {{ t('pages.apiClientHistory.statsTotal', { total: stats.total }) }}<template
          v-if="stats.failed"
        >
          {{ t('pages.apiClientHistory.statsFailed')
          }}<b class="history__failed">{{ stats.failed }}</b></template
        >
        <span class="history__hint">{{
          t('pages.apiClientHistory.statsLimit', { limit })
        }}</span>
      </span>
      <el-button link size="small" :disabled="!history.length" :icon="Delete" @click="confirmClear">{{
        t('pages.apiClientHistory.btnClear')
      }}</el-button>
    </div>

    <el-empty
      v-if="!history.length"
      :image-size="60"
      :description="t('pages.apiClientHistory.emptyHistory')"
    />
    <el-empty
      v-else-if="!filtered.length"
      :image-size="60"
      :description="t('pages.apiClientHistory.emptyFiltered')"
    />
    <div v-else class="history__list">
      <div
        v-for="entry in filtered"
        :key="entry.id"
        class="history__item"
        @click="emit('open', entry)"
      >
        <span class="history__method" :style="{ color: methodTint(entry) }">{{ entry.method }}</span>
        <span class="history__status" :style="{ color: statusColor(entry) }">
          {{ entry.errorCode ? entry.errorCode : entry.statusCode }}
        </span>
        <span class="history__url mono">{{ entry.url }}</span>
        <span class="history__meta">
          {{ formatDuration(entry.totalMs) }}
          <template v-if="entry.sizeBytes"> · {{ formatBytes(entry.sizeBytes) }}</template>
        </span>
        <span class="history__time">{{ whenLabel(entry.at) }}</span>
        <el-button
          link
          size="small"
          class="history__del"
          :title="t('pages.apiClientHistory.titleRemoveOne')"
          :icon="Delete"
          @click.stop="emit('remove', entry.id)"
        >
          {{ t('pages.apiClientHistory.btnRemove') }}
        </el-button>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.history {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;

  &__bar {
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 8px;
    flex: none;
    flex-wrap: wrap;
  }

  &__search {
    max-width: 220px;
  }

  &__stats {
    margin-left: auto;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }

  &__failed {
    color: var(--el-color-danger);
  }

  &__hint {
    color: var(--el-text-color-placeholder);
  }

  &__list {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }

  &__item {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 5px 8px;
    border-radius: 5px;
    cursor: pointer;
    font-size: var(--yd-font-xs);

    &:hover {
      background: var(--el-fill-color-light);

      .history__del {
        visibility: visible;
      }
    }
  }

  &__method {
    width: 52px;
    flex: none;
    font-weight: 700;
    font-size: var(--yd-font-xs);
    letter-spacing: 0.3px;
  }

  &__status {
    width: 62px;
    flex: none;
    font-weight: 600;
    font-size: var(--yd-font-xs);
  }

  &__url {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    color: var(--el-text-color-regular);
  }

  &__meta {
    flex: none;
    color: var(--el-text-color-secondary);
    font-size: var(--yd-font-xs);
  }

  &__time {
    flex: none;
    width: 130px;
    text-align: right;
    color: var(--el-text-color-placeholder);
    font-size: var(--yd-font-xs);
  }

  &__del {
    flex: none;
    visibility: hidden;
    color: var(--el-color-danger);
  }
}
</style>
