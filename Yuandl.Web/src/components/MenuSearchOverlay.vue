<script setup lang="ts">
/**
 * 全局菜单搜索弹窗（Ctrl+F，2026-10-30 用户需求）。
 * 在应用任何页面按 Ctrl+F 弹出命令面板式搜索框，按当前语言搜索菜单
 * （标题 / 路径 / 分组名），↑↓ 选择、Enter 打开、Esc 关闭。
 *
 * 🔴 与侧栏顶部搜索框的关系：侧栏搜索「就地过滤菜单树」，这里是「全局唤起、
 *    键盘优先」的快捷入口 —— 两者共用同一份菜单常量与词条，不产生双源。
 *
 * 🔴 为什么拦截 Ctrl+F：WebView2 里默认行为是浏览器查找条（Chromium UI，
 *    与应用风格割裂）；应用内的等价物就是本弹窗。CodeMirror / xterm 内部
 *    有自己的查找键位，命中时直接放行（见 `onGlobalKeydown`）。
 */
import { useNavStore, glyphFromHex, menuGlyphByRoute } from "@/stores/nav";
import { HOME_MENU_ITEM } from "@/navigation/menu";

const { t } = useI18n();
const route = useRoute();
const router = useRouter();
const nav = useNavStore();

/** 弹窗是否可见 */
const visible = ref(false);
/** 搜索关键词 */
const keyword = ref("");
/** 键盘高亮的命中下标 */
const activeIndex = ref(0);
const inputRef = ref<{ focus: () => void } | null>(null);
const listRef = ref<HTMLElement | null>(null);

/** 命中项（拍平的菜单叶子） */
interface MenuHit {
  /** 命中的路由地址（点击后 `router.push` 的目标） */
  route: string;
  /** 已翻译的菜单标题，用于列表展示与关键词比对 */
  title: string;
  /** 所属分组标题；首页这类一级项为空串 */
  group: string;
  /** 菜单图标字形（由 hex 码点转成的字符），直接渲染 */
  glyph: string;
}

/**
 * 过滤 + 拍平菜单。
 *
 * 🔴 只过滤不排序（与侧栏搜索同口径）：保持菜单常量原顺序，
 *    输入过程中结果位置稳定，利于肌肉记忆。
 */
const hits = computed<MenuHit[]>(() => {
  const kw = keyword.value.trim().toLowerCase();
  const result: MenuHit[] = [];

  // 首页是**一级项**（用户 2026-11-01 起不再属于任何分组），单独排在第一位，
  // 否则命令面板里搜不到「首页」—— 它是应用里最常回的一个落点。
  const homeTitle = t("pages.routeTitles." + routeTitleKey(HOME_MENU_ITEM.route));
  if (
    !kw ||
    homeTitle.toLowerCase().includes(kw) ||
    HOME_MENU_ITEM.route.toLowerCase().includes(kw)
  ) {
    result.push({
      route: HOME_MENU_ITEM.route,
      title: homeTitle,
      group: "",
      glyph: glyphFromHex(
        menuGlyphByRoute.get(HOME_MENU_ITEM.route) ?? HOME_MENU_ITEM.icon,
      ),
    });
  }

  for (const group of nav.groups) {
    const groupTitle = t("pages.routeTitles.group." + group.groupKey);
    for (const item of group.items) {
      const title = t("pages.routeTitles." + routeTitleKey(item.route));
      if (
        kw &&
        !title.toLowerCase().includes(kw) &&
        !item.route.toLowerCase().includes(kw) &&
        !groupTitle.toLowerCase().includes(kw)
      ) {
        continue;
      }
      result.push({
        route: item.route,
        title,
        group: groupTitle,
        glyph: glyphFromHex(menuGlyphByRoute.get(item.route) ?? item.icon),
      });
    }
  }
  return result;
});

/** 路由 → 词条 key（与 App.vue 的 routeTitle 同源，无法直接复用故同法解析）。 */
function routeTitleKey(path: string): string {
  const key = router.resolve(path).meta?.titleKey;
  return typeof key === "string" ? key : "";
}

/** 当前高亮项是否可打开（无命中时 Enter 无操作） */
const activeHit = computed<MenuHit | null>(
  () => hits.value[activeIndex.value] ?? null,
);

watch(visible, (on) => {
  if (on) {
    keyword.value = "";
    activeIndex.value = 0;
    void nextTick(() => inputRef.value?.focus());
  }
});

// 关键词变化后把高亮拉回第一条，避免高亮停在已消失的旧命中上
watch(keyword, () => {
  activeIndex.value = 0;
});

// 高亮项跟随滚动（键盘 ↑↓ 时保持可见）
watch(activeIndex, () => {
  void nextTick(() => {
    listRef.value
      ?.querySelector(".is-active")
      ?.scrollIntoView({ block: "nearest" });
  });
});

/** 打开弹窗。 */
function open(): void {
  visible.value = true;
}

/** 关闭弹窗。 */
function close(): void {
  visible.value = false;
}

/** 打开命中的菜单项并收起弹窗。 */
function runHit(hit: MenuHit): void {
  close();
  if (hit.route !== route.path) {
    void router.push(hit.route);
  }
}

/**
 * 全局按键：Ctrl/Cmd+F 唤起（再按一次关闭）。
 *
 * 🔴 capture 阶段监听：抢在浏览器默认查找与页面级快捷键之前。
 * 🔴 CodeMirror / xterm 内部放行 —— 编辑器与终端有自己的查找/透传语义。
 */
function onGlobalKeydown(e: KeyboardEvent): void {
  if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && e.key.toLowerCase() === "f") {
    const target = e.target as HTMLElement | null;
    if (target?.closest(".cm-editor, .xterm")) {
      return;
    }
    e.preventDefault();
    e.stopPropagation();
    if (visible.value) {
      close();
    } else {
      open();
    }
    return;
  }
  if (visible.value && e.key === "Escape") {
    e.preventDefault();
    e.stopPropagation();
    close();
  }
}

/** 输入框内按键：↑↓ 移动高亮，Enter 打开。 */
function onInputKeydown(e: KeyboardEvent): void {
  if (e.key === "ArrowDown") {
    e.preventDefault();
    if (hits.value.length > 0) {
      activeIndex.value = (activeIndex.value + 1) % hits.value.length;
    }
    return;
  }
  if (e.key === "ArrowUp") {
    e.preventDefault();
    if (hits.value.length > 0) {
      activeIndex.value =
        (activeIndex.value - 1 + hits.value.length) % hits.value.length;
    }
    return;
  }
  if (e.key === "Enter") {
    e.preventDefault();
    if (activeHit.value) {
      runHit(activeHit.value);
    }
  }
}

onMounted(() => {
  window.addEventListener("keydown", onGlobalKeydown, true);
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", onGlobalKeydown, true);
});
</script>

<template>
  <teleport to="body">
    <div v-if="visible" class="menu-search" @pointerdown.self="close">
      <div class="menu-search__panel" role="dialog" :aria-label="t('shell.searchDialog.placeholder')">
        <el-input
          ref="inputRef"
          v-model="keyword"
          class="menu-search__input"
          clearable
          :placeholder="t('shell.searchDialog.placeholder')"
          @keydown="onInputKeydown"
        >
          <template #prefix>
            <span class="yd-glyph menu-search__glyph">&#xE721;</span>
          </template>
        </el-input>

        <div ref="listRef" class="menu-search__list">
          <button
            v-for="(hit, i) in hits"
            :key="hit.route"
            type="button"
            class="menu-search__item"
            :class="{ 'is-active': i === activeIndex }"
            @mouseenter="activeIndex = i"
            @click="runHit(hit)"
          >
            <span class="yd-glyph menu-search__item-glyph">{{
              hit.glyph
            }}</span>
            <span class="menu-search__item-title">{{ hit.title }}</span>
            <span class="menu-search__item-group">{{ hit.group }}</span>
          </button>

          <div v-if="hits.length === 0" class="menu-search__empty">
            {{ t("shell.searchEmpty", { keyword: keyword.trim() }) }}
          </div>
        </div>

        <div class="menu-search__foot">
          {{ t("shell.searchDialog.hint") }}
        </div>
      </div>
    </div>
  </teleport>
</template>

<style scoped lang="scss">
// 命令面板：居中偏上的浮层（VS Code Ctrl+P 同位），背板压暗全屏
.menu-search {
  position: fixed;
  inset: 0;
  z-index: 3500;
  display: flex;
  justify-content: center;
  align-items: flex-start;
  padding-top: 12vh;
  background: var(--el-overlay-color-lighter);
}

.menu-search__panel {
  display: flex;
  flex-direction: column;
  width: min(560px, calc(100vw - 48px));
  max-height: 68vh;
  overflow: hidden;
  background: var(--el-bg-color-overlay);
  border-radius: var(--ydl-radius);
  box-shadow: var(--ydl-shadow-3);
}

.menu-search__input {
  flex: 0 0 auto;
  padding: var(--ydl-space-2);

  :deep(.el-input__wrapper) {
    padding: 4px 10px;
  }

  :deep(.el-input__inner) {
    height: 32px;
    font-size: var(--ydl-font-base);
  }
}

.menu-search__glyph {
  font-size: var(--ydl-font-sm);
  color: var(--ydl-text-placeholder);
}

.menu-search__list {
  flex: 1;
  min-height: 0;
  padding: 0 var(--ydl-space-2) var(--ydl-space-2);
  overflow-y: auto;
}

.menu-search__item {
  display: flex;
  gap: var(--ydl-space-2);
  align-items: center;
  width: 100%;
  padding: 7px 10px;
  color: var(--el-text-color-primary);
  text-align: left;
  cursor: pointer;
  background: transparent;
  border: none;
  border-radius: var(--ydl-radius-sm);

  &.is-active {
    color: var(--el-color-primary);
    background: var(--el-color-primary-light-9);
  }
}

.menu-search__item-glyph {
  flex: 0 0 auto;
  font-size: var(--ydl-font-sm);
  color: var(--el-text-color-secondary);

  .is-active & {
    color: var(--el-color-primary);
  }
}

.menu-search__item-title {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: var(--ydl-font-base);
}

.menu-search__item-group {
  flex: 0 0 auto;
  font-size: var(--ydl-font-xs);
  color: var(--el-text-color-secondary);
}

.menu-search__empty {
  padding: var(--ydl-space-4) 0;
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-sm);
  text-align: center;
}

.menu-search__foot {
  flex: 0 0 auto;
  padding: var(--ydl-space-1) var(--ydl-space-3);
  color: var(--el-text-color-secondary);
  font-size: var(--ydl-font-xs);
  border-top: 1px solid var(--el-border-color-lighter);
}
</style>
