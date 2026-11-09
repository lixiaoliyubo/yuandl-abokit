/**
 * ADB 工作台通用工具方法（仅供 utility/adb 下的子组件复用）。
 */

/**
 * 把字节数格式化成人类可读文本（B/KB/MB/GB/TB）。
 * @param bytes 字节数
 * @returns 形如 `12.34 MB` 的文本
 */
export function formatSize(bytes: number): string {
  const units = ["B", "KB", "MB", "GB", "TB"];
  let value = Number.isFinite(bytes) && bytes > 0 ? bytes : 0;
  let order = 0;
  // 逐级换算，直到落在合适单位
  while (value >= 1024 && order < units.length - 1) {
    value /= 1024;
    order += 1;
  }
  return `${value.toFixed(order === 0 ? 0 : 2)} ${units[order]}`;
}

/**
 * 拼接设备侧路径，自动处理分隔符（设备路径统一用 `/`）。
 * @param parent 父路径
 * @param name 子项名称
 * @returns 拼接后的路径
 */
export function joinDevicePath(parent: string, name: string): string {
  const base = parent.endsWith("/") ? parent.slice(0, -1) : parent;
  return `${base}/${name}`;
}

/**
 * 取设备侧路径的上一级；已在根目录时返回原路径。
 * @param path 当前路径
 * @returns 上一级路径
 */
export function parentDevicePath(path: string): string {
  if (!path || path === "/") return "/";
  const trimmed = path.endsWith("/") ? path.slice(0, -1) : path;
  const index = trimmed.lastIndexOf("/");
  return index <= 0 ? "/" : trimmed.slice(0, index);
}
