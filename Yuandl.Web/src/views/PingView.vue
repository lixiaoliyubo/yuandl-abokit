<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import { HostMessageNames, type PingDonePayload, type PingOutputPayload } from '@/api/messages'

/**
 * Ping 网络测试
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Debugging/PingPage`（XAML + VM 95 行 + PingHelper）。
 * ping 是进程调用（系统 ping.exe）→ 走桥接（`native.Ping`），输出经消息通道实时回推。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const host = ref('www.baidu.com')
const timeout = ref(2000)
const packetSize = ref(32)
const tryTimes = ref(4)
const output = ref('')
const isRunning = ref(false)

const TIMEOUT_OPTIONS = [1000, 2000, 3000, 4000, 5000]
const PACKET_SIZE_OPTIONS = [32, 64, 128, 256, 512, 1024]
const TRY_TIMES_OPTIONS = [1, 2, 4, 8, 16]

let currentTaskId: string | null = null
let unsubscribeOutput: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

onMounted(() => {
  unsubscribeOutput = onHostEvent<PingOutputPayload>(HostMessageNames.PingOutput, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      output.value += payload.line + '\n'
    }
  })
  unsubscribeDone = onHostEvent<PingDonePayload>(HostMessageNames.PingDone, (payload) => {
    if (currentTaskId && payload?.taskId === currentTaskId) {
      currentTaskId = null
      isRunning.value = false
    }
  })
})

onBeforeUnmount(() => {
  unsubscribeOutput?.()
  unsubscribeDone?.()
})

async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }
  if (!host.value.trim()) {
    ElMessage.warning('请输入主机地址')
    return
  }
  output.value = ''
  isRunning.value = true
  try {
    const result = await hostApi.native.ping(host.value.trim(), packetSize.value, timeout.value, tryTimes.value)
    currentTaskId = result.taskId
  } catch (cause: unknown) {
    isRunning.value = false
    ElMessage.error(`Ping 失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}
</script>

<template>
  <div class="ping-page">
    <el-card shadow="never">
      <div class="options">
        <span class="label">主机地址：</span>
        <el-input v-model="host" class="host" placeholder="www.baidu.com" />
        <span class="label">超时(ms)：</span>
        <el-select v-model="timeout" class="opt">
          <el-option v-for="t in TIMEOUT_OPTIONS" :key="t" :label="String(t)" :value="t" />
        </el-select>
        <span class="label">包大小：</span>
        <el-select v-model="packetSize" class="opt">
          <el-option v-for="s in PACKET_SIZE_OPTIONS" :key="s" :label="String(s)" :value="s" />
        </el-select>
        <span class="label">次数：</span>
        <el-select v-model="tryTimes" class="opt">
          <el-option v-for="n in TRY_TIMES_OPTIONS" :key="n" :label="String(n)" :value="n" />
        </el-select>
        <el-button type="primary" :loading="isRunning" @click="onStart">开始 Ping</el-button>
      </div>
    </el-card>

    <el-input v-model="output" type="textarea" :rows="20" readonly class="output" placeholder="Ping 结果将实时显示在这里" />
  </div>
</template>

<style scoped>
.ping-page {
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

.host {
  flex: 1;
  min-width: 200px;
}

.opt {
  width: 100px;
}

.output {
  flex: 1;
}

.output :deep(textarea) {
  font-family: Consolas, monospace;
}
</style>
