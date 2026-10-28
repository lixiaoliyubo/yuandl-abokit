<script setup lang="ts">
/**
 * 前端自绘标题栏（窗口客户区最顶部一条）。
 *
 * 为什么由前端画：
 * 原生标题栏是 WPF 最后一块"不跟随前端主题"的区域，且与整体视觉（圆角、
 * 字重、按钮 hover）割裂。宿主已把 `WindowChrome.CaptionHeight` 置 0，
 * 窗口客户区全部交给 WebView2，这条即成为唯一的标题栏。
 *
 * 🔴 拖动：整条 `-webkit-app-region: drag`（WebView2 原生支持，行为等同
 *    HTCAPTION：按住拖窗、双击最大化、贴边分屏都由系统完成）。
 * 🔴 可点击元素必须显式 `no-drag`，否则按下事件被拖拽吞掉 —— 这是自定义
 *    标题栏最常见的翻车点。
 * 🔴 窗口按钮走既有 `native.windowAction` 桥接；状态由宿主 `window.state`
 *    事件推送（用户还能用 Win+↑ / 双击标题栏改变状态，前端无从感知）。
 */
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { useI18n } from "vue-i18n";
import { hostApi } from "@/api/host";
import { onHostEvent } from "@/api/bridge";
import { HostMessageNames, type WindowStatePayload } from "@/api/messages";

const props = defineProps<{
  /** 居中显示的标题（当前页面标题，由 App.vue 传入） */
  title: string;
  /** 页面说明：鼠标移入标题时以 tooltip 展示；为空则不显示 */
  description?: string;
}>();

const { t } = useI18n();

/** 窗口是否已最大化（决定第二个按钮画「最大化」还是「还原」） */
const isMaximized = ref(false);

/** 窗口按钮的语义标签（读屏 + tooltip） */
const maximizeLabel = computed(() =>
  isMaximized.value ? t("shell.native.restore") : t("shell.native.maximize"),
);

/**
 * 执行窗口动作。
 *
 * 宿主可能尚未连接（浏览器预览），此时桥接调用会抛错 —— 标题栏不该因此报错，
 * 静默忽略并留一条控制台警告即可。
 */
async function runWindowAction(
  action: "minimize" | "toggleMaximize" | "hideToTray",
): Promise<void> {
  try {
    const result = await hostApi.native.windowAction(action);
    isMaximized.value = result.isMaximized;
  } catch (error) {
    console.warn(`[TitleBar] 窗口动作 ${action} 失败（已忽略）：`, error);
  }
}

/**
 * 双击检测状态。
 *
 * 🔴 为什么自己记时间戳而不用 `@dblclick`：拖窗走宿主模态循环，
 *    鼠标抬起被系统消费，页面大概率收不到 click/dblclick —— 只能按
 *    「两次 mousedown 间隔 < 400ms」自己判定。
 */
let lastMouseDownAt = 0;

/**
 * 标题栏按下左键 → 请宿主走系统原生拖窗；同一位置快速两次 → 最大化 / 还原。
 *
 * 🔴 不用 CSS `app-region: drag`：那样整片区域的鼠标事件不再派发给页面
 *    （按钮以外的交互全失效），且不同 WebView2 运行时版本行为不一致 ——
 *    实测在本机表现为"完全拖不动"。改由宿主执行
 *    ReleaseCapture + WM_NCLBUTTONDOWN(HTCAPTION)，这是系统原生拖窗路径。
 */
function onTitlebarMouseDown(event: MouseEvent): void {
  if (event.button !== 0) return;
  // 按钮等交互元素自己处理点击，不触发拖窗
  if ((event.target as HTMLElement).closest(".titlebar__btn")) return;

  const now = Date.now();
  if (now - lastMouseDownAt < 400) {
    lastMouseDownAt = 0;
    void runWindowAction("toggleMaximize");
    return;
  }
  lastMouseDownAt = now;

  void hostApi.native.startWindowDrag().catch((error: unknown) => {
    console.warn("[TitleBar] 启动拖动失败（已忽略）：", error);
  });
}

/** 订阅宿主推送的窗口状态；返回取消函数 */
let unsubscribe: (() => void) | null = null;

onMounted(async () => {
  // 首次挂载没有事件可等（刷新页面后宿主不会重发），主动读一次
  try {
    const state = await hostApi.native.getWindowState();
    isMaximized.value = state.isMaximized;
  } catch (error) {
    console.warn("[TitleBar] 读取窗口状态失败（按未最大化处理）：", error);
  }

  unsubscribe = onHostEvent<WindowStatePayload>(
    HostMessageNames.WindowState,
    (payload) => {
      isMaximized.value = payload.isMaximized;
    },
  );
});

onBeforeUnmount(() => {
  unsubscribe?.();
  unsubscribe = null;
});
</script>

<template>
  <!--
    🔴 按下空白处 → 宿主原生拖窗（见 onTitlebarMouseDown）；双击 → 最大化/还原。
    🔴 标题用 props.title（不自己解析路由），与页签、页面标题区保持同一来源。
  -->
  <header class="titlebar" @mousedown="onTitlebarMouseDown">
    <div class="titlebar__brand">
      <span class="yd-glyph titlebar__logo">&#xE7B8;</span>
    </div>

    <!--
      🔴 页面说明不再单独占一行，改为 hover 标题时的 tooltip：
         内容区省下整行高度，说明在需要时才出现（见 App.vue 的 pageDescription）。
    -->
    <el-tooltip
      v-if="props.description"
      :content="props.description"
      placement="bottom"
      :show-after="400"
    >
      <div class="titlebar__title">{{ props.title }}</div>
    </el-tooltip>
    <div v-else class="titlebar__title">{{ props.title }}</div>

    <div class="titlebar__actions">
      <button
        type="button"
        class="titlebar__btn"
        :aria-label="t('shell.native.minimize')"
        :title="t('shell.native.minimize')"
        @click="runWindowAction('minimize')"
      >
        <span class="yd-glyph">&#xE921;</span>
      </button>

      <button
        type="button"
        class="titlebar__btn"
        :aria-label="maximizeLabel"
        :title="maximizeLabel"
        @click="runWindowAction('toggleMaximize')"
      >
        <span class="yd-glyph">{{ isMaximized ? "\uE923" : "\uE922" }}</span>
      </button>

      <button
        type="button"
        class="titlebar__btn titlebar__btn--close"
        :aria-label="t('shell.native.close')"
        :title="t('shell.native.close')"
        @click="runWindowAction('hideToTray')"
      >
        <span class="yd-glyph">&#xE8BB;</span>
      </button>
    </div>
  </header>
</template>

<style scoped lang="scss">
.titlebar {
  position: relative;
  display: grid;
  flex: none;
  grid-template-columns: 1fr auto 1fr;
  align-items: center;
  height: var(--yd-titlebar-height);
  padding-left: var(--yd-space-3);
  user-select: none;
  // 透明：与下方页签行同底色（.shell 的页面底色），避免标题栏自成一条白带
  background: transparent;
}

.titlebar__brand {
  display: flex;
  grid-column: 1;
  align-items: center;
  justify-self: start;
  gap: var(--yd-space-2);
}

.titlebar__logo {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-inverted);
  background: var(--el-color-primary);
  border-radius: var(--yd-radius-sm);
}

.titlebar__title {
  // 🔴 绝对居中，而不是靠网格 1fr|auto|1fr —— 左侧有 12px 内边距、右侧按钮贴边，
  //    两侧不等宽时网格中心会整体右偏（实测偏 6px）。绝对定位以整条标题栏为基准。
  position: absolute;
  left: 50%;
  max-width: 46vw;
  overflow: hidden;
  font-size: var(--yd-font-sm);
  font-weight: var(--yd-weight-medium);
  color: var(--yd-text-regular);
  text-overflow: ellipsis;
  white-space: nowrap;
  // 🔴 不能给 pointer-events: none —— 说明走 hover tooltip，需要命中标题本身
  cursor: default;
  transform: translateX(-50%);
}

.titlebar__actions {
  // 🔴 必须显式指定列：标题是绝对定位、不占网格单元，若让它自然排布，
  //    三个窗口按钮会落进中间的 auto 列 —— 实测就是"按钮堆在标题上"。
  display: flex;
  grid-column: 3;
  justify-self: end;
  height: 100%;
}

/**
 * 窗口按钮：与系统窗口按钮同规格（宽 46px、占满标题栏高度）。
 * 🔴 必须 no-drag：否则点击被拖拽区吞掉，按钮完全没反应。
 */
.titlebar__btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 46px;
  height: 100%;
  padding: 0;
  // 🔴 与原生标题栏按钮对齐：App.xaml 的 WindowButtonStyle 用 Segoe MDL2 + 10 号
  //    （见 WindowButtonStyle 的 FontSize=10）。这里是**图标字号**不是正文，
  //    不受「正文最小 13px」约束 —— 设成 13px 会比系统按钮明显大一圈。
  font-size: 10px;
  line-height: 1;
  color: var(--yd-text-regular);
  cursor: default;
  background: transparent;
  border: 0;

  transition: background-color var(--yd-dur-instant) var(--yd-ease-standard);

  &:hover {
    background: var(--el-fill-color);
  }

  &:active {
    background: var(--el-fill-color-dark);
  }

  &:focus-visible {
    outline: var(--yd-focus-ring);
    outline-offset: calc(var(--yd-focus-offset) * -1);
  }
}

// 关闭按钮：hover 用危险色（与系统窗口按钮一致，且不唯颜色 —— 位置固定在最右）
.titlebar__btn--close:hover {
  color: var(--el-text-color-inverted);
  background: var(--el-color-danger);
}

.titlebar__btn--close:active {
  background: var(--el-color-danger-dark-2);
}
</style>
