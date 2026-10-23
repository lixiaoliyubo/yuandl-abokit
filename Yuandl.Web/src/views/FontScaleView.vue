<script setup lang="ts">
/**
 * 全局字号设置（O1）
 * ----------------------------------------------------------------------------
 * 五档字号（12–16px 基准），实时预览、立即生效、localStorage 持久化。
 *
 * 实现链路：本页只调 `fontStore.setScale()` → 往 `<html>` 挂 `data-yd-font` →
 * `styles/_themes.scss` 末尾的档位块整体重算 `--yd-font-*` 与 `--el-font-size-*`。
 * 页面自己**没有任何字号逻辑** —— 预览区用的也是真实令牌，所见即所得。
 */
import { onMounted } from 'vue'
import { ElMessage } from 'element-plus'
import { Check } from '@element-plus/icons-vue'
import { useFontStore, FONT_SCALES } from '@/stores/font'

const font = useFontStore()

onMounted(() => {
  // 从其它页面进来时 DOM 属性可能已被内联脚本设过；补一次保证一致
  font.syncToDom()
})

function pick(value: (typeof FONT_SCALES)[number]['value']) {
  font.setScale(value)
  ElMessage.success(`已切换到「${font.current.label}」（基准 ${font.current.base}px）`)
}
</script>

<template>
  <div class="fs-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <span class="title">全局字号</span>
          <span class="hint">五档基准字号，全站文字与 Element Plus 组件同步缩放；选择后立即生效并记住</span>
        </div>
      </template>

      <div class="scale-list">
        <div
          v-for="s in FONT_SCALES"
          :key="s.value"
          class="scale-item"
          :class="{ active: font.scale === s.value }"
          @click="pick(s.value)"
        >
          <div class="sample-row">
            <span class="sample-text">字号 {{ s.base }}px</span>
            <span class="sample-small">正文示例 Aa 汉字</span>
            <el-icon v-if="font.scale === s.value" class="check"><Check /></el-icon>
          </div>
          <div class="meta-row">
            <el-tag size="small" :type="font.scale === s.value ? 'primary' : 'info'" effect="plain">{{ s.label }}</el-tag>
            <span class="hint-text">{{ s.hint }}</span>
          </div>
        </div>
      </div>

      <!-- 实时预览：全部走真实令牌，与实际页面渲染一致 -->
      <div class="preview">
        <div class="p-title">预览</div>
        <div class="p-heading">标题文字（--yd-font-lg）</div>
        <div class="p-body">
          正文文字（--yd-font-base）：工具箱的字号档位作用于全部 {{ 134 }} 个工具页，
          包括表单、表格、代码编辑器与说明文案；切换后无需刷新。
        </div>
        <div class="p-small">次要文字（--yd-font-sm）：参数说明、占位提示等辅助信息。</div>
        <div class="p-xs">脚注（--yd-font-xs）：版权、路径等最次要的信息层级。</div>
        <div class="p-widgets">
          <el-button type="primary">主要按钮</el-button>
          <el-button>默认按钮</el-button>
          <el-button size="small">小按钮</el-button>
          <el-input size="small" placeholder="输入框预览" style="width: 180px" />
          <el-tag>标签</el-tag>
          <el-switch />
        </div>
      </div>

      <div class="foot-note">
        持久化在浏览器本地存储（键 <code class="mono">yd-font-scale</code>），与主题偏好同一机制；
        宿主侧不做额外配置。代码编辑器（CodeMirror / xterm）保持各自等宽字号，不随档位缩放。
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.fs-page {
  padding: 12px;
}
.main-card {
  max-width: 860px;
  margin: 0 auto;
}
.head {
  display: flex;
  align-items: baseline;
  gap: 12px;
  flex-wrap: wrap;
}
.head .title {
  font-size: var(--yd-font-md);
  font-weight: var(--yd-weight-semibold);
  color: var(--el-text-color-primary);
}
.head .hint {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.mono {
  font-family: var(--yd-font-mono);
}

.scale-list {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;
}
.scale-item {
  flex: 1;
  min-width: 150px;
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--yd-radius-md, 8px);
  padding: 12px;
  cursor: pointer;
  transition: border-color var(--yd-dur-fast) var(--yd-ease-standard),
    background-color var(--yd-dur-fast) var(--yd-ease-standard);
}
.scale-item:hover {
  border-color: var(--el-color-primary-light-5);
}
.scale-item.active {
  border-color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}
.sample-row {
  display: flex;
  align-items: baseline;
  gap: 8px;
}
.sample-text {
  font-size: var(--yd-font-md);
  font-weight: var(--yd-weight-semibold);
  color: var(--el-text-color-primary);
}
.sample-small {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}
.check {
  color: var(--el-color-primary);
  margin-left: auto;
}
.meta-row {
  margin-top: 8px;
  display: flex;
  align-items: center;
  gap: 8px;
}
.hint-text {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.preview {
  margin-top: 16px;
  border: 1px dashed var(--el-border-color);
  border-radius: var(--yd-radius-md, 8px);
  padding: 16px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.p-title {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  letter-spacing: var(--yd-tracking-wide);
}
.p-heading {
  font-size: var(--yd-font-lg);
  font-weight: var(--yd-weight-semibold);
  color: var(--el-text-color-primary);
}
.p-body {
  font-size: var(--yd-font-base);
  color: var(--el-text-color-regular);
  line-height: 1.7;
}
.p-small {
  font-size: var(--yd-font-sm);
  color: var(--el-text-color-secondary);
}
.p-xs {
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}
.p-widgets {
  margin-top: 6px;
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.foot-note {
  margin-top: 12px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.7;
}
</style>
