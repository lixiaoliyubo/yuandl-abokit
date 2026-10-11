import { HostCallError } from '@/api/bridge'

/**
 * 页面领域数据的表名常量与统一错误话术
 * ----------------------------------------------------------------------------
 * 背景（README §6.47 D2 决策）：书签 / 剪贴板历史 / 常用颜色 / 文件搜索过滤目录 /
 * 远程桌面连接这 5 个页面此前把数据放在浏览器 `localStorage`，现已改回**远程库**
 * （与旧工程同源）。宿主侧 `hostApi.data.*` 按**表名白名单**分发，故表名集中在这里
 * —— 与 C# 的 `AppTableRegistry.TableTypes` 逐字对应，改一处必须改另一处。
 *
 * 之所以不逐个表写一层封装：宿主侧已是泛型 CRUD，前端再用 `hostApi.data.list<DTO>(表名)`
 * 就够了；多一层只会多一份需要同步的样板（DRY）。
 */

/** 表名（须与宿主 `AppTableRegistry` 白名单逐字一致） */
export const APP_TABLES = {
  bookmark: 'Bookmark_Info',
  bookmarkCategory: 'BookmarkCategory_Info',
  clipboardHistory: 'ClipboardHistory_Info',
  color: 'Color_Info',
  checkedItem: 'CheckedItem',
  rdpConnection: 'RdpConnection_Info',
  rdpConnectionGroup: 'RdpConnectionGroup_Info',
  /** AI 助手会话（旧工程同表，远程库已有历史数据） */
  chatSession: 'ChatSession_Info',
  /** AI 助手消息（旧工程同表，远程库已有历史数据） */
  chatMessage: 'ChatMessage_Info',
  /** API 客户端资源树节点（工作区 / 集合 / 文件夹 / 全局配置行共用） */
  apiNode: 'RequestGroup_info',
  /** API 客户端请求 */
  apiRequest: 'Request_info',
  /**
   * 二维码/条形码历史（旧表复用；本次迁移做了最小 DDL：三列 `varchar→text` + 补 `BarcodeType` 列，
   * 见 `tools/migrate-barcode-ddl.py`）。
   *
   * ⚠️ 图片**不在**这张表里：`imgSource` 存的是本地仓库的相对路径，图在
   * `%LOCALAPPDATA%\Yuandl.DevTools\BarCode\`。
   */
  barCode: 'BarCode_Info',
  /**
   * 键鼠录制脚本（MouseKeyPage）。
   *
   * ⚠️ 表名 `Mock_Acttion` 有**两个 t** —— 这是旧工程建表时就带上的拼写，
   * 远端库里的实际表名如此，改它等于换表（老数据全部失联）。逐字照抄。
   */
  mockAction: 'Mock_Acttion',
  /**
   * 页面快捷键配置（MouseKeyPage 的"开始/停止快捷键"）。
   *
   * 旧工程是**通用**表：`PageType` + `ActionType` + `KeyType` 三元定位一条记录，
   * `Value` 存 `HotkeyCode` 的 JSON 串。本页只用到 `PageType='MouseKeyPage'`、`KeyType=Page`。
   */
  keyboardInfo: 'Keyboard_Info',
} as const

/**
 * 当前本地时间的「无时区」ISO 串（`YYYY-MM-DDTHH:mm:ss`）。
 *
 * 🔴 不要用 `new Date().toISOString()` 给 `NOT NULL datetime` 列赋值：那是 **UTC**，
 * 落库后比本地时钟早 8 小时（时区偏移），页面直接显示 `createTime` 就会差 8 小时。
 * 旧工程用的是 `DateTime.Now`（本地挂钟、Kind=Unspecified），此函数与之同口径。
 */
export function nowLocalIso(): string {
  const d = new Date()
  const p = (n: number): string => String(n).padStart(2, '0')
  return (
    `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}` +
    `T${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`
  )
}

/**
 * 把宿主调用异常转成给用户看的话术。
 *
 * 宿主把「数据库未配置」「表名未登记」当成**业务失败**回 `code`
 * （不抛异常），这里把 code 翻成人话；其余情况带上原始 message。
 *
 * @param cause 捕获到的异常。
 * @param action 动作名（如「加载书签」），用于拼「XX失败：…」。
 */
export function describeDataError(cause: unknown, action: string): string {
  if (cause instanceof HostCallError) {
    switch (cause.code) {
      case 'DbNotConfigured':
        return `数据库未配置 —— ${cause.message}`
      case 'UnknownTable':
        return `数据表未登记 —— ${cause.message}`
      case 'DataError':
        return `${action}失败：${cause.message}`
      default:
        return `${action}失败：${cause.message}`
    }
  }

  return `${action}失败：${cause instanceof Error ? cause.message : String(cause)}`
}
