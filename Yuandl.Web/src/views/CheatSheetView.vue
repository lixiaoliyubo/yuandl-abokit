<script setup lang="ts">

import { computed, ref } from 'vue'
import { useRoute } from 'vue-router'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  CONTENT_TYPES,
  STATUS_CODE_GROUPS,
  USER_AGENTS,
  matchesKeyword,
} from '@/utils/cheatSheet'
import { MIME_TYPES } from '@/utils/mimeType'
defineOptions({ name: "utility-cheat-sheet" });

/**
 * 开发者速查（HTTP 状态码 / User-Agent / Content-Type / MIME）
 * ----------------------------------------------------------------------------
 * 四个 Tab 共用顶部一个搜索框：
 *   · 状态码：按码值 / 英文短语 / 中文含义 / 场景说明 全文匹配；
 *   · UA：按浏览器名与 UA 串匹配；
 *   · Content-Type：按类型值与用途匹配；
 *   · MIME：按扩展名 / MIME 值 / 中文描述匹配（约 623 条，原独立页面已并入这里）。
 *
 * 每一行都能**单击复制**主要字段（状态码复制码值、UA 复制整串、CT/MIME 复制类型值），
 * 这是查表工具唯一真正需要的交互 —— 不用选文字再 Ctrl+C。
 */
const activeTab = ref<'status' | 'ua' | 'content' | 'mime'>('status')
const keyword = ref('')

// 旧路由 /utility/mime 会重定向到本页并带 ?tab=mime，这里尊重它
const route = useRoute()
if (route.query.tab === 'mime') {
  activeTab.value = 'mime'
}

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

const filteredGroups = computed(() =>
  STATUS_CODE_GROUPS.map((group) => ({
    ...group,
    items: group.items.filter((item) =>
      matchesKeyword([item.code, item.phrase, item.meaning, item.note], keyword.value),
    ),
  })).filter((group) => group.items.length > 0),
)

const filteredUas = computed(() =>
  USER_AGENTS.filter((item) => matchesKeyword([item.label, item.ua, item.note], keyword.value)),
)

const filteredContentTypes = computed(() =>
  CONTENT_TYPES.filter((item) => matchesKeyword([item.value, item.usage, item.note], keyword.value)),
)

/**
 * MIME 字典过滤。
 *
 * 🔴 与其它三个 Tab 不同：这里用 `includes` 而不是 `matchesKeyword`。
 *    扩展名只有 ".js" 这种短串，用户敲 "js" 必须能命中 —— 分词式匹配会把
 *    短词当成噪音过滤掉，MIME 查询反而查不出东西。
 *    另外描述也参与匹配（"图片"/"压缩"这类中文词是主要入口）。
 */
const filteredMimes = computed(() => {
  const q = keyword.value.trim().toLowerCase()
  if (!q) return MIME_TYPES
  return MIME_TYPES.filter(
    (item) =>
      item.ext.toLowerCase().includes(q)
      || item.mime.toLowerCase().includes(q)
      || item.desc.toLowerCase().includes(q),
  )
})

const totalCount = computed(
  () => filteredGroups.value.reduce((sum, group) => sum + group.items.length, 0),
)

async function copyText(text: string, label: string): Promise<void> {
  if (!text) {
    return
  }
  try {
    if (nativeBridgeAvailable.value) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(`${label}已复制`)
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

/** 状态码 → 语义色（1xx/2xx 绿… 按百位分组走） */
function toneOf(code: number): 'success' | 'info' | 'warning' | 'danger' | 'primary' {
  if (code < 200) {
    return 'info'
  }
  if (code < 300) {
    return 'success'
  }
  if (code < 400) {
    return 'primary'
  }
  if (code < 500) {
    return 'warning'
  }
  return 'danger'
}
</script>

<template>
  <div class="cheat">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="activeTab">
          <el-radio-button value="status">HTTP 状态码</el-radio-button>
          <el-radio-button value="ua">User-Agent</el-radio-button>
          <el-radio-button value="content">Content-Type</el-radio-button>
          <el-radio-button value="mime">MIME 类型</el-radio-button>
        </el-radio-group>

        <el-input
          v-model="keyword"
          class="search"
          placeholder="搜索码值 / 名称 / 说明，例如 401、上传、json、.png"
          clearable
        />

        <el-tag size="small" effect="plain">
          {{
            activeTab === 'status'
              ? `${totalCount} 条`
              : activeTab === 'ua'
                ? `${filteredUas.length} 条`
                : activeTab === 'content'
                  ? `${filteredContentTypes.length} 条`
                  : `${filteredMimes.length} 条`
          }}
        </el-tag>
      </div>
      <div class="hint">单击任意一行即可复制主要字段。</div>
    </el-card>

    <div class="body">
      <!-- ============ 状态码 ============ -->
      <template v-if="activeTab === 'status'">
        <el-empty v-if="!filteredGroups.length" description="没有匹配的状态码" :image-size="80" />
        <el-card v-for="group in filteredGroups" :key="group.title" shadow="never" class="group">
          <template #header>
            <span class="group-title">{{ group.title }}</span>
          </template>
          <div class="rows yd-zebra">
            <div
              v-for="item in group.items"
              :key="item.code"
              class="row row--status"
              :title="`点击复制 ${item.code}`"
              @click="copyText(String(item.code), `状态码 ${item.code}`)"
            >
              <el-tag class="code" :type="toneOf(item.code)" effect="plain">{{ item.code }}</el-tag>
              <span class="phrase mono">{{ item.phrase }}</span>
              <span class="meaning">{{ item.meaning }}</span>
              <span class="note">{{ item.note }}</span>
            </div>
          </div>
        </el-card>
      </template>

      <!-- ============ User-Agent ============ -->
      <el-card v-else-if="activeTab === 'ua'" shadow="never" class="group">
        <el-empty v-if="!filteredUas.length" description="没有匹配的 UA" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div
            v-for="item in filteredUas"
            :key="item.label"
            class="row row--ua"
            title="点击复制完整 UA"
            @click="copyText(item.ua, 'UA')"
          >
            <span class="ua-label">{{ item.label }}</span>
            <span class="ua-value mono">{{ item.ua }}</span>
            <span class="note">{{ item.note }}</span>
          </div>
        </div>
      </el-card>

      <!-- ============ Content-Type ============ -->
      <el-card v-else-if="activeTab === 'content'" shadow="never" class="group">
        <el-empty v-if="!filteredContentTypes.length" description="没有匹配的 Content-Type" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div
            v-for="item in filteredContentTypes"
            :key="item.value"
            class="row row--content"
            title="点击复制 Content-Type"
            @click="copyText(item.value, 'Content-Type')"
          >
            <span class="ct-value mono">{{ item.value }}</span>
            <span class="meaning">{{ item.usage }}</span>
            <span class="note">{{ item.note }}</span>
          </div>
        </div>
      </el-card>

      <!-- ============ MIME 类型（原独立页面并入） ============ -->
      <el-card v-else shadow="never" class="group">
        <el-empty v-if="!filteredMimes.length" description="没有匹配的 MIME 类型" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div
            v-for="item in filteredMimes"
            :key="item.ext"
            class="row row--mime"
            :title="`点击复制 ${item.mime}`"
            @click="copyText(item.mime, `MIME（${item.ext}）`)"
          >
            <span class="ct-value mono">{{ item.ext }}</span>
            <span class="ct-value mono">{{ item.mime }}</span>
            <span class="note">{{ item.desc }}</span>
          </div>
        </div>
      </el-card>
    </div>
  </div>
</template>

<style scoped lang="scss">
.cheat {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 12px 16px;
  }
}

.toolbar-row {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.search {
  flex: 1;
  max-width: 420px;
  min-width: 220px;
}

.hint {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.body {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 12px;
  min-height: 0;
  overflow: auto;
}

.group {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 0;
  }
}

.group-title {
  font-weight: 600;
}

.rows {
  display: flex;
  flex-direction: column;
}

.row {
  display: grid;
  gap: 10px;
  align-items: baseline;
  padding: 7px 14px;
  font-size: 13px;
  cursor: pointer;
}

.row--status {
  grid-template-columns: 56px 190px 110px minmax(0, 1fr);
}

.row--ua,
.row--content {
  grid-template-columns: minmax(0, 1.4fr) minmax(0, 2fr) minmax(0, 1fr);
}

/* MIME：扩展名列固定窄，MIME 值一列，描述吃掉剩余 */
.row--mime {
  grid-template-columns: 90px minmax(0, 1.1fr) minmax(0, 2fr);
}

.code {
  justify-self: start;
  font-weight: 600;
}

.phrase {
  color: var(--el-text-color-regular);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.meaning {
  font-weight: 500;
  color: var(--el-text-color-primary);
}

.note {
  font-size: 12px;
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}

.ua-label {
  font-weight: 500;
  color: var(--el-text-color-primary);
}

.ua-value {
  font-size: 11px;
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.ct-value {
  font-size: 12px;
  color: var(--el-text-color-regular);
  word-break: break-all;
}
</style>
