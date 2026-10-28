<script setup lang="ts">

import { useI18n } from 'vue-i18n'
import CodecWorkbench from '@/components/CodecWorkbench.vue'
import { decodeUrl, encodeUrl, type CodecMode } from '@/utils/codec'
defineOptions({ name: "encoding-url" });

/**
 * URL 编码 / 解码
 * ----------------------------------------------------------------------------
 * 通用样板（输入框 / 输出框 / 复制 / 粘贴 / 打开文件）已下沉到 `CodecWorkbench`，
 * 本页只剩真正的业务差异：**转什么**。
 */

const { t } = useI18n()

/** 转换。 */
function transform(input: string, mode: CodecMode): string {
  return mode === 'encode' ? encodeUrl(input) : decodeUrl(input)
}
</script>

<template>
  <CodecWorkbench
    :transform="transform"
    :encode-label="t('pages.urlCodec.encode')"
    :decode-label="t('pages.urlCodec.decode')"
    :placeholder="t('pages.urlCodec.placeholder')"
  />
</template>
