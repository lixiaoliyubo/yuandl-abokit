<!--
  工具：Markdown 目录生成（菜单：数据格式）
  路由：/dataformat/md-toc
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">
/**
 * Markdown 目录（TOC）生成器 —— 纯前端：识别 ATX 标题（# ~ ######）生成目录。
 *
 * 两个容易做错的点，都在这里显式处理：
 *   1. **代码块里的 # 不是标题** —— 按 ``` / ~~~ 围栏跟踪状态，围栏内整段跳过；
 *   2. **锚点必须能在页面上真正跳转** —— 按 GitHub slugger 规则（小写、去标点、
 *      空格转连字符、重名加 -1/-2），否则生成的链接点了没反应。
 */

import CodeEditor from '@/components/CodeEditor.vue'
import { CopyDocument, Delete } from '@element-plus/icons-vue'

defineOptions({ name: 'dataformat-md-toc' })

const { t } = useI18n()

/** 输入原文（默认给一段示例，直接能看到效果） */
const input = ref(`# 项目说明

介绍段落。

## 快速开始

### 安装依赖

\`\`\`bash
# 这一行在代码块里，不会被当成标题
npm install
\`\`\`

### 启动开发服务器

## 配置项

### 环境变量

## 常见问题
`)

/** 最大层级（1–6；0 表示全部） */
const maxDepth = ref(3)
/** 是否输出有序列表 */
const ordered = ref(false)
/** 是否给条目加锚点链接 */
const withAnchor = ref(true)
/** 是否包裹 `<!-- toc -->` 注释标记（方便后续用脚本替换） */
const wrap = ref(false)

/** 解析出的标题项 */
interface Heading {
  /** 标题层级 1–6，对应 `#` 到 `######` 的个数 */
  level: number
  /** 标题的纯文本（已剔除行内代码、链接、HTML 标签与强调标记） */
  text: string
  /** 生成的锚点名（GitHub 风格小写连字符，重名时由调用方补 `-1` 后缀） */
  slug: string
}

/** 去掉行内 Markdown 标记，得到用于生成锚点的纯文本 */
function plainText(raw: string): string {
  return raw
    .replace(/`([^`]*)`/g, '$1') // 行内代码
    .replace(/!\[([^\]]*)\]\([^)]*\)/g, '$1') // 图片 → alt
    .replace(/\[([^\]]*)\]\([^)]*\)/g, '$1') // 链接 → 文字
    .replace(/<[^>]+>/g, '') // HTML 标签
    .replace(/[*_~]+/g, '') // 强调标记
    .trim()
}

/** GitHub 风格锚点：小写、去标点、空格转连字符；重名由调用方补后缀 */
function slugify(text: string): string {
  return (
    text
      .toLowerCase()
      // 保留中日韩文字、字母数字、空格、连字符、下划线
      .replace(/[^\p{Letter}\p{Number}\s_-]/gu, '')
      .trim()
      .replace(/\s+/g, '-')
  )
}

/** 逐行扫描，返回所有标题（跳过围栏代码块） */
function parseHeadings(markdown: string): Heading[] {
  const result: Heading[] = []
  /** 已用过的锚点计数（重名时依次加 -1、-2） */
  const used = new Map<string, number>()
  /** 当前围栏标记（``` 或 ~~~）；null 表示不在代码块内 */
  let fence: string | null = null

  for (const line of markdown.split(/\r?\n/)) {
    const fenceMatch = /^\s*(`{3,}|~{3,})/.exec(line)
    if (fenceMatch) {
      const marker = fenceMatch[1]
      if (fence === null) {
        fence = marker
      } else if (marker.startsWith(fence[0]) && marker.length >= fence.length) {
        fence = null
      }
      continue
    }
    if (fence !== null) {
      continue
    }

    const headingMatch = /^(#{1,6})\s+(.*?)\s*#*\s*$/.exec(line)
    if (!headingMatch) {
      continue
    }
    const level = headingMatch[1].length
    const text = headingMatch[2].trim()
    if (!text) {
      continue
    }
    const base = slugify(plainText(text)) || 'section'
    const seen = used.get(base) ?? 0
    used.set(base, seen + 1)
    result.push({ level, text: plainText(text), slug: seen === 0 ? base : `${base}-${seen}` })
  }
  return result
}

const headings = computed(() => parseHeadings(input.value))

/** 过滤后的标题（受最大层级限制） */
const visibleHeadings = computed(() =>
  maxDepth.value === 0 ? headings.value : headings.value.filter((h) => h.level <= maxDepth.value),
)

/** 生成的目录文本 */
const output = computed(() => {
  if (!visibleHeadings.value.length) {
    return ''
  }
  const lines = visibleHeadings.value.map((h) => {
    const indent = '  '.repeat(Math.max(0, h.level - 1))
    const bullet = ordered.value ? '1.' : '-'
    const label = withAnchor.value ? `[${h.text}](#${h.slug})` : h.text
    return `${indent}${bullet} ${label}`
  })
  if (wrap.value) {
    return ['<!-- toc -->', ...lines, '<!-- /toc -->'].join('\n')
  }
  return lines.join('\n')
})

/** 复制生成的目录 */
async function copy(): Promise<void> {
  if (!output.value) {
    return
  }
  await navigator.clipboard.writeText(output.value)
  ElMessage.success(t('pages.mdToc.copied'))
}

/** 清空输入 */
function clearInput(): void {
  input.value = ''
}
</script>

<template>
  <div class="md-toc">
    <el-card shadow="never" class="bar">
      <div class="bar-row">
        <span class="bar-label">{{ t('pages.mdToc.maxDepth') }}</span>
        <el-select v-model="maxDepth" style="width: 110px">
          <el-option :label="t('pages.mdToc.depthAll')" :value="0" />
          <el-option v-for="d in 6" :key="d" :label="`H1 - H${d}`" :value="d" />
        </el-select>

        <el-checkbox v-model="ordered">{{ t('pages.mdToc.ordered') }}</el-checkbox>
        <el-checkbox v-model="withAnchor">{{ t('pages.mdToc.withAnchor') }}</el-checkbox>
        <el-checkbox v-model="wrap">{{ t('pages.mdToc.wrapTitle') }}</el-checkbox>

        <el-tag size="small" effect="plain" class="count">
          {{ t('pages.mdToc.titleCount', { count: visibleHeadings.length }) }}
        </el-tag>
      </div>
    </el-card>

    <div class="panes">
      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.mdToc.inputTitle') }}</span>
            <el-button size="small" text :disabled="!input" :icon="Delete" @click="clearInput">
              {{ t('pages.mdToc.clear') }}
            </el-button>
          </div>
        </template>
        <CodeEditor
          v-model="input"
          class="editor"
          :language="null"
          :placeholder="t('pages.mdToc.placeholderInput')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="pane-header">
            <span class="pane-title">{{ t('pages.mdToc.outputTitle') }}</span>
            <el-button size="small" type="primary" :disabled="!output" :icon="CopyDocument" @click="copy">
              {{ t('pages.mdToc.copy') }}
            </el-button>
          </div>
        </template>
        <CodeEditor
          :model-value="output"
          class="editor"
          :language="null"
          :placeholder="t('pages.mdToc.placeholderOutput')"
          readonly
        />
        <div v-if="!visibleHeadings.length" class="empty">{{ t('pages.mdToc.empty') }}</div>
      </el-card>
    </div>

    <div class="tips">
      <div>· {{ t('pages.mdToc.tip') }}</div>
      <div>· {{ t('pages.mdToc.onlyAtx') }}</div>
    </div>
  </div>
</template>

<style scoped lang="scss">
.md-toc {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.bar {
  flex-shrink: 0;

  :deep(.el-card__body) {
    padding: 10px 16px;
  }
}

.bar-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.bar-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.count {
  margin-left: auto;
}

.panes {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  flex: 1;
  min-height: 0;
}

.pane {
  display: flex;
  flex-direction: column;
  min-height: 0;
  position: relative;

  :deep(.el-card__body) {
    display: flex;
    flex-direction: column;
    gap: 8px;
    flex: 1;
    min-height: 0;
    padding: 10px 12px;
  }
}

.pane-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.pane-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
}

.editor {
  flex: 1;
  min-height: 0;
}

.empty {
  position: absolute;
  left: 50%;
  top: 50%;
  transform: translate(-50%, -50%);
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
  pointer-events: none;
}

.tips {
  flex-shrink: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
  color: var(--el-text-color-secondary);
}

@media (max-width: 1100px) {
  .panes {
    grid-template-columns: 1fr;
    grid-auto-rows: minmax(220px, 1fr);
  }
}
</style>
