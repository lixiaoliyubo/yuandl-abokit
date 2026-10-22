<script setup lang="ts">
/**
 * DNS 查询（DoH）—— Cloudflare / Google DNS-over-HTTPS JSON API，CORS 开放，纯前端
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument } from '@element-plus/icons-vue'

interface DnsAnswer { name: string; type: number; TTL: number; data: string }
interface DnsResponse { Status: number; Answer?: DnsAnswer[]; Authority?: DnsAnswer[] }

const RR_TYPES: Record<number, string> = {
  1: 'A', 2: 'NS', 5: 'CNAME', 6: 'SOA', 12: 'PTR', 15: 'MX', 16: 'TXT', 28: 'AAAA', 33: 'SRV', 65: 'HTTPS', 257: 'CAA',
}
const TYPE_IDS: Record<string, number> = { A: 1, AAAA: 28, CNAME: 5, MX: 15, TXT: 16, NS: 2, SRV: 33, SOA: 6, CAA: 257 }

const PROVIDERS = [
  { id: 'cloudflare', label: 'Cloudflare (1.1.1.1)', url: 'https://cloudflare-dns.com/dns-query' },
  { id: 'google', label: 'Google (8.8.8.8)', url: 'https://dns.google/resolve' },
]

const domain = ref('')
const type = ref('A')
const provider = ref(PROVIDERS[0].id)
const loading = ref(false)
const records = ref<{ type: string; name: string; ttl: number; data: string }[]>([])
const queriedType = ref('')
const queriedDomain = ref('')
const elapsed = ref(0)

const providerUrl = computed(() => PROVIDERS.find((p) => p.id === provider.value)?.url ?? PROVIDERS[0].url)

async function query(t?: string) {
  const name = domain.value.trim().replace(/\.$/, '')
  if (!name) {
    ElMessage.warning('请输入域名')
    return
  }
  const qType = t ?? type.value
  loading.value = true
  const start = performance.now()
  try {
    const res = await fetch(`${providerUrl.value}?name=${encodeURIComponent(name)}&type=${TYPE_IDS[qType] ?? qType}`, {
      headers: { accept: 'application/dns-json' },
    })
    if (!res.ok) throw new Error(`HTTP ${res.status}`)
    const json = (await res.json()) as DnsResponse
    elapsed.value = Math.round(performance.now() - start)
    const list = (json.Answer ?? []).map((a) => ({
      type: RR_TYPES[a.type] ?? String(a.type),
      name: a.name,
      ttl: a.TTL,
      data: a.data,
    }))
    records.value = list
    queriedType.value = qType
    queriedDomain.value = name
    if (list.length === 0 && json.Status === 0) ElMessage.info(`无 ${qType} 记录（域名存在）`)
    else if (json.Status !== 0) ElMessage.error(`DNS 状态码 ${json.Status}（${statusText(json.Status)}）`)
  } catch (e) {
    ElMessage.error(`查询失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

function statusText(s: number): string {
  return ({ 0: 'NOERROR', 2: 'SERVFAIL', 3: 'NXDOMAIN 域名不存在', 5: 'REFUSED' } as Record<number, string>)[s] ?? '未知'
}

async function copyRecord(row: { data: string }) {
  try {
    await navigator.clipboard.writeText(row.data)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}
</script>

<template>
  <div class="dns-page">
    <el-card shadow="never">
      <template #header>
        <div class="card-head">
          <span>DNS 查询（DoH，不经本机 DNS，直连公共解析器）</span>
          <el-radio-group v-model="provider" size="small" :disabled="loading">
            <el-radio-button v-for="p in PROVIDERS" :key="p.id" :value="p.id">{{ p.label }}</el-radio-button>
          </el-radio-group>
        </div>
      </template>

      <div class="query-bar">
        <el-input
          v-model="domain"
          placeholder="输入域名，如 example.com"
          clearable
          class="domain-input"
          @keyup.enter="query()"
        >
          <template #prepend>域名</template>
        </el-input>
        <el-select v-model="type" class="type-select">
          <el-option v-for="k in Object.keys(TYPE_IDS)" :key="k" :label="k" :value="k" />
        </el-select>
        <el-button type="primary" :loading="loading" @click="query()">查询</el-button>
      </div>

      <div class="quick-types">
        <el-check-tag :checked="type === 'A'" @change="query('A')">A</el-check-tag>
        <el-check-tag :checked="type === 'AAAA'" @change="query('AAAA')">AAAA</el-check-tag>
        <el-check-tag :checked="type === 'CNAME'" @change="query('CNAME')">CNAME</el-check-tag>
        <el-check-tag :checked="type === 'MX'" @change="query('MX')">MX</el-check-tag>
        <el-check-tag :checked="type === 'TXT'" @change="query('TXT')">TXT</el-check-tag>
        <el-check-tag :checked="type === 'NS'" @change="query('NS')">NS</el-check-tag>
        <el-check-tag :checked="type === 'SRV'" @change="query('SRV')">SRV</el-check-tag>
        <el-check-tag :checked="type === 'SOA'" @change="query('SOA')">SOA</el-check-tag>
      </div>
    </el-card>

    <el-card v-if="records.length" shadow="never" class="result-card">
      <template #header>
        <div class="card-head">
          <span>{{ queriedDomain }} 的 {{ queriedType }} 记录（{{ records.length }} 条 · 耗时 {{ elapsed }}ms）</span>
        </div>
      </template>
      <el-table :data="records" stripe size="default">
        <el-table-column prop="type" label="类型" width="90">
          <template #default="{ row }">
            <el-tag size="small" effect="plain">{{ row.type }}</el-tag>
          </template>
        </el-table-column>
        <el-table-column prop="name" label="名称" min-width="180" show-overflow-tooltip />
        <el-table-column prop="data" label="记录值" min-width="320" show-overflow-tooltip />
        <el-table-column prop="ttl" label="TTL" width="90" />
        <el-table-column label="" width="60">
          <template #default="{ row }">
            <el-button :icon="CopyDocument" text size="small" title="复制记录值" @click="copyRecord(row)" />
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-empty v-else-if="!loading" description="输入域名开始查询；常用类型可点击上方快捷标签直接查询" />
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

.quick-types {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  margin-top: 12px;
}
</style>
