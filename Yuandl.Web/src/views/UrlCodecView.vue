<script setup lang="ts">
import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { decodeUrl, encodeUrl, type CodecMode } from '@/utils/codec'

/**
 * URL 编码 / 解码
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Encoding/UrlEncoderDecoderPage`。
 * 旧版是 XAML 93 行 + code-behind 19 行 + ViewModel 160 行，
 * 其中绝大部分是"输入框 / 输出框 / 复制 / 粘贴 / 打开文件"这类与 URL 无关的样板 ——
 * 这些已下沉到 `CodecWorkbench`，本页只剩真正的业务差异：**转什么**。
 */

function transform(input: string, mode: CodecMode): string {
  return mode === 'encode' ? encodeUrl(input) : decodeUrl(input)
}
</script>

<template>
  <CodecWorkbench
    :transform="transform"
    encode-label="编码"
    decode-label="解码"
    placeholder="输入 URL 或文本，自动转换。例如：https://example.com/搜索?q=你好&page=1"
  />
</template>
