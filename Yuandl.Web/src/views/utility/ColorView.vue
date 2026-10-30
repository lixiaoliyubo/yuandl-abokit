<script setup lang="ts">

import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { Delete, Document, Download, Tickets } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, nowLocalIso } from '@/api/appData'
import { HostCallError, formatHostError } from '@/api/bridge'
import type { ColorInfoDto } from '@/types/host'
import { NAMED_COLORS } from '@/utils/colorData'
import { colorToModel, type DataColor } from '@/utils/color'
import { usePageLoading } from '@/composables/usePageLoading'
defineOptions({ name: "debugging-color" });

/**
 * 常用颜色（颜色收藏）
 * ----------------------------------------------------------------------------
 * 核心：141 个 WPF 命名颜色 + DataColor.ToModel（颜色命名 / 反差色=补色）。
 *
 * 🔴 持久化：落**远程库** `Color_Info` —— 按 `ColorCode` 判存在，存在则删、不存在则插；
 * 读取无 ORDER BY，前端按 `id` 升序呈现（即「插入序」）。
 * 库里的值可能是 `#AARRGGBB` 格式，本页 `colorValue` 是 `#RRGGBB`（`colorToModel` 两种都吃）。
 * 导出用浏览器下载。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/color.ts` 的 `color` 命名空间下。
 */

const { t, locale } = useI18n()

/**
 * 远程库操作失败的话术。
 *
 * 🔴 不用 `api/appData.ts` 的 `describeDataError` —— 它写死在共享层（含中文），
 *    还有别的未迁移页面在用，改它会波及别人；本页改走自己的词条。
 */
function dataError(cause: unknown, messageKey: string): string {
  const detail = formatHostError(cause)
  if (cause instanceof HostCallError) {
    if (cause.code === 'DbNotConfigured') {
      return t('pages.color.dbNotConfigured', { msg: detail })
    }
    if (cause.code === 'UnknownTable') {
      return t('pages.color.unknownTable', { msg: detail })
    }
  }
  return t(`pages.color.${messageKey}`, { msg: detail })
}

const nativeBridgeAvailable = isDomainAvailable('native')

// 141 个命名颜色 → DataColor（运行时由 colorToModel 计算）
const allColors: DataColor[] = NAMED_COLORS.map((c) => colorToModel(c.hex, c.name, false)!).filter(Boolean)

// 收藏（远程库行；`colorCode` 即 hex）
const favoriteRows = ref<ColorInfoDto[]>([])

/** 首屏加载态（收藏颜色列表拉取期间盖一层 loading 遮罩）。 */
const { pageLoading, markLoaded } = usePageLoading()

/** 判存在用集合（141 个颜色逐个 `includes` 会是 O(n·m)，改 O(1)） */
const followedSet = computed(() => new Set(favoriteRows.value.map((r) => r.colorCode)))

// 当前选中颜色
const curColor = ref<DataColor>(allColors[0])

// 搜索关键字
const searchText = ref('')

// 自定义 hex 输入
const hexInput = ref(allColors[0].colorValue)

/**
 * 收藏面板的渲染模型。
 *
 * 用 `colorToModel(库里的 colorCode)` 现算（而不是去 141 个命名色里 find）：
 * 用户可以在下方输入框里存入**任意 hex**（如 `#010203`），那种颜色不在 `NAMED_COLORS` 里，
 * 若按命名色匹配会被静默过滤掉 —— 面板里看不到、却已经在库里。
 * 故对每行都做 `DataColor.ToModel` 后直接显示。
 */
const favoriteModels = computed(() =>
  favoriteRows.value
    .map((r) => colorToModel(r.colorCode))
    .filter((c): c is DataColor => !!c),
)

/** 判断是否 Followed。 */
function isFollowed(hex: string): boolean {
  return followedSet.value.has(hex)
}

/**
 * 颜色显示名。
 *
 * 🔴 颜色名是「颜色本身的数据」，但它有中英两套 —— 中文态用中文名（爱丽丝蓝），
 *    英文态用 WPF 名（AliceBlue）；收藏色（自定义 hex）没有 WPF 名，回落到英文分桶名。
 *    `locale` 是响应式的，切语言会跟着刷新。
 */
function colorNameOf(c: DataColor): string {
  return locale.value === 'en-US' ? c.name || c.colorName : c.colorTitle
}

/** 「中文名称 / WPF 名称」那一栏：两种语言下标题与取值一起换 */
const nameRow = computed(() => {
  if (locale.value !== 'en-US') {
    return { label: t('pages.color.labelName'), value: curColor.value.colorTitle }
  }
  // 英文态不显示中文名：有 WPF 名就显示 WPF 名，没有（自定义 hex）就回落成英文分桶名
  return { label: t('pages.color.labelName'), value: curColor.value.name || curColor.value.colorName }
})

/** 从远程库加载收藏（旧 `ReloadFollow`） */
async function loadFavorites(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const rows = await hostApi.data.list<ColorInfoDto>(APP_TABLES.color)
    favoriteRows.value = [...rows].sort((a, b) => a.id - b.id)
  } catch (cause: unknown) {
    favoriteRows.value = []
    ElMessage.error(dataError(cause, 'loadFavoritesFailed'))
  }
}

/** 收藏/取消收藏（已存在则删、否则插入） */
async function toggleFollow(hex: string): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.color.bridgeUnavailable'))
    return
  }

  const row = favoriteRows.value.find((r) => r.colorCode === hex)
  try {
    if (row) {
      await hostApi.data.remove(APP_TABLES.color, row.id)
      favoriteRows.value = favoriteRows.value.filter((r) => r.id !== row.id)
    } else {
      const createTime = nowLocalIso()
      const id = await hostApi.data.insert(APP_TABLES.color, { colorCode: hex, createTime })
      favoriteRows.value = [...favoriteRows.value, { id, colorCode: hex, createTime }]
    }
  } catch (cause: unknown) {
    ElMessage.error(dataError(cause, row ? 'removeFavoriteFailed' : 'addFavoriteFailed'))
  }
}

/** 选择颜色。 */
function selectColor(model: DataColor): void {
  curColor.value = model
  hexInput.value = model.colorValue
}

/** 输入 hex（正则校验 #RGB/#RRGGBB） */
function applyHexInput(): void {
  const text = hexInput.value.trim()
  const model = colorToModel(text, '', false)
  if (model) {
    curColor.value = model
  }
}

/** 原生颜色选择器（#RRGGBB） */
function onNativePick(e: Event): void {
  const val = (e.target as HTMLInputElement).value
  const model = colorToModel(val, '', false)
  if (model) {
    selectColor(model)
  }
}

/** 复制文本。 */
function copyText(text: string, label = text): void {
  if (!text) return
  navigator.clipboard
    .writeText(text)
    .then(() => ElMessage.success(t('pages.color.copied', { label })))
    .catch((cause: unknown) =>
      ElMessage.error(t('pages.color.copyFailed', { msg: formatHostError(cause) })),
    )
}

/** 移除收藏。 */
function removeFavorite(hex: string): void {
  void toggleFollow(hex)
}

/** 下载文件。 */
function download(content: string, filename: string, mime: string): void {
  const blob = new Blob([content], { type: mime })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  a.click()
  URL.revokeObjectURL(url)
}

/** 导出收藏（txt/json 两种，键序保持一致） */
function exportFavorites(format: 'txt' | 'json'): void {
  // 🔴 导出字段名**不随界面语言变** —— 它是数据格式（下游脚本按字段名解析），不是 UI 文案。
  const rows = favoriteModels.value.map((c) => ({
    颜色: c.colorValue,
    颜色名称: c.colorName,
    中文名称: c.colorTitle,
    反差色: c.colorEntary,
    RGB: c.colorRgb,
  }))
  if (rows.length === 0) {
    ElMessage.warning(t('pages.color.noFavoritesToExport'))
    return
  }
  if (format === 'txt') {
    const content = rows
      .map((d) => Object.entries(d).map(([k, v]) => `${k}: ${v}`).join('\r\n'))
      .join('\r\n-------------\r\n')
    download(content, 'colors.txt', 'text/plain')
  } else {
    download(JSON.stringify(rows), 'colors.json', 'application/json')
  }
}

/**
 * 搜索过滤：显示名（中文名 / WPF 名，按语言切换的那个）/ ColorName / ColorValue(hex) / ColorRgb 匹配，
 * 大小写敏感。显示名必须参与匹配 —— 否则英文态下看到的 WPF 名（如 AliceBlue）搜不出来。
 */
const filtered = computed(() => {
  const q = searchText.value.trim()
  if (!q) return allColors
  return allColors.filter(
    (c) =>
      c.colorName.includes(q) ||
      c.name.includes(q) ||
      c.colorTitle.includes(q) ||
      c.colorValue.includes(q) ||
      c.colorRgb.includes(q),
  )
})

onMounted(() => {
  // 首屏要拉「收藏颜色」列表：加载期间盖一层 loading，
  // 完成后一定收起（.finally 兜住失败，避免遮罩卡住）
  void loadFavorites().finally(markLoaded)
})
</script>

<template>
  <div v-loading="pageLoading" class="color-page">
    <!-- 当前颜色面板 -->
    <el-card shadow="never" class="cur-panel">
      <div class="cur-grid">
        <div class="cur-left">
          <div class="cur-inputs">
            <el-input v-model="hexInput" placeholder="#RRGGBB" class="hex-input" @keyup.enter="applyHexInput" @blur="applyHexInput" />
            <input type="color" class="native-picker" :value="curColor.colorValue.slice(0, 7)" @input="onNativePick" />
            <el-button type="primary" :icon="Delete" @click="toggleFollow(curColor.colorValue)">
              {{ isFollowed(curColor.colorValue) ? t('pages.color.removeFavorite') : t('pages.color.addFavorite') }}
            </el-button>
          </div>

          <div class="fav-block">
            <div class="fav-header">
              <span class="fav-title">{{ t('pages.color.favoritesTitle') }}</span>
              <el-dropdown v-if="favoriteModels.length" trigger="click" @command="exportFavorites">
                <el-button size="small" text :icon="Download">{{ t('pages.color.exportMenu') }}</el-button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item command="txt"><el-icon><Document /></el-icon>{{ t('pages.color.exportTxt') }}</el-dropdown-item>
                    <el-dropdown-item command="json"><el-icon><Tickets /></el-icon>{{ t('pages.color.exportJson') }}</el-dropdown-item>
                  </el-dropdown-menu>
                </template>
              </el-dropdown>
            </div>
            <div v-if="favoriteModels.length" class="fav-swatches">
              <div
                v-for="c in favoriteModels"
                :key="c.colorValue"
                class="fav-swatch"
                :title="t('pages.color.favSwatchTitle', { name: colorNameOf(c), value: c.colorValue })"
                :style="{ background: c.colorValue }"
                @click="selectColor(c)"
                @contextmenu.prevent="removeFavorite(c.colorValue)"
              >
                <span class="fav-dot" :style="{ background: c.colorEntary }"></span>
              </div>
            </div>
            <el-empty v-else :image-size="40" :description="t('pages.color.noFavorites')" />
          </div>
        </div>

        <div class="cur-detail">
          <el-descriptions :column="2" size="small" border>
            <el-descriptions-item :label="t('pages.color.labelColor')">
              <span class="swatch" :style="{ background: curColor.colorValue }"></span>
            </el-descriptions-item>
            <el-descriptions-item :label="t('pages.color.labelColorName')">
              <el-button size="small" text @click="copyText(curColor.colorName)">{{ curColor.colorName }}</el-button>
            </el-descriptions-item>
            <el-descriptions-item :label="nameRow.label">{{ nameRow.value }}</el-descriptions-item>
            <el-descriptions-item label="HEX">
              <el-button size="small" text @click="copyText(curColor.colorValue)">{{ curColor.colorValue }}</el-button>
            </el-descriptions-item>
            <el-descriptions-item :label="t('pages.color.labelContrast')">
              <span class="swatch" :style="{ background: curColor.colorEntary }"></span>
            </el-descriptions-item>
            <el-descriptions-item label="RGB">
              <el-button size="small" text @click="copyText(curColor.colorRgb)">{{ curColor.colorRgb }}</el-button>
            </el-descriptions-item>
          </el-descriptions>
        </div>
      </div>
    </el-card>

    <!-- 搜索 -->
    <el-card shadow="never" class="search-card">
      <div class="toolbar">
        <el-input v-model="searchText" :placeholder="t('pages.color.searchPlaceholder')" clearable class="search" />
        <span class="count">{{ t('pages.color.totalCount', { count: filtered.length }) }}</span>
      </div>
    </el-card>

    <!-- 颜色网格 -->
    <div class="grid">
      <div v-for="c in filtered" :key="c.colorValue" class="color-card" :title="colorNameOf(c)" @click="selectColor(c)">
        <div class="color-swatch" :style="{ background: c.colorValue }">
          <span class="color-swatch-label" :style="{ color: c.colorEntary }">{{ colorNameOf(c) }}</span>
        </div>
        <div class="color-meta">
          <el-button size="small" text @click.stop="copyText(c.colorName)">{{ c.colorName }}</el-button>
          <el-button size="small" text @click.stop="copyText(c.colorValue)">{{ c.colorValue }}</el-button>
          <el-button size="small" text @click.stop="copyText(c.colorRgb)">{{ c.colorRgb }}</el-button>
        </div>
        <el-button
          class="star"
          size="small"
          :type="isFollowed(c.colorValue) ? 'warning' : 'default'"
          circle
          @click.stop="toggleFollow(c.colorValue)"
        >
          {{ isFollowed(c.colorValue) ? '★' : '☆' }}
        </el-button>
      </div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.color-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  overflow: auto;
}

.cur-grid {
  display: flex;
  gap: 20px;
  align-items: flex-start;
}

.cur-left {
  flex: 1;
  min-width: 0;
}

.cur-inputs {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 10px;
  margin-bottom: 12px;
}

.cur-inputs > .el-button {
  /* 英文态按钮文案更长（Add to favorites），不允许被挤扁 */
  flex-shrink: 0;
  white-space: nowrap;
}

.hex-input {
  max-width: 180px;
}

.native-picker {
  width: 40px;
  height: 32px;
  padding: 0;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  cursor: pointer;
  background: none;
}

.fav-title {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.fav-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
}

.fav-swatches {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.fav-swatch {
  width: 28px;
  height: 28px;
  border-radius: 4px;
  cursor: pointer;
  border: 1px solid var(--el-border-color);
  display: flex;
  align-items: center;
  justify-content: center;
  transition: transform 0.12s;
}

.fav-swatch:hover {
  transform: scale(1.15);
}

.fav-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
}

.cur-detail {
  /* 英文态表头更长（Contrast color / WPF name），给宽一点免得内容被挤没 */
  width: 380px;
  flex-shrink: 0;
}

.swatch {
  display: inline-block;
  width: 48px;
  height: 20px;
  border-radius: 3px;
  border: 1px solid var(--el-border-color);
  vertical-align: middle;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
}

.search {
  max-width: 360px;
}

.count {
  color: var(--el-text-color-secondary);
  font-size: var(--yd-font-xs);
}

.grid {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
  gap: 10px;
}

.color-card {
  position: relative;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 6px;
  overflow: hidden;
  cursor: pointer;
  transition: box-shadow 0.15s, border-color 0.15s;
  background: var(--el-bg-color);
}

.color-card:hover {
  border-color: var(--el-color-primary);
  box-shadow: 0 2px 8px var(--el-box-shadow-light);
}

.color-swatch {
  height: 48px;
  display: flex;
  align-items: center;
  justify-content: center;
}

.color-swatch-label {
  font-size: var(--yd-font-xs);
  font-weight: 600;
  text-shadow: 0 1px 2px rgba(0, 0, 0, 0.2);
  /* 英文态显示 WPF 名（如 LightGoldenrodYellow）比中文名长，截断而不是撑破色块 */
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.color-meta {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  padding: 4px 8px 4px;
}

.star {
  position: absolute;
  top: 4px;
  right: 4px;
}
</style>
