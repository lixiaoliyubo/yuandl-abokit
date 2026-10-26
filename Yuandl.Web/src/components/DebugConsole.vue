<script setup lang="ts">
import { nextTick, ref, watch } from 'vue'
import type { DebugLogLevel } from '@/api/messages'

/**
 * 调试控制台（Socket / MQTT 共用）
 * ----------------------------------------------------------------------------
 * 观感与行为：
 *   · 每行形如 `{HH:mm:ss} > {文本}`（时间戳由宿主给出）
 *   · 正文 `white-space: pre-wrap`（多行块保留换行）
 *   · 保留行数由调用方按 500 行截断，本组件只负责渲染
 *   · 新行到达自动滚到底部
 *
 * 级别只决定颜色：`info` 白色，`error` 红色。
 */
const props = withDefaults(
  defineProps<{
    /** 日志行（由页面按来源过滤后传入） */
    lines: Array<{ time: string; level: DebugLogLevel; message: string }>
    /** 空态提示 */
    placeholder?: string
  }>(),
  { placeholder: '暂无日志' },
)

const box = ref<HTMLDivElement | null>(null)

watch(
  () => props.lines.length,
  async () => {
    await nextTick()
    const element = box.value
    if (element) {
      element.scrollTop = element.scrollHeight
    }
  },
)
</script>

<template>
  <div ref="box" class="debug-console">
    <div v-if="lines.length === 0" class="empty">{{ placeholder }}</div>
    <div v-for="(line, index) in lines" :key="index" class="line">
      <span class="time">{{ line.time }}</span>
      <span class="sep">&gt;</span>
      <span class="text" :class="line.level">{{ line.message }}</span>
    </div>
  </div>
</template>

<style scoped lang="scss">
.debug-console {
  height: 100%;
  min-height: 0;
  overflow: auto;
  padding: 10px 12px;
  border-radius: var(--el-border-radius-base);
  background: var(--yd-term-bg);
  font-family: var(--yd-font-mono);
  font-size: var(--yd-font-xs);
  line-height: 1.7;
}

.empty {
  color: var(--yd-term-empty);
}

.line {
  display: flex;
  gap: 6px;
  white-space: pre-wrap;
  word-break: break-all;
}

.time {
  flex: 0 0 auto;
  color: var(--yd-term-time);
}

.sep {
  flex: 0 0 auto;
  color: var(--yd-term-sep);
}

.text {
  flex: 1 1 auto;
  color: var(--yd-term-text);
}

.text.error {
  color: var(--yd-term-error);
}
</style>
