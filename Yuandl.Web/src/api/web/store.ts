import { hostApi } from '@/api/host'
import { isHostAvailable } from '@/api/web/fs'
import type { AppTableName } from '@/types/host'

/**
 * 页面领域数据存储能力层（Web-First 方案 §6 第一批）
 * ----------------------------------------------------------------------------
 * 签名与 `hostApi.data.*` 完全一致：宿主可用直通宿主 SQLite（行为不变），
 * 否则落到浏览器 IndexedDB（库 `YuandlWebTools`，object store 名 = 表名，
 * 与宿主 `AppTableRegistry` 白名单逐字对齐，主键 `id` 自增）。
 *
 * 🔴 数据边界（方案 §5.3）：web 端从空库开始，不做宿主 SQLite → IndexedDB
 *    的应用内迁移 —— 桌面端永远优先宿主，IndexedDB 只在无宿主环境有数据。
 */

const DB_NAME = 'YuandlWebTools'

/**
 * 打开（或按需建 store）。
 *
 * 🔴 打开**不带版本号**：硬编码版本会在「第一张表建库后、后续表升版本」的
 *    第二次起全部撞 `VersionError`（现存版本 > 请求版本）。缺表统一走
 *    {@link openDbWithCreate} 升版本补建，且补建必须**串行** —— 并发升版本
 *    时后到的请求拿到的是旧版本号，同样炸 `VersionError`。
 */
function openDb(table: string): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const request = indexedDB.open(DB_NAME)

    request.onsuccess = () => {
      const db = request.result
      if (!db.objectStoreNames.contains(table)) {
        // 建库之后才第一次见到这张表：关掉、升版本补建
        db.close()
        void openDbWithCreate(table).then(resolve, reject)
        return
      }
      resolve(db)
    }

    request.onerror = () => reject(request.error ?? new Error(`IndexedDB 打开失败: ${table}`))
  })
}

/** 升版本补建缺失的 store（串行队列：并发缺表时按序升版本）。 */
let upgradeChain: Promise<unknown> = Promise.resolve()

/** 打开数据库并在缺表时升版本补建（经 {@link upgradeChain} 串行，避免并发升版本打架） */
function openDbWithCreate(table: string): Promise<IDBDatabase> {
  const run = (): Promise<IDBDatabase> =>
    new Promise((resolve, reject) => {
      const probe = indexedDB.open(DB_NAME)
      probe.onsuccess = () => {
        const next = probe.result.version + 1
        probe.result.close()
        const request = indexedDB.open(DB_NAME, next)
        request.onupgradeneeded = () => {
          if (!request.result.objectStoreNames.contains(table)) {
            request.result.createObjectStore(table, { keyPath: 'id', autoIncrement: true })
          }
        }
        request.onsuccess = () => resolve(request.result)
        request.onerror = () => reject(request.error ?? new Error(`IndexedDB 升级失败: ${table}`))
      }
      probe.onerror = () => reject(probe.error ?? new Error('IndexedDB 探测失败'))
    })
  const result = upgradeChain.then(run, run)
  upgradeChain = result.catch(() => undefined)
  return result
}

/** 在单个 store 上跑一段事务。 */
async function withStore<T>(
  table: string,
  mode: IDBTransactionMode,
  action: (store: IDBObjectStore) => IDBRequest<T> | void,
): Promise<T> {
  const db = await openDb(table)
  try {
    return await new Promise<T>((resolve, reject) => {
      const tx = db.transaction(table, mode)
      const store = tx.objectStore(table)
      const request = action(store)
      tx.oncomplete = () => {
        db.close()
        resolve(request ? (request.result as T) : (undefined as T))
      }
      tx.onerror = () => {
        db.close()
        reject(tx.error ?? new Error(`IndexedDB 事务失败: ${table}`))
      }
      tx.onabort = () => {
        db.close()
        reject(tx.error ?? new Error(`IndexedDB 事务中止: ${table}`))
      }
    })
  } catch (cause) {
    try { db.close() } catch { /* 已关闭 */ }
    throw cause
  }
}

/**
 * 领域数据存储（书签 / 颜色 / 提示词等页面级表）。
 *
 * 用法与 `hostApi.data` 逐一同名同签名 —— 页面侧只换 import。
 */
export const dataStore = {
  /** 取某张表全部行 */
  async list<T>(table: AppTableName | string): Promise<T[]> {
    if (isHostAvailable()) {
      return hostApi.data.list<T>(table)
    }
    return withStore<T[]>(table, 'readonly', (store) => store.getAll())
  },

  /** 插入一行（写入前剥掉 `id`，交给自增主键），返回新主键 */
  async insert<T extends object>(table: AppTableName | string, row: T): Promise<number> {
    if (isHostAvailable()) {
      return hostApi.data.insert(table, row)
    }
    const rest = { ...row } as Record<string, unknown>
    delete rest.id
    return withStore<IDBValidKey>(table, 'readwrite', (store) => store.add(rest)).then(Number)
  },

  /** 批量插入（导入场景），返回受影响行数 */
  async insertMany<T extends object>(table: AppTableName | string, rows: T[]): Promise<number> {
    if (rows.length === 0) return 0
    if (isHostAvailable()) {
      return hostApi.data.insertMany(table, rows)
    }
    let inserted = 0
    for (const row of rows) {
      await dataStore.insert(table, row)
      inserted += 1
    }
    return inserted
  },

  /** 更新一行（主键取自 `row.id`） */
  async update<T extends { id: number }>(table: AppTableName | string, row: T): Promise<number> {
    if (isHostAvailable()) {
      return hostApi.data.update(table, row)
    }
    await withStore(table, 'readwrite', (store) => store.put(row))
    return 1
  },

  /** 按主键删除一行 */
  async remove(table: AppTableName | string, id: number): Promise<number> {
    if (isHostAvailable()) {
      return hostApi.data.remove(table, id)
    }
    await withStore(table, 'readwrite', (store) => store.delete(id))
    return 1
  },

  /** 按主键批量删除 */
  async removeMany(table: AppTableName | string, ids: number[]): Promise<number> {
    if (ids.length === 0) return 0
    if (isHostAvailable()) {
      return hostApi.data.removeMany(table, ids)
    }
    let removed = 0
    for (const id of ids) {
      removed += await dataStore.remove(table, id)
    }
    return removed
  },
}
