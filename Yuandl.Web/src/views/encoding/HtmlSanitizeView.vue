<script setup lang="ts">

/**
 * HTML 富文本清理 —— 纯前端 DOM 白名单清洗（先解析成「惰性文档」，不会执行脚本）：
 * 移除 script/style/事件属性/危险 URL 协议，可选保留标签集，输出安全 HTML / 纯文本 / Markdown 近似
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { CopyDocument, Delete } from '@element-plus/icons-vue'
defineOptions({ name: "encoding-html-sanitize" });

const { t } = useI18n()

const input = ref(`<div onclick="steal()">
  <h2 style="color:red">标题 <a href="javascript:alert(1)">坏链接</a></h2>
  <p>正文 <strong>加粗</strong> <em>斜体</em> <span class="x">span</span></p>
  <script>alert('xss')<\/script>
  <img src="x" onerror="alert(2)">
  <iframe src="https://evil.example"></iframe>
  <a href="https://example.com" target="_blank">正常链接</a>
</div>`)

type Mode = 'keep-basic' | 'keep-all-safe' | 'text-only'
const mode = ref<Mode>('keep-basic')
const keepLinks = ref(true)
const keepImages = ref(true)
const stripStyle = ref(true)

/** 允许保留的标签集（按模式） */
const BASIC_TAGS = new Set(['P', 'BR', 'STRONG', 'B', 'EM', 'I', 'U', 'S', 'UL', 'OL', 'LI', 'H1', 'H2', 'H3', 'H4', 'H5', 'H6', 'BLOCKQUOTE', 'CODE', 'PRE', 'TABLE', 'THEAD', 'TBODY', 'TR', 'TH', 'TD', 'HR', 'DIV', 'SPAN'])
const SAFE_ALLOWED_ATTRS = new Set(['href', 'src', 'alt', 'title', 'colspan', 'rowspan'])

const stats = ref({ removedTags: 0, removedAttrs: 0, removedUrls: 0 })

/** 判断是否安全地址。 */
function isSafeUrl(url: string, isImage: boolean): boolean {
  const u = url.trim().toLowerCase().replace(/[\s\u0000-\u001f]/g, '')
  if (u.startsWith('javascript:') || u.startsWith('vbscript:') || u.startsWith('data:')) {
    // 图片允许 data:image/*；其它一律拒
    return isImage && u.startsWith('data:image/')
  }
  return true
}

/** 惰性解析：DOMParser 产出的文档不会加载资源、不执行脚本 */
function sanitize(html: string): string {
  const doc = new DOMParser().parseFromString(html, 'text/html')
  let removedTags = 0
  let removedAttrs = 0
  let removedUrls = 0

  const allowed = mode.value === 'keep-basic' ? BASIC_TAGS : null

  /** 处理遍历结果。 */
  const walk = (node: Element): void => {
    for (const child of Array.from(node.children)) {
      const tag = child.tagName.toUpperCase()

      // 永远删除的危险标签
      if (['SCRIPT', 'STYLE', 'IFRAME', 'OBJECT', 'EMBED', 'FORM', 'INPUT', 'BUTTON', 'LINK', 'META', 'BASE', 'SVG', 'MATH'].includes(tag)) {
        child.remove()
        removedTags++
        continue
      }

      // 按模式过滤标签（不保留但也不删内容：用文本节点替换）
      let keep = true
      if (allowed && !allowed.has(tag)) {
        if (tag === 'A' && !keepLinks.value) keep = false
        else if (tag === 'IMG' && !keepImages.value) keep = false
        else if (!(tag === 'A' || tag === 'IMG')) keep = false
        else if (tag === 'A' && !keepLinks.value) keep = false
      }

      // 属性清洗
      for (const attr of Array.from(child.attributes)) {
        const an = attr.name.toLowerCase()
        const dangerous = an.startsWith('on') || an === 'srcdoc' || an === 'formaction' || (an === 'style' && stripStyle.value)
        const notAllowlisted = mode.value === 'keep-basic' && !SAFE_ALLOWED_ATTRS.has(an)
        if (dangerous || notAllowlisted) {
          child.removeAttribute(attr.name)
          removedAttrs++
          continue
        }
        if ((an === 'href' || an === 'src') && !isSafeUrl(attr.value, tag === 'IMG')) {
          child.removeAttribute(attr.name)
          removedUrls++
        }
      }

      if (keep) {
        walk(child)
        // 外链统一加安全属性
        if (tag === 'A' && child.getAttribute('href')) {
          child.setAttribute('rel', 'noopener noreferrer')
          if (mode.value === 'keep-basic') child.setAttribute('target', '_blank')
        }
      } else {
        // 用子节点内容替换（保留文字）
        const frag = doc.createDocumentFragment()
        while (child.firstChild) frag.appendChild(child.firstChild)
        child.replaceWith(frag)
        removedTags++
      }
    }
  }

  walk(doc.body)
  stats.value = { removedTags, removedAttrs, removedUrls }
  return doc.body.innerHTML
}

const cleaned = computed(() => (input.value.trim() ? sanitize(input.value) : ''))

/** 安全的 HTML → 纯文本 */
const plainText = computed(() => {
  const doc = new DOMParser().parseFromString(cleaned.value || '<p></p>', 'text/html')
  return doc.body.innerText.replace(/\n{3,}/g, '\n\n').trim()
})

/** HTML → Markdown（近似：常用标签） */
const markdown = computed(() => {
  const doc = new DOMParser().parseFromString(cleaned.value || '<p></p>', 'text/html')
  /** 返回遍历结果。 */
  const walk = (node: Node): string => {
    if (node.nodeType === Node.TEXT_NODE) return node.textContent ?? ''
    if (node.nodeType !== Node.ELEMENT_NODE) return ''
    const el = node as Element
    const inner = Array.from(el.childNodes).map(walk).join('')
    switch (el.tagName) {
      case 'H1': return `# ${inner}\n\n`
      case 'H2': return `## ${inner}\n\n`
      case 'H3': return `### ${inner}\n\n`
      case 'H4': return `#### ${inner}\n\n`
      case 'H5': return `##### ${inner}\n\n`
      case 'H6': return `###### ${inner}\n\n`
      case 'STRONG':
      case 'B': return `**${inner}**`
      case 'EM':
      case 'I': return `*${inner}*`
      case 'CODE': return `\`${inner}\``
      case 'PRE': return `\`\`\`\n${el.textContent ?? ''}\n\`\`\`\n\n`
      case 'BR': return '\n'
      case 'HR': return '\n---\n\n'
      case 'P': return `${inner}\n\n`
      case 'DIV': return `${inner}\n`
      case 'LI': return `- ${inner}\n`
      case 'UL':
      case 'OL': return `${inner}\n`
      case 'BLOCKQUOTE': return inner.split('\n').map((l) => `> ${l}`).join('\n') + '\n\n'
      case 'A': return el.getAttribute('href') ? `[${inner}](${el.getAttribute('href')})` : inner
      case 'IMG': return el.getAttribute('src') ? `![${el.getAttribute('alt') ?? ''}](${el.getAttribute('src')})` : ''
      case 'TR': return '| ' + Array.from(el.children).map((c) => walk(c).trim()).join(' | ') + ' |\n'
      case 'TD':
      case 'TH': return inner
      default: return inner
    }
  }
  return walk(doc.body).replace(/\n{3,}/g, '\n\n').trim()
})

const view = ref<'html' | 'text' | 'md'>('html')
const output = computed(() => (view.value === 'html' ? cleaned.value : view.value === 'text' ? plainText.value : markdown.value))

/** 复制内容。 */
async function copy(): Promise<void> {
  await navigator.clipboard.writeText(output.value)
  ElMessage.success(t('pages.htmlSanitize.copied'))
}

/** 清空全部。 */
function clearAll(): void {
  input.value = ''
}
</script>

<template>
  <div class="clean-page">
    <el-card shadow="never">
      <div class="toolbar">
        <el-radio-group v-model="mode" size="small">
          <el-radio-button value="keep-basic">{{ t('pages.htmlSanitize.modeBasic') }}</el-radio-button>
          <el-radio-button value="keep-all-safe">{{ t('pages.htmlSanitize.modeKeepSafe') }}</el-radio-button>
          <el-radio-button value="text-only">{{ t('pages.htmlSanitize.modeTextOnly') }}</el-radio-button>
        </el-radio-group>
        <el-checkbox v-model="keepLinks" size="small">{{ t('pages.htmlSanitize.keepLinks') }}</el-checkbox>
        <el-checkbox v-model="keepImages" size="small">{{ t('pages.htmlSanitize.keepImages') }}</el-checkbox>
        <el-checkbox v-model="stripStyle" size="small">{{ t('pages.htmlSanitize.stripStyle') }}</el-checkbox>
        <el-button :icon="Delete" size="small" @click="clearAll">{{ t('pages.htmlSanitize.clear') }}</el-button>
        <span class="stats">
          {{ t('pages.htmlSanitize.stats', { tags: stats.removedTags, attrs: stats.removedAttrs, urls: stats.removedUrls }) }}
        </span>
      </div>
    </el-card>

    <div class="main">
      <el-card shadow="never" class="pane">
        <template #header>{{ t('pages.htmlSanitize.rawHtml') }}</template>
        <el-input
          v-model="input"
          type="textarea"
          :rows="20"
          class="mono-input"
          :placeholder="t('pages.htmlSanitize.inputPlaceholder')"
        />
      </el-card>

      <el-card shadow="never" class="pane">
        <template #header>
          <div class="head">
            <el-radio-group v-model="view" size="small">
              <el-radio-button value="html">{{ t('pages.htmlSanitize.viewHtml') }}</el-radio-button>
              <el-radio-button value="text">{{ t('pages.htmlSanitize.viewText') }}</el-radio-button>
              <el-radio-button value="md">{{ t('pages.htmlSanitize.viewMarkdown') }}</el-radio-button>
            </el-radio-group>
            <el-button :icon="CopyDocument" size="small" @click="copy">{{ t('pages.htmlSanitize.copyResult') }}</el-button>
          </div>
        </template>
        <pre v-if="view !== 'html'" class="out mono selectable">{{ output }}</pre>
        <template v-else>
          <pre class="out mono selectable">{{ output }}</pre>
          <el-divider>{{ t('pages.htmlSanitize.renderPreview') }}</el-divider>
          <!-- eslint-disable-next-line vue/no-v-html -->
          <!-- 🔴 `row-value` 是校验器登记的「数据区」类名（tools/verify-i18n-migration.mjs 的
               DATA_SELECTORS）：这里渲染的是**被清洗的内容本身**，属被展示的数据，不翻译。 -->
          <div class="render selectable row-value" v-html="output"></div>
        </template>
      </el-card>
    </div>

    <el-card shadow="never">
      <div class="tips">
        {{ t('pages.htmlSanitize.rules') }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.clean-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .stats {
    margin-left: auto;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.main {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  align-items: start;
}

.pane {
  min-width: 0;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
}

.out {
  margin: 0;
  padding: 10px 12px;
  border-radius: 8px;
  background: var(--el-fill-color-light);
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-all;
  max-height: 340px;
  overflow: auto;
}

.render {
  padding: 10px 12px;
  border: 1px dashed var(--el-border-color-lighter);
  border-radius: 8px;
  font-size: var(--yd-font-xs);
  line-height: 1.75;
  max-height: 260px;
  overflow: auto;

  :deep(table) {
    border-collapse: collapse;

    td,
    th {
      border: 1px solid var(--el-border-color-lighter);
      padding: 4px 8px;
    }
  }
}

.tips {
  font-size: var(--yd-font-xs);
  line-height: 1.8;
  color: var(--el-text-color-secondary);
  /* 词条里的换行（① ② ③ … 每条一行）要保留下来 */
  white-space: pre-line;
}

.mono-input :deep(textarea) {
  font-family: Consolas, monospace;
  font-size: var(--yd-font-xs);
}
</style>
