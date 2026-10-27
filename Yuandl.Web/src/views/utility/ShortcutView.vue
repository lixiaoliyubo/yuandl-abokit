<script setup lang="ts">

/**
 * 快捷键速查 —— 纯前端静态数据
 * ----------------------------------------------------------------------------
 * 覆盖：Windows 系统 / 通用编辑 / VS Code / Visual Studio（含 2026）/ WPF DataGrid /
 * 浏览器 / 终端 / Office。可搜索、可切换分组 Tab，单击行复制「按键 — 功能」。
 */
import { ref, computed } from 'vue'
import { ElMessage } from 'element-plus'
import { useI18n } from 'vue-i18n'
defineOptions({ name: "utility-shortcuts" });

const { t, locale } = useI18n()

interface Combo {
  /** 按键串；中文片段写成 `{arrow}` 之类的占位符，渲染时按语言替换 */
  keys: string
  /** i18n 词条 key（`pages.shortcut.desc.<分组>.<条目>`） */
  descKey: string
}
interface Group {
  /** 稳定的分组 id，用于 tab 选中态（不用中文名，避免切语言后错位） */
  id: string
  /** i18n 词条 key（`pages.shortcut.group.<id>`） */
  nameKey: string
  items: Combo[]
}

/**
 * 分组数据。
 *
 * 🔴 分两处来源维护：
 *   - `SYSTEM_GROUPS`：操作系统 / 编辑器 / 浏览器等「别人定义」的快捷键；
 *   - `STACK_GROUPS`：本项目技术栈相关（.NET / WPF / 数据库），随开发需求增补。
 * 合并顺序决定 Tab 顺序 —— 高频的放前面，DataGrid 这类需要查的放中段。
 */
const SYSTEM_GROUPS: Group[] = [
  {
    id: 'windows',
    nameKey: 'pages.shortcut.group.windows',
    items: [
      { keys: 'Win + D', descKey: 'pages.shortcut.desc.windows.showDesktop' },
      { keys: 'Win + E', descKey: 'pages.shortcut.desc.windows.openExplorer' },
      { keys: 'Win + L', descKey: 'pages.shortcut.desc.windows.lockComputer' },
      { keys: 'Win + Tab', descKey: 'pages.shortcut.desc.windows.taskView' },
      { keys: 'Win + V', descKey: 'pages.shortcut.desc.windows.clipboardHistory' },
      { keys: 'Win + Shift + S', descKey: 'pages.shortcut.desc.windows.screenshotRegion' },
      { keys: 'Win + .', descKey: 'pages.shortcut.desc.windows.emojiPanel' },
      { keys: 'Win + ↑ / ↓', descKey: 'pages.shortcut.desc.windows.maximizeRestore' },
      { keys: 'Win + ← / →', descKey: 'pages.shortcut.desc.windows.snapHalf' },
      { keys: 'Alt + Tab', descKey: 'pages.shortcut.desc.windows.switchWindow' },
      { keys: 'Alt + F4', descKey: 'pages.shortcut.desc.windows.closeProgram' },
      { keys: 'Ctrl + Shift + Esc', descKey: 'pages.shortcut.desc.windows.openTaskManager' },
      { keys: 'Ctrl + Alt + Del', descKey: 'pages.shortcut.desc.windows.securityOptions' },
      { keys: 'Win + R', descKey: 'pages.shortcut.desc.windows.runDialog' },
      { keys: 'F2', descKey: 'pages.shortcut.desc.windows.renameFile' },
      { keys: 'F5', descKey: 'pages.shortcut.desc.windows.refresh' },
      { keys: 'Shift + Delete', descKey: 'pages.shortcut.desc.windows.deletePermanent' },
      { keys: 'Win + P', descKey: 'pages.shortcut.desc.windows.projectMode' },
    ],
  },
  {
    id: 'editing',
    nameKey: 'pages.shortcut.group.editing',
    items: [
      { keys: 'Ctrl + C / X / V', descKey: 'pages.shortcut.desc.editing.copyCutPaste' },
      { keys: 'Ctrl + Z / Y', descKey: 'pages.shortcut.desc.editing.undoRedo' },
      { keys: 'Ctrl + A', descKey: 'pages.shortcut.desc.editing.selectAll' },
      { keys: 'Ctrl + F', descKey: 'pages.shortcut.desc.editing.find' },
      { keys: 'Ctrl + H', descKey: 'pages.shortcut.desc.editing.replace' },
      { keys: 'Ctrl + S / Shift + S', descKey: 'pages.shortcut.desc.editing.saveSaveAs' },
      { keys: 'Ctrl + N / T', descKey: 'pages.shortcut.desc.editing.newDocTab' },
      { keys: 'Home / End', descKey: 'pages.shortcut.desc.editing.lineStartEnd' },
      { keys: 'Ctrl + Home / End', descKey: 'pages.shortcut.desc.editing.docStartEnd' },
      { keys: 'Shift + {arrow}', descKey: 'pages.shortcut.desc.editing.selectText' },
      { keys: 'Ctrl + Shift + {arrow}', descKey: 'pages.shortcut.desc.editing.selectByWord' },
      { keys: 'Ctrl + Backspace', descKey: 'pages.shortcut.desc.editing.deleteWord' },
    ],
  },
  {
    id: 'vscode',
    nameKey: 'pages.shortcut.group.vscode',
    items: [
      { keys: 'Ctrl + P', descKey: 'pages.shortcut.desc.vscode.quickOpen' },
      { keys: 'Ctrl + Shift + P', descKey: 'pages.shortcut.desc.vscode.commandPalette' },
      { keys: 'Ctrl + Shift + O', descKey: 'pages.shortcut.desc.vscode.goToSymbol' },
      { keys: 'Ctrl + G', descKey: 'pages.shortcut.desc.vscode.goToLine' },
      { keys: 'Ctrl + Shift + F', descKey: 'pages.shortcut.desc.vscode.globalSearch' },
      { keys: 'Ctrl + Shift + F → {rightClick}', descKey: 'pages.shortcut.desc.vscode.globalReplace' },
      { keys: 'Ctrl + D', descKey: 'pages.shortcut.desc.vscode.nextOccurrence' },
      { keys: 'Ctrl + Alt + ↑ / ↓', descKey: 'pages.shortcut.desc.vscode.addCursor' },
      { keys: 'Alt + ↑ / ↓', descKey: 'pages.shortcut.desc.vscode.moveLine' },
      { keys: 'Shift + Alt + ↑ / ↓', descKey: 'pages.shortcut.desc.vscode.copyLine' },
      { keys: 'Ctrl + /', descKey: 'pages.shortcut.desc.vscode.toggleComment' },
      { keys: 'Shift + Alt + F', descKey: 'pages.shortcut.desc.vscode.formatDocument' },
      { keys: 'Ctrl + K, Ctrl + F', descKey: 'pages.shortcut.desc.vscode.formatSelection' },
      { keys: 'F12', descKey: 'pages.shortcut.desc.vscode.goToDefinition' },
      { keys: 'Alt + F12', descKey: 'pages.shortcut.desc.vscode.peekDefinition' },
      { keys: 'Shift + Alt + O', descKey: 'pages.shortcut.desc.vscode.organizeImports' },
      { keys: 'Ctrl + B', descKey: 'pages.shortcut.desc.vscode.toggleSidebar' },
      { keys: 'Ctrl + `', descKey: 'pages.shortcut.desc.vscode.toggleTerminal' },
      { keys: 'F2', descKey: 'pages.shortcut.desc.vscode.renameSymbol' },
      { keys: 'Ctrl + K, Z', descKey: 'pages.shortcut.desc.vscode.zenMode' },
    ],
  },
  {
    id: 'vs',
    nameKey: 'pages.shortcut.group.vs',
    items: [
      // 通用（VS 2019 / 2022 / 2026 一致）
      { keys: 'Ctrl + K, Ctrl + D', descKey: 'pages.shortcut.desc.vs.formatDocument' },
      { keys: 'Ctrl + K, Ctrl + F', descKey: 'pages.shortcut.desc.vs.formatSelection' },
      { keys: 'Ctrl + K, Ctrl + C', descKey: 'pages.shortcut.desc.vs.commentSelection' },
      { keys: 'Ctrl + K, Ctrl + U', descKey: 'pages.shortcut.desc.vs.uncommentSelection' },
      { keys: 'Ctrl + K, Ctrl + K', descKey: 'pages.shortcut.desc.vs.toggleBookmark' },
      { keys: 'Ctrl + K, Ctrl + N', descKey: 'pages.shortcut.desc.vs.nextBookmark' },
      { keys: 'Ctrl + K, Ctrl + W', descKey: 'pages.shortcut.desc.vs.bookmarkWindow' },
      { keys: 'Ctrl + M, Ctrl + O', descKey: 'pages.shortcut.desc.vs.collapseToDefinition' },
      { keys: 'Ctrl + M, Ctrl + M', descKey: 'pages.shortcut.desc.vs.expandCollapseRegion' },
      { keys: 'Ctrl + M, Ctrl + L', descKey: 'pages.shortcut.desc.vs.expandCollapseAll' },
      { keys: 'Ctrl + R, Ctrl + R', descKey: 'pages.shortcut.desc.vs.renameSymbol' },
      { keys: 'Ctrl + R, Ctrl + E', descKey: 'pages.shortcut.desc.vs.encapsulateField' },
      { keys: 'Ctrl + R, Ctrl + I', descKey: 'pages.shortcut.desc.vs.extractInterface' },
      { keys: 'Ctrl + R, Ctrl + M', descKey: 'pages.shortcut.desc.vs.extractMethod' },
      { keys: 'Ctrl + .', descKey: 'pages.shortcut.desc.vs.lightBulb' },
      { keys: 'Ctrl + Shift + Space', descKey: 'pages.shortcut.desc.vs.paramInfo' },
      { keys: 'Ctrl + Space', descKey: 'pages.shortcut.desc.vs.intelliSense' },
      { keys: 'Ctrl + Shift + V', descKey: 'pages.shortcut.desc.vs.clipboardRing' },
      { keys: 'Ctrl + ,', descKey: 'pages.shortcut.desc.vs.navigateTo' },
      { keys: 'Ctrl + T', descKey: 'pages.shortcut.desc.vs.goToAll' },
      { keys: 'Ctrl + ;', descKey: 'pages.shortcut.desc.vs.searchSolutionExplorer' },
      { keys: 'F12', descKey: 'pages.shortcut.desc.vs.goToDefinition' },
      { keys: 'Ctrl + F12', descKey: 'pages.shortcut.desc.vs.goToImplementation' },
      { keys: 'Shift + F12', descKey: 'pages.shortcut.desc.vs.findAllReferences' },
      { keys: 'Alt + F12', descKey: 'pages.shortcut.desc.vs.peekDefinition' },
      { keys: 'Ctrl + -', descKey: 'pages.shortcut.desc.vs.navigateBack' },
      { keys: 'Ctrl + Shift + -', descKey: 'pages.shortcut.desc.vs.navigateForward' },
      { keys: 'Ctrl + Alt + L', descKey: 'pages.shortcut.desc.vs.openSolutionExplorer' },
      { keys: 'Ctrl + Alt + A', descKey: 'pages.shortcut.desc.vs.commandWindow' },
      { keys: 'Ctrl + Alt + O', descKey: 'pages.shortcut.desc.vs.outputWindow' },
      { keys: 'Ctrl + \\, Ctrl + E', descKey: 'pages.shortcut.desc.vs.errorList' },
      { keys: 'Ctrl + Alt + P', descKey: 'pages.shortcut.desc.vs.attachToProcess' },
      { keys: 'F5', descKey: 'pages.shortcut.desc.vs.startDebugging' },
      { keys: 'Ctrl + F5', descKey: 'pages.shortcut.desc.vs.startWithoutDebugging' },
      { keys: 'Shift + F5', descKey: 'pages.shortcut.desc.vs.stopDebugging' },
      { keys: 'Ctrl + Shift + B', descKey: 'pages.shortcut.desc.vs.buildSolution' },
      { keys: 'F9', descKey: 'pages.shortcut.desc.vs.toggleBreakpoint' },
      { keys: 'Ctrl + Shift + F9', descKey: 'pages.shortcut.desc.vs.deleteAllBreakpoints' },
      { keys: 'F10', descKey: 'pages.shortcut.desc.vs.stepOver' },
      { keys: 'F11', descKey: 'pages.shortcut.desc.vs.stepInto' },
      { keys: 'Shift + F11', descKey: 'pages.shortcut.desc.vs.stepOut' },
      { keys: 'Ctrl + Alt + Q', descKey: 'pages.shortcut.desc.vs.immediateWindow' },
      { keys: 'Ctrl + Shift + A', descKey: 'pages.shortcut.desc.vs.addNewItem' },
      { keys: 'Ctrl + Shift + N', descKey: 'pages.shortcut.desc.vs.newProject' },
      { keys: 'Alt + Enter', descKey: 'pages.shortcut.desc.vs.propertiesWindow' },
      { keys: 'Ctrl + Alt + X', descKey: 'pages.shortcut.desc.vs.toolbox' },
      { keys: 'Shift + Alt + A', descKey: 'pages.shortcut.desc.vs.addExistingItem' },
      // VS 2022 / 2026 新增或强化的能力
      { keys: 'Ctrl + Q', descKey: 'pages.shortcut.desc.vs.globalSearch' },
      { keys: 'Ctrl + Alt + {click}', descKey: 'pages.shortcut.desc.vs.multiEdit' },
      { keys: 'Alt + {clickAndDrag}', descKey: 'pages.shortcut.desc.vs.boxSelect' },
      { keys: 'Ctrl + Shift + ,', descKey: 'pages.shortcut.desc.vs.callHierarchy' },
      { keys: 'F7 / Shift + F7', descKey: 'pages.shortcut.desc.vs.toggleDesigner' },
    ],
  },
  {
    id: 'wpf',
    nameKey: 'pages.shortcut.group.wpf',
    items: [
      // 运行期交互（写代码时最常查：给用户做键盘导航要照着实现）
      { keys: 'Tab / Shift + Tab', descKey: 'pages.shortcut.desc.wpf.moveCells' },
      { keys: '↑ / ↓', descKey: 'pages.shortcut.desc.wpf.moveRows' },
      { keys: '← / →', descKey: 'pages.shortcut.desc.wpf.moveWithinRow' },
      { keys: 'Home / End', descKey: 'pages.shortcut.desc.wpf.rowStartEnd' },
      { keys: 'Ctrl + Home / End', descKey: 'pages.shortcut.desc.wpf.gridStartEnd' },
      { keys: 'PageUp / PageDown', descKey: 'pages.shortcut.desc.wpf.pageUpDown' },
      { keys: 'Enter', descKey: 'pages.shortcut.desc.wpf.commitEdit' },
      { keys: 'Esc', descKey: 'pages.shortcut.desc.wpf.cancelEdit' },
      { keys: 'F2', descKey: 'pages.shortcut.desc.wpf.enterEdit' },
      { keys: 'Space', descKey: 'pages.shortcut.desc.wpf.toggleCheckbox' },
      { keys: 'Ctrl + A', descKey: 'pages.shortcut.desc.wpf.selectAllCells' },
      { keys: 'Shift + {click}', descKey: 'pages.shortcut.desc.wpf.selectRange' },
      { keys: 'Ctrl + {click}', descKey: 'pages.shortcut.desc.wpf.selectNonContiguous' },
      { keys: 'Shift + ↑ / ↓', descKey: 'pages.shortcut.desc.wpf.extendSelectionByRow' },
      { keys: 'Ctrl + Shift + ↑ / ↓', descKey: 'pages.shortcut.desc.wpf.extendToEdge' },
      { keys: 'Ctrl + C', descKey: 'pages.shortcut.desc.wpf.copyCells' },
      { keys: 'Ctrl + Shift + C', descKey: 'pages.shortcut.desc.wpf.copyAsHtml' },
      { keys: 'Alt + ↑ / ↓', descKey: 'pages.shortcut.desc.wpf.reorderRows' },
      { keys: '-{hyphen}', descKey: 'pages.shortcut.desc.wpf.collapseGroup' },
      { keys: '+{plus}', descKey: 'pages.shortcut.desc.wpf.expandGroup' },
    ],
  },
  {
    id: 'browser',
    nameKey: 'pages.shortcut.group.browser',
    items: [
      { keys: 'Ctrl + T / W', descKey: 'pages.shortcut.desc.browser.newCloseTab' },
      { keys: 'Ctrl + Shift + T', descKey: 'pages.shortcut.desc.browser.reopenClosedTab' },
      { keys: 'Ctrl + Tab', descKey: 'pages.shortcut.desc.browser.nextTab' },
      { keys: 'Ctrl + 1~8', descKey: 'pages.shortcut.desc.browser.tabNumber' },
      { keys: 'Ctrl + 9', descKey: 'pages.shortcut.desc.browser.lastTab' },
      { keys: 'Ctrl + L / F6', descKey: 'pages.shortcut.desc.browser.focusAddressBar' },
      { keys: 'Ctrl + Shift + N', descKey: 'pages.shortcut.desc.browser.incognito' },
      { keys: 'F5 / Ctrl + F5', descKey: 'pages.shortcut.desc.browser.reload' },
      { keys: 'F12', descKey: 'pages.shortcut.desc.browser.devTools' },
      { keys: 'Ctrl + Shift + C', descKey: 'pages.shortcut.desc.browser.inspectElement' },
      { keys: 'Ctrl + + / - / 0', descKey: 'pages.shortcut.desc.browser.zoom' },
      { keys: 'Alt + ← / →', descKey: 'pages.shortcut.desc.browser.backForward' },
      { keys: 'Ctrl + D', descKey: 'pages.shortcut.desc.browser.bookmark' },
      { keys: 'Ctrl + J', descKey: 'pages.shortcut.desc.browser.downloads' },
    ],
  },
  {
    id: 'terminal',
    nameKey: 'pages.shortcut.group.terminal',
    items: [
      { keys: 'Tab', descKey: 'pages.shortcut.desc.terminal.complete' },
      { keys: 'Ctrl + C / V', descKey: 'pages.shortcut.desc.terminal.copyPaste' },
      { keys: 'Ctrl + C', descKey: 'pages.shortcut.desc.terminal.interrupt' },
      { keys: '↑ / ↓', descKey: 'pages.shortcut.desc.terminal.history' },
      { keys: 'Ctrl + R', descKey: 'pages.shortcut.desc.terminal.reverseSearch' },
      { keys: 'Ctrl + A / E', descKey: 'pages.shortcut.desc.terminal.lineStartEnd' },
      { keys: 'Ctrl + U / K', descKey: 'pages.shortcut.desc.terminal.deleteBeforeAfter' },
      { keys: 'Ctrl + L', descKey: 'pages.shortcut.desc.terminal.clearScreen' },
      { keys: 'Ctrl + D', descKey: 'pages.shortcut.desc.terminal.exit' },
      { keys: 'Ctrl + W', descKey: 'pages.shortcut.desc.terminal.deleteWord' },
    ],
  },
  {
    id: 'office',
    nameKey: 'pages.shortcut.group.office',
    items: [
      { keys: 'Ctrl + B / I / U', descKey: 'pages.shortcut.desc.office.boldItalicUnderline' },
      { keys: 'Ctrl + Enter', descKey: 'pages.shortcut.desc.office.pageBreak' },
      { keys: 'Ctrl + Shift + V', descKey: 'pages.shortcut.desc.office.pasteTextOnly' },
      { keys: 'F4', descKey: 'pages.shortcut.desc.office.repeatLock' },
      { keys: 'Ctrl + ;', descKey: 'pages.shortcut.desc.office.insertDate' },
      { keys: 'Ctrl + Shift + ;', descKey: 'pages.shortcut.desc.office.insertTime' },
      { keys: 'Ctrl + {arrow}', descKey: 'pages.shortcut.desc.office.jumpToDataEdge' },
      { keys: 'Ctrl + Shift + {arrow}', descKey: 'pages.shortcut.desc.office.selectToDataEdge' },
      { keys: 'Alt + Enter', descKey: 'pages.shortcut.desc.office.newlineInCell' },
      { keys: 'Ctrl + 1', descKey: 'pages.shortcut.desc.office.formatCells' },
      { keys: 'Shift + F3', descKey: 'pages.shortcut.desc.office.insertFunction' },
      { keys: 'Ctrl + K', descKey: 'pages.shortcut.desc.office.insertHyperlink' },
      { keys: 'Shift + F5', descKey: 'pages.shortcut.desc.office.findFromCursor' },
    ],
  },
]

/** 本项目技术栈相关的分组：.NET / WPF / 数据库，随开发需求持续增补 */
const STACK_GROUPS: Group[] = [
  {
    id: 'sql',
    nameKey: 'pages.shortcut.group.sql',
    items: [
      { keys: 'Ctrl + Shift + E', descKey: 'pages.shortcut.desc.sql.executeScript' },
      { keys: 'F5', descKey: 'pages.shortcut.desc.sql.runQuery' },
      { keys: 'Ctrl + R', descKey: 'pages.shortcut.desc.sql.toggleResults' },
      { keys: 'Alt + F1', descKey: 'pages.shortcut.desc.sql.viewDefinition' },
      { keys: 'Ctrl + K, Ctrl + Y', descKey: 'pages.shortcut.desc.sql.formatSql' },
    ],
  },
]

const GROUPS: Group[] = [...SYSTEM_GROUPS, ...STACK_GROUPS]

/** 全部分组 id（供 Tab 渲染的稳定列表） */
const GROUP_IDS = GROUPS.map((g) => g.id)

const tab = ref(GROUP_IDS[0]!)
const keyword = ref('')

/** 搜索范围：有搜索词时跨全部分组搜，没有时只看当前 Tab */
const searchAll = computed(() => keyword.value.trim().length > 0)

interface Hit extends Combo {
  group: string
  /** 按键串渲染后的文本（占位符已替换） */
  keysText: string
}

/**
 * 把按键串里的 `{片段}` 换成本地化文案（如 `{arrow}` → 方向键 / Arrow keys）。
 * 查不到词条时保留占位符原样，便于发现漏译。
 */
function renderKeys(keys: string): string {
  return keys.replace(/\{(\w+)\}/g, (match, name: string) => {
    const key = `pages.shortcut.keyFragment.${name}`
    const value = t(key)
    return value === key ? match : value
  })
}

const filtered = computed<Hit[]>(() => {
  const k = keyword.value.trim().toLowerCase()
  const source = searchAll.value
    ? GROUPS.flatMap((g) => g.items.map((i) => ({ ...i, group: g.id })))
    : (GROUPS.find((x) => x.id === tab.value)?.items ?? []).map((i) => ({ ...i, group: tab.value }))
  const rows = source.map((i) => ({ ...i, keysText: renderKeys(i.keys) }))
  if (!k) {
    return rows
  }
  return rows.filter(
    (i) => i.keysText.toLowerCase().includes(k) || t(i.descKey).toLowerCase().includes(k),
  )
})

const totalCount = computed(() => GROUPS.reduce((sum, g) => sum + g.items.length, 0))

/** 搜索框宽度 —— 英文提示语更长，260px 会把文字截断 */
const searchWidth = computed(() => (locale.value === 'en-US' ? '340px' : '260px'))

/** 复制内容。 */
function copy(item: Hit): void {
  void navigator.clipboard
    .writeText(`${item.keysText} — ${t(item.descKey)}`)
    .then(() => ElMessage.success(t('pages.shortcut.copied')))
    .catch(() => ElMessage.error(t('pages.shortcut.copyFailed')))
}
</script>

<template>
  <div class="kbd-page">
    <el-card shadow="never" class="main-card">
      <template #header>
        <div class="head">
          <el-tabs v-model="tab">
            <el-tab-pane v-for="g in GROUPS" :key="g.id" :label="t(g.nameKey)" :name="g.id" />
          </el-tabs>
          <el-input
            v-model="keyword"
            :placeholder="t('pages.shortcut.searchPlaceholder')"
            clearable
            :style="{ width: searchWidth }"
          />
        </div>
      </template>

      <div class="list selectable">
        <div class="rows">
          <div v-for="item in filtered" :key="`${item.group}-${item.keys}-${item.descKey}`" class="row" @click="copy(item)">
            <span class="keys mono">{{ item.keysText }}</span>
            <span class="desc">{{ t(item.descKey) }}</span>
            <span v-if="searchAll" class="from">{{ t(`pages.shortcut.group.${item.group}`) }}</span>
          </div>
          <el-empty v-if="filtered.length === 0" :description="t('pages.shortcut.noMatch')" :image-size="60" />
        </div>
      </div>
      <div class="tip">
        {{ t('pages.shortcut.tip', {
          total: totalCount,
          shown: filtered.length,
          hint: searchAll ? t('pages.shortcut.hintSearchAll') : t('pages.shortcut.hintTabSwitch'),
        }) }}
      </div>
    </el-card>
  </div>
</template>

<style scoped lang="scss">
.kbd-page {
  height: 100%;
  display: flex;

  .main-card {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-card__body) {
      flex: 1;
      min-height: 0;
      display: flex;
      flex-direction: column;
    }
  }
}

.head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;

  :deep(.el-tabs) {
    flex: 1;

    .el-tabs__header {
      margin-bottom: 0;
    }
  }
}

.list {
  flex: 1;
  min-height: 0;
  /* 纵向滚动整页，横向滚动交给内层 .rows —— 让按键列 sticky 固定在左侧。 */
  display: flex;
  flex-direction: column;

  /*
   * 🔴 横向滚动容器（用户要求：「tab 宽度超出应该支持左右滚动」）。
   *
   * 触发场景：切到「Visual Studio」「WPF DataGrid」这类长条目分组时，
   * 窄窗口下 `.keys`(230px) + `.desc` 挤在一行，中文描述被压成竖排、
   * 按键串换行错位。
   *
   * 做法：`.rows` 给 `min-width`（保证最窄也有可读宽度）+ `overflow-x:auto`；
   * 按键列 `position: sticky; left: 0` 固定 —— 否则滑到右边就只剩功能描述，
   * 看不出对应哪个键。
   */
  .rows {
    flex: 1;
    min-height: 0;
    overflow: auto;
    min-width: 0;
  }

  .row {
    display: flex;
    align-items: center;
    gap: 16px;
    padding: 7px 10px;
    border-bottom: 1px dashed var(--el-border-color-lighter);
    cursor: pointer;
    border-radius: 6px;
    /* 内容最小宽度：低于这个值就出现横向滚动条，而不是把中文挤成竖排 */
    min-width: 620px;

    &:hover {
      background: var(--el-fill-color);
    }

    .keys {
      width: 230px;
      flex-shrink: 0;
      font-weight: 700;
      font-size: var(--yd-font-xs);
      /* 横向滚动时按键列固定在左侧 */
      position: sticky;
      left: 0;
      z-index: 1;
      /* 必须有实底，否则横向滚动时会透出后面滑过来的描述文字 */
      background: var(--el-bg-color-overlay);
    }

    &:hover .keys {
      background: var(--el-fill-color);
    }

    .desc {
      flex: 1;
      min-width: 0;
      font-size: var(--yd-font-xs);
      color: var(--el-text-color-secondary);
    }

    /* 跨分组搜索结果里标出「来自哪组」，否则同一按键的多条命中分不清场景 */
    .from {
      flex-shrink: 0;
      padding: 1px 7px;
      font-size: var(--yd-font-xs);
      color: var(--el-text-color-placeholder);
      background: var(--el-fill-color-light);
      border-radius: 9px;
    }
  }
}

.mono {
  font-family: Consolas, monospace;
}

.tip {
  padding-top: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
}
</style>
