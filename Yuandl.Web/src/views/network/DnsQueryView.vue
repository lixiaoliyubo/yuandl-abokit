<script setup lang="ts">

/**
 * DNS 查询（DoH）—— 直连公共解析器，不经本机 DNS
 * ----------------------------------------------------------------------------
 * 传输层在 `utils/dohQuery.ts`：国内（DNSPod / 阿里）优先、国外（Cloudflare /
 * Google）兜底，每家都先 fetch 再 JSONP —— 单条链路失败不会让整页报「查询失败」。
 *
 * 🔴 工具层只给**语言中立**的结构（解析器 id / RCODE 语义 id / 结构化失败清单），
 *    界面文案在 `src/locales/pages/dnsQuery.ts` 里按当前语言翻译。
 */
import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete, Search } from '@element-plus/icons-vue'
import {
  DOH_PROVIDERS,
  QUERY_TYPES,
  QUICK_TYPES,
  DohError,
  queryDns,
  statusId,
  type DohFailure,
  type DohRecord,
} from '@/utils/dohQuery'
defineOptions({ name: "debugging-dns-query" });

const { t } = useI18n()

const domain = ref('')
/** 上次查询的域名 —— 快捷标签点击时输入框可能已改，优先用这个保持一致 */
const lastDomain = ref('')
const type = ref('A')
/** 显示的是哪家的结果（失败回退后与实际不符会误导用户，所以单独记） */
const usedProvider = ref('')

const loading = ref(false)
const records = ref<DohRecord[]>([])
const queriedType = ref('')
const queriedDomain = ref('')
const elapsed = ref(0)
const lastError = ref('')

/** 查询历史（本会话，最多 12 条）—— 常用域名反复查，省得每次手打 */
const history = ref<string[]>([])

const canQuery = computed(() => domain.value.trim().length > 0)

/** 解析器 id → 显示名 */
function providerName(providerId: string): string {
  return t(`pages.dnsQuery.providers.${providerId}`)
}

/** 回退链（显示名）—— 切语言后自动重算 */
const providerChain = computed(() => DOH_PROVIDERS.map((p) => providerName(p.id)).join(' → '))

/** 单个解析器的失败原因 → 一句话 */
function failureText(failure: DohFailure): string {
  const reason = t(`pages.dnsQuery.reasons.${failure.reason}`, { detail: failure.detail ?? '' })
  return `${providerName(failure.providerId)}: ${reason}`
}

/** 查询。 */
async function query(typeOverride?: string): Promise<void> {
  const name = domain.value.trim().replace(/\.$/, '')
  if (!name) {
    ElMessage.warning(t('pages.dnsQuery.needDomain'))
    return
  }
  const qType = typeOverride ?? type.value
  loading.value = true
  lastError.value = ''
  const start = performance.now()
  try {
    const result = await queryDns(name, qType)
    elapsed.value = Math.round(performance.now() - start)
    records.value = result.records
    usedProvider.value = result.providerId
    queriedType.value = qType
    queriedDomain.value = name
    lastDomain.value = name

    if (!history.value.includes(name)) {
      history.value = [name, ...history.value].slice(0, 12)
    }

    if (result.status !== 0) {
      const sid = statusId(result.status)
      const desc = sid ? t(`pages.dnsQuery.status.${sid}`) : `RCODE ${result.status}`
      ElMessage.error(t('pages.dnsQuery.statusCode', { code: result.status, desc }))
    } else if (result.records.length === 0) {
      ElMessage.info(t('pages.dnsQuery.noRecords', { type: qType }))
    }
  } catch (cause: unknown) {
    records.value = []
    lastError.value =
      cause instanceof DohError
        ? t('pages.dnsQuery.allProvidersFailed', {
            details: cause.failures.map(failureText).join('; '),
          })
        : formatHostError(cause)
    ElMessage.error(t('pages.dnsQuery.queryFailedToast', { msg: lastError.value }))
  } finally {
    loading.value = false
  }
}

/** 快捷标签：点当前类型=重查，点其它类型=切过去查 */
function onQuick(qType: string): void {
  type.value = qType
  void query(qType)
}

/** 用历史域名重查 */
function reuse(name: string): void {
  domain.value = name
  void query()
}

/** 复制记录。 */
async function copyRecord(row: DohRecord): Promise<void> {
  try {
    await navigator.clipboard.writeText(row.data)
    ElMessage.success(t('pages.dnsQuery.copied'))
  } catch {
    ElMessage.error(t('pages.dnsQuery.copyFailed'))
  }
}

/** 清空全部。 */
function clearAll(): void {
  domain.value = ''
  records.value = []
  lastError.value = ''
  queriedDomain.value = ''
  history.value = []
}
</script>

<template>
  <div class="dns-page">
    <el-card shadow="never">
      <template #header>
        <div class="card-head">
          <span>{{ t('pages.dnsQuery.title') }}</span>
          <span class="providers">
            {{ t('pages.dnsQuery.autoFallback', { providers: providerChain }) }}
          </span>
        </div>
      </template>

      <div class="query-bar">
        <el-input
          v-model="domain"
          :placeholder="t('pages.dnsQuery.domainPlaceholder')"
          clearable
          class="domain-input mono"
          @keyup.enter="query()"
        >
          <template #prepend>{{ t('pages.dnsQuery.domainLabel') }}</template>
        </el-input>
        <el-select v-model="type" class="type-select">
          <el-option v-for="k in QUERY_TYPES" :key="k" :label="k" :value="k" />
        </el-select>
        <el-button type="primary" :loading="loading" :disabled="!canQuery" :icon="Search" @click="query()">
          {{ t('pages.dnsQuery.query') }}
        </el-button>
        <el-button :disabled="loading && !records.length && !lastError" :icon="Delete" @click="clearAll">
          {{ t('pages.dnsQuery.clear') }}
        </el-button>
      </div>

      <div class="quick-types">
        <span class="quick-label">{{ t('pages.dnsQuery.quick') }}</span>
        <el-check-tag
          v-for="k in QUICK_TYPES"
          :key="k"
          :checked="queriedType === k && !!queriedDomain"
          :disabled="loading"
          @change="onQuick(k)"
        >
          {{ k }}
        </el-check-tag>
      </div>

      <div v-if="history.length" class="history-row">
        <span class="quick-label">{{ t('pages.dnsQuery.recent') }}</span>
        <el-tag
          v-for="h in history"
          :key="h"
          size="small"
          effect="plain"
          class="history-tag"
          @click="reuse(h)"
        >
          {{ h }}
        </el-tag>
      </div>
    </el-card>

    <el-alert
      v-if="lastError"
      type="error"
      :closable="false"
      show-icon
      :title="t('pages.dnsQuery.queryFailed')"
      :description="t('pages.dnsQuery.queryFailedDetail', { error: lastError, count: DOH_PROVIDERS.length })"
    />

    <el-card v-if="records.length" shadow="never" class="result-card">
      <template #header>
        <div class="card-head">
          <span>
            {{ t('pages.dnsQuery.recordsTitle', { domain: queriedDomain, type: queriedType, count: records.length, elapsed }) }}
          </span>
          <el-tag size="small" type="success" effect="plain">
            {{ t('pages.dnsQuery.resolver', { provider: providerName(usedProvider) }) }}
          </el-tag>
        </div>
      </template>
      <el-table :data="records" stripe size="default">
        <el-table-column prop="type" :label="t('pages.dnsQuery.colType')" width="90">
          <template #default="{ row }">
            <el-tag size="small" effect="plain">{{ row.type }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="name" :label="t('pages.dnsQuery.colName')" min-width="180" show-overflow-tooltip />
        <el-table-column prop="data" :label="t('pages.dnsQuery.colData')" min-width="320" show-overflow-tooltip>
          <template #default="{ row }">
            <span class="mono">{{ row.data }}</span>
          </template>
        </el-table-column>
        <el-table-column prop="ttl" label="TTL" width="90" />
        <el-table-column label="" width="60">
          <template #default="{ row }">
            <el-button
              :icon="CopyDocument"
              text
              size="small"
              :title="t('pages.dnsQuery.copyRecordTitle')"
              @click="copyRecord(row)"
            />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-empty
      v-else-if="!loading && !lastError"
      :description="t('pages.dnsQuery.emptyHint')"
    />
  </div>
</template>

<style scoped lang="scss">
.dns-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.providers {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.query-bar {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;

  .domain-input {
    flex: 1;
    min-width: 260px;
  }

  .type-select {
    width: 110px;
  }
}

.quick-types,
.history-row {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  align-items: center;
  margin-top: 12px;
}

.history-row {
  margin-top: 10px;
}

.quick-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.history-tag {
  cursor: pointer;

  &:hover {
    border-color: var(--el-color-primary);
    color: var(--el-color-primary);
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: var(--yd-font-xs);
}
</style>
