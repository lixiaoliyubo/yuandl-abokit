<script setup lang="ts">

/**
 * CSS 变量管理（主题变量透视）
 * ----------------------------------------------------------------------------
 * 读取当前页面（本应用自身）生效的全部 CSS 自定义属性：
 *  - 按 --el-*（Element Plus）与 --yd-*（本应用设计令牌）分组
 *  - 实时显示**当前主题**下解析后的值（dark/light 切换后回页面即刷新）
 *  - 色值项给色块预览 + 点击复制；尺寸项同步显示 px 换算
 *  - 搜索过滤、一键复制整组变量（CSS 文本，可直接贴进自己的项目）
 *
 * 价值：本应用本身就是一套 Element Plus + 自研令牌的完整主题样例，
 * 做自己的主题时把这一页当「变量速查 + 取色板」用。
 *
 * 🔴 本页所有面向用户的文案都走 vue-i18n，词条在 `locales/pages/cssVars.ts` 的 `cssVars` 命名空间下。
 *    变量名与变量值是**被展示的数据**，不翻译。
 */
import { ref, computed, onMounted } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Refresh } from '@element-plus/icons-vue'
defineOptions({ name: "utility-css-vars" });

const { t } = useI18n()

interface VarItem {
  name: string
  value: string
  isColor: boolean
  px?: string
}

const allVars = ref<VarItem[]>([])
const keyword = ref('')
const source = computed(() => {
  const theme = document.documentElement.dataset.ydTheme || 'dark'
  return `data-yd-theme="${theme}"` + (document.documentElement.classList.contains('dark') ? ' + .dark' : '')
})

const COLOR_RE = /^(#|rgb|hsl|color)/i
const SIZE_RE = /^(-?[\d.]+)px$/

/** 读取变量。 */
function readVars(): VarItem[] {
  const styles = getComputedStyle(document.documentElement)
  const seen = new Set<string>()
  // 枚举 <html> 上声明的属性名（CSStyleDeclaration 长度枚举在部分引擎不含 custom props，
  // 这里用双保险：cssRules 扫样式表 + 常用前缀探测）
  const names = new Set<string>()

  for (const sheet of document.styleSheets) {
    let rules: CSSRuleList
    try {
      rules = sheet.cssRules
    } catch {
      continue // 跨域样式表（如字体 CDN）不可读，跳过
    }
    for (const rule of rules) {
      const s = (rule as CSSStyleRule).style
      if (!s) continue
      for (let i = 0; i < s.length; i++) {
        const p = s[i]
        if (p.startsWith('--el-') || p.startsWith('--yd-')) names.add(p)
      }
    }
  }

  const out: VarItem[] = []
  for (const name of names) {
    if (seen.has(name)) continue
    seen.add(name)
    const value = styles.getPropertyValue(name).trim()
    if (!value) continue
    const isColor = COLOR_RE.test(value)
    const m = SIZE_RE.exec(value)
    out.push({
      name,
      value,
      isColor,
      px: m ? `${(parseFloat(m[1]) / 14).toFixed(2)}rem` : undefined,
    })
  }
  out.sort((a, b) => a.name.localeCompare(b.name))
  return out
}

onMounted(() => {
  allVars.value = readVars()
})

const elVars = computed(() => allVars.value.filter((v) => v.name.startsWith('--el-')))
const ydVars = computed(() => allVars.value.filter((v) => v.name.startsWith('--yd-')))

/** 匹配 Kw。 */
function matchKw(v: VarItem): boolean {
  const kw = keyword.value.trim().toLowerCase()
  if (!kw) return true
  return v.name.toLowerCase().includes(kw) || v.value.toLowerCase().includes(kw)
}
const filteredEl = computed(() => elVars.value.filter(matchKw))
const filteredYd = computed(() => ydVars.value.filter(matchKw))

/** 复制 One。 */
async function copyOne(v: VarItem) {
  await navigator.clipboard.writeText(`${v.name}: ${v.value};`)
  ElMessage.success(t('pages.cssVars.copiedOne', { name: v.name }))
}

/** 复制整组变量；messageKey 指向「已复制 N 个 XX 变量」那条词条 */
async function copyGroup(items: VarItem[], messageKey: 'copiedGroupEl' | 'copiedGroupYd') {
  const text = items.map((v) => `  ${v.name}: ${v.value};`).join('\n')
  await navigator.clipboard.writeText(`:root {\n${text}\n}`)
  ElMessage.success(t(`pages.cssVars.${messageKey}`, { count: items.length }))
}

/** 重新读取当前主题下的变量 */
function reload(): void {
  allVars.value = readVars()
  ElMessage.success(t('pages.cssVars.reloaded', { count: allVars.value.length }))
}
</script>

<template>
  <div class="cv-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <span class="title">{{ t('pages.cssVars.title') }}</span>
          <span class="hint">{{ t('pages.cssVars.hint') }}</span>
          <span class="grow" />
          <el-tag size="small" effect="plain" class="mono">{{ source }}</el-tag>
          <el-button size="small" :icon="Refresh" @click="reload">{{ t('pages.cssVars.reload') }}</el-button>
        </div>
      </template>

      <div class="bar">
        <el-input v-model="keyword" class="kw" :placeholder="t('pages.cssVars.filterPlaceholder')" clearable />
        <el-button size="small" :icon="CopyDocument" @click="copyGroup(filteredEl, 'copiedGroupEl')">{{ t('pages.cssVars.copyElGroup') }}</el-button>
        <el-button size="small" :icon="CopyDocument" @click="copyGroup(filteredYd, 'copiedGroupYd')">{{ t('pages.cssVars.copyYdGroup') }}</el-button>
        <span class="count">{{ t('pages.cssVars.totalCount', { count: allVars.length, el: elVars.length, yd: ydVars.length }) }}</span>
      </div>

      <div class="groups">
        <div class="group">
          <div class="g-head">
            <span class="g-title">{{ t('pages.cssVars.groupYd') }}</span>
            <span class="g-count">{{ filteredYd.length }}</span>
          </div>
          <div class="v-list">
            <div v-for="v in filteredYd" :key="v.name" class="v-row" @click="copyOne(v)">
              <span v-if="v.isColor" class="swatch" :style="{ background: v.value }" />
              <span class="v-name mono">{{ v.name }}</span>
              <!-- 🔴 title：长值（如字体栈）会被 ellipsis 截断，悬停可见完整值 -->
              <span class="v-value mono" :class="{ color: v.isColor }" :title="v.value">{{ v.value }}</span>
            </div>
            <el-empty v-if="filteredYd.length === 0" :description="t('pages.cssVars.noMatch')" :image-size="50" />
          </div>
        </div>

        <div class="group">
          <div class="g-head">
            <span class="g-title">{{ t('pages.cssVars.groupEl') }}</span>
            <span class="g-count">{{ filteredEl.length }}</span>
          </div>
          <div class="v-list">
            <div v-for="v in filteredEl" :key="v.name" class="v-row" @click="copyOne(v)">
              <span v-if="v.isColor" class="swatch" :style="{ background: v.value }" />
              <span class="v-name mono">{{ v.name }}</span>
              <!-- 🔴 title：长值（如字体栈）会被 ellipsis 截断，悬停可见完整值 -->
              <span class="v-value mono" :class="{ color: v.isColor }" :title="v.value">{{ v.value }}</span>
            </div>
            <el-empty v-if="filteredEl.length === 0" :description="t('pages.cssVars.noMatch')" :image-size="50" />
          </div>
        </div>
      </div>

      <div class="tip">
        {{ t('pages.cssVars.tip') }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.cv-page {
  // 页面根容器撑满滚动区：卡片的 min-height: 100% 需要一个确定高度作参照
  height: 100%;
}
.main-card {
  // 🔴 随窗口自适应：占满页面可用宽高，卡片 → 内容区 → 变量列表逐级分高度，
  //    窗口变高时列表跟着变高，而不是永远 `calc(100vh - 320px)` 的固定高度。
  height: 100%;
  display: flex;
  flex-direction: column;

  :deep(.el-card__body) {
    display: flex;
    flex: 1;
    flex-direction: column;
    min-height: 0;
  }
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}
.head .title {
  font-size: var(--yd-font-md);
  font-weight: var(--yd-weight-semibold);
  color: var(--el-text-color-primary);
}
.head .hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  /* 英文态提示语更长（Reads every --el-* / --yd-* variable…），允许换行 */
  min-width: 0;
  overflow-wrap: anywhere;
}
.grow {
  flex: 1;
}
.mono {
  font-family: var(--yd-font-mono);
}
.bar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}
.kw {
  width: 320px;
}
.count {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  /* 英文态计数更长（1234 in total (el 12 / yd 3)），允许换行 */
  overflow-wrap: anywhere;
}
.groups {
  display: grid;
  /* minmax(0, …)：默认 `1fr` 的最小值是 auto，长值（如字体栈）会把列撑爆 */
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 16px;
  // 吃掉工具条之外的剩余高度
  flex: 1;
  min-height: 0;
  align-items: stretch;
}
// 每个变量组：标题固定，列表吃掉剩余高度
.group {
  display: flex;
  flex-direction: column;
  min-height: 0;
}
.g-head {
  display: flex;
  align-items: baseline;
  gap: 8px;
  margin-bottom: 8px;
  flex-shrink: 0;
}
.g-title {
  font-weight: var(--yd-weight-semibold);
  color: var(--el-text-color-primary);
  font-size: var(--yd-font-sm);
}
.g-count {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}
.v-list {
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 8px;
  // 🔴 不再用 `max-height: calc(100vh - 320px)`：改为 flex 填满组内剩余高度，
  //    窗口高矮变化时列表同步伸缩，不会出现「卡片下方大片空白」或「列表被裁」。
  flex: 1;
  min-height: 0;
  overflow: auto;
}
.v-row {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 5px 10px;
  cursor: pointer;
  border-bottom: 1px solid var(--el-border-color-extra-light);
  font-size: var(--yd-font-xs);
}
.v-row:hover {
  background: var(--el-fill-color-light);
}
.v-row:last-child {
  border-bottom: none;
}
.swatch {
  width: 14px;
  height: 14px;
  border-radius: 3px;
  border: 1px solid var(--el-border-color);
  flex-shrink: 0;
}
.v-name {
  color: var(--el-color-primary);
  flex-shrink: 0;
}
.v-value {
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  /* flex 子项默认 min-width:auto → 长值（如字体栈）不收缩，会把整行撑破 */
  min-width: 0;
}
.v-value.color {
  color: var(--el-text-color-primary);
}
.tip {
  margin-top: 10px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
</style>
