<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { generatePasswords } from '@/utils/password'

/**
 * 密码生成器
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Utility/PasswordGeneratorPage`（XAML + VM 177 行）。
 * 支持字符集组合（大写/小写/数字/特殊）、长度、批量生成。输出随机。
 */

const hasNumbers = ref(true)
const hasUppercase = ref(true)
const hasLowercase = ref(true)
const hasSpecialCharacters = ref(true)
const length = ref(30)
const count = ref(4)
const output = ref('')
const errorMsg = ref('')

const hasAnyCharacterSets = computed(
  () => hasNumbers.value || hasUppercase.value || hasLowercase.value || hasSpecialCharacters.value,
)

function onGenerate(): void {
  if (!hasAnyCharacterSets.value) {
    errorMsg.value = '请至少选择一种字符类型'
    return
  }
  errorMsg.value = ''
  const passwords = generatePasswords({
    uppercase: hasUppercase.value,
    lowercase: hasLowercase.value,
    numbers: hasNumbers.value,
    special: hasSpecialCharacters.value,
    length: length.value,
    count: count.value,
  })
  output.value = passwords.join('\n')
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
  <div class="password-generator">
    <el-card shadow="never">
      <div class="options">
        <el-checkbox v-model="hasNumbers">数字</el-checkbox>
        <el-checkbox v-model="hasUppercase">大写字母</el-checkbox>
        <el-checkbox v-model="hasLowercase">小写字母</el-checkbox>
        <el-checkbox v-model="hasSpecialCharacters">特殊字符</el-checkbox>
        <span class="label">密码长度：</span>
        <el-input-number v-model="length" :min="1" :max="256" />
        <span class="label">生成数量：</span>
        <el-input-number v-model="count" :min="1" :max="1000" />
        <el-button type="primary" @click="onGenerate">生成</el-button>
        <el-button @click="onCopy">复制</el-button>
      </div>
      <el-alert v-if="errorMsg" :title="errorMsg" type="warning" :closable="false" class="error" />
    </el-card>

    <el-input v-model="output" type="textarea" :rows="16" class="output" placeholder="生成的密码将显示在这里" />
  </div>
</template>

<style scoped>
.password-generator {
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

.error {
  margin-top: 10px;
}

.output {
  flex: 1;
}

.output :deep(textarea) {
  font-family: Consolas, monospace;
}
</style>
