<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import { useRouter } from "vue-router";
import { useI18n } from "vue-i18n";
import { ElMessage } from "element-plus";
import { DocumentChecked, EditPen, Refresh, RefreshLeft, View } from "@element-plus/icons-vue";
import ShortcutKeys from "@/components/ShortcutKeys.vue";
import { hostApi, isDomainAvailable } from "@/api/host";
import { HostCallError, formatHostError } from "@/api/bridge";
import { glyphFromHex, menuGlyphByRoute } from "@/stores/nav";
import { legacyPageTitleKeys, menuGroups } from "@/navigation/menu";
import type {
  HomeShortcutDescription,
  NavCardDto,
  ShortcutKeyPress,
} from "@/types/host";
import { TOOL_CATEGORIES, categoryOfRoute } from "@/utils/toolCategories";
defineOptions({ name: "home" });

/**
 * 概览（首页）—— 导航卡片墙
 * ----------------------------------------------------------------------------
 * `NavigationCard` 表的「启用中」行渲染成自适应网格卡片墙
 * （`repeat(auto-fill, minmax(300px, 1fr))`，等高于所在行、随窗口填满宽度），
 * 点卡片跳页、点右上角编辑图标改全局快捷键：
 * 卡片墙（本文）、卡片快捷键（设置对话框 + 宿主注册全局热键）、点击跳页。
 *
 * **分工**：
 * - 宿主：读远程 TiDB、旧类名→路由、Fluent 图标名→MDL2 码位、
 *   组合键→键名/文本、全局热键注册与命中；
 * - 前端：布局与省略显示、按键捕获（只上报「按了哪些修饰键 + 主键码」）。
 */

const router = useRouter();
const { t, te } = useI18n();

const nativeBridgeAvailable = isDomainAvailable("native");

const loading = ref(false);
/**
 * 🔴 结构性错误用 **key** 存，渲染时 `t()` 解析。
 *
 *    早期写法是 `loadError.value = t('pages.home.loadErrorHost')` ——
 *    那是**一次性快照**，切语言后错误提示留在旧语言。
 *    （真正的运行时错误消息用快照是对的，但这种「固定文案」必须存 key。）
 */
const loadErrorKey = ref<string | null>(null);
/** 运行时错误消息快照（与 key 分开：快照是「那一刻」的语义） */
const loadErrorText = ref<string | null>(null);
/** 最终上屏的错误文案 */
const loadError = computed(() =>
  loadErrorKey.value ? t(loadErrorKey.value) : loadErrorText.value,
);
const cards = ref<NavCardDto[]>([]);
/** 目标库的脱敏描述（排障用） */
const dbTarget = ref("");
/**
 * 卡片热键重建摘要 —— 存**词条 key + 参数**，渲染时 `t()` 解析。
 *
 * 🔴 不能存已翻译字符串：那是「那一刻」的快照，切语言后不会跟着变。
 */
const hotkeySummaryKey = ref("");
const hotkeySummaryParams = ref<Record<string, string | number>>({});
/** 摘要文案（按当前语言渲染） */
const hotkeySummary = computed(() =>
  hotkeySummaryKey.value
    ? t(hotkeySummaryKey.value, hotkeySummaryParams.value)
    : "",
);

const unmigratedCount = computed(
  () => cards.value.filter((card) => !card.migrated).length,
);
const shortcutCount = computed(
  () => cards.value.filter((card) => card.keys.length > 0).length,
);

/**
 * 工具条上的卡片统计（占位符拼接 —— 中英文语序不同，不能把词拆开写死）。
 */
const cardStatsText = computed(() =>
  unmigratedCount.value > 0
    ? t("pages.home.cardStatsUnmigrated", {
        cards: cards.value.length,
        shortcuts: shortcutCount.value,
        unmigrated: unmigratedCount.value,
      })
    : t("pages.home.cardStats", {
        cards: cards.value.length,
        shortcuts: shortcutCount.value,
      }),
);

// ---------------------------------------------------------------------------
// 类型筛选：点类型 chips 只显示该类工具（映射见 utils/toolCategories.ts）
// ---------------------------------------------------------------------------

const activeCategory = ref("all");

/** 出现在当前卡片里的类型（避免展示空分类）。 */
const availableCategories = computed(() => {
  const present = new Set(
    cards.value.map((card) => categoryOfRoute(card.route)),
  );
  return TOOL_CATEGORIES.filter((c) => c.id === "all" || present.has(c.id));
});

const filteredCards = computed(() =>
  activeCategory.value === "all"
    ? cards.value
    : cards.value.filter(
        (card) => categoryOfRoute(card.route) === activeCategory.value,
      ),
);

/**
 * 卡片墙空态的说明文案。
 *
 * 🔴 两种"空"的成因不同，引导也必须不同：
 *    ① 筛选导致的空 —— 用户被自己的筛选挡住了，给「显示全部」；
 *    ② 整体为空 —— 还没收藏过任何工具，说明去哪儿收藏（右上角星标）。
 *    只写「没有数据」会让用户以为功能坏了。
 */
const emptyDescription = computed(() =>
  activeCategory.value === "all"
    ? t("pages.home.emptyAll")
    : t("pages.home.emptyFiltered"),
);

// ---------------------------------------------------------------------------
// 卡片墙
// ---------------------------------------------------------------------------

/**
 * 浏览器直开（无宿主）时的卡片墙。
 *
 * 🔴 卡片**不再依赖宿主的 NavigationCard 表**：直接按前端菜单常量生成，
 *    与侧边栏同源（图标、标题 key 完全一致），web 端首页因此不会出现
 *    「连不上数据库」的空态 —— 首页本来就是给用户挑工具的地方。
 *    桌面专属项（`hostOnly`）不上墙：点了也打不开，留给侧栏「桌面专属」分组说明。
 */
function buildWebCards(): NavCardDto[] {
  const list: NavCardDto[] = [];
  for (const group of menuGroups) {
    for (const item of group.items) {
      if (item.hostOnly) {
        continue;
      }
      const resolved = router.resolve(item.route);
      const titleKey =
        typeof resolved.meta?.titleKey === "string"
          ? `pages.routeTitles.${resolved.meta.titleKey}`
          : null;
      list.push({
        id: list.length + 1,
        name: typeof resolved.name === "string" ? resolved.name : item.route,
        titleKey,
        iconFluent: "",
        iconGlyph: Number.parseInt(item.icon, 16) || 0,
        iconKnown: true,
        route: item.route,
        migrated: true,
        keys: [],
        keysText: "",
        keyboardValue: null,
        shortcutJson: "",
        hotkeyRegistered: false,
      });
    }
  }
  return list;
}

/** 载入卡片墙：宿主内取 NavigationCard 表，浏览器直开走本地菜单常量（见 buildWebCards） */
async function loadCards(): Promise<void> {
  if (!nativeBridgeAvailable) {
    // 浏览器直开：卡片墙按前端菜单常量生成（口径见 buildWebCards）
    cards.value = buildWebCards();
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
    // 运行时错误消息 = 抛出那一刻的快照（合理），但要能跟「固定文案」区分
    loadErrorKey.value = null;
    loadErrorText.value = formatHostError(cause);
    cards.value = [];
  } finally {
    loading.value = false;
  }
}

void loadCards();

/**
 * 点击卡片 → 跳页。
 *
 * 未迁移的页**没有落点**，只能明确提示，不能跳到路由表外的地址。
 */
function openCard(card: NavCardDto): void {
  if (!card.migrated || !card.route) {
    ElMessage.warning(
      t("pages.home.cardNotMigrated", { title: titleOf(card) }),
    );
    return;
  }

  void router.push(card.route);
}

// ---------------------------------------------------------------------------
// 快捷键设置对话框（对应旧 `ShortcutControl` + `ShortcutDialogContentControl`）
// ---------------------------------------------------------------------------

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

  // 🔴 系统保留组合单独提示「被系统占用」，不再混进笼统的「无效快捷键」
  if (desc.systemReserved) {
    return false;
  }

  // 🔴 键数不足（两个键的组合，如 Ctrl+F）也单独提示，见 tooFewKeys
  if (desc.tooFewKeys) {
    return false;
  }

  // 有主键、不是辅助功能键（Tab / Shift+Tab）、且组合无效 —— 才报错。
  // 只按修饰键（无主键）不算「无效」，仅禁用保存。
  return desc.hasMainKey && !desc.accessible && !desc.valid;
});

/**
 * 🔴 键数不足下限（两个键的组合，如 Ctrl+F）。
 *
 * 需求（用户明确要求，2026-10-30）：「两个组合直接拦截，会跟系统冲突」——
 * 两个键的组合几乎必然与某个应用/系统的 Ctrl+F、Ctrl+W 撞车，禁止保存。
 * 只在有主键时提示（纯修饰键走「等待按键」的静默态）。
 */
const showTooFewKeys = computed(
  () => description.value?.tooFewKeys === true && description.value.hasMainKey,
);

/**
 * 系统占用原因文案。
 *
 * 宿主只回传**稳定标识**（如 `taskManager`），文案归 i18n 词条管；
 * 标识查不到时回落成通用说法，不把 key 路径直接糊到界面上。
 *
 * 🔴 原因清单放在 `pages.common.shortcutReserved` —— 键鼠录制页也用同一份。
 */
const reservedReasonText = computed(() => {
  const key = description.value?.reservedKey;
  if (!key) {
    return "";
  }

  const path = `pages.common.shortcutReserved.reasons.${key}`;
  const text = t(path);

  return text === path ? t("pages.common.shortcutReserved.fallback") : text;
});

/** 打开对话框。 */
function openDialog(card: NavCardDto): void {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t("pages.home.hostUnavailable"));
    return;
  }

  dialogCard.value = card;
  description.value = null;
  lastPress.value = null;
  dialogVisible.value = true;

  // 打开时以「库里已保存的快捷键」为初始态（旧 `ShortcutDialog_Opened`）
  void describe(card.shortcutJson);
  window.addEventListener("keydown", onDialogKeyDown, true);
}
/** 关闭对话框。 */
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
 * 🔴 只在本窗口获得焦点时收得到按键
 * —— 正好符合语义（设置快捷键时对话框必然持有焦点）。
 * 代价是 **Win 组合键基本拿不到**（OS 会先吃掉 Win+D / Win+E 之类），
 * 对 `keyCode 91/92` 与 `metaKey` 做了尽力而为的兜底。
 */
function onDialogKeyDown(event: KeyboardEvent): void {
  // 对话框打开期间吞掉浏览器自身的快捷键（Ctrl+D 书签、Ctrl+S 保存…）
  event.preventDefault();
  event.stopPropagation();

  const code = event.keyCode > 0 ? event.keyCode : 0;
  const press: ShortcutKeyPress = {
    win: event.metaKey || code === 91 || code === 92,
    ctrl: event.ctrlKey,
    alt: event.altKey,
    shift: event.shiftKey,
    // 只按修饰键时 keyCode 就是修饰键自身，按旧语义不算主键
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

/** 重置：回到库里已保存的那一组（旧「重置」按钮 = `lastValidSettings = hotkeySettings`） */
function resetDialog(): void {
  if (!dialogCard.value) {
    return;
  }

  lastPress.value = null;
  void describe(dialogCard.value.shortcutJson);
}

/** 保存对话框。 */
async function saveDialog(): Promise<void> {
  const card = dialogCard.value;
  const press = lastPress.value;

  if (!card || !press || !description.value?.savable) {
    return;
  }

  saving.value = true;
  try {
    const result = await hostApi.home.setShortcut(card.id, press);

    // 旧页保存后会 `OnLoadData()` 重拉整墙；这里等价成重拉 + 关窗
    hotkeySummaryKey.value = result.hotkeysKey;
    hotkeySummaryParams.value = result.hotkeysParams;
    await loadCards();
    closeDialog();
    ElMessage.success(t("pages.home.shortcutSaved"));
  } catch (cause: unknown) {
    // 宿主把「快捷键设置重复」回成 `ok:false / code:HotkeyDuplicate`（旧 Notification.Error 文案）
    if (cause instanceof HostCallError && cause.code === "HotkeyDuplicate") {
      ElMessage.error(t("pages.home.shortcutDuplicate"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "HotkeyTooFewKeys"
    ) {
      // 🔴 键数不足（两个键的组合）—— 保存闸门在宿主，这里翻译同一份文案
      ElMessage.error(formatHostError(cause));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "SystemReservedShortcut"
    ) {
      // 🔴 系统级保留组合（Ctrl+Shift+Esc / Alt+Tab / Win+E…）—— 不能占用
      ElMessage.error(t("pages.home.systemReserved"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "HotkeyOccupied"
    ) {
      // 🔴 真值探测：这个组合已经被别的程序注册了（静态名单查不出的那一类）
      ElMessage.error(t("pages.home.shortcutOccupied"));
    } else if (
      cause instanceof HostCallError &&
      cause.code === "GlobalHookActive"
    ) {
      // 🔴 键鼠录制进行中 —— 全局钩子那条通道的按键不参与快捷键设置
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

/**
 * 卡片图标。
 *
 * 🔴 优先用**侧边菜单常量**的码位：同一功能在侧栏与卡片必须是同一个图标。
 *    菜单里没有该路由（无落点页 / 已并入别页的重定向路由）时，
 *    回落到宿主换算好的 `iconGlyph`。
 */
function glyphOf(card: NavCardDto): string {
  const fromMenu = card.route ? menuGlyphByRoute.get(card.route) : undefined;
  return fromMenu
    ? glyphFromHex(fromMenu)
    : String.fromCharCode(card.iconGlyph);
}

/**
 * 卡片标题 —— 宿主只回**词条 key**，按当前语言解析。
 *
 * 回退顺序：`titleKey` 词条 → 无路由落点页的类名映射 → 原始类名。
 * 最后一级只应出现在「宿主新登记了页面、前端还没加词条」的过渡期。
 */
function titleOf(card: NavCardDto): string {
  if (card.titleKey && te(card.titleKey)) {
    return t(card.titleKey);
  }

  const fallbackKey = legacyPageTitleKeys[card.name];
  if (fallbackKey && te(fallbackKey)) {
    return t(fallbackKey);
  }

  return card.name;
}

/**
 * 卡片描述 —— 与标题**同一个路由 key**，取自 `pages.homeCardDesc`。
 *
 * 词条缺失时返回空串（模板据此不渲染描述行），而不是把 key 打到界面上。
 */
function descOf(card: NavCardDto): string {
  const key = card.titleKey?.startsWith("pages.routeTitles.")
    ? "pages.homeCardDesc." + card.titleKey.slice("pages.routeTitles.".length)
    : card.route
      ? "pages.homeCardDesc." + routeNameKey(card.route)
      : "";

  return key && te(key) ? t(key) : "";
}

/**
 * 路由 → 词条键名（`/encoding/base64` → `encodingBase64`），与路由 `name` 同口径。
 *
 * 只在 `titleKey` 缺失（宿主未给出）时兜底用。
 */
function routeNameKey(route: string): string {
  const resolved = router.resolve(route);
  return typeof resolved.name === "string" ? resolved.name : "";
}

/** 卡片悬浮提示：描述为空时不加后缀（避免出现只有括号的提示） */
function cardTitle(card: NavCardDto): string {
  const desc = descOf(card);
  if (!desc) {
    return titleOf(card);
  }

  return card.migrated ? desc : `${desc}${t("pages.home.notMigratedSuffix")}`;
}

onBeforeUnmount(() => {
  window.removeEventListener("keydown", onDialogKeyDown, true);
});
</script>

<template>
  <div class="home">
    <div class="home__bar">
      <span class="home__count">{{ cardStatsText }}</span>
      <el-tooltip
        v-if="hotkeySummary"
        :content="hotkeySummary"
        placement="bottom"
      >
        <el-tag size="small" effect="plain" type="info">{{
          t("pages.home.globalHotkeys")
        }}</el-tag>
      </el-tooltip>
      <span class="home__spacer" />
      <el-button
        :icon="Refresh"
        size="small"
        :loading="loading"
        @click="loadCards"
        >{{ t("pages.home.refresh") }}</el-button
      >
    </div>

    <!-- 类型筛选 chips：点击只显示该类工具 -->
    <div class="home__cats">
      <el-check-tag
        v-for="cat in availableCategories"
        :key="cat.id"
        :checked="activeCategory === cat.id"
        size="small"
        @change="activeCategory = cat.id"
      >
        {{ t(cat.labelKey) }}
      </el-check-tag>
    </div>

    <el-alert
      v-if="loadError"
      type="error"
      :closable="false"
      show-icon
      :title="loadError"
      :description="
        dbTarget ? t('pages.home.dbTarget', { db: dbTarget }) : undefined
      "
    />

    <!--
      空态：说明「为什么空」并给出下一步动作（见 emptyDescription 注释）。
      🔴 筛选造成的空 → 一键显示全部；整体为空 → 重新读库（首次使用还得去星标收藏）。
    -->
    <el-empty
      v-else-if="!loading && filteredCards.length === 0"
      class="home__empty-state"
      :description="emptyDescription"
    >
      <el-button
        v-if="activeCategory !== 'all'"
        type="primary"
        :icon="View"
        @click="activeCategory = 'all'"
        >{{ t("pages.home.showAll") }}</el-button
      >
      <el-button v-else :loading="loading" :icon="Refresh" @click="loadCards">{{
        t("pages.home.refresh")
      }}</el-button>
    </el-empty>

    <div v-else v-loading="loading" class="home__wall">
      <div
        v-for="card in filteredCards"
        :key="card.id"
        class="card"
        :class="{ 'card--unmigrated': !card.migrated }"
        :title="cardTitle(card)"
        tabindex="0"
        @click="openCard(card)"
        @keydown.enter="openCard(card)"
      >
        <div class="card__top">
          <span
            class="yd-glyph card__icon"
            :class="{ 'is-fallback': !card.iconKnown }"
            :title="card.iconFluent"
          >
            {{ glyphOf(card) }}
          </span>
          <span class="card__title">{{ titleOf(card) }}</span>
          <!-- 全局快捷键是桌面能力：浏览器直开不渲染编辑入口 -->
          <el-button
            v-if="nativeBridgeAvailable"
            class="card__edit"
            text
            :icon="EditPen"
            :title="t('pages.home.activateShortcut')"
            @click.stop="openDialog(card)"
          />
        </div>

        <div v-if="descOf(card)" class="card__desc">{{ descOf(card) }}</div>

        <div class="card__bottom">
          <span v-if="card.keys.length > 0" class="card__keys">
            <ShortcutKeys :keys="card.keys" size="small" />
          </span>
          <span v-if="!card.migrated" class="card__badge">{{
            t("pages.home.notMigratedBadge")
          }}</span>
        </div>
      </div>
    </div>

    <!-- 快捷键设置对话框：标题与按钮文案逐字对齐旧 ContentDialog -->
    <el-dialog
      v-model="dialogVisible"
      :title="t('pages.home.activateShortcut')"
      width="550px"
      align-center
      :close-on-click-modal="false"
      @closed="closeDialog"
    >
      <div class="hotkey-dialog">
        <p class="hotkey-dialog__hint">{{ t("pages.home.dialogHint") }}</p>

        <div class="hotkey-dialog__keys">
          <ShortcutKeys
            v-if="description && description.keys.length > 0"
            :keys="description.keys"
            size="large"
          />
          <span v-else class="hotkey-dialog__empty">{{
            t("pages.home.waitingKeys")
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

        <p class="hotkey-dialog__tip">{{ t("pages.home.dialogTip") }}</p>
        <p v-if="dialogCard" class="hotkey-dialog__target">
          {{
            t("pages.home.dialogTarget", {
              title: dialogCard ? titleOf(dialogCard) : "",
            })
          }}
          <span v-if="description?.text" class="mono">{{
            t("pages.home.dialogTargetDetail", { text: description.text })
          }}</span>
        </p>
      </div>

      <template #footer>
        <el-button :disabled="saving" :icon="RefreshLeft" @click="resetDialog">{{
          t("pages.home.reset")
        }}</el-button>
        <el-button :disabled="saving" @click="closeDialog">{{
          t("pages.home.cancel")
        }}</el-button>
        <el-button
          type="primary"
          :loading="saving"
          :disabled="!description?.savable || !lastPress"
          :icon="DocumentChecked"
          @click="saveDialog"
        >
          {{ t("pages.home.save") }}
        </el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.home {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

// 空态：在卡片墙本应占据的空间里居中，而不是贴在分类条下方
.home__empty-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  min-height: 320px;
}

.home__bar {
  display: flex;
  gap: 8px;
  align-items: center;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-secondary);
}

.home__spacer {
  flex: 1;
}

.home__cats {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
  align-items: center;
}

// 卡片墙：自适应网格 —— 列宽 ≥300px 随窗口自动增减，卡片拉伸填满整行，
// 不再留"右侧一条放不下下一张卡的空白带"（310px 定宽 wrap 的老毛病）。
.home__wall {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
  gap: 12px;
  align-content: start;
  min-height: 200px;
}

.card {
  display: flex;
  flex-direction: column;
  min-width: 0;
  // 高度由内容决定（同行等高由 grid 拉伸保证），只给下限防止"标题+键位"太空
  min-height: 112px;
  padding: 12px 14px;
  cursor: pointer;
  background: var(--el-bg-color-overlay);
  border: 1px solid var(--el-border-color-lighter);
  border-radius: var(--yd-radius, 8px);
  box-shadow: var(--yd-shadow-1);
  transition:
    border-color var(--yd-dur-fast) var(--yd-ease-out),
    box-shadow var(--yd-dur-fast) var(--yd-ease-out),
    transform var(--yd-dur-fast) var(--yd-ease-out);

  &:hover {
    border-color: var(--el-color-primary);
    box-shadow: var(--yd-shadow-2);
    transform: translateY(-2px);

    .card__icon {
      color: var(--el-color-primary);
      background: var(--el-color-primary-light-9);
    }
  }

  // 键盘可达性：卡片本质是个按钮（div + click），Tab 聚焦时要有可见焦点环
  &:focus-visible {
    outline: 2px solid var(--el-color-primary);
    outline-offset: 2px;
  }

  &--unmigrated {
    opacity: 0.62;

    &:hover {
      border-color: var(--el-border-color);
      box-shadow: var(--yd-shadow-1);
      transform: none;

      .card__icon {
        color: var(--el-text-color-primary);
        background: transparent;
      }
    }
  }

  &__top {
    display: flex;
    gap: 10px;
    align-items: center;
    flex: 0 0 auto;
  }

  &__icon {
    flex: 0 0 auto;
    padding: 6px;
    font-size: var(--yd-font-xl);
    line-height: 1;
    color: var(--el-text-color-primary);
    background: var(--el-fill-color);
    border-radius: var(--yd-radius, 8px);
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
    font-size: var(--yd-font-base);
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

    .card:hover & {
      opacity: 1;
    }

    &:hover {
      color: var(--el-color-primary);
    }
  }

  &__desc {
    display: -webkit-box;
    margin-top: 8px;
    overflow: hidden;
    font-size: var(--yd-font-xs);
    line-height: 1.55;
    color: var(--el-text-color-secondary);
    -webkit-box-orient: vertical;
    // 🔴 截断必须同时满足三件套：-webkit-box + box-orient + line-clamp，
    //    缺一就退化成"按卡片固定高度裁出半行字"（用户截图实锤的排版问题）。
    -webkit-line-clamp: 2;
  }

  &__bottom {
    display: flex;
    gap: 8px;
    align-items: center;
    // 底行永远钉在卡片底部：没描述的卡（如未迁移页）也不会悬在半空
    margin-top: auto;
    padding-top: 10px;
    min-height: 22px;
  }

  // 旧页把逐键预览包在一个 1px 圆角框里（`Padding="0,5"`）
  &__keys {
    display: inline-flex;
    padding: 3px 0;
    background: var(--el-fill-color);
    border: 1px solid var(--el-border-color);
    border-radius: 3px;
  }

  &__badge {
    margin-left: auto;
    padding: 1px 6px;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
    background: var(--el-fill-color);
    border-radius: 3px;
  }
}

.hotkey-dialog {
  display: flex;
  flex-direction: column;
  gap: 12px;

  &__hint {
    margin: 0;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-regular);
  }

  &__keys {
    display: flex;
    align-items: center;
    justify-content: center;
    min-height: 80px;
  }

  &__empty {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-placeholder);
  }

  &__tip {
    margin: 0;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-regular);
  }

  &__target {
    margin: 0;
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}
</style>

