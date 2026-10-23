<script setup lang="ts">

/**
 * IP 地址查询 —— 本机公网 IP + 任意 IP 归属地
 * ----------------------------------------------------------------------------
 * 网络层在 `utils/ipLookup.ts`：ipwho.is → ip-api.com → ipapi.co 三级回退，
 * 单家限速/不可达不会再让整页报「获取失败」。
 */
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument, Refresh } from '@element-plus/icons-vue'
import { IP_SOURCE_LABELS, lookupIp, lookupSelfIp, type IpLookupResult } from '@/utils/ipLookup'
defineOptions({ name: "debugging-ip-lookup" });

const selfLoading = ref(false)
const self = ref<IpLookupResult | null>(null)
const selfError = ref('')

const queryIp = ref('')
const queryLoading = ref(false)
const queryResult = ref<IpLookupResult | null>(null)
const queryError = ref('')

const IPV4_RE = /^(\d{1,3}\.){3}\d{1,3}$/

function isValidIpv4(ip: string): boolean {
  return IPV4_RE.test(ip) && ip.split('.').every((part) => Number(part) <= 255)
}

async function loadSelf(): Promise<void> {
  selfLoading.value = true
  selfError.value = ''
  try {
    self.value = await lookupSelfIp()
  } catch (cause: unknown) {
    self.value = null
    selfError.value = cause instanceof Error ? cause.message : String(cause)
    ElMessage.error(`获取本机公网 IP 失败：${selfError.value}`)
  } finally {
    selfLoading.value = false
  }
}

async function search(): Promise<void> {
  const ip = queryIp.value.trim()
  if (!isValidIpv4(ip)) {
    ElMessage.warning('请输入合法的 IPv4 地址')
    return
  }
  queryLoading.value = true
  queryError.value = ''
  try {
    queryResult.value = await lookupIp(ip)
  } catch (cause: unknown) {
    queryResult.value = null
    queryError.value = cause instanceof Error ? cause.message : String(cause)
    ElMessage.error(`查询失败：${queryError.value}`)
  } finally {
    queryLoading.value = false
  }
}

/** 详情行（值缺失统一显示 —，避免出现 "undefined"） */
function rows(info: IpLookupResult) {
  return [
    { k: 'IP', v: info.ip || '—' },
    { k: '国家 / 地区', v: [info.country, info.countryCode].filter(Boolean).join(' / ') || '—' },
    { k: '省 / 市', v: [info.region, info.city].filter(Boolean).join(' · ') || '—' },
    { k: '经纬度', v: info.latitude != null && info.longitude != null ? `${info.latitude}, ${info.longitude}` : '—' },
    { k: '时区', v: info.timezone || '—' },
    { k: '运营商 / 组织', v: info.org || '—' },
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

async function copy(text: string): Promise<void> {
  try {
    await navigator.clipboard.writeText(text)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}

onMounted(loadSelf)
</script>

<template>
  <div class="ip-page">
    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>本机公网 IP</span>
          <div class="head-right">
            <span class="sources">{{ IP_SOURCE_LABELS.join(' → ') }}</span>
            <el-button size="small" :icon="Refresh" :loading="selfLoading" @click="loadSelf">刷新</el-button>
          </div>
        </div>
      </template>

      <el-skeleton v-if="selfLoading && !self" :rows="2" animated />

      <div v-else-if="self" class="self-bar">
        <code class="mono big">{{ self.ip }}</code>
        <el-button :icon="CopyDocument" text size="small" title="复制 IP" @click="copy(self.ip)" />
        <el-tag v-for="t in selfTags" :key="t" size="small" effect="plain">{{ t }}</el-tag>
        <span class="dim">来自 {{ self.source }}</span>
      </div>

      <el-alert
        v-else-if="selfError"
        type="error"
        :closable="false"
        show-icon
        title="获取本机公网 IP 失败"
        :description="selfError"
      />

      <el-empty v-else description="尚未获取" :image-size="60" />
    </el-card>

    <el-card shadow="never">
      <template #header><span>归属地查询</span></template>
      <div class="query-bar">
        <el-input
          v-model="queryIp"
          placeholder="输入 IPv4，如 8.8.8.8"
          clearable
          class="ip-input mono"
          @keyup.enter="search"
        />
        <el-button type="primary" :loading="queryLoading" @click="search">查询</el-button>
      </div>

      <el-descriptions v-if="queryResult" :column="1" border size="default" class="mt">
        <el-descriptions-item v-for="r in rows(queryResult)" :key="r.k" :label="r.k" :label-width="120">
          <span class="mono">{{ r.v }}</span>
        </el-descriptions-item>
        <el-descriptions-item label="数据来源" :label-width="120">
          <el-tag size="small" effect="plain">{{ queryResult.source }}</el-tag>
        </el-descriptions-item>
      </el-descriptions>

      <el-alert
        v-else-if="queryError"
        class="mt"
        type="error"
        :closable="false"
        show-icon
        title="查询失败"
        :description="queryError"
      />

      <el-alert
        v-else
        class="mt"
        type="info"
        :closable="false"
        title="支持任意公网 IPv4 的归属地 / 运营商 / ASN / 时区；免费接口有限速，请勿高频查询"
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
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.dim {
  font-size: 12px;
  color: var(--el-text-color-placeholder);
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
}

.big {
  font-size: 22px;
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
