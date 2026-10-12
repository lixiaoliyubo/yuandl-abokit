<script setup lang="ts">
/**
 * Markdown 编辑器 —— 基于 Vditor。
 * ----------------------------------------------------------------------------
 * 纯前端能力：Vditor 是浏览器端 Markdown 编辑器（三种模式 + 完整工具栏 +
 * 公式/流程图/表格/代码高亮），不触系统边界 → 全部留在前端。
 *
 * 与宿主的交互只保留两件真正需要原生的能力：
 *   · 图片落地  → `file.writeBase64` 把粘贴/拖入的图片存到本地目录，返回路径插回 md；
 *   · 导出/另存 → `file.pickSave` + `file.writeText`（网页环境降级 Blob 下载）。
 *
 * ## 模式
 *   wysiwyg = 所见即所得（默认）｜ ir = 即时渲染（类 Typora）｜ sv = 分屏预览
 *
 * ## 主题
 * 跟随项目 `yd-theme`：`useThemeStore().isDark` → Vditor `theme: 'dark' | 'classic'`。
 * 切换时调 `vditor.setTheme(...)` 热更，无需重建编辑器。
 *
 * ## 图片上传（关键）
 * Vditor 默认把粘贴图片转 base64 内嵌，会让单文件急剧膨胀。这里用 `upload.handler`
 * 拦截：File → base64 → `file.writeBase64` 写到 `图片\Yuandl\markdown\` 目录
 * （时间戳命名），返回本地绝对路径给 Vditor 插入 `![](path)`。
 * 浏览器/网页降级环境（无 file 桥）时退回 base64 内嵌，保证可用。
 */
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import Vditor from 'vditor'
import 'vditor/dist/index.css'

import { hostApi, isDomainAvailable } from '@/api/host'
import { useThemeStore } from '@/stores/theme'

const fileBridgeAvailable = isDomainAvailable('file')

const themeStore = useThemeStore()
const isDark = computed(() => themeStore.isDark)

/** 编辑器挂载点（宿主 div）。 */
const editorRef = ref<HTMLDivElement | null>(null)

/** Vditor 实例（null = 尚未初始化）。 */
let vditor: Vditor | null = null

/** 编辑模式：所见即所得 / 即时渲染 / 分屏预览。 */
const mode = ref<'wysiwyg' | 'ir' | 'sv'>('wysiwyg')

/** 当前字数（Vditor counter 回调喂进来）。 */
const wordCount = ref(0)

/** 图片落地的本地目录（惰性解析一次）。 */
let imageDir: string | null = null

// ---------------------------------------------------------------------------
// 图片上传
// ---------------------------------------------------------------------------

/**
 * 解析图片落地目录（`图片\Yuandl\markdown\`）。
 * 只在首次上传时向宿主问一次，之后复用。
 */
async function resolveImageDir(): Promise<string | null> {
  if (imageDir !== null) {
    return imageDir
  }

  if (!fileBridgeAvailable) {
    imageDir = ''
    return null
  }

  try {
    const pictures = await hostApi.file.getSpecialFolder('pictures')
    if (!pictures.path) {
      imageDir = ''
      return null
    }

    // 用正斜杠拼，跨层传递不折腾反斜杠转义
    const dir = `${pictures.path.replace(/\\/g, '/').replace(/\/$/, '')}/Yuandl/markdown`
    imageDir = dir
    return dir
  } catch {
    imageDir = ''
    return null
  }
}

/**
 * 把一张图片 File 落到本地目录，返回可插入 md 的路径。
 * 失败 / 无 file 桥时返回 null（调用方退回 base64 内嵌）。
 */
async function persistImage(file: File): Promise<string | null> {
  const dir = await resolveImageDir()
  if (!dir || !fileBridgeAvailable) {
    return null
  }

  try {
    // 时间戳命名：避开中文/特殊字符，也避免同名覆盖
    const ext = (file.name.split('.').pop() || 'png').toLowerCase().replace(/[^a-z0-9]/g, '')
    const safeExt = ['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp'].includes(ext) ? ext : 'png'
    const name = `md-${Date.now()}-${Math.random().toString(36).slice(2, 8)}.${safeExt}`

    // File → base64（Vditor 的 handler 拿到的已经是 File，这里自己读）
    const base64 = await fileToBase64(file)
    if (base64 === null) {
      return null
    }

    const target = `${dir}/${name}`
    await hostApi.file.writeBase64(target, base64)

    // 返回正斜杠的本地绝对路径；Vditor 会把它写进 ![](...) 供预览/导出引用
    return target
  } catch {
    return null
  }
}

/** File → base64（去 data: 前缀）。 */
function fileToBase64(file: File): Promise<string | null> {
  return new Promise((resolve) => {
    const reader = new FileReader()
    reader.onload = () => {
      const result = reader.result
      if (typeof result !== 'string') {
        resolve(null)
        return
      }
      // 去掉 "data:image/png;base64," 前缀，只留裸 base64
      const comma = result.indexOf(',')
      resolve(comma >= 0 ? result.slice(comma + 1) : result)
    }
    reader.onerror = () => resolve(null)
    reader.readAsDataURL(file)
  })
}

// ---------------------------------------------------------------------------
// 导出
// ---------------------------------------------------------------------------

/** 取当前 Markdown 源码。 */
function currentMarkdown(): string {
  return vditor?.getValue() ?? ''
}

/** 复制 Markdown 源码。 */
async function copyMarkdown(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info('当前没有内容可复制')
    return
  }

  try {
    await hostApi.native.copyText(md)
    ElMessage.success('已复制 Markdown 源码')
  } catch {
    try {
      await navigator.clipboard.writeText(md)
      ElMessage.success('已复制 Markdown 源码')
    } catch {
      ElMessage.error('复制失败')
    }
  }
}

/** 导出为 .md 文件。 */
async function exportMarkdown(): Promise<void> {
  const md = currentMarkdown()
  if (md.trim().length === 0) {
    ElMessage.info('当前没有内容可导出')
    return
  }

  if (fileBridgeAvailable) {
    try {
      const picked = await hostApi.file.pickSave({
        title: '导出 Markdown',
        filter: 'Markdown 文件 (*.md)|*.md',
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.md') ? picked.path : `${picked.path}.md`
      await hostApi.file.writeText(target, md)
      ElMessage.success('已导出 Markdown 文件')
      return
    } catch (cause: unknown) {
      ElMessage.error(`导出失败：${(cause as Error).message ?? '未知原因'}`)
      return
    }
  }

  // 网页环境降级：Blob 下载
  const blob = new Blob([md], { type: 'text/markdown;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = 'document.md'
  a.click()
  URL.revokeObjectURL(url)
  ElMessage.success('已导出 Markdown 文件')
}

/** 导出为 .html（用 Vditor 渲染好的预览 HTML）。 */
async function exportHtml(): Promise<void> {
  const html = vditor?.getHTML() ?? ''
  if (html.trim().length === 0) {
    ElMessage.info('当前没有内容可导出')
    return
  }

  const full = `<!DOCTYPE html>\n<html lang="zh-CN">\n<head>\n<meta charset="utf-8">\n<title>导出的 Markdown</title>\n</head>\n<body>\n${html}\n</body>\n</html>`

  if (fileBridgeAvailable) {
    try {
      const picked = await hostApi.file.pickSave({
        title: '导出 HTML',
        filter: 'HTML 文件 (*.html)|*.html',
      })
      if (picked.canceled || !picked.path) {
        return
      }
      const target = picked.path.toLowerCase().endsWith('.html') ? picked.path : `${picked.path}.html`
      await hostApi.file.writeText(target, full)
      ElMessage.success('已导出 HTML 文件')
    } catch (cause: unknown) {
      ElMessage.error(`导出失败：${(cause as Error).message ?? '未知原因'}`)
    }
    return
  }

  const blob = new Blob([full], { type: 'text/html;charset=utf-8' })
  const url = URL.createObjectURL(blob)
  const a = document.createElement('a')
  a.href = url
  a.download = 'document.html'
  a.click()
  URL.revokeObjectURL(url)
  ElMessage.success('已导出 HTML 文件')
}

// ---------------------------------------------------------------------------
// 初始化 / 销毁
// ---------------------------------------------------------------------------

/** 工具栏（完整：公式/图表/表格/图片/目录等）。 */
const TOOLBAR = [
  'emoji',
  'headings',
  'bold',
  'italic',
  'strike',
  'link',
  '|',
  'list',
  'ordered-list',
  'check',
  'outdent',
  'indent',
  '|',
  'quote',
  'line',
  'code',
  'inline-code',
  'insert-before',
  'insert-after',
  '|',
  'upload',
  'table',
  '|',
  'undo',
  'redo',
  '|',
  'fullscreen',
  'outline',
  'both',
  'export',
]

/** 图片上传：优先落本地目录返回路径，失败降级 base64，再失败回空串。 */
async function uploadImage(files: File[]): Promise<string> {
  const file = files[0]
  if (!file) {
    return ''
  }

  // 路径一：写本地目录，返回本地绝对路径
  const persisted = await persistImage(file)
  if (persisted) {
    return persisted
  }

  // 路径二：降级内嵌 base64
  try {
    const dataUrl = await new Promise<string>((resolve, reject) => {
      const reader = new FileReader()
      reader.onload = () => resolve(reader.result as string)
      reader.onerror = () => reject(new Error('读取图片失败'))
      reader.readAsDataURL(file)
    })
    return dataUrl
  } catch {
    return ''
  }
}

/**
 * 创建 Vditor 实例（初始化与模式切换共用，避免两份配置漂移）。
 * @param value 初始内容（模式切换时传入保留的旧值）。
 */
function createVditor(value = ''): Vditor {
  return new Vditor(editorRef.value!, {
    mode: mode.value,
    theme: isDark.value ? 'dark' : 'classic',
    icon: 'ant',
    lang: 'zh_CN',
    height: '100%',
    minHeight: 400,
    placeholder: '在此输入 Markdown 内容…',
    toolbar: TOOLBAR,
    value,
    counter: {
      enable: true,
      type: 'text',
      after(length) {
        wordCount.value = length
      },
    },
    cache: {
      enable: true,
      id: 'yuandl-markdown-editor',
    },
    upload: {
      accept: 'image/*',
      // 自定义上传：图片落本地目录返回路径；落不了退回 base64；再失败回空串
      handler: uploadImage,
    },
  })
}

onMounted(() => {
  if (!editorRef.value) {
    return
  }

  vditor = createVditor()
})

onBeforeUnmount(() => {
  vditor?.destroy()
  vditor = null
})

/** 编辑模式切换（顶部下拉）。 */
function switchMode(next: 'wysiwyg' | 'ir' | 'sv'): void {
  if (next === mode.value || !vditor) {
    return
  }

  mode.value = next
  // Vditor 没有直接切 mode 的 API，重建最稳；重建时保留内容
  const value = vditor.getValue()
  vditor.destroy()
  vditor = createVditor(value)
}
</script>

<template>
  <div class="markdown-editor">
    <!-- 顶栏 -->
    <div class="markdown-editor__bar">
      <div class="markdown-editor__bar-left">
        <span class="markdown-editor__title">Markdown 编辑器</span>
        <el-select v-model="mode" class="markdown-editor__mode" @change="switchMode">
          <el-option label="所见即所得" value="wysiwyg" />
          <el-option label="即时渲染" value="ir" />
          <el-option label="分屏预览" value="sv" />
        </el-select>
      </div>

      <div class="markdown-editor__bar-right">
        <span class="markdown-editor__count">字数：{{ wordCount }}</span>
        <el-button text @click="copyMarkdown">复制源码</el-button>
        <el-button text @click="exportMarkdown">导出 .md</el-button>
        <el-button text @click="exportHtml">导出 .html</el-button>
      </div>
    </div>

    <!-- 编辑器主体 -->
    <div ref="editorRef" class="markdown-editor__body" />
  </div>
</template>

<style scoped lang="scss">
.markdown-editor {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.markdown-editor__bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 8px 14px;
  border-bottom: 1px solid var(--el-border-color-lighter);
  flex-shrink: 0;
}

.markdown-editor__bar-left,
.markdown-editor__bar-right {
  display: flex;
  align-items: center;
  gap: 10px;
}

.markdown-editor__title {
  font-size: 15px;
  font-weight: 600;
}

.markdown-editor__mode {
  width: 128px;
}

.markdown-editor__count {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.markdown-editor__body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

/* Vditor 内部高度撑满容器（scoped 下用 :deep 穿透） */
.markdown-editor__body :deep(.vditor) {
  height: 100%;
  border: none;
  border-radius: 0;
}
</style>
