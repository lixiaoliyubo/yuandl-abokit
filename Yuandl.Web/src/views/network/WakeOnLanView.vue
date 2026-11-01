<!--
  工具：网络唤醒（菜单：网络与调试）
  路由：/debugging/wake-on-lan
  形态：桌面专属（浏览器不可用，需宿主 WebView2）
  前后端链路：hostApi.native
-->

<script setup lang="ts">

/**
 * Wake-on-LAN 网络唤醒 —— 输入 MAC 发魔术包（宿主 UDP 广播），常用机器列表本地保存
 * 唤醒成功与否无法从网络感知，成功指魔术包已发出；请以目标机是否开机为准
 */

import { Delete, Plus, VideoPlay } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'

const { t } = useI18n()
defineOptions({ name: "debugging-wake-on-lan" });

interface WolMachine {
  /** 本地列表内的自增序号，仅用于渲染 key 与删除定位（不发给宿主） */
  id: number
  /** 用户起的机器名，列表里显示 */
  name: string
  /** MAC 地址，支持 `AA:BB:CC:DD:EE:FF` / `AA-BB-…` 两种写法，发出前统一去分隔符 */
  mac: string
  /** 目标 UDP 端口字符串（默认 9，即 discard 端口；部分设备用 7） */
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

/** 加载机器。 */
function loadMachines(): void {
  try {
    const raw = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '[]')
    if (Array.isArray(raw)) machines.value = raw
  } catch {
    machines.value = []
  }
}

/** 持久化。 */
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
/** 显示预览。 */
function showPreview() {
  previewMac.value = normalizeMac(mac.value) ?? ''
}

/** 返回唤醒。 */
async function wake(m: string, p: string) {
  const norm = normalizeMac(m)
  if (!norm) {
    ElMessage.warning(t('pages.wakeOnLan.invalidMac'))
    return
  }
  sending.value = true
  lastResult.value = null
  try {
    const r = await hostApi.native.wakeOnLan(m, p || '9')
    lastResult.value = { sent: r.sent, broadcast: r.broadcast }
    ElMessage.success(t('pages.wakeOnLan.magicSent', { p0: norm, p1: r.broadcast.join(' / '), p2: r.port, p3: r.sent }))
  } catch (e) {
    ElMessage.error(t('pages.wakeOnLan.sendFailed', { p0: (e as Error).message }))
  } finally {
    sending.value = false
  }
}

/** 添加机器。 */
function addMachine() {
  const norm = normalizeMac(mac.value)
  if (!norm) {
    ElMessage.warning(t('pages.wakeOnLan.needValidMac'))
    return
  }
  if (machines.value.length >= 20) {
    ElMessage.warning(t('pages.wakeOnLan.maxMachines'))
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
  ElMessage.success(t('pages.wakeOnLan.saved'))
}

/** 移除机器。 */
function removeMachine(id: number) {
  machines.value = machines.value = machines.value.filter((m) => m.id !== id)
  persist()
}

/** 使用机器。 */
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
      <template #header><span>{{ t('pages.wakeOnLan.sendMagicPacket') }}</span></template>
      <div class="wake-bar">
        <el-input v-model="mac" :placeholder="t('pages.wakeOnLan.macPlaceholder')" clearable class="mac-input mono" @input="showPreview" @keyup.enter="wake(mac, port)">
          <template #prepend>MAC</template>
        </el-input>
        <el-input v-model="port" :placeholder="t('pages.wakeOnLan.port')" class="port-input mono">
          <template #prepend>UDP</template>
        </el-input>
        <el-button type="primary" :icon="VideoPlay" :loading="sending" :disabled="!nativeBridgeAvailable" @click="wake(mac, port)">{{ t('pages.wakeOnLan.wake') }}</el-button>
      </div>
      <div v-if="previewMac" class="preview mono">{{ t('pages.wakeOnLan.normalized') }}{{ previewMac }}</div>
      <div v-if="lastResult" class="result mono">{{ t('pages.wakeOnLan.sentPackets') }} {{ lastResult.sent }}{{ t('pages.wakeOnLan.toAddresses') }}：{{ lastResult.broadcast.join('、') }}
      </div>
      <div class="tip">{{ t('pages.wakeOnLan.requirements') }}{{ t('pages.wakeOnLan.crossSubnetNote') }}
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="head">
          <span>{{ t('pages.wakeOnLan.frequentMachines') }}</span>
          <div class="ops">
            <el-input v-model="newName" :placeholder="t('pages.wakeOnLan.machineNamePlaceholder')" clearable class="name-input" @keyup.enter="addMachine" />
            <el-button size="small" :icon="Plus" @click="addMachine">{{ t('pages.wakeOnLan.saveCurrentMac') }}</el-button>
          </div>
        </div>
      </template>
      <el-table v-if="machines.length" :data="machines" size="default">
        <el-table-column prop="name" :label="t('pages.wakeOnLan.colName')" min-width="140" />
        <el-table-column prop="mac" label="MAC">
          <template #default="{ row }"><code class="mono">{{ row.mac }}</code></template>
        </el-table-column>
        <el-table-column prop="port" :label="t('pages.wakeOnLan.port')" width="80" />
        <el-table-column label="" width="170" align="right">
          <template #default="{ row }">
            <el-button size="small" text @click="useMachine(row)">{{ t('pages.wakeOnLan.useIt') }}</el-button>
            <el-button size="small" type="primary" text :icon="VideoPlay" :loading="sending" @click="wake(row.mac, row.port)">{{ t('pages.wakeOnLan.wake') }}</el-button>
            <el-button size="small" text type="danger" :icon="Delete" @click="removeMachine(row.id)" />
          </template>
        </el-table-column>
      </el-table>
      <el-empty v-else :description="t('pages.wakeOnLan.saveMacHint')" :image-size="64" />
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
  font-size: var(--ydl-font-xs);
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
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
}

.name-input {
  width: 180px;
}
</style>
