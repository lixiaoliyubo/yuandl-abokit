<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { Download } from '@element-plus/icons-vue'
import { hostApi, isDomainAvailable } from '@/api/host'
import { APP_TABLES, describeDataError, nowLocalIso } from '@/api/appData'
import type { BookmarkCategoryDto, BookmarkDto } from '@/types/host'
import {
  buildTree,
  deleteCategoryRecursive,
  planBookmarkImport,
  type BookmarkCategory,
  type BookmarkItem,
} from '@/utils/bookmark'

/**
 * 书签管理
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `Views/Pages/Management/BookmarkPage`（XAML 175 + VM 694 行）。
 * 核心：分类树 + 书签 CRUD + 搜索 + 浏览器书签导入 + 打开链接。
 *
 * 🔴 持久化（README §6.47 D2 决策）：落**远程库** —— `Bookmark_Info`（597 行）与
 * `BookmarkCategory_Info`（60 行）里是用户的真实历史数据，经宿主通用表桥接读写。
 * 新工程早期版本曾改用浏览器 `localStorage`，现已回归；`localStorage` 不再读写
 * （远程库是唯一权威数据源）。
 * 打开链接走 `native.OpenExternal`；导入用 `file.GetSpecialFolder` + `file.ReadText`
 * 读浏览器书签 JSON（Edge/Chrome）。
 * 简化：Firefox 导入（需读 places.sqlite）暂不支持。
 */

const nativeBridgeAvailable = isDomainAvailable('native')

const categories = ref<BookmarkCategory[]>([])
const bookmarks = ref<BookmarkItem[]>([])
const selectedCategoryId = ref(0)
const searchKeyword = ref('')
const loading = ref(false)

// 书签对话框
const bookmarkDialogVisible = ref(false)
const bookmarkDialogTitle = ref('添加书签')
const editingBookmarkId = ref<number | null>(null)
const bookmarkForm = ref({ name: '', url: '', categoryId: 0, sort: 0, remark: '' })

// 分类对话框
const categoryDialogVisible = ref(false)
const editingCategories = ref<BookmarkCategory[]>([])
/** 打开分类对话框时的 id 快照 —— 保存时据此算出「被删掉的」分类（含递归子分类） */
const originalCategoryIds = ref<number[]>([])

function toCategory(dto: BookmarkCategoryDto): BookmarkCategory {
  return { id: dto.id, name: dto.name, sort: dto.sort, parentId: dto.parentId, createTime: dto.createTime }
}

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
      hostApi.data.list<BookmarkCategoryDto>(APP_TABLES.bookmarkCategory),
      hostApi.data.list<BookmarkDto>(APP_TABLES.bookmark),
    ])
    categories.value = catRows.map(toCategory).sort((a, b) => a.parentId - b.parentId || a.sort - b.sort)
    bookmarks.value = bmRows.map(toBookmark)
  } catch (cause: unknown) {
    categories.value = []
    bookmarks.value = []
    ElMessage.error(describeDataError(cause, '加载书签'))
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

function categoryName(id: number): string {
  return categories.value.find((c) => c.id === id)?.name ?? ''
}

/* -------------------- 书签 CRUD -------------------- */

function openAddBookmark(): void {
  bookmarkDialogTitle.value = '添加书签'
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

function openEditBookmark(b: BookmarkItem): void {
  bookmarkDialogTitle.value = '编辑书签'
  editingBookmarkId.value = b.id
  bookmarkForm.value = { name: b.name, url: b.url, categoryId: b.categoryId, sort: b.sort, remark: b.remark }
  bookmarkDialogVisible.value = true
}

async function saveBookmark(): Promise<void> {
  if (bookmarkForm.value.categoryId === 0) {
    ElMessage.error('分类不能为空')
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
      await hostApi.data.insert(APP_TABLES.bookmark, { ...payload, createTime: nowLocalIso() })
      ElMessage.success('添加成功')
    } else {
      await hostApi.data.update(APP_TABLES.bookmark, { id: editingBookmarkId.value, ...payload })
      ElMessage.success('修改成功')
    }
    await loadData()
    bookmarkDialogVisible.value = false
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, editingBookmarkId.value == null ? '添加书签' : '保存书签'))
  }
}

async function deleteBookmark(b: BookmarkItem): Promise<void> {
  try {
    await ElMessageBox.confirm('确定要删除选中的书签吗？', '删除书签', {
      confirmButtonText: '确定',
      cancelButtonText: '取消',
      type: 'warning',
    })
  } catch {
    return
  }

  try {
    await hostApi.data.remove(APP_TABLES.bookmark, b.id)
    await loadData()
    ElMessage.success('删除成功')
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '删除书签'))
  }
}

function openBookmark(b: BookmarkItem): void {
  if (!nativeBridgeAvailable) return
  hostApi.native
    .openExternal(b.url)
    .catch((cause: unknown) => ElMessage.error(`打开失败：${cause instanceof Error ? cause.message : String(cause)}`))
}

/* -------------------- 分类管理 -------------------- */

function openCategoryDialog(): void {
  editingCategories.value = categories.value.map((c) => ({ ...c }))
  originalCategoryIds.value = categories.value.map((c) => c.id)
  categoryDialogVisible.value = true
}

function addCategoryRow(): void {
  editingCategories.value.push({
    id: 0,
    name: '',
    sort: editingCategories.value.length + 1,
    parentId: 0,
    createTime: nowLocalIso(),
  })
}

async function deleteCategoryRow(id: number): Promise<void> {
  if (id === 0) {
    // 还没落库的新增行，直接丢弃
    editingCategories.value = editingCategories.value.filter((c) => c.id !== 0)
    return
  }
  try {
    await ElMessageBox.confirm('确定要删除选中的分类吗？（将递归删除子分类）', '删除分类', {
      confirmButtonText: '确定',
      cancelButtonText: '取消',
      type: 'warning',
    })
    editingCategories.value = deleteCategoryRecursive(editingCategories.value, id)
  } catch {
    /* 取消 */
  }
}

/** 收集分类及其全部后代 id（转录旧版 `DeleteChildCategory` 的递归语义） */
function collectWithDescendants(id: number, into: Set<number>): void {
  into.add(id)
  for (const child of categories.value) {
    if (child.parentId === id) {
      collectWithDescendants(child.id, into)
    }
  }
}

/** 保存分类：按与库中快照的差异做增 / 改 / 删（旧版是整表覆盖，这里改为差量） */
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
      await hostApi.data.removeMany(APP_TABLES.bookmarkCategory, [...removedIds])
    }

    for (const c of valid) {
      if (c.id === 0) {
        await hostApi.data.insert(APP_TABLES.bookmarkCategory, {
          name: c.name.trim(),
          sort: c.sort,
          parentId: c.parentId,
          createTime: nowLocalIso(),
        })
        continue
      }

      const origin = categories.value.find((x) => x.id === c.id)
      if (origin && (origin.name !== c.name || origin.sort !== c.sort)) {
        await hostApi.data.update(APP_TABLES.bookmarkCategory, {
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
    ElMessage.success('保存成功')
  } catch (cause: unknown) {
    ElMessage.error(describeDataError(cause, '保存分类'))
  }
}

function onCategorySelect(node: { id: number }): void {
  selectedCategoryId.value = node.id
}

function clearCategoryFilter(): void {
  selectedCategoryId.value = 0
}

/* -------------------- 导入 -------------------- */

async function readBrowserBookmarks(browser: 'edge' | 'chrome'): Promise<string> {
  const local = await hostApi.file.getSpecialFolder('localappdata')
  const dir = browser === 'edge' ? 'Microsoft\\Edge' : 'Google\\Chrome'
  const path = `${local.path}\\${dir}\\User Data\\Default\\Bookmarks`
  const r = await hostApi.file.readText(path)
  return r.text
}

async function importFrom(browser: 'edge' | 'chrome' | 'firefox'): Promise<void> {
  if (!nativeBridgeReady()) return
  if (browser === 'firefox') {
    ElMessage.warning('暂不支持 Firefox 导入（需读取 places.sqlite）')
    return
  }
  try {
    const json = await readBrowserBookmarks(browser)
    const plan = planBookmarkImport(json, categories.value, bookmarks.value)
    if (plan.categories.length === 0 && plan.bookmarks.length === 0) {
      ElMessage.warning('没有新的分类或书签可导入')
      return
    }

    // 先落分类（自增 id 由库分配），建立 临时 key → 真实 id 的映射；
    // plan 里父分类一定排在其子分类之前（深度优先），故映射够用。
    const keyToId = new Map<number, number>()
    for (const c of plan.categories) {
      const parentId =
        c.parentRef > 0 ? c.parentRef : c.parentRef < 0 ? (keyToId.get(c.parentRef) ?? 0) : 0
      const id = await hostApi.data.insert(APP_TABLES.bookmarkCategory, {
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
      categoryId:
        b.categoryRef > 0 ? b.categoryRef : b.categoryRef < 0 ? (keyToId.get(b.categoryRef) ?? 0) : 0,
      createTime: nowLocalIso(),
    }))
    if (rows.length > 0) {
      await hostApi.data.insertMany(APP_TABLES.bookmark, rows)
    }

    await loadData()
    ElMessage.success(`导入完成：新增 ${keyToId.size} 个分类、${rows.length} 个书签`)
  } catch (cause: unknown) {
    ElMessage.error(`导入失败：${cause instanceof Error ? cause.message : String(cause)}`)
  }
}

function nativeBridgeReady(): boolean {
  if (!nativeBridgeAvailable) {
    ElMessage.warning('宿主桥接不可用')
    return false
  }
  return true
}

onMounted(loadData)
</script>

<template>
  <div class="bookmark-page">
    <div class="layout">
      <!-- 分类树 -->
      <el-card shadow="never" class="cat-panel">
        <div class="cat-header">
          <span>分类</span>
          <el-button size="small" text @click="clearCategoryFilter">全部</el-button>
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
            <el-button type="primary" @click="openAddBookmark">新增</el-button>
            <el-button :loading="loading" @click="loadData">刷新</el-button>
            <el-button @click="openCategoryDialog">分类管理</el-button>
            <el-dropdown trigger="click" @command="importFrom">
              <el-button>导入 ▾</el-button>
              <template #dropdown>
                <el-dropdown-menu>
                  <el-dropdown-item command="edge"><el-icon><Download /></el-icon>从 Edge 导入</el-dropdown-item>
                  <el-dropdown-item command="chrome"><el-icon><Download /></el-icon>从 Chrome 导入</el-dropdown-item>
                  <el-dropdown-item command="firefox"><el-icon><Download /></el-icon>从 Firefox 导入</el-dropdown-item>
                </el-dropdown-menu>
              </template>
            </el-dropdown>
            <el-input v-model="searchKeyword" placeholder="搜索名称 / URL / 备注…" clearable class="search" />
          </div>
        </el-card>

        <el-table
          :data="filteredBookmarks"
          size="small"
          border
          height="100%"
          empty-text="暂无书签"
          @row-dblclick="(row: BookmarkItem) => openEditBookmark(row)"
        >
          <el-table-column label="名称" prop="name" width="200" show-overflow-tooltip />
          <el-table-column label="URL" prop="url" show-overflow-tooltip>
            <template #default="{ row }">
              <el-link type="primary" @click="openBookmark(row)">{{ row.url }}</el-link>
            </template>
          </el-table-column>
          <el-table-column label="分类" width="120">
            <template #default="{ row }">{{ categoryName(row.categoryId) }}</template>
          </el-table-column>
          <el-table-column label="备注" prop="remark" width="160" show-overflow-tooltip />
          <el-table-column label="操作" width="140" fixed="right">
            <template #default="{ row }">
              <el-button-group>
                <el-button size="small" @click="openEditBookmark(row)">编辑</el-button>
                <el-button size="small" type="danger" @click="deleteBookmark(row)">删除</el-button>
              </el-button-group>
            </template>
          </el-table-column>
        </el-table>
      </div>
    </div>

    <!-- 书签编辑对话框 -->
    <el-dialog v-model="bookmarkDialogVisible" :title="bookmarkDialogTitle" width="480px">
      <el-form label-width="60px">
        <el-form-item label="名称"><el-input v-model="bookmarkForm.name" placeholder="输入书签名称" /></el-form-item>
        <el-form-item label="URL"><el-input v-model="bookmarkForm.url" placeholder="输入 URL 地址" /></el-form-item>
        <el-form-item label="分类">
          <el-tree-select
            v-model="bookmarkForm.categoryId"
            :data="tree"
            node-key="id"
            :props="{ label: 'name', children: 'children' }"
            check-strictly
            style="width: 100%"
          />
        </el-form-item>
        <el-form-item label="排序"><el-input-number v-model="bookmarkForm.sort" :min="0" :controls="false" /></el-form-item>
        <el-form-item label="备注"><el-input v-model="bookmarkForm.remark" type="textarea" :rows="3" placeholder="输入备注信息" /></el-form-item>
      </el-form>
      <template #footer>
        <el-button @click="bookmarkDialogVisible = false">取消</el-button>
        <el-button type="primary" @click="saveBookmark">保存</el-button>
      </template>
    </el-dialog>

    <!-- 分类管理对话框 -->
    <el-dialog v-model="categoryDialogVisible" title="分类管理" width="520px">
      <div class="cat-toolbar">
        <el-button size="small" type="primary" @click="addCategoryRow">新增分类</el-button>
      </div>
      <el-table :data="editingCategories" size="small" border max-height="360">
        <el-table-column label="名称">
          <template #default="{ row }"><el-input v-model="row.name" size="small" /></template>
        </el-table-column>
        <el-table-column label="排序" width="100">
          <template #default="{ row }"><el-input-number v-model="row.sort" size="small" :min="0" :controls="false" /></template>
        </el-table-column>
        <el-table-column label="操作" width="80">
          <template #default="{ row }">
            <el-button size="small" type="danger" @click="deleteCategoryRow(row.id)">删除</el-button>
          </template>
        </el-table-column>
      </el-table>
      <template #footer>
        <el-button @click="categoryDialogVisible = false">取消</el-button>
        <el-button type="primary" @click="saveCategories">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.bookmark-page {
  height: 100%;
  display: flex;
  flex-direction: column;
}

.layout {
  display: flex;
  gap: 12px;
  flex: 1;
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
  font-size: 13px;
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
</style>
