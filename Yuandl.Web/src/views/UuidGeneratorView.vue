<script setup lang="ts">
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import { generateUuid, UUID_VERSIONS, type UuidVersion } from '@/utils/uuid'

/**
 * UUID 生成器
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Utility/UUIDGeneratorPage`（XAML + VM 103 行）。
 * 支持 v1 / v4 / v7、大写、连字符、批量生成。输出随机，无法逐字节比对。
 */

const version = ref<UuidVersion>(4)
const isUppercase = ref(false)
const includeHyphens = ref(true)
const count = ref(4)
const output = ref('')

function onGenerate(): void {
  const lines: string[] = []
  for (let i = 0; i < count.value; i++) {
    lines.push(generateUuid(version.value, includeHyphens.value, isUppercase.value))
  }
  output.value = lines.join('\n')
}

async function onCopy(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="uuid-generator">
    <el-card shadow="never">
      <div class="options">
        <span class="label">UUID 版本：</span>
        <el-select v-model="version" class="version-select">
          <el-option v-for="v in UUID_VERSIONS" :key="v.value" :label="v.label" :value="v.value" />
        </el-select>
        <el-checkbox v-model="isUppercase">大写</el-checkbox>
        <el-checkbox v-model="includeHyphens">包含连字符</el-checkbox>
        <span class="label">生成数量：</span>
        <el-input-number v-model="count" :min="1" :max="1000" />
        <el-button type="primary" @click="onGenerate">生成</el-button>
        <el-button @click="onCopy">复制</el-button>
      </div>
    </el-card>

    <el-input v-model="output" type="textarea" :rows="16" class="output" placeholder="生成的 UUID 将显示在这里" />
  </div>
</template>

<style scoped>
.uuid-generator {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.options {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.label {
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.version-select {
  width: 200px;
}

.output {
  flex: 1;
}

.output :deep(textarea) {
  font-family: Consolas, monospace;
}
</style>
