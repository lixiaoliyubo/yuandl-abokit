<script setup lang="ts">

import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent, formatHostError } from '@/api/bridge'
import { HostMessageNames, type PingDonePayload, type PingOutputPayload } from '@/api/messages'
import PingMonitorPanel from '@/components/net/PingMonitorPanel.vue'
import SpeedTestPanel from '@/components/net/SpeedTestPanel.vue'
import { usePageTask } from '@/composables/usePageTask'
import { VideoPlay } from '@element-plus/icons-vue'
defineOptions({ name: "debugging-ping" });

const { t } = useI18n()

/**
 * Ping 网络测试（三 Tab）
 * ----------------------------------------------------------------------------
 * Tab 1 单次 Ping：进程调用（系统 ping.exe）→ 走桥接（`native.Ping`），输出经消息通道实时回推；
 * Tab 2 持续监控：复用 `native.Ping`（count=1 循环），折线图 + 丢包标红 + 统计（见 PingMonitorPanel）；
 * Tab 3 网速测试：Cloudflare speed 端点纯前端测速，圆形仪表盘 UI（见 SpeedTestPanel）。
 */

const activeTab = ref('single')

/* ------------------------- Tab 1：单次 Ping ------------------------- */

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
  // 关页面 = 停 ping：ping.exe 不杀掉会一直挂到自己的超时结束
  void stopSingle()
  unsubscribeOutput?.()
  unsubscribeDone?.()
})

/** 立即停止当前单次 ping（宿主杀掉 ping.exe），幂等、静默。 */
async function stopSingle(): Promise<void> {
  const taskId = currentTaskId
  currentTaskId = null
  isRunning.value = false
  if (!taskId) return
  try {
    await hostApi.native.pingCancel(taskId)
  } catch {
    /* 已结束 */
  }
}

/** 单次 ping 在跑 → 登记为页面任务：关闭标签页前确认，确认后直接杀掉进程。 */
usePageTask({
  id: 'ping-single',
  label: 'pages.ping.taskRunning',
  active: computed(() => isRunning.value),
  stop: stopSingle,
})

/** 响应启动事件。 */
async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.ping.bridgeUnavailable'))
    return
  }
  if (!host.value.trim()) {
    ElMessage.warning(t('pages.ping.needHost'))
    return
  }
  output.value = ''
  isRunning.value = true
  try {
    const result = await hostApi.native.ping(host.value.trim(), packetSize.value, timeout.value, tryTimes.value)
    currentTaskId = result.taskId
  } catch (cause: unknown) {
    isRunning.value = false
    ElMessage.error(t('pages.ping.pingFailed', { msg: formatHostError(cause) }))
  }
}
</script>

<template>
  <div class="ping-page">
    <el-tabs v-model="activeTab" class="ping-tabs">
      <!-- Tab 1：单次 Ping -->
      <el-tab-pane :label="$t('pages.ping.singleTab')" name="single">
        <el-card shadow="never">
          <div class="options">
            <span class="label">{{ $t('pages.ping.hostLabel') }}</span>
            <el-input v-model="host" class="host" placeholder="www.baidu.com" />
            <span class="label">{{ $t('pages.ping.timeoutLabel') }}</span>
            <el-select v-model="timeout" class="opt">
              <el-option v-for="t in TIMEOUT_OPTIONS" :key="t" :label="String(t)" :value="t" />
            </el-select>
            <span class="label">{{ $t('pages.ping.packetSizeLabel') }}</span>
            <el-select v-model="packetSize" class="opt">
              <el-option v-for="s in PACKET_SIZE_OPTIONS" :key="s" :label="String(s)" :value="s" />
            </el-select>
            <span class="label">{{ $t('pages.ping.timesLabel') }}</span>
            <el-select v-model="tryTimes" class="opt">
              <el-option v-for="n in TRY_TIMES_OPTIONS" :key="n" :label="String(n)" :value="n" />
            </el-select>
            <el-button type="primary" :loading="isRunning" :icon="VideoPlay" @click="onStart">
              {{ $t('pages.ping.start') }}
            </el-button>
          </div>
        </el-card>

        <el-input
          v-model="output"
          type="textarea"
          readonly
          class="output"
          :placeholder="$t('pages.ping.outputPlaceholder')"
        />
      </el-tab-pane>

      <!-- Tab 2：持续监控 -->
      <el-tab-pane :label="$t('pages.ping.monitorTab')" name="monitor" lazy>
        <PingMonitorPanel />
      </el-tab-pane>

      <!-- Tab 3：网速测试 -->
      <el-tab-pane :label="$t('pages.ping.speedTab')" name="speed" lazy>
        <SpeedTestPanel />
      </el-tab-pane>
    </el-tabs>
  </div>
</template>

<style scoped lang="scss">
/* 高度链：页面根 → tabs → tab-pane → 输出框（吃掉剩余高度）。
   网速盘（202px + 投影）高于一屏时允许滚动，否则底部被裁掉。 */
.ping-page {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
  overflow: hidden;
}

.ping-tabs {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

/* 🔴 :deep 规则必须写成**扁平顶层选择器**，不能嵌套进 .ping-tabs 里。
   嵌套写法在**纯 CSS**（样式块不带 lang="scss"）下会被 vue 编译器漏转换：
   :deep(...) 原样进 CSS、被浏览器丢弃（实机踩过：上一轮修复就是这样失效的）。
   现在全站样式统一为 SCSS，嵌套会被 sass 拍平成顶层 —— 但仍保持扁平写法：
   一来与历史结论一致，二来改回纯 CSS 时不会又踩一次。 */
.ping-tabs :deep(.el-tabs__content) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  overflow: auto;
}

.ping-tabs :deep(.el-tab-pane) {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
  padding-bottom: 16px;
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

.host {
  flex: 1;
  min-width: 200px;
}

.opt {
  width: 100px;
}

/* 输出框：吃掉 tab 剩余高度（模板里已去掉 :rows） */
.output {
  margin-top: 12px;
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 0;
}

.output :deep(textarea) {
  flex: 1;
  min-height: 0;
  height: 100%;
  resize: none;
  font-family: Consolas, monospace;
}
</style>
