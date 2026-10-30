/**
 * File System Access API 的最小环境声明（TypeScript `lib.dom` 未收录 picker 入口）。
 * ----------------------------------------------------------------------------
 * `FileSystemFileHandle` / `FileSystemWritableFileStream` 已在 lib.dom 中；
 * 这里只补 `window.showOpenFilePicker` / `window.showSaveFilePicker` 两个入口。
 * 运行环境是现代 Chromium（WebView2 / Chrome / Edge），无需兼容降级判定之外的形状。
 */

/** picker 的文件类型过滤项（与 Win32 过滤器串经能力层转换后使用） */
export interface YdFilePickerAcceptType {
  description: string;
  accept: Record<string, string[]>;
}

/** picker 通用选项 */
export interface YdFilePickerOptions {
  multiple?: boolean;
  types?: YdFilePickerAcceptType[];
  suggestedName?: string;
  excludeAcceptAllOption?: boolean;
}

declare global {
  interface Window {
    /** 打开文件选择器（Chromium 86+；Firefox / Safari 无此入口） */
    showOpenFilePicker?(options?: YdFilePickerOptions): Promise<FileSystemFileHandle[]>;
    /** 打开另存为选择器（Chromium 86+；Firefox / Safari 无此入口） */
    showSaveFilePicker?(options?: YdFilePickerOptions): Promise<FileSystemFileHandle>;
    /** 打开目录选择器（批量导出用；需 `mode: 'readwrite'` 才能写入） */
    showDirectoryPicker?(options?: { mode?: 'read' | 'readwrite' }): Promise<FileSystemDirectoryHandle>;
  }

  interface FileSystemDirectoryHandle {
    /** 取（或创建）目录下的子项句柄（仅 `readwrite` 模式下可创建） */
    getFileHandle(name: string, options?: { create?: boolean }): Promise<FileSystemFileHandle>;
  }
}

export {};
