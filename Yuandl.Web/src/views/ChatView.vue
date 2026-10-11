<script setup lang="ts">
/**
 * AI 助手 —— 迁移自旧工程 `Views/Pages/Management/ChatPage`
 * （XAML 176 行 + cs 18 行 + VM 370 行，需求卡 33 个功能点）。
 * ----------------------------------------------------------------------------
 * 多会话 AI 聊天：左侧 250px 会话列表 + 右侧消息流，支持多平台/模型切换、
 * 流式回复、会话与消息持久化。布局对齐旧页（左定宽 Border + 右自适应）。
 *
 * ## 三段链路各归谁
 * 1. **AI 网络链路整条在宿主**（`hostApi.chat.*`）—— 两个硬理由：API Key 在
 *    `appsettings.json`（绝不能下发进渲染进程，源是 `https://app.yuandl/`），
 *    以及前端 `fetch` 第三方 AI 接口会被同源策略拦死。采样参数
 *    （`max_tokens` / `temperature` / `top_p` / `response_format`）也在宿主统一装配，
 *    属线上协议，放一处则不会前后端漂移。
 * 2. **持久化在前端**（`hostApi.data.*` → 远程库 `ChatSession_Info` / `ChatMessage_Info`）
 *    —— 与书签 / 剪贴板历史同一条路，复用通用表桥接。
 * 3. **界面状态与展示格式在前端**（角色名、对齐、蛇形命名复制）。
 *
 * ## 流式对话的交互形态
 * 与 API 客户端 / 文件搜索同一条约定：先回 `{ taskId }`，增量经
 * `chat.delta` 回推、结束经 `chat.done` 回推（含 `canceled` / `failed` / `errorMessage`）。
 * 「停止」走独立桥接方法 `chat.sendCancel`；**取消后宿主仍会回推一条 `chat.done`**，
 * 前端据此把已流出的部分正文落库 —— 与旧版在 `finally` 里无条件 Insert 一致。
 *
 * ## 等价保留的旧版怪癖（详见 README §6.53）
 * - **复制不是原样复制**：先过 `genSnakeString`（只按空格分词）再写剪贴板；
 * - **`Provider` 被写成模型名**（旧版 `sessionInfo.Provider = request.Model`）；
 * - **一问一答 `sort` 同值**（两次都读当时的 `Messages.Count`）；
 * - **取消/异常的消息角色可能变 `system`**（不是"系统提示词"，是落点）——
 *   但**用户主动「停止」通常不变**：旧版流式循环的条件检查在两次读取之间看到令牌已取消就
 *   直接退出（不抛异常），只有真异常才落 `system`。已用 e2e 两条路径分别取证；
 * - **校验静默**：输入为空 / 未选会话 / 未选模型 → 直接 return，无任何提示；
 * - **无 Coder+Instruct 模型时选中空串**，于是发送被静默拦下。
 */
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ElMessage, ElNotification } from 'element-plus'
import { Loading, Plus, Promotion } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import { HostMessageNames, type ChatDeltaPayload, type ChatDonePayload } from '@/api/messages'
import { onHostEvent } from '@/api/bridge'
import { generateUuid } from '@/utils/uuid'
import {
  CHAT_PLATFORMS,
  DEFAULT_CHAT_PLATFORM,
  chatRoleName,
  genSnakeString,
  isNullOrEmptyLegacy,
  isUserRole,
  pickPreferredModel,
  type ChatPlatform,
} from '@/utils/chat'
import type { ChatMessageDto, ChatSessionDto } from '@/types/host'

/** `native` 域是否可用（流式对话与剪贴板都在宿主） */
const nativeBridgeAvailable = isDomainAvailable('native')

/* -------------------------------------------------------------------------- */
/* 状态                                                                        */
/* -------------------------------------------------------------------------- */

const sessions = ref<ChatSessionDto[]>([])
const selectedSession = ref<ChatSessionDto | null>(null)
const messages = ref<ChatMessageDto[]>([])

/** 平台（旧 VM 字段初始值 `AIPlatformType.GiteeAI`），切换即重载模型列表 */
const platform = ref<ChatPlatform>(DEFAULT_CHAT_PLATFORM)
const models = ref<string[]>([])
const selectedModel = ref('')

const inputMessage = ref('')

const loadingSessions = ref(false)
const loadingMessages = ref(false)
const loadingModels = ref(false)

/** 在飞任务 Id（长度 > 0 即「生成中」—— 旧版用 button.Tag 这一个旗标表达同一件事） */
const activeTaskIds = ref<string[]>([])
const isLoading = computed(() => activeTaskIds.value.length > 0)

/**
 * 在飞任务 → 那条正在累积正文的 AI 消息。
 *
 * 按 `taskId` 配对而不是"一个当前消息"：旧版只有一个 `aiModel` 局部变量，
 * 若在流式期间再次发送就会串台；这里多一层映射即可各写各的。
 * 也用于「切走会话后仍在流式」的场景 —— 消息对象不在列表里了，但落库不受影响。
 */
const pendingSends = new Map<string, ChatMessageDto>()

/** 「停止」针对的任务（= 最近一次发起，对齐旧版单个 `cancellationToken` 字段） */
let latestTaskId: string | null = null

/* -------------------------------------------------------------------------- */
/* 通用小工具                                                                  */
/* -------------------------------------------------------------------------- */

const scrollerRef = ref<HTMLElement | null>(null)
let scrollPending = false

/**
 * 滚到底部（旧 `ScrollToEnd`）。
 *
 * 用 `nextTick` 合并同一批次内的多次请求：流式期间每片增量都会调一次，
 * 旧版同样每片 `Dispatcher.Invoke` 一次，这里只少做几次无意义的重复赋值。
 */
function scrollToEnd(): void {
  if (scrollPending) return
  scrollPending = true
  void nextTick(() => {
    scrollPending = false
    const el = scrollerRef.value
    if (el) el.scrollTop = el.scrollHeight
  })
}

/** 异常 → 展示文本 */
function messageOf(cause: unknown): string {
  return cause instanceof Error ? cause.message : String(cause)
}

/** 审计时间列的排序键（解析不出来按 0，不抛） */
function timeValue(value: string | null | undefined): number {
  const parsed = Date.parse(value ?? '')
  return Number.isNaN(parsed) ? 0 : parsed
}

/** 本地挂钟 `yyyy-MM-dd HH:mm:ss`（旧版会话名的 `DateTime.Now` 格式） */
function localTimestamp(): string {
  return nowLocalIso().replace('T', ' ')
}

/* -------------------------------------------------------------------------- */
/* 数据加载                                                                    */
/* -------------------------------------------------------------------------- */

/** 加载会话列表（旧 `LoadSessions`：`OrderBy(CreateTime, Desc)`） */
async function loadSessions(): Promise<void> {
  loadingSessions.value = true
  try {
    const rows = await hostApi.data.list<ChatSessionDto>(APP_TABLES.chatSession)
    sessions.value = [...rows].sort((a, b) => timeValue(b.createTime) - timeValue(a.createTime))
  } catch (cause: unknown) {
    sessions.value = []
    ElMessage.error(describeDataError(cause, '加载会话列表'))
  } finally {
    loadingSessions.value = false
  }
}

/**
 * 加载某会话的消息（旧 `LoadMessages`：`Where(SessionId).OrderBy(Sort)`）。
 *
 * ⚠️ 旧版只按 `Sort` 排序，而一问一答的 `Sort` 相同 —— SqlSugar 读回时同值行按主键升序，
 * 故这里补一个 `id` 比较，保证顺序稳定且与旧版一致。
 */
async function loadMessages(sessionId: string): Promise<void> {
  loadingMessages.value = true
  try {
    const rows = await hostApi.data.list<ChatMessageDto>(APP_TABLES.chatMessage)
    messages.value = rows
      .filter((row) => row.sessionId === sessionId)
      .sort((a, b) => a.sort - b.sort || a.id - b.id)
    scrollToEnd()
  } catch (cause: unknown) {
    messages.value = []
    ElMessage.error(describeDataError(cause, '加载消息记录'))
  } finally {
    loadingMessages.value = false
  }
}

/**
 * 加载模型列表（旧 `LoadChatAiModels`）。
 *
 * 失败时旧版弹 `Notification.Error("友情提示", "获取模型列表失败：{ErrorMsg}")`
 * —— 原文照搬，只是换成了 Element Plus 的通知组件（标题 + 正文两段式最接近）。
 */
async function loadModels(): Promise<void> {
  models.value = []
  selectedModel.value = ''
  loadingModels.value = true
  try {
    const result = await hostApi.chat.listModels(platform.value)
    models.value = result.models ?? []
    // 旧版优先选「同时含 Coder 与 Instruct」的第一个模型，没有则空串（发送会被静默拦下）
    selectedModel.value = pickPreferredModel(models.value)
  } catch (cause: unknown) {
    ElNotification.error({
      title: '友情提示',
      message: `获取模型列表失败：${messageOf(cause)}`,
      duration: 6000,
    })
  } finally {
    loadingModels.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 会话操作                                                                    */
/* -------------------------------------------------------------------------- */

/** 新建会话（旧 `CreateSessionCommand`） */
async function createSession(): Promise<void> {
  const sessionId = generateUuid(4, false, false)
  const createTime = nowLocalIso()
  const name = `新会话 ${localTimestamp()}`
  // 旧版硬编码这两个值（与当前平台/模型选择无关）
  const provider = 'DeepSeek'
  const model = 'deepseek-chat'
  try {
    const id = await hostApi.data.insert(APP_TABLES.chatSession, {
      name,
      sessionId,
      provider,
      model,
      content: '',
      createTime,
    })
    const session: ChatSessionDto = { id, name, sessionId, provider, model, content: '', createTime }
    sessions.value.unshift(session)
    selectedSession.value = session
    messages.value = []
    scrollToEnd()
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '新建会话'))
  }
}

/** 切换会话（旧 `SelectedSessionChangedCommand`：`SelectedSession == null` 时什么也不做） */
function selectSession(session: ChatSessionDto): void {
  if (selectedSession.value?.id === session.id) return
  selectedSession.value = session
  void loadMessages(session.sessionId)
}

/* -------------------------------------------------------------------------- */
/* 发送与流式接收                                                              */
/* -------------------------------------------------------------------------- */

/**
 * 组装上下文消息（旧 VM:234-253）。
 *
 * 三步与旧版逐条对应，且**顺序不能换**：
 * 1. 只取本会话；
 * 2. `OrderByDescending(Sort).Take(100)` —— 取"最近"的 100 条；
 * 3. 再 `OrderBy(CreateTime)` 升序给模型看。
 *    `Array.prototype.sort` 是稳定排序，故 `createTime` 相同的项仍保持第 2 步的倒序 —— 与 LINQ 一致。
 */
async function buildContext(sessionId: string): Promise<Array<{ role: string; content: string }>> {
  const rows = await hostApi.data.list<ChatMessageDto>(APP_TABLES.chatMessage)
  return rows
    .filter((row) => row.sessionId === sessionId)
    .sort((a, b) => b.sort - a.sort || b.id - a.id)
    .slice(0, 100)
    .sort((a, b) => timeValue(a.createTime) - timeValue(b.createTime))
    .map((row) => ({ role: row.role, content: row.content }))
}

/**
 * 把一条 AI 消息落库（旧 `finally` 里的无条件 `Insertable`）。
 *
 * ⚠️ 旧版此时才把 `CreateTime` 重置为 `DateTime.Now`（不是占位时的时间），这里照搬。
 */
async function persistAiMessage(message: ChatMessageDto): Promise<void> {
  const createTime = nowLocalIso()
  try {
    const id = await hostApi.data.insert(APP_TABLES.chatMessage, {
      sessionId: message.sessionId,
      role: message.role,
      content: message.content,
      sort: message.sort,
      createTime,
    })
    message.id = id
    message.createTime = createTime
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '保存 AI 回复'))
  }
}

/** 发送消息（旧 `SendMessageCommand` 的非取消分支） */
async function sendMessage(): Promise<void> {
  scrollToEnd()

  // 🔴 旧版三条静默校验：输入为空 / 未选会话 / 未选模型 → 直接 return，**无任何提示**
  const session = selectedSession.value
  if (isNullOrEmptyLegacy(inputMessage.value) || !session || isNullOrEmptyLegacy(selectedModel.value)) {
    return
  }

  const sessionId = session.sessionId
  const text = inputMessage.value
  // 🔴 一问一答同值：旧版先建 AI 占位、再建用户消息，两次都读当时的 `Messages.Count`
  const sort = messages.value.length

  // 占位用 `reactive`：切换会话后消息对象可能已不在列表里，但流式仍要写入它、
  // 且回到该会话时视图需跟着更新（裸对象 push 进响应式数组后，本地引用不会自动代理）
  const aiMessage = reactive<ChatMessageDto>({
    id: 0,
    sessionId,
    role: 'assistant',
    content: '',
    sort,
    createTime: nowLocalIso(),
  })

  try {
    // 1) 用户消息入库并上屏
    const userCreateTime = nowLocalIso()
    const userId = await hostApi.data.insert(APP_TABLES.chatMessage, {
      sessionId,
      role: 'user',
      content: text,
      sort,
      createTime: userCreateTime,
    })
    messages.value.push({
      id: userId,
      sessionId,
      role: 'user',
      content: text,
      sort,
      createTime: userCreateTime,
    })

    // 2) 组装上下文
    const context = await buildContext(sessionId)

    // 3) 更新会话（摘要 + 模型；`Provider` 也写模型名 —— 旧 Bug 等价保留）
    await hostApi.data.update(APP_TABLES.chatSession, {
      id: session.id,
      model: selectedModel.value,
      provider: selectedModel.value,
      content: text,
      modifyBy: 'admin',
      modifyTime: nowLocalIso(),
    })
    session.content = text
    session.model = selectedModel.value
    session.provider = selectedModel.value

    // 4) AI 占位上屏 + 清空输入
    messages.value.push(aiMessage)
    inputMessage.value = ''
    scrollToEnd()

    // 5) 起流：立即拿到 taskId，增量/结束经消息通道回来
    const started = await hostApi.chat.sendStart({
      platform: platform.value,
      model: selectedModel.value,
      messages: context,
    })
    latestTaskId = started.taskId
    pendingSends.set(started.taskId, aiMessage)
    activeTaskIds.value = [...activeTaskIds.value, started.taskId]
  } catch (cause: unknown) {
    // 旧版 `catch (Exception ex)`：角色改成 `system`，只写日志、**界面无任何提示**。
    // 新版补一条错误提示 —— 旧版这条路径会把异常吞掉，在"库在远程"的新架构下
    // 静默失败不可接受（README §6.53 已登记）。
    aiMessage.role = 'system'
    console.error('[chat] 发送消息失败', cause)
    ElMessage.error(`发送消息失败：${messageOf(cause)}`)
    // 这条路径**不会有** `chat.done` 回来，故就地收尾（等价旧版 `finally` 的无条件落库）
    await persistAiMessage(aiMessage)
  }
}

/** 「停止」：取消在飞对话（旧版靠再次点击发送按钮触发） */
async function stopStreaming(): Promise<void> {
  const taskId = latestTaskId
  if (!taskId) return
  try {
    await hostApi.chat.sendCancel(taskId)
  } catch (cause: unknown) {
    ElMessage.error(`停止失败：${messageOf(cause)}`)
  }
}

/** 发送按钮：生成中为「停止」，否则为「发送」（旧版同一按钮两副面孔） */
async function onPrimaryAction(): Promise<void> {
  if (isLoading.value) {
    await stopStreaming()
    return
  }
  await sendMessage()
}

/** `chat.delta`：把增量追加到对应的 AI 消息 */
function onChatDelta(payload: ChatDeltaPayload): void {
  const target = pendingSends.get(payload.taskId)
  if (!target) return
  target.content += payload.content
  scrollToEnd()
}

/** `chat.done`：收尾（覆盖正文 / 改角色 / 无条件落库） */
async function onChatDone(payload: ChatDonePayload): Promise<void> {
  const target = pendingSends.get(payload.taskId)
  if (!target) return
  pendingSends.delete(payload.taskId)
  activeTaskIds.value = activeTaskIds.value.filter((id) => id !== payload.taskId)
  if (latestTaskId === payload.taskId) latestTaskId = null

  // 旧版顺序：先把错误原文**整段覆盖**正文（不是追加），再看是否要把角色改成 system。
  // ⚠️ `failed` 只表示"真异常"—— 用户点「停止」正常不会置位（旧版循环条件退出不抛异常）
  if (!isNullOrEmptyLegacy(payload.errorMessage)) target.content = payload.errorMessage
  if (payload.failed) target.role = 'system'

  await persistAiMessage(target)
  scrollToEnd()

  // 旧版取消后不提示（只把按钮复位）；补一条轻提示避免"消息变系统 + 半句话"让人困惑
  if (payload.canceled) ElMessage.info('已停止生成')
}

/* -------------------------------------------------------------------------- */
/* 输入框键盘                                                                  */
/* -------------------------------------------------------------------------- */

/**
 * Enter / Ctrl+Enter 发送，Shift+Enter 换行。
 *
 * 与旧版的三处差异（README §6.53 已登记）：
 * 1. **换行入口**：旧版 `Enter` 与 `Ctrl+Enter` 都绑定发送，等于没有任何换行方式；
 *    这里保留两者发送、把 `Shift+Enter` 让给换行。
 * 2. **生成中不响应发送**：旧版生成时按回车会命中「停止」分支 ——
 *    新输入被丢弃、当前回复被截断，属误触。
 * 3. **输入法保护**：中文输入法用回车确认候选词，`isComposing` 期间一律不发送
 *    （旧的 WPF `KeyBinding` 没有这层保护，中文输入时极易误发）。
 */
function onInputKeydown(event: KeyboardEvent): void {
  if (event.key !== 'Enter') return
  if (event.isComposing || event.keyCode === 229) return
  if (event.shiftKey || event.altKey) return
  event.preventDefault()
  if (isLoading.value) return
  void sendMessage()
}

/* -------------------------------------------------------------------------- */
/* 右键「复制」                                                                */
/* -------------------------------------------------------------------------- */

const contextMenu = ref<{ visible: boolean; x: number; y: number; message: ChatMessageDto | null }>({
  visible: false,
  x: 0,
  y: 0,
  message: null,
})

function openContextMenu(event: MouseEvent, message: ChatMessageDto): void {
  contextMenu.value = { visible: true, x: event.clientX, y: event.clientY, message }
}

function closeContextMenu(): void {
  if (!contextMenu.value.visible) return
  contextMenu.value = { visible: false, x: 0, y: 0, message: null }
}

/**
 * 复制消息（旧 `OnCopyCommand`）。
 *
 * 🔴 **怪癖**：先 `StringHelper.GenSnakeString` 再写剪贴板 —— 不是原样复制。
 * 旧版串行做完这两件事，中间失败就什么都不发生，这里保持同样的先后与静默。
 */
async function copyMessage(message: ChatMessageDto): Promise<void> {
  closeContextMenu()
  if (isNullOrEmptyLegacy(message.content)) return
  try {
    await hostApi.native.copyText(genSnakeString(message.content))
    ElMessage.success('复制成功')
  } catch (cause: unknown) {
    ElMessage.error(`复制失败：${messageOf(cause)}`)
  }
}

function onEscape(event: KeyboardEvent): void {
  if (event.key === 'Escape') closeContextMenu()
}

/* -------------------------------------------------------------------------- */
/* 生命周期                                                                    */
/* -------------------------------------------------------------------------- */

let unsubscribeDelta: (() => void) | null = null
let unsubscribeDone: (() => void) | null = null

/** 平台变更 → 重载模型列表（旧版写在属性 setter 里，这里用 watch 表达同一件事） */
watch(platform, () => {
  void loadModels()
})

onMounted(async () => {
  unsubscribeDelta = onHostEvent<ChatDeltaPayload>(HostMessageNames.ChatDelta, onChatDelta)
  unsubscribeDone = onHostEvent<ChatDonePayload>(HostMessageNames.ChatDone, (payload) => {
    void onChatDone(payload)
  })
  window.addEventListener('keydown', onEscape)

  // 旧版构造顺序：先 `LoadChatAiModels()`，再查会话列表
  await loadModels()
  await loadSessions()
})

onBeforeUnmount(async () => {
  unsubscribeDelta?.()
  unsubscribeDone?.()
  unsubscribeDelta = null
  unsubscribeDone = null
  window.removeEventListener('keydown', onEscape)

  // 🔴 必须调：不取消的话连接会一直读到结束，`chat.delta` 还会推给一个已不存在的消息泡。
  // 此时**不**再落库 —— 旧版 `finally` 会写，但那种写法在"页面已销毁"的新架构下
  // 只会留下一堆半截消息（README §6.53 登记为有意差异）。
  pendingSends.clear()
  if (nativeBridgeAvailable) {
    try {
      await hostApi.chat.reset()
    } catch {
      /* 卸载路径上的失败无需打扰用户 */
    }
  }
})
</script>

<template>
  <div class="chat-page" @click="closeContextMenu" @contextmenu="closeContextMenu">
    <!-- 左侧：会话列表（旧 250px 定宽 Border） -->
    <aside class="session-panel">
      <el-button class="new-session" type="primary" plain :icon="Plus" @click="createSession">
        新建会话
      </el-button>

      <div v-loading="loadingSessions" class="session-list">
        <div
          v-for="s in sessions"
          :key="s.id"
          class="session-item"
          :class="{ 'is-active': s.id === selectedSession?.id }"
          @click="selectSession(s)"
        >
          <div class="session-name">{{ s.name }}</div>
          <div class="session-content">{{ s.content }}</div>
        </div>
        <el-empty
          v-if="!loadingSessions && sessions.length === 0"
          description="暂无会话"
          :image-size="60"
        />
      </div>
    </aside>

    <!-- 右侧：消息流 + 输入区 -->
    <section class="chat-panel">
      <div
        ref="scrollerRef"
        v-loading="loadingMessages"
        class="message-scroll"
        @scroll="closeContextMenu"
      >
        <!-- 会话内的消息顺序只增不改，用下标作 key 足够且能让流式期就地更新 -->
        <div
          v-for="(m, index) in messages"
          :key="index"
          class="message-row"
          :class="{ 'is-mine': isUserRole(m.role) }"
        >
          <el-card
            class="message-card"
            shadow="never"
            @contextmenu.prevent.stop="openContextMenu($event, m)"
          >
            <div class="message-role">{{ chatRoleName(m.role) }}</div>
            <div class="message-content">{{ m.content }}</div>
          </el-card>
        </div>

        <el-empty
          v-if="!loadingMessages && messages.length === 0"
          description="选择或新建会话后开始对话"
          :image-size="80"
        />
      </div>

      <div class="input-area">
        <div class="selectors">
          <!-- 下拉文案就是枚举成员名：`AIPlatformType` 四个成员都没有 `[Description]` -->
          <el-select v-model="platform" class="platform-select">
            <el-option v-for="p in CHAT_PLATFORMS" :key="p" :label="p" :value="p" />
          </el-select>
          <el-select
            v-model="selectedModel"
            class="model-select"
            placeholder="模型"
            :loading="loadingModels"
          >
            <el-option v-for="m in models" :key="m" :label="m" :value="m" />
          </el-select>
        </div>

        <div class="input-row">
          <el-input
            v-model="inputMessage"
            class="message-input"
            type="textarea"
            :rows="4"
            resize="none"
            placeholder="输入消息，Enter 发送，Shift + Enter 换行"
            @keydown="onInputKeydown"
          />
          <div class="send-area">
            <el-icon v-if="isLoading" class="is-loading loading-ring"><Loading /></el-icon>
            <el-button
              class="send-btn"
              type="primary"
              :icon="isLoading ? undefined : Promotion"
              @click="onPrimaryAction"
            >
              {{ isLoading ? '停止' : '发送' }}
            </el-button>
          </div>
        </div>
      </div>
    </section>

    <!-- 消息右键菜单（旧 `ui:Card.ContextMenu`，只有一项） -->
    <teleport to="body">
      <div
        v-if="contextMenu.visible"
        class="ctx-menu"
        :style="{ left: `${contextMenu.x}px`, top: `${contextMenu.y}px` }"
        @click.stop
        @contextmenu.prevent
      >
        <div
          class="ctx-item"
          @click="contextMenu.message && copyMessage(contextMenu.message)"
        >
          复制
        </div>
      </div>
    </teleport>
  </div>
</template>

<style scoped>
.chat-page {
  display: flex;
  height: 100%;
  min-height: 0;
  gap: 10px;
}

/* ---------------------------------- 左栏 ---------------------------------- */

.session-panel {
  display: flex;
  flex-direction: column;
  width: 250px;
  flex: 0 0 250px;
  min-height: 0;
  border: 1px solid var(--el-border-color-light);
  border-radius: 6px;
  background: var(--el-fill-color-blank);
  overflow: hidden;
}

.new-session {
  margin: 10px;
}

.session-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 0 6px 6px;
}

.session-item {
  padding: 8px 10px;
  border-radius: 4px;
  cursor: pointer;
  transition: background 0.12s;
}

.session-item:hover {
  background: var(--el-fill-color-light);
}

.session-item.is-active {
  background: var(--el-color-primary-light-9);
}

.session-name {
  font-weight: 700;
  font-size: 13px;
  color: var(--el-text-color-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* 旧 XAML：`Width="200" TextTrimming="CharacterEllipsis"` */
.session-content {
  margin-top: 5px;
  width: 200px;
  font-size: 12px;
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* ---------------------------------- 右栏 ---------------------------------- */

.chat-panel {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
  gap: 10px;
}

.message-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding-right: 4px;
}

.message-row {
  display: flex;
  justify-content: flex-start;
}

/* 旧 `ChatRoleAlignmentConverter`：user 靠右，其余靠左 */
.message-row.is-mine {
  justify-content: flex-end;
}

.message-card {
  max-width: 78%;
  margin: 5px;
}

.message-card :deep(.el-card__body) {
  padding: 10px;
}

.message-role {
  margin-bottom: 5px;
  font-weight: 700;
  font-size: 13px;
  color: var(--el-text-color-regular);
}

.message-content {
  white-space: pre-wrap;
  word-break: break-word;
  color: var(--el-text-color-primary);
}

/* --------------------------------- 输入区 --------------------------------- */

.input-area {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.selectors {
  display: flex;
  align-items: center;
  gap: 10px;
}

.platform-select {
  width: 150px;
}

/* 旧 XAML：模型下拉 `Width="250"` */
.model-select {
  width: 250px;
}

.input-row {
  display: flex;
  align-items: stretch;
  gap: 10px;
}

.message-input {
  flex: 1;
}

.message-input :deep(.el-textarea__inner) {
  height: 100px;
}

.send-area {
  position: relative;
  display: flex;
  align-items: center;
  gap: 8px;
}

.loading-ring {
  font-size: 20px;
  color: var(--el-color-primary);
}

.send-btn {
  height: 100%;
  min-height: 40px;
}

/* ------------------------------- 右键菜单 ------------------------------- */

.ctx-menu {
  position: fixed;
  z-index: 3000;
  min-width: 120px;
  padding: 4px 0;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-light);
  border-radius: 4px;
  box-shadow: var(--el-box-shadow-light);
  color: var(--el-text-color-primary);
}

.ctx-item {
  padding: 6px 16px;
  font-size: 13px;
  cursor: pointer;
}

.ctx-item:hover {
  background: var(--el-fill-color-light);
}
</style>
