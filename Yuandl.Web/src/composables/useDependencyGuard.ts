/**
 * 缺依赖引导（B3 #12）—— 页面在动作入口调用 `ensureDependencies([...])`，
 * 缺失时弹引导窗（一键安装 / 官网兜底 / 稍后），全部就绪才放行原操作。
 *
 * 🔴 弹窗状态是**模块级单例**：App.vue 全局只挂一个 `<DependencyGuard />`，
 *    任何页面调用 ensure 都复用同一份状态（同 el-dialog 单例，不重复挂载）。
 * 🔴 「稍后自己装」记 localStorage（30 天静默），与应用设置无关、不需要进 appsettings。
 * 🔴 「只给官网链接」也记 localStorage（默认关）：设置页的开关与本文件共享同一份
 *    存储 —— 单一真相源，不引入第三份配置。
 */
import { ref } from "vue";
import { dependency, isDomainAvailable } from "@/api/host";
import { HostMessageNames } from "@/api/messages";
import { onHostEvent } from "@/api/bridge";
import type {
  DependencyDonePayload,
  DependencyLogPayload,
  DependencyStatusDto,
} from "@/types/host";

/** 「只给官网链接」的存储键（"1" = 隐藏一键安装按钮）。 */
const WEBSITE_ONLY_KEY = "yd.deps.websiteOnly.v1";

/** 「稍后自己装」的存储键：`{ [id]: 上次忽略的毫秒时间戳 }`。 */
const IGNORED_KEY = "yd.deps.ignored.v1";

/** 「稍后自己装」的静默天数。 */
const IGNORE_DAYS = 30;

/* ---- 全局单例状态 ---- */

const visible = ref(false);
/** 弹窗里展示的缺失项（探测后过滤过「稍后自己装」的）。 */
const items = ref<DependencyStatusDto[]>([]);
/** winget 是否可用（决定一键安装按钮显隐）。 */
const wingetAvailable = ref(false);
/** idle = 未在装；installing = 队列执行中；success / failed = 终态。 */
const installState = ref<"idle" | "installing" | "success" | "failed">("idle");
/** 当前正在装哪个（展示名）。 */
const installTarget = ref("");
/** 安装日志（宿主回推行，倒序插入由模板处理）。 */
const installLogs = ref<{ line: string; level: string }[]>([]);
/** 只给官网链接（设置页开关绑定同一份）。 */
const websiteOnly = ref(readWebsiteOnly());

/** ensure() 的放行 / 拦截裁决（弹窗关闭时触发）。 */
let resolveDecision: ((ok: boolean) => void) | null = null;

/** 安装队列与事件解关联。 */
let installQueue: DependencyStatusDto[] = [];
let currentTaskId = "";
let eventsBound = false;

/** 读「只给官网链接」偏好；存储不可用时视为关。 */
function readWebsiteOnly(): boolean {
  try {
    return localStorage.getItem(WEBSITE_ONLY_KEY) === "1";
  } catch {
    return false;
  }
}

/** 设置页开关用：写偏好（同一真相源）。 */
function setWebsiteOnly(value: boolean): void {
  websiteOnly.value = value;
  try {
    localStorage.setItem(WEBSITE_ONLY_KEY, value ? "1" : "0");
  } catch {
    /* 存储不可用：本次会话内仍生效 */
  }
}

/** 读「稍后自己装」记录（id → 时间戳）；存储损坏视为空。 */
function readIgnored(): Record<string, number> {
  try {
    return JSON.parse(localStorage.getItem(IGNORED_KEY) ?? "{}") as Record<
      string,
      number
    >;
  } catch {
    return {};
  }
}

/** 记录一批「稍后自己装」（起点为现在，静默 30 天）。 */
function markIgnored(ids: string[]): void {
  try {
    const map = readIgnored();
    const now = Date.now();
    for (const id of ids) {
      map[id] = now;
    }
    localStorage.setItem(IGNORED_KEY, JSON.stringify(map));
  } catch {
    /* 存储不可用：下次仍会弹 */
  }
}

/** 是否处于「稍后自己装」的静默期内。 */
function isIgnored(id: string): boolean {
  const at = readIgnored()[id];
  if (!at) {
    return false;
  }

  return Date.now() - at < IGNORE_DAYS * 24 * 60 * 60 * 1000;
}

/** 绑定安装事件（幂等，只在首次 ensure 时挂）。 */
function bindEvents(): void {
  if (eventsBound) {
    return;
  }

  eventsBound = true;
  onHostEvent<DependencyLogPayload>(HostMessageNames.DependencyLog, (payload) => {
    if (payload.taskId !== currentTaskId) {
      return;
    }

    installLogs.value.push({ line: payload.line, level: payload.level });
  });
  onHostEvent<DependencyDonePayload>(HostMessageNames.DependencyDone, (payload) => {
    if (payload.taskId !== currentTaskId || installState.value !== "installing") {
      return;
    }

    if (payload.canceled) {
      installState.value = "failed";
      installLogs.value.push({ line: "__canceled__", level: "error" });
      return;
    }

    if (!payload.ok || !payload.status?.found || !payload.status.versionOk) {
      // 装失败：留在弹窗里让用户走官网兜底；剩余队列不再继续
      installState.value = "failed";
      installQueue = [];
      return;
    }

    // 装好了：把探测到的状态替换进列表（本来是缺失项，现在变成"已就绪"，从弹窗消失）
    items.value = items.value.filter((item) => item.id !== payload.status?.id);
    runNextInstall();
  });
}

/** 依次装队列里的下一项；空了就是全部完成。 */
function runNextInstall(): void {
  const next = installQueue.shift();
  if (!next) {
    // 全部就绪：自动关闭并放行
    installState.value = "success";
    resolveDecision?.(true);
    close();
    return;
  }

  installTarget.value = next.displayName;
  void dependency
    .install(next.id)
    .then((started) => {
      currentTaskId = started.taskId;
    })
    .catch(() => {
      installState.value = "failed";
      installQueue = [];
    });
}

/** 关弹窗并复位安装状态（不影响已写下的忽略记录）。 */
function close(): void {
  visible.value = false;
  installState.value = "idle";
  installLogs.value = [];
  installQueue = [];
  currentTaskId = "";
  resolveDecision = null;
}

/**
 * 确保依赖就绪；缺失时弹引导窗，等用户裁决。
 *
 * @param ids 依赖标识（`node` / `pnpm` / `git` …）。
 * @returns `true` = 全部就绪（或本次已装好），可继续原操作；`false` = 用户选择稍后。
 */
export async function ensureDependencies(ids: string[]): Promise<boolean> {
  // 依赖探测/安装桥接都在 native 域；纯浏览器（无宿主）直接放行，页面自己会报桥接错误
  if (!isDomainAvailable("native")) {
    return true;
  }

  const result = await dependency.probe(ids);
  const missing = result.items.filter(
    (item) => !item.found || !item.versionOk,
  );
  const blocking = missing.filter((item) => !isIgnored(item.id));
  if (blocking.length === 0) {
    return true;
  }

  bindEvents();
  items.value = blocking;
  wingetAvailable.value = result.wingetAvailable;
  installState.value = "idle";
  installLogs.value = [];
  visible.value = true;

  return new Promise<boolean>((resolve) => {
    resolveDecision = resolve;
  });
}

/** 一键安装（弹窗按钮）：把当前缺失项排进队列逐个装。 */
export function startInstall(): void {
  if (installState.value === "installing") {
    return;
  }

  installState.value = "installing";
  installLogs.value = [];
  installQueue = items.value.filter((item) => item.wingetId);
  runNextInstall();
}

/** 取消安装（杀 winget 进程树）。 */
export function cancelInstall(): void {
  if (installState.value !== "installing") {
    return;
  }

  void dependency.installCancel();
}

/** 打开缺失项的官网下载页（逐个开默认浏览器标签）。 */
export async function openDownloadPages(): Promise<void> {
  for (const item of items.value) {
    try {
      await dependency.openDownload(item.id);
    } catch {
      /* 单个失败不影响其它 */
    }
  }
}

/** 「我稍后自己装」：静默 30 天并拒绝放行。 */
export function postpone(): void {
  markIgnored(items.value.map((item) => item.id));
  resolveDecision?.(false);
  close();
}

/** 弹窗右上角关闭 = 与「稍后」同样的裁决，但不写静默（下次还会提醒）。 */
export function dismiss(): void {
  resolveDecision?.(false);
  close();
}

/** 组件用视图模型：全部是模块级单例状态的引用（弹窗全局只挂一个实例）。 */
export function useDependencyGuard() {
  return {
    visible,
    items,
    wingetAvailable,
    installState,
    installTarget,
    installLogs,
    websiteOnly,
    setWebsiteOnly,
    startInstall,
    cancelInstall,
    openDownloadPages,
    postpone,
    dismiss,
  };
}
