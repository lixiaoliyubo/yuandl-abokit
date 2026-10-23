<script setup lang="ts">
/**
 * IP 地址查询 —— 本机公网 IP + 任意 IP 归属地查询（ipapi.co，免费无密钥、CORS 开放）
 */
import { ref, onMounted } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument } from '@element-plus/icons-vue'

interface IpInfo {
  ip: string
  city?: string
  region?: string
  country_name?: string
  country_code?: string
  postal?: string
  latitude?: number
  longitude?: number
  timezone?: string
  utc_offset?: string
  org?: string
  asn?: string
  version?: string
  error?: boolean
  reason?: string
}

const loading = ref(false)
const info = ref<IpInfo | null>(null)
const queryIp = ref('')
const queryLoading = ref(false)
const queryInfo = ref<IpInfo | null>(null)

const IP_RE = /^(\d{1,3}\.){3}\d{1,3}$/

async function fetchIp(ip: string): Promise<IpInfo> {
  const res = await fetch(`https://ipapi.co/${ip ? ip + '/' : ''}json/`)
  if (!res.ok) throw new Error(`HTTP ${res.status}`)
  const json = (await res.json()) as IpInfo
  if (json.error) throw new Error(json.reason ?? '查询失败')
  return json
}

async function loadSelf() {
  loading.value = true
  try {
    info.value = await fetchIp('')
  } catch (e) {
    ElMessage.error(`获取本机公网 IP 失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

async function lookup() {
  const ip = queryIp.value.trim()
  if (!IP_RE.test(ip)) {
    ElMessage.warning('请输入合法的 IPv4 地址')
    return
  }
  queryLoading.value = true
  try {
    queryInfo.value = await fetchIp(ip)
  } catch (e) {
    ElMessage.error(`查询失败：${(e as Error).message}`)
  } finally {
    queryLoading.value = false
  }
}

function rows(i: IpInfo) {
  return [
    { k: 'IP', v: i.ip },
    { k: '国家/地区', v: `${i.country_name ?? '—'}（${i.country_code ?? '—'}）` },
    { k: '省市', v: `${i.region ?? '—'} · ${i.city ?? '—'}` },
    { k: '邮编', v: i.postal ?? '—' },
    { k: '经纬度', v: i.latitude != null ? `${i.latitude}, ${i.longitude}` : '—' },
    { k: '时区', v: `${i.timezone ?? '—'}（UTC${i.utc_offset ?? '—'}）` },
    { k: '运营商', v: i.org ?? '—' },
    { k: 'ASN', v: i.asn ?? '—' },
    { k: '版本', v: i.version ?? '—' },
  ]
}

async function copy(text: string) {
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
          <span>本机公网 IP（ipapi.co，免费无密钥）</span>
          <el-button size="small" :loading="loading" @click="loadSelf">刷新</el-button>
        </div>
      </template>
      <div v-if="info" class="self-bar">
        <code class="mono big">{{ info.ip }}</code>
        <el-button :icon="CopyDocument" text size="small" @click="copy(info.ip)" />
        <el-tag size="small" effect="plain">{{ info.city }} · {{ info.country_name }}</el-tag>
        <el-tag v-if="info.org" size="small" type="info" effect="plain">{{ info.org }}</el-tag>
      </div>
      <el-skeleton v-else-if="loading" :rows="2" animated />
    </el-card>

    <el-card shadow="never">
      <template #header><span>归属地查询</span></template>
      <div class="query-bar">
        <el-input v-model="queryIp" placeholder="输入 IPv4，如 8.8.8.8" clearable class="ip-input mono" @keyup.enter="lookup" />
        <el-button type="primary" :loading="queryLoading" @click="lookup">查询</el-button>
      </div>
      <el-descriptions v-if="queryInfo" :column="1" border size="default" class="mt">
        <el-descriptions-item v-for="r in rows(queryInfo)" :key="r.k" :label="r.k" :label-width="110">
          <span class="mono">{{ r.v }}</span>
        </el-descriptions-item>
      </el-descriptions>
      <el-alert v-else class="mt" type="info" :closable="false" title="支持查询任意公网 IPv4 的归属地 / 运营商 / ASN / 时区；免费接口限速，请勿高频查询" />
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
}

.mono {
  font-family: Consolas, monospace;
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
