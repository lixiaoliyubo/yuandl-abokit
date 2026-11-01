<!--
  工具：HTML 编码/解码（菜单：编码与加密）
  路由：/encoding/html
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：无（纯前端实现）
-->

<script setup lang="ts">

import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { decodeHtml, encodeHtml, type CodecMode } from '@/utils/codec'
defineOptions({ name: "encoding-html" });

const { t } = useI18n()

/**
 * HTML 编码 / 解码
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
