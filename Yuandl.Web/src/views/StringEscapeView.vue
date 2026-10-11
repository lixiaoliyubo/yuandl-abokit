<script setup lang="ts">
import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { escapeString, unescapeString, type CodecMode } from '@/utils/codec'

/**
 * 字符串转义 / 反转义
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/String/StringEscapePage`
 * （XAML 95 行 + code-behind 19 行 + ViewModel 约 160 行）。
 *
 * 本页相对旧实现**修了一处缺陷**：旧版不转义反斜杠本身，
 * 于是换行符与字面量 `\n` 转义后长得一样、无法可靠还原 —— 现在补上了（见 `utils/codec.ts`）。
 */

function transform(input: string, mode: CodecMode): string {
  return mode === 'encode' ? escapeString(input) : unescapeString(input)
}
</script>

<template>
  <CodecWorkbench
    :transform="transform"
    encode-label="转义"
    decode-label="反转义"
    placeholder="输入含控制字符的文本，转义为 \n \r \t 等可见形式；反转义则反向还原"
  />
</template>
