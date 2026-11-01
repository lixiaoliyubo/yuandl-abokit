// 【模块】Yuandl.Services/Cleanup/CleanupModels.cs
// 【前端入口】经宿主桥接 NativeBridge.Cleanup 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Cleanup;

/// <summary>
/// 清理命令类型枚举。
/// </summary>
/// <remarks>
/// 取值顺序不可改动（存在按枚举值比较的代码，改序会改变行为）。
/// </remarks>
public enum CleanupCommandType
{
    /// <summary>
    /// 文件/文件夹缓存清理
    /// </summary>
    CleanupFileCache,

    /// <summary>
    /// 清空回收站
    /// </summary>
    EmptyRecycleBin,

    /// <summary>
    /// 删除系统还原点
    /// </summary>
    DeleteRestorePoints,

    /// <summary>
    /// 关闭休眠（删除 hiberfil.sys）
    /// </summary>
    DisableHibernation,

    /// <summary>
    /// 删除 Windows.old 目录
    /// </summary>
    DeleteWindowsOld,

    /// <summary>
    /// 无效的软件卸载条目
    /// </summary>
    CleanInvalidUninstallEntries,

    /// <summary>
    /// 无效的文件关联
    /// </summary>
    CleanInvalidFileAssociations,

    /// <summary>
    /// 无效的 COM 组件
    /// </summary>
    CleanInvalidCOMEntries,

    /// <summary>
    /// 无效的启动项
    /// </summary>
    CleanInvalidStartupEntries,

    /// <summary>
    /// 无效的类注册
    /// </summary>
    CleanInvalidClassEntries,

    /// <summary>
    /// 无效的共享DLL残留
    /// </summary>
    CleanInvalidSharedDlls,

    /// <summary>
    /// 无效的应用程序路径
    /// </summary>
    CleanInvalidAppPaths,

    /// <summary>
    /// 无效的MUI缓存
    /// </summary>
    CleanInvalidMuiCache,

    /// <summary>
    /// 无效的帮助文件
    /// </summary>
    CleanInvalidHelpFiles,

    /// <summary>
    /// 无效的字体注册
    /// </summary>
    CleanInvalidFonts,
}

/// <summary>
/// 清理状态枚举。
/// </summary>
public enum CleanupStatus
{
    /// <summary>
    /// 准备中
    /// </summary>
    Preparing,

    /// <summary>
    /// 扫描中
    /// </summary>
    Scanning,

    /// <summary>
    /// 创建备份中
    /// </summary>
    CreatingBackup,

    /// <summary>
    /// 备份已创建
    /// </summary>
    BackupCreated,

    /// <summary>
    /// 备份失败
    /// </summary>
    BackupFailed,

    /// <summary>
    /// 清理中
    /// </summary>
    Cleaning,

    /// <summary>
    /// 清理完成
    /// </summary>
    Completed,

    /// <summary>
    /// 部分完成（有成功也有失败，失败项仍留在列表里）
    /// </summary>
    PartiallyCompleted,

    /// <summary>
    /// 清理失败
    /// </summary>
    Failed,

    /// <summary>
    /// 已取消
    /// </summary>
    Cancelled,

    /// <summary>
    /// 进行中
    /// </summary>
    InProgress,
}

/// <summary>
/// 扫描结果项类型 - 区分文件和注册表项。
/// </summary>
public enum ItemType
{
    /// <summary>
    /// 文件类型
    /// </summary>
    File,

    /// <summary>
    /// 注册表类型
    /// </summary>
    Registry,
}

/// <summary>
/// 文件系统项类型 - 区分文件和文件夹。
/// </summary>
public enum FileSystemItemType
{
    /// <summary>
    /// 文件类型
    /// </summary>
    File,

    /// <summary>
    /// 文件夹类型
    /// </summary>
    Folder,

    /// <summary>
    /// 注册表类型
    /// </summary>
    Registry,
}

/// <summary>
/// 扫描结果明细项。
/// </summary>
public sealed class ScanResultDetailItem
{
    /// <summary>
    /// 项目名称（🔴 宿主不产生界面文案：特殊项用 <see cref="NameKey"/>，其余为真实文件名/注册表路径）
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 项目名称的词条键（特殊清理项如回收站/系统还原点使用；有它时前端优先渲染词条）
    /// </summary>
    public string? NameKey { get; set; }

    /// <summary>
    /// 完整路径
    /// </summary>
    public string FullPath { get; set; } = string.Empty;

    /// <summary>
    /// 大小（字节）
    /// </summary>
    public long Size { get; set; }

    /// <summary>
    /// 是否选中
    /// </summary>
    public bool IsSelected { get; set; }

    /// <summary>
    /// 项目类型
    /// </summary>
    public ItemType ItemType { get; set; }

    /// <summary>
    /// 文件类型
    /// </summary>
    public FileSystemItemType FileType { get; set; }

    /// <summary>
    /// 文件扩展名
    /// </summary>
    public string Extension { get; set; } = string.Empty;
}

/// <summary>
/// 清理命令数据模型（一个"清理类别"）。
/// </summary>
public sealed class CleanupCommand
{
    /// <summary>
    /// 稳定标识（英文 camelCase，前端按它查词条；不可随意改名）
    /// </summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// 分组标识（browser/dev/app/report/cache/misc/registry）
    /// </summary>
    public string Group { get; set; } = string.Empty;

    /// <summary>
    /// 执行的命令或注册表路径数组
    /// </summary>
    public string[] Command { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 是否选中（默认 true）
    /// </summary>
    public bool IsSelected { get; set; } = true;

    /// <summary>
    /// 清理命令类型
    /// </summary>
    public CleanupCommandType Type { get; set; }

    /// <summary>
    /// 项目类型
    /// </summary>
    public ItemType ItemType { get; set; }

    /// <summary>
    /// 可清理大小（字节）
    /// </summary>
    public long Size { get; set; }

    /// <summary>
    /// 清理目标路径（特殊清理项使用）
    /// </summary>
    public string[] Paths { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 扫描结果明细
    /// </summary>
    public List<ScanResultDetailItem> Details { get; set; } = new();

    /// <summary>
    /// 内部扫描规则载体（文件清理服务用于延迟展开，UI 不绑定）。
    /// </summary>
    public object? Tag { get; set; }
}

/// <summary>
/// 清理进度信息。
/// </summary>
public sealed class CleanupProgress
{
    /// <summary>
    /// 当前状态
    /// </summary>
    public CleanupStatus Status { get; set; }

    /// <summary>
    /// 兜底文案（🔴 宿主不再产生界面文案，保持空串；界面由前端词条渲染）
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// 日志词条完整路径（如 <c>pages.junkCleaner.log.scanStart</c>）
    /// </summary>
    public string MessageKey { get; set; } = string.Empty;

    /// <summary>
    /// 模板的原始细节（如异常信息 ex.Message），前端原样填入 {detail}
    /// </summary>
    public string Detail { get; set; } = string.Empty;

    /// <summary>
    /// 日志模板用的字节数（前端自己格式化）。
    /// 🔴 不能直接取 CurrentItem.Size：清理完成后它已被更新为剩余体积，
    ///    这里由调用点显式给出「扫描总量 / 本次释放量」。
    /// </summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// 当前处理项
    /// </summary>
    public CleanupCommand? CurrentItem { get; set; }

    /// <summary>
    /// 当前处理项索引
    /// </summary>
    public int CommandIndex { get; set; }

    /// <summary>
    /// 总项数
    /// </summary>
    public int TotalItems { get; set; }

    /// <summary>
    /// 进度百分比（0-100）
    /// </summary>
    public int Percentage => TotalItems > 0 ? (int)((double)CommandIndex / TotalItems * 100) : 0;

    /// <summary>
    /// 本次实际删除成功的明细数量
    /// </summary>
    public int DeletedCount { get; set; }

    /// <summary>
    /// 本次删除失败的明细数量（失败项仍留在列表里，由前端标红）
    /// </summary>
    public int FailedCount { get; set; }

    /// <summary>
    /// 本次实际释放的字节数（只累加成功项，失败项不计入）
    /// </summary>
    public long FreedBytes { get; set; }

    /// <summary>
    /// 失败明细（路径 + 原因），前端在结果表里标红并展示原因
    /// </summary>
    public List<CleanupFailure> Failures { get; set; } = new();

    /// <summary>
    /// 注册表清理的备份目录（清理前导出的 .reg 所在目录）；文件清理为空。
    /// </summary>
    /// <remarks>
    /// 界面据此提供「打开备份目录」入口 —— 注册表删除不可撤销，有 .reg 才能还原。
    /// </remarks>
    public string BackupPath { get; set; } = string.Empty;
}

/// <summary>
/// 清理摘要信息。
/// </summary>
public sealed class CleanupSummary
{
    /// <summary>
    /// 总项目数
    /// </summary>
    public int TotalItems { get; set; }

    /// <summary>
    /// 总大小
    /// </summary>
    public long TotalSize { get; set; }

    /// <summary>
    /// 成功清理的项目数
    /// </summary>
    public int SuccessItems { get; set; }

    /// <summary>
    /// 清理失败的项目数
    /// </summary>
    public int FailedItems { get; set; }

    /// <summary>
    /// 取消的项目数
    /// </summary>
    public int CancelledItems { get; set; }
}

/// <summary>
/// 单条删除失败的明细。
/// </summary>
/// <param name="FullPath">失败的完整路径。</param>
/// <param name="Detail">失败原因（异常原文 / "文件被占用" / "无权限"）。</param>
public sealed record CleanupFailure(string FullPath, string Detail);

/// <summary>
/// 单条清理命令的执行结果。
/// </summary>
/// <remarks>
/// 🔴 为什么需要它：以前删除失败只写 <c>Debug.WriteLine</c>，上层仍然把明细从列表里移除、
/// 计成功、报"已完成"，用户以为空间已释放。现在失败项必须留在列表里并说明原因。
/// </remarks>
/// <param name="Deleted">成功删除的明细数量。</param>
/// <param name="Failed">删除失败的明细数量。</param>
/// <param name="FreedBytes">实际释放的字节数（按成功删除项累加）。</param>
/// <param name="Failures">失败明细（路径 + 原因），用于界面标红。</param>
public sealed record CleanupExecutionResult(
    int Deleted,
    int Failed,
    long FreedBytes,
    IReadOnlyList<CleanupFailure> Failures);
