// 【模块】Yuandl.Services/Cleanup/FileCleanupService.cs
// 【前端入口】经宿主桥接 NativeBridge.Cleanup 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Yuandl.Services.Cleanup;

/// <summary>
/// 清理服务抽象（扫描 + 清理 + 初始化命令）。
/// </summary>
public interface ICleanupService
{
    /// <summary>
    /// 扫描清理项，返回有结果的类别。
    /// </summary>
    /// <param name="commands">待扫描的清理命令集合，扫描结果会写入各命令的明细。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <param name="progressCallback">扫描进度回调，可为 <c>null</c>。</param>
    /// <returns>扫描后明细非空的命令集合；无命中项时为空列表。</returns>
    List<CleanupCommand> Scan(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null);

    /// <summary>
    /// 执行清理操作。
    /// </summary>
    /// <param name="commands">待清理的命令集合，仅删除明细中 <c>IsSelected</c> 为真的项。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <param name="progressCallback">清理进度回调，可为 <c>null</c>。</param>
    /// <returns>成功 / 失败 / 取消项数与释放字节的汇总结果。</returns>
    Task<CleanupSummary> CleanAsync(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null);

    /// <summary>
    /// 初始化清理命令（仅登记规则，不查文件系统）。
    /// </summary>
    /// <returns>已登记全部清理类别的命令列表，明细均为空。</returns>
    List<CleanupCommand> InitializeCommands();
}

/// <summary>
/// 文件清理服务 - 负责文件/文件夹垃圾的扫描与清理。
/// </summary>
/// <remarks>
/// <para>
/// 采用"先扫描、后删除"模式：初始化仅登记清理类别（不做文件系统查找），
/// 扫描时才展开规则、枚举文件/文件夹并填充明细；清理阶段只删除勾选项。
/// </para>
/// <para>
/// 日志走 <see cref="AppLog.Debug(string)"/>。
/// </para>
/// </remarks>
public sealed class FileCleanupService : ICleanupService
{
    // 本次扫描过程中已归类的路径，用于"其他缓存"兜底扫描时排除
    private readonly HashSet<string> _classifiedPaths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 统一的目录枚举选项：跳过不可访问项（权限不足的系统目录），且不跳过隐藏/系统文件
    /// （缓存目录本身常带 Hidden 属性，跳过它们等于漏扫）。
    /// </summary>
    private static readonly EnumerationOptions SafeEnumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None,
    };

    /// <summary>
    /// 文件扫描规则类型。
    /// </summary>
    private enum FileScanKind
    {
        /// <summary>
        /// Root 为目录，枚举其内容（保留目录本身）
        /// </summary>
        Directories,

        /// <summary>
        /// Root 为文件，直接作为明细
        /// </summary>
        Files,

        /// <summary>
        /// Root 为目录，Pattern 为文件名模式
        /// </summary>
        FilePattern,

        /// <summary>
        /// Root 为目录，Pattern 为子目录名模式
        /// </summary>
        DirectoryPattern,

        /// <summary>
        /// Root 为浏览器 User Data，枚举 Default/Profile* 下的 Cache/Code Cache
        /// </summary>
        BrowserProfiles,

        /// <summary>
        /// Root 直接下的 SubDirs（相对路径，可含多层）
        /// </summary>
        SubDirectories,

        /// <summary>
        /// Root 下每个子目录里的 SubDirs（相对路径，可含多层）
        /// </summary>
        ChildSubDirectories,

        /// <summary>
        /// Root 为 AppData 子目录，递归枚举含 Cache 的项（排除已归类）
        /// </summary>
        AppDataCache,
    }

    /// <summary>
    /// 单个扫描来源。
    /// </summary>
    private sealed class ScanSource
    {
        /// <summary>
        /// 扫描方式。
        /// </summary>
        public FileScanKind Kind;

        /// <summary>
        /// 扫描根路径（文件或目录的绝对路径）。
        /// </summary>
        public string Root = string.Empty;

        /// <summary>
        /// 文件名 / 子目录名匹配模式；不需要模式时为 <c>null</c>。
        /// </summary>
        public string? Pattern;

        /// <summary>
        /// 相对根路径的子目录名集合，可含多层相对路径。
        /// </summary>
        public string[] SubDirs = Array.Empty<string>();
    }

    /// <summary>
    /// 文件清理扫描规则（初始化时仅登记，扫描时才展开）。
    /// </summary>
    private sealed class FileScanRule
    {
        /// <summary>
        /// 该清理类别下的全部扫描来源。
        /// </summary>
        public List<ScanSource> Sources = new();
    }

    /// <summary>
    /// 初始化文件清理命令（仅登记类别，不查找文件）。
    /// </summary>
    /// <returns>已登记全部清理类别的命令列表，此时明细均为空。</returns>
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
        AddCommand(commands, "userTemp", "misc", DirSource(Path.GetTempPath().TrimEnd('\\', '/')));
        AddCommand(commands, "systemTemp", "misc", DirSource(Path.Combine(windows, "Temp")));
        AddCommand(commands, "windowsUpdateCache", "cache", DirSource(Path.Combine(windows, "SoftwareDistribution", "Download")));
        AddCommand(commands, "deliveryOptimizationCache", "cache", DirSource(Path.Combine(programData, "Microsoft", "Windows", "DeliveryOptimization", "Cache")),
            DirSource(Path.Combine(windows, "SoftwareDistribution", "DeliveryOptimization")));
        AddCommand(commands, "directxShaderCache", "cache", DirSource(Path.Combine(localAppData, "D3DSCache")));
        AddCommand(commands, "nvidiaShaderCache", "cache", DirSource(Path.Combine(localAppData, "NVIDIA", "DXCache")));
        AddCommand(commands, "nvidiaGlShaderCache", "cache", DirSource(Path.Combine(localAppData, "NVIDIA", "GLCache")));
        AddCommand(commands, "systemLogs", "report", DirSource(Path.Combine(windows, "Logs")));
        AddCommand(commands, "errorReports", "report", DirSource(Path.Combine(programData, "Microsoft", "Windows", "WER")));
        AddCommand(commands, "bsodMinidump", "report", DirSource(Path.Combine(windows, "Minidump")));
        AddCommand(commands, "appCrashDumps", "report", DirSource(Path.Combine(localAppData, "CrashDumps")));
        AddCommand(commands, "defenderScanHistory", "report", DirSource(Path.Combine(programData, "Microsoft", "Windows Defender", "Scans")));
        AddCommand(commands, "memoryDump", "report", FileSource(Path.Combine(windows, "MEMORY.DMP")));
        AddCommand(commands, "thumbnailCache", "cache", FilePatternSource(Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "thumbcache_*"));
        AddCommand(commands, "iconCache", "cache", FilePatternSource(Path.Combine(localAppData, "Microsoft", "Windows", "Explorer"), "iconcache_*"),
            FilePatternSource(localAppData, "iconcache_*"),
            FileSource(Path.Combine(localAppData, "IconCache.db")));
        AddCommand(commands, "fontCache", "cache", DirSource(Path.Combine(localAppData, "Microsoft", "Windows", "FontCache")),
            DirSource(Path.Combine(windows, "ServiceProfiles", "LocalService", "AppData", "Local", "FontCache")));

        // ========== 浏览器缓存 ==========
        AddCommand(commands, "chromeCache", "browser", BrowserSource(Path.Combine(localAppData, "Google", "Chrome", "User Data")));
        AddCommand(commands, "edgeCache", "browser", BrowserSource(Path.Combine(localAppData, "Microsoft", "Edge", "User Data")));
        AddCommand(commands, "firefoxCache", "browser", ChildSubDirSource(Path.Combine(localAppData, "Mozilla", "Firefox", "Profiles"), "cache2"));
        AddCommand(commands, "operaCache", "browser", DirSource(Path.Combine(localAppData, "Opera Software", "Opera Stable", "Cache")),
            DirSource(Path.Combine(localAppData, "Opera Software", "Opera Stable", "Code Cache")));
        AddCommand(commands, "braveCache", "browser", BrowserSource(Path.Combine(localAppData, "BraveSoftware", "Brave-Browser", "User Data")));
        AddCommand(commands, "vivaldiCache", "browser", BrowserSource(Path.Combine(localAppData, "Vivaldi", "User Data")));

        // ========== 飞书(Lark)浏览器内核缓存 (L2) ==========
        AddCommand(commands, "feishuCache", "app", ChildSubDirSource(Path.Combine(appData, "LarkShell", "aha", "users"),
                @"profile_explorer\Service Worker", @"profile_explorer\Cache", @"profile_explorer\Code Cache"));

        // ========== 开发工具缓存 (L3, 可再生成) ==========
        AddCommand(commands, "nugetCache", "dev", DirSource(Path.Combine(localAppData, "NuGet", "v3-cache")));
        AddCommand(commands, "gradleCache", "dev", DirSource(Path.Combine(userProfile, ".gradle", "caches")));
        AddCommand(commands, "npmCache", "dev", DirSource(Path.Combine(localAppData, "npm-cache")), DirSource(Path.Combine(appData, "npm-cache")));
        AddCommand(commands, "yarnCache", "dev", DirSource(Path.Combine(localAppData, "Yarn", "Cache")));
        AddCommand(commands, "pipCache", "dev", DirSource(Path.Combine(localAppData, "pip", "Cache")), DirSource(Path.Combine(appData, "pip", "Cache")));
        AddCommand(commands, "pnpmCache", "dev", DirSource(Path.Combine(localAppData, "pnpm-cache")));
        AddCommand(commands, "appShellCache", "dev", DirSource(Path.Combine(localAppData, "app_shell_cache_6383")));
        AddCommand(commands, "azureFunctionsTools", "dev", DirSource(Path.Combine(localAppData, "AzureFunctionsTools")));
        AddCommand(commands, "jetbrainsCache", "dev", ChildSubDirSource(Path.Combine(localAppData, "JetBrains"),
                "caches", "index", "log", "tmp", "sdk_index", "vcs-log", "fileHistory",
                "LocalHistory", "event-log-data", "database-log", "compile-server",
                "external_build_system", "gmaven.index", "grazie", "lint"));
        AddCommand(commands, "traeCnCache", "dev", SubDirSource(Path.Combine(appData, "Trae CN"),
                "Cache", "Code Cache", "GPUCache", "Service Worker", "Crashpad", "DawnGraphiteCache", "DawnWebGPUCache", "logs", "VideoDecodeStats", "Dictionaries", "Shared Dictionary"));
        AddCommand(commands, "traeCache", "dev", SubDirSource(Path.Combine(appData, "Trae"), "Cache", "Code Cache", "GPUCache", "Service Worker", "Crashpad", "logs"));
        AddCommand(commands, "vscodeCache", "dev", SubDirSource(Path.Combine(appData, "Code"), "Cache", "Code Cache", "GPUCache", "Crashpad", "logs", "CachedData", "Service Worker", "DawnGraphiteCache", "DawnWebGPUCache"));

        // ========== Electron 应用缓存 ==========
        AddCommand(commands, "discordCache", "app", SubDirSource(Path.Combine(appData, "discord"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker", "DawnGraphiteCache", "DawnWebGPUCache"));
        AddCommand(commands, "slackCache", "app", SubDirSource(Path.Combine(appData, "Slack"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker"));
        AddCommand(commands, "obsidianCache", "app", SubDirSource(Path.Combine(appData, "obsidian"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker"));

        // ========== 补充系统缓存（安全，可再生成） ==========
        AddCommand(commands, "legacyIeCache", "browser", DirSource(Path.Combine(localAppData, "Microsoft", "Windows", "INetCache")));
        AddCommand(commands, "rdpCache", "app", DirSource(Path.Combine(localAppData, "Microsoft", "Terminal Server Client", "Cache")));
        AddCommand(commands, "systemLogFiles", "report", DirSource(Path.Combine(windows, "System32", "LogFiles")));
        AddCommand(commands, "werQueue", "report", DirSource(Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue")),
            DirSource(Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive")));
        AddCommand(commands, "goModuleCache", "dev", DirSource(Path.Combine(userProfile, "go", "pkg", "mod")));
        AddCommand(commands, "cargoCache", "dev", DirSource(Path.Combine(userProfile, ".cargo", "registry")));
        AddCommand(commands, "condaCache", "dev", DirSource(Path.Combine(userProfile, "miniconda3", "pkgs")),
            DirSource(Path.Combine(userProfile, "anaconda3", "pkgs")),
            DirSource(Path.Combine(userProfile, ".conda", "pkgs")));
        AddCommand(commands, "aspnetTempFiles", "dev", ChildSubDirSource(Path.Combine(windows, "Microsoft.NET", "Framework"), "Temporary ASP.NET Files"),
            ChildSubDirSource(Path.Combine(windows, "Microsoft.NET", "Framework64"), "Temporary ASP.NET Files"));
        AddCommand(commands, "certificateCache", "cache", DirSource(Path.Combine(localLow, "Microsoft", "CryptnetUrlCache")));
        AddCommand(commands, "windowsRootLogs", "report", FilePatternSource(windows, "*.log"));

        // ========== 更多 Windows 日志文件（安全，可再生成） ==========
        AddCommand(commands, "windowsDebugLogs", "report", DirSource(Path.Combine(windows, "Debug")));
        AddCommand(commands, "liveKernelReports", "report", DirSource(Path.Combine(windows, "LiveKernelReports")));
        AddCommand(commands, "cbsLogs", "report", DirSource(Path.Combine(windows, "Logs", "CBS")));
        AddCommand(commands, "updateDataLogs", "report", DirSource(Path.Combine(windows, "SoftwareDistribution", "DataStore", "Logs")));
        AddCommand(commands, "deviceSetupLogs", "report", FilePatternSource(Path.Combine(windows, "INF"), "setupapi*.log"));

        // ========== 系统账户临时目录 ==========
        AddCommand(commands, "systemAccountTemp", "misc", DirSource(Path.Combine(windows, "System32", "config", "systemprofile", "AppData", "Local", "Temp")),
            DirSource(Path.Combine(windows, "ServiceProfiles", "NetworkService", "AppData", "Local", "Temp")),
            DirSource(Path.Combine(windows, "ServiceProfiles", "LocalService", "AppData", "Local", "Temp")));

        // ========== 谨慎清理项（需提权/影响系统功能） ==========
        AddCommand(commands, "prefetchFiles", "cache", DirSource(Path.Combine(windows, "Prefetch")));
        AddCommand(commands, "patchCache", "cache", DirSource(Path.Combine(windows, "Installer", "$PatchCache$")));
        AddCommand(commands, "eventLogs", "report", DirSource(Path.Combine(windows, "System32", "winevt", "Logs")));

        // ========== 其他系统缓存与隐私数据 ==========
        AddCommand(commands, "chkdskFragments", "report", DirPatternSource(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "found.*"),
            FilePatternSource(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "*.chk"));
        AddCommand(commands, "storeAppCache", "app", ChildSubDirSource(Path.Combine(localAppData, "Packages"), @"AC\INetCache", @"AC\Temp", "LocalCache", "TempState"));
        AddCommand(commands, "recentDocuments", "misc", DirSource(Path.Combine(appData, "Microsoft", "Windows", "Recent")));
        AddCommand(commands, "clipboardData", "misc", DirSource(Path.Combine(localAppData, "Microsoft", "Windows", "Clipboard")));

        // ========== 应用缓存（需谨慎，避免误删用户数据） ==========
        AddCommand(commands, "mavenCache", "dev", DirSource(Path.Combine(userProfile, ".m2", "repository")));
        AddCommand(commands, "wechatCache", "cache", ChildSubDirSource(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WeChat Files"), @"FileStorage\Cache"));
        AddCommand(commands, "qqCache", "cache", SubDirSource(Path.Combine(appData, "QQ"), "Cache", "Code Cache", "GPUCache", "Crashpad", "Service Worker"));

        // ========== 其他未归类缓存（AppData 下含 Cache 的项） ==========
        AddCommand(commands, "otherCache", "cache", AppDataCacheSource(appData), AppDataCacheSource(localAppData), AppDataCacheSource(localLow));

        // ========== 需确认清理项（不可逆或影响系统功能，默认不选中） ==========
        AddConfirmableCommands(commands);

        AppLog.Debug($"[Cleanup] 初始化了 {commands.Count} 个文件清理类别");
        return commands;
    }

    /// <summary>
    /// 扫描文件/文件夹垃圾，填充每个命令的明细列表。
    /// </summary>
    /// <param name="commands">待扫描的清理命令集合。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <param name="progressCallback">扫描进度回调，可为 <c>null</c>。</param>
    /// <returns>明细非空的命令集合；无命中项时为空列表。</returns>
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
                // 🔴 宿主不产生界面文案：只回完整词条路径，类别名/数量/大小由前端渲染
                MessageKey = "pages.junkCleaner.log.scanStart",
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
                            AppLog.Debug($"[Cleanup] 扫描来源失败（可能无权限）: {source.Root} - {ex.Message}");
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
                MessageKey = "pages.junkCleaner.log.scanDoneSize",
                SizeBytes = command.Size,
                CurrentItem = command,
                CommandIndex = i + 1,
                TotalItems = totalCommands,
            });
        }

        return results;
    }

    /// <summary>
    /// 删除扫描结果中勾选的文件/文件夹或执行特殊清理。
    /// </summary>
    /// <param name="commands">待清理的命令集合，只删除明细中已勾选的项。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <param name="progressCallback">清理进度回调，可为 <c>null</c>。</param>
    /// <returns>成功 / 失败 / 取消项数汇总；失败的明细仍保留在对应命令里。</returns>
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
                MessageKey = "pages.junkCleaner.log.cleanStart",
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
                    MessageKey = "pages.junkCleaner.log.cleanNoSelection",
                    CurrentItem = command,
                    CommandIndex = i + 1,
                    TotalItems = commands.Count,
                });
                continue;
            }

            long estimatedSize = command.Size;

            try
            {
                CleanupExecutionResult result = await Task.Run(
                    () => ExecuteCleanup(command, cancellationToken), cancellationToken);

                // 🔴 只移除真正删掉的明细：失败项留在列表里（前端标红并给出原因），
                //    不能再"没删掉却从列表消失、还计入成功"。
                HashSet<string> failedPaths = result.Failures
                    .Select(f => f.FullPath)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                command.Details = command.Details
                    .Where(d => !d.IsSelected || failedPaths.Contains(d.FullPath))
                    .ToList();
                command.Size = command.Details.Sum(d => d.Size);

                // 全军覆没算失败项；只要有成功就计成功项（失败通过 PartiallyCompleted 表达）
                if (result.Failed > 0 && result.Deleted == 0)
                {
                    summary.FailedItems++;
                }
                else
                {
                    summary.SuccessItems++;
                }

                progressCallback?.Invoke(new CleanupProgress
                {
                    // 有失败 → 部分完成，进度条不能宣称全部成功
                    Status = result.Failed > 0
                        ? CleanupStatus.PartiallyCompleted
                        : CleanupStatus.Completed,
                    MessageKey = result.Failed > 0
                        ? "pages.junkCleaner.log.cleanPartial"
                        : result.FreedBytes > 0
                            ? "pages.junkCleaner.log.cleanDoneSize"
                            : "pages.junkCleaner.log.cleanDone",
                    SizeBytes = result.FreedBytes,
                    DeletedCount = result.Deleted,
                    FailedCount = result.Failed,
                    Failures = result.Failures.ToList(),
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
                AppLog.Debug($"[Cleanup] 清理文件失败: {command.Key} - {ex.Message}");
                progressCallback?.Invoke(new CleanupProgress
                {
                    Status = CleanupStatus.Failed,
                    MessageKey = "pages.junkCleaner.log.cleanFailed",
                    Detail = ex.Message,
                    CurrentItem = command,
                    CommandIndex = i + 1,
                    TotalItems = commands.Count,
                });
            }
        }

        return summary;
    }

    /// <summary>
    /// 执行清理动作（普通文件删除或特殊清理）。
    /// </summary>
    /// <param name="command">要执行的清理命令。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>本次执行的统计结果：成功数 / 失败数 / 实际释放字节 / 失败明细。</returns>
    private CleanupExecutionResult ExecuteCleanup(CleanupCommand command, CancellationToken cancellationToken)
    {
        if (command.Type == CleanupCommandType.CleanupFileCache)
        {
            int deleted = 0;
            int failed = 0;
            long freedBytes = 0;
            var failures = new List<CleanupFailure>();

            foreach (var detail in command.Details.Where(d => d.IsSelected))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    // 🔴 必须看返回值：被占用 / 无权限时 DeleteFile 返回 false，
                    //    以前这里只写 Debug 日志、上层照样算成功，用户以为空间已释放。
                    bool ok = detail.FileType switch
                    {
                        FileSystemItemType.File => CleanupFileHelper.DeleteFile(detail.FullPath),
                        FileSystemItemType.Folder => CleanupFileHelper.DeleteDirectory(detail.FullPath),
                        _ => false,
                    };

                    if (ok)
                    {
                        // 只有真正删掉的才计成功与释放量
                        deleted++;
                        freedBytes += detail.Size;
                    }
                    else
                    {
                        // Detail 留空：界面按通用词条渲染"被占用或无权限"
                        failed++;
                        failures.Add(new CleanupFailure(detail.FullPath, string.Empty));
                        AppLog.Debug($"[Cleanup] 删除失败（可能被占用或无权限）: {detail.FullPath}");
                    }
                }
                catch (Exception ex)
                {
                    // 异常原文属于数据，透传给前端填入占位符
                    failed++;
                    failures.Add(new CleanupFailure(detail.FullPath, ex.Message));
                    AppLog.Debug($"[Cleanup] 删除文件/文件夹失败: {detail.FullPath} - {ex.Message}");
                }
            }

            return new CleanupExecutionResult(deleted, failed, freedBytes, failures);
        }

        return CleanSpecialItem(command, cancellationToken);
    }

    /// <summary>
    /// 展开单个扫描来源。
    /// </summary>
    /// <param name="source">扫描来源规则。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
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

    /// <summary>
    /// 扫描单个路径：文件直接入明细，目录则枚举其直接子项。
    /// </summary>
    /// <param name="path">文件或目录的绝对路径。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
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
            foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", SafeEnumeration))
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
            AppLog.Debug($"[Cleanup] 无法访问目录: {path} - {ex.Message}");
        }
    }

    /// <summary>
    /// 按文件名模式枚举文件。
    /// </summary>
    /// <param name="root">要枚举的目录绝对路径。</param>
    /// <param name="pattern">文件名通配模式（如 <c>thumbcache_*</c>）；为空时直接返回。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    private void ScanFilePattern(string root, string? pattern, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(pattern) || !Directory.Exists(root))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(root, pattern, SafeEnumeration))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddFileDetail(file, command);
        }
    }

    /// <summary>
    /// 按子目录名模式枚举目录。
    /// </summary>
    /// <param name="root">要枚举的父目录绝对路径。</param>
    /// <param name="pattern">目录名通配模式（如 <c>found.*</c>）；为空时直接返回。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    private void ScanDirectoryPattern(string root, string? pattern, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(pattern) || !Directory.Exists(root))
        {
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(root, pattern, SafeEnumeration))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddFolderDetail(dir, command);
        }
    }

    /// <summary>
    /// 枚举浏览器 User Data 下 Default/Profile* 的 Cache/Code Cache。
    /// </summary>
    /// <param name="userDataDir">浏览器 User Data 目录绝对路径。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    private void ScanBrowserProfiles(string userDataDir, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(userDataDir))
        {
            return;
        }

        IEnumerable<string> profiles;
        try
        {
            profiles = Directory.EnumerateDirectories(userDataDir, "*", SafeEnumeration);
        }
        catch (Exception ex)
        {
            // 目录本身不可访问：跳过整项，不影响其它类别扫描
            AppLog.Debug($"[Cleanup] 无法访问浏览器数据目录: {userDataDir} - {ex.Message}");
            return;
        }

        foreach (var profile in profiles)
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

    /// <summary>
    /// 枚举 Root 直接下的 SubDirs。
    /// </summary>
    /// <param name="root">根目录绝对路径。</param>
    /// <param name="subDirs">相对 <paramref name="root"/> 的子目录名集合。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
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

    /// <summary>
    /// 枚举 Root 下每个子目录里的 SubDirs。
    /// </summary>
    /// <param name="root">根目录绝对路径，其每个直接子目录都会参与匹配。</param>
    /// <param name="subDirs">相对每个子目录的子目录名集合。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    private void ScanChildSubDirectories(string root, string[] subDirs, CleanupCommand command, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        IEnumerable<string> children;
        try
        {
            children = Directory.EnumerateDirectories(root, "*", SafeEnumeration);
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 无法访问目录: {root} - {ex.Message}");
            return;
        }

        foreach (var child in children)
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

    /// <summary>
    /// 递归枚举 AppData 下含 Cache 的项（排除已归类项）。
    /// </summary>
    /// <param name="root">AppData 类根目录绝对路径（如 Roaming / Local / LocalLow）。</param>
    /// <param name="command">明细写入的目标命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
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

    /// <summary>
    /// 判断路径（或其任意祖先目录）是否已被归类。
    /// </summary>
    /// <param name="path">待判断的绝对路径。</param>
    /// <returns>自身或某个祖先目录已在本次扫描中归类时返回 <c>true</c>。</returns>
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

    /// <summary>
    /// 添加文件明细。
    /// </summary>
    /// <param name="path">文件绝对路径，文件不存在时静默跳过。</param>
    /// <param name="command">明细写入的目标命令。</param>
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
            AppLog.Debug($"[Cleanup] 无法访问文件: {path} - {ex.Message}");
        }
    }

    /// <summary>
    /// 添加文件夹明细。
    /// </summary>
    /// <param name="path">文件夹绝对路径，不存在时静默跳过。</param>
    /// <param name="command">明细写入的目标命令。</param>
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
            AppLog.Debug($"[Cleanup] 无法访问文件夹: {path} - {ex.Message}");
        }
    }

    /// <summary>
    /// 添加需确认的清理项（不可逆或影响系统功能，默认不选中）。
    /// </summary>
    /// <param name="commands">清理命令列表，确认项会被追加到末尾。</param>
    private static void AddConfirmableCommands(List<CleanupCommand> commands)
    {
        string systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";

        commands.Add(new CleanupCommand
        {
            Key = "recycleBin",
            Group = "misc",
            Type = CleanupCommandType.EmptyRecycleBin,
            ItemType = ItemType.File,
            IsSelected = false,
        });

        commands.Add(new CleanupCommand
        {
            Key = "restorePoints",
            Group = "misc",
            Type = CleanupCommandType.DeleteRestorePoints,
            ItemType = ItemType.File,
            IsSelected = false,
        });

        string windowsOld = Path.Combine(systemDrive, "Windows.old");
        if (Directory.Exists(windowsOld))
        {
            commands.Add(new CleanupCommand
            {
                Key = "windowsOld",
                Group = "misc",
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
                Key = "hibernation",
                Group = "misc",
                Type = CleanupCommandType.DisableHibernation,
                Paths = new[] { hiberfil },
                ItemType = ItemType.File,
                IsSelected = false,
            });
        }
    }

    /// <summary>
    /// 扫描特殊清理项（回收站/系统还原点/Windows.old/休眠文件）。
    /// </summary>
    /// <param name="command">特殊清理命令。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛出 <see cref="OperationCanceledException"/>。</param>
    private void ScanSpecialItem(CleanupCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        switch (command.Type)
        {
            case CleanupCommandType.EmptyRecycleBin:
                command.Details.Add(new ScanResultDetailItem
                {
                    // 特殊项没有真实文件名/路径：只给词条键，文案由前端按语言渲染
                    NameKey = "pages.junkCleaner.commands.recycleBin.name",
                    FullPath = string.Empty,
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
                    NameKey = "pages.junkCleaner.commands.restorePoints.name",
                    FullPath = string.Empty,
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

    /// <summary>
    /// 执行特殊清理动作。
    /// </summary>
    /// <param name="command">特殊清理命令。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>执行结果（特殊项没有明细，成功记 1 项；失败抛 <see cref="HostMessageException"/>）。</returns>
    private CleanupExecutionResult CleanSpecialItem(CleanupCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        switch (command.Type)
        {
            case CleanupCommandType.EmptyRecycleBin:
                EmptyRecycleBin();
                break;
            case CleanupCommandType.DeleteRestorePoints:
                RunSystemCommandOrThrow(
                    "vssadmin.exe",
                    "delete shadows /for=C: /all /quiet",
                    "pages.junkCleaner.log.restorePointsFailed");
                break;
            case CleanupCommandType.DisableHibernation:
                RunSystemCommandOrThrow(
                    "powercfg.exe",
                    "-h off",
                    "pages.junkCleaner.log.hibernateFailed");
                break;
            case CleanupCommandType.DeleteWindowsOld:
                if (command.Paths is { Length: > 0 })
                {
                    // 🔴 返回值必须看：Windows.old 常因占用/权限删不掉，
                    //    以前忽略返回值会直接报"已完成"。
                    if (!CleanupFileHelper.DeleteDirectory(command.Paths[0]))
                    {
                        throw new HostMessageException(
                            "pages.junkCleaner.log.windowsOldFailed",
                            null,
                            command.Paths[0]);
                    }
                }
                break;
        }

        // 特殊项没有明细，成功即记 1 项（无"释放字节"概念）
        return new CleanupExecutionResult(1, 0, 0, Array.Empty<CleanupFailure>());
    }

    /// <summary>
    /// 执行系统命令，非 0 退出码视为失败。
    /// </summary>
    /// <param name="fileName">系统目录下的可执行文件名。</param>
    /// <param name="arguments">命令行参数。</param>
    /// <param name="failureKey">失败时抛出的词条键。</param>
    /// <remarks>
    /// 输出原文（stdout / stderr）只作为 <c>{detail}</c> 数据，界面文案由前端词条渲染。
    /// </remarks>
    private static void RunSystemCommandOrThrow(string fileName, string arguments, string failureKey)
    {
        (int exitCode, string stdOut, string stdErr) = RunElevated(fileName, arguments);
        if (exitCode == 0)
        {
            return;
        }

        string detail = string.IsNullOrWhiteSpace(stdErr) ? stdOut : stdErr;
        throw new HostMessageException(failureKey, null, detail.Trim());
    }

    /// <summary>
    /// 获取回收站已使用空间大小（不枚举具体文件）。
    /// </summary>
    /// <returns>回收站占用字节数；查询失败时返回 <c>0</c>。</returns>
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

    /// <summary>
    /// 清空回收站（静默，不显示确认与进度）。
    /// </summary>
    /// <remarks>
    /// 失败时抛 <see cref="HostMessageException"/>（HRESULT 作为数据），不再静默吞掉 ——
    /// 否则界面会显示"已完成"而回收站其实没清。
    /// </remarks>
    private static void EmptyRecycleBin()
    {
        const uint SHERB_NOCONFIRMATION = 0x1;
        const uint SHERB_NOPROGRESSUI = 0x2;
        const uint SHERB_NOSOUND = 0x4;

        int result = SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        if (result != 0)
        {
            throw new HostMessageException(
                "pages.junkCleaner.log.recycleBinFailed",
                null,
                $"0x{result:X8}");
        }
    }

    /// <summary>
    /// 获取系统还原点已使用空间大小。
    /// </summary>
    /// <returns>卷影存储占用字节数；调用失败或输出无法解析时返回 <c>0</c>。</returns>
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

    /// <summary>
    /// 解析 vssadmin list shadowstorage 输出中的"已使用"空间。
    /// </summary>
    /// <param name="output">命令的标准输出原文（中英文均可）。</param>
    /// <returns>换算后的字节数；无匹配行时返回 <c>0</c>。</returns>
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

    /// <summary>
    /// 同步执行命令并返回标准输出（不提权）。
    /// </summary>
    /// <param name="fileName">可执行文件绝对路径。</param>
    /// <param name="arguments">命令行参数。</param>
    /// <returns>标准输出原文；进程启动失败或无输出时返回空字符串。</returns>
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

    /// <summary>
    /// 执行系统命令并返回退出码与输出（进程已是管理员，无需再提权）。
    /// </summary>
    /// <param name="fileName">系统目录下的可执行文件名（如 <c>vssadmin.exe</c>）。</param>
    /// <param name="arguments">命令行参数。</param>
    /// <returns>退出码与标准输出 / 标准错误；进程无法启动时退出码为 <c>-1</c>，错误原文放在 <c>StdErr</c>。</returns>
    /// <remarks>
    /// 🔴 这里不能再用 <c>UseShellExecute = true + Verb = "runas"</c>：那种组合拿不到退出码
    /// （`ExitCode` 恒为 0），正是"失败也报成功"的来源。应用清单本身是 <c>requireAdministrator</c>，
    /// 进程已经是管理员，直接重定向输出即可。
    /// </remarks>
    private static (int ExitCode, string StdOut, string StdErr) RunElevated(string fileName, string arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, fileName),
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                return (-1, string.Empty, "process not started");
            }

            // 先读完两路输出再等退出，避免缓冲区写满导致进程阻塞
            string stdOut = process.StandardOutput.ReadToEnd();
            string stdErr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, stdOut, stdErr);
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 执行系统命令失败: {fileName} {arguments} - {ex.Message}");
            return (-1, string.Empty, ex.Message);
        }
    }

    // ========== 规则构造辅助方法 ==========

    /// <summary>
    /// 构造"根为目录，枚举其直接内容"的扫描来源。
    /// </summary>
    /// <param name="path">目录绝对路径。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource DirSource(string path) => new() { Kind = FileScanKind.Directories, Root = path };

    /// <summary>
    /// 构造"根即单个文件"的扫描来源。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource FileSource(string path) => new() { Kind = FileScanKind.Files, Root = path };

    /// <summary>
    /// 构造"按文件名模式枚举"的扫描来源。
    /// </summary>
    /// <param name="root">要枚举的目录绝对路径。</param>
    /// <param name="pattern">文件名通配模式（如 <c>*.log</c>）。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource FilePatternSource(string root, string pattern) => new() { Kind = FileScanKind.FilePattern, Root = root, Pattern = pattern };

    /// <summary>
    /// 构造"按子目录名模式枚举"的扫描来源。
    /// </summary>
    /// <param name="root">要枚举的父目录绝对路径。</param>
    /// <param name="pattern">目录名通配模式（如 <c>found.*</c>）。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource DirPatternSource(string root, string pattern) => new() { Kind = FileScanKind.DirectoryPattern, Root = root, Pattern = pattern };

    /// <summary>
    /// 构造"枚举浏览器配置文件缓存"的扫描来源。
    /// </summary>
    /// <param name="userDataDir">浏览器 User Data 目录绝对路径。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource BrowserSource(string userDataDir) => new() { Kind = FileScanKind.BrowserProfiles, Root = userDataDir };

    /// <summary>
    /// 构造"枚举根目录直接子目录"的扫描来源。
    /// </summary>
    /// <param name="root">根目录绝对路径。</param>
    /// <param name="subDirs">相对根目录的子目录名，可含多层相对路径。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource SubDirSource(string root, params string[] subDirs) => new() { Kind = FileScanKind.SubDirectories, Root = root, SubDirs = subDirs };

    /// <summary>
    /// 构造"枚举根目录下每个子目录的子目录"的扫描来源。
    /// </summary>
    /// <param name="root">根目录绝对路径。</param>
    /// <param name="subDirs">相对每个子目录的子目录名，可含多层相对路径。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource ChildSubDirSource(string root, params string[] subDirs) => new() { Kind = FileScanKind.ChildSubDirectories, Root = root, SubDirs = subDirs };

    /// <summary>
    /// 构造"递归枚举含 Cache 的项"的兜底扫描来源。
    /// </summary>
    /// <param name="root">AppData 类根目录绝对路径。</param>
    /// <returns>扫描来源规则。</returns>
    private static ScanSource AppDataCacheSource(string root) => new() { Kind = FileScanKind.AppDataCache, Root = root };

    /// <summary>
    /// 添加文件清理类别命令（仅登记规则，扫描时才展开）。
    /// </summary>
    /// <param name="commands">清理命令列表。</param>
    /// <param name="key">稳定标识（英文 camelCase，前端按它查词条，不可随意改名）。</param>
    /// <param name="group">分组标识（browser/dev/app/report/cache/misc/registry）。</param>
    /// <param name="sources">扫描来源规则。</param>
    private static void AddCommand(List<CleanupCommand> commands, string key, string group, params ScanSource[] sources)
    {
        var rule = new FileScanRule();
        rule.Sources.AddRange(sources);

        commands.Add(new CleanupCommand
        {
            Key = key,
            Group = group,
            Type = CleanupCommandType.CleanupFileCache,
            ItemType = ItemType.File,
            Tag = rule,
        });
    }

    /// <summary>
    /// 对应 Win32 <c>SHQUERYRBINFO</c>：查询回收站占用的字节数与项数（调用前须先填 <c>CbSize</c>）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        /// <summary>
        /// 结构体大小（字节），调用前必须赋值。
        /// </summary>
        public int CbSize;

        /// <summary>
        /// 回收站占用字节数。
        /// </summary>
        public long Size;

        /// <summary>
        /// 回收站中的项数。
        /// </summary>
        public long NumItems;
    }

    /// <summary>
    /// 清空回收站（Win32）。
    /// </summary>
    /// <param name="hwnd">父窗口句柄，可为 <see cref="IntPtr.Zero"/>。</param>
    /// <param name="pszRootPath">指定驱动器根路径；为 <c>null</c> 表示所有驱动器。</param>
    /// <param name="dwFlags">行为标志位，见 SHERB_* 常量。</param>
    /// <returns>HRESULT，<c>0</c> 表示成功。</returns>
    [DllImport("shell32.dll")]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    /// <summary>
    /// 查询回收站占用情况（Win32）。
    /// </summary>
    /// <param name="pszRootPath">指定驱动器根路径；为 <c>null</c> 表示所有驱动器。</param>
    /// <param name="pShQueryRbInfo">接收结果的 <see cref="ShQueryRbInfo"/> 结构，<c>CbSize</c> 需预先赋值。</param>
    /// <returns>HRESULT，<c>0</c> 表示成功。</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pShQueryRbInfo);
}
