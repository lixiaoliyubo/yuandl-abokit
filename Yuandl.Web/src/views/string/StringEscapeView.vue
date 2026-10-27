<script setup lang="ts">

import { useI18n } from 'vue-i18n'
import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { escapeString, unescapeString, type CodecMode } from '@/utils/codec'
defineOptions({ name: "string-escape" });

/**
 * 字符串转义 / 反转义
 * ----------------------------------------------------------------------------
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
