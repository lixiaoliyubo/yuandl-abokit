<script setup lang="ts">

/**
 * 数据库连接串解析器 —— 粘贴即解析，密码自动打码，支持反向拼装
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { View, CopyDocument } from '@element-plus/icons-vue'
import { parseConnString, buildConnString } from '@/utils/connString'
defineOptions({ name: "utility-conn-string" });

const { t } = useI18n()

const input = ref('Server=rm-xxxx.mysql.rds.aliyuncs.com;Port=3306;Uid=dev;Pwd=S3cret!;Database=order_db;SslMode=Required;')

const info = computed(() => parseConnString(input.value))
const revealed = ref(new Set<string>())

/** 切换显示。 */
function toggleReveal(key: string) {
  const s = new Set(revealed.value)
  if (s.has(key)) s.delete(key)
  else s.add(key)
  revealed.value = s
}

/** 复制字段。 */
async function copyField(f: { value: string }) {
  try {
    await navigator.clipboard.writeText(f.value)
    ElMessage.success(t('pages.connString.copiedSecret'))
  } catch {
    ElMessage.error(t('pages.connString.copyFailed'))
  }
}

// 反向拼装
const bKind = ref('MySQL')
const bHost = ref('127.0.0.1')
const bPort = ref('3306')
const bUser = ref('')
const bPwd = ref('')
const bDb = ref('')
const built = computed(() => buildConnString(bKind.value, bHost.value, bPort.value, bUser.value, bPwd.value, bDb.value))
/** 复制 Built。 */
async function copyBuilt() {
  try {
    await navigator.clipboard.writeText(built.value)
    ElMessage.success(t('pages.connString.copied'))
  } catch {
    ElMessage.error(t('pages.connString.copyFailed'))
  }
}
</script>

<template>
  <div class="conn-page">
    <el-card shadow="never">
      <template #header><span>{{ t('pages.connString.inputHeader') }}</span></template>
      <el-input v-model="input" type="textarea" :rows="4" :placeholder="t('pages.connString.inputPlaceholder')" class="mono" />
    </el-card>

    <el-card v-if="info" shadow="never">
      <template #header>
        <div class="card-head">
          <span>{{ t('pages.connString.resultTitle') }} · <el-tag size="small" type="primary">{{ info.kindKey ? t(info.kindKey) : info.kind }}</el-tag></span>
        </div>
      </template>
      <el-table :data="[...info.fields, ...info.extras]" size="default">
        <el-table-column :label="t('pages.connString.colField')" width="140">
          <template #default="{ row }">{{ row.labelKey ? t(row.labelKey) : row.label }}</template>
        </el-table-column>
        <el-table-column :label="t('pages.connString.colValue')" min-width="300">
          <template #default="{ row }">
            <span class="mono" :class="{ secret: row.secret && !revealed.has(row.key) }">
              {{ row.secret && !revealed.has(row.key) ? '••••••••' : (row.valueKey ? t(row.valueKey) : (row.value || '—')) }}
            </span>
          </template>
        </el-table-column>
        <el-table-column label="" width="120" align="right">
          <template #default="{ row }">
            <el-button v-if="row.secret && row.value" :icon="View" text size="small" @click="toggleReveal(row.key)">
              {{ revealed.has(row.key) ? t('pages.connString.hide') : t('pages.connString.show') }}
            </el-button>
            <el-button v-if="row.value && !row.secret" :icon="CopyDocument" text size="small" @click="copyField(row)">{{ t('pages.connString.copy') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
      <el-alert v-if="info.fields.some((f) => f.key === 'password' && f.value)" type="warning" :closable="false" class="warn-tip"
        :title="t('pages.connString.warnPlaintext')" />
    </el-card>
    <el-empty v-else :description="t('pages.connString.emptyDesc')" />

    <el-card shadow="never">
      <template #header><span>{{ t('pages.connString.buildHeader') }}</span></template>
      <div class="build-grid">
        <el-select v-model="bKind" class="mono">
          <el-option v-for="k in ['MySQL', 'MariaDB', 'PostgreSQL', 'SQL Server', 'MongoDB', 'MongoDB (SRV)', 'Redis', 'Redis (TLS)', 'Oracle']" :key="k" :label="k" :value="k" />
        </el-select>
        <el-input v-model="bHost" :placeholder="t('pages.connString.phHost')" />
        <el-input v-model="bPort" :placeholder="t('pages.connString.phPort')" />
        <el-input v-model="bUser" :placeholder="t('pages.connString.phUser')" />
        <el-input v-model="bPwd" :placeholder="t('pages.connString.phPwd')" type="password" show-password />
        <el-input v-model="bDb" :placeholder="t('pages.connString.phDb')" />
      </div>
      <div class="built-bar">
        <code class="mono built">{{ built }}</code>
        <el-button :icon="CopyDocument" size="small" @click="copyBuilt">{{ t('pages.connString.copy') }}</el-button>
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.conn-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.card-head {
  display: flex;
  align-items: center;
  gap: 8px;
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: var(--yd-font-xs);
}

.secret {
  letter-spacing: 2px;
}

.warn-tip {
  margin-top: 12px;
}

.build-grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 10px;
}

.built-bar {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-top: 12px;

  .built {
    flex: 1;
    padding: 8px 12px;
    background: var(--el-fill-color-light);
    border-radius: 6px;
    word-break: break-all;
  }
}
</style>
