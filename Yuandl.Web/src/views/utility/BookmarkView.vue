<script setup lang="ts">

/**
 * 书签管理 —— Tab 1「我的书签」+ Tab 2「浏览器书签」
 * ----------------------------------------------------------------------------
 * Tab 1（我的书签）：落**远程库** —— `Bookmark_Info` 与 `BookmarkCategory_Info`
 *   里是用户的真实历史数据，经宿主通用表桥接读写；分类树 + 书签 CRUD + 搜索。
 *
 * Tab 2（浏览器书签）：本页原有功能的一部分 —— 只读浏览本机浏览器原生书签
 *   （Chromium 家族多浏览器，见 `utils/browserBookmarks.ts`），并可直接「一键导入」
 *   到 Tab 1 的库里。原独立页 `/utility/browser-bookmarks` 已并入此处，
 *   避免两个页面各维护一份读取逻辑。
 *
 * 打开链接走 `native.OpenExternal`；导入用 `file.GetSpecialFolder` + `file.ReadText`。
 * Firefox 需读 `places.sqlite`（SQLite），宿主侧暂未提供解析，故不支持。
 */

import { formatHostError } from '@/api/bridge'
import { computed, onMounted, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { CopyDocument, Delete, DocumentChecked, Download, Edit, FolderOpened, Plus, Refresh, Upload } from '@element-plus/icons-vue'
import RowActionMenu from '@/components/RowActionMenu.vue'
import { dataStore } from '@/api/web'
import { isDomainAvailable, hostApi } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import type { BookmarkCategoryDto, BookmarkDto } from '@/types/host'
import {
  buildTree,
  deleteCategoryRecursive,
  planBookmarkImport,
  type BookmarkCategory,
  type BookmarkItem,
} from '@/utils/bookmark'
import {
  BROWSER_PROFILES,
  listBrowserProfiles,
  readBrowserBookmarks,
  type BrowserBookmarkResult,
  type BrowserProfile,
  type BrowserTree,
  type FlatBookmark,
} from '@/utils/browserBookmarks'
import { useI18n } from 'vue-i18n'

const { t } = useI18n()
defineOptions({ name: "management-bookmark" });

const nativeBridgeAvailable = isDomainAvailable('native')

/* -------------------------------------------------------------------------- */
/* Tab 切换                                                                    */
/* -------------------------------------------------------------------------- */

const activeTab = ref<'mine' | 'browser'>('mine')

/* -------------------------------------------------------------------------- */
/* Tab 1：我的书签                                                             */
/* -------------------------------------------------------------------------- */

const categories = ref<BookmarkCategory[]>([])
const bookmarks = ref<BookmarkItem[]>([])
const selectedCategoryId = ref(0)
const searchKeyword = ref('')
const loading = ref(false)

// 书签对话框
const bookmarkDialogVisible = ref(false)
const bookmarkDialogTitle = ref(t('pages.bookmark.addBookmark'))
const editingBookmarkId = ref<number | null>(null)
const bookmarkForm = ref({ name: '', url: '', categoryId: 0, sort: 0, remark: '' })

// 分类对话框
const categoryDialogVisible = ref(false)
const editingCategories = ref<BookmarkCategory[]>([])
/** 打开分类对话框时的 id 快照 —— 保存时据此算出「被删掉的」分类（含递归子分类） */
const originalCategoryIds = ref<number[]>([])

/** 转换为分类。 */
function toCategory(dto: BookmarkCategoryDto): BookmarkCategory {
  return { id: dto.id, name: dto.name, sort: dto.sort, parentId: dto.parentId, createTime: dto.createTime }
}

/** 转换为收藏。 */
function toBookmark(dto: BookmarkDto): BookmarkItem {
  return {
    id: dto.id,
    name: dto.name,
    url: dto.url,
    categoryId: dto.categoryId,
    sort: dto.sort,
    remark: dto.remark ?? '',
  }
}

/** 从远程库加载分类与书签（旧 VM 的 `LoadCategories` + `OnSearch` 初载） */
async function loadData(): Promise<void> {
  loading.value = true
  try {
    const [catRows, bmRows] = await Promise.all([
      dataStore.list<BookmarkCategoryDto>(APP_TABLES.bookmarkCategory),
      dataStore.list<BookmarkDto>(APP_TABLES.bookmark),
    ])
    categories.value = catRows.map(toCategory).sort((a, b) => a.parentId - b.parentId || a.sort - b.sort)
    bookmarks.value = bmRows.map(toBookmark)
  } catch (cause: unknown) {
    categories.value = []
    bookmarks.value = []
    ElMessage.error(describeDataError(cause, t('pages.bookmark.loadBookmarks')))
  } finally {
    loading.value = false
  }
}

const tree = computed(() => buildTree(categories.value))

const filteredBookmarks = computed(() => {
  const q = searchKeyword.value.trim().toLowerCase()
  let list = bookmarks.value
  if (selectedCategoryId.value > 0) {
    list = list.filter((b) => b.categoryId === selectedCategoryId.value)
  }
  if (q) {
    list = list.filter(
      (b) =>
        b.name.toLowerCase().includes(q) ||
        b.url.toLowerCase().includes(q) ||
        b.remark.toLowerCase().includes(q),
    )
  }
  return [...list].sort((a, b) => a.sort - b.sort)
})

/** 返回分类名称。 */
function categoryName(id: number): string {
  return categories.value.find((c) => c.id === id)?.name ?? ''
}

/* -------------------- 书签 CRUD -------------------- */

function openAddBookmark(): void {
  bookmarkDialogTitle.value = t('pages.bookmark.addBookmark')
  editingBookmarkId.value = null
  bookmarkForm.value = {
    name: '',
    url: '',
    categoryId: selectedCategoryId.value,
    sort: bookmarks.value.length + 1,
    remark: '',
  }
  bookmarkDialogVisible.value = true
}

/** 打开编辑收藏。 */
function openEditBookmark(b: BookmarkItem): void {
  bookmarkDialogTitle.value = t('pages.bookmark.editBookmark')
  editingBookmarkId.value = b.id
  bookmarkForm.value = { name: b.name, url: b.url, categoryId: b.categoryId, sort: b.sort, remark: b.remark }
  bookmarkDialogVisible.value = true
}

/** 操作列下拉分发（编辑 / 删除）。 */
function onRowAction(command: string, b: BookmarkItem): void {
  if (command === 'edit') openEditBookmark(b)
  else if (command === 'delete') void deleteBookmark(b)
}

/** 保存收藏。 */
async function saveBookmark(): Promise<void> {
  if (bookmarkForm.value.categoryId === 0) {
    ElMessage.error(t('pages.bookmark.categoryRequired'))
    return
  }

  const payload = {
    name: bookmarkForm.value.name,
    url: bookmarkForm.value.url,
    categoryId: bookmarkForm.value.categoryId,
    sort: bookmarkForm.value.sort,
    remark: bookmarkForm.value.remark,
  }

  try {
    if (editingBookmarkId.value == null) {
      await dataStore.insert(APP_TABLES.bookmark, { ...payload, createTime: nowLocalIso() })
      ElMessage.success(t('pages.bookmark.addOk'))
    } else {
      await dataStore.update(APP_TABLES.bookmark, { id: editingBookmarkId.value, ...payload })
      ElMessage.success(t('pages.bookmark.editOk'))
    }
    await loadData()
    bookmarkDialogVisible.value = false
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, editingBookmarkId.value == null ? t('pages.bookmark.addBookmark') : t('pages.bookmark.saveBookmark')))
  }
}

/** 删除收藏。 */
async function deleteBookmark(b: BookmarkItem): Promise<void> {
  try {
    await ElMessageBox.confirm(t('pages.bookmark.deleteConfirm'), t('pages.bookmark.deleteBookmark'), {
      confirmButtonText: t('pages.bookmark.confirm'),
      cancelButtonText: t('pages.bookmark.cancel'),
      type: 'warning',
    })
  } catch {
    return
  }

  try {
    await dataStore.remove(APP_TABLES.bookmark, b.id)
    await loadData()
    ElMessage.success(t('pages.bookmark.deleteOk'))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.bookmark.deleteBookmark')))
  }
}

/** 打开收藏。 */
function openBookmark(b: BookmarkItem): void {
  if (!nativeBridgeAvailable) {
    // 浏览器环境：直接开新标签页（能力等价，无宿主窗口概念）
    window.open(b.url, '_blank', 'noopener')
    return
  }
  hostApi.native
    .openExternal(b.url)
    .catch((cause: unknown) => ElMessage.error(t('pages.bookmark.openFailed', { p0: formatHostError(cause) })))
}

/* -------------------- 分类管理 -------------------- */

function openCategoryDialog(): void {
  editingCategories.value = categories.value.map((c) => ({ ...c }))
  originalCategoryIds.value = categories.value.map((c) => c.id)
  categoryDialogVisible.value = true
}

/** 添加分类行。 */
function addCategoryRow(): void {
  editingCategories.value.push({
    id: 0,
    name: '',
    sort: editingCategories.value.length + 1,
    parentId: 0,
    createTime: nowLocalIso(),
  })
}

/** 删除分类行。 */
async function deleteCategoryRow(id: number): Promise<void> {
  if (id === 0) {
    // 还没落库的新增行，直接丢弃
    editingCategories.value = editingCategories.value.filter((c) => c.id !== 0)
    return
  }
  try {
    await ElMessageBox.confirm(t('pages.bookmark.deleteCategoryConfirm'), t('pages.bookmark.deleteCategory'), {
      confirmButtonText: t('pages.bookmark.confirm'),
      cancelButtonText: t('pages.bookmark.cancel'),
      type: 'warning',
    })
    editingCategories.value = deleteCategoryRecursive(editingCategories.value, id)
  } catch {
    /* 取消 */
  }
}

/** 收集分类及其全部后代 id（递归） */
function collectWithDescendants(id: number, into: Set<number>): void {
  into.add(id)
  for (const child of categories.value) {
    if (child.parentId === id) {
      collectWithDescendants(child.id, into)
    }
  }
}

/** 保存分类：按与库中快照的差异做增 / 改 / 删 */
async function saveCategories(): Promise<void> {
  const valid = editingCategories.value.filter((c) => c.name.trim().length > 0)
  const keptIds = new Set(valid.filter((c) => c.id !== 0).map((c) => c.id))

  const removedIds = new Set<number>()
  for (const id of originalCategoryIds.value) {
    if (!keptIds.has(id)) {
      collectWithDescendants(id, removedIds)
    }
  }

  try {
    if (removedIds.size > 0) {
      await dataStore.removeMany(APP_TABLES.bookmarkCategory, [...removedIds])
    }

    for (const c of valid) {
      if (c.id === 0) {
        await dataStore.insert(APP_TABLES.bookmarkCategory, {
          name: c.name.trim(),
          sort: c.sort,
          parentId: c.parentId,
          createTime: nowLocalIso(),
        })
        continue
      }

      const origin = categories.value.find((x) => x.id === c.id)
      if (origin && (origin.name !== c.name || origin.sort !== c.sort)) {
        await dataStore.update(APP_TABLES.bookmarkCategory, {
          id: c.id,
          name: c.name.trim(),
          sort: c.sort,
          parentId: c.parentId,
          createTime: origin.createTime,
        })
      }
    }

    await loadData()
    categoryDialogVisible.value = false
    ElMessage.success(t('pages.bookmark.saveOk'))
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, t('pages.bookmark.saveCategory')))
  }
}

/** 响应分类选择事件。 */
function onCategorySelect(node: { id: number }): void {
  selectedCategoryId.value = node.id
}

/** 清空分类过滤。 */
function clearCategoryFilter(): void {
  selectedCategoryId.value = 0
}

/** 返回原生桥接层就绪的。 */
function nativeBridgeReady(): boolean {
  if (!nativeBridgeAvailable) {
    ElMessage.warning(t('pages.bookmark.bridgeUnavailable'))
    return false
  }
  return true
}

/* -------------------------------------------------------------------------- */
/* Tab 2：浏览器书签                                                           */
/* -------------------------------------------------------------------------- */

const browserId = ref<string>(BROWSER_PROFILES[0]!.id)
const browserProfiles = ref<string[]>([])
const browserProfile = ref('Default')
const browserLoading = ref(false)
const browserError = ref('')
const browserResult = ref<BrowserBookmarkResult | null>(null)
const browserKeyword = ref('')
const selectedTreePath = ref('')
const groupByFolder = ref(true)
/** 分组折叠态：新读到的文件夹默认全部展开 */
const openFolders = ref<string[]>([])
/** 导入中（防连点；导入是逐条 insert，慢） */
const importing = ref(false)

const currentBrowser = computed<BrowserProfile>(
  () => BROWSER_PROFILES.find((b) => b.id === browserId.value) ?? BROWSER_PROFILES[0]!,
)

const browserItems = computed<FlatBookmark[]>(() => browserResult.value?.items ?? [])

const filteredBrowserItems = computed(() => {
  let list = browserItems.value
  const path = selectedTreePath.value
  if (path) {
    list = list.filter((i) => i.path.startsWith(path))
  }
  const k = browserKeyword.value.trim().toLowerCase()
  if (k) {
    list = list.filter(
      (i) => i.name.toLowerCase().includes(k) || i.url.toLowerCase().includes(k) || i.path.toLowerCase().includes(k),
    )
  }
  return list
})

/** 按文件夹分组视图 */
const groupedByFolder = computed(() => {
  const map = new Map<string, FlatBookmark[]>()
  for (const i of filteredBrowserItems.value) {
    const arr = map.get(i.folder) ?? []
    arr.push(i)
    map.set(i.folder, arr)
  }
  return Array.from(map.entries()).map(([folder, list]) => ({ folder, list }))
})

/** 同 URL 出现多次（导入前清理重复用） */
const duplicates = computed(() => {
  const map = new Map<string, FlatBookmark[]>()
  for (const i of browserItems.value) {
    const arr = map.get(i.url) ?? []
    arr.push(i)
    map.set(i.url, arr)
  }
  return Array.from(map.entries()).filter(([, v]) => v.length > 1)
})

/** 域名统计 Top 12 */
const domainStats = computed(() => {
  const map = new Map<string, number>()
  for (const i of browserItems.value) {
    try {
      const host = new URL(i.url).hostname.replace(/^www\./, '')
      map.set(host, (map.get(host) ?? 0) + 1)
    } catch {
      /* 跳过非法 URL */
    }
  }
  return Array.from(map.entries())
    .sort((a, b) => b[1] - a[1])
    .slice(0, 12)
})

/** 读取当前浏览器的书签（首次会顺带探测 profile 列表） */
async function loadBrowserBookmarks(): Promise<void> {
  if (!nativeBridgeReady()) {
    browserError.value = t('pages.bookmark.bridgeNeededForBrowser')
    return
  }
  browserLoading.value = true
  browserError.value = ''
  browserResult.value = null
  selectedTreePath.value = ''
  browserKeyword.value = ''
  try {
    const found = await listBrowserProfiles(currentBrowser.value)
    if (!found) {
      browserError.value = t('pages.bookmark.profileDirNotFound', { p0: currentBrowser.value.label })
      browserProfiles.value = []
      return
    }
    browserProfiles.value = found.profiles
    if (!found.profiles.includes(browserProfile.value)) {
      browserProfile.value = found.profiles[0]!
    }
    const result = await readBrowserBookmarks(currentBrowser.value, found.userData, browserProfile.value)
    browserResult.value = result
    openFolders.value = Array.from(new Set(result.items.map((i) => i.folder)))
    ElMessage.success(t('pages.bookmark.readCount', { p0: result.items.length }))
  } catch (cause: unknown) {
    const msg = formatHostError(cause)
    browserError.value = /not found|不存在|ENOENT|路径|NotFound/i.test(msg)
      ? t('pages.bookmark.bookmarkFileNotFound', { p0: currentBrowser.value.label })
      : msg
  } finally {
    browserLoading.value = false
  }
}

/** 切浏览器：重置 profile 并立即读取 */
function onBrowserChange(): void {
  browserProfile.value = 'Default'
  browserProfiles.value = []
  void loadBrowserBookmarks()
}

/** 响应配置档改变事件。 */
function onProfileChange(): void {
  void loadBrowserBookmarks()
}

/** 选择树。 */
function selectTree(node: BrowserTree): void {
  selectedTreePath.value = node.path
}

/** 复制浏览器地址。 */
async function copyBrowserUrls(): Promise<void> {
  try {
    await navigator.clipboard.writeText(filteredBrowserItems.value.map((i) => i.url).join('\n'))
    ElMessage.success(t('pages.bookmark.copiedUrls', { p0: filteredBrowserItems.value.length }))
  } catch {
    ElMessage.error(t('pages.bookmark.copyFailed'))
  }
}

/** 导出浏览器 CSV。 */
function exportBrowserCsv(): void {
  const rows = [
    [t('pages.bookmark.colName'), 'URL', t('pages.bookmark.colFolder'), t('pages.bookmark.colAdded')],
    ...filteredBrowserItems.value.map((i) => [i.name, i.url, i.folder, i.added]),
  ]
  const csv = rows.map((r) => r.map((c) => `"${(c ?? '').replace(/"/g, '""')}"`).join(',')).join('\r\n')
  const blob = new Blob(['\uFEFF' + csv], { type: 'text/csv' })
  const a = document.createElement('a')
  a.href = URL.createObjectURL(blob)
  a.download = `${browserId.value}-bookmarks.csv`
  a.click()
  URL.revokeObjectURL(a.href)
  ElMessage.success(t('pages.bookmark.csvExported'))
}

/**
 * 把浏览器书签导入到「我的书签」库。
 *
 * 复用 `utils/bookmark` 的 `planBookmarkImport`（按分类名去重、按 URL 去重），
 * 因此重复点「导入」不会产生重复数据。
 */
async function importToLibrary(): Promise<void> {
  if (!nativeBridgeReady()) return
  const items = filteredBrowserItems.value
  if (items.length === 0) {
    ElMessage.warning(t('pages.bookmark.nothingToImport'))
    return
  }
  try {
    await ElMessageBox.confirm(
      t('pages.bookmark.importBatchConfirm', { p0: items.length }),
      t('pages.bookmark.importConfirm'),
      { confirmButtonText: t('pages.bookmark.importTo'), cancelButtonText: t('pages.bookmark.cancel'), type: 'info' },
    )
  } catch {
    return
  }

  importing.value = true
  try {
    // 浏览器书签树 → 导入规划器要求的 JSON 结构（一份 bookmark_bar 根即可）
    const payload = JSON.stringify({
      roots: {
        bookmark_bar: {
          type: 'folder',
          name: t('pages.bookmark.bookmarkBar'),
          children: items.map((i) => ({ type: 'url', name: i.name, url: i.url })),
        },
      },
    })
    const plan = planBookmarkImport(payload, categories.value, bookmarks.value)
    if (plan.categories.length === 0 && plan.bookmarks.length === 0) {
      ElMessage.warning(t('pages.bookmark.nothingNewToImport'))
      return
    }

    // 先落分类，建立 临时 key → 真实 id 的映射；plan 里父分类一定排在子分类之前
    const keyToId = new Map<number, number>()
    for (const c of plan.categories) {
      const parentId = c.parentRef > 0 ? c.parentRef : c.parentRef < 0 ? (keyToId.get(c.parentRef) ?? 0) : 0
      const id = await dataStore.insert(APP_TABLES.bookmarkCategory, {
        name: c.name,
        sort: c.sort,
        parentId,
        createTime: nowLocalIso(),
      })
      keyToId.set(c.key, id)
    }

    const rows = plan.bookmarks.map((b) => ({
      name: b.name,
      url: b.url,
      sort: b.sort,
      remark: b.remark,
      categoryId: b.categoryRef > 0 ? b.categoryRef : b.categoryRef < 0 ? (keyToId.get(b.categoryRef) ?? 0) : 0,
      createTime: nowLocalIso(),
    }))
    if (rows.length > 0) {
      await dataStore.insertMany(APP_TABLES.bookmark, rows)
    }

    await loadData()
    ElMessage.success(t('pages.bookmark.importDone', { p0: keyToId.size, p1: rows.length }))
  } catch (cause: unknown) {
    ElMessage.error(t('pages.bookmark.importFailed', { p0: formatHostError(cause) }))
  } finally {
    importing.value = false
  }
}

/* -------------------------------------------------------------------------- */
/* 初始化                                                                      */
/* -------------------------------------------------------------------------- */

// 首次切到「浏览器书签」Tab 时按需读取（避免进页面就去扫磁盘）
let browserTabTouched = false
watch(activeTab, (tab) => {
  if (tab === 'browser' && !browserTabTouched) {
    browserTabTouched = true
    void loadBrowserBookmarks()
  }
})

onMounted(loadData)
</script>

<template>
  <div class="bookmark-page">
    <el-tabs v-model="activeTab" class="main-tabs">
      <!-- ================= Tab 1：我的书签 ================= -->
      <el-tab-pane :label="t('pages.bookmark.tabMine')" name="mine">
        <div class="layout">
          <!-- 分类树 -->
          <el-card shadow="never" class="cat-panel">
            <div class="cat-header">
              <span>{{ t('pages.bookmark.category') }}</span>
              <el-button size="small" text @click="clearCategoryFilter">{{ t('pages.bookmark.all') }}</el-button>
            </div>
            <el-tree
              :data="tree"
              node-key="id"
              :props="{ label: 'name', children: 'children' }"
              highlight-current
              default-expand-all
              @node-click="onCategorySelect"
            >
              <template #default="{ data }">{{ data.name }}</template>
            </el-tree>
          </el-card>

          <!-- 书签区 -->
          <div class="right">
            <el-card shadow="never">
              <div class="toolbar">
                <!-- 头部工具条统一用默认尺寸按钮：与其它页面一致。
                     表格行内的操作按钮才用 size="small"（项目 UI 规范） -->
                <el-button type="primary" :icon="Plus" @click="openAddBookmark">{{ t('pages.bookmark.add') }}</el-button>
                <el-button :loading="loading" :icon="Refresh" @click="loadData">{{ t('pages.bookmark.refresh') }}</el-button>
                <el-button @click="openCategoryDialog">{{ t('pages.bookmark.manageCategories') }}</el-button>
                <el-button :icon="Upload" @click="activeTab = 'browser'">{{ t('pages.bookmark.importFromBrowser') }}</el-button>
                <el-input v-model="searchKeyword" :placeholder="t('pages.bookmark.searchPlaceholder')" clearable class="search" />
              </div>
            </el-card>

            <el-table
              :data="filteredBookmarks"
              size="small"
              border
              height="100%"
              :empty-text="t('pages.bookmark.emptyText')"
              @row-dblclick="(row: BookmarkItem) => openEditBookmark(row)"
            >
              <el-table-column :label="t('pages.bookmark.colName')" prop="name" width="200" show-overflow-tooltip />
              <el-table-column label="URL" prop="url" show-overflow-tooltip>
                <template #default="{ row }">
                  <el-link type="primary" @click="openBookmark(row)">{{ row.url }}</el-link>
                </template>
              </el-table-column>
              <el-table-column :label="t('pages.bookmark.category')" width="120">
                <template #default="{ row }">{{ categoryName(row.categoryId) }}</template>
              </el-table-column>
              <el-table-column :label="t('pages.bookmark.colRemark')" prop="remark" width="160" show-overflow-tooltip />
              <el-table-column :label="t('pages.bookmark.colActions')" width="110" align="center" fixed="right">
                <template #default="{ row }">
                  <RowActionMenu
                    :items="[
                      { command: 'edit', label: t('pages.bookmark.edit'), icon: Edit },
                      { command: 'delete', label: t('pages.bookmark.delete'), icon: Delete, danger: true, divided: true },
                    ]"
                    @command="(c: string) => onRowAction(c, row)"
                  />
                </template>
              </el-table-column>
            </el-table>
          </div>
        </div>
      </el-tab-pane>

      <!-- ================= Tab 2：浏览器书签 ================= -->
      <el-tab-pane :label="t('pages.bookmark.tabBrowser')" name="browser">
        <div class="bb">
          <el-card shadow="never">
            <div class="toolbar-wrap">
            <el-select v-model="browserId" class="browser-select" @change="onBrowserChange">
              <!-- 🔴 浏览器产品名是**数据**：「360 极速浏览器」「QQ 浏览器」
                   是官方中文名，翻译反而不准确。 -->
              <el-option v-for="b in BROWSER_PROFILES" :key="b.id" :label="b.label" :value="b.id" />
            </el-select>
              <el-select
                v-if="browserProfiles.length > 1"
                v-model="browserProfile"
                class="profile-select"
                @change="onProfileChange"
              >
                <el-option v-for="p in browserProfiles" :key="p" :label="p" :value="p" />
              </el-select>
              <el-button type="primary" :icon="Refresh" :loading="browserLoading" @click="loadBrowserBookmarks">{{ t('pages.bookmark.readBookmarks') }}
              </el-button>
              <el-button
                type="success"
                :icon="Download"
                :loading="importing"
                :disabled="filteredBrowserItems.length === 0"
                @click="importToLibrary"
              >{{ t('pages.bookmark.importConfirm') }}
              </el-button>
              <el-checkbox v-model="groupByFolder">{{ t('pages.bookmark.groupByFolder') }}</el-checkbox>
              <el-input v-model="browserKeyword" :placeholder="t('pages.bookmark.browserSearchPlaceholder')" clearable class="bb-search" />
              <el-button :icon="CopyDocument" :disabled="filteredBrowserItems.length === 0" @click="copyBrowserUrls">{{ t('pages.bookmark.copyUrl') }}
              </el-button>
              <el-button :icon="FolderOpened" :disabled="filteredBrowserItems.length === 0" @click="exportBrowserCsv">{{ t('pages.bookmark.exportCsv') }}
              </el-button>
              <span class="dim">{{ t('pages.bookmark.total') }} {{ browserItems.length }}{{ t('pages.bookmark.entriesCurrent') }}{{ t('pages.bookmark.before') }} {{ filteredBrowserItems.length }}{{ t('pages.bookmark.entries') }}
              </span>
            </div>
            <el-alert v-if="browserError" :title="browserError" type="error" :closable="false" class="mt" />
            <div v-if="browserResult" class="file-path mono">{{ t('pages.bookmark.readFrom') }}{{ browserResult.filePath }}</div>
          </el-card>

          <div v-if="browserItems.length > 0" class="bb-main">
            <el-card shadow="never" class="tree-card">
              <template #header>
                <div class="hdr">
                  <span>{{ t('pages.bookmark.bookmarkTree') }}</span>
                  <el-button size="small" text @click="selectedTreePath = ''">{{ t('pages.bookmark.all') }}</el-button>
                </div>
              </template>
              <el-tree
                :data="browserResult?.tree ?? []"
                node-key="path"
                :props="{ label: 'label', children: 'children' }"
                highlight-current
                default-expand-all
                @node-click="selectTree"
              >
                <template #default="{ data }">
                  <span class="node">{{ data.label }}<em v-if="data.count !== undefined">（{{ data.count }}）</em></span>
                </template>
              </el-tree>
            </el-card>

            <el-card shadow="never" class="list-card">
              <el-collapse v-if="groupByFolder" v-model="openFolders">
                <el-collapse-item v-for="g in groupedByFolder" :key="g.folder" :name="g.folder">
                  <template #title>
                    <span class="folder-title">{{ g.folder }} <em>（{{ g.list.length }}）</em></span>
                  </template>
                  <div v-for="i in g.list" :key="i.path + i.url" class="row">
                    <span class="nm">{{ i.name }}</span>
                    <span class="url mono">{{ i.url }}</span>
                    <span class="time">{{ i.added }}</span>
                  </div>
                </el-collapse-item>
              </el-collapse>
              <el-table v-else :data="filteredBrowserItems" size="small" height="100%">
                <el-table-column prop="name" :label="t('pages.bookmark.colName')" width="180" show-overflow-tooltip />
                <el-table-column prop="url" label="URL" min-width="260" show-overflow-tooltip>
                  <template #default="{ row }"><span class="mono">{{ row.url }}</span></template>
                </el-table-column>
                <el-table-column prop="folder" :label="t('pages.bookmark.colFolder')" width="200" show-overflow-tooltip />
                <el-table-column prop="added" :label="t('pages.bookmark.colAdded')" width="160" />
              </el-table>
            </el-card>
          </div>

          <div v-if="browserItems.length > 0" class="bb-extra">
            <el-card shadow="never">
              <template #header>{{ t('pages.bookmark.duplicateUrls') }}{{ duplicates.length }}{{ t('pages.bookmark.groups') }}）</template>
              <div v-if="duplicates.length === 0" class="ok">{{ t('pages.bookmark.noDuplicates') }}</div>
              <div v-for="[url, list] in duplicates" :key="url" class="dup">
                <div class="dup-url mono">{{ url }}</div>
                <div v-for="l in list" :key="l.path" class="dup-item">· {{ l.path }}</div>
              </div>
            </el-card>
            <el-card shadow="never">
              <template #header>{{ t('pages.bookmark.topDomains') }}</template>
              <div v-for="[host, n] in domainStats" :key="host" class="stat">
                <span class="mono host">{{ host }}</span>
                <el-progress
                  :percentage="Math.round((n / (domainStats[0]?.[1] ?? 1)) * 100)"
                  :show-text="false"
                  :stroke-width="8"
                  class="bar"
                />
                <span class="num">{{ n }}</span>
              </div>
            </el-card>
          </div>

          <el-card v-if="!browserItems.length && !browserLoading && !browserError" shadow="never">
            <div class="tips">
              <p>{{ t('pages.bookmark.browserTabNote') }}</p>
              <ul>
                <li>
                  {{ t('pages.bookmark.supportedBrowsers') }}{{ BROWSER_PROFILES.map((b) => b.label).join(' / ') }}
                </li>
                <li>{{ t('pages.bookmark.readPath') }}<span class="mono">{{ t('pages.bookmark.readPathValue') }}</span></li>
                <li>{{ t('pages.bookmark.firefoxUnsupported') }}</li>
              </ul>
            </div>
          </el-card>
        </div>
      </el-tab-pane>
    </el-tabs>

    <!-- 书签编辑对话框 -->
    <el-dialog v-model="bookmarkDialogVisible" :title="bookmarkDialogTitle" width="480px">
      <el-form label-width="60px">
        <el-form-item :label="t('pages.bookmark.colName')"><el-input v-model="bookmarkForm.name" :placeholder="t('pages.bookmark.namePlaceholder')" /></el-form-item>
        <el-form-item label="URL"><el-input v-model="bookmarkForm.url" :placeholder="t('pages.bookmark.urlPlaceholder')" /></el-form-item>
        <el-form-item :label="t('pages.bookmark.category')">
          <el-tree-select
            v-model="bookmarkForm.categoryId"
            :data="tree"
            node-key="id"
            :props="{ label: 'name', children: 'children' }"
            check-strictly
            style="width: 100%"
          />
        </el-form-item>
        <el-form-item :label="t('pages.bookmark.orderPlaceholder')"><el-input-number v-model="bookmarkForm.sort" :min="0" :controls="false" /></el-form-item>
        <el-form-item :label="t('pages.bookmark.colRemark')"><el-input v-model="bookmarkForm.remark" type="textarea" :rows="3" :placeholder="t('pages.bookmark.remarkPlaceholder')" /></el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="bookmarkDialogVisible = false">{{ t('pages.bookmark.cancel') }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" @click="saveBookmark">{{ t('pages.bookmark.save') }}</el-button>
      </template>
    </el-dialog>

    <!-- 分类管理对话框 -->
    <el-dialog v-model="categoryDialogVisible" :title="t('pages.bookmark.manageCategories')" width="520px">
      <div class="cat-toolbar">
        <el-button size="small" type="primary" :icon="Plus" @click="addCategoryRow">{{ t('pages.bookmark.addCategory') }}</el-button>
      </div>
      <el-table :data="editingCategories" size="small" border max-height="360">
        <el-table-column :label="t('pages.bookmark.colName')">
          <template #default="{ row }"><el-input v-model="row.name" size="small" /></template>
        </el-table-column>
        <el-table-column :label="t('pages.bookmark.orderPlaceholder')" width="100">
          <template #default="{ row }"><el-input-number v-model="row.sort" size="small" :min="0" :controls="false" /></template>
        </el-table-column>
        <el-table-column :label="t('pages.bookmark.colActions')" width="110" align="center">
          <template #default="{ row }">
            <el-button :icon="Delete" link type="danger" @click="deleteCategoryRow(row.id)">{{ t('pages.bookmark.delete') }}</el-button>
          </template>
        </el-table-column>
      </el-table>
      <template #footer>
        <el-button @click="categoryDialogVisible = false">{{ t('pages.bookmark.cancel') }}</el-button>
        <el-button type="primary" :icon="DocumentChecked" @click="saveCategories">{{ t('pages.bookmark.save') }}</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped lang="scss">
.bookmark-page {
  height: 100%;
  display: flex;
  flex-direction: column;

  .main-tabs {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;

    :deep(.el-tabs__content) {
      flex: 1;
      min-height: 0;
      overflow: auto;
    }

    :deep(.el-tab-pane) {
      height: 100%;
    }
  }
}

/* -------------------- Tab 1 -------------------- */

.layout {
  display: flex;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.cat-panel {
  width: 240px;
  flex-shrink: 0;
  overflow: auto;
}

.cat-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-regular);
}

.right {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.search {
  flex: 1;
  max-width: 320px;
  margin-left: auto;
}

.cat-toolbar {
  margin-bottom: 10px;
}

/* 表格占满剩余空间：height=100% 需要确定高度的父级，flex 子项由这里给尺寸 */
.right > .el-table {
  flex: 1;
  min-height: 0;
}

/* -------------------- Tab 2 -------------------- */

.bb {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.toolbar-wrap {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;

  .browser-select {
    width: 180px;
  }

  .profile-select {
    width: 130px;
  }

  .bb-search {
    width: 240px;
    margin-left: auto;
  }

  .dim {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.file-path {
  margin-top: 8px;
  font-size: var(--yd-font-xs);
  color: var(--el-text-color-placeholder);
  word-break: break-all;
}

.bb-main {
  display: grid;
  grid-template-columns: 300px 1fr;
  gap: 12px;
  align-items: start;
}

.tree-card {
  :deep(.el-card__body) {
    max-height: 420px;
    overflow: auto;
  }
}

.hdr {
  display: flex;
  align-items: center;
  justify-content: space-between;
}

.node {
  font-size: var(--yd-font-xs);

  em {
    font-style: normal;
    color: var(--el-text-color-placeholder);
  }
}

.list-card {
  min-height: 420px;

  :deep(.el-card__body) {
    max-height: 520px;
    overflow: auto;
  }

  .row {
    display: flex;
    gap: 12px;
    padding: 5px 8px;
    border-bottom: 1px dashed var(--el-border-color-lighter);
    font-size: var(--yd-font-xs);

    .nm {
      width: 170px;
      flex-shrink: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .url {
      flex: 1;
      min-width: 0;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
      color: var(--el-color-primary);
    }

    .time {
      width: 150px;
      flex-shrink: 0;
      color: var(--el-text-color-placeholder);
      font-size: var(--yd-font-xs);
    }
  }
}

.folder-title {
  font-size: var(--yd-font-xs);

  em {
    font-style: normal;
    color: var(--el-text-color-placeholder);
  }
}

.bb-extra {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 12px;
  align-items: start;
}

.dup {
  padding: 6px 0;
  border-bottom: 1px dashed var(--el-border-color-lighter);

  .dup-url {
    font-size: var(--yd-font-xs);
    color: var(--el-color-danger);
    word-break: break-all;
  }

  .dup-item {
    font-size: var(--yd-font-xs);
    color: var(--el-text-color-secondary);
  }
}

.stat {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 4px 0;
  font-size: var(--yd-font-xs);

  .host {
    width: 160px;
    flex-shrink: 0;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .bar {
    flex: 1;
  }

  .num {
    width: 32px;
    text-align: right;
    color: var(--el-text-color-secondary);
  }
}

.ok {
  font-size: var(--yd-font-xs);
  color: var(--el-color-success);
}

.mono {
  font-family: Consolas, 'Courier New', monospace;
  font-size: var(--yd-font-xs);
}

.mt {
  margin-top: 10px;
}

.tips {
  font-size: var(--yd-font-xs);
  line-height: 1.9;
  color: var(--el-text-color-secondary);

  ul {
    padding-left: 18px;
    margin: 6px 0 0;
  }
}
</style>
