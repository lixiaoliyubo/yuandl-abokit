namespace Yuandl.DevTools.Services.Cleanup;

/// <summary>
/// 清理命令类型枚举。
/// </summary>
/// <remarks>
/// 迁移自旧工程 <c>Yuandl.Entity/Enums/CleanupCommandType.cs</c>，取值顺序**保持不变**
/// （旧实现存在按枚举值比较的代码，改序会改变行为）。
/// </remarks>
public enum CleanupCommandType
{
    /// <summary>文件/文件夹缓存清理</summary>
    CleanupFileCache,

    /// <summary>清空回收站</summary>
    EmptyRecycleBin,

    /// <summary>删除系统还原点</summary>
    DeleteRestorePoints,

    /// <summary>关闭休眠（删除 hiberfil.sys）</summary>
    DisableHibernation,

    /// <summary>删除 Windows.old 目录</summary>
    DeleteWindowsOld,

    /// <summary>无效的软件卸载条目</summary>
    CleanInvalidUninstallEntries,

    /// <summary>无效的文件关联</summary>
    CleanInvalidFileAssociations,

    /// <summary>无效的 COM 组件</summary>
    CleanInvalidCOMEntries,

    /// <summary>无效的启动项</summary>
    CleanInvalidStartupEntries,

    /// <summary>无效的类注册</summary>
    CleanInvalidClassEntries,

    /// <summary>无效的共享DLL残留</summary>
    CleanInvalidSharedDlls,

    /// <summary>无效的应用程序路径</summary>
    CleanInvalidAppPaths,

    /// <summary>无效的MUI缓存</summary>
    CleanInvalidMuiCache,

    /// <summary>无效的帮助文件</summary>
    CleanInvalidHelpFiles,

    /// <summary>无效的字体注册</summary>
    CleanInvalidFonts,
}

/// <summary>
/// 清理状态枚举（旧 <c>CleanupStatus</c> 原样搬运，含末尾的 <c>InProgress</c>）。
/// </summary>
public enum CleanupStatus
{
    /// <summary>准备中</summary>
    Preparing,

    /// <summary>扫描中</summary>
    Scanning,

    /// <summary>创建备份中</summary>
    CreatingBackup,

    /// <summary>备份已创建</summary>
    BackupCreated,

    /// <summary>备份失败</summary>
    BackupFailed,

    /// <summary>清理中</summary>
    Cleaning,

    /// <summary>清理完成</summary>
    Completed,

    /// <summary>清理失败</summary>
    Failed,

    /// <summary>已取消</summary>
    Cancelled,

    /// <summary>进行中</summary>
    InProgress,
}

/// <summary>扫描结果项类型 - 区分文件和注册表项。</summary>
public enum ItemType
{
    /// <summary>文件类型</summary>
    File,

    /// <summary>注册表类型</summary>
    Registry,
}

/// <summary>文件系统项类型 - 区分文件和文件夹。</summary>
public enum FileSystemItemType
{
    /// <summary>文件类型</summary>
    File,

    /// <summary>文件夹类型</summary>
    Folder,

    /// <summary>注册表类型</summary>
    Registry,
}

/// <summary>
/// 扫描结果明细项。
/// </summary>
/// <remarks>迁移自旧 <c>Yuandl.Entity/ExtModels/ScanResultDetailItem.cs</c>。</remarks>
public sealed class ScanResultDetailItem
{
    /// <summary>项目名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>完整路径</summary>
    public string FullPath { get; set; } = string.Empty;

    /// <summary>大小（字节）</summary>
    public long Size { get; set; }

    /// <summary>是否选中</summary>
    public bool IsSelected { get; set; }

    /// <summary>项目类型</summary>
    public ItemType ItemType { get; set; }

    /// <summary>文件类型</summary>
    public FileSystemItemType FileType { get; set; }

    /// <summary>文件扩展名</summary>
    public string Extension { get; set; } = string.Empty;
}

/// <summary>
/// 清理命令数据模型（一个"清理类别"）。
/// </summary>
/// <remarks>
/// 迁移自旧 <c>Yuandl.Entity/ExtModels/CleanupCommand.cs</c>。
/// **差异**：旧版继承 <c>ObservableObject</c>（供 WPF 绑定），新架构下绑定由 Vue 承担，
/// 故改为普通类并去掉 <c>Files</c>（旧服务只做 <c>Clear()</c>，从不填充）。
/// </remarks>
public sealed class CleanupCommand
{
    /// <summary>分组名称</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>命令描述</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>执行的命令或注册表路径数组</summary>
    public string[] Command { get; set; } = Array.Empty<string>();

    /// <summary>是否选中（默认 true，与旧版字段初始值一致）</summary>
    public bool IsSelected { get; set; } = true;

    /// <summary>清理命令类型</summary>
    public CleanupCommandType Type { get; set; }

    /// <summary>项目类型</summary>
    public ItemType ItemType { get; set; }

    /// <summary>可清理大小（字节）</summary>
    public long Size { get; set; }

    /// <summary>清理目标路径（特殊清理项使用）</summary>
    public string[] Paths { get; set; } = Array.Empty<string>();

    /// <summary>扫描结果明细</summary>
    public List<ScanResultDetailItem> Details { get; set; } = new();

    /// <summary>
    /// 内部扫描规则载体（文件清理服务用于延迟展开，UI 不绑定）。
    /// </summary>
    public object? Tag { get; set; }
}

/// <summary>清理进度信息。</summary>
public sealed class CleanupProgress
{
    /// <summary>当前状态</summary>
    public CleanupStatus Status { get; set; }

    /// <summary>进度消息</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>当前处理项</summary>
    public CleanupCommand? CurrentItem { get; set; }

    /// <summary>当前处理项索引</summary>
    public int CommandIndex { get; set; }

    /// <summary>总项数</summary>
    public int TotalItems { get; set; }

    /// <summary>进度百分比（0-100）</summary>
    public int Percentage => TotalItems > 0 ? (int)((double)CommandIndex / TotalItems * 100) : 0;
}

/// <summary>清理摘要信息。</summary>
public sealed class CleanupSummary
{
    /// <summary>总项目数</summary>
    public int TotalItems { get; set; }

    /// <summary>总大小</summary>
    public long TotalSize { get; set; }

    /// <summary>成功清理的项目数</summary>
    public int SuccessItems { get; set; }

    /// <summary>清理失败的项目数</summary>
    public int FailedItems { get; set; }

    /// <summary>取消的项目数</summary>
    public int CancelledItems { get; set; }
}
