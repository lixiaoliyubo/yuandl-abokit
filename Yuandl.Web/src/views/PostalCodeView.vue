<script setup lang="ts">

/**
 * 邮编查询 —— 6 位码反查行政区 / 地区名正查邮编（内嵌地级市中心局码表）
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { Search, CopyDocument, Delete } from '@element-plus/icons-vue'
import {
  POSTAL_DATA,
  PROVINCE_BY_PREFIX,
  resolveCode,
  searchArea,
  type PostalEntry,
} from '@/utils/postal'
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

function doSearch(): void {
  const k = keyword.value.trim()
  searched.value = true
  exact.value = null
  near.value = []
  areaHits.value = []
  prefixInfo.value = ''

  if (!k) {
    ElMessage.warning('请输入邮编或地区名')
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
      ElMessage.info('未在本地码表中找到该邮编，尝试缩短位数或按地区名查询')
    }
  } else {
    mode.value = 'area'
    areaHits.value = searchArea(k)
    if (areaHits.value.length === 0) ElMessage.info('没有匹配的地区')
  }
}

function reset(): void {
  keyword.value = ''
  exact.value = null
  near.value = []
  areaHits.value = []
  prefixInfo.value = ''
  searched.value = false
}

async function copy(text: string): Promise<void> {
  await navigator.clipboard.writeText(text)
  ElMessage.success(`已复制 ${text}`)
}
</script>

<template>
  <div class="pc-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-input
          v-model="keyword"
          placeholder="输入 6 位邮编（如 437000）或地区名（如 咸宁 / 湖北 / 海淀）"
          clearable
          style="width: 420px"
          @keyup.enter="doSearch"
        />
        <el-button type="primary" :icon="Search" @click="doSearch">查询</el-button>
        <el-button :icon="Delete" @click="reset">清空</el-button>
        <span class="dim">本地码表 {{ POSTAL_DATA.length }} 条 · 无需联网</span>
      </div>
    </el-card>

    <!-- 邮编反查结果 -->
    <el-card v-if="mode === 'code' && searched" shadow="never">
      <template #header>
        <div class="hdr">
          <span>邮编反查</span>
          <span v-if="prefixInfo" class="dim">前 2 位 {{ keyword.slice(0, 2) }} → {{ prefixInfo }}</span>
        </div>
      </template>

      <div v-if="exact" class="result">
        <div class="code-big">{{ exact.code }}</div>
        <div class="meta">
          <div class="row"><label>省 / 直辖市</label><span>{{ exact.province }}</span></div>
          <div class="row"><label>城市</label><span>{{ exact.city }}</span></div>
          <div class="row"><label>区 / 县</label><span>{{ exact.district ?? '（该市中心局共用码）' }}</span></div>
        </div>
        <el-button :icon="CopyDocument" size="small" @click="copy(exact.code)">复制邮编</el-button>
      </div>

      <div v-else class="empty">
        本地码表未收录精确记录
        <template v-if="near.length > 0">，以下为同邮区（同前缀）地区，可据此归判：</template>
      </div>

      <el-table v-if="near.length > 0" :data="near" size="small" max-height="360">
        <el-table-column prop="code" label="邮编" width="100">
          <template #default="{ row }"><span class="mono">{{ row.code }}</span></template>
        </el-table-column>
        <el-table-column prop="province" label="省 / 直辖市" width="180" />
        <el-table-column prop="city" label="城市" min-width="160" />
        <el-table-column prop="district" label="区 / 县" width="140" />
        <el-table-column width="80" align="right">
          <template #default="{ row }">
            <el-button size="small" text @click="copy(row.code)">复制</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <!-- 地区名正查 -->
    <el-card v-if="mode === 'area' && searched" shadow="never">
      <template #header>地区名查询 · 命中 {{ areaHits.length }} 条</template>
      <el-table :data="areaHits" size="small" max-height="480">
        <el-table-column prop="code" label="邮编" width="100">
          <template #default="{ row }"><span class="mono">{{ row.code }}</span></template>
        </el-table-column>
        <el-table-column prop="province" label="省 / 直辖市" width="180" />
        <el-table-column prop="city" label="城市" min-width="170" />
        <el-table-column prop="district" label="区 / 县" width="140" />
        <el-table-column width="80" align="right">
          <template #default="{ row }">
            <el-button size="small" text @click="copy(row.code)">复制</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <!-- 省份浏览 -->
    <el-card shadow="never">
      <template #header>按省份浏览</template>
      <div class="prov-row">
        <el-select v-model="selectedProvince" placeholder="选择省份" clearable filterable style="width: 240px">
          <el-option v-for="p in provinces" :key="p" :label="p" :value="p" />
        </el-select>
      </div>
      <el-table v-if="provinceList.length > 0" :data="provinceList" size="small" max-height="420">
        <el-table-column prop="code" label="邮编" width="100">
          <template #default="{ row }"><span class="mono">{{ row.code }}</span></template>
        </el-table-column>
        <el-table-column prop="city" label="城市" min-width="200" />
        <el-table-column prop="district" label="区 / 县" width="160" />
        <el-table-column width="80" align="right">
          <template #default="{ row }">
            <el-button size="small" text @click="copy(row.code)">复制</el-button>
          </template>
        </el-table-column>
      </el-table>
    </el-card>

    <el-card shadow="never">
      <div class="tips">
        <p><b>编码规则</b>：中国邮政编码为 6 位。</p>
        <ul>
          <li>第 1 位：大区（华北 0、东北 1、华东 2、华中 3、华南 5、西南 6、西北 7）</li>
          <li>第 2 位：省 / 直辖市</li>
          <li>第 3 位：邮区（邮区中心局）</li>
          <li>第 4 位：县 / 市局</li>
          <li>第 5–6 位：投递局（00 通常为市中心局）</li>
        </ul>
        <p class="dim">
          本站码表收录地级市及以上中心局，用于日常填单与快速归判；精确到街道的投递局邮编请以中国邮政官方查询为准。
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
    font-size: 12px;
    color: var(--el-text-color-secondary);
  }
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;

  .dim {
    font-size: 12px;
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
    font-size: 34px;
    font-weight: 600;
    letter-spacing: 3px;
    color: var(--el-color-primary);
  }

  .meta {
    flex: 1;

    .row {
      display: flex;
      gap: 10px;
      font-size: 13px;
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
  font-size: 13px;
  color: var(--el-color-warning);
  margin-bottom: 10px;
}

.prov-row {
  margin-bottom: 10px;
}

.mono {
  font-family: Consolas, monospace;
  font-size: 12px;
}

.tips {
  font-size: 13px;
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
