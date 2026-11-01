<!--
  工具：域名 Whois 查询（菜单：网络与调试）
  路由：/debugging/whois
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：@/api/host
-->

<script setup lang="ts">

/**
 * 域名 / Whois 查询 —— 宿主 native.WhoisQuery（TCP 43 直连，先问 IANA 拿权威服务器）
 * 结果按「键: 值」解析成表格，标出注册商/创建/到期/状态等关键字段，同时保留原文
 */

import { CopyDocument, Refresh, Search } from '@element-plus/icons-vue'
import { whoisQuery } from '@/api/host'
defineOptions({ name: "debugging-whois" });

const { t } = useI18n()

const query = ref('example.com')
const loading = ref(false)
const raw = ref('')
const server = ref('')
const elapsed = ref(0)
const viewMode = ref<'parsed' | 'raw'>('parsed')

interface Row {
  /** 字段名，取冒号前原文；判定关键字段时临时转小写比对 */
  key: string
  /** 字段值，冒号后内容 trim 所得；单行超过 300 字符的会被丢弃 */
  value: string
  /** 是否属于关键字段（命中 IMPORTANT_KEYS，卡片上方单独展示） */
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

/** 运行目标。 */
async function run(): Promise<void> {
  const q = query.value.trim()
  if (!q) {
    ElMessage.warning(t('pages.whois.warnEmpty'))
    return
  }
  loading.value = true
  raw.value = ''
  try {
    const r = await whoisQuery(q)
    raw.value = r.text
    server.value = r.server
    elapsed.value = r.elapsedMs
    if (!r.text.trim()) ElMessage.warning(t('pages.whois.warnEmptyResponse'))
  } catch (e) {
    ElMessage.error(t('pages.whois.errQuery', { msg: (e as Error).message }))
  } finally {
    loading.value = false
  }
}

/** 复制内容。 */
async function copy(): Promise<void> {
  await navigator.clipboard.writeText(raw.value)
  ElMessage.success(t('pages.whois.copied'))
}

/**
 * 解析到期剩余天数（容错多种日期格式）。
 * 🔴 返回结构化结果而非成品文案 —— 「是否已过期」要用数值判断，
 *    不能靠中文字符串前缀（切到英文后前缀就变了）。
 */
const expiryInfo = computed<{ days: number; expired: boolean } | null>(() => {
  const d = importantRows.value.find((r) => /expiry|expiration/i.test(r.key))
  if (!d) return null
  const parsed = Date.parse(d.value)
  if (Number.isNaN(parsed)) return null
  const days = Math.ceil((parsed - Date.now()) / 86400000)
  return { days, expired: days < 0 }
})

/** 到期信息的成品文案（按语言取词条） */
const expiryText = computed(() => {
  if (!expiryInfo.value) return ''
  const { days, expired } = expiryInfo.value
  return expired
    ? t('pages.whois.daysExpired', { days: -days })
    : t('pages.whois.daysLeft', { days })
})
</script>

<template>
  <div class="whois-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input v-model="query" :placeholder="t('pages.whois.placeholder')" clearable style="max-width: 380px" @keyup.enter="run">
          <template #prefix><el-icon><Search /></el-icon></template>
        </el-input>
        <el-button type="primary" :loading="loading" :icon="Search" @click="run">{{ t('pages.whois.query') }}</el-button>
        <el-radio-group v-model="viewMode">
          <el-radio-button value="parsed">{{ t('pages.whois.viewParsed') }}</el-radio-button>
          <el-radio-button value="raw">{{ t('pages.whois.viewRaw') }}</el-radio-button>
        </el-radio-group>
        <el-button :icon="CopyDocument" :disabled="!raw" @click="copy">{{ t('pages.whois.copyRaw') }}</el-button>
        <el-button :icon="Refresh" :disabled="!raw" @click="run">{{ t('pages.whois.requery') }}</el-button>
        <span class="meta" v-if="server">
          {{ t('pages.whois.authServer') }} <span class="mono">{{ server }}</span> · {{ elapsed }} ms
        </span>
      </div>
    </el-card>

    <el-card shadow="never" v-if="raw" class="result-card">
      <template #header>
        <div class="head">
          <span>{{ t('pages.whois.resultTitle', { query }) }}</span>
          <el-tag v-if="expiryText" :type="expiryInfo?.expired ? 'danger' : 'success'" size="small">{{ expiryText }}</el-tag>
          <el-tag size="small" type="info">{{ t('pages.whois.fieldCount', { count: rows.length }) }}</el-tag>
        </div>
      </template>

      <div v-if="viewMode === 'parsed'" class="parsed">
        <el-table :data="importantRows" size="small" class="tbl">
          <el-table-column prop="key" :label="t('pages.whois.colField')" width="220" />
          <el-table-column prop="value" :label="t('pages.whois.colValue')" min-width="300">
            <template #default="{ row }"><span class="mono selectable">{{ row.value }}</span></template>
          </el-table-column>
        </el-table>
        <el-collapse v-if="otherRows.length" class="mt">
          <el-collapse-item :title="t('pages.whois.otherFields', { count: otherRows.length })" name="1">
            <el-table :data="otherRows" size="small" max-height="300">
              <el-table-column prop="key" :label="t('pages.whois.colField')" width="220" />
              <el-table-column prop="value" :label="t('pages.whois.colValue')" min-width="300" show-overflow-tooltip />
            </el-table>
          </el-collapse-item>
        </el-collapse>
        <el-alert v-if="importantRows.length === 0" :title="t('pages.whois.noCommonFields')" type="info" :closable="false" class="mt" />
      </div>

      <pre v-else class="raw selectable">{{ raw }}</pre>
    </el-card>

    <el-card shadow="never" v-else class="tip-card">
      <div class="tips">
        <p>{{ t('pages.whois.tipIntro') }}</p>
        <ul>
          <li>{{ t('pages.whois.tipFields') }}</li>
          <li>{{ t('pages.whois.tipPrivacy') }}</li>
          <li>{{ t('pages.whois.tipFirewall') }}</li>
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
    font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-all;
  max-height: 60vh;
  overflow: auto;
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--ydl-font-xs);
}

.mt {
  margin-top: 10px;
}

.tips {
  font-size: var(--ydl-font-xs);
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  ul {
    padding-left: 18px;
    margin: 6px 0 0;
  }
}
</style>
