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
import { hostApi } from "@/api/host";
import { isHostAvailable } from "@/api/web";
import { onHostEvent } from "@/api/bridge";
import { HostMessageNames, type WindowStatePayload } from "@/api/messages";
import { useThemeStore, type ThemeName } from "@/stores/theme";
import { useFontStore, FONT_SCALES, type FontScale } from "@/stores/font";
import { setLocale } from "@/locales";
import { mountTitlebarParticles } from "@/composables/useTitlebarParticles";

const props = defineProps<{
  /** 居中显示的标题（当前页面标题，由 App.vue 传入） */
  title: string;
  /** 页面说明：鼠标移入标题时以 tooltip 展示；为空则不显示 */
  description?: string;
  /** 收藏按钮是否显示（宿主给出：页面有落点 + 非系统页） */
  favoriteVisible?: boolean;
  /** 当前页是否已收藏（决定星标空心/实心） */
  favorited?: boolean;
  /** 收藏按钮的 title / aria-label（加入收藏 / 取消收藏 / 不可用提示） */
  favoriteLabel?: string;
  /** 收藏按钮禁用态（数据库未配置 / 提交中） */
  favoriteDisabled?: boolean;
}>();

const emit = defineEmits<{ (e: "toggle-favorite"): void }>();

const { t, locale } = useI18n();

/**
 * 设置入口（用户 2026-11-01：从侧栏「常用」分组迁到窗口右上角）。
 *
 * 🔴 为什么放页眉：设置是**应用级**动作（主题 / 语言 / 存储 / 快捷键都在里面），
 *    与窗口按钮同一层级，不该跟业务工具一起挤在侧栏里找。
 */
const router = useRouter();
const currentRoute = useRoute();

/** 当前是否已在设置页（用来点亮齿轮按钮） */
const onSettings = computed(() => currentRoute.path === "/settings");

/** 打开设置页（已在设置页时不动，避免重复 push 触发多余的路由跳转）。 */
function openSettings(): void {
  if (!onSettings.value) {
    void router.push("/settings");
  }
}

const theme = useThemeStore();
const font = useFontStore();

/**
 * 主题下拉：文案复用既有词条（shell.theme.*），不新增文案。
 *
 * 🔴 主题 / 字号 / 语言是「全局外观与语言」开关，位置固定在窗口页眉，
 *    不随页面级页头变化。
 * 🔴 三项图标统一用**自绘线性 SVG**（调色盘 / TT / 文A）：
 *    Element Plus 图标集没有这三个语义，MDL2 也没有「文A」，
 *    自绘可以保证三者同一笔画粗细、同一尺寸、跟随 currentColor 换肤。
 */
const THEME_OPTIONS: ReadonlyArray<{
  value: ThemeName;
  label: string;
  hint: string;
}> = [
  { value: "light", label: "shell.theme.light", hint: "shell.theme.lightHint" },
  { value: "dark", label: "shell.theme.dark", hint: "shell.theme.darkHint" },
  {
    value: "custom",
    label: "shell.theme.custom",
    hint: "shell.theme.customHint",
  },
  {
    value: "jinqiu",
    label: "shell.theme.jinqiu",
    hint: "shell.theme.jinqiuHint",
  },
];

/** 主题按钮的 tooltip：主题 + 当前主题名 */
const themeTip = computed(() => {
  const opt = THEME_OPTIONS.find((o) => o.value === theme.resolved);
  return `${t("shell.theme.title")}：${opt ? t(opt.label) : theme.resolved}`;
});

/** 字号码位文案（复用设置页词条 pages.settings.appearance.scale.*） */
function fontScaleLabel(value: FontScale): string {
  return t(`pages.settings.appearance.scale.${value}`);
}

/** 字号按钮的 tooltip：全局字号 + 当前档位 */
const fontTip = computed(
  () =>
    `${t("pages.settings.appearance.fontScale")}：${fontScaleLabel(font.scale)}`,
);

/** 响应主题切换（主题卡片点击） */
function onThemeCommand(value: string): void {
  theme.setTheme(value as ThemeName);
}

/** 响应字号切换 */
function onFontCommand(value: string): void {
  font.setScale(value as FontScale);
}

/** 语言按钮 tooltip：语言 + 当前语言名 */
const localeTip = computed(
  () => `${t("lang.switch")}：${locale.value === "en-US" ? "English" : "中文"}`,
);

/**
 * 语言直接切换（点一次在中 / 英之间来回切，不再弹下拉）。
 *
 * 🔴 按钮上的「文A」即状态标识，tooltip 里带当前语言名，不需要额外菜单。
 */
function toggleLocale(): void {
  setLocale(locale.value === "en-US" ? "zh-CN" : "en-US");
}

/**
 * 是否运行在桌面宿主内（浏览器直开为 false）。
 *
 * 🔴 最小化 / 最大化 / 关闭 与原生拖窗都是宿主能力：浏览器里渲染出来也点不动，
 *    比「有按钮但没反应」更糟。这里直接不渲染（方案 §7 的降级要有说明）。
 */
const nativeShell = isHostAvailable();

/** 窗口是否已最大化（决定第二个按钮画「最大化」还是「还原」） */
const isMaximized = ref(false);

/**
 * 字号下拉的可见性（受控）：用于支持 Esc 关闭。
 *
 * 🔴 el-dropdown 默认不响应 Esc（只有 popper 获得焦点时才会关），
 *    用户点开幕后按 Esc 通常没反应。这里用 v-model:visible 接管，
 *    全局 keydown 监听 Esc → 关掉所有已打开的下拉。
 */
const fontDropdownVisible = ref(false);

/** 主题卡片面板的可见性（受控）：同样支持 Esc 关闭 */
const themePanelVisible = ref(false);

/**
 * 全局 Esc 监听：关掉所有页眉里打开的下拉 / 面板。
 *
 * 🔴 挂在 window 上而不是组件根元素：下拉的 popper 是 teleport 到 body 的，
 *    组件内的 keydown 收不到它的按键；window 级监听才能覆盖。
 */
function onGlobalKeydown(event: KeyboardEvent): void {
  if (event.key !== "Escape") return;
  if (!fontDropdownVisible.value && !themePanelVisible.value) return;

  fontDropdownVisible.value = false;
  themePanelVisible.value = false;
}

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

  // 浏览器直开：没有原生窗口可拖，双击也不该「最大化」网页
  if (!nativeShell) return;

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

/**
 * 背景点阵的卸载函数（见 composables/useTitlebarParticles.ts）。
 *
 * 🔴 页眉背景点阵是纯装饰：随机分布、极慢呼吸、鼠标靠近时被推开并拉出细线。
 *    点画在 canvas 上而不是 CSS 伪元素 —— 位置/位移/连线每帧都在变，CSS 表达不了。
 */
let disposeTitlebarFx: (() => void) | null = null;

/** 页眉根元素（点阵的尺寸与配色都从它身上取） */
const titlebarRoot = ref<HTMLElement | null>(null);

/** 背景点阵画布 */
const fxCanvas = ref<HTMLCanvasElement | null>(null);

onMounted(async () => {
  // 窗口状态只对宿主有意义（浏览器没有窗口按钮），连桥接调用都省掉
  if (nativeShell) {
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
  }

  // Esc 关闭页眉下拉（字号 / 主题面板）
  window.addEventListener("keydown", onGlobalKeydown);

  // 背景点阵：画布与页眉都在位才挂（纯装饰，失败不影响功能）
  if (titlebarRoot.value && fxCanvas.value) {
    disposeTitlebarFx = mountTitlebarParticles(
      titlebarRoot.value,
      fxCanvas.value,
    );
  }
});

onBeforeUnmount(() => {
  disposeTitlebarFx?.();
  disposeTitlebarFx = null;

  unsubscribe?.();
  unsubscribe = null;

  window.removeEventListener("keydown", onGlobalKeydown);
});
</script>

<template>
  <!--
    🔴 按下空白处 → 宿主原生拖窗（见 onTitlebarMouseDown）；双击 → 最大化/还原。
    🔴 标题用 props.title（不自己解析路由），与页签、页面标题区保持同一来源。
    🔴 外层 .titlebar-shell 只负责「沿轮廓投影」：clip-path 会把自身投影一起裁掉，
       所以投影必须由外层用 filter: drop-shadow 生成，凹槽边缘才看得清。
  -->
  <div class="titlebar-shell">
    <header
      ref="titlebarRoot"
      class="titlebar"
      @mousedown="onTitlebarMouseDown"
    >
      <!--
        背景点阵（用户 2026-11-01）：随机分布的淡点 + 鼠标邻近响应（推开 / 提亮 / 拉细线）。
        🔴 铺满页眉、z-index: 0，被 .titlebar 的 clip-path 一并裁出底边凹槽轮廓；
           pointer-events: none —— 按下仍落在 header 上，拖窗行为完全不受影响。
      -->
      <canvas ref="fxCanvas" class="titlebar__fx" aria-hidden="true"></canvas>

      <div class="titlebar__brand">
        <span class="yd-glyph titlebar__logo">&#xE7B8;</span>
        <!-- 品牌名（参考图左上的产品标识）：复用 shell.native.appTitle 词条，不新增文案 -->
        <span class="titlebar__brand-name">{{
          t("shell.native.appTitle")
        }}</span>
      </div>

      <!--
        🔴 页面说明不再单独占一行，改为 hover 标题时的 tooltip：
           内容区省下整行高度，说明在需要时才出现（见 App.vue 的 pageDescription）。
        🔴 Fluent 页眉：底边中央向下**凹槽**（照搬参考图 / win-titlebar.html 的
           clip-path 轮廓）—— 两侧平直、斜切下沉、中间一段下沉到底、再斜切回升。
           标题就在凹槽正上方的「主体」区域里居中。
      -->
      <div class="titlebar__title-wrap">
        <el-tooltip
          v-if="props.description"
          :content="props.description"
          placement="bottom"
          :show-after="400"
        >
          <div class="titlebar__title">{{ props.title }}</div>
        </el-tooltip>
        <div v-else class="titlebar__title">{{ props.title }}</div>
      </div>

      <div class="titlebar__actions">
        <!--
          收藏（2026-10-30 用户需求：移到页眉操作区第一位）。
          🔴 星标字形 = MDL2 E734（FavoriteStar）/ E735（FavoriteStarFill），
             同一对码位实现「空心/实心」；状态与提交逻辑都在 App.vue。
          🔴 class 沿用 .titlebar__btn —— 鼠标按下被拖窗逻辑忽略（见
             onTitlebarMouseDown），点击不会触发拖窗。
        -->
        <button
          v-if="props.favoriteVisible"
          type="button"
          class="titlebar__btn titlebar__btn--favorite"
          :class="{ 'is-favorited': props.favorited }"
          :title="props.favoriteLabel"
          :aria-label="props.favoriteLabel"
          :aria-pressed="props.favorited"
          :disabled="props.favoriteDisabled"
          @click="emit('toggle-favorite')"
        >
          <span class="yd-glyph titlebar__favorite-glyph">
            {{ props.favorited ? "\uE735" : "\uE734" }}
          </span>
        </button>

        <!--
          全局外观开关（原在内容区页头）：只显示图标，点击开下拉。
          🔴 按钮沿用 .titlebar__btn，按下事件因此被拖窗逻辑忽略（见 onTitlebarMouseDown）。
        -->
        <div class="titlebar__tools">
          <!--
            主题：点击弹出**卡片面板**（每张卡片带一块缩略图预览）。
            🔴 不用 dropdown：主题是「挑一套视觉」，需要看得见效果，纯文字菜单表达不了。
          -->
          <el-popover
            placement="bottom-end"
            :width="252"
            trigger="click"
            popper-class="yd-theme-panel"
            v-model:visible="themePanelVisible"
          >
            <template #reference>
              <button
                type="button"
                class="titlebar__btn titlebar__btn--tool"
                :title="themeTip"
                :aria-label="themeTip"
              >
                <!-- 主题：调色盘（对应参考图里的「颜色」图标） -->
                <svg
                  class="titlebar__icon titlebar__icon--palette"
                  viewBox="0 0 16 16"
                  aria-hidden="true"
                >
                  <path
                    d="M8.1 1.7c-3.6 0-6.5 2.6-6.5 5.9 0 3.3 2.9 5.9 6.5 5.9.8 0 1.3-.5 1.3-1.2 0-.3-.1-.6-.3-.9-.2-.3-.3-.5-.3-.8 0-.6.5-1.1 1.2-1.1h1.4c2 0 3.6-1.6 3.6-3.5 0-2.6-3-4.3-6.9-4.3Z"
                    fill="none"
                    stroke="currentColor"
                    stroke-width="1.35"
                    stroke-linejoin="round"
                  />
                  <circle cx="5.2" cy="7.4" r=".95" fill="currentColor" />
                  <circle cx="8" cy="4.9" r=".95" fill="currentColor" />
                  <circle cx="10.2" cy="7" r=".95" fill="currentColor" />
                </svg>
              </button>
            </template>

            <div class="yd-theme-panel__grid">
              <button
                v-for="opt in THEME_OPTIONS"
                :key="opt.value"
                type="button"
                class="yd-theme-card"
                :class="[
                  `yd-theme-card--${opt.value}`,
                  { 'is-active': theme.resolved === opt.value },
                ]"
                :title="t(opt.hint)"
                @click="onThemeCommand(opt.value)"
              >
                <!-- 缩略图：一条页眉 + 一块侧栏 + 一块内容，用该主题的三色画出来 -->
                <span class="yd-theme-card__thumb" aria-hidden="true">
                  <span class="yd-theme-card__thumb-bar" />
                  <span class="yd-theme-card__thumb-body">
                    <span class="yd-theme-card__thumb-aside" />
                    <span class="yd-theme-card__thumb-main" />
                  </span>
                </span>
                <span class="yd-theme-card__name">{{ t(opt.label) }}</span>
              </button>
            </div>
          </el-popover>

          <el-dropdown
            trigger="click"
            @command="onFontCommand"
            v-model:visible="fontDropdownVisible"
          >
            <button
              type="button"
              class="titlebar__btn titlebar__btn--tool"
              :title="fontTip"
              :aria-label="fontTip"
            >
              <!-- 字号：大小两个 T（对应参考图里的「字体大小」图标） -->
              <svg
                class="titlebar__icon"
                viewBox="0 0 16 16"
                aria-hidden="true"
              >
                <path
                  d="M1.9 3.5h5.4M4.6 3.5v9.9M9.3 6.6h4.8M11.7 6.6v6.8"
                  fill="none"
                  stroke="currentColor"
                  stroke-width="1.5"
                  stroke-linecap="round"
                />
              </svg>
            </button>
            <template #dropdown>
              <el-dropdown-menu class="yd-tool-menu">
                <el-dropdown-item
                  v-for="scale in FONT_SCALES"
                  :key="scale.value"
                  :command="scale.value"
                  class="yd-tool-menu__item"
                  :class="{ 'is-active': font.scale === scale.value }"
                >
                  <span class="yd-tool-menu__label">{{
                    fontScaleLabel(scale.value)
                  }}</span>
                  <span class="yd-tool-menu__hint">{{ scale.base }}px</span>
                </el-dropdown-item>
              </el-dropdown-menu>
            </template>
          </el-dropdown>

          <!-- 语言：点一下直接在中 / 英之间切换（不弹菜单） -->
          <button
            type="button"
            class="titlebar__btn titlebar__btn--tool shell__lang-btn"
            :title="localeTip"
            :aria-label="localeTip"
            @click="toggleLocale"
          >
            <!--
              语言：「文A」字符标记（对应参考图里的「语言」图标）。
              🔴 Element Plus / MDL2 都没有这枚语义，用 SVG <text> 直接排字：
                 「文」走中文字体、「A」走拉丁字形，与系统语言图标观感一致。
            -->
            <svg
              class="titlebar__icon titlebar__icon--text"
              viewBox="0 0 20 16"
              aria-hidden="true"
            >
              <text x="10" y="12.3" text-anchor="middle">文A</text>
            </svg>
          </button>

          <!--
            设置（用户 2026-11-01）：从侧栏「常用」分组迁到窗口右上角。
            🔴 字形用 MDL2 E713（Setting），与原先侧栏里那枚图标同码位，
               用户不至于"设置不见了"。
          -->
          <button
            type="button"
            class="titlebar__btn titlebar__btn--tool titlebar__btn--settings"
            :class="{ 'is-active': onSettings }"
            :title="t('pages.routeTitles.settings')"
            :aria-label="t('pages.routeTitles.settings')"
            :aria-pressed="onSettings"
            @click="openSettings"
          >
            <span class="yd-glyph titlebar__glyph">&#xE713;</span>
          </button>
        </div>

        <!--
          窗口按钮（最小化 / 最大化 / 关闭）是宿主能力：浏览器直开不渲染，
          否则会出现「有按钮但点了没反应」的假控件。
        -->
        <template v-if="nativeShell">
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
        </template>
      </div>
    </header>
  </div>
</template>

<style scoped lang="scss">
// 页眉外壳：唯一职责是「沿页眉轮廓投影」。
// 🔴 clip-path 会把元素自身的 box-shadow 一起裁掉，投影只能由**外层**元素
//    用 filter: drop-shadow 生成 —— 这样凹槽的下沉轮廓才会出现一道淡阴影，
//    否则页眉与浅色背景几乎同色，凹槽第一眼看不出来。
.titlebar-shell {
  flex: none;
  filter: drop-shadow(0 1px 3px var(--ydl-header-shadow));
}

.titlebar {
  position: relative;
  display: grid;
  flex: none;
  grid-template-columns: 1fr auto 1fr;
  align-items: center;
  // 高度 = 标题栏主体 + 底边中央的下沉深度（照搬参考图的几何关系）
  height: calc(var(--ydl-titlebar-height) + var(--ydl-titlebar-sink));
  // padding-bottom 抵消下沉深度：标题、品牌、窗口按钮仍在「主体」区域内垂直居中
  padding: 0 var(--ydl-space-3) var(--ydl-titlebar-sink) var(--ydl-space-4);
  user-select: none;

  // —— Fluent 页眉：横跨全宽的浅白亚克力面板 ——
  // 三层：两端压一档冷灰（让中央的亮成立）→ 中央纯白柔光 → 半透明亚克力底。
  // 🔴 高光锚点取 42% 高度：页眉内容区（不含凹槽下沉）的视觉中心，
  //    锚在 0% 会让最亮处压在上边缘，看起来像「顶部一条白边」而不是中间高光。
  background:
    linear-gradient(
      90deg,
      var(--ydl-header-edge) 0%,
      transparent 18%,
      transparent 82%,
      var(--ydl-header-edge) 100%
    ),
    radial-gradient(
      ellipse 34% 180% at 50% 42%,
      var(--ydl-header-glow) 0%,
      transparent 72%
    ),
    var(--ydl-glass-header-bg);
  backdrop-filter: blur(30px) saturate(1.6);
  -webkit-backdrop-filter: blur(30px) saturate(1.6);
  // 顶端一条极淡亮边（Fluent 的「面板高光」；clip-path 会裁掉外投影，
  // 内阴影不受影响，所以明暗层次由这条内高光承担）
  box-shadow: inset 0 1px 0 var(--ydl-glass-header-line);

  // 底边轮廓（照搬 win-titlebar.html）：
  //   两侧平直 → 左斜切下沉 → 中央凹槽（下沉到底） → 右斜切回升 → 两侧平直。
  // 🔴 用 clip-path 而不是伪元素拼接：一块实体形状即可，缩放不会变形。
  clip-path: polygon(
    0 0,
    100% 0,
    100% calc(100% - var(--ydl-titlebar-sink)),
    calc(
        50% + var(--ydl-titlebar-notch-width) / 2 +
          var(--ydl-titlebar-notch-slope)
      )
      calc(100% - var(--ydl-titlebar-sink)),
    calc(50% + var(--ydl-titlebar-notch-width) / 2) 100%,
    calc(50% - var(--ydl-titlebar-notch-width) / 2) 100%,
    calc(
        50% - var(--ydl-titlebar-notch-width) /
          2 - var(--ydl-titlebar-notch-slope)
      )
      calc(100% - var(--ydl-titlebar-sink)),
    0 calc(100% - var(--ydl-titlebar-sink))
  );
}

.titlebar__brand {
  display: flex;
  grid-column: 1;
  align-items: center;
  justify-self: start;
  gap: var(--ydl-space-2);
  // 允许收缩：网格列的 min-width 默认是 min-content，长品牌名会把居中标题挤偏
  min-width: 0;
}

// 背景点阵画布：铺满页眉、在内容之下（z-index 见下），不吃鼠标事件
.titlebar__fx {
  position: absolute;
  inset: 0;
  z-index: 0;
  pointer-events: none;
}

// 三列内容抬到点阵之上（点阵是绝对定位，会盖在静态定位的 grid 子项上面）
.titlebar__brand,
.titlebar__title-wrap,
.titlebar__actions {
  position: relative;
  z-index: 1;
}

.titlebar__logo {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 24px;
  height: 24px;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-inverted);
  background: var(--el-color-primary);
  border-radius: var(--ydl-radius-md);
  box-shadow: var(--ydl-shadow-1);
}

// 品牌名：参考图左上的「产品名」位；窄窗口隐藏，把宽度让给居中标题
.titlebar__brand-name {
  overflow: hidden;
  font-size: var(--ydl-font-sm);
  font-weight: var(--ydl-weight-medium);
  color: var(--ydl-text-regular);
  text-overflow: ellipsis;
  white-space: nowrap;
}

@media (max-width: 720px) {
  .titlebar__brand-name {
    display: none;
  }
}

// 标题容器：居中摆放（左右两列都是 1fr，中间的 auto 列天然居中）
.titlebar__title-wrap {
  display: flex;
  grid-column: 2;
  // 🔴 显式撑满页眉内容区（height 已扣掉凹槽下沉），再在自身内部垂直居中 ——
  //    不依赖 grid 的 align-items 推断，标题在任何字号档位下都严格居中。
  align-self: stretch;
  align-items: center;
  justify-content: center;
  min-width: 0;
  max-width: 52vw;
  padding: 0 var(--ydl-space-2);
}

.titlebar__title {
  overflow: hidden;
  // 标题只比正文大一档（15px @ 标准字号）：页眉是「标签条」，不是内容标题，
  // 再大就会压过下方的页面标题，与浅蓝底也不协调。
  font-size: calc(var(--ydl-font-base) + 1px);
  font-weight: var(--ydl-weight-semibold);
  // 字色走语义层主文本色：与全站标题同一调子（不采用原型稿里的深蓝）
  color: var(--ydl-text-primary);
  text-overflow: ellipsis;
  white-space: nowrap;
  // 🔴 不能给 pointer-events: none —— 说明走 hover tooltip，需要命中标题本身
  cursor: default;
  padding-top: 15px;
}

.titlebar__actions {
  // 🔴 必须显式指定列：标题组在中间列，右侧按钮落在第三列。
  display: flex;
  grid-column: 3;
  gap: 2px;
  align-items: center;
  justify-self: end;
}

// 全局开关（主题 / 字号 / 语言）：三枚图标按钮，与窗口按钮之间留一条细分隔线
.titlebar__tools {
  display: flex;
  gap: 2px;
  align-items: center;
  padding-right: 6px;
  margin-right: var(--ydl-space-1);
  // 分隔线用玻璃层的通用分隔色：页眉亮边色太浅，做分组线几乎看不见
  border-right: 1px solid var(--ydl-glass-divider);
}

// 工具按钮：比窗口按钮窄一档的圆角方钮，图标用 SVG（Element Plus 图标）
// 🔴 用复合选择器提权：基础 .titlebar__btn 定义在后，单类同权会被它覆盖。
.titlebar__btn.titlebar__btn--tool {
  width: 30px;
  height: 30px;
  font-size: var(--ydl-font-md);
  color: var(--ydl-text-secondary);

  &:hover {
    color: var(--el-color-primary);
  }
}

// 工具按钮的图标：统一 16px 方框、描边跟随 currentColor
// 🔴 为什么是 16 而不是 15：调色盘内部有 3 个色点，15px 下抗锯齿会把点与描边糊成一块；
//    16px 是「点之间仍留 ≥1px 空白」的最小尺寸。
.titlebar__icon {
  width: 16px;
  height: 16px;
  fill: none;
  stroke: currentColor;
  stroke-linecap: round;
  stroke-linejoin: round;
}

// 调色盘：内部有 3 个色点，必须比另两枚放大一档，否则 1x 屏幕下点与描边会糊成一块
.titlebar__icon--palette {
  width: 18px;
  height: 18px;
}

// 语言按钮是文字图标（文A）：SVG <text> 填充 currentColor，不用描边
.titlebar__icon--text {
  width: 20px;
  height: 16px;
  font-size: 11.5px;
  font-weight: var(--ydl-weight-semibold);
  letter-spacing: -0.4px;
  fill: currentColor;
  stroke: none;
}

// 设置按钮是 MDL2 字形（不是 SVG），单独给字号；与另两枚图标视觉等重
.titlebar__glyph {
  font-size: 14px;
  line-height: 1;
}

// 设置按钮在当前页时点亮：主色字形 + 淡主色底（与侧栏选中项同一套语义）
.titlebar__btn.titlebar__btn--settings.is-active {
  color: var(--el-color-primary);
  background: var(--el-color-primary-light-9);
}

/**
 * 窗口按钮：Fluent 圆角方钮（40×30），与页眉的圆角语言一致。
 * 🔴 必须 no-drag：否则点击被拖拽区吞掉，按钮完全没反应。
 */
.titlebar__btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 40px;
  height: 30px;
  padding: 0;
  // 🔴 这是**图标字号**不是正文，不受「正文最小 13px」约束 ——
  //    设成 13px 会比系统窗口按钮明显大一圈。
  font-size: 10px;
  line-height: 1;
  color: var(--ydl-text-regular);
  cursor: default;
  background: transparent;
  border: 0;
  border-radius: var(--ydl-radius-md);

  transition: background-color var(--ydl-dur-instant) var(--ydl-ease-standard);

  &:hover {
    background: var(--el-fill-color);
  }

  &:active {
    background: var(--el-fill-color-dark);
  }

  &:focus-visible {
    outline: var(--ydl-focus-ring);
    outline-offset: calc(var(--ydl-focus-offset) * -1);
  }
}

// 收藏星标（页眉操作区第一位）：图标字号大一号才像「可点的主操作」；
// 已收藏常显主色，未收藏跟随常规文字色，hover 主色引导
.titlebar__btn--favorite {
  .titlebar__favorite-glyph {
    font-size: 14px;
    color: var(--ydl-text-regular);
    transition: color var(--ydl-dur-instant) var(--ydl-ease-standard);
  }

  &:hover .titlebar__favorite-glyph {
    color: var(--el-color-primary);
  }

  &.is-favorited .titlebar__favorite-glyph {
    color: var(--el-color-primary);
  }

  &:disabled .titlebar__favorite-glyph {
    color: var(--ydl-text-disabled);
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

