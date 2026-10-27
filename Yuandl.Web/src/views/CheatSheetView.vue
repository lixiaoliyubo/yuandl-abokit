<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { useRoute } from 'vue-router'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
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
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/cheatSheet.ts`
 *    的 `cheatSheet` 命名空间下；**表里的数据**（含义 / 说明 / 描述）本身是
 *    中英双份存在数据源里，视图按 `locale` 二选一渲染。
 */
const { t, locale } = useI18n()

const activeTab = ref<'status' | 'ua' | 'content' | 'mime'>('status')
const keyword = ref('')

// 旧路由 /utility/mime 会重定向到本页并带 ?tab=mime，这里尊重它
const route = useRoute()
if (route.query.tab === 'mime') {
  activeTab.value = 'mime'
}

const nativeBridgeAvailable = computed(() => isDomainAvailable('native'))

/** 英文态（英文文案普遍比中文长，行内栅格要另给一套列宽） */
const isEn = computed(() => locale.value === 'en-US')

/**
 * 中英二选一。
 *
 * 🔴 `locale` 来自 `useI18n()`，是**响应式**的 —— 切语言时表格会跟着重渲染。
 *    （不要在模块级放 `currentLocale` 变量：那样切语言不刷新。）
 */
function pick(zhText: string, enText: string): string {
  return locale.value === 'en-US' ? enText : zhText
}

/**
 * 状态码过滤。
 *
 * 🔴 中英两套文案**都**参与匹配 —— 英文态下用中文词（"上传"）也能搜到。
 */
const filteredGroups = computed(() =>
  STATUS_CODE_GROUPS.map((group) => ({
    ...group,
    items: group.items.filter((item) =>
      matchesKeyword(
        [item.code, item.phrase, item.meaning, item.meaningEn, item.note, item.noteEn],
        keyword.value,
      ),
    ),
  })).filter((group) => group.items.length > 0),
)

const filteredUas = computed(() =>
  USER_AGENTS.filter((item) =>
    matchesKeyword([item.label, item.labelEn, item.ua, item.note, item.noteEn], keyword.value),
  ),
)

const filteredContentTypes = computed(() =>
  CONTENT_TYPES.filter((item) =>
    matchesKeyword([item.value, item.usage, item.usageEn, item.note, item.noteEn], keyword.value),
  ),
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
      || item.desc.toLowerCase().includes(q)
      || item.descEn.toLowerCase().includes(q),
  )
})

const totalCount = computed(
  () => filteredGroups.value.reduce((sum, group) => sum + group.items.length, 0),
)

/** 复制文本。 */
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
    ElMessage.success(t('pages.cheatSheet.copied', { label }))
  } catch (cause: unknown) {
    ElMessage.error(
      t('pages.cheatSheet.copyFailed', { msg: formatHostError(cause) }),
    )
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
  <div class="cheat" :class="{ 'cheat--en': isEn }">
    <el-card shadow="never" class="toolbar">
      <div class="toolbar-row">
        <el-radio-group v-model="activeTab">
          <el-radio-button value="status">{{ t('pages.cheatSheet.tabStatus') }}</el-radio-button>
          <el-radio-button value="ua">{{ t('pages.cheatSheet.tabUa') }}</el-radio-button>
          <el-radio-button value="content">{{ t('pages.cheatSheet.labelContent') }}</el-radio-button>
          <el-radio-button value="mime">{{ t('pages.cheatSheet.tabMime') }}</el-radio-button>
        </el-radio-group>

        <el-input
          v-model="keyword"
          class="search"
          :placeholder="t('pages.cheatSheet.searchPlaceholder')"
          clearable
        />

        <el-tag size="small" effect="plain">
          {{
            t('pages.cheatSheet.count', {
              count:
                activeTab === 'status'
                  ? totalCount
                  : activeTab === 'ua'
                    ? filteredUas.length
                    : activeTab === 'content'
                      ? filteredContentTypes.length
                      : filteredMimes.length,
            })
          }}
        </el-tag>
      </div>
      <div class="hint">{{ t('pages.cheatSheet.hint') }}</div>
    </el-card>

    <div class="body">
      <!-- ============ 状态码 ============ -->
      <template v-if="activeTab === 'status'">
        <el-empty v-if="!filteredGroups.length" :description="t('pages.cheatSheet.emptyStatus')" :image-size="80" />
        <el-card v-for="group in filteredGroups" :key="group.title" shadow="never" class="group">
          <template #header>
            <span class="group-title">{{ pick(group.title, group.titleEn) }}</span>
          </template>
          <div class="rows yd-zebra">
            <div
              v-for="item in group.items"
              :key="item.code"
              class="row row--status"
              :title="t('pages.cheatSheet.tipCopyCode', { code: item.code })"
              @click="copyText(String(item.code), t('pages.cheatSheet.labelStatusCode', { code: item.code }))"
            >
              <el-tag class="code" :type="toneOf(item.code)" effect="plain">{{ item.code }}</el-tag>
              <span class="phrase mono">{{ item.phrase }}</span>
              <span class="meaning">{{ pick(item.meaning, item.meaningEn) }}</span>
              <span class="note">{{ pick(item.note, item.noteEn) }}</span>
            </div>
          </div>
        </el-card>
      </template>

      <!-- ============ User-Agent ============ -->
      <el-card v-else-if="activeTab === 'ua'" shadow="never" class="group">
        <el-empty v-if="!filteredUas.length" :description="t('pages.cheatSheet.emptyUa')" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div
            v-for="item in filteredUas"
            :key="item.label"
            class="row row--ua"
            :title="t('pages.cheatSheet.tipCopyUa')"
            @click="copyText(item.ua, t('pages.cheatSheet.labelUa'))"
          >
            <span class="ua-label">{{ pick(item.label, item.labelEn) }}</span>
            <span class="ua-value mono">{{ item.ua }}</span>
            <span class="note">{{ pick(item.note, item.noteEn) }}</span>
          </div>
        </div>
      </el-card>

      <!-- ============ Content-Type ============ -->
      <el-card v-else-if="activeTab === 'content'" shadow="never" class="group">
        <el-empty v-if="!filteredContentTypes.length" :description="t('pages.cheatSheet.emptyContent')" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div
            v-for="item in filteredContentTypes"
            :key="item.value"
            class="row row--content"
            :title="t('pages.cheatSheet.tipCopyContent')"
            @click="copyText(item.value, t('pages.cheatSheet.labelContent'))"
          >
            <span class="ct-value mono">{{ item.value }}</span>
            <span class="meaning">{{ pick(item.usage, item.usageEn) }}</span>
            <span class="note">{{ pick(item.note, item.noteEn) }}</span>
          </div>
        </div>
      </el-card>

      <!-- ============ MIME 类型（原独立页面并入） ============ -->
      <el-card v-else shadow="never" class="group">
        <el-empty v-if="!filteredMimes.length" :description="t('pages.cheatSheet.emptyMime')" :image-size="80" />
        <div v-else class="rows yd-zebra">
          <div
            v-for="item in filteredMimes"
            :key="item.ext"
            class="row row--mime"
            :title="t('pages.cheatSheet.tipCopyMime', { mime: item.mime })"
            @click="copyText(item.mime, t('pages.cheatSheet.labelMime', { ext: item.ext }))"
          >
            <span class="ct-value mono">{{ item.ext }}</span>
            <span class="ct-value mono">{{ item.mime }}</span>
            <span class="note">{{ pick(item.desc, item.descEn) }}</span>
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
  font-size: var(--yd-font-xs);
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
  font-size: var(--yd-font-xs);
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

/*
 * 🔴 英文态的文案普遍比中文长（"Unavailable for legal reasons" 顶三四个汉字），
 *    中文那套固定列宽（含义列 110px）会把内容挤扁甚至溢出 —— 英文态改成
 *    按比例分配的弹性列宽，字号不变但每列都拿得到足够空间。
 */
.cheat--en {
  .row--status {
    grid-template-columns: 56px minmax(0, 0.9fr) minmax(0, 0.9fr) minmax(0, 1.6fr);
  }

  .row--ua {
    grid-template-columns: minmax(0, 1fr) minmax(0, 1.6fr) minmax(0, 1.2fr);
  }

  .row--content {
    grid-template-columns: minmax(0, 1.2fr) minmax(0, 1fr) minmax(0, 1.4fr);
  }

  .row--mime {
    grid-template-columns: 90px minmax(0, 1.2fr) minmax(0, 1.6fr);
  }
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
  font-size: var(--yd-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-secondary);
}

.ua-label {
  font-weight: 500;
  color: var(--el-text-color-primary);
}

.ua-value {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.ct-value {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
  word-break: break-all;
}
</style>
