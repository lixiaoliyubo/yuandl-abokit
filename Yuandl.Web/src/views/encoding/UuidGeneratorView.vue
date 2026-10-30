<script setup lang="ts">

import { formatHostError } from '@/api/bridge'
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { generateUuid, UUID_VERSIONS, type UuidVersion } from '@/utils/uuid'
import FakeDataPanel from '@/components/data/FakeDataPanel.vue'
import { CopyDocument, MagicStick } from '@element-plus/icons-vue'
defineOptions({ name: "utility-uuid" });

const { t } = useI18n()

/**
 * 随机数据生成（两 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 UUID：v1 / v4 / v7、大写、连字符、批量生成。
 * Tab 2 假数据：批量生成测试用假数据（JSON / CSV / SQL 输出），见 FakeDataPanel。
 */

const activeTab = ref('uuid')

const version = ref<UuidVersion>(4)
const isUppercase = ref(false)
const includeHyphens = ref(true)
const count = ref(4)
const output = ref('')

/** 响应生成事件。 */
function onGenerate(): void {
  const lines: string[] = []
  for (let i = 0; i < count.value; i++) {
    lines.push(generateUuid(version.value, includeHyphens.value, isUppercase.value))
  }
  output.value = lines.join('\n')
}

/** 响应复制事件。 */
async function onCopy(): Promise<void> {
  if (!output.value) return
  try {
    await navigator.clipboard.writeText(output.value)
    ElMessage.success(t('pages.uuidGenerator.copied'))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.uuidGenerator.copyFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="uuid-generator">
    <el-tabs v-model="activeTab">
      <el-tab-pane :label="$t('pages.uuidGenerator.uuidTab')" name="uuid">
        <div class="pane-inner">
          <el-card shadow="never">
            <div class="options">
              <span class="label">{{ $t('pages.uuidGenerator.versionLabel') }}</span>
              <el-select v-model="version" class="version-select">
                <el-option v-for="v in UUID_VERSIONS" :key="v.value" :label="$t(v.labelKey)" :value="v.value" />
              </el-select>
              <el-checkbox v-model="isUppercase">{{ $t('pages.uuidGenerator.uppercase') }}</el-checkbox>
              <el-checkbox v-model="includeHyphens">{{ $t('pages.uuidGenerator.hyphens') }}</el-checkbox>
              <span class="label">{{ $t('pages.uuidGenerator.countLabel') }}</span>
              <el-input-number v-model="count" :min="1" :max="1000" />
              <el-button type="primary" :icon="MagicStick" @click="onGenerate">{{ $t('pages.uuidGenerator.generate') }}</el-button>
              <el-button :icon="CopyDocument" @click="onCopy">{{ $t('pages.uuidGenerator.copy') }}</el-button>
            </div>
          </el-card>

          <el-input v-model="output" type="textarea" :rows="16" class="output" :placeholder="$t('pages.uuidGenerator.outputPlaceholder')" />
        </div>
      </el-tab-pane>

      <el-tab-pane :label="$t('pages.uuidGenerator.fakeDataTab')" name="fake" lazy>
        <FakeDataPanel />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
.uuid-generator {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
}

.pane-inner {
  display: flex;
  flex-direction: column;
  gap: 12px;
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
