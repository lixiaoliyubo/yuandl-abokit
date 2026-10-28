<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { convertAll } from '@/utils/fancyText'
defineOptions({ name: "string-fancy-text" });

/**
 * 🔴 本页所有面向用户的文案都走 vue-i18n（`$t` / `t`），
 *    词条在 `locales/pages/fancyText.ts` 的 `fancyText` 命名空间下。
 */
const { t } = useI18n()

/**
 * 文本 → 花样字 / Unicode 变体
 * ----------------------------------------------------------------------------
 * 输入即转换：18 种变体一次列出，单击整行复制。逻辑在 utils/fancyText.ts。
 * ⚠️ 部分变体字形在个别设备字体下显示为方框是字体缺字形，非工具问题。
 */

const input = ref(t('pages.fancyText.sampleText'))

const rows = computed(() => convertAll(input.value))

const nativeBridgeAvailable = isDomainAvailable('native')

/** 复制文本。 */
async function copyText(text: string): Promise<void> {
  if (!text) return
  try {
    if (nativeBridgeAvailable) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success(t('pages.fancyText.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.fancyText.copyFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="fancy-text">
    <el-card shadow="never">
      <div class="input-row">
        <span class="label">{{ $t('pages.fancyText.inputLabel') }}</span>
        <el-input v-model="input" :placeholder="$t('pages.fancyText.placeholder')" clearable />
      </div>
    </el-card>

    <el-empty v-if="!rows.length" :description="$t('pages.fancyText.emptyDesc')" :image-size="72" />

    <el-card v-else shadow="never" class="rows-card">
      <div class="rows yd-zebra">
        <div v-for="row in rows" :key="row.id" class="row" :title="row.result" @click="copyText(row.result)">
          <span class="row-label">{{ $t(row.labelKey) }}</span>
          <span class="row-value">{{ row.result }}</span>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.fancy-text {
  display: flex;
  flex-direction: column;
  gap: 12px;
  /* 🔴 min-height 而不是 height：本页内容（18 行变体）是**固定高度且可能超过视口**的。
     height:100% 会把页面钉死在视口高度，多出来的行被卡片裁掉且没有任何滚动条；
     min-height:100% 则「内容少时铺满、内容多时随内容增高」，由 el-main 整页滚动。 */
  min-height: 100%;
}

.input-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.rows-card {
  /* 不参与剩余高度分配：交给 el-main 整页滚动，避免把 18 行压进一屏后裁掉 */
  flex: none;
}

.rows {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: 4px;
  overflow: hidden;
}

.row {
  display: grid;
  grid-template-columns: 120px minmax(0, 1fr);
  gap: 12px;
  align-items: center;
  padding: 8px 12px;
  cursor: pointer;
}

.row-label {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.row-value {
  font-size: var(--yd-font-base);
  color: var(--el-text-color-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
