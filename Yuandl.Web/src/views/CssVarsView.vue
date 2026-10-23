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
 */
import { ref, computed, onMounted } from 'vue'
import { ElMessage } from 'element-plus'
defineOptions({ name: "utility-css-vars" });

interface VarItem {
  name: string
  value: string
  isColor: boolean
  px?: string
}

const allVars = ref<VarItem[]>([])
const keyword = ref('')
const source = computed(() => {
  const t = document.documentElement.dataset.ydTheme || 'dark'
  return `data-yd-theme="${t}"` + (document.documentElement.classList.contains('dark') ? ' + .dark' : '')
})

const COLOR_RE = /^(#|rgb|hsl|color)/i
const SIZE_RE = /^(-?[\d.]+)px$/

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

function matchKw(v: VarItem): boolean {
  const kw = keyword.value.trim().toLowerCase()
  if (!kw) return true
  return v.name.toLowerCase().includes(kw) || v.value.toLowerCase().includes(kw)
}
const filteredEl = computed(() => elVars.value.filter(matchKw))
const filteredYd = computed(() => ydVars.value.filter(matchKw))

async function copyOne(v: VarItem) {
  await navigator.clipboard.writeText(`${v.name}: ${v.value};`)
  ElMessage.success(`已复制 ${v.name}`)
}

async function copyGroup(items: VarItem[], label: string) {
  const text = items.map((v) => `  ${v.name}: ${v.value};`).join('\n')
  await navigator.clipboard.writeText(`:root {\n${text}\n}`)
  ElMessage.success(`已复制 ${items.length} 个${label}变量`)
}
</script>

<template>
  <div class="cv-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <span class="title">CSS 变量管理</span>
          <span class="hint">读取本应用当前主题下生效的全部 --el-* / --yd-* 变量，点击任意行复制声明</span>
          <span class="grow" />
          <el-tag size="small" effect="plain" class="mono">{{ source }}</el-tag>
          <el-button size="small" @click="allVars = readVars(); ElMessage.success(`已刷新，共 ${allVars.length} 个`)">重新读取</el-button>
        </div>
      </template>

      <div class="bar">
        <el-input v-model="keyword" class="kw" placeholder="按名称或值过滤（如 primary、14px、border）…" clearable />
        <el-button size="small" @click="copyGroup(filteredEl, 'Element Plus')">复制 --el- 组</el-button>
        <el-button size="small" @click="copyGroup(filteredYd, '设计令牌')">复制 --yd- 组</el-button>
        <span class="count">共 {{ allVars.length }} 个（el {{ elVars.length }} / yd {{ ydVars.length }}）</span>
      </div>

      <div class="groups">
        <div class="group">
          <div class="g-head">
            <span class="g-title">应用设计令牌 --yd-*</span>
            <span class="g-count">{{ filteredYd.length }}</span>
          </div>
          <div class="v-list">
            <div v-for="v in filteredYd" :key="v.name" class="v-row" @click="copyOne(v)">
              <span v-if="v.isColor" class="swatch" :style="{ background: v.value }" />
              <span class="v-name mono">{{ v.name }}</span>
              <span class="v-value mono" :class="{ color: v.isColor }">{{ v.value }}</span>
            </div>
            <el-empty v-if="filteredYd.length === 0" description="无匹配" :image-size="50" />
          </div>
        </div>

        <div class="group">
          <div class="g-head">
            <span class="g-title">Element Plus --el-*</span>
            <span class="g-count">{{ filteredEl.length }}</span>
          </div>
          <div class="v-list">
            <div v-for="v in filteredEl" :key="v.name" class="v-row" @click="copyOne(v)">
              <span v-if="v.isColor" class="swatch" :style="{ background: v.value }" />
              <span class="v-name mono">{{ v.name }}</span>
              <span class="v-value mono" :class="{ color: v.isColor }">{{ v.value }}</span>
            </div>
            <el-empty v-if="filteredEl.length === 0" description="无匹配" :image-size="50" />
          </div>
        </div>
      </div>

      <div class="tip">
        切换主题后再点「重新读取」即可拿到另一套主题的解析值；值随主题实时解析，与 DevTools 里看到的一致。
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.cv-page {
}
.main-card {
  max-width: 1200px;
  margin: 0 auto;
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
}
.groups {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 16px;
}
.g-head {
  display: flex;
  align-items: baseline;
  gap: 8px;
  margin-bottom: 8px;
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
  max-height: calc(100vh - 320px);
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
