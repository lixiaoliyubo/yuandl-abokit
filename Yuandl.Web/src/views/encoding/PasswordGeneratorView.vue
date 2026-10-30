<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { generatePasswords } from '@/utils/password'
import { CopyDocument, MagicStick } from '@element-plus/icons-vue'
defineOptions({ name: "utility-password" });

const { t } = useI18n()

/**
 * 密码生成器
 * ----------------------------------------------------------------------------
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

/** 响应生成事件。 */
function onGenerate(): void {
  if (!hasAnyCharacterSets.value) {
    errorMsg.value = t('pages.passwordGenerator.needOneType')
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

/** 响应复制事件。 */
async function onCopy(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.passwordGenerator.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.passwordGenerator.copyFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="password-generator">
    <el-card shadow="never">
      <div class="options">
        <el-checkbox v-model="hasNumbers">{{ $t('pages.passwordGenerator.digits') }}</el-checkbox>
        <el-checkbox v-model="hasUppercase">{{ $t('pages.passwordGenerator.upper') }}</el-checkbox>
        <el-checkbox v-model="hasLowercase">{{ $t('pages.passwordGenerator.lower') }}</el-checkbox>
        <el-checkbox v-model="hasSpecialCharacters">{{ $t('pages.passwordGenerator.special') }}</el-checkbox>
        <span class="label">{{ $t('pages.passwordGenerator.lengthLabel') }}</span>
        <el-input-number v-model="length" :min="1" :max="256" />
        <span class="label">{{ $t('pages.passwordGenerator.countLabel') }}</span>
        <el-input-number v-model="count" :min="1" :max="1000" />
        <el-button type="primary" :icon="MagicStick" @click="onGenerate">{{ $t('pages.passwordGenerator.generate') }}</el-button>
        <el-button :icon="CopyDocument" @click="onCopy">{{ $t('pages.passwordGenerator.copy') }}</el-button>
      </div>
      <el-alert v-if="errorMsg" :title="errorMsg" type="warning" :closable="false" class="error" />
    </el-card>

    <el-input v-model="output" type="textarea" :rows="16" class="output" :placeholder="$t('pages.passwordGenerator.outputPlaceholder')" />
  </div>
</template>

<style scoped lang="scss">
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
  font-size: var(--yd-font-xs);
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
