<script setup lang="ts">

/**
 * Wake-on-LAN 网络唤醒 —— 输入 MAC 发魔术包（宿主 UDP 广播），常用机器列表本地保存
 * 唤醒成功与否无法从网络感知，成功指魔术包已发出；请以目标机是否开机为准
 */
import { ref, onMounted } from 'vue'
import { ElMessage } from 'element-plus'
import { Delete, Plus, VideoPlay } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
defineOptions({ name: "debugging-wake-on-lan" });

interface WolMachine {
  id: number
  name: string
  mac: string
  port: string
}

const nativeBridgeAvailable = isDomainAvailable('native')
const STORAGE_KEY = 'yd-wol-machines'

const mac = ref('')
const port = ref('9')
const sending = ref(false)
const lastResult = ref<{ sent: number; broadcast: string[] } | null>(null)

const machines = ref<WolMachine[]>([])
const newName = ref('')

function loadMachines(): void {
  try {
    const raw = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '[]')
    if (Array.isArray(raw)) machines.value = raw
  } catch {
    machines.value = []
  }
}

function persist(): void {
  try {
    localStorage.setItem(STORAGE_KEY, JSON.stringify(machines.value))
  } catch {
    /* 忽略 */
  }
}

/** 规范化 MAC：剥分隔符 → 两两分组冒号展示 */
function normalizeMac(input: string): string | null {
  const hex = input.replace(/[^0-9a-fA-F]/g, '')
  if (hex.length !== 12 || /[^0-9a-fA-F]/.test(hex)) return null
  return Array.from({ length: 6 }, (_, i) => hex.slice(i * 2, i * 2 + 2).toUpperCase()).join(':')
}

const previewMac = ref('')
function showPreview() {
  previewMac.value = normalizeMac(mac.value) ?? ''
}

async function wake(m: string, p: string) {
  const norm = normalizeMac(m)
  if (!norm) {
    ElMessage.warning('MAC 地址不合法（需 12 位十六进制，支持 - / : / 无分隔）')
    return
  }
  sending.value = true
  lastResult.value = null
  try {
    const r = await hostApi.native.wakeOnLan(m, p || '9')
    lastResult.value = { sent: r.sent, broadcast: r.broadcast }
    ElMessage.success(`魔术包已发出：${norm} → ${r.broadcast.join(' / ')} 端口 ${r.port}，共 ${r.sent} 包`)
  } catch (e) {
    ElMessage.error(`发送失败：${(e as Error).message}`)
  } finally {
    sending.value = false
  }
}

function addMachine() {
  const norm = normalizeMac(mac.value)
  if (!norm) {
    ElMessage.warning('先输入合法 MAC 再保存')
    return
  }
  if (machines.value.length >= 20) {
    ElMessage.warning('最多保存 20 台')
    return
  }
  machines.value.push({
    id: Date.now(),
    name: newName.value.trim() || norm,
    mac: norm,
    port: port.value || '9',
  })
  persist()
  newName.value = ''
  ElMessage.success('已保存')
}

function removeMachine(id: number) {
  machines.value = machines.value = machines.value.filter((m) => m.id !== id)
  persist()
}

function useMachine(m: WolMachine) {
  mac.value = m.mac
  port.value = m.port
  showPreview()
}

onMounted(loadMachines)
</script>

<template>
  <div class="wol-page">
    <el-card shadow="never">
      <template #header><span>发送魔术包</span></template>
      <div class="wake-bar">
        <el-input v-model="mac" placeholder="MAC 地址：AA-BB-CC-DD-EE-FF / AA:BB:.. / 无分隔均可" clearable class="mac-input mono" @input="showPreview" @keyup.enter="wake(mac, port)">
          <template #prepend>MAC</template>
        </el-input>
        <el-input v-model="port" placeholder="端口" class="port-input mono">
          <template #prepend>UDP</template>
        </el-input>
        <el-button type="primary" :icon="VideoPlay" :loading="sending" :disabled="!nativeBridgeAvailable" @click="wake(mac, port)">唤醒</el-button>
      </div>
      <div v-if="previewMac" class="preview mono">规范化：{{ previewMac }}</div>
      <div v-if="lastResult" class="result mono">
        已连发 {{ lastResult.sent }} 包到：{{ lastResult.broadcast.join('、') }}
      </div>
      <div class="tip">
        目标机需满足：主板/网卡开启 Wake-on-LAN（BIOS 里常叫「网络唤醒 / PCI-E 唤醒」）、系统里网卡属性勾选「魔术封包唤醒」、关机后保持待机供电。
        魔术包发出 ≠ 一定唤醒成功（UDP 广播不可靠，宿主已自动连发 3 包并向各网卡定向广播），以目标机是否开机为准；
        跨网段需路由器支持定向广播转发。
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>常用机器（本地保存，最多 20 台）</span>
          <div class="ops">
            <el-input v-model="newName" placeholder="机器名（可空，默认 MAC）" clearable size="small" class="name-input" @keyup.enter="addMachine" />
            <el-button size="small" :icon="Plus" @click="addMachine">保存当前 MAC</el-button>
          </div>
        </div>
      </template>
      <el-table v-if="machines.length" :data="machines" size="default">
        <el-table-column prop="name" label="机器名" min-width="140" />
        <el-table-column prop="mac" label="MAC">
          <template #default="{ row }"><code class="mono">{{ row.mac }}</code></template>
        </el-table-column>
        <el-table-column prop="port" label="端口" width="80" />
        <el-table-column label="" width="170" align="right">
          <template #default="{ row }">
            <el-button size="small" text @click="useMachine(row)">填入</el-button>
            <el-button size="small" type="primary" text :icon="VideoPlay" :loading="sending" @click="wake(row.mac, row.port)">唤醒</el-button>
            <el-button size="small" text type="danger" :icon="Delete" @click="removeMachine(row.id)" />
          </template>
        </el-table-column>
      </el-table>
      <el-empty v-else description="输入 MAC 后点「保存当前 MAC」建立常用列表" :image-size="64" />
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.wol-page {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;

  .ops {
    display: flex;
    align-items: center;
    gap: 8px;
  }
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: 13px;
}

.wake-bar {
  display: flex;
  gap: 10px;
  flex-wrap: wrap;

  .mac-input {
    flex: 1;
    min-width: 300px;
  }

  .port-input {
    width: 120px;
  }
}

.preview,
.result {
  margin-top: 10px;
  color: var(--el-text-color-secondary);
}

.result {
  color: var(--el-color-success);
}

.tip {
  margin-top: 12px;
  color: var(--el-text-color-secondary);
  font-size: 12px;
  line-height: 1.7;
}

.name-input {
  width: 180px;
}
</style>
