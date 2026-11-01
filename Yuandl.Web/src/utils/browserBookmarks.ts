/**
 * 浏览器书签读取（多浏览器统一层）
 * 支持 6 类基于 Chromium 内核的浏览器（Edge / Chrome / Brave / Vivaldi / Opera /
 * 360 极速 / QQ 浏览器），它们的 `Bookmarks` 文件格式完全一致（同一份 JSON 结构），
 * 差别只在**安装目录**与**配置文件目录名**。
 *
 * 🔴 为什么单独抽一层：原「浏览器书签浏览」页与「书签管理」的导入逻辑各自
 *    硬编码了 `Microsoft\Edge` / `Google\Chrome` 两条路径，加一种浏览器要改两处，
 *    且错误提示也各写一遍。这里把「浏览器 → 路径候选」收敛为数据表，
 *    新增浏览器只加一条 {@link BROWSER_PROFILES} 即可。
 *
 * Firefox 走 `places.sqlite`（SQLite），WebView2 侧无法直接解析，
 * 故不在此列 —— 见页面上的提示文案。
 */

import { hostApi } from '@/api/host'
import { formatDateTimeFull } from '@/utils/dateTime'

/** 一种浏览器 */
export interface BrowserProfile {
  /** 浏览器代号（`edge` / `chrome` …），与 {@link browserLabel} 的入参一致 */
  id: string
  /** 界面上展示的浏览器名称 */
  label: string
  /**
   * `%LOCALAPPDATA%` 下的相对路径候选（有的浏览器可能装在 Roaming，
   * 所以按顺序尝试，第一个存在的生效）。
   */
  localPaths: string[]
  /** 除 `Default` / `Profile N` 之外还要识别的特殊用户目录名 */
  extraProfiles?: string[]
}

/** 浏览器清单 —— 顺序即界面下拉顺序，常用在前 */
export const BROWSER_PROFILES: BrowserProfile[] = [
  {
    id: 'edge',
    label: 'Microsoft Edge',
    localPaths: ['Microsoft\\Edge\\User Data'],
  },
  {
    id: 'chrome',
    label: 'Google Chrome',
    localPaths: ['Google\\Chrome\\User Data'],
  },
  {
    id: 'brave',
    label: 'Brave',
    localPaths: ['BraveSoftware\\Brave-Browser\\User Data'],
  },
  {
    id: 'vivaldi',
    label: 'Vivaldi',
    localPaths: ['Vivaldi\\User Data'],
  },
  {
    id: 'opera',
    label: 'Opera',
    // Opera 的 profile 目录不是 Default/Profile N，而是直接放在 User Data 下
    localPaths: ['Opera Software\\Opera Stable', 'Opera Software\\Opera GX Stable'],
    extraProfiles: ['.'],
  },
  {
    id: '360se',
    label: '360 极速浏览器',
    localPaths: ['360Chrome\\Chrome\\User Data', '360ChromeX\\Chrome\\User Data'],
  },
  {
    id: 'qqbrowser',
    label: 'QQ 浏览器',
    localPaths: ['Tencent\\QQBrowser\\User Data'],
  },
]

/** 原始书签文件节点（Chromium 格式） */
export interface RawBookmarkNode {
  /** 节点类型：书签项或文件夹 */
  type: 'url' | 'folder'
  /** 书签名或文件夹名（原样保留浏览器里的显示文本） */
  name: string
  /** 书签地址；`type` 为 `folder` 时不存在 */
  url?: string
  /** 添加时间（Chrome 微秒时间戳，自 1601-01-01 起） */
  date_added?: string
  /** 子节点；`type` 为 `url` 时不存在 */
  children?: RawBookmarkNode[]
}

/** 扁平化后的一条书签 */
export interface FlatBookmark {
  /** 完整路径（`/书签栏/前端/Vue`） */
  path: string
  /** 书签标题 */
  name: string
  /** 书签地址 */
  url: string
  /** 添加时间（已格式化；解析不出为空串） */
  added: string
  /** 所属文件夹路径 */
  folder: string
}

/** Chromium 书签树（`roots` 下的三个根） */
export interface BookmarkFile {
  /** 根节点集合，键为 `bookmark_bar` / `other` / `synced`，缺键表示该根为空 */
  roots?: Record<string, RawBookmarkNode>
}

/** 读取结果 */
export interface BrowserBookmarkResult {
  /** 浏览器显示名，用于页面标题 */
  browserLabel: string
  /** 读取的配置目录名（Opera 这类为「默认」） */
  profile: string
  /** 实际读到的文件路径（便于用户核对） */
  filePath: string
  /** 展开后的全部书签 */
  items: FlatBookmark[]
  /** 按根分组的树（书签栏 / 其它 / 移动端） */
  tree: BrowserTree[]
}

/** 书签树节点（视图用） */
export interface BrowserTree {
  /** 节点显示名（根节点为「书签栏」等，其余为文件夹名） */
  label: string
  /** 从根开始的完整路径，作为树节点的唯一键 */
  path: string
  /** 子节点；书签项无此字段 */
  children?: BrowserTree[]
  /** 直接子节点数量，仅文件夹有 */
  count?: number
}/** Chrome 时间戳：微秒（自 1601-01-01 起） */
export function chromeTimeToLocal(value?: string): string {
  if (!value) {
    return ''
  }
  const n = Number(value)
  if (!Number.isFinite(n) || n <= 0) {
    return ''
  }
  const ms = n / 1000 - 11_644_473_600_000
  // 🔴 toLocaleString('zh-CN') 出斜杠格式（2026/10/30…），与全站 yyyy-MM-dd HH:mm:ss 不一致
  return formatDateTimeFull(new Date(ms))
}

/** 递归展开一棵树，同时产出树节点与扁平列表 */
function walk(node: RawBookmarkNode, base: string, out: FlatBookmark[]): BrowserTree {
  const here = `${base}/${node.name}`
  if (node.type === 'url') {
    out.push({
      path: here,
      name: node.name,
      url: node.url ?? '',
      added: chromeTimeToLocal(node.date_added),
      folder: base || '(根)',
    })
    return { label: node.name, path: here }
  }
  const children = (node.children ?? []).map((child) => walk(child, here, out))
  return { label: node.name, path: here, children, count: children.length }
}

const ROOT_LABELS: Record<string, string> = {
  bookmark_bar: '书签栏',
  other: '其它书签',
  synced: '移动端书签',
}

/** 把原始 JSON 归一化为视图可用的结构 */
export function normalizeBookmarks(
  json: BookmarkFile,
  browserLabel: string,
  profile: string,
  filePath: string,
): BrowserBookmarkResult {
  const items: FlatBookmark[] = []
  const tree: BrowserTree[] = []
  for (const key of ['bookmark_bar', 'other', 'synced']) {
    const node = json.roots?.[key]
    if (!node) {
      continue
    }
    tree.push(walk({ ...node, name: ROOT_LABELS[key] ?? key }, '', items))
  }
  return { browserLabel, profile, filePath, items, tree }
}

const PROFILE_DIR_RE = /^(Default|Profile \d+|Guest Profile)$/

/**
 * 列出某浏览器可用的用户配置目录。
 *
 * 目录不可读（浏览器没装 / 权限不足）时返回空数组 —— 调用方据此给出
 * 「可能未安装」的友好提示，而不是把 ENOENT 原文抛给用户。
 */
export async function listBrowserProfiles(browser: BrowserProfile): Promise<{ userData: string; profiles: string[] } | null> {
  for (const rel of browser.localPaths) {
    const local = await hostApi.file.getSpecialFolder('localappdata')
    const userData = `${local.path}\\${rel}`
    try {
      const list = await hostApi.file.list(userData)
      const dirs = list.entries.filter((e) => e.isDirectory).map((e) => e.name)
      if (browser.extraProfiles?.includes('.')) {
        // Opera 这类：profile 就是 User Data 本身
        return { userData, profiles: ['.'] }
      }
      const profiles = dirs.filter((n) => PROFILE_DIR_RE.test(n))
      if (profiles.length > 0) {
        return { userData, profiles }
      }
      // 目录在但没有标准 profile 名：仍然返回，让读取阶段给出准确报错
      return { userData, profiles: dirs.length > 0 ? dirs.slice(0, 8) : ['Default'] }
    } catch {
      // 换下一个候选路径
    }
  }
  return null
}

/** 读取某浏览器某 profile 的书签 */
export async function readBrowserBookmarks(browser: BrowserProfile, userData: string, profile: string): Promise<BrowserBookmarkResult> {
  const filePath = profile === '.' ? `${userData}\\Bookmarks` : `${userData}\\${profile}\\Bookmarks`
  const r = await hostApi.file.readText(filePath)
  let json: BookmarkFile
  try {
    json = JSON.parse(r.text) as BookmarkFile
  } catch {
    throw new Error('书签文件不是合法 JSON（可能正被浏览器写入，稍后重试）')
  }
  if (!json.roots) {
    throw new Error('书签文件结构异常（缺少 roots 节点）')
  }
  return normalizeBookmarks(json, browser.label, profile === '.' ? '默认' : profile, filePath)
}

/** 取某浏览器的显示名 */
export function browserLabel(id: string): string {
  return BROWSER_PROFILES.find((b) => b.id === id)?.label ?? id
}
