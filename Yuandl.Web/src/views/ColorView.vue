<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { Document, Tickets } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import type { ColorInfoDto } from '@/types/host'
import { NAMED_COLORS } from '@/utils/colorData'
import { colorToModel, type DataColor } from '@/utils/color'

/**
 * 常用颜色（颜色收藏）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Debugging/ColorPage`（XAML 207 + VM 236 行，WPF UI 血统）。
 * 核心：141 个 WPF 命名颜色 + DataColor.ToModel（颜色命名 / 反差色=补色）。
 *
 * 🔴 持久化（README §6.47 D2 决策）：落**远程库** `Color_Info`，逐条对齐旧
 * `ColorPageViewModel.OnFollowButton` —— 按 `ColorCode` 判存在，存在则删、不存在则插；
 * `ReloadFollow` 是 `Queryable<Color_Info>().ToList()`（无 ORDER BY），前端按 `id` 升序
 * 呈现以复刻「插入序」。
 * 差异（已登记）：旧版 WPF 的 `Color.ToString()` 产出 `#AARRGGBB`，本页 `colorValue`
 * 是 `#RRGGBB`；远程 `Color_Info` 探测时 0 行，无历史数据需兼容（`colorToModel` 两种都吃）。
 * 导出用浏览器下载替代 SaveFileDialog。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

// 141 个命名颜色 → DataColor（运行时由 colorToModel 计算，与旧实现逐字节一致）
const allColors: DataColor[] = NAMED_COLORS.map((c) => colorToModel(c.hex, c.name, false)!).filter(Boolean)

// 收藏（远程库行；`colorCode` 即 hex）
const favoriteRows = ref<ColorInfoDto[]>([])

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
 * 若按命名色匹配会被静默过滤掉 —— 面板里看不到、却已经在库里（旧实现是把每行都
 * `DataColor.ToModel` 后直接显示，故此处与旧实现对齐）。
 */
const favoriteModels = computed(() =>
  favoriteRows.value
    .map((r) => colorToModel(r.colorCode))
    .filter((c): c is DataColor => !!c),
)

function isFollowed(hex: string): boolean {
  return followedSet.value.has(hex)
}

/** 从远程库加载收藏（旧 `ReloadFollow`） */
async function loadFavorites(): Promise<void> {
  if (!nativeBridgeAvailable) return
  try {
    const rows = await hostApi.data.list<ColorInfoDto>(APP_TABLES.color)
    favoriteRows.value = [...rows].sort((a, b) => a.id - b.id)
  } catch (cause: unknown) {
    favoriteRows.value = []
    ElMessage.error(describeDataError(cause, '加载收藏颜色'))
  }
}

/** 收藏/取消收藏（对齐旧版 OnFollowButton：已存在则删、否则插入） */
async function toggleFollow(hex: string): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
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
    ElMessage.error(describeDataError(cause, row ? '取消收藏' : '加入收藏'))
  }
}

function selectColor(model: DataColor): void {
  curColor.value = model
  hexInput.value = model.colorValue
}

/** 输入 hex（对齐旧版 OnSelectColor 的字符串分支：正则校验 #RGB/#RRGGBB） */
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

function copyText(text: string, label = text): void {
  if (!text) return
  navigator.clipboard
    .writeText(text)
    .then(() => ElMessage.success(`已复制 ${label}`))
    .catch((cause: unknown) => ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`))
}

function removeFavorite(hex: string): void {
  void toggleFollow(hex)
}

function download(content: string, filename: string, mime: string): void {
  const blob = new Blob([content], { type: mime })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = filename
  a.click()
  URL.revokeObjectURL(url)
}

/** 导出收藏（对齐旧版 OnExportColor：txt/json 两种，键序保持一致） */
function exportFavorites(format: 'txt' | 'json'): void {
  const rows = favoriteModels.value.map((c) => ({
    颜色: c.colorValue,
    颜色名称: c.colorName,
    中文名称: c.colorTitle,
    反差色: c.colorEntary,
    RGB: c.colorRgb,
  }))
  if (rows.length === 0) {
    ElMessage.warning('暂无收藏颜色')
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
 * 搜索过滤（对齐旧版 AutoSuggestBox_TextChanged：ColorName / ColorValue(hex) / ColorRgb 匹配，
 * 大小写敏感；不含 WPF 名 name —— 旧版 ColorName 是分桶英文名，不是 WPF 名）
 */
const filtered = computed(() => {
  const q = searchText.value.trim()
  if (!q) return allColors
  return allColors.filter(
    (c) => c.colorName.includes(q) || c.colorValue.includes(q) || c.colorRgb.includes(q),
  )
})

onMounted(() => {
  void loadFavorites()
})
</script>

<template>
  <div class="color-page">
    <!-- 当前颜色面板 -->
    <el-card shadow="never" class="cur-panel">
      <div class="cur-grid">
        <div class="cur-left">
          <div class="cur-inputs">
            <el-input v-model="hexInput" placeholder="#RRGGBB" class="hex-input" @keyup.enter="applyHexInput" @blur="applyHexInput" />
            <input type="color" class="native-picker" :value="curColor.colorValue.slice(0, 7)" @input="onNativePick" />
            <el-button type="primary" @click="toggleFollow(curColor.colorValue)">
              {{ isFollowed(curColor.colorValue) ? '取消收藏' : '加入收藏' }}
            </el-button>
          </div>

          <div class="fav-block">
            <div class="fav-header">
              <span class="fav-title">收藏颜色</span>
              <el-dropdown v-if="favoriteModels.length" trigger="click" @command="exportFavorites">
                <el-button size="small" text>导出 ▾</el-button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item command="txt"><el-icon><Document /></el-icon>导出为 TXT</el-dropdown-item>
                    <el-dropdown-item command="json"><el-icon><Tickets /></el-icon>导出为 JSON</el-dropdown-item>
                  </el-dropdown-menu>
                </template>
              </el-dropdown>
            </div>
            <div v-if="favoriteModels.length" class="fav-swatches">
              <div
                v-for="c in favoriteModels"
                :key="c.colorValue"
                class="fav-swatch"
                :title="`${c.colorTitle} ${c.colorValue}（右键删除）`"
                :style="{ background: c.colorValue }"
                @click="selectColor(c)"
                @contextmenu.prevent="removeFavorite(c.colorValue)"
              >
                <span class="fav-dot" :style="{ background: c.colorEntary }"></span>
              </div>
            </div>
            <el-empty v-else :image-size="40" description="暂无收藏" />
          </div>
        </div>

        <div class="cur-detail">
          <el-descriptions :column="2" size="small" border>
            <el-descriptions-item label="颜色">
              <span class="swatch" :style="{ background: curColor.colorValue }"></span>
            </el-descriptions-item>
            <el-descriptions-item label="颜色名称">
              <el-button size="small" text @click="copyText(curColor.colorName)">{{ curColor.colorName }}</el-button>
            </el-descriptions-item>
            <el-descriptions-item label="中文名称">{{ curColor.colorTitle }}</el-descriptions-item>
            <el-descriptions-item label="HEX">
              <el-button size="small" text @click="copyText(curColor.colorValue)">{{ curColor.colorValue }}</el-button>
            </el-descriptions-item>
            <el-descriptions-item label="反差色">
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
        <el-input v-model="searchText" placeholder="请输入颜色名称或颜色值" clearable class="search" />
        <span class="count">共 {{ filtered.length }} 种颜色</span>
      </div>
    </el-card>

    <!-- 颜色网格 -->
    <div class="grid">
      <div v-for="c in filtered" :key="c.colorValue" class="color-card" :title="c.colorTitle" @click="selectColor(c)">
        <div class="color-swatch" :style="{ background: c.colorValue }">
          <span class="color-swatch-label" :style="{ color: c.colorEntary }">{{ c.colorTitle }}</span>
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

<style scoped>
.color-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  overflow: auto;
  padding-bottom: 12px;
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
  gap: 10px;
  margin-bottom: 12px;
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
  font-size: 13px;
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
  width: 340px;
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
  font-size: 13px;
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
  font-size: 13px;
  font-weight: 600;
  text-shadow: 0 1px 2px rgba(0, 0, 0, 0.2);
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
