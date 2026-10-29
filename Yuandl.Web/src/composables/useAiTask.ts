/**
 * AI 工具任务的发起 / 订阅 / 取消（方案 §5.2）。
 * ---------------------------------------------------------------------------
 * 5 个 AI 页面共用这一份状态机，页面只负责"输入面板 + 结果渲染"：
 *
 *   idle ──run()──▶ running ──ai.done──▶ idle（raw / elapsed 已落地）
 *                      └────ai.failed──▶ idle（errorCode 已落地）
 *
 * 设计要点：
 *   · **订阅在 setup 期一次挂好**，不随每次点击重挂 —— 宿主可能在上一次的结果还没渲染时
 *     就推下一条，重挂会漏帧；
 *   · **按 taskId 过滤**：页面切走再切回时，旧任务的迟到增量必须丢掉；
 *   · **卸载自动取消**：不取消的话宿主会一直读到流结束，增量全推给一个已销毁的面板；
 *   · **错误只留码 + 原文**，文案交给页面按词条渲染（与 `BridgeResult` 同一约定）。
 */
import { computed, onScopeDispose, ref, watch } from 'vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import {
  HostMessageNames,
  type AiDonePayload,
  type AiFailedPayload,
  type AiStreamPayload,
} from '@/api/messages'
import { formatHostError, onHostEvent } from '@/api/bridge'
import type { AiToolRequest } from '@/types/host'
import {
  CHAT_PLATFORMS,
  DEFAULT_CHAT_PLATFORM,
  pickPreferredModel,
  type ChatPlatform,
} from '@/utils/chat'

/** 平台选择的持久化键（5 个页面共享一份，切页不丢） */
const PLATFORM_KEY = 'yd-ai-platform'

/** 模型选择的持久化键 */
const MODEL_KEY = 'yd-ai-model'

/**
 * 读 localStorage（隐私模式 / 配额满时静默回落）。
 * @param key 键名
 */
function readStored(key: string): string {
  try {
    return localStorage.getItem(key) ?? ''
  } catch {
    return ''
  }
}

/**
 * 写 localStorage（失败静默 —— 选择偏好不值得打断用户）。
 * @param key 键名
 * @param value 值
 */
function writeStored(key: string, value: string): void {
  try {
    localStorage.setItem(key, value)
  } catch {
    /* 忽略：偏好存不下不影响本次使用 */
  }
}

/**
 * 判断字符串是否是已知平台名。
 * @param value 待判定值
 */
function isChatPlatform(value: string): value is ChatPlatform {
  return (CHAT_PLATFORMS as readonly string[]).includes(value)
}

/* ---- 跨页面共享的平台 / 模型选择 ---- */

const platform = ref<ChatPlatform>(
  isChatPlatform(readStored(PLATFORM_KEY)) ? (readStored(PLATFORM_KEY) as ChatPlatform) : DEFAULT_CHAT_PLATFORM,
)
const model = ref<string>(readStored(MODEL_KEY))
const models = ref<string[]>([])
const loadingModels = ref(false)
/** 模型列表拉取失败的原因（空串表示没失败）；页头给一条淡提示，不挡操作 */
const modelError = ref('')

watch(platform, (value) => {
  writeStored(PLATFORM_KEY, value)
  model.value = ''
  void loadModels()
})

watch(model, (value) => {
  writeStored(MODEL_KEY, value)
})

/**
 * 拉取当前平台的模型列表。
 *
 * 失败不清空已有选择（用户手填的模型名可能正好有效）；只记一条提示。
 */
async function loadModels(): Promise<void> {
  if (!isDomainAvailable('native')) return
  loadingModels.value = true
  modelError.value = ''
  try {
    const result = await hostApi.chat.listModels(platform.value)
    models.value = result.models ?? []
    // 用户之前的选择仍在列表里就保留，否则挑一个"写代码最合适"的
    if (!model.value || !models.value.includes(model.value)) {
      model.value = pickPreferredModel(models.value) || models.value[0] || ''
    }
  } catch (error) {
    models.value = []
    modelError.value = formatHostError(error)
  } finally {
    loadingModels.value = false
  }
}

/**
 * 平台 / 模型选择（面板与页面共享同一份状态）。
 *
 * 🔴 模块级单例：5 个页面各调一次拿到的是**同一组 ref**，用户在审查页选的模型，
 * 切到 SQL 页仍是它 —— 这是 5 个同类工具应有的行为。
 */
export function useAiModel() {
  return { platform, model, models, loadingModels, modelError, loadModels }
}

/**
 * 一次 AI 工具调用的状态机。
 *
 * 返回的 `raw` 是**宿主累积的完整正文**（收到 `ai.done` 时覆盖），流式过程中也会逐片追加，
 * 页面可直接拿来边流边显示。
 * @param onSettled 正常收尾（含取消）后的回调，用于把这一轮接进页面自己的对话记录
 */
export function useAiTask(onSettled?: (payload: AiDonePayload) => void) {
  const running = ref(false)
  const raw = ref('')
  const elapsedMs = ref(0)
  const truncated = ref(false)
  const promptChars = ref(0)
  const canceled = ref(false)
  /** 稳定错误码（`ai.notConfigured` 等）；空串表示这一轮没失败 */
  const errorCode = ref('')
  /** 错误详情（上游原文 / 调用异常），只作数据展示 */
  const errorDetail = ref('')

  /** 在飞任务 Id（空串表示没有在飞任务） */
  let taskId = ''

  const hasResult = computed(() => raw.value.trim().length > 0)

  /**
   * 事件是否属于本次任务。
   *
   * 🔴 `taskId === ''` 也要放行：宿主在后台线程里跑，未配置这类失败可能在
   * `AiStart` 的返回值到达渲染进程**之前**就推出来了，此时本地还没记住 taskId。
   * @param incoming 事件里的任务 Id
   */
  function accepts(incoming: string): boolean {
    return running.value && (taskId === '' || incoming === taskId)
  }

  /**
   * 把状态清回空闲（不影响宿主侧任务）。
   * @param keepRaw 是否保留上一轮正文（重试时保留，换输入时清掉）
   */
  function reset(keepRaw = false): void {
    errorCode.value = ''
    errorDetail.value = ''
    elapsedMs.value = 0
    truncated.value = false
    promptChars.value = 0
    canceled.value = false
    if (!keepRaw) raw.value = ''
  }

  const offStream = onHostEvent<AiStreamPayload>(HostMessageNames.AiStream, (payload) => {
    if (!accepts(payload.taskId)) return
    if (taskId === '') taskId = payload.taskId
    raw.value += payload.content
  })

  const offDone = onHostEvent<AiDonePayload>(HostMessageNames.AiDone, (payload) => {
    if (!accepts(payload.taskId)) return
    // 以宿主累积的完整正文为准：任何一帧丢失都不会让结果与宿主不一致
    raw.value = payload.content || raw.value
    elapsedMs.value = payload.elapsedMs
    truncated.value = payload.truncated
    promptChars.value = payload.promptChars
    canceled.value = payload.canceled
    running.value = false
    taskId = ''
    // 收尾回调：页面用它把"追问"接进对话记录（没有追问需求时可以不传）
    onSettled?.(payload)
  })

  const offFailed = onHostEvent<AiFailedPayload>(HostMessageNames.AiFailed, (payload) => {
    if (!accepts(payload.taskId)) return
    errorCode.value = payload.code
    errorDetail.value = payload.detail
    running.value = false
    taskId = ''
  })

  /**
   * 发起一次调用。
   *
   * 只有「请求包都读不出来」会走 catch（那是调用方的 bug）；未配置 / 限流 / 超长
   * 一律由宿主回 `ai.failed`，因此调用方只需看 `errorCode`。
   * @param request 请求包
   */
  async function run(request: AiToolRequest): Promise<void> {
    if (running.value) return
    reset()
    running.value = true
    try {
      const result = await hostApi.ai.start(request)
      // 失败可能在返回值到达前就推出并已把 taskId 记住，故用 ||=
      taskId = taskId || result.taskId
    } catch (error) {
      running.value = false
      errorCode.value = 'ai.invalidPayload'
      errorDetail.value = formatHostError(error)
    }
  }

  /**
   * 停止在飞调用（「停止」按钮）。
   *
   * 宿主仍会回一条 `ai.done`（`canceled: true`），状态由那个回调收尾。
   */
  async function stop(): Promise<void> {
    if (!taskId) return
    try {
      await hostApi.ai.cancel(taskId)
    } catch {
      /* 取消失败不提示：下一次收尾事件仍会到，页面不需要为它加一条报错 */
    }
  }

  onScopeDispose(() => {
    offStream()
    offDone()
    offFailed()
    // 卸载必须取消：否则宿主会把增量继续推给一个已经销毁的面板
    void stop()
  })

  return {
    running,
    raw,
    elapsedMs,
    truncated,
    promptChars,
    canceled,
    errorCode,
    errorDetail,
    hasResult,
    run,
    stop,
    reset,
  }
}
