<!--
  工具：设置（菜单：未入菜单（隐藏页））
  路由：/settings
  前后端链路：hostApi.native、hostApi.file、@/api/bridge、@/api/web
-->

<script setup lang="ts">
/**
 * 应用设置。
 * ## 配置的唯一落点与唯一读写通道
 *   - 落点：**一个** `appsettings.json`（宿主侧 `Services/Config/AppSettingsStore`）；
 *     实际路径 = `%APPDATA%\Yuandl.AboKit\appsettings.json`（构建产物目录里的那份只是
 *     首次运行的默认值种子，`Clean/重新生成` 会覆盖它，所以**可写落点必须与构建解耦**）；
 *     界面右上角显示的路径就是它，旁边有「打开配置文件」。
 *   - 通道：`native.GetAppSettings` / `native.SaveAppSettings`（前端只走这两个）。
 *
 * ## 能力边界（见宿主 `NativeBridge.Settings.cs` / `AppSettingsStore`）
 * | 段 | 读 | 写 |
 * | --- | --- | --- |
 * | `App` / `Features` / `Ffmpeg` / `Adb` / `Music` | 整树 | 按键合并 |
 * | `Database` / `AiApiKeys` | **整树（含明文口令 / 密钥）** | 按键合并 |
 * | `AiProviders`（自定义供应商） | 由 `ListAiProviders` 从注册表给 | 按键合并 |
 *
 * 本页是 `appsettings.json` 的**唯一视图**：文件里存的是什么，界面就显示什么 ——
 * 数据库连接串与 AI Key 也**回显原值**：
 * 本应用是本机桌面程序，宿主与页面同机同用户，配置文件本来就是该用户可读可写的普通文件，
 * 挡住值只让表单变成半盲的（"连接串看不到、Key 只有掩码"），不增加任何安全性。
 *
 * 随之而来的纪律：这些原值**只许出现在 `GetAppSettings` 的返回里** ——
 * 不许进日志、错误提示或事件回推（数据库那份已有现成的脱敏描述 `AppDatabase.Description`）。
 *
 * 保存语义：**与快照差异比对**（没动过的键不提交）。对象段是按键合并，
 * 所以"没动"就等于"不碰"；清空一个 Key 才是显式删除（写 `null`）。
 * 这样即使页面某处漏读了值，也不会把文件里的其它键误删。
 *
 * ## 工具路径段：两种写法都认（且读写同形）
 * `Ffmpeg` / `Adb` 是"路径型"段，文件里可能是**标准形态** `{ "Path": "…" }`，
 * 也可能是手写更顺的**简写** `"Ffmpeg": "…"`。
 * 读：两种都取（`readToolPath`）；写：**按文件中的写法**回写，不擅自把简写改成对象形态。
 *
 * 简写形态必须一并支持：只认 `{ Path }` 会让简写下两个输入框恒为空，
 * 且保存时 `{ ...字符串 }` 会把该段展开成 `{"0":"D","1":":",…}` 的垃圾对象（整段替换，原文一并丢）。
 * 宿主侧 `FFmpegLocator` / `AdbSession` 同步两种都认（`AppSettingsFile.ReadPathValue`），
 * 否则界面填好了、功能页依旧找不到 exe。
 *
 * 负向测试：`tools/_probe-settings-load.mjs` —— 简写 / 对象 / 清空 / 脏值四组写法矩阵，
 * 并断言能贯通到 `FFConverterProbe` / `AdbGetSnapshot`。改坏任一分支它必红。
 *
 * ## 卡片（可折叠，折叠状态落 `App:SettingsCollapsed`）
 * 通用 → 桌面日历挂件 → 外观 → 功能开关 → 工具路径 → AI 模型配置 → 云音乐 → 数据库配置 → 关于。
 *
 * 桌面日历挂件卡：钉住开关 / 尺寸档位 / 启动显示。
 * 状态**不走 appsettings.json** —— 挂件偏好单独落 `calendar-widget.json`，
 * 读写走 `calendarWidget.*`（与挂件右键菜单共用同一份宿主偏好）；所以这张卡
 * 不参与本页的「保存」按钮，开关拨上去即写盘即生效。
 *
 * 折叠状态也进 `appsettings.json`（设置页的所有配置统一落 appsettings.json）：
 * 读来自 `GetAppSettings` 的 `App:SettingsCollapsed`，写走
 * `SaveAppSettings({ App: { SettingsCollapsed } })`（对象段按键合并，只动这一个键）。
 *
 * ## AI 模型配置
 * 供应商清单是**数据**（宿主 `AiProviderRegistry`）：内置 4 家 + 用户自定义项
 * （GLM / Kimi / MiniMax / 豆包 Seed / OpenAI / 任意 OpenAI 兼容端点）。
 * 每项含：供应商、API Key（旁挂「测试连接」）、模型名称。
 *
 * ## 云音乐
 * 只配一个「接口地址」（`Music:CloudApiBaseUrl`），即服务的**根地址**
 * （如 `http://localhost:5050`，不含路径）；控制器会拼成
 * `GET {地址}/api/search?keyword=关键字&page=页码`。搜索结果里已内联
 * `mp3Url`（音频直链）与 `lrcText`（LRC 歌词），无需再取第二次。
 * 不给保存时自动探测：连通性由用户点「测试连接」显式触发（探测本身要真实搜一次）。
 */

import { ArrowRight, Check, Connection, CopyDocument, Delete, DocumentChecked, Expand, Fold, FolderOpened, Plus, Refresh, RefreshLeft } from "@element-plus/icons-vue";

import { calendarWidget, hostApi, isDomainAvailable } from "@/api/host";
import { formatHostError, onHostEvent } from "@/api/bridge";
import { HostMessageNames, type UpdateInstallProgressPayload } from "@/api/messages";
import { searchPlaces } from "@/utils/weather";
import type { WeatherPlace } from "@/utils/weather";
import { useFontStore, FONT_SCALES } from "@/stores/font";
import { useDensityStore, TABLE_DENSITIES } from "@/stores/density";
import { useDependencyGuard } from "@/composables/useDependencyGuard";
import { copyText } from '@/api/web'
import type {
  AboutInfo,
  AiConnectTestResult,
  AiProviderEntry,
  AiProviderTemplate,
  AppSettingsResult,
  CalendarWidgetPreset,
  CalendarWidgetState,
  DatabaseTestResult,
  ToolPathCheckResult,
} from "@/types/host";
defineOptions({ name: "settings" });

const { t, te, locale } = useI18n();

const nativeBridgeAvailable = isDomainAvailable("native");
const fileBridgeAvailable = isDomainAvailable("file");

/* 全局字号（原「全局字号设置」独立页并入；localStorage 持久化，与 appsettings 无关） */
const font = useFontStore();
/* 表格密度（紧凑/正常/宽松；localStorage 持久化，与字号档正交） */
const density = useDensityStore();

/**
 * 把宿主返回的「结果文本」渲染成当前语言。
 *
 * 宿主优先给 `messageKey`（界面文案归前端）；只给 `message` 时那是
 *    外部 API 的错误或异常原文 —— 属数据，原样显示，不翻译。
 */
function resultText(
  result:
    | {
        message?: string | null;
        messageKey?: string | null;
        messageParams?: Record<string, string | number> | null;
      }
    | null
    | undefined,
): string {
  if (!result) {
    return "";
  }

  if (result.messageKey && te(result.messageKey)) {
    return t(result.messageKey, result.messageParams ?? {});
  }

  return result.message ?? "";
}

/**
 * 字号档位 → 显示名（走词条，切语言自动重算）。
 *
 * `FONT_SCALES` 在共享 store 里（`src/stores/font.ts`），它的 `label` 是中文常量。
 *    那份常量属于共享层，别处也可能引用 —— **不改它**，
 *    在本页自建一份「档位 → 词条」的显示名映射。
 */
const fontScaleLabels = computed<Record<string, string>>(() => ({
  sm: t("pages.settings.appearance.scale.sm"),
  md: t("pages.settings.appearance.scale.md"),
  lg: t("pages.settings.appearance.scale.lg"),
}));

/** 密度档位 → 显示名（走词条，切语言自动重算；与字号映射同一套做法）。 */
const densityLabels = computed<Record<string, string>>(() => ({
  compact: t("pages.settings.appearance.density.compact"),
  normal: t("pages.settings.appearance.density.normal"),
  loose: t("pages.settings.appearance.density.loose"),
}));

/**
 * 列表连接符 —— 中文用「、」，英文用「, 」。
 *
 * 只用于**分隔展示项**（保存的段名、模型清单），项本身是数据。
 */
function joinList(items: string[]): string {
  return items.join(locale.value === "en-US" ? ", " : "、");
}

/* 卡片折叠（偏好落 appsettings.json 的 App:SettingsCollapsed —— 组件会被路由销毁重建，
   所以不能只放在组件里；本页只认 appsettings.json 这一处） */

/** 历史遗留的 localStorage 折叠状态键 —— 启动时清理残留用。 */
const LEGACY_COLLAPSE_KEY = "yd-settings-collapsed";

/**
 * `App:SettingsCollapsed` 的键 —— 与模板里「可折叠」的卡片一一对应。
 * 「关于」卡片刻意不在其中：它永远展开，用户不必点开就能看到作者信息。
 * 「版本与运行环境」是可折叠的次要信息，独立成卡。
 */
type CardKey =
  | "app"
  | "widget"
  | "appearance"
  | "features"
  | "tools"
  | "ai"
  | "translate"
  | "cloud"
  | "database"
  | "versionInfo";

const CARD_KEYS: readonly CardKey[] = [
  "app",
  "widget",
  "appearance",
  "features",
  "tools",
  "ai",
  "translate",
  "cloud",
  "database",
  "versionInfo",
];

/** 出厂默认：只展开第一张（进页面就有东西看），其余收起；新卡片默认展开，免得用户找不到入口。 */
const COLLAPSE_DEFAULT: Record<CardKey, boolean> = {
  app: false,
  widget: false,
  appearance: true,
  features: true,
  tools: true,
  ai: false,
  translate: true,
  cloud: false,
  database: true,
  versionInfo: true,
};

/**
 * 把配置里读到的原始值收成一份合法状态。
 *
 * 必须逐键校验：这一段是**用户手改得动的 JSON**（也可能来自别的工具），
 * 直接 `{...default, ...raw}` 会把 `"tools": "true"`（字符串）这种脏值带进界面。
 */
function parseCollapsed(raw: unknown): Record<CardKey, boolean> {
  const result = { ...COLLAPSE_DEFAULT };
  if (raw == null || typeof raw !== "object" || Array.isArray(raw)) {
    return result;
  }

  const source = raw as Record<string, unknown>;
  for (const key of CARD_KEYS) {
    if (typeof source[key] === "boolean") {
      result[key] = source[key];
    }
  }
  return result;
}

const collapsed = ref<Record<CardKey, boolean>>({ ...COLLAPSE_DEFAULT });

/**
 * 把当前折叠状态写回 `appsettings.json`。
 *
 * 只提交 `SettingsCollapsed` 一个键：`App` 段是**按键合并**（见 `AppSettingsStore.Merge`），
 * 所以这一个键的补丁不会碰同段的 `Theme` / `restoreLastRoute` 等。
 * 失败只提示不阻断 —— 折叠状态记不住不影响用户改配置。
 */
async function persistCollapsed(): Promise<void> {
  if (!nativeBridgeAvailable) {
    return;
  }

  try {
    await hostApi.native.saveAppSettings({
      App: { SettingsCollapsed: { ...collapsed.value } },
    });
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.saveCollapseFailed", { msg: messageOf(cause) }),
    );
  }
}

/** 切换卡片。 */
function toggleCard(key: CardKey): void {
  collapsed.value[key] = !collapsed.value[key];
  void persistCollapsed();
}

/** 切换全部。 */
function toggleAll(expand: boolean): void {
  for (const key of CARD_KEYS) {
    collapsed.value[key] = !expand;
  }
  void persistCollapsed();
}

/** 读取 localStorage 里的折叠状态（兜底用）。 */
function readLegacyCollapsed(): Record<CardKey, boolean> | null {
  try {
    const raw = localStorage.getItem(LEGACY_COLLAPSE_KEY);
    if (!raw) {
      return null;
    }
    return parseCollapsed(JSON.parse(raw));
  } catch {
    return null;
  }
}

/** 清空 localStorage 里的折叠状态。 */
function clearLegacyCollapsed(): void {
  try {
    localStorage.removeItem(LEGACY_COLLAPSE_KEY);
  } catch {
    /* localStorage 不可用（沙箱/隐私模式）—— 本来也没有旧值可迁 */
  }
}

/* 状态                                                                         */

const loading = ref(false);
const saving = ref(false);

const settings = ref<AppSettingsResult | null>(null);

const appSettings = ref({
  restoreLastRoute: true,
  minimizeToTrayOnClose: true,
  enableDiagnostics: true,
});

const featureFlags = ref<Array<{ key: string; value: boolean }>>([]);
const newFeatureKey = ref("");

/* 缺依赖引导「只给官网链接」开关（B3 #12）
   存储在 useDependencyGuard 的 localStorage 键里（单一真相源），这里只是编辑入口。 */
const { websiteOnly: dependencyWebsiteOnly, setWebsiteOnly } =
  useDependencyGuard();
watch(dependencyWebsiteOnly, (value) => setWebsiteOnly(value));

/* 桌面日历挂件
   钉住开关 / 尺寸档位 / 启动显示。
   状态不走 appsettings.json —— 挂件偏好单独落在 calendar-widget.json，
   读写走 native.CalendarWidget*（与挂件右键菜单共用同一份宿主偏好）。      */

/** 宿主是否支持挂件能力（浏览器直开时卡片不渲染） */
const widgetSupported = isDomainAvailable("native");

/** 开机自启动（注册表当前用户 Run 项为唯一真相源，切换即生效，不走底部保存） */
const autoStart = ref(false);
const autoStartBusy = ref(false);

async function refreshAutoStart(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    autoStart.value = (await hostApi.native.getAutoStart()).enabled;
  } catch {
    // 读不到不影响设置页其它项，保持当前值
  }
}

async function changeAutoStart(next: boolean | string | number): Promise<void> {
  if (!nativeBridgeAvailable || autoStartBusy.value) return;
  autoStartBusy.value = true;
  try {
    const state = await hostApi.native.setAutoStart(next === true);
    autoStart.value = state.enabled;
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
    // 写入失败回读真实状态，避免开关停在没生效的值上
    void refreshAutoStart();
  } finally {
    autoStartBusy.value = false;
  }
}

/** 挂件当前是否钉在桌面上 */
const widgetVisible = ref(false);

/** 挂件尺寸档位（与挂件右键菜单共用同一份宿主偏好） */
const widgetPreset = ref<CalendarWidgetPreset>("standard");

/** 是否随宿主启动自动显示挂件（默认关，需用户显式开启） */
const widgetAutoShow = ref(false);

/** 显示开关切换中（防连点导致宿主连续开关窗口） */
const widgetBusy = ref(false);

/** 档位切换中（防连点导致宿主连续重排窗口） */
const widgetPresetBusy = ref(false);

/** 启动显示开关切换中 */
const widgetAutoShowBusy = ref(false);

/** 挂件是否显示天气条（设置页与挂件右键菜单共用同一份偏好） */
const widgetWeather = ref(true);

/** 天气城市名（宿主返回的当前城市，用于下拉占位显示） */
const widgetWeatherCity = ref("");

/** 天气城市下拉的当前选中项（null = 用户还没选，占位显示宿主城市名） */
const widgetWeatherPlace = ref<WeatherPlace | null>(null);

/** 天气城市远程搜索的候选列表 */
const widgetWeatherCityOptions = ref<WeatherPlace[]>([]);

/** 天气城市远程搜索中 */
const widgetWeatherCitySearching = ref(false);

/** 天气开关切换中 */
const widgetWeatherBusy = ref(false);

/** 城市保存中 */
const widgetWeatherCityBusy = ref(false);

/**
 * 用宿主返回的状态刷新挂件控件。
 *
 * 一律以宿主返回值为准，不在前端本地取反：用户可以按住 Ctrl 在挂件右键菜单
 *    改档位/收起挂件，两处必须看同一份真相。
 */
function applyWidgetState(state: CalendarWidgetState): void {
  widgetVisible.value = state.visible;
  widgetPreset.value = state.preset;
  widgetAutoShow.value = state.autoShow;
  widgetWeather.value = state.weatherEnabled;
  widgetWeatherCity.value = state.weatherCity;
  // 宿主城市与选中项不一致（宿主归一化了名字 / 换了城市）时清掉选中，让占位显示新城市
  if (widgetWeatherPlace.value && widgetWeatherPlace.value.name !== state.weatherCity) {
    widgetWeatherPlace.value = null;
  }
}

/**
 * 读取挂件状态。
 *
 * 只在「宿主可用」时调用：浏览器环境下调用本身就会失败，没必要让它抛一次再吞掉。
 */
async function refreshWidgetState(): Promise<void> {
  if (!widgetSupported) return;

  try {
    applyWidgetState(await calendarWidget.state());
  } catch {
    // 读不到状态不阻塞设置页：控件保持当前值，用户操作时会重试
  }
}

/**
 * 切换挂件显示（钉到桌面）。
 *
 * 挂件是独立窗口，主窗口失焦时用户可能已在挂件右键菜单里收起它 ——
 * 所以失败/成功都以宿主返回值为准，不做本地取反。
 */
async function changeWidgetVisible(): Promise<void> {
  if (!widgetSupported || widgetBusy.value) return;

  widgetBusy.value = true;
  try {
    applyWidgetState(
      await (widgetVisible.value
        ? calendarWidget.show()
        : calendarWidget.hide()),
    );
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
    // 失败时回读真实状态，否则开关会停在没生效的值上
    void refreshWidgetState();
  } finally {
    widgetBusy.value = false;
  }
}

/**
 * 切换挂件尺寸档位（紧凑 / 标准 / 完整）。
 *
 * 挂件未显示时也能设：档位是持久化偏好，下次显示按该档位排版。
 */
async function changeWidgetPreset(): Promise<void> {
  if (!widgetSupported || widgetPresetBusy.value) return;

  widgetPresetBusy.value = true;
  try {
    applyWidgetState(await calendarWidget.setPreset(widgetPreset.value));
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
    // 失败时回读真实状态，否则单选组会停在没生效的值上
    void refreshWidgetState();
  } finally {
    widgetPresetBusy.value = false;
  }
}

/**
 * 切换「启动时显示」（下次启动宿主是否自动弹出挂件）。
 */
async function changeWidgetAutoShow(): Promise<void> {
  if (!widgetSupported || widgetAutoShowBusy.value) return;

  widgetAutoShowBusy.value = true;
  try {
    applyWidgetState(await calendarWidget.setAutoShow(widgetAutoShow.value));
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
    void refreshWidgetState();
  } finally {
    widgetAutoShowBusy.value = false;
  }
}

/**
 * 切换挂件天气条（关掉后卡片回到纯黄历形态）。
 */
async function changeWidgetWeather(): Promise<void> {
  if (!widgetSupported || widgetWeatherBusy.value) return;

  widgetWeatherBusy.value = true;
  try {
    applyWidgetState(await calendarWidget.setWeather(widgetWeather.value));
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
    void refreshWidgetState();
  } finally {
    widgetWeatherBusy.value = false;
  }
}

/**
 * 远程搜索天气城市（复用天气页的 Open-Meteo 封装：行政级别排序 + 拼音回退）。
 */
async function searchWidgetWeatherCity(query: string): Promise<void> {
  const keyword = query.trim();
  if (!keyword) {
    widgetWeatherCityOptions.value = [];
    return;
  }

  widgetWeatherCitySearching.value = true;
  try {
    widgetWeatherCityOptions.value = await searchPlaces(keyword, locale.value);
  } catch {
    // 搜索失败不弹错：下拉保持空列表，用户可改关键词重试
    widgetWeatherCityOptions.value = [];
  } finally {
    widgetWeatherCitySearching.value = false;
  }
}

/**
 * 选中城市后立刻生效。
 *
 * 必须把经纬度一起下发：Open-Meteo 中文库里不少地级市搜不到（「东莞」只有
 *    湛江的同名村），前端选点结果自带准确坐标，宿主无需自己做地理编码，
 *    避免歧义（同名村抢位）与数据缺失双重坑。
 */
async function onWidgetWeatherCityChange(place: WeatherPlace | null): Promise<void> {
  if (!widgetSupported || widgetWeatherCityBusy.value || !place) return;
  if (!Number.isFinite(place.latitude) || !Number.isFinite(place.longitude)) return;

  widgetWeatherCityBusy.value = true;
  try {
    const state = await calendarWidget.setWeatherCity({
      city: place.name,
      latitude: place.latitude,
      longitude: place.longitude,
    });
    applyWidgetState(state);
    ElMessage.success(t("pages.settings.widget.weatherCitySaved", { city: state.weatherCity }));
  } catch (cause: unknown) {
    ElMessage.error(messageOf(cause));
    void refreshWidgetState();
  } finally {
    widgetWeatherCityBusy.value = false;
  }
}

/* 工具路径 */

/** 工具路径段的写法：标准对象形态 `{ Path }`，或手写常用的一行字符串。 */
type ToolPathShape = "object" | "flat";

/** 工具类型 —— 设置页「工具路径」支持的三项（校验接口的 kind 入参）。 */
type ToolKind = "ffmpeg" | "adb" | "scrcpy" | "ytdlp";

const toolPaths = ref<Record<ToolKind, string>>({
  ffmpeg: "",
  adb: "",
  scrcpy: "",
  ytdlp: "",
});
const toolChecks = ref<Record<ToolKind, ToolPathCheckResult | null>>({
  ffmpeg: null,
  adb: null,
  scrcpy: null,
  ytdlp: null,
});

/**
 * 工具类型 → 配置段名。
 *
 * 名字两边不同：段名是 `Ffmpeg` / `Adb` / `Scrcpy`（配置文件里的键），而值 / 校验用
 * 小写 kind（`CheckToolPath` 的入参）。混用会导致索引错位 —— 拿 `Ffmpeg` 去索引
 * 以小写为键的形状表会取到 `undefined`，于是"简写形态"判定永远不成立。
 */
const TOOL_SECTIONS = {
  ffmpeg: "Ffmpeg",
  adb: "Adb",
  scrcpy: "Scrcpy",
  ytdlp: "YtDlp",
} as const;

/** 三个工具段各自在文件里的写法 —— 保存时按它回写，免得把用户的简写改成对象形态。 */
const toolShapes = ref<Record<ToolKind, ToolPathShape>>({
  ffmpeg: "object",
  adb: "object",
  scrcpy: "object",
  ytdlp: "object",
});

/** 浏览对话框标题：按工具类型取词条，避免三元表达式越写越长。 */
const TOOL_DIALOG_KEYS: Record<ToolKind, string> = {
  ffmpeg: "pages.settings.dialog.pickFfmpeg",
  adb: "pages.settings.dialog.pickAdb",
  scrcpy: "pages.settings.dialog.pickScrcpy",
  ytdlp: "pages.settings.dialog.pickYtdlp",
};

/**
 * 从配置里取出一个工具路径段的**值与写法**。
 *
 * 两种写法都要认：这是用户手改的 JSON，"路径就是个字符串"的直觉写法必然出现。
 * 只认 `{ Path }` 会让输入框恒为空（"设置页没加载配置"的假象）。
 */
function readToolPath(raw: unknown): { value: string; shape: ToolPathShape } {
  if (typeof raw === "string") {
    return { value: raw, shape: "flat" };
  }
  if (raw != null && typeof raw === "object" && !Array.isArray(raw)) {
    const path = (raw as Record<string, unknown>).Path;
    return { value: typeof path === "string" ? path : "", shape: "object" };
  }
  return { value: "", shape: "object" };
}

/**
 * 取某个段**现有的对象内容**（非对象 —— 字符串/数组/数字/缺失 —— 一律回空对象）。
 *
 * 不能直接 `{ ...sections[name] }`：段值是字符串时展开会得到
 * `{"0":"D","1":":",…}` 这种把路径拆成字符的垃圾对象，而合并是"整段替换"，原文一并丢。
 */
function sectionObject(name: string): Record<string, unknown> {
  const raw = (
    settings.value?.sections as Record<string, unknown> | undefined
  )?.[name];
  return raw != null && typeof raw === "object" && !Array.isArray(raw)
    ? { ...(raw as Record<string, unknown>) }
    : {};
}

/** 该段当前是否为**对象形态**（`{ Path: … }`）—— 决定保存时是"合并写回"还是"整值写回"。 */
function isSectionObject(name: string): boolean {
  const raw = (
    settings.value?.sections as Record<string, unknown> | undefined
  )?.[name];
  return raw != null && typeof raw === "object" && !Array.isArray(raw);
}

/**
 * 取某个段里**某个字符串键的原值**（段/键缺失、值不是字符串 → 空串）。
 *
 * 全页共用的回读入口（工具路径之外，AI Key、数据库连接串也走它）—— 让"文件里是什么就显示
 * 什么"只有一处实现；同时统一挡住脏值（数字/数组/对象）不至于把非字符串塞进输入框。
 */
function sectionString(name: string, key: string): string {
  const value = sectionObject(name)[key];
  return typeof value === "string" ? value : "";
}

/**
 * 组装工具路径段的保存补丁 —— **沿用文件里的写法**。
 *
 * · 对象形态：`{ ...原有键, Path }` 合并写回，清空写 `Path: null`（同段的其它键留着）；
 * · 其余（简写字符串 / 段缺失 / 脏值）：整值写回 —— 有值写字符串、清空写 `null`（= 删段）。
 *   脏值也走这一支：数字 / 数组被一个正常路径覆盖掉，而不是被展开成垃圾对象。
 */
function buildToolPathPatch(kind: ToolKind, path: string): unknown {
  const section = TOOL_SECTIONS[kind];
  const trimmed = path.trim() || null;

  if (toolShapes.value[kind] === "flat" || !isSectionObject(section)) {
    return trimmed;
  }

  return { ...sectionObject(section), Path: trimmed };
}

/* AI 供应商 */

/** 注册表里的供应商（内置 + 自定义）。 */
const providers = ref<AiProviderEntry[]>([]);
/** 预置模板（一键填充）。 */
const templates = ref<AiProviderTemplate[]>([]);

/** 每个供应商的表单态（Key 只写不读；模型名与基地址可改）。 */
const providerForms = ref<
  Record<
    string,
    {
      key: string;
      model: string;
      baseUrl: string;
      testing: boolean;
      result: AiConnectTestResult | null;
    }
  >
>({});

/**
 * 基地址输入框的占位文案。
 * 走常量而不是直接写在模板属性里：模板静态属性值含 `//` 会被 Volar 误当注释，
 * 导致该行之后 `v-for` 作用域丢失（TS2304）。改成绑定表达式即可规避。
 */
const BASE_URL_PLACEHOLDER = "https://api.example.com/v1/";

/** 新增供应商对话框。 */
const providerDialogVisible = ref(false);
const providerDraft = ref({
  templateKey: "",
  name: "",
  baseUrl: "",
  model: "",
  apiKey: "",
});
const providerSaving = ref(false);

/* 云音乐 */

/**
 * 云音乐接口地址的占位文案。
 * 走常量而不是直接写在模板属性里：模板静态属性值含 `//` 会被 Volar 误当注释，
 * 导致该行之后的作用域丢失（TS2304）。所有含 `//` 的文案都必须绑定。
 */
const CLOUD_API_PLACEHOLDER = "http://localhost:5050";

/**
 * 云音乐接口说明文案（走词条）。
 * 词条里的字面花括号 `{地址}` 必须转义成 `\{地址\}` ——
 * 否则 vue-i18n 把它当具名占位符解析，非 ASCII 标识符直接抛编译错误。
 */
const cloudApiHint = computed(() => t("pages.settings.cloud.hint"));

/** 云音乐接口连通性探测结果（宿主 `CloudProbe` 的 camelCase 投影）。 */
interface CloudProbeResult {
  /** 探测是否成功（能拿到歌单即视为连通） */
  ok: boolean;
  /** 往返耗时（毫秒） */
  latencyMs: number;
  /** 探测接口返回的歌曲条数 */
  songCount: number;
  /** 失败原因的**词条键**（宿主只回 code / key / 参数）。 */
  messageKey?: string | null;
  /** 词条占位符参数。 */
  messageParams?: Record<string, string> | null;
  /** 桥接层异常的兜底原文（属数据，原样显示）。 */
  message?: string | null;
}

const musicForm = ref({
  /** 接口基地址（`Music:CloudApiBaseUrl`）；空串 = 未配置。 */
  baseUrl: "",
  testing: false,
  result: null as CloudProbeResult | null,
});

/* 翻译服务                                                                     */

/**
 * 自定义翻译 API 的表单（`Translator:Api` 段）。
 *
 * 为什么只有它进设置页：其余引擎的「密钥」是引擎自身的凭据，配在翻译页的
 *    「引擎配置」弹窗里刚刚好（离使用场景近）；而自定义 API 是**服务端点**，
 *    填错的表现是"翻译一直失败"，属于"系统连通性"级别的配置，且需要说清协议格式
 *    —— 那种长说明放不进弹窗，只能放设置页。
 */
const translateApi = ref({
  /** 接口地址（`Translator:Api:Url`），空串 = 未配置 */
  url: "",
  /** Bearer 令牌（`Translator:Api:Token`），空串 = 不带 Authorization 头 */
  token: "",
});

/**
 * 自定义 API 的请求样例（**代码**，不翻译；渲染在 `<pre>` 里）。
 *
 * 用常量而不是写进词条：词条里的 `{` `}` 是 vue-i18n 的占位符语法，
 *    转义错一处就编译报错；而且这段是协议本身，不该随界面语言变形。
 */
const TRANSLATE_API_REQUEST_SAMPLE = [
  "POST {接口地址}",
  "Content-Type: application/json",
  "Authorization: Bearer <令牌>   （配了令牌才发送）",
  "",
  "{",
  '  "text": "你好，世界",',
  '  "source_lang": "auto",',
  '  "target_lang": "en"',
  "}",
].join("\n");

/** 自定义 API 的响应样例：宿主只读 `data` 字段。 */
const TRANSLATE_API_RESPONSE_SAMPLE = ["{", '  "data": "Hello, world"', "}"].join("\n");

/**
 * 接口地址输入框的占位文案。
 * 走常量而不是直接写在模板属性里：模板静态属性值含 `//` 会被 Volar 误当注释
 * （与 AI 基地址、云音乐接口地址同一个坑）。
 */
const TRANSLATE_API_PLACEHOLDER = "https://your-service.example.com/translate";

/* 数据库 */

/**
 * 可选数据库类型。
 * `label` 是中文常量 → 改存 `labelKey`，显示时用 `t()` 取。
 */
const DB_PROVIDERS = [
  { value: "Sqlite", labelKey: "pages.settings.db.provider.sqlite" },
  { value: "MySql", labelKey: "pages.settings.db.provider.mysql" },
  { value: "SqlServer", labelKey: "pages.settings.db.provider.sqlServer" },
  { value: "PostgreSQL", labelKey: "pages.settings.db.provider.postgreSql" },
] as const;

const dbForm = ref({
  provider: "Sqlite",
  connectionString: "",
  testing: false,
  result: null as DatabaseTestResult | null,
});

/* 关于 */

const about = ref<AboutInfo | null>(null);

/** WebView2 版本显示：宿主取不到版本时只回 webview2Key，由前端按当前语言渲染。 */
const webview2Text = computed(() => {
  const info = about.value;
  if (!info) return "—";
  if (info.webview2Key && te(info.webview2Key)) return t(info.webview2Key);
  return info.webview2 || "—";
});

/**
 * 浏览器直开时的运行环境标识（关于卡用）。
 *
 * 只认主流内核对外的名字：UA 里 Chromium 系都含 `Chrome/`、Edge 还额外带
 *    `Edg/`，所以 Edge 必须先判，否则一律显示成 Chrome；Safari 的 `Safari/605`
 *    是 WebKit 版本不是浏览器版本，得取 `Version/`。
 */
function detectBrowser(): string {
  const ua = navigator.userAgent;
  const edge = /Edg\/(\d+)/.exec(ua);
  if (edge) return `Edge ${edge[1]}`;
  const firefox = /Firefox\/(\d+)/.exec(ua);
  if (firefox) return `Firefox ${firefox[1]}`;
  const chrome = /Chrome\/(\d+)/.exec(ua);
  if (chrome) return `Chrome ${chrome[1]}`;
  const safari = /Version\/(\d+)[\d.]* Safari/.exec(ua);
  if (safari) return `Safari ${safari[1]}`;
  return t("pages.settings.about.browserUnknown");
}

/** 关于卡里的「运行环境」值（跟随语言，`t` 是响应式的） */
const browserLabel = computed(detectBrowser);

/* 手动检查更新（桌面版专属；浏览器直开没有可比对的本体版本） */

const updateChecking = ref(false);
const updateStatus = ref<
  | null
  | {
      kind: "ok" | "update" | "error";
      text: string;
      url?: string;
      /**zip 直链 + 目标版本 + 包哈希：一键升级用（检查到新版本时才有） */
      downloadUrl?: string;
      latestVersion?: string;
      /**Release 公布的 SHA-256；缺失时宿主跳过哈希校验，只比版本号 */
      sha256?: string;
    }
>(null);

/* 一键升级：下载/解压/校验进度由宿主 update.installProgress 事件回推 */

const updateInstalling = ref(false);
const installPercent = ref(0);
const installStage = ref<"download" | "extract" | "verify" | "ready">("download");
const unsubscribeInstallProgress = onHostEvent<UpdateInstallProgressPayload>(
  HostMessageNames.UpdateInstallProgress,
  (payload) => {
    installPercent.value = payload.percent;
    installStage.value = payload.stage;
  },
);
onUnmounted(() => unsubscribeInstallProgress());

/**升级中的提示文本：下载阶段显示百分比，解压/校验阶段显示准备文案 */
const installHint = computed(() =>
  installStage.value === "download"
    ? t("pages.settings.about.updateDownloading", { percent: installPercent.value })
    : t("pages.settings.about.updatePreparing"),
);

/**
 * 现查 Gitee 最新 Release 并与当前版本比较（不走过期缓存）。
 *
 * 结果显示在关于卡的一行内：已是最新 / 有新版本（带「一键升级」）/ 失败原因。
 */
async function checkForUpdate(): Promise<void> {
  if (updateChecking.value) return;
  updateChecking.value = true;
  updateStatus.value = null;
  try {
    const result = await hostApi.native.updateCheckNow();
    if (result.hasUpdate) {
      updateStatus.value = {
        kind: "update",
        text: t("pages.settings.about.checkUpdateFound", {
          version: result.latestVersion,
          current: result.currentVersion,
        }),
        url: result.releaseUrl,
        downloadUrl: result.downloadUrl || undefined,
        latestVersion: result.latestVersion || undefined,
        sha256: result.sha256 || undefined,
      };
    } else {
      updateStatus.value = {
        kind: "ok",
        text: t("pages.settings.about.checkUpdateNoUpdate", {
          version: result.currentVersion,
        }),
      };
    }
  } catch (cause) {
    updateStatus.value = {
      kind: "error",
      text: t("pages.settings.about.checkUpdateFailed", {
        msg: (cause as Error).message,
      }),
    };
  } finally {
    updateChecking.value = false;
  }
}

/**
 * 一键升级：宿主下载更新包并校验版本，成功后应用自动退出、
 * 由外部脚本覆盖安装目录并重启（升级完成后新版本自己就是运行中的版本）。
 */
async function installUpdate(): Promise<void> {
  const status = updateStatus.value;
  if (updateInstalling.value || !status?.downloadUrl || !status.latestVersion) return;
  updateInstalling.value = true;
  installStage.value = "download";
  installPercent.value = 0;
  try {
    await hostApi.native.updateInstallNow(
      status.downloadUrl,
      status.latestVersion,
      status.sha256,
    );
    // 能走到这里说明替换脚本已启动，宿主马上退出（约 1.5 秒后），提示用户即可
    updateStatus.value = {
      kind: "ok",
      text: t("pages.settings.about.updateInstallDone"),
    };
  } catch (cause) {
    updateStatus.value = {
      kind: "error",
      text: t("pages.settings.about.updateInstallFailed", {
        msg: (cause as Error).message,
      }),
    };
  } finally {
    updateInstalling.value = false;
  }
}

/* 派生                                                                         */

const database = computed(() => settings.value?.database ?? null);
const configPath = computed(() => settings.value?.path ?? "");

const dbProviderLabel = computed(() => {
  const db = database.value;
  if (!db) return "—";
  // 已配置时显示的是**宿主返回的 provider 标识**（数据，不翻译）
  return db.configured ? db.provider : t("pages.settings.status.notConfigured");
});

/**
 * 数据库未配置原因：宿主只回词条键 + 参数，文案由前端词条决定。
 * 词条缺失时退回通用的「未配置」文案，避免界面出现裸 key。
 */
const databaseProblemText = computed(() => {
  const db = database.value;
  const key = db?.problemKey;
  if (key && te(key)) {
    return t(key, db?.problemParams ?? {});
  }
  return t("pages.settings.status.notConfigured");
});

/**
 * 内置供应商显示名：宿主只回键名（如 DeepSeek），显示名走前端词条。
 * 自定义供应商的 label 是用户输入（数据），原样显示。
 */
function providerLabel(provider: {
  name: string;
  label: string;
  builtIn?: boolean;
}): string {
  if (!provider.builtIn) {
    return provider.label;
  }
  const key = `pages.settings.aiProvider.${provider.name}`;
  return te(key) ? t(key) : provider.name;
}

/** 内置供应商（不可删除）。 */
const builtInProviders = computed(() =>
  providers.value.filter((p) => p.builtIn),
);
const customProviders = computed(() =>
  providers.value.filter((p) => !p.builtIn),
);

/** 已存在的供应商键（用于模板去重）。 */
const existingKeys = computed(
  () => new Set(providers.value.map((p) => p.name.toLowerCase())),
);

/** 模板显示名：宿主只回 labelKey，文案走前端词条（缺词条时回落到 key）。 */
function templateLabel(template: { labelKey: string; key: string }): string {
  return te(template.labelKey)
    ? t(template.labelKey)
    : template.key || template.labelKey;
}

/** 可添加的模板（把已存在的排后面并标注）。 */
const usableTemplates = computed(() =>
  templates.value.map((t) => ({
    ...t,
    exists: t.key.length > 0 && existingKeys.value.has(t.key.toLowerCase()),
  })),
);

/* 载入                                                                         */

async function loadSettings(): Promise<void> {
  if (!nativeBridgeAvailable) return;

  loading.value = true;
  void refreshAutoStart();
  try {
    const [result, aboutResult, providerResult, templateResult] =
      await Promise.all([
        hostApi.native.getAppSettings(),
        hostApi.native.getAboutInfo().catch(() => null),
        hostApi.native.listAiProviders().catch(() => null),
        hostApi.native.listAiProviderTemplates().catch(() => null),
      ]);

    settings.value = result;
    about.value = aboutResult;
    if (providerResult) providers.value = providerResult.providers;
    if (templateResult) templates.value = templateResult.templates;

    // 供应商表单：模型名/基地址来自注册表，**Key 回填 appsettings.json 里的原值**
    // （打开页面就要看到文件里真正存的是什么）
    const forms: typeof providerForms.value = {};
    for (const provider of providers.value) {
      const previous = providerForms.value[provider.name];
      forms[provider.name] = {
        key: sectionString("AiApiKeys", provider.name),
        model: previous?.model ?? provider.model ?? "",
        baseUrl: provider.baseUrl,
        testing: false,
        result: previous?.result ?? null,
      };
    }
    providerForms.value = forms;

    const app = (result.sections.App ?? {}) as Record<string, unknown>;
    if (typeof app.restoreLastRoute === "boolean")
      appSettings.value.restoreLastRoute = app.restoreLastRoute;
    if (typeof app.minimizeToTrayOnClose === "boolean")
      appSettings.value.minimizeToTrayOnClose = app.minimizeToTrayOnClose;
    if (typeof app.enableDiagnostics === "boolean")
      appSettings.value.enableDiagnostics = app.enableDiagnostics;

    // 折叠状态：以 appsettings.json 的 App:SettingsCollapsed 为唯一来源。
    // localStorage 里可能残留折叠状态，必须清理：
    //    只在"配置里没值"时才取 localStorage 的值兜底（否则拿陈旧值覆盖用户当前设置），
    //    兜底后也要把那个键删掉，不然它会永久躺在盘上当第二份真相。
    const storedCollapsed = app.SettingsCollapsed;
    collapsed.value = parseCollapsed(storedCollapsed);

    const legacy = readLegacyCollapsed();
    if (legacy !== null) {
      if (storedCollapsed == null) {
        collapsed.value = legacy;
        void persistCollapsed();
      }
      clearLegacyCollapsed();
    }

    const features = (result.sections.Features ?? {}) as Record<
      string,
      unknown
    >;
    featureFlags.value = Object.entries(features)
      .filter(([, value]) => typeof value === "boolean")
      .map(([key, value]) => ({ key, value: value as boolean }));

    const ffmpeg = readToolPath(result.sections.Ffmpeg);
    const adb = readToolPath(result.sections.Adb);
    const scrcpy = readToolPath(result.sections.Scrcpy);
    toolPaths.value.ffmpeg = ffmpeg.value;
    toolPaths.value.adb = adb.value;
    toolPaths.value.scrcpy = scrcpy.value;
    toolShapes.value.ffmpeg = ffmpeg.shape;
    toolShapes.value.adb = adb.shape;
    toolShapes.value.scrcpy = scrcpy.shape;
    const ytdlp = readToolPath(result.sections.YtDlp);
    toolPaths.value.ytdlp = ytdlp.value;
    toolShapes.value.ytdlp = ytdlp.shape;

    const music = (result.sections.Music ?? {}) as Record<string, unknown>;
    musicForm.value.baseUrl =
      typeof music.CloudApiBaseUrl === "string" ? music.CloudApiBaseUrl : "";

    // 翻译服务：只回读自定义 API 端点（`Translator:Api`）。段/子对象缺失、脏值一律当"未配置"。
    const translatorApi = sectionObject("Translator").Api;
    const apiObject =
      translatorApi != null &&
      typeof translatorApi === "object" &&
      !Array.isArray(translatorApi)
        ? (translatorApi as Record<string, unknown>)
        : {};
    translateApi.value.url =
      typeof apiObject.Url === "string" ? apiObject.Url : "";
    translateApi.value.token =
      typeof apiObject.Token === "string" ? apiObject.Token : "";

    // 数据库：类型与连接串都以配置段为准（没有 Provider 键时退回宿主推断出的生效类型）。
    // 连接串回显**原值** —— 否则用户面对一个空文本框，根本不知道文件里存着什么。
    const configuredProvider = sectionString("Database", "Provider");
    const effectiveProvider = database.value?.configured
      ? (database.value.provider ?? "")
      : "";
    const providerText = configuredProvider || effectiveProvider;
    if (providerText.length > 0) {
      const match = DB_PROVIDERS.find(
        (p) => p.value.toLowerCase() === providerText.toLowerCase(),
      );
      if (match) dbForm.value.provider = match.value;
    }
    dbForm.value.connectionString = sectionString(
      "Database",
      "ConnectionString",
    );
    dbForm.value.result = null;
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.loadFailed", { msg: messageOf(cause) }),
    );
  } finally {
    loading.value = false;
  }
}

onMounted(() => {
  void loadSettings();
  // 挂件状态与开机自启都与 appsettings.json 无关，单独读（读不到不阻塞设置加载）
  void refreshWidgetState();
  void refreshAutoStart();
});

/* 保存                                                                         */

async function save(): Promise<void> {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.settings.msg.hostUnavailable"));
    return;
  }

  saving.value = true;
  try {
    const existingApp = (settings.value?.sections.App ?? {}) as Record<
      string,
      unknown
    >;
    const mergedApp = {
      ...existingApp,
      restoreLastRoute: appSettings.value.restoreLastRoute,
      minimizeToTrayOnClose: appSettings.value.minimizeToTrayOnClose,
      enableDiagnostics: appSettings.value.enableDiagnostics,
      // 折叠状态必须**以当前界面为准**：`existingApp` 是进页面时那份快照，
      // 用户先折了一张卡再点保存时，照搬快照会把刚折的卡又弹回去（合并是按键粒度，
      // 传什么就写什么）。同段其余键照旧沿用快照，别的段不受影响。
      // 负向测试：删掉这一行 → `tools/_probe-settings-collapse-save.mjs` 必红。
      SettingsCollapsed: { ...collapsed.value },
    };

    const existingFeatures = (settings.value?.sections.Features ??
      {}) as Record<string, unknown>;
    const mergedFeatures: Record<string, unknown> = { ...existingFeatures };
    for (const flag of featureFlags.value) {
      const key = flag.key.trim();
      if (key.length > 0) mergedFeatures[key] = flag.value;
    }

    const patch: Record<string, unknown> = {
      App: mergedApp,
      Features: mergedFeatures,
    };

    // 工具路径：按文件中的写法回写（简写 → 字符串，对象 → { Path }）
    patch.Ffmpeg = buildToolPathPatch("ffmpeg", toolPaths.value.ffmpeg);
    patch.Adb = buildToolPathPatch("adb", toolPaths.value.adb);
    patch.Scrcpy = buildToolPathPatch("scrcpy", toolPaths.value.scrcpy);
    patch.YtDlp = buildToolPathPatch("ytdlp", toolPaths.value.ytdlp);

    // 云音乐：只有一个接口地址，空串写成 null（清空配置）
    patch.Music = {
      ...(settings.value?.sections.Music ?? {}),
      CloudApiBaseUrl: musicForm.value.baseUrl.trim() || null,
    };

    // 翻译服务：只动 Api 子对象；同段的其它引擎密钥（Microsoft/Baidu/Youdao/DeepL）
    // 原样带上 —— 合并是**一层**按键合并，不带上就等于整段替换，会把密钥抹掉。
    const translatorExisting = sectionObject("Translator");
    const translatorApiExisting =
      translatorExisting.Api != null &&
      typeof translatorExisting.Api === "object" &&
      !Array.isArray(translatorExisting.Api)
        ? (translatorExisting.Api as Record<string, unknown>)
        : {};
    patch.Translator = {
      ...translatorExisting,
      Api: {
        ...translatorApiExisting,
        Url: translateApi.value.url.trim() || null,
        Token: translateApi.value.token.trim() || null,
      },
    };

    // AI：Key 与模型名都**按差异写回** —— 与快照相同的键不提交（对象段是按键合并，
    // "没动"就等于"不碰"）；清空输入框才是显式删除（写 null）。这样即使某个供应商没读到
    // 原值，也不会把文件里的 Key 误清掉。
    const aiKeys: Record<string, unknown> = {};
    const aiProviderPatch: Record<string, unknown> = {};
    let hasAiKey = false;

    for (const provider of providers.value) {
      const form = providerForms.value[provider.name];
      if (!form) continue;

      const key = form.key.trim();
      if (key !== sectionString("AiApiKeys", provider.name)) {
        aiKeys[provider.name] = key.length > 0 ? key : null;
        hasAiKey = true;
      }

      if (!provider.builtIn) {
        const model = form.model.trim();
        const baseUrl = form.baseUrl.trim();
        if (model !== (provider.model ?? "") || baseUrl !== provider.baseUrl) {
          aiProviderPatch[provider.name] = { BaseUrl: baseUrl, Model: model };
        }
      }
    }

    if (hasAiKey) patch.AiApiKeys = aiKeys;
    if (Object.keys(aiProviderPatch).length > 0)
      patch.AiProviders = aiProviderPatch;

    // 数据库：连接串同样按差异写回（清空 = 写 null，即删掉该键 → 宿主视为未配置）
    const dbPatch: Record<string, unknown> = {
      ...sectionObject("Database"),
      Provider: dbForm.value.provider,
    };
    const connectionString = dbForm.value.connectionString.trim();
    if (connectionString !== sectionString("Database", "ConnectionString")) {
      dbPatch.ConnectionString =
        connectionString.length > 0 ? connectionString : null;
    }
    patch.Database = dbPatch;

    const result = await hostApi.native.saveAppSettings(patch);
    if (result.applied.length === 0) {
      ElMessage.warning(t("pages.settings.msg.noWritableSection"));
      return;
    }

    ElMessage.success(
      t("pages.settings.msg.saved", { sections: joinList(result.applied) }),
    );

    // 保存后重新读盘：界面永远显示"文件里现在是什么"，而不是"我以为写了什么"
    await loadSettings();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.saveFailed", { msg: messageOf(cause) }),
    );
  } finally {
    saving.value = false;
  }
}

/* 工具路径                                                                     */

async function browseTool(kind: ToolKind): Promise<void> {
  if (!fileBridgeAvailable) {
    ElMessage.warning(t("pages.settings.msg.fileDialogUnavailable"));
    return;
  }

  try {
    const result = await hostApi.file.pickOpen({
      title: t(TOOL_DIALOG_KEYS[kind]),
      // 原生 filter 用 `|` 分隔「描述|通配符」，而 `|` 又是 vue-i18n 的复数分隔符
      //    → 词条里拆开存，这里拼回去。
      filter: [
        t("pages.settings.filter.progDesc", { kind: kind.toUpperCase() }),
        `${kind}.exe`,
        t("pages.settings.filter.allDesc"),
        "*.*",
      ].join("|"),
    });
    if (result.canceled || result.paths.length === 0) return;
    toolPaths.value[kind] = result.paths[0];
    await checkTool(kind);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.pickFailed", { msg: messageOf(cause) }),
    );
  }
}

/** 检查工具。 */
async function checkTool(kind: ToolKind): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    toolChecks.value[kind] = await hostApi.native.checkToolPath(
      kind,
      toolPaths.value[kind],
    );
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.checkFailed", { msg: messageOf(cause) }),
    );
  }
}

/* 云音乐                                                                       */

/**
 * 探测云音乐接口连通性。
 *
 * 宿主会**真实搜一次**（默认关键字）再回连通/失败：只探端口的话，
 * 一个"能连上但接口不对"的地址也会显示成功，反而更难排障。
 */
async function testCloudApi(): Promise<void> {
  const baseUrl = musicForm.value.baseUrl.trim();
  if (baseUrl.length === 0) {
    ElMessage.info(t("pages.settings.msg.cloudBaseUrlRequired"));
    return;
  }

  musicForm.value.testing = true;
  musicForm.value.result = null;
  try {
    musicForm.value.result = await hostApi.native.musicCloudTest(baseUrl);
  } catch (cause: unknown) {
    musicForm.value.result = {
      ok: false,
      message: messageOf(cause),
      latencyMs: 0,
      songCount: 0,
    };
  } finally {
    musicForm.value.testing = false;
  }
}

/* AI 供应商：测试 / 新增 / 删除                                                  */

async function testProvider(name: string): Promise<void> {
  const form = providerForms.value[name];
  if (!form) return;

  form.testing = true;
  form.result = null;
  try {
    form.result = await hostApi.native.testAiConnect(name, form.key.trim());
  } catch (cause: unknown) {
    form.result = { ok: false, latencyMs: 0, message: messageOf(cause) };
  } finally {
    form.testing = false;
  }
}

/** 打开提供方对话框。 */
function openProviderDialog(template?: AiProviderTemplate): void {
  providerDraft.value = {
    templateKey: template?.key ?? "",
    name: template?.key ?? "",
    baseUrl: template?.baseUrl ?? "",
    model: template?.model ?? "",
    apiKey: "",
  };
  providerDialogVisible.value = true;
}

/** 应用模板。 */
function applyTemplate(templateKey: string): void {
  const template = templates.value.find(
    (t) => t.key === templateKey || t.labelKey === templateKey,
  );
  if (!template) return;
  providerDraft.value.name = template.key || providerDraft.value.name;
  providerDraft.value.baseUrl = template.baseUrl;
  providerDraft.value.model = template.model;
}

/** 保存 New 提供方。 */
async function saveNewProvider(): Promise<void> {
  const draft = providerDraft.value;
  const name = draft.name.trim();

  if (name.length === 0) {
    ElMessage.warning(t("pages.settings.msg.providerNameRequired"));
    return;
  }
  if (draft.baseUrl.trim().length === 0) {
    ElMessage.warning(t("pages.settings.msg.providerBaseUrlRequired"));
    return;
  }

  providerSaving.value = true;
  try {
    const saved = await hostApi.native.saveAiProvider({
      name,
      baseUrl: draft.baseUrl.trim(),
      model: draft.model.trim(),
    });

    if (draft.apiKey.trim().length > 0) {
      await hostApi.native.saveAppSettings({
        AiApiKeys: { [saved.name]: draft.apiKey.trim() },
      });
    }

    ElMessage.success(
      t("pages.settings.msg.providerSaved", { name: saved.name }),
    );
    providerDialogVisible.value = false;
    await loadSettings();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.providerSaveFailed", { msg: messageOf(cause) }),
    );
  } finally {
    providerSaving.value = false;
  }
}

/** 移除提供方。 */
async function removeProvider(provider: AiProviderEntry): Promise<void> {
  try {
    await ElMessageBox.confirm(
      t("pages.settings.msg.removeProviderConfirm", { label: provider.label }),
      t("pages.settings.msg.removeProviderTitle"),
      {
        type: "warning",
        confirmButtonText: t("pages.settings.btn.delete"),
        cancelButtonText: t("pages.settings.btn.cancel"),
      },
    );
  } catch {
    return;
  }

  try {
    await hostApi.native.deleteAiProvider(provider.name);
    ElMessage.success(
      t("pages.settings.msg.providerRemoved", { name: provider.name }),
    );
    await loadSettings();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.removeFailed", { msg: messageOf(cause) }),
    );
  }
}

/* 数据库                                                                       */

async function testDatabase(): Promise<void> {
  const cs = dbForm.value.connectionString.trim();
  if (cs.length === 0) {
    ElMessage.info(t("pages.settings.msg.connStringRequired"));
    return;
  }

  dbForm.value.testing = true;
  dbForm.value.result = null;
  try {
    dbForm.value.result = await hostApi.native.testDatabaseConnection(
      dbForm.value.provider,
      cs,
    );
  } catch (cause: unknown) {
    dbForm.value.result = {
      ok: false,
      latencyMs: 0,
      message: messageOf(cause),
    };
  } finally {
    dbForm.value.testing = false;
  }
}

/* 其它                                                                         */

function addFeatureFlag(): void {
  const key = newFeatureKey.value.trim();
  if (key.length === 0) {
    ElMessage.warning(t("pages.settings.msg.flagNameRequired"));
    return;
  }
  if (featureFlags.value.some((flag) => flag.key === key)) {
    ElMessage.warning(t("pages.settings.msg.flagExists"));
    return;
  }
  featureFlags.value.push({ key, value: false });
  newFeatureKey.value = "";
}

/** 移除 Feature 标记。 */
function removeFeatureFlag(key: string): void {
  featureFlags.value = featureFlags.value.filter((flag) => flag.key !== key);
}

/** 打开配置文件。 */
async function openConfigFile(): Promise<void> {
  if (!nativeBridgeAvailable) return;
  try {
    await hostApi.native.openAppSettingsFile();
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.settings.msg.openFailed", { msg: messageOf(cause) }),
    );
  }
}

/** 复制路径。 */
async function copyPath(): Promise<void> {
  if (configPath.value.length === 0) return;
  try {
    await copyText(configPath.value);
    ElMessage.success(t("pages.settings.msg.pathCopied"));
  } catch {
    ElMessage.warning(t("pages.settings.msg.copyFailed"));
  }
}

/** 返回错误文本：宿主错误走三级降级（messageKey → code 词条 → 兜底），随语言切换。 */
function messageOf(cause: unknown): string {
  return formatHostError(cause);
}
</script>

<template>
  <div class="settings">
    <el-card shadow="never" class="settings__bar">
      <div class="settings__bar-inner">
        
        <span class="settings__hint">
          {{ t("pages.settings.bar.configFile")
          }}<code class="mono">{{
            configPath || t("pages.settings.bar.notGenerated")
          }}</code>
        </span>
        <span class="settings__spacer" />
        <el-button text :icon="Expand" @click="toggleAll(true)">{{
          t("pages.settings.btn.expandAll")
        }}</el-button>
        <el-button text :icon="Fold" @click="toggleAll(false)">{{
          t("pages.settings.btn.collapseAll")
        }}</el-button>
        <el-button :disabled="!configPath" :icon="CopyDocument" @click="copyPath">{{
          t("pages.settings.btn.copyPath")
        }}</el-button>
        <el-button :icon="FolderOpened" @click="openConfigFile">{{
          t("pages.settings.btn.openFolder")
        }}</el-button>
        <el-button :loading="loading" :icon="Refresh" @click="loadSettings">{{
          t("pages.settings.btn.refresh")
        }}</el-button>
      </div>
    </el-card>

    <div class="settings__body">
      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('app')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.app }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.app")
            }}</span>
            <el-tag size="small" type="info" effect="plain">App</el-tag>
          </div>
        </template>

        <div v-show="!collapsed.app" class="settings__rows">
          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.app.autoStart")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.app.autoStartDesc")
              }}</span>
            </div>
            <el-switch
              :model-value="autoStart"
              :loading="autoStartBusy"
              @change="changeAutoStart"
            />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.app.restoreLastRoute")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.app.restoreLastRouteDesc")
              }}</span>
            </div>
            <el-switch v-model="appSettings.restoreLastRoute" />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.app.minimizeToTray")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.app.minimizeToTrayDesc")
              }}</span>
            </div>
            <el-switch v-model="appSettings.minimizeToTrayOnClose" />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.app.enableDiagnostics")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.app.enableDiagnosticsDesc")
              }}</span>
            </div>
            <el-switch v-model="appSettings.enableDiagnostics" />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.app.dependencyWebsiteOnly")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.app.dependencyWebsiteOnlyDesc")
              }}</span>
            </div>
            <el-switch v-model="dependencyWebsiteOnly" />
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable && widgetSupported">
        <template #header>
          <div class="settings__head" @click="toggleCard('widget')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.widget }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.widget")
            }}</span>
            <el-tag size="small" type="info" effect="plain">Calendar Widget</el-tag>
          </div>
        </template>

        <div v-show="!collapsed.widget" class="settings__rows">
          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.widget.visible")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.widget.visibleDesc")
              }}</span>
            </div>
            <el-switch
              v-model="widgetVisible"
              :loading="widgetBusy"
              @change="changeWidgetVisible"
            />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.widget.preset")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.widget.presetDesc")
              }}</span>
            </div>
          </div>
          <div class="settings__widget-presets">
            <el-radio-group
              v-model="widgetPreset"
              :disabled="widgetPresetBusy"
              @change="changeWidgetPreset"
            >
              <el-radio-button value="compact">
                {{ t("pages.settings.widget.presetCompact") }}
              </el-radio-button>
              <el-radio-button value="standard">
                {{ t("pages.settings.widget.presetStandard") }}
              </el-radio-button>
              <el-radio-button value="full">
                {{ t("pages.settings.widget.presetFull") }}
              </el-radio-button>
            </el-radio-group>
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.widget.autoShow")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.widget.autoShowDesc")
              }}</span>
            </div>
            <el-switch
              v-model="widgetAutoShow"
              :disabled="widgetAutoShowBusy"
              @change="changeWidgetAutoShow"
            />
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.widget.weather")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.widget.weatherDesc")
              }}</span>
            </div>
            <el-switch
              v-model="widgetWeather"
              :loading="widgetWeatherBusy"
              @change="changeWidgetWeather"
            />
          </div>

          <div v-if="widgetWeather" class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.widget.weatherCity")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.widget.weatherCityDesc")
              }}</span>
            </div>
            <el-select
              v-model="widgetWeatherPlace"
              value-key="key"
              class="settings__city-select"
              filterable
              remote
              clearable
              :remote-method="searchWidgetWeatherCity"
              :loading="widgetWeatherCitySearching"
              :placeholder="widgetWeatherCity || t('pages.settings.widget.weatherCityPlaceholder')"
              @change="onWidgetWeatherCityChange"
            >
              <el-option
                v-for="item in widgetWeatherCityOptions"
                :key="item.key"
                :label="item.name"
                :value="item"
              >
                <span>{{ item.name }}</span>
                <span v-if="item.admin1 || item.country" class="settings__city-opt-meta">
                  {{ [item.admin1, item.country].filter(Boolean).join(" · ") }}
                </span>
              </el-option>
            </el-select>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('appearance')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.appearance }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.appearance")
            }}</span>
            <el-tag
              size="small"
              :type="font.scale === 'md' ? 'info' : 'primary'"
              effect="plain"
            >
              {{
                t("pages.settings.appearance.fontSize", {
                  size: font.current.base,
                })
              }}
            </el-tag>
          </div>
        </template>

        <div v-show="!collapsed.appearance" class="settings__rows">
          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.appearance.fontScale")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.appearance.fontScaleDesc")
              }}</span>
            </div>
          </div>
          <div class="settings__font-scales">
            <div
              v-for="s in FONT_SCALES"
              :key="s.value"
              class="settings__font-item"
              :class="{ active: font.scale === s.value }"
              @click="font.setScale(s.value)"
            >
              <el-icon
                v-if="font.scale === s.value"
                class="settings__font-check"
                ><Check
              /></el-icon>
              <span class="settings__font-base">{{ s.base }}px</span>
              <span class="settings__font-label">{{
                fontScaleLabels[s.value]
              }}</span>
            </div>
          </div>

          <div class="settings__row">
            <div class="settings__row-main">
              <span class="settings__row-label">{{
                t("pages.settings.appearance.density.label")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.appearance.density.desc")
              }}</span>
            </div>
          </div>
          <div class="settings__font-scales settings__density-scales">
            <div
              v-for="d in TABLE_DENSITIES"
              :key="d.value"
              class="settings__font-item"
              :class="{ active: density.density === d.value }"
              @click="density.setDensity(d.value)"
            >
              <el-icon
                v-if="density.density === d.value"
                class="settings__font-check"
                ><Check
              /></el-icon>
              <span class="settings__font-label">{{
                densityLabels[d.value]
              }}</span>
            </div>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('features')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.features }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.features")
            }}</span>
            <el-tag size="small" type="info" effect="plain">Features</el-tag>
            <span
              v-if="collapsed.features && featureFlags.length > 0"
              class="settings__badge"
            >
              {{
                t("pages.settings.features.count", {
                  count: featureFlags.length,
                })
              }}
            </span>
          </div>
        </template>

        <div v-show="!collapsed.features" class="settings__rows">
          <el-empty
            v-if="featureFlags.length === 0"
            :description="t('pages.settings.features.empty')"
            :image-size="56"
          />

          <div
            v-for="flag in featureFlags"
            :key="flag.key"
            class="settings__row"
          >
            <div class="settings__row-main">
              <span class="settings__row-label mono">{{ flag.key }}</span>
            </div>
            <el-switch v-model="flag.value" />
            <el-button
              size="small"
              text
              type="danger"
              :icon="Delete"
              @click="removeFeatureFlag(flag.key)"
            >
              {{ t("pages.settings.btn.remove") }}
            </el-button>
          </div>

          <div class="settings__add">
            <el-input
              v-model="newFeatureKey"
              :placeholder="t('pages.settings.features.placeholder')"
              class="settings__add-input"
              @keyup.enter="addFeatureFlag"
            />
            <el-button size="small" :icon="Plus" @click="addFeatureFlag">{{
              t("pages.settings.btn.add")
            }}</el-button>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('tools')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.tools }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.tools")
            }}</span>
            <el-tag size="small" type="info" effect="plain"
              >Ffmpeg / Adb / yt-dlp</el-tag
            >
          </div>
        </template>

        <div v-show="!collapsed.tools" class="settings__rows">
          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.tools.ffmpegPath")
              }}</span>
              <el-tag
                v-if="toolChecks.ffmpeg"
                size="small"
                :type="
                  toolChecks.ffmpeg.exists &&
                  toolChecks.ffmpeg.looksRight !== false
                    ? 'success'
                    : 'danger'
                "
                effect="plain"
              >
                {{ resultText(toolChecks.ffmpeg) }}
              </el-tag>
              <span v-else class="settings__row-desc">{{
                t("pages.settings.tools.ffmpegHint")
              }}</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="toolPaths.ffmpeg"
                :placeholder="t('pages.settings.tools.ffmpegPlaceholder')"
                clearable
                @blur="toolPaths.ffmpeg.trim() && checkTool('ffmpeg')"
              />
              <el-button
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="browseTool('ffmpeg')"
              >
                {{ t("pages.settings.btn.browse") }}
              </el-button>
            </div>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.tools.adbPath")
              }}</span>
              <el-tag
                v-if="toolChecks.adb"
                size="small"
                :type="
                  toolChecks.adb.exists && toolChecks.adb.looksRight !== false
                    ? 'success'
                    : 'danger'
                "
                effect="plain"
              >
                {{ resultText(toolChecks.adb) }}
              </el-tag>
              <span v-else class="settings__row-desc">{{
                t("pages.settings.tools.adbHint")
              }}</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="toolPaths.adb"
                :placeholder="t('pages.settings.tools.adbPlaceholder')"
                clearable
                @blur="toolPaths.adb.trim() && checkTool('adb')"
              />
              <el-button
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="browseTool('adb')"
              >
                {{ t("pages.settings.btn.browse") }}
              </el-button>
            </div>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.tools.scrcpyPath")
              }}</span>
              <el-tag
                v-if="toolChecks.scrcpy"
                size="small"
                :type="
                  toolChecks.scrcpy.exists &&
                  toolChecks.scrcpy.looksRight !== false
                    ? 'success'
                    : 'danger'
                "
                effect="plain"
              >
                {{ resultText(toolChecks.scrcpy) }}
              </el-tag>
              <span v-else class="settings__row-desc">{{
                t("pages.settings.tools.scrcpyHint")
              }}</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="toolPaths.scrcpy"
                :placeholder="t('pages.settings.tools.scrcpyPlaceholder')"
                clearable
                @blur="toolPaths.scrcpy.trim() && checkTool('scrcpy')"
              />
              <el-button
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="browseTool('scrcpy')"
              >
                {{ t("pages.settings.btn.browse") }}
              </el-button>
            </div>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.tools.ytdlpPath")
              }}</span>
              <el-tag
                v-if="toolChecks.ytdlp"
                size="small"
                :type="
                  toolChecks.ytdlp.exists && toolChecks.ytdlp.looksRight !== false
                    ? 'success'
                    : 'danger'
                "
                effect="plain"
              >
                {{ resultText(toolChecks.ytdlp) }}
              </el-tag>
              <span v-else class="settings__row-desc">{{
                t("pages.settings.tools.ytdlpHint")
              }}</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="toolPaths.ytdlp"
                :placeholder="t('pages.settings.tools.ytdlpPlaceholder')"
                clearable
                @blur="toolPaths.ytdlp.trim() && checkTool('ytdlp')"
              />
              <el-button
                :disabled="!fileBridgeAvailable"
                :icon="FolderOpened"
                @click="browseTool('ytdlp')"
              >
                {{ t("pages.settings.btn.browse") }}
              </el-button>
            </div>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('ai')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.ai }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.ai")
            }}</span>
            <el-tag size="small" type="info" effect="plain">{{
              t("pages.settings.ai.keyEchoTag")
            }}</el-tag>
            <span v-if="collapsed.ai" class="settings__badge">
              {{
                t("pages.settings.ai.providerCount", {
                  count: providers.length,
                })
              }}
            </span>
            <span class="settings__spacer" />
            <el-button
              size="small"
              type="primary"
              text
              :icon="Plus"
              @click.stop="openProviderDialog()"
            >
              {{ t("pages.settings.ai.addProvider") }}
            </el-button>
          </div>
        </template>

        <div v-show="!collapsed.ai" class="settings__rows">
          <el-alert
            type="info"
            :closable="false"
            show-icon
            class="settings__notice"
            :title="t('pages.settings.ai.alertTitle')"
            :description="t('pages.settings.ai.alertDescription')"
          />

          <div class="settings__group-title">
            {{ t("pages.settings.ai.builtInGroup") }}
          </div>
          <div
            v-for="provider in builtInProviders"
            :key="provider.name"
            class="settings__provider"
          >
            <div class="settings__provider-head">
              <span class="settings__provider-name">{{
                providerLabel(provider)
              }}</span>
              <el-tag size="small" effect="plain" type="info">{{
                provider.name
              }}</el-tag>
              <el-tag
                size="small"
                :type="provider.configured ? 'success' : 'danger'"
                effect="plain"
              >
                {{
                  provider.configured
                    ? t("pages.settings.status.configured")
                    : t("pages.settings.status.notConfigured")
                }}
              </el-tag>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="providerForms[provider.name]!.key"
                type="password"
                show-password
                autocomplete="off"
                :placeholder="t('pages.settings.ai.keyPlaceholder')"
                clearable
                class="settings__key-input"
              />
              <el-button
                :loading="providerForms[provider.name]!.testing"
                :icon="Connection"
                @click="testProvider(provider.name)"
              >
                {{ t("pages.settings.btn.testConnect") }}
              </el-button>
            </div>
            <div class="settings__field-head">
              <span class="settings__row-desc mono">{{
                provider.baseUrl || t("pages.settings.ai.baseUrlFromCode")
              }}</span>
            </div>
            <div
              v-if="providerForms[provider.name]!.result"
              class="settings__test-result"
            >
              <el-tag
                size="small"
                :type="
                  providerForms[provider.name]!.result!.ok
                    ? 'success'
                    : 'danger'
                "
                effect="plain"
              >
                {{
                  providerForms[provider.name]!.result!.ok
                    ? t("pages.settings.status.connected")
                    : t("pages.settings.status.failed")
                }}
              </el-tag>
              <span class="settings__row-desc">{{
                resultText(providerForms[provider.name]!.result)
              }}</span>
              <span
                v-if="providerForms[provider.name]!.result!.models?.length"
                class="settings__row-desc mono"
              >
                {{
                  joinList(
                    providerForms[provider.name]!.result!.models!.slice(0, 6),
                  )
                }}
              </span>
            </div>
          </div>

          <div class="settings__group-title">
            {{ t("pages.settings.ai.customGroup") }}
            <span class="settings__group-hint">{{
              t("pages.settings.ai.customGroupHint")
            }}</span>
          </div>

          <el-empty
            v-if="customProviders.length === 0"
            :description="t('pages.settings.ai.emptyCustom')"
            :image-size="56"
          />

          <div
            v-for="item in customProviders"
            :key="item.name"
            class="settings__provider"
          >
            <div class="settings__provider-head">
              <span class="settings__provider-name">{{ item.label }}</span>
              <el-tag
                size="small"
                :type="item.configured ? 'success' : 'danger'"
                effect="plain"
              >
                {{
                  item.configured
                    ? t("pages.settings.status.configured")
                    : t("pages.settings.status.notConfigured")
                }}
              </el-tag>
              <span class="settings__spacer" />
              <el-button
                size="small"
                text
                type="danger"
                :icon="Delete"
                @click="removeProvider(item)"
              >
                {{ t("pages.settings.btn.delete") }}
              </el-button>
            </div>

            <div class="settings__inline">
              <el-input
                v-model="providerForms[item.name]!.key"
                type="password"
                show-password
                autocomplete="off"
                :placeholder="t('pages.settings.ai.keyPlaceholder')"
                clearable
                class="settings__key-input"
              />
              <el-button
                :loading="providerForms[item.name]!.testing"
                :icon="Connection"
                @click="testProvider(item.name)"
              >
                {{ t("pages.settings.btn.testConnect") }}
              </el-button>
            </div>

            <div class="settings__inline settings__inline--sub">
              <span class="settings__sub-label">{{
                t("pages.settings.ai.baseUrlLabel")
              }}</span>
              <el-input
                v-model="providerForms[item.name]!.baseUrl"
                :placeholder="BASE_URL_PLACEHOLDER"
              />
            </div>
            <div class="settings__inline settings__inline--sub">
              <span class="settings__sub-label">{{
                t("pages.settings.ai.modelLabel")
              }}</span>
              <el-input
                v-model="providerForms[item.name]!.model"
                :placeholder="t('pages.settings.ai.modelPlaceholder')"
              />
            </div>

            <div
              v-if="providerForms[item.name]!.result"
              class="settings__test-result"
            >
              <el-tag
                size="small"
                :type="
                  providerForms[item.name]!.result!.ok ? 'success' : 'danger'
                "
                effect="plain"
              >
                {{
                  providerForms[item.name]!.result!.ok
                    ? t("pages.settings.status.connected")
                    : t("pages.settings.status.failed")
                }}
              </el-tag>
              <span class="settings__row-desc">{{
                resultText(providerForms[item.name]!.result)
              }}</span>
              <span
                v-if="providerForms[item.name]!.result!.models?.length"
                class="settings__row-desc mono"
              >
                {{
                  joinList(
                    providerForms[item.name]!.result!.models!.slice(0, 6),
                  )
                }}
              </span>
            </div>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('cloud')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.cloud }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.cloud")
            }}</span>
            <el-tag
              size="small"
              :type="musicForm.baseUrl.trim() ? 'success' : 'warning'"
              effect="plain"
            >
              {{
                musicForm.baseUrl.trim()
                  ? t("pages.settings.status.configured")
                  : t("pages.settings.status.notConfigured")
              }}
            </el-tag>
          </div>
        </template>

        <div v-show="!collapsed.cloud" class="settings__rows">
          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.cloud.apiLabel")
              }}</span>
              <el-tag
                v-if="musicForm.result"
                size="small"
                :type="musicForm.result.ok ? 'success' : 'danger'"
                effect="plain"
              >
                {{
                  musicForm.result.ok
                    ? t("pages.settings.status.connected")
                    : t("pages.settings.status.failed")
                }}
              </el-tag>
              <span v-else class="settings__row-desc">{{
                t("pages.settings.cloud.apiHint")
              }}</span>
            </div>
            <div class="settings__inline">
              <el-input
                v-model="musicForm.baseUrl"
                :placeholder="CLOUD_API_PLACEHOLDER"
                clearable
              />
              <el-button
                :loading="musicForm.testing"
                :disabled="musicForm.baseUrl.trim().length === 0"
                :icon="Connection"
                @click="testCloudApi"
              >
                {{ t("pages.settings.btn.testConnect") }}
              </el-button>
            </div>
            <span v-if="musicForm.result" class="settings__row-desc">
              {{
                musicForm.result.ok
                  ? t("pages.settings.cloud.okResult", {
                      latency: musicForm.result.latencyMs,
                      count: musicForm.result.songCount,
                    })
                  : resultText(musicForm.result)
              }}
            </span>
          </div>

          <el-alert
            type="info"
            :closable="false"
            show-icon
            :title="cloudApiHint"
          />
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('translate')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.translate }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.translate")
            }}</span>
            <el-tag
              size="small"
              :type="translateApi.url.trim() ? 'success' : 'warning'"
              effect="plain"
            >
              {{
                translateApi.url.trim()
                  ? t("pages.settings.status.configured")
                  : t("pages.settings.status.notConfigured")
              }}
            </el-tag>
          </div>
        </template>

        <div v-show="!collapsed.translate" class="settings__rows">
          <el-alert
            type="info"
            :closable="false"
            show-icon
            class="settings__notice"
            :title="t('pages.settings.translate.alertTitle')"
            :description="t('pages.settings.translate.alertDescription')"
          />

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.translate.endpointLabel")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.translate.endpointHint")
              }}</span>
            </div>
            <el-input
              v-model="translateApi.url"
              :placeholder="TRANSLATE_API_PLACEHOLDER"
              clearable
            />
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.translate.tokenLabel")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.translate.tokenHint")
              }}</span>
            </div>
            <el-input
              v-model="translateApi.token"
              type="password"
              show-password
              autocomplete="off"
              :placeholder="t('pages.settings.translate.tokenPlaceholder')"
              clearable
            />
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.translate.requestLabel")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.translate.requestHint")
              }}</span>
            </div>
            <pre class="settings__code">{{ TRANSLATE_API_REQUEST_SAMPLE }}</pre>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.translate.responseLabel")
              }}</span>
              <span class="settings__row-desc">{{
                t("pages.settings.translate.responseHint")
              }}</span>
            </div>
            <pre class="settings__code">{{ TRANSLATE_API_RESPONSE_SAMPLE }}</pre>
          </div>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card" v-if="nativeBridgeAvailable">
        <template #header>
          <div class="settings__head" @click="toggleCard('database')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.database }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.database")
            }}</span>
            <el-tag
              size="small"
              :type="database?.configured ? 'success' : 'danger'"
              effect="plain"
            >
              {{
                database?.configured
                  ? t("pages.settings.db.currentProvider", {
                      provider: dbProviderLabel,
                    })
                  : t("pages.settings.status.notConfigured")
              }}
            </el-tag>
          </div>
        </template>

        <div v-show="!collapsed.database" class="settings__rows">
          <el-alert
            type="info"
            :closable="false"
            show-icon
            class="settings__notice"
            :title="t('pages.settings.db.alertTitle')"
            :description="t('pages.settings.db.alertDescription')"
          />

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.db.providerLabel")
              }}</span>
            </div>
            <el-select v-model="dbForm.provider" class="settings__db-select">
              <el-option
                v-for="provider in DB_PROVIDERS"
                :key="provider.value"
                :value="provider.value"
                :label="t(provider.labelKey)"
              />
            </el-select>
          </div>

          <div class="settings__field-block">
            <div class="settings__field-head">
              <span class="settings__row-label">{{
                t("pages.settings.db.connStringLabel")
              }}</span>
            </div>
            <el-input
              v-model="dbForm.connectionString"
              type="textarea"
              :rows="3"
              :placeholder="t('pages.settings.db.connStringPlaceholder')"
            />
          </div>

          <div class="settings__actions">
            <el-button
              :loading="dbForm.testing"
              :disabled="dbForm.connectionString.trim().length === 0"
              :icon="Connection"
              @click="testDatabase"
            >
              {{ t("pages.settings.btn.testConnect") }}
            </el-button>
            <template v-if="dbForm.result">
              <el-tag
                size="small"
                :type="dbForm.result.ok ? 'success' : 'danger'"
                effect="plain"
              >
                {{
                  dbForm.result.ok
                    ? t("pages.settings.status.connected")
                    : t("pages.settings.status.failed")
                }}
              </el-tag>
              <span class="settings__row-desc">{{
                resultText(dbForm.result)
              }}</span>
            </template>
          </div>

          <el-alert
            v-if="database && !database.configured && database.problemKey"
            type="warning"
            :closable="false"
            show-icon
            :title="databaseProblemText"
          />
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head" @click="toggleCard('versionInfo')">
            <el-icon
              class="settings__caret"
              :class="{ 'is-open': !collapsed.versionInfo }"
            >
              <ArrowRight />
            </el-icon>
            <span class="settings__card-title">{{
              t("pages.settings.card.versionInfo")
            }}</span>
          </div>
        </template>

        <div v-show="!collapsed.versionInfo" class="settings__rows">
          <template v-if="nativeBridgeAvailable">
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.version")
              }}</span>
              <span class="settings__row-value mono"
                >v{{ about?.version || "—" }}</span
              >
            </div>
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.runtime")
              }}</span>
              <span class="settings__row-value mono"
                >.NET {{ about?.dotnet || "—" }}</span
              >
            </div>
            <div class="settings__row">
              <span class="settings__row-label">WebView2</span>
              <span class="settings__row-value mono">{{ webview2Text }}</span>
            </div>
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.os")
              }}</span>
              <span class="settings__row-value">{{ about?.os || "—" }}</span>
            </div>
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.checkUpdate")
              }}</span>
              <span class="settings__row-value settings__update">
                <el-button
                  size="small"
                  :loading="updateChecking"
                  @click="checkForUpdate"
                >
                  {{
                    updateChecking
                      ? t("pages.settings.about.checkUpdateChecking")
                      : t("pages.settings.about.checkUpdate")
                  }}
                </el-button>
                <template v-if="updateStatus">
                  <span
                    class="settings__update-status"
                    :class="`is-${updateStatus.kind}`"
                    >{{ updateStatus.text }}</span
                  >
                  <el-button
                    v-if="updateStatus.kind === 'update' && updateStatus.downloadUrl"
                    size="small"
                    type="primary"
                    :loading="updateInstalling"
                    @click="installUpdate"
                  >
                    {{
                      updateInstalling
                        ? installHint
                        : t("pages.settings.about.updateInstall")
                    }}
                  </el-button>
                  <el-button
                    v-if="updateStatus.kind === 'update' && updateStatus.url"
                    size="small"
                    type="primary"
                    link
                    @click="
                      hostApi.native.openExternal(updateStatus!.url ?? '')
                    "
                  >
                    {{ t("pages.settings.about.checkUpdateGo") }}
                  </el-button>
                </template>
              </span>
            </div>
          </template>

          <template v-else>
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.version")
              }}</span>
              <span class="settings__row-value">{{
                t("pages.settings.about.webBuild")
              }}</span>
            </div>
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.runtime")
              }}</span>
              <span class="settings__row-value mono">{{ browserLabel }}</span>
            </div>
            <div class="settings__row">
              <span class="settings__row-label">{{
                t("pages.settings.about.dataScope")
              }}</span>
              <span class="settings__row-value">{{
                t("pages.settings.about.dataScopeWeb")
              }}</span>
            </div>
          </template>
        </div>
      </el-card>

      <el-card shadow="never" class="settings__card">
        <template #header>
          <div class="settings__head settings__head--static">
            <span class="settings__card-title">{{
              t("pages.settings.card.about")
            }}</span>
            <el-tag size="small" type="success" effect="plain">{{
              about?.license || "MIT"
            }}</el-tag>
          </div>
        </template>

        <div class="settings__rows">
          <div class="settings__row">
            <span class="settings__row-label">{{
              t("pages.settings.about.author")
            }}</span>
            <span class="settings__row-value">{{
              t("pages.settings.about.authorName")
            }}</span>
          </div>
          <div class="settings__row">
            <span class="settings__row-label">{{
              t("pages.settings.about.officialAccount")
            }}</span>
            <span class="settings__row-value settings__row-desc">{{
              t("pages.settings.about.authorDesc")
            }}</span>
          </div>
          <div class="settings__official-account">
            <img
              src="@/assets/wechat-official-account.png"
              :alt="t('pages.settings.about.officialAccountAlt')"
            />
          </div>

          <div class="settings__row">
            <span class="settings__row-label">{{
              t("pages.settings.about.site")
            }}</span>
            <a
              class="settings__row-value settings__link"
              href="https://yuandl.cn"
              target="_blank"
              rel="noopener"
            >
              {{ t("pages.settings.about.siteLink") }}
            </a>
          </div>
          <div class="settings__sponsor">
            <span class="settings__row-desc">{{
              t("pages.settings.about.sponsor")
            }}</span>
            <div class="settings__sponsor-qr">
              <img
                src="@/assets/sponsor-wechat.jpg"
                :alt="t('pages.settings.about.sponsorWechatAlt')"
              />
              <img
                src="@/assets/sponsor-alipay.jpg"
                :alt="t('pages.settings.about.sponsorAlipayAlt')"
              />
            </div>
          </div>
        </div>
      </el-card>

    </div>

    <div class="settings__footer">
      <span class="settings__footer-hint">
        {{
          settings?.exists
            ? t("pages.settings.footer.mergeHint")
            : t("pages.settings.footer.createHint")
        }}
      </span>
      <span class="settings__spacer" />
      <el-button :icon="RefreshLeft" :disabled="saving" @click="loadSettings">{{
        t("pages.settings.btn.discard")
      }}</el-button>
      <el-button type="primary" :loading="saving" :icon="DocumentChecked" @click="save">{{
        t("pages.settings.btn.save")
      }}</el-button>
    </div>

    <el-dialog
      v-model="providerDialogVisible"
      :title="t('pages.settings.dialog.addProviderTitle')"
      width="560px"
      align-center
    >
      <div class="settings__dialog">
        <div class="settings__dialog-field">
          <span class="settings__sub-label">{{
            t("pages.settings.dialog.templateLabel")
          }}</span>
          <el-select
            v-model="providerDraft.templateKey"
            :placeholder="t('pages.settings.dialog.templatePlaceholder')"
            class="settings__dialog-select"
            @change="applyTemplate"
          >
            <el-option
              v-for="template in usableTemplates"
              :key="template.labelKey"
              :value="template.key || template.labelKey"
              :label="
                template.exists
                  ? t('pages.settings.dialog.templateExists', {
                      name: templateLabel(template),
                    })
                  : templateLabel(template)
              "
            />
          </el-select>
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">{{
            t("pages.settings.dialog.providerNameLabel")
          }}</span>
          <el-input
            v-model="providerDraft.name"
            :placeholder="t('pages.settings.dialog.providerNamePlaceholder')"
          />
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">{{
            t("pages.settings.dialog.baseUrlLabel")
          }}</span>
          <el-input
            v-model="providerDraft.baseUrl"
            :placeholder="t('pages.settings.dialog.baseUrlPlaceholder')"
          />
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">{{
            t("pages.settings.dialog.modelLabel")
          }}</span>
          <el-input
            v-model="providerDraft.model"
            :placeholder="t('pages.settings.dialog.modelPlaceholder')"
          />
        </div>

        <div class="settings__dialog-field">
          <span class="settings__sub-label">API Key</span>
          <el-input
            v-model="providerDraft.apiKey"
            type="password"
            show-password
            :placeholder="t('pages.settings.dialog.apiKeyPlaceholder')"
          />
        </div>
      </div>

      <template #footer>
        <el-button @click="providerDialogVisible = false">{{
          t("pages.settings.btn.cancel")
        }}</el-button>
        <el-button
          type="primary"
          :loading="providerSaving"
          :icon="DocumentChecked"
          @click="saveNewProvider"
        >
          {{ t("pages.settings.btn.save") }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.settings {
  display: flex;
  flex-direction: column;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.settings__bar {
  flex-shrink: 0;
}

.settings__bar-inner {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.settings__title {
  font-size: var(--ydl-font-base);
  font-weight: 600;
}

.settings__hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-width: 40ch;
}

.settings__spacer {
  flex: 1 1 0;
  min-width: 0;
}

.settings__body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.settings__card {
  /* 禁止卡片在 flex 列里被压缩：内容超出视口时由 .settings__body 统一滚动。
     不加这条，卡片会被 flex 压扁 —— 表现为 card body 出现内部滚动条、
     折叠卡标题被裁掉一截。 */
  flex-shrink: 0;

  :deep(> .el-card__header) {
    padding: 0;
  }

  /* padding 放在 .settings__rows 而不是 el-card__body：
     折叠后 rows 是 display:none，卡片就只剩标题栏，不会留一条空白底边 */
  :deep(> .el-card__body) {
    padding: 0;
  }
}

/* 可点击的卡头（折叠开关） */
.settings__head {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 14px;
  cursor: pointer;
  user-select: none;

  &:hover {
    background: var(--el-fill-color-light);
  }

  /* 关于卡不可折叠：去掉手型与悬停反馈，避免误导用户去点 */
  &--static {
    cursor: default;

    &:hover {
      background: transparent;
    }
  }
}

.settings__caret {
  transition: transform 0.2s ease;
  color: var(--el-text-color-secondary);

  &.is-open {
    transform: rotate(90deg);
  }
}

.settings__card-title {
  font-size: var(--ydl-font-base);
  font-weight: 600;
}

.settings__badge {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.settings__rows {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 12px 14px;
}

.settings__row {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 0;

  & + .settings__row {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__row-main {
  flex: 1 1 0;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.settings__row-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-primary);
}

.settings__row-desc {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  line-height: 1.6;
}

/* 协议样例（翻译自定义 API 的请求/响应）：内陷区 + 等宽字体，浅色深浅主题都成立 */
.settings__code {
  margin: 0;
  padding: 10px 12px;
  border-radius: var(--el-border-radius-base);
  background: var(--ydl-surface-sunken);
  color: var(--el-text-color-regular);
  font-family: var(--ydl-font-mono);
  font-size: var(--ydl-font-xs);
  line-height: 1.65;
  white-space: pre-wrap;
  word-break: break-word;
}

.settings__row-value {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  margin-left: auto;
}

.settings__link {
  color: var(--el-color-primary);
  text-decoration: none;

  &:hover {
    text-decoration: underline;
  }
}

/* 手动检查更新：按钮 + 结果文本同排 */
.settings__update {
  display: inline-flex;
  align-items: center;
  gap: 10px;
}

.settings__update-status {
  font-size: 12px;

  /* 已是最新 */
  &.is-ok {
    color: var(--el-color-success);
  }

  /* 发现新版本 */
  &.is-update {
    color: var(--el-color-warning);
  }

  /* 检查失败 */
  &.is-error {
    color: var(--el-color-danger);
  }
}

.settings__add {
  display: flex;
  align-items: center;
  gap: 8px;
  padding-top: 8px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.settings__add-input {
  max-width: 320px;
}

.settings__notice {
  margin-bottom: 10px;
}

/* 外观：字号档位 */

.settings__font-scales {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  padding: 4px 0 8px;
}

/* 挂件尺寸单选组：与上面 row 标签拉开一点距离 */
.settings__widget-presets {
  padding: 0 0 10px;
}

/* 行内「输入框 + 保存」：与设置页其它行右侧的开关保持同一视觉节奏 */
.settings__inline {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
}

/* 天气城市远程搜索下拉：占位显示当前城市，选项右侧给省/国归属 */
.settings__city-select {
  width: 220px;
  flex: none;
}

.settings__city-opt-meta {
  float: right;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}


.settings__font-item {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
  min-width: 88px;
  padding: 10px 12px;
  border: 1px solid var(--el-border-color);
  border-radius: 6px;
  cursor: pointer;
  user-select: none;
  transition:
    border-color 0.15s ease,
    background 0.15s ease;

  &:hover {
    border-color: var(--el-color-primary-light-5);
  }

  &.active {
    border-color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }
}

.settings__font-check {
  position: absolute;
  top: 4px;
  right: 4px;
  color: var(--el-color-primary);
}

.settings__font-base {
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.settings__font-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

/* 工具路径 / 数据库表单块 */

.settings__field-block {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 8px 0;

  & + .settings__field-block {
    border-top: 1px solid var(--el-border-color-lighter);
  }
}

.settings__field-head {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.settings__inline {
  display: flex;
  gap: 8px;
  align-items: center;

  .el-input {
    flex: 1 1 0;
    min-width: 0;
  }

  &--sub {
    .el-input {
      flex: 1 1 0;
    }
  }
}

.settings__sub-label {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  flex-shrink: 0;
  width: 76px;
}

.settings__db-select {
  max-width: 280px;
}

.settings__actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding: 8px 0;
}

/* AI 供应商 */

.settings__group-title {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
  padding: 10px 0 4px;
  border-top: 1px solid var(--el-border-color-lighter);
}

.settings__group-hint {
  font-size: var(--ydl-font-xs);
  font-weight: 400;
  color: var(--el-text-color-secondary);
}

.settings__provider {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px 0;

  & + .settings__provider {
    border-top: 1px dashed var(--el-border-color-lighter);
  }
}

.settings__provider-head {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.settings__provider-name {
  font-size: var(--ydl-font-xs);
  font-weight: 600;
  color: var(--el-text-color-primary);
}

.settings__key-input {
  font-family: var(--ydl-font-mono, monospace);
}

.settings__test-result {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
  padding-left: 4px;
}

/* 关于 */

.settings__official-account {
  display: flex;
  padding: 4px 0 12px;

  img {
    width: 300px;
    max-width: 100%;
    height: auto;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

.settings__sponsor {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 8px 0;
}

.settings__sponsor-qr {
  display: flex;
  gap: 16px;

  img {
    width: 128px;
    height: auto;
    border-radius: 6px;
    border: 1px solid var(--el-border-color-lighter);
  }
}

/* 对话框 */

.settings__dialog {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.settings__dialog-field {
  display: flex;
  align-items: center;
  gap: 10px;

  .el-input,
  .el-select {
    flex: 1 1 0;
    min-width: 0;
  }
}

.settings__dialog-select {
  width: 100%;
}

/* 底栏 */

.settings__footer {
  flex-shrink: 0;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 10px 14px;
  border: 1px solid var(--el-border-color);
  border-radius: 4px;
  background: var(--el-fill-color-lighter);
}

.settings__footer-hint {
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.mono {
  font-family: var(--ydl-font-mono, monospace);
}
</style>

