<script setup lang="ts">

/**
 * 邮编查询 —— 6 位码反查行政区 / 地区名正查邮编（内嵌地级市中心局码表）
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { CopyDocument, Delete, Search } from '@element-plus/icons-vue'
import {
  POSTAL_DATA,
  PROVINCE_BY_PREFIX,
  resolveCode,
  searchArea,
  type PostalEntry,
} from '@/utils/postal'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
defineOptions({ name: "utility-postal-code" });

const keyword = ref('')
const mode = ref<'code' | 'area'>('code')
const exact = ref<PostalEntry | null>(null)
const near = ref<PostalEntry[]>([])
const areaHits = ref<PostalEntry[]>([])
const prefixInfo = ref('')
const searched = ref(false)

/** 省份下拉：去重后的省名 */
const provinces = computed(() => Array.from(new Set(POSTAL_DATA.map((e) => e.province))).sort())
const selectedProvince = ref('')

const provinceList = computed(() =>
  selectedProvince.value ? POSTAL_DATA.filter((e) => e.province === selectedProvince.value) : [],
)

/** 执行搜索。 */
function doSearch(): void {
  const k = keyword.value.trim()
  searched.value = true
  exact.value = null
  near.value = []
  areaHits.value = []
  prefixInfo.value = ''

  if (!k) {
    ElMessage.warning(t('pages.postalCode.needInput'))
    return
  }

  // 纯数字按邮编查，其余按地区名查
  if (/^\d{3,6}$/.test(k)) {
    mode.value = 'code'
    const r = resolveCode(k.padEnd(6, '0').slice(0, 6))
    exact.value = r.exact ?? null
    near.value = r.near
    const p2 = k.slice(0, 2)
    prefixInfo.value = PROVINCE_BY_PREFIX[p2] ?? ''
    if (!r.exact && r.near.length === 0) {
      ElMessage.info(t('pages.postalCode.notFound'))
    }
  } else {
    mode.value = 'area'
    areaHits.value = searchArea(k)
    if (areaHits.value.length === 0) ElMessage.info(t('pages.postalCode.noMatchingArea'))
  }
}

/** 重置状态。 */
function reset(): void {
  keyword.value = ''
  exact.value = null
  near.value = []
  areaHits.value = []
  prefixInfo.value = ''
  searched.value = false
}

/** 复制内容。 */
async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(t('pages.postalCode.copied', { p0: text }))
}
</script>

<template>
  <div class="pc-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input
          v-model="keyword"
          :placeholder="t('pages.postalCode.inputPlaceholder')"
          clearable
          style="width: 420px"
          @keyup.enter="doSearch"
        />
        <el-button type="primary" :icon="Search" @click="doSearch">{{ t('pages.postalCode.query') }}</el-button>
        <el-button :icon="Delete" @click="reset">{{ t('pages.postalCode.clear') }}</el-button>
        <span class="dim">{{ t('pages.postalCode.localTable') }} {{ POSTAL_DATA.length }}{{ t('pages.postalCode.offlineNote') }}{{ t('pages.postalCode.web') }}</span>
      </div>
    </el-card>

    <!-- 邮编反查结果 -->
    <el-card v-if="mode === 'code' && searched" shadow="never">
      <template #header>
        <div class="hdr">
          <span>{{ t('pages.postalCode.reverseLookup') }}</span>
          <span v-if="prefixInfo" class="dim">{{ t('pages.postalCode.first2') }} {{ keyword.slice(0, 2) }} → {{ prefixInfo }}</span>
        </div>
      </template>

      <div v-if="exact" class="result">
        <div class="code-big">{{ exact.code }}</div>
        <div class="meta">
          <div class="row"><label>{{ t('pages.postalCode.province') }}</label><span>{{ exact.province }}</span></div>
          <div class="row"><label>{{ t('pages.postalCode.city') }}</label><span>{{ exact.city }}</span></div>
          <div class="row"><label>{{ t('pages.postalCode.district') }}</label><span>{{ exact.district ?? t('pages.postalCode.sharedCode') }}</span></div>
        </div>
        <el-button :icon="CopyDocument" size="small" @click="copy(exact.code)">{{ t('pages.postalCode.copyCode') }}</el-button>
      </div>

      <div v-else class="empty">{{ t('pages.postalCode.noExactRecord') }}
        <template v-if="near.length > 0">{{ t('pages.postalCode.sameAreaHint') }}</template>
      </div>

      <el-table v-if="near.length > 0" :data="near" size="small" max-height="360">
        <el-table-column prop="code" :label="t('pages.postalCode.colCode')" width="100">
          <template #default="{ row }"><span class="mono">{{ row.code }}</span></template>
        </el-table-column>
        <el-table-column prop="province" :label="t('pages.postalCode.province')" width="180" />
        <el-table-column prop="city" :label="t('pages.postalCode.city')" min-width="160" />
        <el-table-column prop="district" :label="t('pages.postalCode.district')" width="140" />
        <el-table-column width="80" align="right">
          <template #default="{ row }">
            <el-button size="small" text :icon="CopyDocument" @click="copy(row.code)">{{ t('pages.postalCode.copy') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <!-- 地区名正查 -->
    <el-card v-if="mode === 'area' && searched" shadow="never">
      <template #header>{{ t('pages.postalCode.areaQueryHits') }} {{ areaHits.length }}{{ t('pages.postalCode.hitsCount') }}</template>
      <el-table :data="areaHits" size="small" max-height="480">
        <el-table-column prop="code" :label="t('pages.postalCode.colCode')" width="100">
          <template #default="{ row }"><span class="mono">{{ row.code }}</span></template>
        </el-table-column>
        <el-table-column prop="province" :label="t('pages.postalCode.province')" width="180" />
        <el-table-column prop="city" :label="t('pages.postalCode.city')" min-width="170" />
        <el-table-column prop="district" :label="t('pages.postalCode.district')" width="140" />
        <el-table-column width="80" align="right">
          <template #default="{ row }">
            <el-button size="small" text :icon="CopyDocument" @click="copy(row.code)">{{ t('pages.postalCode.copy') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <!-- 省份浏览 -->
    <el-card shadow="never">
      <template #header>{{ t('pages.postalCode.browseByProvince') }}</template>
      <div class="prov-row">
        <el-select v-model="selectedProvince" :placeholder="t('pages.postalCode.selectProvince')" clearable filterable style="width: 240px">
          <el-option v-for="p in provinces" :key="p" :label="p" :value="p" />
        </el-select>
      </div>
      <el-table v-if="provinceList.length > 0" :data="provinceList" size="small" max-height="420">
        <el-table-column prop="code" :label="t('pages.postalCode.colCode')" width="100">
          <template #default="{ row }"><span class="mono">{{ row.code }}</span></template>
        </el-table-column>
        <el-table-column prop="city" :label="t('pages.postalCode.city')" min-width="200" />
        <el-table-column prop="district" :label="t('pages.postalCode.district')" width="160" />
        <el-table-column width="80" align="right">
          <template #default="{ row }">
            <el-button size="small" text :icon="CopyDocument" @click="copy(row.code)">{{ t('pages.postalCode.copy') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card shadow="never">
      <div class="tips">
        <p><b>{{ t('pages.postalCode.encodingRule') }}</b>{{ t('pages.postalCode.sixDigits') }}</p>
        <ul>
          <li>{{ t('pages.postalCode.digit1') }}</li>
          <li>{{ t('pages.postalCode.digit2') }}</li>
          <li>{{ t('pages.postalCode.digit3') }}</li>
          <li>{{ t('pages.postalCode.digit4') }}</li>
          <li>{{ t('pages.postalCode.digit56') }}</li>
        </ul>
        <p class="dim">{{ t('pages.postalCode.coverageNote') }}{{ t('pages.postalCode.officialNote') }}
        </p>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.pc-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .dim {
    margin-left: auto;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;

  .dim {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.result {
  display: flex;
  align-items: center;
  gap: 24px;
  padding: 8px 4px 16px;
  border-bottom: 1px dashed var(--el-border-color-lighter);
  margin-bottom: 12px;

  .code-big {
    font-family: Consolas, monospace;
    font-size: var(--yd-font-hero);
    font-weight: 600;
    letter-spacing: 3px;
    color: var(--el-color-primary);
  }

  .meta {
    flex: 1;

    .row {
      display: flex;
      gap: 10px;
      font-size: var(--yd-font-xs);
      line-height: 1.9;

      label {
        width: 90px;
        flex-shrink: 0;
        color: var(--el-text-color-secondary);
      }
    }
  }
}

.empty {
  font-size: var(--yd-font-xs);
  color: var(--el-color-warning);
  margin-bottom: 10px;
}

.prov-row {
  margin-bottom: 10px;
}

.mono {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}

.tips {
  font-size: var(--yd-font-xs);
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  p {
    margin: 0 0 6px;
  }

  ul {
    padding-left: 18px;
    margin: 0 0 8px;
  }
}
</style>
