/**
 * 书签管理 —— 数据模型 + 树构建 + 浏览器书签导入
 * 书签数据模型 + 树构建 + 浏览器书签导入；持久化用 localStorage。
 */

export interface BookmarkCategory {
  /** 分类主键，由远程库自增分配 */
  id: number
  /** 分类名称；导入时作为全局去重依据 */
  name: string
  /** 同级排序号，从 1 起递增 */
  sort: number
  /** 父分类 id；0 表示顶级分类 */
  parentId: number
  /** 创建时间（`YYYY-MM-DD HH:mm:ss` 文本，由后端写入） */
  createTime: string
}

export interface BookmarkItem {
  /** 书签主键，由远程库自增分配 */
  id: number
  /** 书签标题（浏览器书签里的 `name`） */
  name: string
  /** 目标地址；导入时作为去重依据 */
  url: string
  /** 所属分类 id；0 表示未归入任何分类 */
  categoryId: number
  /** 同分类内排序号，从 1 起递增 */
  sort: number
  /** 备注文本，导入时为空串 */
  remark: string
}

export interface CategoryNode extends BookmarkCategory {
  /** 子分类（已按 parentId 挂好，递归结构） */
  children: CategoryNode[]
}

/** 平铺分类 → 树（父 id=0 为根） */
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

/** 递归删除分类及其子分类 */
export function deleteCategoryRecursive(categories: BookmarkCategory[], id: number): BookmarkCategory[] {
  const childIds = categories.filter((c) => c.parentId === id).map((c) => c.id)
  let result = categories.filter((c) => c.id !== id)
  for (const childId of childIds) {
    result = deleteCategoryRecursive(result, childId)
  }
  return result
}

export interface ImportCounters {
  /** 待新增的分类数量（去重后） */
  categoryCount: number
  /** 待新增的书签数量（按 URL 去重后） */
  bookmarkCount: number
}

/**
 * 待新增的分类（尚未落库，`key` 为负数临时标识，供书签与子分类引用）。
 */
export interface PlannedCategory {
  /** 临时标识（-1、-2…）；落库后由调用方建立 key → 真实自增 id 的映射 */
  key: number
  /** 分类名称；导入时按名称全局去重 */
  name: string
  /** 排序号，取「已有分类数 + 已计划分类数 + 1」 */
  sort: number
  /** 父分类：> 0 为已有分类 id，< 0 为另一个待新增分类的 key，0 为顶级 */
  parentRef: number
}

/** 待新增的书签。 */
export interface PlannedBookmark {
  /** 书签标题（浏览器书签里的 `name`） */
  name: string
  /** 目标地址；导入时按 URL 去重 */
  url: string
  /** 排序号，取「已有书签数 + 已计划书签数 + 1」 */
  sort: number
  /** 备注；导入产生的新行统一为空串 */
  remark: string
  /** 分类引用：> 0 为已有分类 id，< 0 为待新增分类的 key，0 表示未匹配到分类 */
  categoryRef: number
}

export interface ImportPlan {
  /** 待新增的分类（`key` 为负数临时标识） */
  categories: PlannedCategory[]
  /** 待新增的书签（`categoryRef` 指向分类引用） */
  bookmarks: PlannedBookmark[]
  /** 本次新增的条目计数，供界面提示 */
  counters: ImportCounters
}

/**
 * 解析 Chrome/Edge 书签 JSON（`roots.bookmark_bar`），产出**待落库的新增行**。
 * 语义要点：
 *
 * - 分类按「名称全局去重」、书签按「URL 去重」；
 * - **去重命中时 categoryRef 回退 0**（`categoryId` 保持初值 0 的既有怪癖，照留）；
 * - `sort` 取「已有数量 + 已计划数量 + 1」（随 push 递增）。
 *
 * 原因：数据落远程库，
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

  /** 返回进程文件夹。 */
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
