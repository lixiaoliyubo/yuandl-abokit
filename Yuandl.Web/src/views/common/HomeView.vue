<!--
  工具：首页（菜单：置顶一级项）
  路由：/
  前后端链路：hostApi.home（收藏库）、utils/toolCatalog（菜单常量派生）、composables/useRecentTools（本机使用记录）
-->

<script setup lang="ts">
import {
  DocumentChecked,
  EditPen,
  Refresh,
  RefreshLeft,
  Search,
} from "@element-plus/icons-vue";
import ShortcutKeys from "@/components/ShortcutKeys.vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { HostCallError, formatHostError } from "@/api/bridge";
import { glyphFromHex, menuGlyphByRoute } from "@/stores/nav";
import { legacyPageTitleKeys } from "@/navigation/menu";
import { buildToolCatalog, type ToolEntry, type ToolGroup } from "@/utils/toolCatalog";
import { clearRecentTools, recentTools } from "@/composables/useRecentTools";
import type {
  HomeShortcutDescription,
  NavCardDto,
  ShortcutKeyPress,
} from "@/types/host";

defineOptions({ name: "home" });

/**
 * 首页 —— 工具入口，而不是「收藏陈列墙」。
 *
 * 结构（自上而下）：全局搜索 → 常用工具（收藏）→ 最近使用 → 按分类浏览。
 *
 * 🔴 三条设计约束（用户 2026-11-16 定）：
 *    ① **永不空白**：常用与最近都可以为空，分类浏览恒有内容（由菜单常量派生）；
 *    ② **收藏全部入库**：常用区读宿主 `FavoriteTool_Info`（路由唯一键），
 *       本页不写 localStorage；最近使用属本机偏好，留在 localStorage；
 *    ③ **分类与侧栏同源**：分类 = 菜单分组、工具 = 菜单项，图标/标题都取自菜单常量，
 *       不另维护一套分类表。
 */

const router = useRouter();
const { t, te, locale } = useI18n();

const nativeBridgeAvailable = isDomainAvailable("native");

/* 收藏（数据库） */

const loading = ref(false);
/**
 * 🔴 结构性错误用 **key** 存，渲染时 `t()` 解析 ——
 *    一次性 `t()` 快照会导致切语言后错误提示留在旧语言。
 */
const loadErrorKey = ref<string | null>(null);
/** 运行时错误消息快照（与 key 分开：快照是「那一刻」的语义） */
const loadErrorText = ref<string | null>(null);
/** 最终上屏的错误文案 */
const loadError = computed(() =>
  loadErrorKey.value ? t(loadErrorKey.value) : loadErrorText.value,
);
/** 已收藏的工具（宿主 `FavoriteTool_Info`，路由 + 快捷键） */
const cards = ref<NavCardDto[]>([]);
/** 目标库的脱敏描述（排障用） */
const dbTarget = ref("");
/** 卡片热键重建摘要 —— 存词条 key + 参数，渲染时 `t()` 解析 */
const hotkeySummaryKey = ref("");
const hotkeySummaryParams = ref<Record<string, string | number>>({});
const hotkeySummary = computed(() =>
  hotkeySummaryKey.value
    ? t(hotkeySummaryKey.value, hotkeySummaryParams.value)
    : "",
);

/** 载入收藏：宿主内取收藏库；浏览器直开没有库，常用区退化为引导条 */
async function loadCards(): Promise<void> {
  if (!nativeBridgeAvailable) {
    cards.value = [];
    loadErrorKey.value = null;
    loadErrorText.value = null;
    hotkeySummaryKey.value = "";
    hotkeySummaryParams.value = {};
    return;
  }

  loading.value = true;
  loadErrorKey.value = null;
  loadErrorText.value = null;

  try {
    const result = await hostApi.home.cards();
    cards.value = result.cards;
    dbTarget.value = result.db;
    hotkeySummaryKey.value = result.hotkeysKey;
    hotkeySummaryParams.value = result.hotkeysParams;
  } catch (cause: unknown) {
    loadErrorKey.value = null;
    loadErrorText.value = formatHostError(cause);
    cards.value = [];
  } finally {
    loading.value = false;
  }
}

void loadCards();

/* 工具目录（菜单常量派生，供搜索与分类浏览） */

const catalog: ToolGroup[] = buildToolCatalog(router, nativeBridgeAvailable);
const allTools: ToolEntry[] = catalog.flatMap((group) => group.items);
const toolByRoute = new Map(allTools.map((tool) => [tool.route, tool]));

/** 分类/工具规模（替换旧版「共 N 张卡片 · 已设快捷键 N」——那句统计信息价值太低） */
const catalogStats = computed(() =>
  t("pages.home.catalogStats", {
    groups: catalog.length,
    tools: allTools.length,
  }),
);

/* 搜索 */

const keyword = ref("");
const activeIndex = ref(0);
const searchRef = ref<{ focus: () => void } | null>(null);

/** 一次搜索的命中项与其得分（得分只用于排序，不展示） */
interface ScoredTool {
  tool: ToolEntry;
  score: number;
}

/**
 * 给一个工具打分。
 *
 * 名称前缀 > 名称包含 > 分类包含 > 描述包含：用户打「json」时
 * 「JSON 格式化」必须排在「把 JSON 转成 …」的描述命中之前。
 */
function scoreOf(tool: ToolEntry, query: string): number {
  const title = titleOfTool(tool).toLowerCase();
  if (title.startsWith(query)) return 100;
  if (title.includes(query)) return 80;
  if (t(tool.titleKey).toLowerCase().includes(query)) return 60;

  const group = t(groupTitleKeyOf(tool.groupKey)).toLowerCase();
  if (group.includes(query)) return 40;

  if (descOfTool(tool).toLowerCase().includes(query)) return 20;
  return 0;
}

/** 搜索结果（最多 8 条，按得分降序） */
const results = computed<ToolEntry[]>(() => {
  const query = keyword.value.trim().toLowerCase();
  if (!query) return [];

  const scored: ScoredTool[] = [];
  for (const tool of allTools) {
    const score = scoreOf(tool, query);
    if (score > 0) scored.push({ tool, score });
  }

  return scored
    .sort((a, b) => b.score - a.score)
    .slice(0, 8)
    .map((item) => item.tool);
});

/** 关键词非空即进入搜索结果态（替代下面三个区块） */
const searchActive = computed(() => keyword.value.trim().length > 0);

/** 搜索结果计数文案 */
const resultsText = computed(() =>
  t("pages.home.resultsCount", { count: results.value.length }),
);

/** 分类标题词条 key（菜单分组约定：`pages.routeTitles.group.<groupKey>`） */
function groupTitleKeyOf(groupKey: string): string {
  return `pages.routeTitles.group.${groupKey}`;
}

/** 工具标题：词条缺失时回落路由，避免把 key 打到界面上 */
function titleOfTool(tool: ToolEntry): string {
  return te(tool.titleKey) ? t(tool.titleKey) : tool.route;
}

/** 工具描述：词条缺失返回空串（模板据此不渲染该行） */
function descOfTool(tool: ToolEntry): string {
  return te(tool.descKey) ? t(tool.descKey) : "";
}

/** 工具图标：优先菜单常量码位（与侧栏同图标） */
function glyphOfTool(tool: ToolEntry): string {
  return glyphFromHex(tool.icon);
}

/** 打开工具：收藏项标记为未迁移时只提示，不跳路由表外的地址 */
function openTool(route: string): void {
  const card = cards.value.find((item) => item.route === route);
  if (card && !card.migrated) {
    ElMessage.warning(
      t("pages.home.cardNotMigrated", { title: titleOfCard(card) }),
    );
    return;
  }
  void router.push(route);
}

/** 搜索结果键盘导航：↑↓ 改高亮、Enter 打开、Esc 清空 */
function onSearchKeydown(event: KeyboardEvent): void {
  if (!searchActive.value) return;

  if (event.key === "ArrowDown") {
    event.preventDefault();
    if (results.value.length > 0) {
      activeIndex.value = (activeIndex.value + 1) % results.value.length;
    }
    return;
  }

  if (event.key === "ArrowUp") {
    event.preventDefault();
    if (results.value.length > 0) {
      activeIndex.value =
        (activeIndex.value - 1 + results.value.length) % results.value.length;
    }
    return;
  }

  if (event.key === "Enter") {
    const target = results.value[activeIndex.value];
    if (target) {
      event.preventDefault();
      openTool(target.route);
    }
    return;
  }

  if (event.key === "Escape") {
    event.preventDefault();
    keyword.value = "";
  }
}

/** 关键词变化后把高亮复位到第一条 */
watch(keyword, () => {
  activeIndex.value = 0;
});

/**
 * Ctrl+K 聚焦搜索。
 *
 * 只在首页挂载期间生效；输入框里已有焦点时不再抢（浏览器默认无冲突，这里只为幂等）。
 */
function onGlobalKeydown(event: KeyboardEvent): void {
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
    event.preventDefault();
    searchRef.value?.focus();
  }
}

/* 最近使用（本机 localStorage） */

/**
 * 最近使用列表 —— 记录在 `App.vue` 的路由监听里（已滤掉 404 与首页自身）。
 *
 * 只展示仍存在于目录里的路由：菜单改过之后残留的旧路径不显示，也不会点出 404。
 */
const recentList = computed(() =>
  recentTools.value
    .map((entry) => {
      const tool = toolByRoute.get(entry.path);
      return tool ? { tool, at: entry.at } : null;
    })
    .filter((item): item is { tool: ToolEntry; at: number } => item !== null)
    .slice(0, 6),
);

/** 相对时间（「5 分钟前」/「昨天」）—— 用 Intl 按当前语言渲染，不占词条 */
function relativeTime(at: number): string {
  const diff = Date.now() - at;
  const formatter = new Intl.RelativeTimeFormat(locale.value, {
    numeric: "auto",
  });

  const minute = 60_000;
  const hour = 60 * minute;
  const day = 24 * hour;

  if (diff < hour) {
    return formatter.format(-Math.max(1, Math.round(diff / minute)), "minute");
  }
  if (diff < day) {
    return formatter.format(-Math.round(diff / hour), "hour");
  }
  if (diff < 7 * day) {
    return formatter.format(-Math.round(diff / day), "day");
  }

  return new Intl.DateTimeFormat(locale.value, {
    month: "numeric",
    day: "numeric",
  }).format(at);
}

/** 清空最近使用 */
function clearRecent(): void {
  clearRecentTools();
  ElMessage.success(t("pages.home.recentCleared"));
}

/* 分类浏览（原地展开） */

/** 当前展开的分类；`null` 表示全部收起 */
const expandedGroup = ref<string | null>(null);

/** 展开/收起一个分类（同时只展开一个，避免页面被拉得过长） */
function toggleGroup(groupKey: string): void {
  expandedGroup.value = expandedGroup.value === groupKey ? null : groupKey;
}

/** 当前展开分类的工具清单 */
const expandedItems = computed<ToolEntry[]>(
  () =>
    catalog.find((group) => group.groupKey === expandedGroup.value)?.items ?? [],
);

/* 收藏卡片：标题 / 描述 / 图标（沿用旧口径，兼容宿主旧数据） */

/**
 * 收藏卡片图标。
 *
 * 🔴 优先用**侧边菜单常量**的码位：同一功能在侧栏与卡片必须是同一个图标；
 *    菜单里没有该路由时回落宿主换算好的 `iconGlyph`。
 */
function glyphOfCard(card: NavCardDto): string {
  const fromMenu = card.route ? menuGlyphByRoute.get(card.route) : undefined;
  return fromMenu
    ? glyphFromHex(fromMenu)
    : String.fromCharCode(card.iconGlyph);
}

/** 收藏卡片标题：词条 key → 旧类名映射 → 目录标题 → 原始名称 */
function titleOfCard(card: NavCardDto): string {
  if (card.titleKey && te(card.titleKey)) {
    return t(card.titleKey);
  }

  const fallbackKey = card.name ? legacyPageTitleKeys[card.name] : undefined;
  if (fallbackKey && te(fallbackKey)) {
    return t(fallbackKey);
  }

  // 宿主给的 titleKey 与前端词条不同步时，用目录里同一路由的标题兜底
  const tool = card.route ? toolByRoute.get(card.route) : undefined;
  if (tool) {
    return titleOfTool(tool);
  }

  return card.name ?? card.route ?? "";
}

/** 收藏卡片描述：与标题同一个 key，取自 `pages.homeCardDesc` */
function descOfCard(card: NavCardDto): string {
  const key = card.titleKey?.startsWith("pages.routeTitles.")
    ? "pages.homeCardDesc." + card.titleKey.slice("pages.routeTitles.".length)
    : card.route
      ? "pages.homeCardDesc." + routeNameKey(card.route)
      : "";

  return key && te(key) ? t(key) : "";
}

/** 路由 → 词条键名（`/encoding/base64` → `encodingBase64`），与路由 `name` 同口径 */
function routeNameKey(route: string): string {
  const resolved = router.resolve(route);
  return typeof resolved.name === "string" ? resolved.name : "";
}

/** 卡片悬浮提示：描述为空时不加后缀（避免出现只有括号的提示） */
function cardTitle(card: NavCardDto): string {
  const desc = descOfCard(card);
  if (!desc) {
    return titleOfCard(card);
  }

  return card.migrated ? desc : `${desc}${t("pages.home.notMigratedSuffix")}`;
}

/* 快捷键设置对话框（逻辑与旧版一致，仅入口挪到收藏卡片上） */

const dialogVisible = ref(false);
const dialogCard = ref<NavCardDto | null>(null);
const description = ref<HomeShortcutDescription | null>(null);
const saving = ref(false);
/** 最近一次按键的**原始**上报（保存时原样交给宿主，由宿主换算与校验） */
const lastPress = ref<ShortcutKeyPress | null>(null);

/** 旧 `ShortcutControl.OnKeyboardPressed` 的「无效快捷键」条件 */
const showInvalid = computed(() => {
  const desc = description.value;
  if (!desc) {
    return false;
  }

  // 系统保留组合单独提示「被系统占用」，不混进笼统的「无效快捷键」
  if (desc.systemReserved) {
    return false;
  }

  // 键数不足（两个键的组合，如 Ctrl+F）也单独提示
  if (desc.tooFewKeys) {
    return false;
  }

  return desc.hasMainKey && !desc.accessible && !desc.valid;
});

/** 键数不足下限（两个键的组合，如 Ctrl+F，会被系统抢占） */
const showTooFewKeys = computed(
  () => description.value?.tooFewKeys === true && description.value.hasMainKey,
);

/** 系统占用原因文案：宿主只回稳定标识，文案归词条 */
const reservedReasonText = computed(() => {
  const key = description.value?.reservedKey;
  if (!key) {
    return "";
  }

  const path = `pages.common.shortcutReserved.reasons.${key}`;
  const text = t(path);

  return text === path ? t("pages.common.shortcutReserved.fallback") : text;
});

/** 打开对话框 */
function openDialog(card: NavCardDto): void {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.home.hostUnavailable"));
    return;
  }

  dialogCard.value = card;
  description.value = null;
  lastPress.value = null;
  dialogVisible.value = true;

  // 打开时以「库里已保存的快捷键」为初始态
  void describe(card.shortcutJson);
  window.addEventListener("keydown", onDialogKeyDown, true);
}

/** 关闭对话框 */
function closeDialog(): void {
  window.removeEventListener("keydown", onDialogKeyDown, true);
  dialogVisible.value = false;
  dialogCard.value = null;
  description.value = null;
  lastPress.value = null;
}

/** 请求宿主把原始按键翻成键名 / 文本 / 有效性（键名换算只有宿主那一份实现） */
async function describe(input: ShortcutKeyPress | string): Promise<void> {
  try {
    description.value = await hostApi.home.describeShortcut(input);
  } catch (cause: unknown) {
    ElMessage.error(
      t("pages.home.parseFailed", { msg: formatHostError(cause) }),
    );
  }
}

/**
 * 对话框期间的按键捕获。
 *
 * 🔴 只在本窗口获得焦点时收得到按键 —— 正好符合语义；
 *    代价是 Win 组合键基本拿不到（OS 会先吃掉 Win+D / Win+E 之类）。
 */
function onDialogKeyDown(event: KeyboardEvent): void {
  event.preventDefault();
  event.stopPropagation();

  const code = event.keyCode > 0 ? event.keyCode : 0;
  const press: ShortcutKeyPress = {
    win: event.metaKey || code === 91 || code === 92,
    ctrl: event.ctrlKey,
    alt: event.altKey,
    shift: event.shiftKey,
    code: isModifierKey(code) ? 0 : code,
  };

  lastPress.value = press;
  void describe(press);
}

/** 修饰键自身的虚拟码（按这些键时不算「按下了主键」） */
function isModifierKey(code: number): boolean {
  return (
    code === 16 || code === 17 || code === 18 || code === 91 || code === 92
  );
}

/** 重置：回到库里已保存的那一组 */
function resetDialog(): void {
  if (!dialogCard.value) {
    return;
  }

  lastPress.value = null;
  void describe(dialogCard.value.shortcutJson);
}

/** 保存对话框 */
async function saveDialog(): Promise<void> {
  const card = dialogCard.value;
  const press = lastPress.value;

  if (!card || !press || !description.value?.savable) {
    return;
  }

  saving.value = true;
  try {
    const result = await hostApi.home.setShortcut(card.id, press);

    hotkeySummaryKey.value = result.hotkeysKey;
    hotkeySummaryParams.value = result.hotkeysParams;
    await loadCards();
    closeDialog();
    ElMessage.success(t("pages.home.shortcutSaved"));
  } catch (cause: unknown) {
    if (cause instanceof HostCallError && cause.code === "HotkeyDuplicate") {
      ElMessage.error(t("pages.home.shortcutDuplicate"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "HotkeyTooFewKeys"
    ) {
      ElMessage.error(formatHostError(cause));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "SystemReservedShortcut"
    ) {
      ElMessage.error(t("pages.home.systemReserved"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "HotkeyOccupied"
    ) {
      ElMessage.error(t("pages.home.shortcutOccupied"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "GlobalHookActive"
    ) {
      ElMessage.warning(t("pages.home.globalHookActive"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "InvalidShortcut"
    ) {
      ElMessage.error(formatHostError(cause));
    } else {
      ElMessage.error(
        t("pages.home.saveFailed", { msg: formatHostError(cause) }),
      );
    }
  } finally {
    saving.value = false;
  }
}

onMounted(() => {
  window.addEventListener("keydown", onGlobalKeydown, true);
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", onGlobalKeydown, true);
  window.removeEventListener("keydown", onDialogKeyDown, true);
});
</script>

<template>
  <div class="home">
    <div class="home__search">
      <el-input
        ref="searchRef"
        v-model="keyword"
        class="home__search-input"
        :placeholder="t('pages.home.searchPlaceholder')"
        clearable
        @keydown="onSearchKeydown"
      >
        <template #prefix>
          <el-icon><Search /></el-icon>
        </template>
        <template #suffix>
          <span class="home__kbd">Ctrl K</span>
        </template>
      </el-input>

      <span class="home__stats">{{ catalogStats }}</span>

      <el-tooltip v-if="hotkeySummary" :content="hotkeySummary" placement="bottom">
        <span class="home__hotkeys">{{ t('pages.home.globalHotkeys') }}</span>
      </el-tooltip>

      <el-button
        text
        :icon="Refresh"
        :loading="loading"
        :title="t('pages.home.refresh')"
        @click="loadCards"
      />
    </div>

    <el-alert
      v-if="loadError"
      type="error"
      :closable="false"
      show-icon
      :title="loadError"
      :description="dbTarget ? t('pages.home.dbTarget', { db: dbTarget }) : undefined"
    />

    <template v-if="searchActive">
      <div class="home__results-head">
        <span>{{ resultsText }}</span>
        <span class="home__tips">{{ t('pages.home.searchTips') }}</span>
      </div>

      <div v-if="results.length === 0" class="home__hint-card">
        {{ t('pages.home.noResults', { keyword: keyword.trim() }) }}
      </div>

      <div v-else class="home__results">
        <button
          v-for="(tool, index) in results"
          :key="tool.route"
          type="button"
          class="result"
          :class="{ 'is-active': index === activeIndex }"
          @click="openTool(tool.route)"
          @mouseenter="activeIndex = index"
        >
          <span class="yd-glyph result__icon">{{ glyphOfTool(tool) }}</span>
          <span class="result__title">{{ titleOfTool(tool) }}</span>
          <span class="result__desc">{{ descOfTool(tool) }}</span>
          <span class="result__group">{{ t(groupTitleKeyOf(tool.groupKey)) }}</span>
        </button>
      </div>
    </template>

    <template v-else>
      <section class="home__section">
        <div class="home__section-head">
          <h3>{{ t('pages.home.favoritesTitle') }}</h3>
          <span v-if="cards.length" class="home__count">{{
            t('pages.home.countItems', { count: cards.length })
          }}</span>
        </div>

        <div v-if="cards.length === 0" class="home__hint-card">
          {{ t('pages.home.favoritesEmpty') }}
        </div>

        <div v-else v-loading="loading" class="home__wall">
          <div
            v-for="card in cards"
            :key="card.id"
            class="card"
            :class="{ 'card--unmigrated': !card.migrated }"
            :title="cardTitle(card)"
            tabindex="0"
            @click="openTool(card.route ?? '')"
            @keydown.enter="openTool(card.route ?? '')"
          >
            <div class="card__top">
              <span
                class="yd-glyph card__icon"
                :class="{ 'is-fallback': !card.iconKnown }"
              >
                {{ glyphOfCard(card) }}
              </span>
              <span class="card__title">{{ titleOfCard(card) }}</span>
              <el-button
                class="card__edit"
                text
                :icon="EditPen"
                :title="t('pages.home.activateShortcut')"
                @click.stop="openDialog(card)"
              />
            </div>

            <div v-if="descOfCard(card)" class="card__desc">{{ descOfCard(card) }}</div>

            <div class="card__bottom">
              <span v-if="card.keys.length > 0" class="card__keys">
                <ShortcutKeys :keys="card.keys" size="small" />
              </span>
              <span v-if="!card.migrated" class="card__badge">{{
                t('pages.home.notMigratedBadge')
              }}</span>
            </div>
          </div>
        </div>
      </section>

      <section v-if="recentList.length > 0" class="home__section">
        <div class="home__section-head">
          <h3>{{ t('pages.home.recentTitle') }}</h3>
          <button type="button" class="home__link" @click="clearRecent">
            {{ t('pages.home.recentClear') }}
          </button>
        </div>

        <div class="home__chips">
          <button
            v-for="item in recentList"
            :key="item.tool.route"
            type="button"
            class="chip"
            @click="openTool(item.tool.route)"
          >
            <span class="yd-glyph chip__icon">{{ glyphOfTool(item.tool) }}</span>
            <span class="chip__title">{{ titleOfTool(item.tool) }}</span>
            <span class="chip__time">{{ relativeTime(item.at) }}</span>
          </button>
        </div>
      </section>

      <section class="home__section">
        <div class="home__section-head">
          <h3>{{ t('pages.home.categoriesTitle') }}</h3>
          <span class="home__tips">{{ t('pages.home.categoriesHint') }}</span>
        </div>

        <div class="home__cats">
          <button
            v-for="group in catalog"
            :key="group.groupKey"
            type="button"
            class="cat"
            :class="{ 'is-active': expandedGroup === group.groupKey }"
            @click="toggleGroup(group.groupKey)"
          >
            <span class="yd-glyph cat__icon">{{ glyphFromHex(group.icon) }}</span>
            <span class="cat__body">
              <span class="cat__title">{{ t(group.titleKey) }}</span>
              <span class="cat__count">{{
                t('pages.home.countTools', { count: group.items.length })
              }}</span>
            </span>
          </button>
        </div>

        <div v-if="expandedGroup" class="home__group-tools">
          <button
            v-for="tool in expandedItems"
            :key="tool.route"
            type="button"
            class="tool"
            @click="openTool(tool.route)"
          >
            <span class="yd-glyph tool__icon">{{ glyphOfTool(tool) }}</span>
            <span class="tool__title">{{ titleOfTool(tool) }}</span>
          </button>
        </div>
      </section>
    </template>

    <el-dialog
      v-model="dialogVisible"
      :title="t('pages.home.activateShortcut')"
      width="550px"
      align-center
      :close-on-click-modal="false"
      @closed="closeDialog"
    >
      <div class="hotkey-dialog">
        <p class="hotkey-dialog__hint">{{ t('pages.home.dialogHint') }}</p>

        <div class="hotkey-dialog__keys">
          <ShortcutKeys
            v-if="description && description.keys.length > 0"
            :keys="description.keys"
            size="large"
          />
          <span v-else class="hotkey-dialog__empty">{{
            t('pages.home.waitingKeys')
          }}</span>
        </div>

        <el-alert
          v-if="showTooFewKeys"
          type="warning"
          :closable="false"
          show-icon
          :title="t('pages.home.tooFewKeys')"
        />
        <el-alert
          v-if="showInvalid"
          type="error"
          :closable="false"
          show-icon
          :title="t('pages.home.invalidShortcut')"
        />
        <el-alert
          v-if="description?.systemReserved"
          type="error"
          :closable="false"
          show-icon
          :title="t('pages.home.systemReserved')"
          :description="reservedReasonText"
        />
        <el-alert
          v-if="description?.ignored"
          type="warning"
          :closable="false"
          show-icon
          :title="t('pages.home.globalHookActive')"
        />
        <el-alert
          v-if="description?.altGr"
          type="warning"
          :closable="false"
          show-icon
          :title="t('pages.home.altGrWarning')"
        />

        <p class="hotkey-dialog__tip">{{ t('pages.home.dialogTip') }}</p>
        <p v-if="dialogCard" class="hotkey-dialog__target">
          {{
            t('pages.home.dialogTarget', {
              title: dialogCard ? titleOfCard(dialogCard) : "",
            })
          }}
          <span v-if="description?.text" class="mono">{{
            t('pages.home.dialogTargetDetail', { text: description.text })
          }}</span>
        </p>
      </div>

      <template #footer>
        <el-button :disabled="saving" :icon="RefreshLeft" @click="resetDialog">{{
          t('pages.home.reset')
        }}</el-button>
        <el-button :disabled="saving" @click="closeDialog">{{
          t('pages.home.cancel')
        }}</el-button>
        <el-button
          type="primary"
          :loading="saving"
          :disabled="!description?.savable || !lastPress"
          :icon="DocumentChecked"
          @click="saveDialog"
        >
          {{ t('pages.home.save') }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.home {
  display: flex;
  flex-direction: column;
  gap: 20px;
}

/* 搜索行 */

.home__search {
  display: flex;
  align-items: center;
  gap: 10px;
}

.home__search-input {
  flex: 1;
  min-width: 0;
}

.home__kbd {
  padding: 1px 6px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-placeholder);
  background: var(--el-fill-color);
  border-radius: 4px;
}

.home__stats,
.home__tips,
.home__count {
  flex: 0 0 auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.home__hotkeys {
  flex: 0 0 auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  cursor: help;
}

/* 区块 */

.home__section {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.home__section-head {
  display: flex;
  align-items: baseline;
  gap: 8px;

  h3 {
    margin: 0;
    font-size: var(--ydl-font-base);
    font-weight: 600;
    color: var(--el-text-color-primary);
  }

  .home__count,
  .home__tips {
    margin-left: auto;
  }
}

.home__link {
  margin-left: auto;
  padding: 0;
  font-size: var(--ydl-font-xs);
  color: var(--el-color-primary);
  background: none;
  border: none;
  cursor: pointer;

  &:hover {
    text-decoration: underline;
  }
}

/* 空态引导条：一行字，不占整块高度 */

.home__hint-card {
  padding: 14px 16px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
  background: var(--el-fill-color-lighter);
  border-radius: var(--ydl-radius, 8px);
}

/* 收藏卡片墙 */

.home__wall {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
  gap: 12px;
  min-height: 60px;
}

.card {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 96px;
  padding: 12px 14px;
  cursor: pointer;
  background: var(--el-bg-color-overlay);
  border-radius: var(--ydl-radius, 8px);
  box-shadow: var(--ydl-shadow-1);
  transition:
    box-shadow var(--ydl-dur-fast) var(--ydl-ease-out),
    transform var(--ydl-dur-fast) var(--ydl-ease-out);

  &:hover {
    box-shadow: var(--ydl-shadow-2);
    transform: translateY(-2px);

    .card__icon {
      color: var(--el-color-primary);
      background: var(--el-color-primary-light-9);
    }

    .card__edit {
      opacity: 1;
    }
  }

  &:focus-visible {
    outline: 2px solid var(--el-color-primary);
    outline-offset: 2px;
  }

  &--unmigrated {
    opacity: 0.62;

    &:hover {
      box-shadow: var(--ydl-shadow-1);
      transform: none;
    }
  }

  &__top {
    display: flex;
    gap: 10px;
    align-items: center;
  }

  &__icon {
    flex: 0 0 auto;
    padding: 6px;
    font-size: var(--ydl-font-xl);
    line-height: 1;
    color: var(--el-text-color-primary);
    background: var(--el-fill-color);
    border-radius: var(--ydl-radius, 8px);
    transition:
      color 0.15s ease,
      background-color 0.15s ease;

    &.is-fallback {
      color: var(--el-text-color-placeholder);
    }
  }

  &__title {
    flex: 1;
    min-width: 0;
    font-weight: 600;
    font-size: var(--ydl-font-base);
    line-height: 1.3;
    color: var(--el-text-color-primary);
    word-break: break-word;
  }

  &__edit {
    flex: 0 0 auto;
    margin-right: -8px;
    padding: 2px;
    color: var(--el-text-color-secondary);
    opacity: 0;
    transition: opacity 0.15s ease;

    &:hover {
      color: var(--el-color-primary);
    }
  }

  &__desc {
    display: -webkit-box;
    margin-top: 8px;
    overflow: hidden;
    font-size: var(--ydl-font-xs);
    line-height: 1.55;
    color: var(--el-text-color-secondary);
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
  }

  &__bottom {
    display: flex;
    gap: 8px;
    align-items: center;
    min-height: 22px;
    margin-top: auto;
    padding-top: 8px;
  }

  &__keys {
    display: inline-flex;
    padding: 3px 0;
    background: var(--el-fill-color);
    border-radius: 3px;
  }

  &__badge {
    margin-left: auto;
    padding: 1px 6px;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    background: var(--el-fill-color);
    border-radius: 3px;
  }
}

/* 最近使用 */

.home__chips {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}

.chip {
  display: inline-flex;
  gap: 8px;
  align-items: center;
  padding: 6px 12px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-primary);
  cursor: pointer;
  background: var(--el-bg-color-overlay);
  border: none;
  border-radius: 999px;
  box-shadow: var(--ydl-shadow-1);

  &:hover {
    color: var(--el-color-primary);
  }

  &__icon {
    font-size: var(--ydl-font-base);
    color: var(--el-color-primary);
  }

  &__time {
    color: var(--el-text-color-placeholder);
  }
}

/* 分类浏览 */

.home__cats {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(180px, 1fr));
  gap: 10px;
}

.cat {
  display: flex;
  gap: 10px;
  align-items: center;
  padding: 10px 12px;
  text-align: left;
  cursor: pointer;
  background: var(--el-bg-color-overlay);
  border: none;
  border-radius: var(--ydl-radius, 8px);
  box-shadow: var(--ydl-shadow-1);
  transition: box-shadow var(--ydl-dur-fast) var(--ydl-ease-out);

  &:hover,
  &.is-active {
    box-shadow: var(--ydl-shadow-2);

    .cat__icon {
      color: var(--el-color-primary);
      background: var(--el-color-primary-light-9);
    }
  }

  &__icon {
    flex: 0 0 auto;
    padding: 5px;
    font-size: var(--ydl-font-base);
    line-height: 1;
    color: var(--el-text-color-regular);
    background: var(--el-fill-color);
    border-radius: 6px;
  }

  &__body {
    display: flex;
    flex-direction: column;
    gap: 2px;
    min-width: 0;
  }

  &__title {
    overflow: hidden;
    font-size: var(--ydl-font-xs);
    font-weight: 600;
    color: var(--el-text-color-primary);
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__count {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-placeholder);
  }
}

/* 分类展开后的工具清单 */

.home__group-tools {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(180px, 1fr));
  gap: 8px;
  padding: 12px;
  background: var(--el-fill-color-lighter);
  border-radius: var(--ydl-radius, 8px);
}

.tool {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 7px 10px;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-regular);
  text-align: left;
  cursor: pointer;
  background: var(--el-bg-color-overlay);
  border: none;
  border-radius: 6px;

  &:hover {
    color: var(--el-color-primary);
  }

  &__icon {
    flex: 0 0 auto;
    color: var(--el-color-primary);
  }

  &__title {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }
}

/* 搜索结果 */

.home__results-head {
  display: flex;
  align-items: center;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.home__results {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 6px;
  background: var(--el-bg-color-overlay);
  border-radius: var(--ydl-radius, 8px);
  box-shadow: var(--ydl-shadow-1);
}

.result {
  display: flex;
  gap: 10px;
  align-items: center;
  padding: 8px 10px;
  text-align: left;
  cursor: pointer;
  background: none;
  border: none;
  border-radius: 6px;

  &.is-active {
    background: var(--el-color-primary-light-9);
  }

  &__icon {
    flex: 0 0 auto;
    padding: 5px;
    font-size: var(--ydl-font-base);
    line-height: 1;
    color: var(--el-color-primary);
    background: var(--el-fill-color);
    border-radius: 6px;
  }

  &__title {
    flex: 0 0 auto;
    font-size: var(--ydl-font-xs);
    font-weight: 600;
    color: var(--el-text-color-primary);
  }

  &__desc {
    flex: 1;
    min-width: 0;
    overflow: hidden;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  &__group {
    flex: 0 0 auto;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-placeholder);
  }
}

/* 快捷键对话框 */

.hotkey-dialog {
  display: flex;
  flex-direction: column;
  gap: 12px;

  &__hint,
  &__tip {
    margin: 0;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-regular);
  }

  &__keys {
    display: flex;
    align-items: center;
    justify-content: center;
    min-height: 80px;
  }

  &__empty {
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-placeholder);
  }

  &__target {
    margin: 0;
    font-size: var(--ydl-font-xs);
    color: var(--el-text-color-secondary);
  }
}
</style>
