<script setup lang="ts">

/**
 * IP 地址查询 —— 本机公网 IP + 任意 IP 归属地
 * ----------------------------------------------------------------------------
 * 网络层在 `utils/ipLookup.ts`：ipwho.is → ip-api.com → ipapi.co 三级回退，
 * 单家限速/不可达不会再让整页报「获取失败」。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/ipLookup.ts`
 *    的 `ipLookup` 命名空间下。
 */
import { formatHostError } from '@/api/bridge'
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Refresh, Search } from '@element-plus/icons-vue'
import {
  IP_SOURCE_LABELS,
  IpLookupError,
  lookupIp,
  lookupSelfIp,
  type IpLookupResult,
} from '@/utils/ipLookup'
defineOptions({ name: "debugging-ip-lookup" });

const { t, locale } = useI18n()

const selfLoading = ref(false)
const self = ref<IpLookupResult | null>(null)
/**
 * 错误描述 —— 存的是**词条 key + 插值参数**，不是已拼好的文案。
 *
 * 🔴 存 key 而不是字符串：切语言时提示要跟着变（`computed` 会重算），
 *    存成品字符串则永远停在旧语言上。
 */
const selfErrorKey = ref('')
const selfErrorParams = ref<Record<string, string | number>>({})
const selfError = computed(() => (selfErrorKey.value ? t(selfErrorKey.value, selfErrorParams.value) : ''))

const queryIp = ref('')
const queryLoading = ref(false)
const queryResult = ref<IpLookupResult | null>(null)
const queryErrorKey = ref('')
const queryErrorParams = ref<Record<string, string | number>>({})
const queryError = computed(() =>
  queryErrorKey.value ? t(queryErrorKey.value, queryErrorParams.value) : '',
)

const IPV4_RE = /^(\d{1,3}\.){3}\d{1,3}$/

/** 判断是否有效的 Ipv4。 */
function isValidIpv4(ip: string): boolean {
  return IPV4_RE.test(ip) && ip.split('.').every((part) => Number(part) <= 255)
}

/**
 * 接口返回内容的语言（跟随界面语言）。
 *
 * 🔴 用 `locale`（响应式）而不是模块级变量 —— 否则切语言后
 *    拿回来的仍是上一种语言的地名。
 */
const apiLang = computed<'zh-CN' | 'en'>(() => (locale.value === 'en-US' ? 'en' : 'zh-CN'))

/** 把工具抛出的错误折成「词条 key + 参数」 */
function errorParts(cause: unknown): { key: string; params: Record<string, string | number> } {
  if (cause instanceof IpLookupError) {
    const detail = cause.failures
      .map((f) => (f.reason ? `${f.source}: ${f.reason}` : f.source))
      .join('; ')
    return { key: 'pages.ipLookup.errors.allSourcesFailed', params: { detail } }
  }
  return {
    key: 'pages.ipLookup.errors.unknown',
    params: { msg: formatHostError(cause) },
  }
}

/** 加载自身。 */
async function loadSelf(): Promise<void> {
  selfLoading.value = true
  selfErrorKey.value = ''
  try {
    self.value = await lookupSelfIp({ lang: apiLang.value })
  } catch (cause: unknown) {
    self.value = null
    const { key, params } = errorParts(cause)
    selfErrorKey.value = key
    selfErrorParams.value = params
    ElMessage.error(t('pages.ipLookup.selfFailed', { msg: selfError.value }))
  } finally {
    selfLoading.value = false
  }
}

/** 搜索。 */
async function search(): Promise<void> {
  const ip = queryIp.value.trim()
  if (!isValidIpv4(ip)) {
    ElMessage.warning(t('pages.ipLookup.invalidIp'))
    return
  }
  queryLoading.value = true
  queryErrorKey.value = ''
  try {
    queryResult.value = await lookupIp(ip, { lang: apiLang.value })
  } catch (cause: unknown) {
    queryResult.value = null
    const { key, params } = errorParts(cause)
    queryErrorKey.value = key
    queryErrorParams.value = params
    ElMessage.error(t('pages.ipLookup.queryFailed', { msg: queryError.value }))
  } finally {
    queryLoading.value = false
  }
}

/** 详情行（值缺失统一显示 —，避免出现 "undefined"） */
function rows(info: IpLookupResult) {
  return [
    { k: 'IP', v: info.ip || '—' },
    { k: t('pages.ipLookup.rows.country'), v: [info.country, info.countryCode].filter(Boolean).join(' / ') || '—' },
    { k: t('pages.ipLookup.rows.region'), v: [info.region, info.city].filter(Boolean).join(' · ') || '—' },
    { k: t('pages.ipLookup.rows.coords'), v: info.latitude != null && info.longitude != null ? `${info.latitude}, ${info.longitude}` : '—' },
    { k: t('pages.ipLookup.rows.timezone'), v: info.timezone || '—' },
    { k: t('pages.ipLookup.rows.isp'), v: info.org || '—' },
    { k: 'ASN', v: info.asn || '—' },
  ]
}

const selfTags = computed(() => {
  const info = self.value
  if (!info) return []
  return [
    [info.country, info.region, info.city].filter(Boolean).join(' · '),
    info.org ?? '',
  ].filter((t) => t.length > 0)
})

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success(t('pages.ipLookup.copied'))
  } catch {
    ElMessage.error(t('pages.ipLookup.copyFailed'))
  }
}

onMounted(loadSelf)
</script>

<template>
  <div class="ip-page">
    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>{{ t('pages.ipLookup.selfTitle') }}</span>
          <div class="head-right">
            <span class="sources">{{ IP_SOURCE_LABELS.join(' → ') }}</span>
            <el-button size="small" :icon="Refresh" :loading="selfLoading" @click="loadSelf">
              {{ t('pages.ipLookup.refresh') }}
            </el-button>
          </div>
        </div>
      </template>

      <el-skeleton v-if="selfLoading && !self" :rows="2" animated />

      <div v-else-if="self" class="self-bar">
        <code class="mono big">{{ self.ip }}</code>
        <el-button
          :icon="CopyDocument"
          text
          size="small"
          :title="t('pages.ipLookup.copyIpTitle')"
          @click="copy(self.ip)"
        />
        <el-tag v-for="tag in selfTags" :key="tag" size="small" effect="plain">{{ tag }}</el-tag>
        <span class="dim">{{ t('pages.ipLookup.fromSource', { source: self.source }) }}</span>
      </div>

      <el-alert
        v-else-if="selfError"
        type="error"
        :closable="false"
        show-icon
        :title="t('pages.ipLookup.selfFailedTitle')"
        :description="selfError"
      />

      <el-empty v-else :description="t('pages.ipLookup.notLoaded')" :image-size="60" />
    </el-card>

    <el-card shadow="never">
      <template #header><span>{{ t('pages.ipLookup.lookupTitle') }}</span></template>
      <div class="query-bar">
        <el-input
          v-model="queryIp"
          :placeholder="t('pages.ipLookup.ipPlaceholder')"
          clearable
          class="ip-input mono"
          @keyup.enter="search"
        />
        <el-button type="primary" :loading="queryLoading" :icon="Search" @click="search">
          {{ t('pages.ipLookup.search') }}
        </el-button>
      </div>

      <el-descriptions v-if="queryResult" :column="1" border size="default" class="mt">
        <el-descriptions-item v-for="r in rows(queryResult)" :key="r.k" :label="r.k" :label-width="140">
          <span class="mono">{{ r.v }}</span>
        </el-descriptions-item>
        <el-descriptions-item :label="t('pages.ipLookup.dataSource')" :label-width="140">
          <el-tag size="small" effect="plain">{{ queryResult.source }}</el-tag>
        </el-descriptions-item>
      </el-descriptions>

      <el-alert
        v-else-if="queryError"
        class="mt"
        type="error"
        :closable="false"
        show-icon
        :title="t('pages.ipLookup.queryFailedTitle')"
        :description="queryError"
      />

      <el-alert
        v-else
        class="mt"
        type="info"
        :closable="false"
        :title="t('pages.ipLookup.lookupHint')"
      />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.ip-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
}

.head-right {
  display: flex;
  align-items: center;
  gap: 10px;
}

.sources {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.dim {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
}

.big {
  font-size: calc(var(--yd-font-base) + 8px);
  font-weight: 600;
}

.self-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.query-bar {
  display: flex;
  gap: 10px;

  .ip-input {
    max-width: 360px;
  }
}

.mt {
  margin-top: 14px;
}
</style>
