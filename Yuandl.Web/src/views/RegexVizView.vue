<script setup lang="ts">

import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { renderRailroad } from '@/utils/railroad'
import { COMMON_PATTERNS } from '@/utils/regexMatch'
defineOptions({ name: "string-regex-viz" });

/**
 * 正则表达式可视化（railroad 语法图）
 * ----------------------------------------------------------------------------
 * 粘贴正则 → 铁路图（输入即渲染）；看不懂别人的正则时一眼看清结构。
 * 解析与布局在 `utils/railroad.ts`（自写解析器，零依赖）。
 * 颜色语义：蓝=连接线，绿=转义类/字符类，橙=锚点，红=否定字符类，虚线=非捕获。
 */

const pattern = ref('^(?:https?:\\/\\/)?([\\w-]+\\.)+[a-z]{2,6}(\\/[^?#]*)?(\\?[^#]*)?(#.*)?$')
const errorMsg = ref('')

const layout = computed(() => {
  try {
    const result = renderRailroad(pattern.value)
    errorMsg.value = ''
    return result
  } catch (cause: unknown) {
    errorMsg.value = cause instanceof Error ? cause.message : String(cause)
    return null
  }
})

function applyExample(p: { label: string; pattern: string }): void {
  pattern.value = p.pattern
}

const presets = COMMON_PATTERNS

const hasPattern = computed(() => pattern.value.trim().length > 0)

async function copyPattern(): Promise<void> {
  try {
    await navigator.clipboard.writeText(pattern.value)
    ElMessage.success('已复制')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="regex-viz">
    <el-card shadow="never">
      <div class="input-row">
        <span class="label">正则表达式：</span>
        <el-input
          v-model="pattern"
          class="pattern-input mono"
          placeholder="粘贴正则，输入即渲染"
          spellcheck="false"
          clearable
        />
        <el-button :disabled="!hasPattern" @click="copyPattern">复制</el-button>
      </div>
      <div class="presets">
        <span class="presets-label">常用：</span>
        <el-button
          v-for="(p, i) in presets"
          :key="i"
          size="small"
          text
          :title="p.pattern"
          @click="applyExample(p)"
        >
          {{ p.label }}
        </el-button>
      </div>
      <div class="legend">
        <span><i class="dot dot-line" />连接线</span>
        <span><i class="dot dot-escape" />转义类 / 字符类</span>
        <span><i class="dot dot-anchor" />锚点 ^ $</span>
        <span><i class="dot dot-neg" />否定字符类</span>
        <span><i class="dot dot-dash" />虚线框 = 非捕获</span>
      </div>
    </el-card>

    <el-alert
      v-if="errorMsg"
      type="warning"
      :closable="false"
      show-icon
      title="无法解析该正则"
      :description="errorMsg"
    />

    <el-card v-else-if="layout" shadow="never" class="diagram-card">
      <div class="diagram-scroll">
        <svg :width="layout.width" :height="layout.height" :viewBox="`0 0 ${layout.width} ${layout.height}`">
          <!-- eslint-disable-next-line vue/no-v-html -->
          <g v-html="layout.svg" />
        </svg>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.regex-viz {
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
  flex-wrap: wrap;
}

.label {
  font-size: 13px;
  color: var(--el-text-color-secondary);
  white-space: nowrap;
}

.pattern-input {
  flex: 1;
  min-width: 320px;
}

.presets {
  display: flex;
  align-items: center;
  gap: 2px;
  flex-wrap: wrap;
  margin-top: 6px;
}

.presets-label {
  font-size: 12px;
  color: var(--el-text-color-secondary);
}

.legend {
  display: flex;
  gap: 16px;
  flex-wrap: wrap;
  margin-top: 8px;
  font-size: 12px;
  color: var(--el-text-color-secondary);

  span {
    display: inline-flex;
    align-items: center;
    gap: 5px;
  }
}

.dot {
  width: 18px;
  height: 0;
  border-top: 2px solid var(--el-color-primary);

  &.dot-escape {
    border-color: var(--el-color-success);
  }

  &.dot-anchor {
    border-color: var(--el-color-warning);
  }

  &.dot-neg {
    border-color: var(--el-color-danger);
  }

  &.dot-dash {
    border-top-style: dashed;
  }
}

.mono {
  :deep(input) {
    font-family: Consolas, monospace;
  }
}

.diagram-card {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  overflow: auto;

  :deep(.el-card__body) {
    flex: 1;
    min-height: 0;
    overflow: auto;
  }
}

.diagram-scroll {
  padding: 8px;
  min-width: max-content;
}
</style>
