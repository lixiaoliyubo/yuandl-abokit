<script setup lang="ts">

import { computed, onMounted, onUnmounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import { ElMessage } from 'element-plus'
import {
  hostApi,
  isHostAvailable,
  isDomainAvailable,
  onHostEvent,
  postToHost,
} from '@/api/host'
import {
  HostMessageNames,
  type HotkeyPressedPayload,
  type RouteSyncedPayload,
} from '@/api/messages'
import { useAppStore } from '@/stores/app'
import type { FileEntry, GlobalHotkeyInfo } from '@/types/host'
defineOptions({ name: "bridge" });

const app = useAppStore()
const route = useRoute()

const hostAvailable = ref(isHostAvailable())

/** 三个桥接域的可用状态（按域注册后可独立缺失） */
const domainStatus = computed(() => [
  { name: 'shell', ok: isDomainAvailable('shell') },
  { name: 'file', ok: isDomainAvailable('file') },
  { name: 'native', ok: isDomainAvailable('native') },
])

/** 统一执行：成功提示 + 失败兜底，避免每个按钮都写一遍 try/catch */
async function run<T>(label: string, action: () => Promise<T>): Promise<T | undefined> {
  try {
    const result = await action()
    ElMessage.success(`${label} 成功`)
    return result
  } catch (error: unknown) {
    const message = error instanceof Error ? error.message : String(error)
    ElMessage.error(`${label} 失败：${message}`)
    return undefined
  }
}

// ---------------------------------------------------------------------------
// shell 域
// ---------------------------------------------------------------------------

const pingMessage = ref('hello from vue')
const pingReply = ref('')
const pingError = ref('')
const pinging = ref(false)
const elapsedMs = ref<number | null>(null)

async function runPing(): Promise<void> {
  pinging.value = true
  pingReply.value = ''
  pingError.value = ''
  elapsedMs.value = null

  const started = performance.now()
  try {
    const result = await hostApi.shell.ping(pingMessage.value)
    pingReply.value = result.reply
    elapsedMs.value = Math.round(performance.now() - started)
    ElMessage.success('ping 往返成功')
  } catch (error: unknown) {
    pingError.value = error instanceof Error ? error.message : String(error)
    ElMessage.error('ping 失败')
  } finally {
    pinging.value = false
    hostAvailable.value = isHostAvailable()
  }
}

async function refreshHostInfo(): Promise<void> {
  await app.connectHost()
}

// ---------------------------------------------------------------------------
// native 域
// ---------------------------------------------------------------------------

const externalUrl = ref('https://www.workbuddy.cn/docs/workbuddy/Overview')
const clipTextToWrite = ref('来自 Yuandl 前端的剪贴板文本')
const clipTextRead = ref('')

async function openExternal(): Promise<void> {
  const result = await run('打开外部链接', () => hostApi.native.openExternal(externalUrl.value))
  if (result) {
    ElMessage.info(`已交给系统浏览器：${result.url}`)
  }
}

async function writeClipboard(): Promise<void> {
  await run('写入剪贴板', () => hostApi.native.copyText(clipTextToWrite.value))
}

async function readClipboard(): Promise<void> {
  const result = await run('读取剪贴板', () => hostApi.native.readClipboardText())
  if (result) {
    clipTextRead.value = result.text
  }
}

function minimizeWindow(): void {
  void run('最小化', () => hostApi.native.windowAction('minimize'))
}

function toggleMaximizeWindow(): void {
  void run('切换最大化', () => hostApi.native.windowAction('toggleMaximize'))
}

function hideToTray(): void {
  void run('隐藏到托盘', () => hostApi.native.windowAction('hideToTray'))
}

/** 在当前路由上开一个新窗口 —— 验证多窗口下每窗口的桥接是否各自独立 */
async function newWindowSameRoute(): Promise<void> {
  const result = await run('新建窗口', () => hostApi.native.newWindow(route.path))
  if (result) {
    ElMessage.info(`已在新窗口打开 ${result.route}（当前共 ${result.windowCount} 个窗口）`)
  }
}

// ---------------------------------------------------------------------------
// file 域
// ---------------------------------------------------------------------------

const filePath = ref('')
const fileContent = ref('')
const fileEntries = ref<FileEntry[]>([])
const fileInfoJson = ref('')

async function fillSpecialFolder(name: string): Promise<void> {
  const result = await run(`取 ${name}`, () => hostApi.file.getSpecialFolder(name))
  if (result) {
    filePath.value = result.path
  }
}

async function checkExists(): Promise<void> {
  const result = await run('检查路径', () => hostApi.file.exists(filePath.value))
  if (result) {
    ElMessage.info(result.exists ? `存在的${result.isDirectory ? '目录' : '文件'}` : '路径不存在')
  }
}

async function readText(): Promise<void> {
  const result = await run('读取文件', () => hostApi.file.readText(filePath.value))
  if (result) {
    fileContent.value = result.text
    ElMessage.info(`编码 ${result.encoding}，共 ${result.length} 字符`)
  }
}

async function listDirectory(): Promise<void> {
  const result = await run('列出目录', () => hostApi.file.list(filePath.value))
  if (result) {
    fileEntries.value = result.entries
    ElMessage.info(`共 ${result.count} 项`)
  }
}

async function getInfo(): Promise<void> {
  const result = await run('读取详情', () => hostApi.file.getInfo(filePath.value))
  if (result) {
    fileInfoJson.value = JSON.stringify(result, null, 2)
  }
}

async function pickOpen(): Promise<void> {
  const result = await run('选择文件', () =>
    hostApi.file.pickOpen({
      title: '选择一个文件（原生对话框）',
      filter: '文本文件 (*.txt;*.md;*.json)|*.txt;*.md;*.json|所有文件 (*.*)|*.*',
    }),
  )
  if (result && !result.canceled && result.paths.length > 0) {
    filePath.value = result.paths[0]
  }
}

async function pickFolder(): Promise<void> {
  const result = await run('选择文件夹', () =>
    hostApi.file.pickFolder({ title: '选择一个文件夹（原生对话框）' }),
  )
  if (result && !result.canceled && result.path) {
    filePath.value = result.path
  }
}

async function pickSave(): Promise<void> {
  const result = await run('另存为', () =>
    hostApi.file.pickSave({
      title: '另存为（原生对话框）',
      fileName: 'yuandl-sample.txt',
      filter: '文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*',
    }),
  )
  if (result && !result.canceled && result.path) {
    filePath.value = result.path
  }
}

async function writeText(): Promise<void> {
  await run('写入文件', () => hostApi.file.writeText(filePath.value, fileContent.value))
}

/** 字节数人性化 */
function formatSize(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`
  }
  if (bytes < 1024 * 1024) {
    return `${(bytes / 1024).toFixed(1)} KB`
  }
  return `${(bytes / 1024 / 1024).toFixed(2)} MB`
}

// ---------------------------------------------------------------------------
// 全局热键（宿主侧注册 → 命中时经推送通道回传）
// ---------------------------------------------------------------------------

const hotkeys = ref<GlobalHotkeyInfo[]>([])
const hotkeyHitCount = ref(0)
const lastHotkey = ref<HotkeyPressedPayload | null>(null)
const lastHotkeyAt = ref('')

let unsubscribeHotkey: (() => void) | null = null

/** 读取宿主已注册的热键（只读：注册在宿主侧） */
async function loadHotkeys(): Promise<void> {
  try {
    const result = await hostApi.native.getHotkeys()
    hotkeys.value = result.hotkeys
  } catch (error: unknown) {
    console.error('[Yuandl] 读取全局热键失败：', error)
  }
}

// ---------------------------------------------------------------------------
// 事件回推通道
// ---------------------------------------------------------------------------

/**
 * 同一消息名注册**两个**订阅者：用来验证通道是"广播"而非"单播"——
 * 这正是阶段 1 从方法调用式同步升级为消息通道的动机之一。
 */
const subscriberACount = ref(0)
const subscriberBCount = ref(0)
const lastEventPayload = ref('')
const lastEventAt = ref('')

let unsubscribeA: (() => void) | null = null
let unsubscribeB: (() => void) | null = null

/** 主动上报一次路由，触发宿主回推 `route.synced` */
function reportRoute(): void {
  const sent = postToHost(HostMessageNames.RouteChanged, { path: route.path })
  if (!sent) {
    ElMessage.warning('当前不在宿主中，消息未送出')
  }
}

onMounted(() => {
  hostAvailable.value = isHostAvailable()
  if (hostAvailable.value) {
    void runPing()
  }

  unsubscribeA = onHostEvent<RouteSyncedPayload>(HostMessageNames.RouteSynced, (payload) => {
    subscriberACount.value++
    lastEventPayload.value = JSON.stringify(payload)
    lastEventAt.value = new Date().toLocaleTimeString()
  })

  unsubscribeB = onHostEvent<RouteSyncedPayload>(HostMessageNames.RouteSynced, () => {
    subscriberBCount.value++
  })

  // 全局热键是"只有宿主才知道"的事件 —— 只能经推送通道到达前端
  if (isDomainAvailable('native')) {
    void loadHotkeys()
  }

  unsubscribeHotkey = onHostEvent<HotkeyPressedPayload>(
    HostMessageNames.HotkeyPressed,
    (payload) => {
      hotkeyHitCount.value++
      lastHotkey.value = payload
      lastHotkeyAt.value = new Date().toLocaleTimeString()
    },
  )
})

onUnmounted(() => {
  unsubscribeA?.()
  unsubscribeB?.()
  unsubscribeHotkey?.()
})
</script>

<template>
  <div class="bridge">
    <el-alert
      v-if="!hostAvailable"
      type="warning"
      :closable="false"
      show-icon
      title="未检测到宿主对象"
      description="当前很可能是在浏览器中直接打开 dev server。请在 WPF 宿主（WebView2）内运行本页面，才能验证桥接链路。"
    />

    <el-card shadow="never">
      <template #header>
        <span class="card-title">桥接域状态</span>
      </template>
      <div class="domain-row">
        <el-tag
          v-for="domain in domainStatus"
          :key="domain.name"
          :type="domain.ok ? 'success' : 'info'"
          effect="plain"
        >
          {{ domain.name }} {{ domain.ok ? '已注册' : '不可用' }}
        </el-tag>
      </div>
      <p class="hint">
        各域由宿主 <code>AddHostObjectToScript</code> 独立注册，可分别缺失。
      </p>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">ping 往返（桥接最小闭环）</span>
      </template>

      <div class="row">
        <el-input
          v-model="pingMessage"
          placeholder="输入任意文本，宿主将原样回显"
          :disabled="!hostAvailable"
          @keyup.enter="runPing"
        />
        <el-button type="primary" :loading="pinging" :disabled="!hostAvailable" @click="runPing">
          发送 ping
        </el-button>
      </div>

      <el-descriptions v-if="pingReply" :column="1" border class="result">
        <el-descriptions-item label="应答">{{ pingReply }}</el-descriptions-item>
        <el-descriptions-item label="往返耗时">{{ elapsedMs }} ms</el-descriptions-item>
      </el-descriptions>

      <el-alert
        v-if="pingError"
        class="result"
        type="error"
        :closable="false"
        show-icon
        title="调用失败"
        :description="pingError"
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div class="card-header">
          <span class="card-title">宿主与环境信息</span>
          <el-button size="small" :disabled="!hostAvailable" @click="refreshHostInfo">
            刷新
          </el-button>
        </div>
      </template>

      <el-descriptions v-if="app.hostInfo" :column="2" border>
        <el-descriptions-item label="应用">
          {{ app.hostInfo.appName }} v{{ app.hostInfo.version }}
        </el-descriptions-item>
        <el-descriptions-item label="机器名">{{ app.hostInfo.machineName }}</el-descriptions-item>
        <el-descriptions-item label="操作系统">{{ app.hostInfo.osVersion }}</el-descriptions-item>
        <el-descriptions-item label=".NET 运行时">
          {{ app.hostInfo.dotnetVersion }}
        </el-descriptions-item>
        <el-descriptions-item label="WebView2 运行时">
          {{ app.hostInfo.webView2Version }}
        </el-descriptions-item>
        <el-descriptions-item label="管理员身份">
          <el-tag :type="app.hostInfo.isElevated ? 'warning' : 'info'" size="small">
            {{ app.hostInfo.isElevated ? '是' : '否' }}
          </el-tag>
        </el-descriptions-item>
        <el-descriptions-item label="UserDataFolder" :span="2">
          <span class="mono">{{ app.hostInfo.userDataFolder }}</span>
        </el-descriptions-item>
        <el-descriptions-item label="宿主启动时间" :span="2">
          {{ app.hostInfo.startedAt }}
        </el-descriptions-item>
      </el-descriptions>

      <el-empty v-else description="暂无宿主信息（未握手或不在宿主中）" :image-size="80" />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">native 域 · 进程级能力</span>
      </template>

      <el-divider content-position="left">系统剪贴板</el-divider>
      <div class="row">
        <el-input v-model="clipTextToWrite" placeholder="要写入剪贴板的文本" />
        <el-button :disabled="!hostAvailable" @click="writeClipboard">写入</el-button>
        <el-button :disabled="!hostAvailable" @click="readClipboard">读取</el-button>
      </div>
      <el-input
        v-if="clipTextRead"
        class="result"
        type="textarea"
        :rows="2"
        readonly
        :model-value="clipTextRead"
      />

      <el-divider content-position="left">系统浏览器</el-divider>
      <div class="row">
        <el-input v-model="externalUrl" placeholder="https://…" />
        <el-button :disabled="!hostAvailable" @click="openExternal">打开</el-button>
      </div>

      <el-divider content-position="left">窗口控制</el-divider>
      <div class="row">
        <el-button :disabled="!hostAvailable" @click="minimizeWindow">最小化</el-button>
        <el-button :disabled="!hostAvailable" @click="toggleMaximizeWindow">最大化 / 还原</el-button>
        <el-button :disabled="!hostAvailable" @click="hideToTray">隐藏到托盘</el-button>
        <el-button :disabled="!hostAvailable" @click="newWindowSameRoute">在新窗口打开本页</el-button>
      </div>
      <p class="hint">
        标题栏的关闭按钮同样等价于「隐藏到托盘」—— 工具集是常驻型应用（全局热键唤出），
        真正退出请用<strong>托盘右键菜单</strong>的「退出」。
      </p>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">全局热键（宿主侧注册 → 推送回前端）</span>
      </template>

      <p class="hint">
        全局热键由<strong>宿主</strong>注册 —— 网页无法注册系统级热键（即使在后台也要能响应）。
        按一下下面的组合键，宿主会唤出窗口并把
        <code>{{ HostMessageNames.HotkeyPressed }}</code> 事件推回本页，
        这是「宿主 → 前端」推送通道的典型用途。
      </p>

      <div class="hotkey-row">
        <el-tag v-for="item in hotkeys" :key="item.name" size="large" effect="dark">
          {{ item.display }}
        </el-tag>
        <span v-if="!hotkeys.length" class="hint">
          （未读取到热键 —— 需在宿主内打开本页）
        </span>
      </div>

      <el-descriptions v-if="lastHotkey" :column="2" border class="result">
        <el-descriptions-item label="最近命中">
          <el-tag type="success" size="small">{{ lastHotkey.display }}</el-tag>
        </el-descriptions-item>
        <el-descriptions-item label="用途">{{ lastHotkey.name }}</el-descriptions-item>
        <el-descriptions-item label="累计命中">{{ hotkeyHitCount }} 次</el-descriptions-item>
        <el-descriptions-item label="时间">{{ lastHotkeyAt }}</el-descriptions-item>
      </el-descriptions>

      <el-alert
        v-else
        class="result"
        type="info"
        :closable="false"
        title="尚未收到热键事件"
        :description="`按一下 ${hotkeys[0]?.display ?? 'Ctrl + Alt + Y'} 试试（窗口可先最小化）`"
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">file 域 · 本地文件与原生对话框</span>
      </template>

      <div class="row">
        <el-input v-model="filePath" placeholder="绝对路径，如 C:\\Windows\\win.ini" />
      </div>

      <div class="row wrap">
        <el-button
          v-for="folder in ['desktop', 'documents', 'downloads', 'temp']"
          :key="folder"
          size="small"
          :disabled="!hostAvailable"
          @click="fillSpecialFolder(folder)"
        >
          {{ folder }}
        </el-button>
        <el-button size="small" :disabled="!hostAvailable" @click="pickOpen">打开对话框</el-button>
        <el-button size="small" :disabled="!hostAvailable" @click="pickFolder">选文件夹</el-button>
        <el-button size="small" :disabled="!hostAvailable" @click="pickSave">另存为</el-button>
      </div>

      <div class="row wrap">
        <el-button size="small" :disabled="!hostAvailable" @click="checkExists">检查存在</el-button>
        <el-button size="small" :disabled="!hostAvailable" @click="getInfo">读详情</el-button>
        <el-button size="small" :disabled="!hostAvailable" @click="listDirectory">列目录</el-button>
        <el-button size="small" :disabled="!hostAvailable" @click="readText">读文本</el-button>
      </div>

      <el-input
        v-model="fileContent"
        class="result"
        type="textarea"
        :rows="5"
        placeholder="文件内容 / 待写入内容（可编辑后点「写入文件」）"
      />
      <div class="row">
        <el-button size="small" :disabled="!hostAvailable" @click="writeText">写入文件</el-button>
      </div>

      <el-table v-if="fileEntries.length" :data="fileEntries" size="small" class="result" height="260">
        <el-table-column prop="name" label="名称" show-overflow-tooltip />
        <el-table-column label="类型" width="90">
          <template #default="{ row }">
            <el-tag :type="row.isDirectory ? 'warning' : 'info'" size="small" effect="plain">
              {{ row.isDirectory ? '目录' : '文件' }}
            </el-tag>
          </template>
        </el-table-column>
        <el-table-column label="大小" width="110">
          <template #default="{ row }">
            {{ row.isDirectory ? '—' : formatSize(row.size) }}
          </template>
        </el-table-column>
        <el-table-column prop="lastWriteTime" label="修改时间" width="220" show-overflow-tooltip />
      </el-table>

      <el-input
        v-if="fileInfoJson"
        class="result"
        type="textarea"
        :rows="6"
        readonly
        :model-value="fileInfoJson"
      />
    </el-card>

    <el-card shadow="never">
      <template #header>
        <span class="card-title">事件回推通道（宿主 → 前端）</span>
      </template>

      <p class="hint">
        本页对 <code>{{ HostMessageNames.RouteSynced }}</code> 注册了<strong>两个</strong>订阅者。
        点下面的按钮会上报当前路由，宿主同步原生导航后会回推事件 —— 两个订阅者的计数应同时 +1。
      </p>

      <div class="row">
        <el-button :disabled="!hostAvailable" @click="reportRoute">上报当前路由</el-button>
        <el-tag type="info" effect="plain">订阅者 A：{{ subscriberACount }} 次</el-tag>
        <el-tag type="info" effect="plain">订阅者 B：{{ subscriberBCount }} 次</el-tag>
      </div>

      <el-descriptions v-if="lastEventPayload" :column="1" border class="result">
        <el-descriptions-item label="最近事件">
          <span class="mono">{{ lastEventPayload }}</span>
        </el-descriptions-item>
        <el-descriptions-item label="接收时间">{{ lastEventAt }}</el-descriptions-item>
      </el-descriptions>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.bridge {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.card-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.card-title {
  font-weight: 600;
}

.row {
  display: flex;
  gap: 10px;
  align-items: center;

  & + .row {
    margin-top: 10px;
  }

  .el-input {
    max-width: 480px;
  }
}

.row.wrap {
  flex-wrap: wrap;
}

.domain-row {
  display: flex;
  gap: 8px;
}

.hotkey-row {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  align-items: center;
}

.hint {
  margin: 10px 0 0;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  line-height: 1.7;
}

.result {
  margin-top: 12px;
}

.mono {
  font-family: var(--el-font-family-mono, monospace);
}
</style>
