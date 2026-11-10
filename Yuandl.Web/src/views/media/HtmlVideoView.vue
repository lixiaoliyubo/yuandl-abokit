<!--
  工具：HTML 转视频（菜单：多媒体）
  路由：/mediaing/html-video
  形态：桌面专属（需外部无头 Chrome + ffmpeg，浏览器直开不可用）
  前后端链路：hostApi.htmlVideo、hostApi.file、@/api/messages、@/api/bridge
-->

<script setup lang="ts">
import { hostApi, isDomainAvailable } from "@/api/host";
import {
  HostMessageNames,
  type HtmlVideoDonePayload,
  type HtmlVideoLogPayload,
  type HtmlVideoProgressPayload,
} from "@/api/messages";
import { formatHostError, HostCallError, onHostEvent } from "@/api/bridge";
import type {
  HtmlVideoJobDto,
  HtmlVideoJobInput,
  HtmlVideoPhase,
  HtmlVideoProbeResult,
  HtmlVideoStatus,
} from "@/types/host";
import { usePageLoading } from "@/composables/usePageLoading";
import RowActionMenu, {
  type RowActionItem,
} from "@/components/RowActionMenu.vue";
import {
  Delete,
  Document,
  FolderOpened,
  Plus,
  VideoPause,
  VideoPlay,
} from "@element-plus/icons-vue";

defineOptions({ name: "mediaing-html-video" });

/**
 * HTML 转视频
 *
 * 🔴 **链路分工**：录制（起无头浏览器 + CDP 逐帧收图 + 写 JPEG 序列）与编码（ffmpeg）
 * **全在宿主**（Services/HtmlVideo）；本页只管选参数、建队列、展示双阶段进度。
 *
 * 🔴 **两个阶段**：`render` 是实时录制（8 秒的内容就要跑 8 秒，无法加速），
 * `encode` 是把帧序列压成 mp4，通常很快。进度条按 70/30 分配，避免长期停在 99%。
 *
 * 🔴 **编码帧率不是用户填的那个值**：宿主用「实际帧数 ÷ 实际录制秒数」的实测值编码，
 * 保证成片时长与页面真实播放时长严格一致 —— 写死 30/60 会让视频整体漂移，字幕对不上。
 */

const nativeBridgeAvailable = isDomainAvailable("native");

const { t } = useI18n();
const { pageLoading, markLoaded } = usePageLoading();

/** 环境探测结果；未就绪时禁用「开始全部」 */
const env = ref<HtmlVideoProbeResult | null>(null);
const probing = ref(false);

/** 输出目录 */
const outputFolder = ref("");
/** 并发度（渲染每任务一个浏览器进程，上限压到 3） */
const maxParallel = ref(2);

/** 表单：来源 */
const sourceKind = ref<"file" | "url" | "html">("file");
const sourcePath = ref("");

/** 表单：画布 */
const width = ref(1920);
const height = ref(1080);
const fps = ref(30);
// 仅「固定时长」模式使用；「播放结束」模式不设时间，宿主内部用 3600s 兜底
const durationSeconds = ref(8);
const waitBeforeMs = ref(500);
const background = ref("#ffffff");

/** 表单：收尾（固定时长 / 页面自报播完）——默认跟随内容，用户最常见诉求 */
const stopMode = ref<"duration" | "script">("script");
const stopScript = ref("isPlaying === false");
const tailMs = ref(600);

/** 表单：编码 */
const format = ref<"mp4" | "webm">("mp4");
const encoder = ref("");
const crf = ref(20);
const preset = ref("medium");

/** 表单：页面处理 */
const autoFit = ref(true);
const initScript = ref("");
const startScript = ref("");
const hideCss = ref("");

/** 表单：配音音频（可选，字幕转语音等来源的成品；编码时混入视频） */
const audioPath = ref("");

/** 分辨率快捷预设（纯数据，不翻译） */
const sizePresets = [
  { label: "1920 × 1080", w: 1920, h: 1080 },
  { label: "2560 × 1440", w: 2560, h: 1440 },
  { label: "1280 × 720", w: 1280, h: 720 },
  { label: "1080 × 1350", w: 1080, h: 1350 },
  { label: "1080 × 1920", w: 1080, h: 1920 },
];

/** 当前选中的分辨率预设；手动改宽高后置空 */
const sizePreset = ref("1920 × 1080");

/** 可选编码器（来自宿主探测） */
const encoders = computed<string[]>(() => env.value?.h264Encoders ?? []);

/** 是否支持 WebM */
const vp9Available = computed(() => env.value?.vp9 === true);

/** 环境是否齐备 */
const envReady = computed(
  () => env.value?.browserAvailable === true && env.value.ffmpegAvailable,
);

/** 本地草稿（尚未提交给宿主） */
const drafts = ref<(HtmlVideoJobInput & { key: string })[]>([]);
/** 已提交的任务（宿主回传，按 taskId 更新） */
const jobs = ref<HtmlVideoJobDto[]>([]);

/** 是否有任务在跑 */
const running = computed(() =>
  jobs.value.some(
    (job) => job.status === "Pending" || job.status === "Running",
  ),
);

/** 队列行（草稿在前、已提交在后，统一成一种展示结构） */
interface QueueRow {
  key: string;
  draft: boolean;
  taskId: string;
  name: string;
  spec: string;
  status: HtmlVideoStatus;
  phase: HtmlVideoPhase;
  progress: number;
  renderedFrames: number;
  totalFrames: number;
  elapsedSeconds: number;
  outputSizeBytes: number;
  outputPath: string;
  error: string;
  /** 是否为自动收尾（总帧数未知，进度文案要换一种写法） */
  autoStop: boolean;
}

/** 草稿行 */
const draftRows = computed<QueueRow[]>(() =>
  drafts.value.map((draft) => ({
    key: draft.key,
    draft: true,
    taskId: "",
    name: draft.name || basename(draft.sourcePath),
    spec: specOf(draft),
    status: "Pending" as HtmlVideoStatus,
    phase: "done" as HtmlVideoPhase,
    progress: 0,
    renderedFrames: 0,
    totalFrames: 0,
    elapsedSeconds: 0,
    outputSizeBytes: 0,
    outputPath: "",
    error: "",
    autoStop: draft.stopMode === "script",
  })),
);

/** 已提交行 */
const jobRows = computed<QueueRow[]>(() =>
  jobs.value.map((job) => ({
    key: job.taskId,
    draft: false,
    taskId: job.taskId,
    name: job.name,
    spec: specText(
      job.width,
      job.height,
      job.fps,
      job.durationSeconds,
      job.stopMode === "script",
    ),
    status: job.status,
    phase: job.phase,
    progress: job.progress,
    renderedFrames: job.renderedFrames,
    totalFrames: job.totalFrames,
    elapsedSeconds: job.elapsedSeconds,
    outputSizeBytes: job.outputSizeBytes,
    outputPath: job.outputPath,
    error: job.error,
    autoStop: job.stopMode === "script",
  })),
);

/** 表格数据源 */
const rows = computed<QueueRow[]>(() => [...draftRows.value, ...jobRows.value]);

/** 队列统计 */
const stats = computed(() => {
  const all = rows.value;
  return {
    total: all.length,
    active: all.filter((row) => row.status === "Running").length,
    failed: all.filter((row) => row.status === "Failed").length,
    done: all.filter((row) => row.status === "Completed").length,
  };
});

/** 总进度（草稿按 0 计入） */
const overallPercent = computed(() => {
  if (rows.value.length === 0) return 0;
  const sum = rows.value.reduce((acc, row) => acc + row.progress, 0);
  return Math.round(sum / rows.value.length);
});

/** 日志 */
const logLines = ref<string[]>([]);
const logVisible = ref(false);

/** 新建任务弹窗的可见性 */
const formVisible = ref(false);
const LOG_MAX_LINES = 500;

/** 状态文案（随语言刷新） */
const statusText = computed<Record<HtmlVideoStatus, string>>(() => ({
  Pending: t("pages.htmlVideo.statusPending"),
  Running: t("pages.htmlVideo.statusRunning"),
  Completed: t("pages.htmlVideo.statusCompleted"),
  Failed: t("pages.htmlVideo.statusFailed"),
  Canceled: t("pages.htmlVideo.statusCanceled"),
}));

/** 状态标签配色 */
const statusType: Record<
  HtmlVideoStatus,
  "info" | "primary" | "success" | "warning" | "danger"
> = {
  Pending: "info",
  Running: "primary",
  Completed: "success",
  Canceled: "warning",
  Failed: "danger",
};

/**
 * 描述错误（宿主返回的词条已在 invokeDomain 内翻译）。
 *
 * @param cause 捕获到的异常
 * @returns 可直接展示的文本
 */
function describeError(cause: unknown): string {
  if (cause instanceof HostCallError) return cause.message;
  return formatHostError(cause);
}

/**
 * 取路径最后一段作为显示名。
 *
 * @param path 文件路径或网址
 * @returns 文件名（含扩展名）；空路径返回空串
 */
function basename(path: string): string {
  const clean = path.split(/[?#]/)[0];
  const parts = clean.split(/[\\/]/).filter(Boolean);
  return parts.length > 0 ? parts[parts.length - 1] : clean;
}

/**
 * 生成"宽×高 · 帧率 · 时长"的规格文本。
 *
 * @param width 宽
 * @param height 高
 * @param fps 帧率
 * @param seconds 时长（自动收尾时是上限）
 * @param autoStop 是否自动收尾
 * @returns 规格描述
 */
function specText(
  width: number,
  height: number,
  fps: number,
  seconds: number,
  autoStop: boolean,
): string {
  const size = `${width}×${height} · ${fps}fps`;
  // 自动收尾模式不展示秒数 —— 时长由页面内容决定，用户不需要也不应该设置
  return autoStop
    ? t("pages.htmlVideo.specAutoStop", { size })
    : t("pages.htmlVideo.specFixed", { size, seconds });
}

/**
 * 生成草稿行的规格文本。
 *
 * @param draft 草稿任务
 * @returns 规格描述
 */
function specOf(draft: HtmlVideoJobInput): string {
  return specText(
    draft.width,
    draft.height,
    draft.fps,
    draft.durationSeconds,
    draft.stopMode === "script",
  );
}

/**
 * 字节数转可读文本。
 *
 * @param bytes 字节数
 * @returns 形如 `2.4 MB` 的文本
 */
function formatSize(bytes: number): string {
  if (!bytes || bytes < 0) return "0 B";
  const units = ["B", "KB", "MB", "GB"];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  const rounded = Math.round(value * 100) / 100;
  return `${rounded} ${units[unit]}`;
}

/**
 * 秒数转 `mm:ss` 文本。
 *
 * @param seconds 秒数
 * @returns 形如 `00:08` 的文本；非正数返回 `--:--`
 */
function formatDuration(seconds: number): string {
  if (!seconds || seconds <= 0) return "--:--";
  const total = Math.round(seconds);
  const mm = String(Math.floor(total / 60)).padStart(2, "0");
  const ss = String(total % 60).padStart(2, "0");
  return `${mm}:${ss}`;
}

/**
 * 进度条百分比（0~100 整数）。
 *
 * @param row 队列行
 * @returns 取整后的百分比
 */
function percentOf(row: QueueRow): number {
  return Math.max(0, Math.min(100, Math.round(row.progress)));
}

/**
 * 进度条状态配色（不硬编码色值，交给组件语义色）。
 *
 * @param row 队列行
 * @returns el-progress 的 status
 */
function progressStatus(
  row: QueueRow,
): "success" | "exception" | "warning" | undefined {
  if (row.status === "Completed") return "success";
  if (row.status === "Failed") return "exception";
  if (row.status === "Canceled") return "warning";
  return undefined;
}

/**
 * 进度条下方那行小字 —— 双阶段的关键信息位。
 *
 * @param row 队列行
 * @returns 说明文本
 */
function progressHint(row: QueueRow): string {
  if (row.draft) return row.spec;
  switch (row.status) {
    case "Pending":
      return t("pages.htmlVideo.progressWaiting");
    case "Running":
      if (row.phase === "encode") {
        return t("pages.htmlVideo.progressEncode", { percent: percentOf(row) });
      }
      return row.autoStop
        ? t("pages.htmlVideo.progressRenderScript", {
            done: row.renderedFrames,
            seconds: Math.round(row.elapsedSeconds),
          })
        : t("pages.htmlVideo.progressRender", {
            done: row.renderedFrames,
            total: row.totalFrames,
          });
    case "Completed":
      return t("pages.htmlVideo.progressDone", {
        size: formatSize(row.outputSizeBytes),
        duration: formatDuration(row.elapsedSeconds),
      });
    case "Failed":
      return row.error || statusText.value.Failed;
    default:
      return t("pages.htmlVideo.progressCanceled");
  }
}

/**
 * 状态标签文字（进行中要区分渲染/编码）。
 *
 * @param row 队列行
 * @returns 标签文字
 */
function statusLabel(row: QueueRow): string {
  if (row.status === "Running") {
    return row.phase === "encode"
      ? t("pages.htmlVideo.phaseEncode")
      : t("pages.htmlVideo.phaseRender");
  }
  return statusText.value[row.status];
}

/**
 * 状态标签的语义色（草稿行恒为中性）。
 *
 * @param row 队列行
 * @returns el-tag 的 type
 */
function tagTypeOf(
  row: QueueRow,
): "info" | "primary" | "success" | "warning" | "danger" {
  return row.draft ? "info" : statusType[row.status];
}

/**
 * 行操作清单（超过 1 个动作统一收进下拉）。
 *
 * @param row 队列行
 * @returns 下拉项
 */
function actionsOf(row: QueueRow): RowActionItem[] {
  if (row.draft) {
    return [
      {
        command: "remove",
        label: t("pages.htmlVideo.actionCancel"),
        icon: Delete,
        danger: true,
      },
    ];
  }

  const items: RowActionItem[] = [];
  if (row.status === "Running" || row.status === "Pending") {
    items.push({
      command: "cancel",
      label: t("pages.htmlVideo.actionCancel"),
      icon: VideoPause,
      danger: true,
    });
  }
  if (row.status === "Failed" || row.status === "Canceled") {
    items.push({
      command: "retry",
      label: t("pages.htmlVideo.actionRetry"),
      icon: VideoPlay,
    });
  }
  if (row.status === "Completed") {
    items.push({
      command: "open",
      label: t("pages.htmlVideo.actionOpen"),
      icon: VideoPlay,
    });
    items.push({
      command: "locate",
      label: t("pages.htmlVideo.actionLocate"),
      icon: FolderOpened,
    });
  }
  items.push({
    command: "log",
    label: t("pages.htmlVideo.actionLog"),
    icon: Document,
    divided: items.length > 0,
  });
  return items;
}

/**
 * 选择 HTML 文件。
 *
 * @returns 选择完成的任务（取消时静默返回）
 */
async function onPickFile(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.htmlVideo.newJob"),
      filter: "HTML (*.html;*.htm)|*.html;*.htm|所有文件 (*.*)|*.*",
    });
    if (picked.canceled || picked.paths.length === 0) return;
    sourcePath.value = picked.paths[0];
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 选择可选的配音音频文件；再次选择空（取消）不清空，需点「清除」。
 */
async function onPickAudio(): Promise<void> {
  try {
    const picked = await hostApi.file.pickOpen({
      title: t("pages.htmlVideo.labelAudio"),
      filter: "音频 (*.mp3;*.m4a;*.wav)|*.mp3;*.m4a;*.wav|所有文件 (*.*)|*.*",
    });
    if (picked.canceled || picked.paths.length === 0) return;
    audioPath.value = picked.paths[0];
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 选择输出目录。
 *
 * @returns 选择完成的任务（取消时静默返回）
 */
async function onPickOutput(): Promise<void> {
  try {
    const picked = await hostApi.file.pickFolder({
      title: t("pages.htmlVideo.btnPickOutputTitle"),
    });
    if (picked.canceled || !picked.path) return;
    outputFolder.value = picked.path;
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 应用分辨率预设。
 *
 * @param label 预设名（如 `1920 × 1080`）
 */
function onSizePresetChange(label: string): void {
  const found = sizePresets.find((item) => item.label === label);
  if (!found) return;
  width.value = found.w;
  height.value = found.h;
}

/**
 * 手动改宽高时清掉预设选中（表示自定义）。
 */
function onSizeManualChange(): void {
  const matched = sizePresets.find(
    (item) => item.w === width.value && item.h === height.value,
  );
  sizePreset.value = matched ? matched.label : "";
}

/**
 * 格式切换时同步编码器（WebM 只能走 VP9）。
 */
function onFormatChange(): void {
  if (format.value === "webm") {
    encoder.value = "libvpx-vp9";
    return;
  }
  encoder.value = env.value?.preferredEncoder ?? encoders.value[0] ?? "";
}

/**
 * 打开新建任务弹窗（保留上次填写的参数，便于连续添加相似任务）。
 */
function onOpenForm(): void {
  formVisible.value = true;
}

/**
 * 把当前表单加入本地队列（不立即执行），成功后关闭弹窗。
 */
function onAddToQueue(): void {
  if (sourcePath.value.trim().length === 0) {
    ElMessage.warning(t("pages.htmlVideo.msgNeedFile"));
    return;
  }

  if (stopMode.value === "script" && stopScript.value.trim().length === 0) {
    ElMessage.warning(t("pages.htmlVideo.errors.stopScriptRequired"));
    return;
  }

  drafts.value.push({
    key: `draft-${Date.now()}-${drafts.value.length}`,
    name: basename(sourcePath.value),
    sourceKind: sourceKind.value,
    sourcePath: sourcePath.value.trim(),
    width: width.value,
    height: height.value,
    fps: fps.value,
    durationSeconds: stopMode.value === "script" ? 3600 : durationSeconds.value,
    stopMode: stopMode.value,
    stopScript: stopMode.value === "script" ? stopScript.value.trim() : "",
    tailMs: tailMs.value,
    waitBeforeMs: waitBeforeMs.value,
    autoFit: autoFit.value,
    background: background.value,
    format: format.value,
    encoder: encoder.value,
    crf: crf.value,
    preset: preset.value,
    initScript: initScript.value,
    startScript: startScript.value,
    hideCss: hideCss.value,
    audioPath: audioPath.value,
  });

  ElMessage.success(
    t("pages.htmlVideo.msgAdded", { count: drafts.value.length }),
  );
  formVisible.value = false;
}

/**
 * 提交全部草稿并开始执行。
 *
 * @returns 提交完成的任务
 */
async function onStartAll(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.htmlVideo.msgBridgeUnavailable"));
    return;
  }
  if (outputFolder.value.length === 0) {
    ElMessage.warning(t("pages.htmlVideo.msgNeedOutput"));
    return;
  }
  if (drafts.value.length === 0) {
    ElMessage.warning(t("pages.htmlVideo.msgNothingToRun"));
    return;
  }

  try {
    const payload = drafts.value.map(({ key: _key, ...rest }) => rest);
    const result = await hostApi.htmlVideo.start({
      jobs: payload,
      outputFolder: outputFolder.value,
      maxParallel: maxParallel.value,
    });

    jobs.value.push(...result.jobs);
    drafts.value = [];
    ElMessage.success(
      t("pages.htmlVideo.msgStarted", {
        count: result.jobs.length,
        parallel: result.maxParallel,
      }),
    );
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 停止全部任务。
 *
 * @returns 停止完成的任务
 */
async function onStopAll(): Promise<void> {
  try {
    await hostApi.htmlVideo.cancel();
    ElMessage.success(t("pages.htmlVideo.msgStopped"));
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 清空已结束的任务行。
 *
 * @returns 清理完成的任务
 */
async function onClearFinished(): Promise<void> {
  try {
    await hostApi.htmlVideo.removeFinished();
    jobs.value = jobs.value.filter(
      (job) => job.status === "Pending" || job.status === "Running",
    );
    ElMessage.success(
      t("pages.htmlVideo.msgCleared", { count: stats.value.total }),
    );
  } catch (cause) {
    ElMessage.error(describeError(cause));
  }
}

/**
 * 行操作分发。
 *
 * @param command 操作标识
 * @param row 目标行
 * @returns 处理完成的任务
 */
async function onRowCommand(command: string, row: QueueRow): Promise<void> {
  switch (command) {
    case "remove":
      drafts.value = drafts.value.filter((draft) => draft.key !== row.key);
      return;
    case "cancel":
      await onStopAll();
      return;
    case "retry": {
      const job = jobs.value.find((item) => item.taskId === row.taskId);
      if (!job) return;
      drafts.value.push({
        key: `draft-${Date.now()}-${drafts.value.length}`,
        name: job.name,
        sourceKind: job.sourceKind as "file" | "url" | "html",
        sourcePath: job.sourcePath,
        width: job.width,
        height: job.height,
        fps: job.fps,
        durationSeconds: job.durationSeconds,
        waitBeforeMs: job.waitBeforeMs,
        background: job.background,
        format: job.format as "mp4" | "webm",
        encoder: job.encoder,
        crf: job.crf,
        preset: job.preset,
        initScript: job.initScript,
        hideCss: job.hideCss,
      });
      return;
    }
    case "open":
      if (row.outputPath) await hostApi.native.openPath(row.outputPath);
      return;
    case "locate":
      if (row.outputPath) await hostApi.native.revealInExplorer(row.outputPath);
      return;
    case "log":
      logVisible.value = true;
      return;
    default:
      return;
  }
}

/**
 * 追加一行日志（上限 500 行，超出丢最早的）。
 *
 * @param line 日志正文
 */
function pushLog(line: string): void {
  const stamp = new Date().toLocaleTimeString("zh-CN", { hour12: false });
  logLines.value.push(`${stamp} > ${line}`);
  if (logLines.value.length > LOG_MAX_LINES) {
    logLines.value.splice(0, logLines.value.length - LOG_MAX_LINES);
  }
}

/**
 * 把宿主日志 payload 渲染成一行文本。
 *
 * @param payload 日志负载
 * @returns 可读文本
 */
function renderLog(payload: HtmlVideoLogPayload): string {
  if (payload.detail) return payload.detail;
  if (!payload.messageKey) return "";
  const params = payload.messageParams ?? {};
  return t(payload.messageKey, params);
}

/**
 * 探测环境。
 *
 * @returns 探测完成的任务
 */
async function probeEnvironment(): Promise<void> {
  probing.value = true;
  try {
    const result = await hostApi.htmlVideo.probe();
    env.value = result;
    if (result.preferredEncoder) {
      encoder.value = result.preferredEncoder;
    }
  } catch (cause) {
    ElMessage.error(describeError(cause));
  } finally {
    probing.value = false;
  }
}

/** 取消订阅函数集合（卸载时统一释放） */
const disposers: (() => void)[] = [];

onMounted(async () => {
  try {
    if (!nativeBridgeAvailable) return;

    disposers.push(
      onHostEvent<HtmlVideoProgressPayload>(
        HostMessageNames.HtmlVideoProgress,
        (payload) => {
          const job = jobs.value.find((item) => item.taskId === payload.taskId);
          if (!job) return;
          job.status = payload.status;
          job.phase = payload.phase;
          job.progress = payload.progress;
          job.renderedFrames = payload.renderedFrames;
          job.totalFrames = payload.totalFrames;
          job.realFps = payload.realFps;
          job.elapsedSeconds = payload.elapsedSeconds;
          job.outputSizeBytes = payload.outputSizeBytes;
        },
      ),
    );

    disposers.push(
      onHostEvent<HtmlVideoDonePayload>(
        HostMessageNames.HtmlVideoDone,
        (payload) => {
          const job = jobs.value.find((item) => item.taskId === payload.taskId);
          if (!job) return;
          job.status = payload.status;
          job.phase = "done";
          job.progress = payload.progress;
          job.error = payload.error;
          job.realFps = payload.realFps;
          job.renderedFrames = payload.frames;
          job.elapsedSeconds = payload.elapsedSeconds;
          job.outputPath = payload.outputPath;
          job.outputSizeBytes = payload.outputSizeBytes;
        },
      ),
    );

    disposers.push(
      onHostEvent<HtmlVideoLogPayload>(
        HostMessageNames.HtmlVideoLog,
        (payload) => pushLog(renderLog(payload)),
      ),
    );

    await probeEnvironment();
  } finally {
    markLoaded();
  }
});

onUnmounted(() => {
  for (const dispose of disposers) dispose();
  disposers.length = 0;
  void hostApi.htmlVideo.reset().catch(() => undefined);
});
</script>

<template>
  <div v-loading="pageLoading" class="htmlvideo">
    <section class="toolbar">
      <div class="tool-row">
        <span class="tool-label">{{ t("pages.htmlVideo.labelParallel") }}</span>
        <el-select v-model="maxParallel" class="parallel-select">
          <el-option :value="1" label="1" />
          <el-option :value="2" label="2" />
          <el-option :value="3" label="3" />
        </el-select>

        <span class="tool-label">{{ t("pages.htmlVideo.labelOutput") }}</span>
        <el-input
          v-model="outputFolder"
          readonly
          class="path-input"
          :placeholder="t('pages.htmlVideo.btnPickOutputTitle')"
        />
        <el-button :icon="FolderOpened" @click="onPickOutput">
          {{ t("pages.htmlVideo.btnChangeOutput") }}
        </el-button>

        <div class="tool-actions">
          <el-button type="primary" :icon="Plus" @click="onOpenForm">
            {{ t("pages.htmlVideo.btnNewJob") }}
          </el-button>
          <el-button
            type="success"
            :icon="VideoPlay"
            :disabled="!envReady || drafts.length === 0"
            @click="onStartAll"
          >
            {{ t("pages.htmlVideo.btnStartAll") }}
          </el-button>
          <el-button :icon="VideoPause" :disabled="!running" @click="onStopAll">
            {{ t("pages.htmlVideo.btnStopAll") }}
          </el-button>
        </div>
      </div>

      <el-alert
        v-if="probing"
        type="info"
        :closable="false"
        show-icon
        :title="t('pages.htmlVideo.probing')"
      />
      <el-alert
        v-else-if="env && !env.browserAvailable"
        type="error"
        :closable="false"
        show-icon
        :title="t('pages.htmlVideo.noBrowser')"
        :description="t('pages.htmlVideo.noBrowserDesc')"
      />
      <el-alert
        v-else-if="env && !env.ffmpegAvailable"
        type="error"
        :closable="false"
        show-icon
        :title="t('pages.htmlVideo.noFfmpeg')"
        :description="env.ffmpegPath"
      />
      <el-alert
        v-else-if="env"
        type="success"
        :closable="false"
        show-icon
        :title="
          t('pages.htmlVideo.envReady', {
            browser: basename(env.browserPath),
            ffmpeg: basename(env.ffmpegPath),
          })
        "
      />
    </section>

    <el-dialog
      v-model="formVisible"
      :title="t('pages.htmlVideo.newJob')"
      width="680px"
      append-to-body
      :close-on-click-modal="false"
    >
      <div class="dialog-form">
        <el-radio-group v-model="sourceKind" class="source-kind">
          <el-radio-button value="file">
            {{ t("pages.htmlVideo.sourceFile") }}
          </el-radio-button>
          <el-radio-button value="url">
            {{ t("pages.htmlVideo.sourceUrl") }}
          </el-radio-button>
          <el-radio-button value="html">
            {{ t("pages.htmlVideo.sourceHtml") }}
          </el-radio-button>
        </el-radio-group>

        <div v-if="sourceKind === 'file'" class="source-row">
          <el-input
            v-model="sourcePath"
            readonly
            :placeholder="t('pages.htmlVideo.sourcePlaceholder')"
          />
          <el-button @click="onPickFile">
            {{ t("pages.htmlVideo.btnPickFile") }}
          </el-button>
        </div>
        <el-input
          v-else-if="sourceKind === 'url'"
          v-model="sourcePath"
          :placeholder="t('pages.htmlVideo.sourceUrlPlaceholder')"
        />
        <el-input
          v-else
          v-model="sourcePath"
          type="textarea"
          :rows="4"
          :placeholder="t('pages.htmlVideo.sourceHtmlPlaceholder')"
        />

        <div class="section-title">
          {{ t("pages.htmlVideo.sectionCanvas") }}
        </div>
        <div class="field-grid">
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelSize")
            }}</span>
            <el-select
              v-model="sizePreset"
              placeholder="custom"
              @change="onSizePresetChange"
            >
              <el-option
                v-for="preset in sizePresets"
                :key="preset.label"
                :label="preset.label"
                :value="preset.label"
              />
            </el-select>
          </label>
          <label v-if="stopMode === 'duration'" class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelDuration")
            }}</span>
            <el-input-number
              v-model="durationSeconds"
              :min="0.5"
              :max="3600"
              :step="1"
              controls-position="right"
            />
            <span class="field-hint">{{
              t("pages.htmlVideo.durationHint")
            }}</span>
          </label>
          <label class="field">
            <span class="field-label">W</span>
            <el-input-number
              v-model="width"
              :min="64"
              :max="7680"
              :step="2"
              controls-position="right"
              @change="onSizeManualChange"
            />
          </label>
          <label class="field">
            <span class="field-label">H</span>
            <el-input-number
              v-model="height"
              :min="64"
              :max="4320"
              :step="2"
              controls-position="right"
              @change="onSizeManualChange"
            />
          </label>
          <label class="field">
            <span class="field-label">{{ t("pages.htmlVideo.labelFps") }}</span>
            <el-select v-model="fps">
              <el-option :value="24" label="24" />
              <el-option :value="25" label="25" />
              <el-option :value="30" label="30" />
              <el-option :value="60" label="60" />
            </el-select>
          </label>
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelWait")
            }}</span>
            <el-select v-model="waitBeforeMs">
              <el-option :value="0" label="0 ms" />
              <el-option :value="300" label="300 ms" />
              <el-option :value="500" label="500 ms" />
              <el-option :value="1000" label="1000 ms" />
            </el-select>
          </label>
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelBackground")
            }}</span>
            <el-color-picker v-model="background" />
          </label>
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelStopMode")
            }}</span>
            <el-select v-model="stopMode">
              <el-option
                value="duration"
                :label="t('pages.htmlVideo.stopDuration')"
              />
              <el-option
                value="script"
                :label="t('pages.htmlVideo.stopScript')"
              />
            </el-select>
          </label>
        </div>

        <div v-if="stopMode === 'script'" class="field">
          <span class="field-label">{{
            t("pages.htmlVideo.labelStopScript")
          }}</span>
          <el-input
            v-model="stopScript"
            :placeholder="t('pages.htmlVideo.stopScriptPlaceholder')"
          />
          <span class="field-hint">{{
            t("pages.htmlVideo.scriptModeHint")
          }}</span>
        </div>
        <div v-if="stopMode === 'script'" class="field">
          <span class="field-label">{{ t("pages.htmlVideo.labelTail") }}</span>
          <el-input-number
            v-model="tailMs"
            :min="0"
            :max="5000"
            :step="100"
            controls-position="right"
          />
          <span class="field-hint">
            {{ t("pages.htmlVideo.tailHint", { ms: tailMs }) }}
          </span>
        </div>

        <div class="section-title">
          {{ t("pages.htmlVideo.sectionEncode") }}
        </div>
        <div class="field-grid">
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelFormat")
            }}</span>
            <el-select v-model="format" @change="onFormatChange">
              <el-option value="mp4" label="MP4" />
              <el-option value="webm" label="WebM" :disabled="!vp9Available" />
            </el-select>
          </label>
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelEncoder")
            }}</span>
            <el-select v-model="encoder" :disabled="format === 'webm'">
              <el-option
                v-for="item in encoders"
                :key="item"
                :label="item"
                :value="item"
              />
              <el-option
                v-if="format === 'webm'"
                value="libvpx-vp9"
                label="libvpx-vp9"
              />
            </el-select>
          </label>
          <label class="field">
            <span class="field-label">{{ t("pages.htmlVideo.labelCrf") }}</span>
            <el-input-number
              v-model="crf"
              :min="0"
              :max="51"
              :step="1"
              controls-position="right"
            />
          </label>
          <label class="field">
            <span class="field-label">{{
              t("pages.htmlVideo.labelPreset")
            }}</span>
            <el-select v-model="preset" :disabled="format === 'webm'">
              <el-option value="ultrafast" label="ultrafast" />
              <el-option value="veryfast" label="veryfast" />
              <el-option value="fast" label="fast" />
              <el-option value="medium" label="medium" />
              <el-option value="slow" label="slow" />
            </el-select>
          </label>
        </div>

        <div class="section-title">{{ t("pages.htmlVideo.sectionPage") }}</div>
        <div class="field">
          <span class="field-label">{{ t("pages.htmlVideo.labelAudio") }}</span>
          <div class="source-row">
            <el-input
              v-model="audioPath"
              readonly
              :placeholder="t('pages.htmlVideo.audioPlaceholder')"
            />
            <el-button @click="onPickAudio">
              {{ t("pages.htmlVideo.btnPickAudio") }}
            </el-button>
            <el-button :disabled="audioPath.length === 0" @click="audioPath = ''">
              {{ t("pages.htmlVideo.btnClearAudio") }}
            </el-button>
          </div>
          <span class="field-hint">{{ t("pages.htmlVideo.audioHint") }}</span>
        </div>
        <div class="field">
          <span class="field-label">{{
            t("pages.htmlVideo.labelAutoFit")
          }}</span>
          <el-switch v-model="autoFit" />
          <span class="field-hint">{{ t("pages.htmlVideo.autoFitHint") }}</span>
        </div>
        <div class="field">
          <span class="field-label">{{
            t("pages.htmlVideo.labelInitScript")
          }}</span>
          <el-input
            v-model="initScript"
            type="textarea"
            :rows="2"
            :placeholder="t('pages.htmlVideo.initScriptPlaceholder')"
          />
        </div>
        <div class="field">
          <span class="field-label">{{
            t("pages.htmlVideo.labelStartScript")
          }}</span>
          <el-input
            v-model="startScript"
            type="textarea"
            :rows="2"
            :placeholder="t('pages.htmlVideo.startScriptPlaceholder')"
          />
        </div>
        <div class="field">
          <span class="field-label">{{
            t("pages.htmlVideo.labelHideCss")
          }}</span>
          <el-input
            v-model="hideCss"
            type="textarea"
            :rows="2"
            :placeholder="t('pages.htmlVideo.hideCssPlaceholder')"
          />
        </div>

        <p class="pipeline-hint">{{ t("pages.htmlVideo.pipelineHint") }}</p>
      </div>

      <template #footer>
        <el-button @click="formVisible = false">
          {{ t("pages.htmlVideo.btnCancel") }}
        </el-button>
        <el-button type="primary" :disabled="!envReady" @click="onAddToQueue">
          {{ t("pages.htmlVideo.btnAddToQueue") }}
        </el-button>
      </template>
    </el-dialog>

    <div class="workbench">
      <section class="panel-queue">
        <div class="queue-head">
          <span class="panel-title">{{ t("pages.htmlVideo.queueTitle") }}</span>
          <span class="chip">{{
            t("pages.htmlVideo.totalChip", { count: stats.total })
          }}</span>
          <span class="chip chip-active">
            {{ t("pages.htmlVideo.runningChip", { count: stats.active }) }}
          </span>
          <span v-if="stats.failed > 0" class="chip chip-failed">
            {{ t("pages.htmlVideo.failedChip", { count: stats.failed }) }}
          </span>
          <div class="queue-tools">
            <el-button
              link
              :disabled="stats.total === 0"
              @click="onClearFinished"
            >
              {{ t("pages.htmlVideo.btnClearFinished") }}
            </el-button>
            <el-button link :icon="Document" @click="logVisible = true">
              {{ t("pages.htmlVideo.actionLog") }}
            </el-button>
          </div>
        </div>

        <div class="queue-body">
          <el-table :data="rows" height="100%" class="queue-table">
            <el-table-column
              :label="t('pages.htmlVideo.colTask')"
              min-width="200"
            >
              <template #default="{ row }">
                <div class="cell-task">
                  <span class="cell-name">{{ row.name }}</span>
                  <span class="cell-spec">{{ row.spec }}</span>
                </div>
              </template>
            </el-table-column>

            <el-table-column
              :label="t('pages.htmlVideo.colProgress')"
              min-width="190"
            >
              <template #default="{ row }">
                <div class="cell-progress">
                  <el-progress
                    :percentage="percentOf(row)"
                    :status="progressStatus(row)"
                    :stroke-width="8"
                    :show-text="false"
                  />
                  <span class="cell-hint">{{ progressHint(row) }}</span>
                </div>
              </template>
            </el-table-column>

            <el-table-column :label="t('pages.htmlVideo.colStatus')" width="96">
              <template #default="{ row }">
                <el-tag :type="tagTypeOf(row)" size="small" disable-transitions>
                  {{ statusLabel(row) }}
                </el-tag>
              </template>
            </el-table-column>

            <el-table-column
              :label="t('pages.htmlVideo.colAction')"
              width="92"
              align="right"
            >
              <template #default="{ row }">
                <el-button
                  v-if="row.draft"
                  link
                  type="danger"
                  :icon="Delete"
                  @click="onRowCommand('remove', row)"
                />
                <RowActionMenu
                  v-else
                  :items="actionsOf(row)"
                  :label="t('pages.htmlVideo.actionMenu')"
                  @command="(command: string) => onRowCommand(command, row)"
                />
              </template>
            </el-table-column>

            <template #empty>
              <el-empty
                :description="t('pages.htmlVideo.emptyJobs')"
                :image-size="80"
              />
            </template>
          </el-table>
        </div>

        <div class="queue-foot">
          <el-progress
            :percentage="overallPercent"
            :stroke-width="6"
            :show-text="false"
            class="overall-bar"
          />
          <span class="foot-text">
            {{
              t("pages.htmlVideo.summary", {
                percent: overallPercent,
                done: stats.done,
                total: stats.total,
              })
            }}
          </span>
        </div>
      </section>
    </div>

    <el-drawer
      v-model="logVisible"
      :title="t('pages.htmlVideo.actionLog')"
      size="520px"
    >
      <div class="log-box">
        <p v-for="(line, index) in logLines" :key="index" class="log-line">
          {{ line }}
        </p>
        <p v-if="logLines.length === 0" class="log-empty">
          {{ t("pages.htmlVideo.logEmpty") }}
        </p>
      </div>
    </el-drawer>
  </div>
</template>

<style scoped lang="scss">
.htmlvideo {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-gap);
  height: 100%;
  min-height: 0;
}

.toolbar {
  flex: 0 0 auto;
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: var(--ydl-pad);
  border: 1px solid var(--ydl-surface-border);
  border-radius: 8px;
  background: var(--ydl-surface);
}

.tool-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.tool-label {
  flex: 0 0 auto;
  color: var(--el-text-color-regular);
  font-size: var(--ydl-font-xs);
}

.parallel-select {
  width: 76px;
}

.path-input {
  flex: 1 1 220px;
  min-width: 160px;
}

.tool-actions {
  display: flex;
  gap: 8px;
  margin-left: auto;
}

.workbench {
  display: flex;
  flex-direction: column;
  gap: var(--ydl-gap);
  flex: 1 1 auto;
  min-height: 0;
}

.dialog-form {
  display: flex;
  flex-direction: column;
  gap: 10px;
  max-height: 62vh;
  overflow-y: auto;
  padding-right: 4px;
}

.panel-title {
  font-size: var(--ydl-font-md);
  font-weight: 500;
  color: var(--el-text-color-primary);
}

.source-kind {
  width: 100%;
}

.source-row {
  display: flex;
  gap: 6px;
}

.section-title {
  margin-top: 2px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.field-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}

.field-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.field-hint {
  font-size: var(--ydl-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-placeholder);
}

.pipeline-hint {
  margin: 0;
  font-size: var(--ydl-font-xs);
  line-height: 1.5;
  color: var(--el-text-color-placeholder);
}

.panel-queue {
  display: flex;
  flex-direction: column;
  min-height: 0;
  border: 1px solid var(--ydl-surface-border);
  border-radius: 8px;
  background: var(--ydl-surface);
  overflow: hidden;
}

.queue-head {
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 12px;
  border-bottom: 1px solid var(--ydl-surface-border);
}

.chip {
  padding: 1px 7px;
  border-radius: 4px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color-light);
}

.chip-active {
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

.chip-failed {
  color: var(--el-color-danger);
  background: var(--el-color-danger-light-9);
}

.queue-tools {
  display: flex;
  align-items: center;
  gap: 12px;
  margin-left: auto;
}

.queue-body {
  flex: 1 1 auto;
  min-height: 0;
}

.queue-table {
  height: 100%;
}

.cell-task {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.cell-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--el-text-color-primary);
}

.cell-spec {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
}

.cell-progress {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.cell-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.queue-foot {
  flex: 0 0 auto;
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 12px;
  border-top: 1px solid var(--ydl-surface-border);
}

.overall-bar {
  flex: 1 1 auto;
  min-width: 0;
}

.foot-text {
  flex: 0 0 auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.log-box {
  height: 100%;
  overflow-y: auto;
  padding: 4px 2px;
  font-family: var(--ydl-font-mono, monospace);
  font-size: var(--ydl-font-xs);
  line-height: 1.7;
}

.log-line {
  margin: 0;
  color: var(--el-text-color-regular);
  word-break: break-all;
}

.log-empty {
  margin: 0;
  color: var(--el-text-color-placeholder);
}
</style>
