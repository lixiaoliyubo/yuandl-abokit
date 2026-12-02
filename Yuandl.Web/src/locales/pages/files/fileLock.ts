/**
 * fileLock 页的词条（中文 / English 成对）。
 * `PageMessages<typeof zh>` 在编译期保证 en 与 zh 同构。
 */
import type { PageMessages } from '../../catalog-types/types'

const zh = {
  title: '文件占用解锁',
  subtitle: '用 Restart Manager 定位占用文件的进程；确认后可结束进程解锁',
  pickFile: '选择文件',
  inputPlaceholder: '或粘贴文件完整路径（如被锁定的日志 / dll）',
  query: '查询占用',
  querying: '查询中…',
  colPid: 'PID',
  colName: '进程名',
  colType: '类型',
  colRestartable: '可安全重启',
  typeConsole: '控制台',
  typeWindows: '窗口程序',
  typeService: '服务',
  typeExplorer: '资源管理器',
  typeOther: '其它',
  yes: '是',
  no: '否',
  killSelected: '结束选中进程',
  killOne: '结束进程',
  killConfirm: '结束 {count} 个占用进程？未保存的数据可能丢失。',
  killTitle: '结束确认',
  unlocked: '文件已解锁',
  stillLocked: '仍有 {count} 个进程占用',
  noLocker: '没有进程占用该文件',
  empty: '选择或输入文件路径开始查询',
  killFailed: '结束失败：{pid} {msg}',
  selectedLabel: '已选 {count} 个',
}

const en: PageMessages<typeof zh> = {
  title: 'File Lock Unlocker',
  subtitle: 'Find processes locking a file via Restart Manager; kill them to unlock',
  pickFile: 'Pick File',
  inputPlaceholder: 'or paste a full file path (locked log / dll)',
  query: 'Find Lockers',
  querying: 'Querying…',
  colPid: 'PID',
  colName: 'Process',
  colType: 'Type',
  colRestartable: 'Restartable',
  typeConsole: 'Console',
  typeWindows: 'Windowed app',
  typeService: 'Service',
  typeExplorer: 'Explorer',
  typeOther: 'Other',
  yes: 'Yes',
  no: 'No',
  killSelected: 'Kill Selected',
  killOne: 'Kill',
  killConfirm: 'Kill {count} locking process(es)? Unsaved data may be lost.',
  killTitle: 'Confirm kill',
  unlocked: 'File unlocked',
  stillLocked: '{count} process(es) still locking',
  noLocker: 'No process is locking this file',
  empty: 'Pick or enter a file path to query',
  killFailed: 'Kill failed: {pid} {msg}',
  selectedLabel: '{count} selected',
}

export default { zh, en }
