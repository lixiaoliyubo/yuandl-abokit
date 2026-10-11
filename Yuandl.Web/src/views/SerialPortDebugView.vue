<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { hostApi, isDomainAvailable } from '@/api/host'
import { onHostEvent } from '@/api/bridge'
import {
  HostMessageNames,
  type SerialRxPayload,
  type SerialStatePayload,
} from '@/api/messages'

/**
 * 串口调试
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Debugging/SerialPortPage`（603 行自包含 code-behind，
 * 其 ViewModel 是个**空壳**，逻辑全在 code-behind 里）。
 *
 * 布局与旧版 XAML 一一对应：左列 = 串口参数 / 接收选项 / 发送选项，
 * 右列 = 接收区（跨两行）+ 发送区 + 文件发送行 + 收发计数行。
 *
 * 几处必须记住的旧版事实（详见 README §6.44 差异表）：
 *  1. 「周期(ms)」标签其实按**秒**执行（`TimeSpan.FromSeconds`）—— 单位与标签不符，照留；
 *  2. 「暂停显示」复选框旧版**没接任何处理**（点了没反应），新实现补成真功能；
 *  3. 「计算器」按钮（`Process.Start("calc.exe")`）是开发遗留，未迁（系统工具页已有该快捷方式）；
 *  4. 十六进制切换会对**已有文本**就地重编码，编码器在宿主侧，故走桥接。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

interface SerialForm {
  /** 串口号 */
  port: string
  baudRate: string
  parity: string
  dataBits: string
  stopBits: string
  /** 显示接收时间 */
  rxShowTime: boolean
  /** 暂停显示 */
  rxHex: boolean
  /** 十六进制显示 */
  txHex: boolean
  /** 发送完自动清空 */
  txEndClear: boolean
  /** 自动发送 */
  autoSending: boolean
  /** 自动发送周期（旧版标签写作 ms，实际按秒执行） */
  autoTxTime: string
}

/** 页面状态：宿主回推的 + 纯前端持有的 */
const state = reactive({
  /** 串口是否已打开 */
  open: false,
  /** 旧版按钮文案：打开串口 / 关闭串口 */
  buttonText: '打开串口',
  /** `{PortName},{BaudRate},{Parity},{DataBits},{StopBits}`，未打开时为空串 */
  portText: '',
  ports: [] as string[],
  rxCount: 0,
  txCount: 0,
  paused: false,

  baudRates: ['9600', '19200', '38400', '57600', '115200'],
  parities: ['NONE', 'ODD', 'EVEN', 'MARK', 'SPACE'],
  dataBitsOptions: ['5', '6', '7', '8'],
  stopBitsOptions: ['1', '2'],

  form: {
    port: '',
    baudRate: '9600',
    parity: 'NONE',
    dataBits: '8',
    stopBits: '1',
    rxShowTime: false,
    rxHex: false,
    txHex: false,
    txEndClear: false,
    autoSending: false,
    autoTxTime: '500',
  } as SerialForm,
})

/** 接收区文本（镜像宿主侧缓冲） */
const rxText = ref('')
/** 发送区文本 */
const txText = ref('')
/** 发送文件路径 */
const filePath = ref('')

const rxBox = ref<HTMLTextAreaElement | null>(null)

const portCount = computed(() => state.ports.length)

/** 自动发送定时器句柄（浏览器定时器，非宿主侧 —— 发送内容住在页面里） */
let autoTimer: number | null = null
let unsubscribers: Array<() => void> = []

/** 统一把宿主失败（`HostCallError`，文案已是旧版「标题：正文」）展示出来 */
function showError(cause: unknown): void {
  ElMessage.error(cause instanceof Error ? cause.message : String(cause))
}

/**
 * 把复选框"退回"到未勾选（复刻旧版 `checkBoxXxx.IsChecked = false`）。
 *
 * ⚠️ 必须**先接受、下一帧再退回**，不能在同一 tick 里直接置 `false`：
 * Element Plus 的复选框点击时会先把结果写进**自己的内部状态**，再通过
 * `update:modelValue` 通知父层。若父层在同一个 tick 里把值原样退回（`false → false`），
 * 组件对 `props.modelValue` 的 `watch` 观察不到变化，内部状态不会复位 ——
 * 结果是**数据已退回、界面仍显示勾选**（实测踩过）。
 */
async function revertCheckbox(assign: (value: boolean) => void): Promise<void> {
  assign(true)
  await nextTick()
  assign(false)
}

function stopAutoSend(): void {
  if (autoTimer !== null) {
    window.clearInterval(autoTimer)
    autoTimer = null
  }
}

/** 接收区贴底（旧版 `richTextBox.ScrollToEnd()` 的对应物） */
async function scrollRxToEnd(): Promise<void> {
  await nextTick()
  if (rxBox.value) {
    rxBox.value.scrollTop = rxBox.value.scrollHeight
  }
}

// ---------------------------------------------------------------------------
// 宿主事件
// ---------------------------------------------------------------------------

onMounted(async () => {
  unsubscribers = [
    onHostEvent<SerialStatePayload>(HostMessageNames.SerialState, (payload) => {
      if (!payload) {
        return
      }
      state.open = payload.open
      state.buttonText = payload.buttonText
      state.portText = payload.portText
      state.ports = payload.ports ?? []
      state.rxCount = payload.rxCount
      state.txCount = payload.txCount
      state.paused = payload.paused
      // 注意：**不**在这里改写 `form.port` —— 否则每次计数变化都会把用户选的串口号顶掉。
      // 旧版只在加载与关闭串口时重置选项（见 closePort）。
    }),
    onHostEvent<SerialRxPayload>(HostMessageNames.SerialRx, (payload) => {
      if (!payload) {
        return
      }
      rxText.value = payload.append ? rxText.value + payload.text : payload.text
      void scrollRxToEnd()
    }),
  ]

  if (!nativeBridgeAvailable) {
    return
  }

  try {
    const options = await hostApi.serial.getOptions()
    state.ports = options.ports
    state.baudRates = options.baudRates
    state.parities = options.parities
    state.dataBitsOptions = options.dataBitsOptions
    state.stopBitsOptions = options.stopBitsOptions

    const current = await hostApi.serial.getState()
    state.open = current.open
    state.buttonText = current.buttonText
    state.portText = current.portText
    state.ports = current.ports ?? []
    state.rxCount = current.rxCount
    state.txCount = current.txCount
    state.paused = current.paused

    // 旧版 `SerialPortCommTool_Loaded`：有串口就选第 0 个，否则 SelectedIndex = -1
    state.form.port = state.ports[0] ?? ''
  } catch (cause) {
    showError(cause)
  }
})

onBeforeUnmount(() => {
  stopAutoSend()
  unsubscribers.forEach((unsubscribe) => unsubscribe())
  unsubscribers = []

  if (nativeBridgeAvailable) {
    // 旧版没有这个动作（SerialPort 会随进程退出才释放），新架构下面板卸载即归还句柄
    void hostApi.serial.reset().catch(() => undefined)
  }
})

// ---------------------------------------------------------------------------
// 开关串口
// ---------------------------------------------------------------------------

async function togglePort(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  try {
    if (!state.open) {
      await hostApi.serial.open(
        state.form.port,
        state.form.baudRate,
        state.form.parity,
        state.form.dataBits,
        state.form.stopBits,
      )
      ElMessage.success(`已打开 ${state.form.port}`)
    } else {
      await hostApi.serial.close()
      stopAutoSend()
      state.form.autoSending = false
      // 转录旧版关闭分支：刷新串口列表并把选择重置为第 0 项（没有则清空）
      state.form.port = state.ports[0] ?? ''
    }
  } catch (cause) {
    showError(cause)
  }
}

// ---------------------------------------------------------------------------
// 发送
// ---------------------------------------------------------------------------

/** 是否禁止编辑发送区 / 周期（旧版自动发送期间会把两者 IsEnabled = false） */
const txLocked = computed(() => state.form.autoSending)

async function doSend(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  if (txText.value.length <= 0) {
    // 旧版：Notification.Error("错误提示", "发送内容不能为空")
    ElMessage.error('错误提示：发送内容不能为空')
    return
  }

  try {
    await hostApi.serial.send(txText.value, state.form.txHex)
    if (state.form.txEndClear) {
      txText.value = ''
    }
  } catch (cause) {
    showError(cause)
  }
}

async function pickFile(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  try {
    const picked = await hostApi.file.pickOpen({
      filter: 'BinFile(*.bin)|*.bin|TextFile(*.txt)|*.txt|All Files(*.*)|*.*',
    })
    if (!picked.canceled && picked.paths.length > 0) {
      filePath.value = picked.paths[0]
    }
  } catch (cause) {
    showError(cause)
  }
}

async function sendFile(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  try {
    await hostApi.serial.sendFile(filePath.value)
  } catch (cause) {
    showError(cause)
  }
}

async function saveRx(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return
  }

  try {
    const picked = await hostApi.file.pickSave({
      filter: 'TextFile(*.txt)|*.txt|All Files(*.*)|*.*',
    })
    if (picked.canceled || !picked.path) {
      return
    }

    await hostApi.serial.saveRx(picked.path)
    ElMessage.success(`已保存到 ${picked.path}`)
  } catch (cause) {
    showError(cause)
  }
}

async function clearRx(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }

  try {
    await hostApi.serial.clearRx()
  } catch (cause) {
    showError(cause)
  }
}

async function clearCounters(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return
  }

  try {
    await hostApi.serial.clearCounters()
  } catch (cause) {
    showError(cause)
  }
}

// ---------------------------------------------------------------------------
// 选项
// ---------------------------------------------------------------------------

async function onRxShowTimeChange(checked: boolean): Promise<void> {
  state.form.rxShowTime = checked

  if (!nativeBridgeAvailable) {
    return
  }

  try {
    await hostApi.serial.setRxShowTime(checked)
  } catch (cause) {
    showError(cause)
  }
}

async function onRxHexChange(checked: boolean): Promise<void> {
  state.form.rxHex = checked

  if (!nativeBridgeAvailable) {
    return
  }

  try {
    // 宿主会对**已有显示缓冲**就地重编码，并回推整体替换
    await hostApi.serial.setRxHex(checked)
  } catch (cause) {
    showError(cause)
  }
}

async function onPausedChange(checked: boolean): Promise<void> {
  state.paused = checked

  if (!nativeBridgeAvailable) {
    return
  }

  try {
    await hostApi.serial.setPaused(checked)
  } catch (cause) {
    showError(cause)
  }
}

async function onTxHexChange(checked: boolean): Promise<void> {
  if (!nativeBridgeAvailable) {
    state.form.txHex = checked
    return
  }

  try {
    // 旧版会把发送区已有文本就地转成十六进制 / 转回文本（依赖 .NET 编码器，故走桥接）
    const result = await hostApi.serial.convertText(txText.value, checked)
    txText.value = result.text
    state.form.txHex = checked
  } catch (cause) {
    // 差异：旧版这里未捕获异常（转换非法十六进制会直接中断），新实现回退勾选并提示
    void revertCheckbox((value) => {
      state.form.txHex = value
    })
    showError(cause)
  }
}

function onTxEndClearChange(checked: boolean): void {
  state.form.txEndClear = checked
}

function onAutoSendChange(checked: boolean): void {
  if (!checked) {
    stopAutoSend()
    state.form.autoSending = false
    return
  }

  // 转录旧版 CheckBoxAutoTx_CheckedChanged
  if (!state.open) {
    ElMessage.error('错误提示：端口未打开')
    // 旧版此处 `checkBoxAutoTx.IsChecked = false`（回退勾选），照搬
    void revertCheckbox((value) => {
      state.form.autoSending = value
    })
    return
  }

  const seconds = Number.parseInt(state.form.autoTxTime.trim(), 10)
  if (!Number.isFinite(seconds) || seconds <= 0) {
    // 旧版此处**不回退勾选**（与"端口未打开"分支不同），照留
    ElMessage.error('错误提示：发送周期必须大于 0')
    state.form.autoSending = true
    return
  }

  state.form.autoSending = true
  // 旧版 `TimeSpan.FromSeconds(...)`：标签写 ms，实际单位是秒（差异表有登记）
  autoTimer = window.setInterval(() => {
    void doSend()
  }, seconds * 1000)
}
</script>

<template>
  <div class="serial-page">
    <el-alert
      v-if="!nativeBridgeAvailable"
      class="bridge-warning"
      type="warning"
      :closable="false"
      title="宿主桥接不可用：串口操作需在桌面宿主中运行"
    />

    <div class="layout">
      <!-- 左列：参数 / 接收选项 / 发送选项 -->
      <aside class="side">
        <el-card class="config" shadow="never">
          <template #header>
            <div class="card-header">
              <span>串口参数</span>
              <el-button type="primary" size="small" @click="togglePort">
                {{ state.buttonText }}
              </el-button>
            </div>
          </template>

          <div class="field">
            <span class="label">串口号</span>
            <el-select
              v-model="state.form.port"
              class="port-select"
              :disabled="state.open"
              placeholder="无可用串口"
              size="small"
            >
              <el-option v-for="item in state.ports" :key="item" :label="item" :value="item" />
            </el-select>
          </div>

          <div class="field">
            <span class="label">波特率</span>
            <el-select v-model="state.form.baudRate" class="port-select" :disabled="state.open" size="small">
              <el-option v-for="item in state.baudRates" :key="item" :label="item" :value="item" />
            </el-select>
          </div>

          <div class="field">
            <span class="label">校验位</span>
            <el-select v-model="state.form.parity" class="port-select" :disabled="state.open" size="small">
              <el-option v-for="item in state.parities" :key="item" :label="item" :value="item" />
            </el-select>
          </div>

          <div class="field">
            <span class="label">数据位</span>
            <el-select v-model="state.form.dataBits" class="port-select" :disabled="state.open" size="small">
              <el-option v-for="item in state.dataBitsOptions" :key="item" :label="item" :value="item" />
            </el-select>
          </div>

          <div class="field">
            <span class="label">停止位</span>
            <el-select v-model="state.form.stopBits" class="port-select" :disabled="state.open" size="small">
              <el-option v-for="item in state.stopBitsOptions" :key="item" :label="item" :value="item" />
            </el-select>
          </div>

          <div class="status-text" :title="state.portText">
            {{ state.portText || (portCount ? '' : '本机未检测到串口') }}
          </div>
        </el-card>

        <el-card class="config" shadow="never">
          <template #header><span>接收</span></template>
          <div class="checks">
            <el-checkbox
              :model-value="state.form.rxShowTime"
              @update:model-value="(v: string | number | boolean) => onRxShowTimeChange(Boolean(v))"
            >
              显示接收时间
            </el-checkbox>
            <el-checkbox
              :model-value="state.paused"
              @update:model-value="(v: string | number | boolean) => onPausedChange(Boolean(v))"
            >
              暂停显示
            </el-checkbox>
            <el-checkbox
              :model-value="state.form.rxHex"
              @update:model-value="(v: string | number | boolean) => onRxHexChange(Boolean(v))"
            >
              十六进制显示
            </el-checkbox>
          </div>
          <div class="row">
            <el-button size="small" @click="saveRx">保存数据</el-button>
            <el-button size="small" @click="clearRx">清空数据</el-button>
          </div>
        </el-card>

        <el-card class="config" shadow="never">
          <template #header><span>发送</span></template>
          <div class="checks">
            <el-checkbox
              :model-value="state.form.txHex"
              @update:model-value="(v: string | number | boolean) => onTxHexChange(Boolean(v))"
            >
              十六进制发送
            </el-checkbox>
            <el-checkbox
              :model-value="state.form.txEndClear"
              @update:model-value="(v: string | number | boolean) => onTxEndClearChange(Boolean(v))"
            >
              发送完自动清空
            </el-checkbox>
            <el-checkbox
              :model-value="state.form.autoSending"
              @update:model-value="(v: string | number | boolean) => onAutoSendChange(Boolean(v))"
            >
              自动发送
            </el-checkbox>
          </div>
          <div class="field">
            <span class="label">周期(ms)</span>
            <el-input
              v-model="state.form.autoTxTime"
              class="period-input"
              size="small"
              :disabled="state.form.autoSending"
            />
          </div>
          <p class="tip">旧版此处按「秒」执行（标签写作 ms），已照留其行为。</p>
        </el-card>
      </aside>

      <!-- 右列：接收区 + 发送区 -->
      <section class="main">
        <textarea
          ref="rxBox"
          v-model="rxText"
          class="rx-box"
          readonly
          spellcheck="false"
          placeholder="接收区"
        />

        <div class="tx-area">
          <textarea
            v-model="txText"
            class="tx-box"
            spellcheck="false"
            placeholder="发送区"
            :disabled="txLocked"
          />

          <div class="tx-actions">
            <el-button type="primary" :disabled="txLocked" @click="doSend">手动发送</el-button>
            <el-button type="danger" @click="txText = ''">清除发送</el-button>
          </div>
        </div>

        <div class="file-row">
          <el-button size="small" @click="pickFile">选择文件</el-button>
          <el-input v-model="filePath" class="file-path" size="small" placeholder="待发送文件路径" />
          <el-button type="primary" size="small" @click="sendFile">发送文件</el-button>
        </div>

        <div class="counter-row">
          <span class="label">接收：</span>
          <el-input :model-value="String(state.rxCount)" class="counter" size="small" readonly />
          <span class="label">发送：</span>
          <el-input :model-value="String(state.txCount)" class="counter" size="small" readonly />
          <el-button type="danger" size="small" @click="clearCounters">清空计数</el-button>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped>
.serial-page {
  display: flex;
  flex-direction: column;
  gap: 10px;
  height: 100%;
  min-height: 0;
}

.bridge-warning {
  flex: none;
}

.layout {
  display: flex;
  flex: 1;
  gap: 10px;
  min-height: 0;
}

.side {
  display: flex;
  flex: none;
  flex-direction: column;
  gap: 10px;
  width: 258px;
  overflow-y: auto;
}

.config :deep(.el-card__body) {
  padding: 12px 14px;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.field {
  display: flex;
  align-items: center;
  gap: 8px;
}

.field + .field {
  margin-top: 8px;
}

.label {
  flex: none;
  width: 52px;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}

.port-select {
  flex: 1;
  min-width: 0;
}

.period-input {
  flex: 1;
  min-width: 0;
}

.checks {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin-bottom: 8px;
}

.row {
  display: flex;
  gap: 8px;
}

.tip {
  margin: 6px 0 0;
  color: var(--el-text-color-secondary);
  font-size: 12px;
  line-height: 1.4;
}

.status-text {
  margin-top: 8px;
  overflow: hidden;
  color: var(--el-text-color-secondary);
  font-size: 12px;
  white-space: nowrap;
  text-overflow: ellipsis;
}

.main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
  min-height: 0;
}

.rx-box,
.tx-box {
  box-sizing: border-box;
  width: 100%;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-blank);
  color: var(--el-text-color-primary);
  font-family: Consolas, 'Cascadia Mono', monospace;
  font-size: 13px;
  line-height: 1.55;
  resize: none;
}

.rx-box {
  flex: 1;
  min-height: 160px;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
}

.rx-box:focus,
.tx-box:focus {
  border-color: var(--el-color-primary);
  outline: none;
}

.tx-area {
  display: flex;
  flex: none;
  gap: 10px;
  height: 168px;
}

.tx-box {
  flex: 1;
  min-width: 0;
}

.tx-actions {
  display: flex;
  flex: none;
  flex-direction: column;
  gap: 8px;
  width: 104px;
}

.tx-actions :deep(.el-button) {
  width: 100%;
  margin-left: 0;
}

.tx-actions :deep(.el-button + .el-button) {
  margin-left: 0;
}

.file-row {
  display: flex;
  flex: none;
  align-items: center;
  gap: 8px;
}

.file-path {
  flex: 1;
  min-width: 0;
}

.counter-row {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: flex-end;
  gap: 6px;
}

.counter {
  width: 96px;
}
</style>
