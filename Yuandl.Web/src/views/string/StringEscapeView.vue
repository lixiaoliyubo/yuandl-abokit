<!--
  工具：字符串转义（菜单：字符串与文本）
  路由：/string/escape
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { escapeString, unescapeString, type CodecMode } from '@/utils/codec'
defineOptions({ name: "string-escape" });

/**
 * 字符串转义 / 反转义
 * 转义时包含反斜杠本身（见 `utils/codec.ts`）：
 * 换行符与字面量 `\n` 转义后不会混淆，可可靠还原。
 */

const { t } = useI18n()

/** 转换。 */
function transform(input: string, mode: CodecMode): string {
  return mode === 'encode' ? escapeString(input) : unescapeString(input)
}
</script>

<template>
  <CodecWorkbench
    :transform="transform"
    :encode-label="t('pages.stringEscape.encode')"
    :decode-label="t('pages.stringEscape.decode')"
    :placeholder="t('pages.stringEscape.placeholder')"
  />
</template>
