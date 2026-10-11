<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref } from 'vue'
import { ElMessage } from 'element-plus'
import { VideoCamera } from '@element-plus/icons-vue'

import { HostCallError, hostApi, isDomainAvailable } from '@/api/host'
import {
  HostMessageNames,
  type RecorderAudioDevicePayload,
  type RecorderCameraPayload,
  type RecorderDefaultsPayload,
  type RecorderDevicesPayload,
  type RecorderDonePayload,
  type RecorderStatePayload,
} from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import type { RecorderPhaseName } from '@/types/host'

/**
 * 屏幕录制（录屏）
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Mediaing/RecorderPage`（xaml 120 行）+ 配套的
 * `RecorderWindow`（每屏一个选区覆盖层）+ `Controls/RecorderTools`（悬浮工具条）
 * + `Helpers/RecorderExtension`（多屏铺开）+ `Models/RecorderModel`（25 项配置）。
 *
 * 🔴 **链路分工**：屏幕捕获、多屏置顶覆盖层、选区拖拽、H264/MP4 编码**全部在宿主**
 * （`Services/Recorder`，引擎是 ScreenRecorderLib → Windows Media Foundation）。
 * 浏览器碰不到屏幕、也做不到"盖在所有程序之上"，产物又是本地 mp4。
 * 本页只做三件事 —— 配置 25 项参数、发起会话、把成品显示出来。
 *
 * 🔴 **本页不画选区**：选区覆盖层是原生窗口（每屏一个，会盖住所有程序），故不归 Vue。
 * 这符合"外壳归原生、内容归 Vue"的分界（同 GIF 录制 §6.55 / 截图 §6.61）。
 *
 * 与旧实现的差异（均登记在 README §6.65）：
 *   · 设备枚举改成**按需调用**（旧版在 VM 构造器里同步枚举，无声卡的机器页面直接打不开）；
 *   · 默认保存路径仍是 `%TEMP%\ScreenRecorder\yyyyMMddHHmmss.mp4`，但页面可改目录；
 *   · 会话是**应用级**的：页面卸载/切走不影响录制（旧版状态挂在窗口上，关窗即丢）；
 *   · 工具条做了贴边翻转（旧版固定"选区右下角"，贴着屏幕下边缘框选时按钮会被推出可视区）。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

/**
 * 表单模型。
 *
 * 🔴 与 `RecorderStartOptions` 的区别：那边字段**全可选**（桥接契约允许多传少传），
 * 这边**必填** —— 页面自己保证每一项都有值，这样模板里的 `v-model` 与数值比较
 * 不用到处写 `?? 0`（也避免 `possibly undefined` 的连锁告警）。
 */
interface RecorderForm {
  saveFilePath: string
  logFilePath: string
  audioInputDevice: string | undefined
  audioOutputDevice: string | undefined
  isFragmentedMp4Enabled: boolean
  framerate: number
  isFixedFramerate: boolean
  isOutScreen1080P: boolean
  bitrate: number
  isAudioEnabled: boolean
  isInputDeviceEnabled: boolean
  isOutputDeviceEnabled: boolean
  isMouseClicksDetected: boolean
  isLogEnabled: boolean
  isCaptureCam: boolean
  anchorPoint: number
  mouseLeftClickDetectionColor: string
  mouseRightClickDetectionColor: string
  inputVolume: number
  outputVolume: number
}

/** 25 项配置 —— 初值在 `onMounted` 由宿主下发的 `defaults` 覆盖。 */
const config = reactive<RecorderForm>({
  saveFilePath: '',
  logFilePath: './data/log/recorder.log',
  audioInputDevice: undefined,
  audioOutputDevice: undefined,
  isFragmentedMp4Enabled: false,
  framerate: 60,
  isFixedFramerate: false,
  isOutScreen1080P: false,
  bitrate: 5000,
  isAudioEnabled: true,
  isInputDeviceEnabled: false,
  isOutputDeviceEnabled: true,
  isMouseClicksDetected: true,
  isLogEnabled: false,
  isCaptureCam: false,
  anchorPoint: 0,
  mouseLeftClickDetectionColor: '#FFFFFF00',
  mouseRightClickDetectionColor: '#FFFFFF00',
  inputVolume: 1,
  outputVolume: 1,
})

/** 设备清单（宿主下发） */
const audioInputDevices = ref<RecorderAudioDevicePayload[]>([])
const audioOutputDevices = ref<RecorderAudioDevicePayload[]>([])
const cameras = ref<RecorderCameraPayload[]>([])

/** 初始是否已经在录（页面重挂时对齐） */
const devicesLoaded = ref(false)

/** 宿主下发的会话状态 */
const phase = ref<RecorderPhaseName>('idle')
const elapsedSeconds = ref(0)
const regionWidth = ref(0)
const regionHeight = ref(0)
const displayIndex = ref(-1)

/** 最近一次的收尾结果 */
const result = ref<RecorderDonePayload | null>(null)

/** 单次发起请求在飞（防连点） */
const startPending = ref(false)

/** 帧率 / 比特率的可调范围（与宿主侧校验一致，见 NativeBridge.Recorder.cs） */
const FRAMERATE_MIN = 1
const FRAMERATE_MAX = 240
const BITRATE_MIN = 100
const BITRATE_MAX = 200000

/** 会话是否还没收尾 */
const sessionActive = computed(() =>
  ['selecting', 'starting', 'recording', 'paused', 'stopping'].includes(phase.value),
)

/** 是否正在录（暂停/恢复/完成才有意义） */
const recording = computed(() => phase.value === 'recording')
const paused = computed(() => phase.value === 'paused')

/** 是否已开录（工具条上的"完成"是否可用） */
const started = computed(() => recording.value || paused.value)

const phaseText = computed(() => {
  switch (phase.value) {
    case 'selecting':
      return '等待框选区域'
    case 'starting':
      return '正在启动'
    case 'recording':
      return '录制中'
    case 'paused':
      return '已暂停'
    case 'stopping':
      return '正在保存'
    case 'stopped':
      return '已结束'
    default:
      return '空闲'
  }
})

const phaseTagType = computed(() => {
  switch (phase.value) {
    case 'recording':
      return 'danger'
    case 'paused':
      return 'warning'
    case 'selecting':
    case 'starting':
      return 'primary'
    case 'stopping':
      return 'info'
    default:
      return 'info'
  }
})

const timerText = computed(() => {
  const total = Math.max(0, Math.floor(elapsedSeconds.value))
  const minutes = String(Math.floor(total / 60)).padStart(2, '0')
  const seconds = String(total % 60).padStart(2, '0')
  return `${minutes}:${seconds}`
})

const regionText = computed(() =>
  regionWidth.value > 0 ? `${regionWidth.value} × ${regionHeight.value}` : '—',
)

const displayText = computed(() => (displayIndex.value >= 0 ? `显示器 ${displayIndex.value + 1}` : '—'))

const saveFileName = computed(() => {
  const path = config.saveFilePath || ''
  const idx = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'))
  return idx >= 0 ? path.slice(idx + 1) : path
})

const saveDirectory = computed(() => {
  const path = config.saveFilePath || ''
  const idx = Math.max(path.lastIndexOf('\\'), path.lastIndexOf('/'))
  return idx > 0 ? path.slice(0, idx) : path
})

/** `#AARRGGBB` 转 CSS 的 `#RRGGBB`（Element Plus 的 ColorPicker 不支持 alpha） */
function toCssColor(argb: string | undefined): string {
  if (!argb) return '#ffff00'
  const value = argb.replace('#', '')
  return value.length === 8 ? `#${value.slice(2)}` : `#${value}`
}

/** CSS 的 `#RRGGBB` 转回 `#AARRGGBB`（保留旧版默认的 FF alpha） */
function fromCssColor(css: string): string {
  const value = (css || '').replace('#', '')
  return value.length === 6 ? `#FF${value.toUpperCase()}` : `#FFFFFF00`
}

function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message
  return cause instanceof Error ? cause.message : String(cause)
}

/**
 * 把宿主下发的 defaults 灌进表单。
 *
 * 🔴 只覆盖**表单里有对应控件**的项：其余（`logFilePath` 等）由 `RecorderStartOptions`
 * 的初值兜住，避免宿主某天少回一个键就把表单刷成 undefined。
 */
function applyDefaults(defaults: RecorderDefaultsPayload): void {
  config.saveFilePath = defaults.saveFilePath ?? ''
  config.logFilePath = defaults.logFilePath ?? config.logFilePath
  config.framerate = defaults.framerate ?? config.framerate
  config.bitrate = defaults.bitrate ?? config.bitrate
  config.isFragmentedMp4Enabled = defaults.isFragmentedMp4Enabled
  config.isFixedFramerate = defaults.isFixedFramerate
  config.isOutScreen1080P = defaults.isOutScreen1080P
  config.isAudioEnabled = defaults.isAudioEnabled
  config.isInputDeviceEnabled = defaults.isInputDeviceEnabled
  config.isOutputDeviceEnabled = defaults.isOutputDeviceEnabled
  config.isMouseClicksDetected = defaults.isMouseClicksDetected
  config.isLogEnabled = defaults.isLogEnabled
  config.isCaptureCam = defaults.isCaptureCam
  config.anchorPoint = defaults.anchorPoint ?? 0
  config.mouseLeftClickDetectionColor = defaults.mouseLeftClickDetectionColor ?? '#FFFFFF00'
  config.mouseRightClickDetectionColor = defaults.mouseRightClickDetectionColor ?? '#FFFFFF00'
  config.inputVolume = defaults.inputVolume ?? 1
  config.outputVolume = defaults.outputVolume ?? 1
}

function applyDevices(payload: RecorderDevicesPayload): void {
  applyDefaults(payload.defaults)
  audioInputDevices.value = payload.audioInputDevices ?? []
  audioOutputDevices.value = payload.audioOutputDevices ?? []
  cameras.value = payload.cameras ?? []
  config.audioInputDevice = payload.defaultAudioInputDevice ?? undefined
  config.audioOutputDevice = payload.defaultAudioOutputDevice ?? undefined
  devicesLoaded.value = true
}

// ----------------------------------------------------------------------------
// 宿主消息
// ----------------------------------------------------------------------------

function applyState(payload: RecorderStatePayload): void {
  phase.value = payload.phase
  elapsedSeconds.value = payload.elapsedSeconds
  regionWidth.value = payload.regionWidth
  regionHeight.value = payload.regionHeight
  displayIndex.value = payload.displayIndex
}

function onDone(payload: RecorderDonePayload): void {
  result.value = payload
  phase.value = 'stopped'

  if (payload.error) {
    ElMessage.error(`录制失败：${payload.error}`)
    return
  }

  if (payload.canceled || !payload.savedPath) {
    ElMessage.info('已取消录制，未生成文件')
    return
  }

  ElMessage.success(`录制完成：${payload.savedPath}`)
}

// ----------------------------------------------------------------------------
// 动作
// ----------------------------------------------------------------------------

async function onStart(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('当前环境没有宿主桥接，录屏不可用')
    return
  }

  if (!config.saveFilePath) {
    ElMessage.warning('请先选择保存文件路径')
    return
  }

  if (config.framerate < FRAMERATE_MIN || config.framerate > FRAMERATE_MAX) {
    ElMessage.warning(`帧率需在 ${FRAMERATE_MIN}–${FRAMERATE_MAX} 之间`)
    return
  }

  if (config.bitrate < BITRATE_MIN || config.bitrate > BITRATE_MAX) {
    ElMessage.warning(`比特率需在 ${BITRATE_MIN}–${BITRATE_MAX} kbps 之间`)
    return
  }

  startPending.value = true
  result.value = null
  elapsedSeconds.value = 0
  regionWidth.value = 0
  regionHeight.value = 0
  displayIndex.value = -1

  try {
    await hostApi.recorder.start({ ...config })
    phase.value = 'selecting'
  } catch (cause) {
    ElMessage.error(describeError(cause))
  } finally {
    startPending.value = false
  }
}

async function onControl(action: 'pause' | 'resume' | 'stop'): Promise<void> {
  try {
    await hostApi.recorder.control(action)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onCancel(): Promise<void> {
  try {
    await hostApi.recorder.cancel()
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onPickDirectory(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({ title: '选择录屏保存目录' })
    if (picked.canceled || !picked.path) return

    // 只换目录、保留文件名（与旧版 OnButtonClick 一致）
    const fileName = saveFileName.value || `${timestampName()}.mp4`
    config.saveFilePath = `${picked.path}\\${fileName}`
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

function timestampName(): string {
  const now = new Date()
  const pad = (n: number) => String(n).padStart(2, '0')
  return (
    `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}` +
    `${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`
  )
}

async function onOpenFile(): Promise<void> {
  if (!result.value?.savedPath) return
  try {
    await hostApi.native.openPath(result.value.savedPath)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onOpenLocation(): Promise<void> {
  if (!result.value?.savedPath) return
  try {
    await hostApi.native.revealInExplorer(result.value.savedPath)
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

async function onCopyPath(): Promise<void> {
  if (!result.value?.savedPath) return
  try {
    await hostApi.native.copyText(result.value.savedPath)
    ElMessage.success('路径已复制到剪贴板')
  } catch (cause) {
    ElMessage.error(describeError(cause))
  }
}

// ----------------------------------------------------------------------------
// 生命周期
// ----------------------------------------------------------------------------

const disposers: Array<() => void> = []

onMounted(async () => {
  disposers.push(
    onHostEvent<RecorderStatePayload>(HostMessageNames.RecorderState, applyState),
  )
  disposers.push(
    onHostEvent<RecorderDonePayload>(HostMessageNames.RecorderDone, onDone),
  )

  if (!nativeBridgeAvailable) return

  try {
    applyDevices(await hostApi.recorder.devices())
  } catch (cause) {
    ElMessage.error(`读取录制设备失败：${describeError(cause)}`)
  }

  try {
    // 页面重挂时对齐：过程通知是"尽力而为"的，挂载前的推送已经丢了
    applyState(await hostApi.recorder.state())
  } catch {
    // 会话查询失败不影响本页可用性，静默按 idle 处理
  }
})

onUnmounted(() => {
  for (const dispose of disposers) dispose()

  // ⚠️ 与 GIF 不同：这里**不**在卸载时取消会话 —— 录屏可能正在进行（用户去别的窗口制造画面），
  //    取消会白白丢掉已录内容。终态照样经 `recorder.done` 推给（可能已重挂的）页面。
  //    要取消请显式点「取消录制」或在覆盖层上按 Esc。
})
</script>

<template>
  <div class="recorder">
    <el-card shadow="never" class="settings">
      <template #header>
        <div class="card-header">
          <span>录屏设置</span>
          <el-tag :type="phaseTagType" size="small" effect="dark">{{ phaseText }}</el-tag>
        </div>
      </template>

      <el-scrollbar class="settings-body">
        <div class="field">
          <div class="field-label">保存文件</div>
          <el-input :model-value="saveDirectory || '（临时目录）'" readonly>
            <template #append>
              <el-button :disabled="sessionActive" @click="onPickDirectory">选择</el-button>
            </template>
          </el-input>
          <div class="muted">文件名：{{ saveFileName || '—' }}</div>
        </div>

        <div class="field-row">
          <div class="field grow">
            <div class="field-label">视频帧率（{{ FRAMERATE_MIN }}–{{ FRAMERATE_MAX }}）</div>
            <el-input-number
              v-model="config.framerate"
              :min="FRAMERATE_MIN"
              :max="FRAMERATE_MAX"
              :step="5"
              :disabled="sessionActive"
              controls-position="right"
              class="fill"
            />
          </div>
          <div class="field grow">
            <div class="field-label">视频比特率（kbps）</div>
            <el-input-number
              v-model="config.bitrate"
              :min="BITRATE_MIN"
              :max="BITRATE_MAX"
              :step="500"
              :disabled="sessionActive"
              controls-position="right"
              class="fill"
            />
          </div>
        </div>

        <div class="field">
          <div class="field-label">音频输入设备（麦克风）</div>
          <el-select
            v-model="config.audioInputDevice"
            :disabled="sessionActive"
            clearable
            placeholder="不使用输入设备"
            class="fill"
          >
            <el-option
              v-for="device in audioInputDevices"
              :key="device.deviceName"
              :label="device.friendlyName"
              :value="device.deviceName"
            />
          </el-select>
        </div>

        <div class="field">
          <div class="field-label">音频输出设备（扬声器）</div>
          <el-select
            v-model="config.audioOutputDevice"
            :disabled="sessionActive"
            clearable
            placeholder="不使用输出设备"
            class="fill"
          >
            <el-option
              v-for="device in audioOutputDevices"
              :key="device.deviceName"
              :label="device.friendlyName"
              :value="device.deviceName"
            />
          </el-select>
        </div>

        <el-divider content-position="left">音频</el-divider>

        <div class="check-grid">
          <el-checkbox v-model="config.isAudioEnabled" :disabled="sessionActive">录制音频</el-checkbox>
          <el-checkbox v-model="config.isInputDeviceEnabled" :disabled="sessionActive">
            启用音频输入设备
          </el-checkbox>
          <el-checkbox v-model="config.isOutputDeviceEnabled" :disabled="sessionActive">
            启用音频输出设备
          </el-checkbox>
        </div>

        <div class="field-row">
          <div class="field grow">
            <div class="field-label">输入音量</div>
            <el-slider
              v-model="config.inputVolume"
              :min="0"
              :max="1"
              :step="0.05"
              :disabled="sessionActive || !config.isInputDeviceEnabled"
            />
          </div>
          <div class="field grow">
            <div class="field-label">输出音量</div>
            <el-slider
              v-model="config.outputVolume"
              :min="0"
              :max="1"
              :step="0.05"
              :disabled="sessionActive || !config.isOutputDeviceEnabled"
            />
          </div>
        </div>

        <el-divider content-position="left">视频</el-divider>

        <div class="check-grid">
          <el-checkbox v-model="config.isFragmentedMp4Enabled" :disabled="sessionActive">
            启用分段 MP4 格式
          </el-checkbox>
          <el-checkbox v-model="config.isFixedFramerate" :disabled="sessionActive">使用固定帧率</el-checkbox>
          <el-checkbox v-model="config.isOutScreen1080P" :disabled="sessionActive">
            设置为 1080P 分辨率
          </el-checkbox>
          <el-checkbox v-model="config.isCaptureCam" :disabled="sessionActive || cameras.length === 0">
            启用摄像头捕获
          </el-checkbox>
          <el-checkbox v-model="config.isMouseClicksDetected" :disabled="sessionActive">
            检测鼠标点击
          </el-checkbox>
          <el-checkbox v-model="config.isLogEnabled" :disabled="sessionActive">启用日志记录</el-checkbox>
        </div>

        <template v-if="config.isCaptureCam">
          <el-alert
            v-if="cameras.length === 0"
            type="warning"
            :closable="false"
            show-icon
            class="inline-alert"
            title="未检测到摄像头，将忽略此项"
          />
          <div v-else class="muted inline-alert">
            将使用第一台摄像头：{{ cameras[0]?.friendlyName }}
          </div>
        </template>

        <template v-if="config.isMouseClicksDetected">
          <div class="field-row">
            <div class="field grow">
              <div class="field-label">左键点击颜色</div>
              <el-color-picker
                :model-value="toCssColor(config.mouseLeftClickDetectionColor)"
                :disabled="sessionActive"
                @update:model-value="
                  (value: string | null) =>
                    (config.mouseLeftClickDetectionColor = fromCssColor(value ?? '#ffff00'))
                "
              />
            </div>
            <div class="field grow">
              <div class="field-label">右键点击颜色</div>
              <el-color-picker
                :model-value="toCssColor(config.mouseRightClickDetectionColor)"
                :disabled="sessionActive"
                @update:model-value="
                  (value: string | null) =>
                    (config.mouseRightClickDetectionColor = fromCssColor(value ?? '#ffff00'))
                "
              />
            </div>
            <div class="field grow">
              <div class="field-label">锚点设置</div>
              <el-input-number
                v-model="config.anchorPoint"
                :min="0"
                :max="100"
                :disabled="sessionActive"
                controls-position="right"
                class="fill"
              />
            </div>
          </div>
        </template>

        <div class="actions">
          <el-button
            type="primary"
            :loading="startPending"
            :disabled="sessionActive || !nativeBridgeAvailable"
            @click="onStart"
          >
            开始录制
          </el-button>
          <el-button v-if="recording" @click="onControl('pause')">暂停</el-button>
          <el-button v-if="paused" @click="onControl('resume')">继续</el-button>
          <el-button v-if="started" type="success" @click="onControl('stop')">完成</el-button>
          <el-button v-if="sessionActive" type="danger" plain @click="onCancel">取消录制</el-button>
        </div>

        <el-descriptions :column="2" border size="small" class="stats">
          <el-descriptions-item label="计时">{{ timerText }}</el-descriptions-item>
          <el-descriptions-item label="状态">{{ phaseText }}</el-descriptions-item>
          <el-descriptions-item label="录制区域">{{ regionText }}</el-descriptions-item>
          <el-descriptions-item label="目标显示器">{{ displayText }}</el-descriptions-item>
        </el-descriptions>

        <el-alert v-if="phase === 'selecting'" type="primary" :closable="false" show-icon class="hint">
          <template #title>请在屏幕上的覆盖层里框选录制区域</template>
          把光标停在某个窗口上可直接框住它；框好后点控制条上的「开始」。按 Esc 或点右键取消。
        </el-alert>

        <el-alert v-else-if="recording || paused" type="warning" :closable="false" show-icon class="hint">
          <template #title>录制进行中</template>
          控制条上可暂停 / 继续；点「完成」结束并保存 MP4。录制期间你可以正常操作其他窗口，
          覆盖层与控制条都不会被录进画面。
        </el-alert>

        <el-alert v-else-if="phase === 'stopping'" type="info" :closable="false" show-icon class="hint">
          <template #title>正在保存</template>
          引擎正在把缓冲写入 MP4，稍候片刻。
        </el-alert>

        <el-alert v-else type="info" :closable="false" show-icon class="hint">
          <template #title>关于屏幕录制</template>
          开始后宿主会先把本窗口最小化，再在**每个显示器**上铺一层选区覆盖层。
          成品是 H264 编码的 MP4，默认落在系统临时目录
          <code>%TEMP%\ScreenRecorder\</code>（可在上方改目录）。
        </el-alert>
      </el-scrollbar>
    </el-card>

    <el-card shadow="never" class="preview">
      <template #header>
        <div class="card-header">
          <span>录制结果</span>
          <div v-if="result && !result.canceled && result.savedPath" class="header-actions">
            <el-button link type="primary" @click="onOpenFile">播放</el-button>
            <el-button link type="primary" @click="onOpenLocation">所在文件夹</el-button>
            <el-button link type="primary" @click="onCopyPath">复制路径</el-button>
          </div>
        </div>
      </template>

      <div class="preview-body">
        <el-empty v-if="!result" description="还没有录制成品">
          <template #description>
            <p>还没有录制成品</p>
            <p class="muted">左侧选好参数后点「开始录制」，框选一块区域即可。</p>
          </template>
        </el-empty>

        <el-empty v-else-if="result.canceled" :description="result.error || '本次录制已取消'" />

        <el-result v-else-if="result.error" icon="error" title="录制失败" :sub-title="result.error" />

        <template v-else>
          <div class="video-stage">
            <el-icon class="done-icon" :size="56"><VideoCamera /></el-icon>
            <p class="done-title">录制已保存</p>
            <p class="muted">
              录屏成品是完整 MP4，体积可能很大，不在页面内联预览（避免把整个文件读进内存）。
              点上方「播放」用系统播放器打开。
            </p>
            <el-button type="primary" @click="onOpenFile">用系统播放器打开</el-button>
          </div>

          <el-descriptions :column="1" border size="small" class="result-meta">
            <el-descriptions-item label="保存位置">
              <span class="path" :title="result.savedPath">{{ result.savedPath }}</span>
            </el-descriptions-item>
            <el-descriptions-item label="录制区域">
              {{ result.region.width }} × {{ result.region.height }}（显示器 {{ result.displayIndex + 1 }}）
            </el-descriptions-item>
          </el-descriptions>
        </template>
      </div>
    </el-card>
  </div>
</template>

<style scoped>
.recorder {
  display: flex;
  gap: 12px;
  height: 100%;
  align-items: stretch;
}

.settings {
  width: 420px;
  flex: 0 0 420px;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.settings :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  padding: 0;
}

.settings-body {
  height: 100%;
  padding: 16px;
  box-sizing: border-box;
}

.preview {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.preview :deep(.el-card__body) {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.header-actions {
  display: flex;
  gap: 4px;
}

.field {
  margin-bottom: 14px;
}

.field-row {
  display: flex;
  gap: 12px;
  margin-bottom: 14px;
}

.field.grow {
  flex: 1;
  min-width: 0;
  margin-bottom: 0;
}

.field-label {
  margin-bottom: 6px;
  font-size: 13px;
  color: var(--el-text-color-secondary);
}

.fill {
  width: 100%;
}

.check-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 4px 12px;
  margin-bottom: 14px;
}

.actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin: 4px 0 14px;
}

.stats {
  margin-bottom: 12px;
}

.hint,
.inline-alert {
  margin-top: 8px;
}

.preview-body {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.video-stage {
  flex: 1;
  min-height: 160px;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 12px;
  border: 1px dashed var(--el-border-color);
  border-radius: 6px;
  background: var(--el-fill-color-lighter);
}

.done-icon {
  color: var(--el-color-success);
}

.done-title {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
}

.result-meta {
  flex: 0 0 auto;
}

.path {
  word-break: break-all;
}

.muted {
  color: var(--el-text-color-secondary);
  font-size: 12px;
}
</style>
