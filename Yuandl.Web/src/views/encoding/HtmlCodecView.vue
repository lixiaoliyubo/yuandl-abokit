<script setup lang="ts">

import { useI18n } from 'vue-i18n'
import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { decodeHtml, encodeHtml, type CodecMode } from '@/utils/codec'
defineOptions({ name: "encoding-html" });

const { t } = useI18n()

/**
 * HTML 编码 / 解码
 * ----------------------------------------------------------------------------
 */

function transform(input: string, mode: CodecMode): string {
  return mode === 'encode' ? encodeHtml(input) : decodeHtml(input)
}
</script>

<template>
  <CodecWorkbench
    :transform="transform"
    :encode-label="t('pages.htmlCodec.encode')"
    :decode-label="t('pages.htmlCodec.decode')"
    :placeholder="t('pages.htmlCodec.placeholder')"
  />
</template>
