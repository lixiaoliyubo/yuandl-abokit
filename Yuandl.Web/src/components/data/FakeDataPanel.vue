<script setup lang="ts">
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { FAKE_FIELDS, formatFakeRows, generateFakeRows, type FakeFieldConfig, type FakeOutputFormat } from '@/utils/fakeData'

/**
 * 测试假数据生成器面板（UUID 生成器页 Tab）
 * ----------------------------------------------------------------------------
 * 字段勾选 + 条数 → 生成 → JSON / CSV / SQL INSERT 三种输出，一键复制。
 * 身份证号校验位正确，仅限软件测试用途。
 */

const fields = ref<FakeFieldConfig[]>(FAKE_FIELDS.map((f) => ({ ...f, enabled: true })))
const count = ref(10)
const format = ref<FakeOutputFormat>('json')
const sqlTable = ref('test_user')
const output = ref('')

const enabledCount = computed(() => fields.value.filter((f) => f.enabled).length)

function onGenerate(): void {
  if (!enabledCount.value) {
    ElMessage.warning('请至少勾选一个字段')
    return
  }
  const rows = generateFakeRows(fields.value, count.value)
  output.value = formatFakeRows(rows, format.value, sqlTable.value.trim() || 'test_user')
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

const FORMAT_OPTIONS: { value: FakeOutputFormat; label: string }[] = [
  { value: 'json', label: 'JSON' },
  { value: 'csv', label: 'CSV' },
  { value: 'sql', label: 'SQL INSERT' },
]
</script>

<template>
  <div class="fake-data">
    <el-alert
      class="notice"
      type="info"
      :closable="false"
      show-icon
      title="所有数据均为随机拼合，仅限软件测试用途；如与真实信息雷同纯属巧合"
    />

    <el-card shadow="never">
      <div class="section-title">字段（点击勾选）</div>
      <div class="field-chips">
        <el-check-tag v-for="field in fields" :key="field.type" :checked="field.enabled" @change="field.enabled = !field.enabled">
          {{ field.label }}
        </el-check-tag>
      </div>

      <div class="options">
        <span class="label">条数：</span>
        <el-input-number v-model="count" :min="1" :max="1000" />
        <span class="label">输出格式：</span>
        <el-radio-group v-model="format">
          <el-radio-button v-for="opt in FORMAT_OPTIONS" :key="opt.value" :value="opt.value">
            {{ opt.label }}
          </el-radio-button>
        </el-radio-group>
        <template v-if="format === 'sql'">
          <span class="label">表名：</span>
          <el-input v-model="sqlTable" class="w-160" placeholder="test_user" />
        </template>
        <el-button type="primary" :disabled="!enabledCount" @click="onGenerate">生成</el-button>
        <el-button :disabled="!output" @click="onCopy">复制</el-button>
      </div>
    </el-card>

    <el-input v-model="output" type="textarea" :rows="16" readonly class="output mono" placeholder="生成的假数据将显示在这里" />
  </div>
</template>

<style scoped>
.fake-data {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.notice {
  flex-shrink: 0;
}

.section-title {
  margin-bottom: 8px;
  font-size: 13px;
  font-weight: 600;
  color: var(--el-text-color-regular);
}

.field-chips {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  margin-bottom: 12px;
}

.options {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.label {
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.w-160 {
  width: 160px;
}

.output {
  flex: 1;
}

.output :deep(textarea) {
  font-family: Consolas, monospace;
}
</style>
