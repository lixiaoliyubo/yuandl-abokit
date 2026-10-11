/**
 * 书签管理 —— 数据模型 + 树构建 + 浏览器书签导入
 * ----------------------------------------------------------------------------
 * 迁移自旧工程 `BookmarkPageViewModel` + `BookmarkInfo`/`BookmarkCategoryInfo`。
 * 持久化用 localStorage 替代 SqlSugar；导入转录旧版 `ImportBookmarksFromJson`/`ProcessBookmarkFolder`。
 */

export interface BookmarkCategory {
  id: number
  name: string
  sort: number
  parentId: number
  createTime: string
}

export interface BookmarkItem {
  id: number
  name: string
  url: string
  categoryId: number
  sort: number
  remark: string
}

export interface CategoryNode extends BookmarkCategory {
  children: CategoryNode[]
}

/** 平铺分类 → 树（父 id=0 为根，对齐旧版 ToTreeAsync(ParentId, 0)） */
export function buildTree(categories: BookmarkCategory[]): CategoryNode[] {
  const map = new Map<number, CategoryNode>()
  for (const c of categories) {
    map.set(c.id, { ...c, children: [] })
  }
  const roots: CategoryNode[] = []
  for (const c of categories) {
    const node = map.get(c.id)!
    const parent = c.parentId !== 0 ? map.get(c.parentId) : undefined
    if (parent) {
      parent.children.push(node)
    } else {
      roots.push(node)
    }
  }
  return roots
}

/** 递归删除分类及其子分类（转录旧版 DeleteChildCategory） */
export function deleteCategoryRecursive(categories: BookmarkCategory[], id: number): BookmarkCategory[] {
  const childIds = categories.filter((c) => c.parentId === id).map((c) => c.id)
  let result = categories.filter((c) => c.id !== id)
  for (const childId of childIds) {
    result = deleteCategoryRecursive(result, childId)
  }
  return result
}

export interface ImportCounters {
  categoryCount: number
  bookmarkCount: number
}

/**
 * 待新增的分类（尚未落库，`key` 为负数临时标识，供书签与子分类引用）。
 */
export interface PlannedCategory {
  /** 临时标识（-1、-2…）；落库后由调用方建立 key → 真实自增 id 的映射 */
  key: number
  name: string
  sort: number
  /** 父分类：> 0 为已有分类 id，< 0 为另一个待新增分类的 key，0 为顶级 */
  parentRef: number
}

/** 待新增的书签。 */
export interface PlannedBookmark {
  name: string
  url: string
  sort: number
  remark: string
  /** 分类引用：> 0 为已有分类 id，< 0 为待新增分类的 key，0 表示未匹配到分类 */
  categoryRef: number
}

export interface ImportPlan {
  categories: PlannedCategory[]
  bookmarks: PlannedBookmark[]
  counters: ImportCounters
}

/**
 * 解析 Chrome/Edge 书签 JSON（`roots.bookmark_bar`），产出**待落库的新增行**。
 * 转录旧版 `ProcessBookmarkFolder` 的语义，只把「算 id」换成「先算引用」：
 *
 * - 分类按「名称全局去重」、书签按「URL 去重」；
 * - **去重命中时 categoryRef 回退 0**（旧版 `categoryId` 保持初值 0 —— 是旧实现的怪癖，照留）；
 * - `sort` 取「已有数量 + 已计划数量 + 1」（旧版是 `集合.Count + 1`，随着 push 递增）。
 *
 * 改造原因（README §6.47）：数据不再落 `localStorage`，而是落远程库，
 * 自增主键由数据库分配，前端不能自己造 id。
 *
 * @param json 浏览器书签文件内容。
 * @param existingCategories 库里已有的分类。
 * @param existingBookmarks 库里已有的书签。
 */
export function planBookmarkImport(
  json: string,
  existingCategories: BookmarkCategory[],
  existingBookmarks: BookmarkItem[],
): ImportPlan {
  let doc: { roots?: { bookmark_bar?: unknown } }
  try {
    doc = JSON.parse(json) as { roots?: { bookmark_bar?: unknown } }
  } catch {
    throw new Error('书签文件不是合法 JSON')
  }
  const bookmarkBar = doc.roots?.bookmark_bar
  if (!bookmarkBar) {
    throw new Error('未找到 bookmark_bar 节点')
  }

  const plannedCategories: PlannedCategory[] = []
  const plannedBookmarks: PlannedBookmark[] = []
  const knownNames = new Set(existingCategories.map((c) => c.name))
  const knownUrls = new Set(existingBookmarks.map((b) => b.url))
  const counters: ImportCounters = { categoryCount: 0, bookmarkCount: 0 }

  let nextKey = -1

  const processFolder = (folder: Record<string, unknown>, parentRef: number): number => {
    const children = Array.isArray(folder.children) ? (folder.children as Record<string, unknown>[]) : undefined
    if (!children) return 0

    const folderName = typeof folder.name === 'string' ? folder.name : ''
    let categoryRef = 0
    if (folder.type === 'folder' && folderName.length > 0) {
      if (!knownNames.has(folderName)) {
        const key = nextKey--
        plannedCategories.push({
          key,
          name: folderName,
          sort: existingCategories.length + plannedCategories.length + 1,
          parentRef,
        })
        knownNames.add(folderName)
        categoryRef = key
        counters.categoryCount++
      }
    }

    for (const child of children) {
      const type = typeof child.type === 'string' ? child.type : ''
      if (type === 'url') {
        const url = typeof child.url === 'string' ? child.url : ''
        const name = typeof child.name === 'string' ? child.name : ''
        if (url && !knownUrls.has(url)) {
          plannedBookmarks.push({
            name,
            url,
            categoryRef,
            sort: existingBookmarks.length + plannedBookmarks.length + 1,
            remark: '',
          })
          knownUrls.add(url)
          counters.bookmarkCount++
        }
      } else if (type === 'folder') {
        processFolder(child, categoryRef)
      }
    }
    return categoryRef
  }

  processFolder(bookmarkBar as Record<string, unknown>, 0)
  return { categories: plannedCategories, bookmarks: plannedBookmarks, counters }
}
