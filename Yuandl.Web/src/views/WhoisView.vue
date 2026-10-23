<script setup lang="ts">

/**
 * 域名 / Whois 查询 —— 宿主 native.WhoisQuery（TCP 43 直连，先问 IANA 拿权威服务器）
 * 结果按「键: 值」解析成表格，标出注册商/创建/到期/状态等关键字段，同时保留原文
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { Search, CopyDocument, Refresh } from '@element-plus/icons-vue'
import { whoisQuery } from '@/api/host'
defineOptions({ name: "debugging-whois" });

const query = ref('example.com')
const loading = ref(false)
const raw = ref('')
const server = ref('')
const elapsed = ref(0)
const viewMode = ref<'parsed' | 'raw'>('parsed')

interface Row {
  key: string
  value: string
  important: boolean
}

const IMPORTANT_KEYS = [
  'domain name', 'registrar', 'registrar whois server', 'creation date', 'created',
  'registry expiry date', 'expiry date', 'expiration date', 'updated date', 'updated',
  'name server', 'nserver', 'domain status', 'status', 'registrant', 'registrant organization',
  'registrant country', 'dnssec', 'netname', 'inetnum', 'orgname', 'country', 'org-name',
]

/** 把 whois 原文按「键: 值」聚合成行（同名键合并为多行） */
const rows = computed<Row[]>(() => {
  const out: Row[] = []
  for (const line of raw.value.split(/\r?\n/)) {
    if (!line.trim() || line.trimStart().startsWith('%') || line.trimStart().startsWith('#')) continue
    const idx = line.indexOf(':')
    if (idx <= 0) continue
    const k = line.slice(0, idx).trim()
    const v = line.slice(idx + 1).trim()
    if (!v || v.length > 300) continue
    out.push({ key: k, value: v, important: IMPORTANT_KEYS.includes(k.toLowerCase()) })
  }
  return out
})

const importantRows = computed(() => rows.value.filter((r) => r.important))
const otherRows = computed(() => rows.value.filter((r) => !r.important))

async function run(): Promise<void> {
  const q = query.value.trim()
  if (!q) {
    ElMessage.warning('请输入域名或 IP')
    return
  }
  loading.value = true
  raw.value = ''
  try {
    const r = await whoisQuery(q)
    raw.value = r.text
    server.value = r.server
    elapsed.value = r.elapsedMs
    if (!r.text.trim()) ElMessage.warning('服务器返回空内容')
  } catch (e) {
    ElMessage.error(`查询失败：${(e as Error).message}`)
  } finally {
    loading.value = false
  }
}

async function copy(): Promise<void> {
  await navigator.clipboard.writeText(raw.value)
  ElMessage.success('已复制原文')
}

/** 解析到期剩余天数（容错多种日期格式） */
const expiryInfo = computed(() => {
  const d = importantRows.value.find((r) => /expiry|expiration/i.test(r.key))
  if (!d) return ''
  const t = Date.parse(d.value)
  if (Number.isNaN(t)) return ''
  const days = Math.ceil((t - Date.now()) / 86400000)
  return days >= 0 ? `剩余 ${days} 天` : `已过期 ${-days} 天`
})
</script>

<template>
  <div class="whois-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input v-model="query" placeholder="域名或 IP，如 example.com / 8.8.8.8" clearable style="max-width: 380px" @keyup.enter="run">
          <template #prefix><el-icon><Search /></el-icon></template>
        </el-input>
        <el-button type="primary" :loading="loading" @click="run">查询</el-button>
        <el-radio-group v-model="viewMode" size="small">
          <el-radio-button value="parsed">结构化</el-radio-button>
          <el-radio-button value="raw">原文</el-radio-button>
        </el-radio-group>
        <el-button :icon="CopyDocument" :disabled="!raw" @click="copy">复制原文</el-button>
        <el-button :icon="Refresh" :disabled="!raw" @click="run">重新查询</el-button>
        <span class="meta" v-if="server">
          权威服务器 <span class="mono">{{ server }}</span> · {{ elapsed }} ms
        </span>
      </div>
    </el-card>

    <el-card shadow="never" v-if="raw" class="result-card">
      <template #header>
        <div class="head">
          <span>{{ query }} 查询结果</span>
          <el-tag v-if="expiryInfo" :type="expiryInfo.startsWith('已过期') ? 'danger' : 'success'" size="small">{{ expiryInfo }}</el-tag>
          <el-tag size="small" type="info">{{ rows.length }} 个字段</el-tag>
        </div>
      </template>

      <div v-if="viewMode === 'parsed'" class="parsed">
        <el-table :data="importantRows" size="small" class="tbl">
          <el-table-column prop="key" label="字段" width="220" />
          <el-table-column prop="value" label="值" min-width="300">
            <template #default="{ row }"><span class="mono selectable">{{ row.value }}</span></template>
          </el-table-column>
        </el-table>
        <el-collapse v-if="otherRows.length" class="mt">
          <el-collapse-item :title="`其它字段（${otherRows.length}）`" name="1">
            <el-table :data="otherRows" size="small" max-height="300">
              <el-table-column prop="key" label="字段" width="220" />
              <el-table-column prop="value" label="值" min-width="300" show-overflow-tooltip />
            </el-table>
          </el-collapse-item>
        </el-collapse>
        <el-alert v-if="importantRows.length === 0" title="未识别出常见字段，请切到「原文」查看" type="info" :closable="false" class="mt" />
      </div>

      <pre v-else class="raw selectable">{{ raw }}</pre>
    </el-card>

    <el-card shadow="never" v-else class="tip-card">
      <div class="tips">
        <p>Whois 走 TCP 43 明文协议（浏览器发不出这种连接，故由宿主导航）：先问 IANA 拿到该后缀的权威服务器，再查一次。</p>
        <ul>
          <li>常见字段：注册商、创建/到期时间、域名状态（clientTransferProhibited 等）、DNS 服务器、注册人国家</li>
          <li>.cn 等部分后缀注册局会隐藏注册人信息（GDPR/隐私政策）</li>
          <li>公司网络/防火墙可能封 43 端口，失败时会明确提示原因</li>
        </ul>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.whois-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .meta {
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.head {
  display: flex;
  align-items: center;
  gap: 10px;
}

.result-card {
  flex: 1;
  min-height: 0;

  .parsed {
    max-height: 100%;
    overflow: auto;
  }
}

.raw {
  margin: 0;
  padding: 12px 14px;
  border-radius: 8px;
  background: var(--el-fill-color-light);
  font-family: Consolas, monospace;
  font-size: 12px;
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-all;
  max-height: 60vh;
  overflow: auto;
}

.mono {
  font-family: Consolas, monospace;
  font-size: 12px;
}

.mt {
  margin-top: 10px;
}

.tips {
  font-size: 13px;
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  ul {
    padding-left: 18px;
    margin: 6px 0 0;
  }
}
</style>
