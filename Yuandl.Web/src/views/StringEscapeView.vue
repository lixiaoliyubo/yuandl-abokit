<script setup lang="ts">

import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { escapeString, unescapeString, type CodecMode } from '@/utils/codec'
defineOptions({ name: "string-escape" });

/**
 * 字符串转义 / 反转义
 * ----------------------------------------------------------------------------
 * 转义时包含反斜杠本身（见 `utils/codec.ts`）：
 * 换行符与字面量 `\n` 转义后不会混淆，可可靠还原。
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
