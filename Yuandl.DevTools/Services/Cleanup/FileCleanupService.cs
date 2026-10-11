using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Yuandl.DevTools.Services.Cleanup;

/// <summary>
/// 清理服务抽象（扫描 + 清理 + 初始化命令）。
/// </summary>
/// <remarks>迁移自旧 <c>Yuandl.Extensions/Services/ICleanupService.cs</c>。</remarks>
public interface ICleanupService
{
    /// <summary>扫描清理项，返回有结果的类别。</summary>
    List<CleanupCommand> Scan(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null);

    /// <summary>执行清理操作。</summary>
    Task<CleanupSummary> CleanAsync(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null);

    /// <summary>初始化清理命令（仅登记规则，不查文件系统）。</summary>
    List<CleanupCommand> InitializeCommands();
}

/// <summary>
/// 文件清理服务 - 负责文件/文件夹垃圾的扫描与清理。
/// </summary>
/// <remarks>
/// <para>
/// 迁移自旧工程 <c>Yuandl.Extensions/Services/FileCleanupService.cs</c>（1061 行），**逐段搬运**。
/// 采用"先扫描、后删除"模式：初始化仅登记清理类别（不做文件系统查找），
/// 扫描时才展开规则、枚举文件/文件夹并填充明细；清理阶段只删除勾选项。
/// </para>
/// <para>
/// <b>差异（已登记）</b>：
/// <list type="bullet">
/// <item>去掉了 <c>ILogger</c> 依赖（新架构不引日志框架），日志改走 <see cref="Debug.WriteLine(string)"/>；</item>
/// <item>去掉了从不写入的 <c>CleanupCommand.Files</c> 集合及其 <c>Clear()</c> 调用；</item>
/// <item><c>FileHelper.Xxx</c> → <see cref="CleanupFileHelper"/>（同名同语义）。</item>
/// </list>
/// 扫描规则、判定条件、删除策略、进度消息文案均保持原样。
/// </para>
/// </remarks>
public sealed class FileCleanupService : ICleanupService
{
    // 本次扫描过程中已归类的路径，用于"其他缓存"兜底扫描时排除
    private readonly HashSet<string> _classifiedPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>文件扫描规则类型。</summary>
    private enum FileScanKind
    {
        /// <summary>Root 为目录，枚举其内容（保留目录本身）</summary>
        Directories,

        /// <summary>Root 为文件，直接作为明细</summary>
        Files,

        /// <summary>Root 为目录，Pattern 为文件名模式</summary>
        FilePattern,

        /// <summary>Root 为目录，Pattern 为子目录名模式</summary>
        DirectoryPattern,

        /// <summary>Root 为浏览器 User Data，枚举 Default/Profile* 下的 Cache/Code Cache</summary>
        BrowserProfiles,

        /// <summary>Root 直接下的 SubDirs（相对路径，可含多层）</summary>
        SubDirectories,

        /// <summary>Root 下每个子目录里的 SubDirs（相对路径，可含多层）</summary>
        ChildSubDirectories,

        /// <summary>Root 为 AppData 子目录，递归枚举含 Cache 的项（排除已归类）</summary>
        AppDataCache,
    }

    /// <summary>单个扫描来源。</summary>
    private sealed class ScanSource
    {
        public FileScanKind Kind;
        public string Root = string.Empty;
        public string? Pattern;
        public string[] SubDirs = Array.Empty<string>();
    }

    /// <summary>文件清理扫描规则（初始化时仅登记，扫描时才展开）。</summary>
    private sealed class FileScanRule
    {
        public List<ScanSource> Sources = new();
    }

    /// <summary>初始化文件清理命令（仅登记类别，不查找文件）。</summary>
    public List<CleanupCommand> InitializeCommands()
    {
        var commands = new List<CleanupCommand>();

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        string localLow = Path.Combine(userProfile, "AppData", "LocalLow");

        // ========== 系统标准可再生成缓存 (L1) ==========
        AddCommand(commands, "用户临时文件", "清理当前用户临时目录", DirSource(Path.GetTempPath().TrimEnd('\\', '/')));
        AddCommand(commands, "系统临时文件", "清理系统临时目录", DirSource(Path.Combine(windows, "Temp")));
        AddCommand(commands, "Windows 更新缓存", "清理 Windows 更新下载缓存", DirSource(Path.Combine(windows, "SoftwareDistribution", "Download")));
        AddCommand(commands, "交付优化缓存", "清理 Windows 交付优化缓存",
            DirSource(Path.Combine(programData, "Microsoft", "Windows", "DeliveryOptimization", "Cache")),
            DirSource(Path.Combine(windows, "SoftwareDistribution", "DeliveryOptimization")));
        AddCommand(commands, "DirectX 着色器缓存", "清理 DirectX 着色器缓存", DirSource(Path.Combine(localAppData, "D3DSCache")));
        AddCommand(commands, "NVIDIA 着色器缓存", "清理 NVIDIA DX 着色器缓存", DirSource(Path.Combine(localAppData, "NVIDIA", "DXCache")));
        AddCommand(commands, "NVIDIA GL 着色器缓存", "清理 NVIDIA GL 着色器缓存", DirSource(Path.Combine(localAppData, "NVIDIA", "GLCache")));
        AddCommand(commands, "系统日志", "清理 Windows 日志文件", DirSource(Path.Combine(windows, "Logs")));
        AddCommand(commands, "错误报告", "清理 Windows 错误报告", DirSource(Path.Combine(programData, "Microsoft", "Windows", "WER")));
        AddCommand(commands, "蓝屏小转储", "清理蓝屏转储文件", DirSource(Path.Combine(windows, "Minidump")));
        AddCommand(commands, "应用崩溃转储", "清理应用崩溃转储文件", DirSource(Path.Combine(localAppData, "CrashDumps")));
        AddCommand(commands, "Defender 扫描历史", "清理 Windows Defender 扫描历史", DirSource(Path.Combine(programData, "Microsoft", "Windows Defender", "Scans")));
        AddCommand(commands, "内存转储", "清理内存转储文件", FileSource(Path.Combine(windows, "MEMORY.DMP")));
        AddCommand(commands, "缩略图缓存", "清理 Windows 缩略图缓存文件",
            FilePatternSource(Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "thumbcache_*"));
        AddCommand(commands, "图标缓存", "清理图标缓存文件（删除后需重启资源管理器生效）",
            FilePatternSource(Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "iconcache_*"),
            FilePatternSource(localAppData, "iconcache_*"),
            FileSource(Path.Combine(localAppData, "IconCache.db")));
        AddCommand(commands, "字体缓存", "清理字体缓存（需停 FontCache 服务）",
            DirSource(Path.Combine(localAppData, "Microsoft", "Windows", "FontCache")),
            DirSource(Path.Combine(windows, "ServiceProfiles", "LocalService", "AppData", "Local", "FontCache")));

        // ========== 浏览器缓存 ==========
        AddCommand(commands, "Chrome 缓存", "清理 Chrome 缓存", BrowserSource(Path.Combine(localAppData, "Google", "Chrome", "User Data")));
        AddCommand(commands, "Edge 缓存", "清理 Edge 缓存", BrowserSource(Path.Combine(localAppData, "Microsoft", "Edge", "User Data")));
        AddCommand(commands, "Firefox 缓存", "清理 Firefox 缓存", ChildSubDirSource(Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles"), "cache2"));
        AddCommand(commands, "Opera 缓存", "清理 Opera 缓存",
            DirSource(Path.Combine(localAppData, "Opera Software", "Opera Stable", "Cache")),
            DirSource(Path.Combine(localAppData, "Opera Software", "Opera Stable", "Code Cache")));
        AddCommand(commands, "Brave 缓存", "清理 Brave 缓存", BrowserSource(Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data")));
        AddCommand(commands, "Vivaldi 缓存", "清理 Vivaldi 缓存", BrowserSource(Path.Combine(localAppData, "Vivaldi", "User Data")));

        // ========== 飞书(Lark)浏览器内核缓存 (L2) ==========
        AddCommand(commands, "飞书缓存", "清理飞书浏览器内核缓存",
            ChildSubDirSource(Path.Combine(appData, "LarkShell", "aha", "users"),
                @"profile_explorer\Service Worker", @"profile_explorer\Cache", @"profile_explorer\Code Cache"));

        // ========== 开发工具缓存 (L3, 可再生成) ==========
        AddCommand(commands, "NuGet 包缓存", "清理 NuGet 包缓存", DirSource(Path.Combine(localAppData, "NuGet", "v3-cache")));
        AddCommand(commands, "Gradle 构建缓存", "清理 Gradle 构建缓存", DirSource(Path.Combine(userProfile, ".gradle", "caches")));
        AddCommand(commands, "npm 包缓存", "清理 npm 缓存",
            DirSource(Path.Combine(localAppData, "npm-cache")), DirSource(Path.Combine(appData, "npm-cache")));
        AddCommand(commands, "yarn 缓存", "清理 yarn 缓存", DirSource(Path.Combine(localAppData, "Yarn", "Cache")));
        AddCommand(commands, "pip 缓存", "清理 pip 缓存",
            DirSource(Path.Combine(localAppData, "pip", "Cache")), DirSource(Path.Combine(appData, "pip", "Cache")));
        AddCommand(commands, "pnpm 包缓存", "清理 pnpm 包缓存", DirSource(Path.Combine(localAppData, "pnpm-cache")));
        AddCommand(commands, "app_shell 缓存", "清理 app_shell 缓存", DirSource(Path.Combine(localAppData, "app_shell_cache_6383")));
        AddCommand(commands, "Azure Functions 工具", "清理 Azure Functions 工具缓存", DirSource(Path.Combine(localAppData, "AzureFunctionsTools")));
        AddCommand(commands, "JetBrains 缓存", "清理 JetBrains 各产品的索引与缓存",
            ChildSubDirSource(Path.Combine(localAppData, "JetBrains"),
                "caches", "index", "log", "tmp", "sdk_index", "vcs-log", "fileHistory",
                "LocalHistory", "event-log-data", "database-log", "compile-server",
                "external_build_system", "gmaven.index", "grazie", "lint"));
        AddCommand(commands, "Trae CN 缓存", "清理 Trae CN 缓存",
            SubDirSource(Path.Combine(appData, "Trae CN"),
                "Cache", "Code Cache", "GPUCache", "Service Worker", "Crashpad", "DawnGraphiteCache", "DawnWebGPUCache", "logs", "VideoDecodeStats", "Dictionaries", "Shared Dictionary"));
        AddCommand(commands, "Trae 缓存", "清理 Trae 缓存",
            SubDirSource(Path.Combine(appData, "Trae"), "Cache", "Code Cache", "GPUCache", "Service Worker", "Crashpad", "logs"));
        AddCommand(commands, "VS Code 缓存", "清理 VS Code 缓存",
            SubDirSource(Path.Combine(appData, "Code"), "Cache", "Code Cache", "GPUCache", "Crashpad", "logs", "CachedData", "Service Worker", "DawnGraphiteCache", "DawnWebGPUCache"));

        // ========== Electron 应用缓存 ==========
        AddCommand(commands, "Discord 缓存", "清理 Discord 缓存",
            SubDirSource(Path.Combine(appData, "discord"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker", "DawnGraphiteCache", "DawnWebGPUCache"));
        AddCommand(commands, "Slack 缓存", "清理 Slack 缓存",
            SubDirSource(Path.Combine(appData, "Slack"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker"));
        AddCommand(commands, "Obsidian 缓存", "清理 Obsidian 缓存",
            SubDirSource(Path.Combine(appData, "obsidian"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker"));

        // ========== 补充系统缓存（安全，可再生成） ==========
        AddCommand(commands, "旧 IE 缓存", "清理 IE/Edge 旧缓存", DirSource(Path.Combine(localAppData, "Microsoft", "Windows", "INetCache")));
        AddCommand(commands, "远程桌面缓存", "清理远程桌面缓存", DirSource(Path.Combine(localAppData, "Microsoft", "Terminal Server Client", "Cache")));
        AddCommand(commands, "系统日志", "清理系统日志文件", DirSource(Path.Combine(windows, "System32", "LogFiles")));
        AddCommand(commands, "WER 报告队列", "清理错误报告队列",
            DirSource(Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue")),
            DirSource(Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive")));
        AddCommand(commands, "Go 模块缓存", "清理 Go 模块缓存", DirSource(Path.Combine(userProfile, "go", "pkg", "mod")));
        AddCommand(commands, "Cargo 缓存", "清理 Rust Cargo 缓存", DirSource(Path.Combine(userProfile, ".cargo", "registry")));
        AddCommand(commands, "Conda 包缓存", "清理 Conda 包缓存",
            DirSource(Path.Combine(userProfile, "miniconda3", "pkgs")),
            DirSource(Path.Combine(userProfile, "anaconda3", "pkgs")),
            DirSource(Path.Combine(userProfile, ".conda", "pkgs")));
        AddCommand(commands, "ASP.NET 临时文件", "清理 .NET Framework 的 ASP.NET 临时文件",
            ChildSubDirSource(Path.Combine(windows, "Microsoft.NET", "Framework"), "Temporary ASP.NET Files"),
            ChildSubDirSource(Path.Combine(windows, "Microsoft.NET", "Framework64"), "Temporary ASP.NET Files"));
        AddCommand(commands, "证书缓存", "清理证书吊销列表缓存", DirSource(Path.Combine(localLow, "Microsoft", "CryptnetUrlCache")));
        AddCommand(commands, "Windows 根目录日志", "清理 Windows 根目录日志文件", FilePatternSource(windows, "*.log"));

        // ========== 更多 Windows 日志文件（安全，可再生成） ==========
        AddCommand(commands, "Windows 调试日志", "清理 Windows 调试日志", DirSource(Path.Combine(windows, "Debug")));
        AddCommand(commands, "内核实时报告", "清理内核实时报告", DirSource(Path.Combine(windows, "LiveKernelReports")));
        AddCommand(commands, "CBS 组件日志", "清理组件服务日志", DirSource(Path.Combine(windows, "Logs", "CBS")));
        AddCommand(commands, "更新数据日志", "清理 Windows 更新数据日志", DirSource(Path.Combine(windows, "SoftwareDistribution", "DataStore", "Logs")));
        AddCommand(commands, "设备安装日志", "清理设备安装日志", FilePatternSource(Path.Combine(windows, "INF"), "setupapi*.log"));

        // ========== 系统账户临时目录 ==========
        AddCommand(commands, "系统账户临时文件", "清理系统账户临时目录",
            DirSource(Path.Combine(windows, "System32", "config", "systemprofile", "AppData", "Local", "Temp")),
            DirSource(Path.Combine(windows, "ServiceProfiles", "NetworkService", "AppData", "Local", "Temp")),
            DirSource(Path.Combine(windows, "ServiceProfiles", "LocalService", "AppData", "Local", "Temp")));

        // ========== 谨慎清理项（需提权/影响系统功能） ==========
        AddCommand(commands, "预取文件", "清理 Windows 预取文件（清理后首次启动略慢）", DirSource(Path.Combine(windows, "Prefetch")));
        AddCommand(commands, "补丁缓存", "清理 Windows Installer 补丁缓存（可能影响卸载修复）", DirSource(Path.Combine(windows, "Installer", "$PatchCache$")));
        AddCommand(commands, "事件日志", "清理 Windows 事件日志（系统占用，可能部分失败）", DirSource(Path.Combine(windows, "System32", "winevt", "Logs")));

        // ========== 其他系统缓存与隐私数据 ==========
        AddCommand(commands, "Chkdsk 文件碎片", "清理磁盘检查产生的文件碎片",
            DirPatternSource(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "found.*"),
            FilePatternSource(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "*.chk"));
        AddCommand(commands, "应用商店缓存", "清理 Windows 应用商店应用缓存",
            ChildSubDirSource(Path.Combine(localAppData, "Packages"), @"AC\INetCache", @"AC\Temp", "LocalCache", "TempState"));
        AddCommand(commands, "最近打开文档", "清理最近使用的文档记录", DirSource(Path.Combine(appData, "Microsoft", "Windows", "Recent")));
        AddCommand(commands, "剪贴板数据", "清理剪贴板历史数据", DirSource(Path.Combine(localAppData, "Microsoft", "Windows", "Clipboard")));

        // ========== 应用缓存（需谨慎，避免误删用户数据） ==========
        AddCommand(commands, "Maven 依赖缓存", "清理 Maven 本地依赖仓库（删除后需重新下载）", DirSource(Path.Combine(userProfile, ".m2", "repository")));
        AddCommand(commands, "微信缓存", "清理微信缓存（不含聊天记录）", ChildSubDirSource(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WeChat Files"), @"FileStorage\Cache"));
        AddCommand(commands, "QQ 缓存", "清理 QQ 缓存", SubDirSource(Path.Combine(appData, "QQ"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker"));

        // ========== 其他未归类缓存（AppData 下含 Cache 的项） ==========
        AddCommand(commands, "其他缓存", "清理 AppData 下未归类的缓存", AppDataCacheSource(appData), AppDataCacheSource(localAppData), AppDataCacheSource(localLow));

        // ========== 需确认清理项（不可逆或影响系统功能，默认不选中） ==========
        AddConfirmableCommands(commands);

        Debug.WriteLine($"[Cleanup] 初始化了 {commands.Count} 个文件清理类别");
        return commands;
    }

    /// <summary>扫描文件/文件夹垃圾，填充每个命令的明细列表。</summary>
    public List<CleanupCommand> Scan(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null)
    {
        _classifiedPaths.Clear();
        var results = new List<CleanupCommand>();
        int totalCommands = commands.Count;

        for (int i = 0; i < commands.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var command = commands[i];
            command.Size = 0;
            command.Details.Clear();

            progressCallback?.Invoke(new CleanupProgress
            {
                Status = CleanupStatus.Scanning,
                Message = $"开始扫描: {command.Description}",
                CurrentItem = command,
                CommandIndex = i,
                TotalItems = totalCommands,
            });

            // 普通缓存项：按登记规则展开扫描；特殊项：走专属扫描逻辑
            if (command.Type == CleanupCommandType.CleanupFileCache)
            {
                if (command.Tag is FileScanRule rule)
                {
                    foreach (var source in rule.Sources)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            ScanOneSource(source, command, cancellationToken);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            // 单个来源扫描失败（如无权限）不中断整体扫描
                            Debug.WriteLine($"[Cleanup] 扫描来源失败（可能无权限）: {source.Root} - {ex.Message}");
                        }
                    }
                }
            }
            else
            {
                ScanSpecialItem(command, cancellationToken);
            }

            command.Size = command.Details.Sum(d => d.Size);
            // 触发明细集合变更通知，供树形 UI 刷新
            command.Details = new List<ScanResultDetailItem>(command.Details);

            if (command.Details.Count > 0)
            {
                results.Add(command);
            }

            progressCallback?.Invoke(new CleanupProgress
            {
                Status = CleanupStatus.Completed,
                Message = $"完成扫描: {command.Description}（{command.Details.Count} 项，共 {CleanupFileHelper.FormatSize(command.Size)}）",
                CurrentItem = command,
                CommandIndex = i + 1,
                TotalItems = totalCommands,
            });
        }

        return results;
    }

    /// <summary>删除扫描结果中勾选的文件/文件夹或执行特殊清理。</summary>
    public async Task<CleanupSummary> CleanAsync(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null)
    {
        var summary = new CleanupSummary
        {
            TotalItems = commands.Count,
            TotalSize = commands.Sum(c => c.Size),
        };

        for (int i = 0; i < commands.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var command = commands[i];
            progressCallback?.Invoke(new CleanupProgress
            {
                Status = CleanupStatus.Cleaning,
                Message = $"开始清理: {command.Description}",
                CurrentItem = command,
                CommandIndex = i,
                TotalItems = commands.Count,
            });

            var selectedDetails = command.Details.Where(d => d.IsSelected).ToList();
            // 特殊项（回收站/系统还原点等）即使扫描明细为空也应执行清理动作
            bool isSpecial = command.Type != CleanupCommandType.CleanupFileCache;
            if (selectedDetails.Count == 0 && !isSpecial)
            {
                progressCallback?.Invoke(new CleanupProgress
                {
                    Status = CleanupStatus.Completed,
                    Message = $"无选中项可清理: {command.Description}",
                    CurrentItem = command,
                    CommandIndex = i + 1,
                    TotalItems = commands.Count,
                });
                continue;
            }

            long estimatedSize = command.Size;

            try
            {
                await Task.Run(() => ExecuteCleanup(command, cancellationToken), cancellationToken);

                command.Details = command.Details.Where(d => !d.IsSelected).ToList();
                command.Size = command.Details.Sum(d => d.Size);
                summary.SuccessItems++;

                progressCallback?.Invoke(new CleanupProgress
                {
                    Status = CleanupStatus.Completed,
                    Message = $"完成清理: {command.Description}（释放 {CleanupFileHelper.FormatSize(estimatedSize)}）",
                    CurrentItem = command,
                    CommandIndex = i + 1,
                    TotalItems = commands.Count,
                });
            }
            catch (OperationCanceledException)
            {
                summary.CancelledItems++;
                throw;
            }
            catch (Exception ex)
            {
                summary.FailedItems++;
                Debug.WriteLine($"[Cleanup] 清理文件失败: {command.Description} - {ex.Message}");
                progressCallback?.Invoke(new CleanupProgress
                {
                    Status = CleanupStatus.Failed,
                    Message = $"清理失败: {command.Description} - {ex.Message}",
                    CurrentItem = command,
                    CommandIndex = i + 1,
                    TotalItems = commands.Count,
                });
            }
        }

        return summary;
    }

    /// <summary>执行清理动作（普通文件删除或特殊清理）。</summary>
    private void ExecuteCleanup(CleanupCommand command, CancellationToken cancellationToken)
    {
        if (command.Type == CleanupCommandType.CleanupFileCache)
        {
            foreach (var detail in command.Details.Where(d => d.IsSelected))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    bool deleted = detail.FileType switch
                    {
                        FileSystemItemType.File => CleanupFileHelper.DeleteFile(detail.FullPath),
                        FileSystemItemType.Folder => CleanupFileHelper.DeleteDirectory(detail.FullPath),
                        _ => false,
                    };

                    if (!deleted)
                    {
                        Debug.WriteLine($"[Cleanup] 删除失败（可能被占用或无权限）: {detail.FullPath}");
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Cleanup] 删除文件/文件夹失败: {detail.FullPath} - {ex.Message}");
                }
            }
        }
        else
        {
            CleanSpecialItem(command, cancellationToken);
        }
    }

    /// <summary>展开单个扫描来源。</summary>
    private void ScanOneSource(ScanSource source, CleanupCommand command, CancellationToken cancellationToken)
    {
        switch (source.Kind)
        {
            case FileScanKind.Directories:
                ScanPath(source.Root, command, cancellationToken);
                break;
            case FileScanKind.Files:
                AddFileDetail(source.Root, command);
                break;
            case FileScanKind.FilePattern:
                ScanFilePattern(source.Root, source.Pattern, command, cancellationToken);
                break;
            case FileScanKind.DirectoryPattern:
                ScanDirectoryPattern(source.Root, source.Pattern, command, cancellationToken);
                break;
            case FileScanKind.BrowserProfiles:
                ScanBrowserProfiles(source.Root, command, cancellationToken);
                break;
            case FileScanKind.SubDirectories:
                ScanSubDirectories(source.Root, source.SubDirs, command, cancellationToken);
                break;
            case FileScanKind.ChildSubDirectories:
                ScanChildSubDirectories(source.Root, source.SubDirs, command, cancellationToken);
                break;
            case FileScanKind.AppDataCache:
                ScanAppDataCache(source.Root, command, cancellationToken);
                break;
        }
    }

    /// <summary>扫描单个路径：文件直接入明细，目录则枚举其直接子项。</summary>
    private void ScanPath(string path, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (File.Exists(path))
        {
            AddFileDetail(path, command);
            return;
        }

        if (!Directory.Exists(path))
        {
            return;
        }

        _classifiedPaths.Add(path);

        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (File.Exists(entry))
                {
                    AddFileDetail(entry, command);
                }
                else if (Directory.Exists(entry))
                {
                    AddFolderDetail(entry, command);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Cleanup] 无法访问目录: {path} - {ex.Message}");
        }
    }

    /// <summary>按文件名模式枚举文件。</summary>
    private void ScanFilePattern(string root, string? pattern, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(pattern) || !Directory.Exists(root))
        {
            return;
        }

        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.None };
        foreach (var file in Directory.EnumerateFiles(root, pattern, options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddFileDetail(file, command);
        }
    }

    /// <summary>按子目录名模式枚举目录。</summary>
    private void ScanDirectoryPattern(string root, string? pattern, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(pattern) || !Directory.Exists(root))
        {
            return;
        }

        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.None };
        foreach (var dir in Directory.EnumerateDirectories(root, pattern, options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddFolderDetail(dir, command);
        }
    }

    /// <summary>枚举浏览器 User Data 下 Default/Profile* 的 Cache/Code Cache。</summary>
    private void ScanBrowserProfiles(string userDataDir, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(userDataDir))
        {
            return;
        }

        foreach (var profile in Directory.EnumerateDirectories(userDataDir))
        {
            cancellationToken.ThrowIfCancellationRequested();

            string profileName = Path.GetFileName(profile);
            if (profileName != "Default" && !profileName.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var sub in new[] { "Cache", "Code Cache" })
            {
                string cache = Path.Combine(profile, sub);
                if (Directory.Exists(cache))
                {
                    ScanPath(cache, command, cancellationToken);
                }
            }
        }
    }

    /// <summary>枚举 Root 直接下的 SubDirs。</summary>
    private void ScanSubDirectories(string root, string[] subDirs, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var sub in subDirs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string target = Path.Combine(root, sub);
            if (Directory.Exists(target))
            {
                ScanPath(target, command, cancellationToken);
            }
        }
    }

    /// <summary>枚举 Root 下每个子目录里的 SubDirs。</summary>
    private void ScanChildSubDirectories(string root, string[] subDirs, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var child in Directory.EnumerateDirectories(root))
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var sub in subDirs)
            {
                string target = Path.Combine(child, sub);
                if (Directory.Exists(target))
                {
                    ScanPath(target, command, cancellationToken);
                }
            }
        }
    }

    /// <summary>递归枚举 AppData 下含 Cache 的项（排除已归类项）。</summary>
    private void ScanAppDataCache(string root, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
        };

        foreach (var dir in Directory.EnumerateDirectories(root, "*Cache*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsClassified(dir))
            {
                AddFolderDetail(dir, command);
            }
        }

        foreach (var file in Directory.EnumerateFiles(root, "*Cache*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsClassified(file))
            {
                AddFileDetail(file, command);
            }
        }
    }

    /// <summary>判断路径（或其任意祖先目录）是否已被归类。</summary>
    private bool IsClassified(string path)
    {
        string current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (_classifiedPaths.Contains(current))
            {
                return true;
            }

            string? parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || parent.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent;
        }

        return false;
    }

    /// <summary>添加文件明细。</summary>
    private void AddFileDetail(string path, CleanupCommand command)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return;
            }

            _classifiedPaths.Add(path);
            command.Details.Add(new ScanResultDetailItem
            {
                Name = info.Name,
                FullPath = info.FullName,
                Size = info.Length,
                IsSelected = true,
                ItemType = ItemType.File,
                FileType = FileSystemItemType.File,
                Extension = info.Extension,
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Cleanup] 无法访问文件: {path} - {ex.Message}");
        }
    }

    /// <summary>添加文件夹明细。</summary>
    private void AddFolderDetail(string path, CleanupCommand command)
    {
        try
        {
            var info = new DirectoryInfo(path);
            if (!info.Exists)
            {
                return;
            }

            _classifiedPaths.Add(path);
            command.Details.Add(new ScanResultDetailItem
            {
                Name = info.Name,
                FullPath = info.FullName,
                Size = CleanupFileHelper.GetDirectorySize(info.FullName),
                IsSelected = true,
                ItemType = ItemType.File,
                FileType = FileSystemItemType.Folder,
                Extension = string.Empty,
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Cleanup] 无法访问文件夹: {path} - {ex.Message}");
        }
    }

    /// <summary>添加需确认的清理项（不可逆或影响系统功能，默认不选中）。</summary>
    private static void AddConfirmableCommands(List<CleanupCommand> commands)
    {
        string systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";

        commands.Add(new CleanupCommand
        {
            Name = "回收站",
            Description = "清空回收站（不可恢复）",
            Type = CleanupCommandType.EmptyRecycleBin,
            ItemType = ItemType.File,
            IsSelected = false,
        });

        commands.Add(new CleanupCommand
        {
            Name = "系统还原点",
            Description = "删除全部系统还原点（不可恢复）",
            Type = CleanupCommandType.DeleteRestorePoints,
            ItemType = ItemType.File,
            IsSelected = false,
        });

        string windowsOld = Path.Combine(systemDrive, "Windows.old");
        if (Directory.Exists(windowsOld))
        {
            commands.Add(new CleanupCommand
            {
                Name = "Windows.old",
                Description = "清理旧的 Windows 安装文件（不可恢复）",
                Type = CleanupCommandType.DeleteWindowsOld,
                Paths = new[] { windowsOld },
                ItemType = ItemType.File,
                IsSelected = false,
            });
        }

        string hiberfil = Path.Combine(systemDrive, "hiberfil.sys");
        if (File.Exists(hiberfil))
        {
            commands.Add(new CleanupCommand
            {
                Name = "休眠文件",
                Description = "关闭休眠并删除 hiberfil.sys",
                Type = CleanupCommandType.DisableHibernation,
                Paths = new[] { hiberfil },
                ItemType = ItemType.File,
                IsSelected = false,
            });
        }
    }

    /// <summary>扫描特殊清理项（回收站/系统还原点/Windows.old/休眠文件）。</summary>
    private void ScanSpecialItem(CleanupCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        switch (command.Type)
        {
            case CleanupCommandType.EmptyRecycleBin:
                command.Details.Add(new ScanResultDetailItem
                {
                    Name = "回收站",
                    FullPath = "回收站",
                    Size = GetRecycleBinSize(),
                    IsSelected = true,
                    ItemType = ItemType.File,
                    FileType = FileSystemItemType.File,
                    Extension = string.Empty,
                });
                break;

            case CleanupCommandType.DeleteRestorePoints:
                command.Details.Add(new ScanResultDetailItem
                {
                    Name = "全部系统还原点",
                    FullPath = "系统还原点",
                    Size = GetRestorePointsSize(),
                    IsSelected = true,
                    ItemType = ItemType.File,
                    FileType = FileSystemItemType.File,
                    Extension = string.Empty,
                });
                break;

            case CleanupCommandType.DeleteWindowsOld:
                if (command.Paths is { Length: > 0 })
                {
                    AddFolderDetail(command.Paths[0], command);
                }
                break;

            case CleanupCommandType.DisableHibernation:
                if (command.Paths is { Length: > 0 })
                {
                    AddFileDetail(command.Paths[0], command);
                }
                break;
        }
    }

    /// <summary>执行特殊清理动作。</summary>
    private void CleanSpecialItem(CleanupCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        switch (command.Type)
        {
            case CleanupCommandType.EmptyRecycleBin:
                EmptyRecycleBin();
                break;
            case CleanupCommandType.DeleteRestorePoints:
                RunElevated("vssadmin.exe", "delete shadows /for=C: /all /quiet");
                break;
            case CleanupCommandType.DisableHibernation:
                RunElevated("powercfg.exe", "-h off");
                break;
            case CleanupCommandType.DeleteWindowsOld:
                if (command.Paths is { Length: > 0 })
                {
                    CleanupFileHelper.DeleteDirectory(command.Paths[0]);
                }
                break;
        }
    }

    /// <summary>获取回收站已使用空间大小（不枚举具体文件）。</summary>
    private static long GetRecycleBinSize()
    {
        try
        {
            var info = new ShQueryRbInfo
            {
                CbSize = Marshal.SizeOf<ShQueryRbInfo>(),
                Size = 0,
                NumItems = 0,
            };

            int result = SHQueryRecycleBin(null, ref info);
            return result == 0 ? info.Size : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>清空回收站（静默，不显示确认与进度）。</summary>
    private static void EmptyRecycleBin()
    {
        const uint SHERB_NOCONFIRMATION = 0x1;
        const uint SHERB_NOPROGRESSUI = 0x2;
        const uint SHERB_NOSOUND = 0x4;

        int result = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (result != 0)
        {
            Debug.WriteLine($"[Cleanup] 清空回收站失败，HRESULT: 0x{result:X}");
        }
    }

    /// <summary>获取系统还原点已使用空间大小。</summary>
    private static long GetRestorePointsSize()
    {
        try
        {
            string vssadmin = Path.Combine(Environment.SystemDirectory, "vssadmin.exe");
            string output = RunAndGetOutput(vssadmin, "list shadowstorage");
            return ParseVssadminUsedBytes(output);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>解析 vssadmin list shadowstorage 输出中的"已使用"空间。</summary>
    private static long ParseVssadminUsedBytes(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return 0;
        }

        var match = Regex.Match(output, @"(?:已使用|Used).*?(\d+(?:\.\d+)?)\s*(GB|MB|KB|TB)", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return 0;
        }

        double value = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        string unit = match.Groups[2].Value.ToUpperInvariant();

        return unit switch
        {
            "TB" => (long)(value * 1024L * 1024 * 1024 * 1024),
            "GB" => (long)(value * 1024L * 1024 * 1024),
            "MB" => (long)(value * 1024L * 1024),
            "KB" => (long)(value * 1024),
            _ => 0,
        };
    }

    /// <summary>同步执行命令并返回标准输出（不提权）。</summary>
    private static string RunAndGetOutput(string fileName, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                return string.Empty;
            }

            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>以管理员权限执行系统命令。</summary>
    private static bool RunElevated(string fileName, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, fileName),
                Arguments = arguments,
                UseShellExecute = true,
                CreateNoWindow = true,
                Verb = "runas",
            };

            using var process = Process.Start(startInfo);
            process?.WaitForExit();
            return process != null && process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Cleanup] 执行系统命令失败: {fileName} {arguments} - {ex.Message}");
            return false;
        }
    }

    // ========== 规则构造辅助方法 ==========

    private static ScanSource DirSource(string path) => new() { Kind = FileScanKind.Directories, Root = path };
    private static ScanSource FileSource(string path) => new() { Kind = FileScanKind.Files, Root = path };
    private static ScanSource FilePatternSource(string root, string pattern) => new() { Kind = FileScanKind.FilePattern, Root = root, Pattern = pattern };
    private static ScanSource DirPatternSource(string root, string pattern) => new() { Kind = FileScanKind.DirectoryPattern, Root = root, Pattern = pattern };
    private static ScanSource BrowserSource(string userDataDir) => new() { Kind = FileScanKind.BrowserProfiles, Root = userDataDir };
    private static ScanSource SubDirSource(string root, params string[] subDirs) => new() { Kind = FileScanKind.SubDirectories, Root = root, SubDirs = subDirs };
    private static ScanSource ChildSubDirSource(string root, params string[] subDirs) => new() { Kind = FileScanKind.ChildSubDirectories, Root = root, SubDirs = subDirs };
    private static ScanSource AppDataCacheSource(string root) => new() { Kind = FileScanKind.AppDataCache, Root = root };

    /// <summary>添加文件清理类别命令（仅登记规则，扫描时才展开）。</summary>
    private static void AddCommand(List<CleanupCommand> commands, string name, string description, params ScanSource[] sources)
    {
        var rule = new FileScanRule();
        rule.Sources.AddRange(sources);

        commands.Add(new CleanupCommand
        {
            Name = name,
            Description = description,
            Type = CleanupCommandType.CleanupFileCache,
            ItemType = ItemType.File,
            Tag = rule,
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int CbSize;
        public long Size;
        public long NumItems;
    }

    [DllImport("shell32.dll")]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pShQueryRbInfo);
}
