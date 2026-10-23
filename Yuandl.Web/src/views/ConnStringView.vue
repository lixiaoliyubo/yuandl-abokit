<script setup lang="ts">

/**
 * 数据库连接串解析器 —— 粘贴即解析，密码自动打码，支持反向拼装
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { View, CopyDocument } from '@element-plus/icons-vue'
import { parseConnString, buildConnString } from '@/utils/connString'
defineOptions({ name: "utility-conn-string" });

const input = ref('Server=rm-xxxx.mysql.rds.aliyuncs.com;Port=3306;Uid=dev;Pwd=S3cret!;Database=order_db;SslMode=Required;')

const info = computed(() => parseConnString(input.value))
const revealed = ref(new Set<string>())

function toggleReveal(key: string) {
  const s = new Set(revealed.value)
  if (s.has(key)) s.delete(key)
  else s.add(key)
  revealed.value = s
}

async function copyField(f: { value: string }) {
  try {
    await navigator.clipboard.writeText(f.value)
    ElMessage.success('已复制（密码字段请自行注意剪贴板安全）')
  } catch {
    ElMessage.error('复制失败')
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
async function copyBuilt() {
  try {
    await navigator.clipboard.writeText(built.value)
    ElMessage.success('已复制')
  } catch {
    ElMessage.error('复制失败')
  }
}
</script>

<template>
  <div class="conn-page">
    <el-card shadow="never">
      <template #header><span>粘贴连接串（URL 式或 Server=...;Uid=... 键值式均可）</span></template>
      <el-input v-model="input" type="textarea" :rows="4" placeholder="mysql://user:pass@host:3306/db 或 Server=...;Uid=...;Pwd=...;Database=..." class="mono" />
    </el-card>

    <el-card v-if="info" shadow="never">
      <template #header>
        <div class="card-head">
          <span>解析结果 · <el-tag size="small" type="primary">{{ info.kind }}</el-tag></span>
        </div>
      </template>
      <el-table :data="[...info.fields, ...info.extras]" size="default">
        <el-table-column prop="label" label="字段" width="140" />
        <el-table-column label="值" min-width="300">
          <template #default="{ row }">
            <span class="mono" :class="{ secret: row.secret && !revealed.has(row.key) }">
              {{ row.secret && !revealed.has(row.key) ? '••••••••' : row.value || '—' }}
            </span>
          </template>
        </el-table-column>
        <el-table-column label="" width="120" align="right">
          <template #default="{ row }">
            <el-button v-if="row.secret && row.value" :icon="View" text size="small" @click="toggleReveal(row.key)">
              {{ revealed.has(row.key) ? '隐藏' : '显示' }}
            </el-button>
            <el-button v-if="row.value && !row.secret" :icon="CopyDocument" text size="small" @click="copyField(row)">复制</el-button>
          </template>
        </el-table-column>
      </el-table>
      <el-alert v-if="info.fields.some((f) => f.key === 'password' && f.value)" type="warning" :closable="false" class="warn-tip"
        title="密码已解析出明文（默认打码），复制其它字段不会带出密码" />
    </el-card>
    <el-empty v-else description="无法识别的格式；支持 scheme://user:pass@host:port/db?params 与 Server=...;Uid=...;Pwd=... 两类" />

    <el-card shadow="never">
      <template #header><span>反向拼装</span></template>
      <div class="build-grid">
        <el-select v-model="bKind" class="mono">
          <el-option v-for="k in ['MySQL', 'MariaDB', 'PostgreSQL', 'SQL Server', 'MongoDB', 'MongoDB (SRV)', 'Redis', 'Redis (TLS)', 'Oracle']" :key="k" :label="k" :value="k" />
        </el-select>
        <el-input v-model="bHost" placeholder="主机" />
        <el-input v-model="bPort" placeholder="端口" />
        <el-input v-model="bUser" placeholder="用户（可空）" />
        <el-input v-model="bPwd" placeholder="密码（可空）" type="password" show-password />
        <el-input v-model="bDb" placeholder="数据库（可空）" />
      </div>
      <div class="built-bar">
        <code class="mono built">{{ built }}</code>
        <el-button :icon="CopyDocument" size="small" @click="copyBuilt">复制</el-button>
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
  font-size: 13px;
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
