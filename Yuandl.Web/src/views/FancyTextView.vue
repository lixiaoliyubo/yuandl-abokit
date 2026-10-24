<script setup lang="ts">

import { computed, ref, watch } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { convertAll } from '@/utils/fancyText'
defineOptions({ name: "string-fancy-text" });

/**
 * 文本 → 花样字 / Unicode 变体
 * ----------------------------------------------------------------------------
 * 输入即转换：18 种变体一次列出，单击整行复制。逻辑在 utils/fancyText.ts。
 * ⚠️ 部分变体字形在个别设备字体下显示为方框是字体缺字形，非工具问题。
 */

const { locale } = useI18n()

/**
 * 默认输入文本。
 * 🔴 这是**输入框的初始值**（用户可编辑），不是 UI 文案 ——
 *    所以不该走 DOM 翻译引擎（改了会覆盖用户输入）。
 *    但英文界面里默认给中文会让人困惑（像漏翻译），所以按语言各给一份。
 */
const DEFAULT_INPUT = {
  'zh-CN': '源动力开发站 Hello 123',
  'en-US': 'Yuandl Dev Station Hello 123',
}

const input = ref(DEFAULT_INPUT['zh-CN'])

/** 标记用户是否手动改过输入（改过就不再跟随语言切换） */
let userEdited = false
watch(input, () => {
  userEdited = true
})

// 语言切换时同步默认示例 —— 仅在用户没动过输入时才替换
watch(
  () => locale.value,
  (loc) => {
    if (!userEdited) {
      input.value = DEFAULT_INPUT[loc === 'en-US' ? 'en-US' : 'zh-CN']
    }
  },
)

const rows = computed(() => convertAll(input.value))

const nativeBridgeAvailable = isDomainAvailable('native')

async function copyText(text: string): Promise<void> {
  if (!text) return
  try {
    if (nativeBridgeAvailable) {
      await hostApi.native.copyText(text)
    } else {
      await navigator.clipboard.writeText(text)
    }
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="fancy-text">
    <el-card shadow="never">
      <div class="input-row">
        <span class="label">输入文本：</span>
        <el-input v-model="input" placeholder="输入要转换的文本，输入即转换" clearable />
      </div>
    </el-card>

    <el-empty v-if="!rows.length" description="输入文本后显示全部变体" :image-size="72" />

    <el-card v-else shadow="never" class="rows-card">
      <div class="rows yd-zebra">
        <div v-for="row in rows" :key="row.id" class="row" :title="row.result" @click="copyText(row.result)">
          <span class="row-label">{{ row.label }}</span>
          <span class="row-value">{{ row.result }}</span>
        </div>
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.fancy-text {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.input-row {
  display: flex;
  align-items: center;
  gap: 10px;
}

.label {
  font-size: 13px;
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.rows-card {
  flex: 1;
  min-height: 0;
  overflow: auto;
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
  font-size: 12.5px;
  color: var(--el-text-color-secondary);
}

.row-value {
  font-size: 15px;
  color: var(--el-text-color-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
