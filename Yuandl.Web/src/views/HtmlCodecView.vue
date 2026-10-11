<script setup lang="ts">
import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { decodeHtml, encodeHtml, type CodecMode } from '@/utils/codec'

/**
 * HTML 编码 / 解码
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Encoding/HtmlEncoderDecoderPage`
 * （XAML 96 行 + code-behind 19 行 + ViewModel 129 行）。
 * 与 URL 页在旧工程里是两份近乎逐行相同的代码，差异只有 `UrlHelper` / `HtmlHelper` 一处。
 */

function transform(input: string, mode: CodecMode): string {
  return mode === 'encode' ? encodeHtml(input) : decodeHtml(input)
}
</script>

<template>
  <CodecWorkbench
    :transform="transform"
    encode-label="编码"
    decode-label="解码"
    placeholder="输入 HTML 片段或文本，自动转换。例如：<a href=&quot;/x?a=1&amp;b=2&quot;>链接</a>"
  />
</template>
