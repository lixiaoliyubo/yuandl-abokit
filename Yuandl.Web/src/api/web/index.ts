/**
 * Web-First 能力层统一出口（方案 §6 第一批）
 * ----------------------------------------------------------------------------
 * 页面侧只从这里引：宿主可用时行为与 `hostApi` 完全一致，
 * 纯浏览器环境自动落到 File System Access / IndexedDB / navigator.clipboard。
 */
export * from '@/api/web/fs'
export * from '@/api/web/clipboard'
export * from '@/api/web/crypto'
export * from '@/api/web/barcode'
export * from '@/api/web/camera'
export { dataStore } from '@/api/web/store'
