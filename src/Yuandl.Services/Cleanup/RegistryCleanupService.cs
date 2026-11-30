// 【模块】src/Yuandl.Services/Cleanup/RegistryCleanupService.cs
// 【前端入口】经宿主桥接 NativeBridge.Cleanup 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Yuandl.Services.RegistryWrap;

namespace Yuandl.Services.Cleanup;

/// <summary>
/// 注册表清理服务 - 负责无效注册表项的扫描与清理。
/// </summary>
/// <remarks>
/// <para>
/// 采用"先扫描、后删除"模式：扫描阶段找出指向不存在文件/目录的无效注册表项，
/// 清理阶段只删除用户在扫描结果中勾选的项。
/// </para>
/// <para>
/// 日志走 <see cref="AppLog.Debug(string)"/>。
/// </para>
/// </remarks>
public sealed class RegistryCleanupService : ICleanupService
{
    /// <summary>
    /// 初始化注册表清理命令。
    /// </summary>
    /// <returns>10 个注册表清理命令，覆盖卸载项、文件关联、COM、启动项、字体等类别。</returns>
    public List<CleanupCommand> InitializeCommands()
    {
        var commands = new List<CleanupCommand>
        {
            new()
            {
                Key = "invalidUninstallEntries",
                Group = "registry",
                Command = new[]
                {
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                },
                Type = CleanupCommandType.CleanInvalidUninstallEntries,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidFileAssociations",
                Group = "registry",
                Command = new[] { "HKEY_CLASSES_ROOT" },
                Type = CleanupCommandType.CleanInvalidFileAssociations,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidComEntries",
                Group = "registry",
                Command = new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\CLSID" },
                Type = CleanupCommandType.CleanInvalidCOMEntries,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidStartupEntries",
                Group = "registry",
                Command = new[]
                {
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
                    @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
                    @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                },
                Type = CleanupCommandType.CleanInvalidStartupEntries,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidClassEntries",
                Group = "registry",
                Command = new[] { "HKEY_CLASSES_ROOT" },
                Type = CleanupCommandType.CleanInvalidClassEntries,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidSharedDlls",
                Group = "registry",
                Command = new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs" },
                Type = CleanupCommandType.CleanInvalidSharedDlls,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidAppPaths",
                Group = "registry",
                Command = new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths" },
                Type = CleanupCommandType.CleanInvalidAppPaths,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidMuiCache",
                Group = "registry",
                Command = new[] { @"HKEY_CURRENT_USER\Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\MuiCache" },
                Type = CleanupCommandType.CleanInvalidMuiCache,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidHelpFiles",
                Group = "registry",
                Command = new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Help" },
                Type = CleanupCommandType.CleanInvalidHelpFiles,
                ItemType = ItemType.Registry,
            },
            new()
            {
                Key = "invalidFonts",
                Group = "registry",
                Command = new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts" },
                Type = CleanupCommandType.CleanInvalidFonts,
                ItemType = ItemType.Registry,
            },
        };

        AppLog.Debug($"[Cleanup] 初始化了 {commands.Count} 个注册表清理命令");
        return commands;
    }

    /// <summary>
    /// 扫描注册表，找出指向不存在文件/目录的无效项。
    /// </summary>
    /// <param name="commands">待扫描的清理命令集合，每项含一类注册表的根路径。</param>
    /// <param name="cancellationToken">取消令牌，循环中逐项检查。</param>
    /// <param name="progressCallback">进度回调；为 <c>null</c> 时不汇报进度。</param>
    /// <returns>扫描后的命令集合，<c>Details</c> 为命中的无效项，<c>Size</c> 为按 1KB/项 估算的合计大小。</returns>
    public List<CleanupCommand> Scan(
        List<CleanupCommand> commands,
        CancellationToken cancellationToken,
        Action<CleanupProgress>? progressCallback = null)
    {
        var results = new List<CleanupCommand>();
        int totalCommands = commands.Count;

        for (int i = 0; i < commands.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var command = commands[i];
            command.Size = 0;
            command.Details.Clear();

            if (command.Command == null || command.Command.Length == 0)
            {
                continue;
            }

            progressCallback?.Invoke(new CleanupProgress
            {
                Status = CleanupStatus.Scanning,
                // 🔴 宿主不产生界面文案：只回完整词条路径，类别名/数量由前端渲染
                MessageKey = "pages.junkCleaner.log.scanStart",
                CurrentItem = command,
                CommandIndex = i,
                TotalItems = totalCommands,
            });

            try
            {
                switch (command.Type)
                {
                    case CleanupCommandType.CleanInvalidUninstallEntries:
                        ScanInvalidUninstallEntries(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidFileAssociations:
                        ScanInvalidFileAssociations(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidCOMEntries:
                        ScanInvalidCOMEntries(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidStartupEntries:
                        ScanInvalidStartupEntries(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidClassEntries:
                        ScanInvalidClassEntries(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidSharedDlls:
                        ScanInvalidSharedDlls(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidAppPaths:
                        ScanInvalidAppPaths(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidMuiCache:
                        ScanInvalidMuiCache(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidHelpFiles:
                        ScanInvalidHelpFiles(command, command, cancellationToken);
                        break;
                    case CleanupCommandType.CleanInvalidFonts:
                        ScanInvalidFonts(command, command, cancellationToken);
                        break;
                }

                command.Size = command.Details.Sum(d => d.Size);
                command.Details = new List<ScanResultDetailItem>(command.Details);
                results.Add(command);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Debug($"[Cleanup] 扫描注册表失败: {command.Key} - {ex.Message}");
            }

            progressCallback?.Invoke(new CleanupProgress
            {
                Status = CleanupStatus.Completed,
                MessageKey = "pages.junkCleaner.log.scanDone",
                CurrentItem = command,
                CommandIndex = i + 1,
                TotalItems = totalCommands,
            });
        }

        return results;
    }

    /// <summary>
    /// 清理扫描结果中勾选的无效注册表项。
    /// </summary>
    /// <param name="commands">扫描结果，只有 <c>IsSelected</c> 为 <c>true</c> 的明细会被删除。</param>
    /// <param name="cancellationToken">取消令牌；取消时抛出 <see cref="OperationCanceledException"/>。</param>
    /// <param name="progressCallback">进度回调；为 <c>null</c> 时不汇报进度。</param>
    /// <returns>清理汇总，含成功、失败、取消的命令数与合计大小。</returns>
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
            if (selectedDetails.Count == 0)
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

            // 备份目录由本次执行结果带回（注册表删除不可撤销 → 清理前先导出 .reg）
            string backupPath = string.Empty;

            try
            {
                CleanupExecutionResult result = await Task.Run(
                    () =>
                    {
                        CleanupExecutionResult r = ExecuteRegistryCleanup(command, cancellationToken, out string dir);
                        backupPath = dir;
                        return r;
                    },
                    cancellationToken);

                // 🔴 只移除真正删掉的明细：失败项留在列表里（前端标红并给出原因）
                HashSet<string> failedPaths = result.Failures
                    .Select(f => f.FullPath)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                command.Details = command.Details
                    .Where(d => !d.IsSelected || failedPaths.Contains(d.FullPath))
                    .ToList();
                command.Size = command.Details.Sum(d => d.Size);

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
                    Status = result.Failed > 0
                        ? CleanupStatus.PartiallyCompleted
                        : CleanupStatus.Completed,
                    MessageKey = result.Failed > 0
                        ? "pages.junkCleaner.log.cleanPartial"
                        : "pages.junkCleaner.log.cleanDone",
                    DeletedCount = result.Deleted,
                    FailedCount = result.Failed,
                    Failures = result.Failures.ToList(),
                    BackupPath = backupPath,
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
                AppLog.Debug($"[Cleanup] 清理注册表失败: {command.Key} - {ex.Message}");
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
    /// 扫描无效的软件卸载条目（InstallLocation/UninstallString/DisplayIcon 均不存在）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供待扫描的 Uninstall 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidUninstallEntries(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var subKeyName in key.GetSubKeyNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        using var subKey = key.OpenSubKey(subKeyName, false);
                        if (subKey == null)
                        {
                            continue;
                        }

                        // 提取安装目录、卸载命令、显示图标三个可能的目标路径
                        var installLocation = subKey.GetStringValue("InstallLocation").Trim().Trim('"');
                        string uninstallExe = ExtractExecutablePath(subKey.GetStringValue("UninstallString"));
                        string displayIcon = ExtractIconPath(subKey.GetStringValue("DisplayIcon"));

                        // 至少提取到一个目标，且所有目标均不存在时才判定为无效
                        bool hasAnyTarget = !string.IsNullOrEmpty(installLocation) || !string.IsNullOrEmpty(uninstallExe) || !string.IsNullOrEmpty(displayIcon);
                        bool hasValidTarget =
                            (!string.IsNullOrEmpty(installLocation) && Directory.Exists(installLocation)) ||
                            (!string.IsNullOrEmpty(uninstallExe) && File.Exists(uninstallExe)) ||
                            (!string.IsNullOrEmpty(displayIcon) && File.Exists(displayIcon));

                        if (hasAnyTarget && !hasValidTarget)
                        {
                            scanResult.Details.Add(CreateRegistryDetail(subKeyName, $"{fullPath}\\{subKeyName}"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效卸载条目失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的文件关联（扩展名指向不存在的 ProgId）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供待扫描的类根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidFileAssociations(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();

                    if (fullPath.Contains('\\'))
                    {
                        string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);
                        using var classesRoot = baseKey.OpenSubKey(subKeyPath, false);
                        if (classesRoot == null)
                        {
                            continue;
                        }

                        ScanFileAssociations(classesRoot, fullPath, scanResult, cancellationToken);
                    }
                    else
                    {
                        // 直接使用根键（如 HKEY_CLASSES_ROOT）
                        ScanFileAssociations(baseKey, fullPath, scanResult, cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效文件关联失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描文件关联的辅助方法。
    /// </summary>
    /// <param name="classesRoot">已打开的 HKEY_CLASSES_ROOT（或其子键）。</param>
    /// <param name="basePath">根键全路径，用于拼出明细的完整路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanFileAssociations(IRegistryKey classesRoot, string basePath, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        var subKeyNames = classesRoot.GetSubKeyNames();

        var progIdsToCheck = new List<string>();
        var progIdDetails = new List<(string subKeyName, string progId)>();

        foreach (var subKeyName in subKeyNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 仅处理非系统扩展名
            if (!subKeyName.StartsWith(".") || IsSystemExtension(subKeyName))
            {
                continue;
            }

            using var extKey = classesRoot.OpenSubKey(subKeyName, false);
            var defaultValue = extKey?.GetStringValue("") ?? string.Empty;
            if (string.IsNullOrEmpty(defaultValue))
            {
                continue;
            }

            progIdsToCheck.Add(defaultValue);
            progIdDetails.Add((subKeyName, defaultValue));
        }

        // 批量检查 ProgId 是否存在
        var invalidProgIds = new HashSet<string>();
        Parallel.For(0, progIdsToCheck.Count, i =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsValidFileAssociation(progIdsToCheck[i]))
            {
                lock (invalidProgIds)
                {
                    invalidProgIds.Add(progIdsToCheck[i]);
                }
            }
        });

        foreach (var (subKeyName, progId) in progIdDetails)
        {
            if (invalidProgIds.Contains(progId))
            {
                scanResult.Details.Add(CreateRegistryDetail(subKeyName, $"{basePath}\\{subKeyName}"));
            }
        }
    }

    /// <summary>
    /// 扫描无效的 COM 组件（组件文件不存在）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供待扫描的 CLSID 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidCOMEntries(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var pathsToCheck = new List<string>();
            var pathDetails = new List<(string subKeyName, string fullPath)>();

            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var clsidKey = baseKey.OpenSubKey(subKeyPath, false);
                    if (clsidKey == null)
                    {
                        continue;
                    }

                    foreach (var subKeyName in clsidKey.GetSubKeyNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        using var classKey = clsidKey.OpenSubKey(subKeyName, false);
                        // 获取进程内/本地服务器路径
                        var inprocServer = classKey?.OpenSubKey("InprocServer32");
                        var localServer = classKey?.OpenSubKey("LocalServer32");

                        string serverPath = string.Empty;
                        if (inprocServer != null)
                        {
                            serverPath = inprocServer.GetStringValue("");
                        }
                        else if (localServer != null)
                        {
                            serverPath = localServer.GetStringValue("");
                        }

                        if (!string.IsNullOrEmpty(serverPath))
                        {
                            pathsToCheck.Add(serverPath);
                            pathDetails.Add((subKeyName, $"{fullPath}\\{subKeyName}"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }

            if (pathsToCheck.Count == 0)
            {
                return;
            }

            // 批量检查文件是否存在
            var existsResults = new bool[pathsToCheck.Count];
            Parallel.For(0, pathsToCheck.Count, i => existsResults[i] = File.Exists(pathsToCheck[i]));

            for (int i = 0; i < pathsToCheck.Count; i++)
            {
                if (existsResults[i])
                {
                    continue;
                }

                var (subKeyName, fullPath) = pathDetails[i];
                scanResult.Details.Add(CreateRegistryDetail(subKeyName, fullPath));
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效COM组件失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的启动项（启动程序不存在）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供待扫描的 Run/RunOnce 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidStartupEntries(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var pathsToCheck = new List<string>();
            var pathDetails = new List<(string valueName, string keyPath)>();

            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var value = key.GetStringValue(valueName);
                        if (string.IsNullOrEmpty(value))
                        {
                            continue;
                        }

                        var exePath = ExtractExecutablePath(value);
                        if (!string.IsNullOrEmpty(exePath))
                        {
                            pathsToCheck.Add(exePath);
                            // 启动项是"键"下的"值"，删除时记录键路径与值名
                            pathDetails.Add((valueName, fullPath));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }

            if (pathsToCheck.Count == 0)
            {
                return;
            }

            var existsResults = new bool[pathsToCheck.Count];
            Parallel.For(0, pathsToCheck.Count, i => existsResults[i] = File.Exists(pathsToCheck[i]));

            for (int i = 0; i < pathsToCheck.Count; i++)
            {
                if (existsResults[i])
                {
                    continue;
                }

                var (valueName, keyPath) = pathDetails[i];
                scanResult.Details.Add(CreateRegistryDetail(valueName, keyPath));
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效启动项失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的类注册（类关联的可执行文件不存在）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供待扫描的类根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidClassEntries(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();

                    if (fullPath.Contains("\\"))
                    {
                        string subKeyPath = fullPath.Substring(fullPath.IndexOf("\\") + 1);
                        using var classesRoot = baseKey.OpenSubKey(subKeyPath, false);
                        if (classesRoot == null)
                        {
                            continue;
                        }

                        ScanClassEntries(classesRoot, fullPath, scanResult, cancellationToken);
                    }
                    else
                    {
                        // 直接使用根键（如 HKEY_CLASSES_ROOT）
                        ScanClassEntries(baseKey, fullPath, scanResult, cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效类注册失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描类注册的辅助方法。
    /// </summary>
    /// <param name="classesRoot">已打开的 HKEY_CLASSES_ROOT（或其子键）。</param>
    /// <param name="basePath">根键全路径，用于拼出明细的完整路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanClassEntries(IRegistryKey classesRoot, string basePath, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        var subKeyNames = classesRoot.GetSubKeyNames();

        var pathsToCheck = new List<string>();
        var pathDetails = new List<(string subKeyName, string fullPath)>();

        foreach (var subKeyName in subKeyNames)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 排除文件扩展名、过短键名与系统关键类键（删除会导致程序无法打开）
            if (subKeyName.StartsWith(".") || subKeyName.Length <= 2 || IsSystemClassKey(subKeyName))
            {
                continue;
            }

            using var classKey = classesRoot.OpenSubKey(subKeyName, false);
            var shellKey = classKey?.OpenSubKey("shell");
            if (shellKey == null)
            {
                continue;
            }

            using var commandKey = shellKey.OpenSubKey("open\\command");
            var commandValue = commandKey?.GetStringValue("");
            if (string.IsNullOrEmpty(commandValue))
            {
                continue;
            }

            var exePath = ExtractExecutablePath(commandValue);
            if (!string.IsNullOrEmpty(exePath))
            {
                pathsToCheck.Add(exePath);
                // 记录类根键路径，删除时移除整个类键
                pathDetails.Add((subKeyName, $"{basePath}\\{subKeyName}"));
            }
        }

        if (pathsToCheck.Count == 0)
        {
            return;
        }

        var existsResults = new bool[pathsToCheck.Count];
        Parallel.For(0, pathsToCheck.Count, i => existsResults[i] = File.Exists(pathsToCheck[i]));

        for (int i = 0; i < pathsToCheck.Count; i++)
        {
            if (existsResults[i])
            {
                continue;
            }

            var (subKeyName, fullPath) = pathDetails[i];
            scanResult.Details.Add(CreateRegistryDetail(subKeyName, fullPath));
        }
    }

    /// <summary>
    /// 创建注册表明细项。
    /// </summary>
    /// <param name="name">明细显示名（子键名或值名）。</param>
    /// <param name="fullPath">注册表完整路径。</param>
    /// <returns>默认勾选、大小按 1KB 估算的注册表明细项。</returns>
    private static ScanResultDetailItem CreateRegistryDetail(string name, string fullPath)
    {
        return new ScanResultDetailItem
        {
            Name = name,
            FullPath = fullPath,
            Size = 1024, // 每个注册表项按 1KB 估算
            IsSelected = true,
            ItemType = ItemType.Registry,
            FileType = FileSystemItemType.Registry,
        };
    }

    /// <summary>
    /// 扫描无效的共享DLL残留（值名指向不存在的DLL文件）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供 SharedDLLs 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidSharedDlls(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        // 共享DLL的值名为DLL文件路径，路径不存在即为残留
                        string dllPath = Environment.ExpandEnvironmentVariables(valueName);
                        if (!File.Exists(dllPath))
                        {
                            scanResult.Details.Add(CreateRegistryDetail(valueName, fullPath));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效共享DLL失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的应用程序路径（App Paths 默认值指向不存在的程序）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供 App Paths 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidAppPaths(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var subKeyName in key.GetSubKeyNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        using var appKey = key.OpenSubKey(subKeyName, false);
                        string exePath = ExtractExecutablePath(appKey?.GetStringValue("") ?? string.Empty);

                        // 应用程序路径的默认值为可执行文件路径，不存在即为无效
                        if (!string.IsNullOrEmpty(exePath) && !File.Exists(exePath))
                        {
                            scanResult.Details.Add(CreateRegistryDetail(subKeyName, $"{fullPath}\\{subKeyName}"));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效应用程序路径失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的MUI缓存（值名指向不存在的文件）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供 MuiCache 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidMuiCache(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        // 值名可能是 <文件路径> 或 <文件路径>.<属性后缀>
                        string filePath = StripMuiCacheSuffix(valueName);
                        if (string.IsNullOrEmpty(filePath))
                        {
                            continue;
                        }

                        if (!File.Exists(filePath))
                        {
                            scanResult.Details.Add(CreateRegistryDetail(valueName, fullPath));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效MUI缓存失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的帮助文件（值指向不存在的 .hlp/.chm 文件）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供 Windows Help 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidHelpFiles(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        string helpPath = ExtractHelpFilePath(valueName, key.GetStringValue(valueName));
                        if (string.IsNullOrEmpty(helpPath))
                        {
                            continue;
                        }

                        if (!File.Exists(helpPath))
                        {
                            scanResult.Details.Add(CreateRegistryDetail(valueName, fullPath));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效帮助文件失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 扫描无效的字体注册（字体文件不存在）。
    /// </summary>
    /// <param name="command">清理命令，其 <c>Command</c> 提供 Fonts 根路径。</param>
    /// <param name="scanResult">无效明细的写入目标。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private static void ScanInvalidFonts(CleanupCommand command, CleanupCommand scanResult, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string windowsFonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

        try
        {
            foreach (var fullPath in command.Command)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    IRegistryKey baseKey = fullPath.GetRegistryKey();
                    string subKeyPath = fullPath.Substring(fullPath.IndexOf('\\') + 1);

                    using var key = baseKey.OpenSubKey(subKeyPath, false);
                    if (key == null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var fontFile = key.GetStringValue(valueName);
                        if (string.IsNullOrEmpty(fontFile))
                        {
                            continue;
                        }

                        // 字体注册值通常是文件名，拼接到 Fonts 目录；若已是绝对路径则直接使用
                        string fontPath = Path.IsPathRooted(fontFile) ? fontFile : Path.Combine(windowsFonts, fontFile);
                        if (!File.Exists(fontPath))
                        {
                            scanResult.Details.Add(CreateRegistryDetail(valueName, fullPath));
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Debug($"[Cleanup] 处理注册表路径失败: {fullPath} - {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 扫描无效字体注册失败 - {ex.Message}");
        }
    }

    /// <summary>
    /// 去掉 MUI 缓存值名的属性后缀，还原文件路径。
    /// </summary>
    /// <param name="valueName">MuiCache 的值名（可能带属性后缀）。</param>
    /// <returns>展开环境变量后的文件路径；无法解析时返回空串。</returns>
    private static string StripMuiCacheSuffix(string valueName)
    {
        if (string.IsNullOrEmpty(valueName))
        {
            return string.Empty;
        }

        string[] suffixes =
        {
            ".FriendlyAppName", ".ApplicationCompany", ".FileDescription", ".ProductName",
            ".LegalCopyright", ".OriginalFilename", ".FileVersion", ".LegalTrademarks",
        };

        foreach (var suffix in suffixes)
        {
            if (valueName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return Environment.ExpandEnvironmentVariables(valueName.Substring(0, valueName.Length - suffix.Length));
            }
        }

        return Environment.ExpandEnvironmentVariables(valueName);
    }

    /// <summary>
    /// 提取帮助文件路径（优先取值为路径，其次取值名）。
    /// </summary>
    /// <param name="valueName">注册表值名，作为备选路径来源。</param>
    /// <param name="value">注册表值内容，优先作为路径来源。</param>
    /// <returns>展开环境变量后的帮助文件路径；不是 .hlp/.chm 时返回空串。</returns>
    private static string ExtractHelpFilePath(string valueName, string value)
    {
        string candidate = value;
        if (string.IsNullOrEmpty(candidate) || !IsHelpFile(candidate))
        {
            candidate = valueName;
        }

        if (!IsHelpFile(candidate))
        {
            return string.Empty;
        }

        return Environment.ExpandEnvironmentVariables(candidate.Trim().Trim('"'));
    }

    /// <summary>
    /// 判断路径是否为帮助文件（.hlp/.chm）。
    /// </summary>
    /// <param name="path">待判断的路径或文件名。</param>
    /// <returns>扩展名为 <c>.hlp</c> 或 <c>.chm</c>（忽略大小写）时为 <c>true</c>。</returns>
    private static bool IsHelpFile(string path)
    {
        return path.EndsWith(".hlp", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".chm", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 执行注册表清理（删除勾选的子键或键值）。
    /// </summary>
    /// <param name="command">清理命令。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="backupPath">清理前导出的 .reg 备份目录（失败时为空串）。</param>
    /// <returns>执行结果（成功 / 失败数量与失败明细）。</returns>
    /// <remarks>
    /// 注册表删除不可撤销，因此**先导出备份再删**：备份失败不阻塞删除（否则清理功能直接不可用），
    /// 但删除失败的项必须如实统计并留在列表里。
    /// </remarks>
    private static CleanupExecutionResult ExecuteRegistryCleanup(
        CleanupCommand command,
        CancellationToken cancellationToken,
        out string backupPath)
    {
        var selectedDetails = command.Details.Where(d => d.IsSelected && d.ItemType == ItemType.Registry).ToList();

        // 备份目录：%TEMP%\Yuandl\junkcleaner\yyyyMMdd-HHmmss
        backupPath = string.Empty;
        string backupDir = Path.Combine(
            Path.GetTempPath(),
            "Yuandl",
            "junkcleaner",
            DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        try
        {
            Directory.CreateDirectory(backupDir);
            backupPath = backupDir;
        }
        catch (Exception ex)
        {
            // 备份失败只记日志：不因此阻止清理，但要能从日志看出"这次没有备份"
            AppLog.Debug($"[Cleanup] 创建注册表备份目录失败: {backupDir} - {ex.Message}");
            backupDir = string.Empty;
        }

        int deleted = 0;
        int failed = 0;
        var failures = new List<CleanupFailure>();
        int exportIndex = 0;

        foreach (var detail in selectedDetails)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (!TrySplitRegistryPath(detail.FullPath, out var baseKey, out var subKeyPath) || baseKey == null)
                {
                    failed++;
                    failures.Add(new CleanupFailure(detail.FullPath, "invalidRegistryPath"));
                    AppLog.Debug($"[Cleanup] 无效的注册表路径: {detail.FullPath}");
                    continue;
                }

                // 清理前导出（值类型导出所在键即可，整键导出能覆盖单个值）
                if (backupDir.Length > 0)
                {
                    exportIndex++;
                    TryExportRegistryKey(detail.FullPath, backupDir, exportIndex);
                }

                // 部分类型是"键"下的"值"，其余类型是"子键"
                if (IsValueCleanupType(command.Type))
                {
                    using var key = baseKey.OpenSubKey(subKeyPath, true);
                    if (key == null)
                    {
                        // 扫描与清理之间键已消失：不算失败（目标已不存在）
                        deleted++;
                        continue;
                    }

                    key.DeleteValue(detail.Name, false);
                }
                else
                {
                    // 递归删除（这些键通常包含子键，如 CLSID/类注册等）
                    baseKey.DeleteSubKeyTree(subKeyPath, false);
                }

                deleted++;
                AppLog.Debug($"[Cleanup] 已删除注册表项: {detail.FullPath}");
            }
            catch (Exception ex)
            {
                // 异常原文属于数据，透传给前端填入 {detail}
                failed++;
                failures.Add(new CleanupFailure(detail.FullPath, ex.Message));
                AppLog.Debug($"[Cleanup] 删除注册表项失败: {detail.FullPath} - {ex.Message}");
            }
        }

        return new CleanupExecutionResult(deleted, failed, 0, failures);
    }

    /// <summary>
    /// 用 reg.exe 导出注册表项到备份目录（失败只记日志，不阻塞删除）。
    /// </summary>
    /// <param name="fullPath">注册表完整路径（<c>HKCU\Software\...</c>）。</param>
    /// <param name="backupDir">备份目录。</param>
    /// <param name="index">本次清理内的序号（用于生成不重名的文件名）。</param>
    private static void TryExportRegistryKey(string fullPath, string backupDir, int index)
    {
        try
        {
            // 文件名：序号 + 路径去掉反斜杠（避免非法字符），过长时截断
            string safeName = fullPath.Replace('\\', '_').Replace(':', '_');
            if (safeName.Length > 80)
            {
                safeName = safeName.Substring(0, 80);
            }

            string file = Path.Combine(backupDir, $"{index:D3}_{safeName}.reg");
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "reg.exe"),
                Arguments = $"export \"{fullPath}\" \"{file}\" /y",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            using var process = Process.Start(startInfo);
            process?.WaitForExit(5000);
        }
        catch (Exception ex)
        {
            AppLog.Debug($"[Cleanup] 导出注册表备份失败: {fullPath} - {ex.Message}");
        }
    }

    /// <summary>
    /// 判断该清理类型是删除"值"还是删除"子键"。
    /// </summary>
    /// <param name="type">清理命令类型。</param>
    /// <returns>该类型按「删除键值」处理时为 <c>true</c>，否则按「删除子键」处理。</returns>
    private static bool IsValueCleanupType(CleanupCommandType type)
    {
        return type is CleanupCommandType.CleanInvalidStartupEntries
            or CleanupCommandType.CleanInvalidSharedDlls
            or CleanupCommandType.CleanInvalidMuiCache
            or CleanupCommandType.CleanInvalidHelpFiles
            or CleanupCommandType.CleanInvalidFonts;
    }

    /// <summary>
    /// 拆分注册表完整路径为根键与子键路径。
    /// </summary>
    /// <param name="fullPath">注册表完整路径，如 <c>HKEY_CURRENT_USER\Software\...</c>。</param>
    /// <param name="baseKey">解析出的根键；失败时为 <c>null</c>。</param>
    /// <param name="subKeyPath">根键之后的子键路径；失败时为空串。</param>
    /// <returns>路径合法（含根键且子键非空）时为 <c>true</c>。</returns>
    private static bool TrySplitRegistryPath(string fullPath, out IRegistryKey? baseKey, out string subKeyPath)
    {
        baseKey = null;
        subKeyPath = string.Empty;

        if (string.IsNullOrEmpty(fullPath))
        {
            return false;
        }

        int separatorIndex = fullPath.IndexOf('\\');
        if (separatorIndex <= 0 || separatorIndex == fullPath.Length - 1)
        {
            return false;
        }

        try
        {
            baseKey = fullPath.GetRegistryKey();
        }
        catch
        {
            return false;
        }

        subKeyPath = fullPath.Substring(separatorIndex + 1);
        return true;
    }

    /// <summary>
    /// 检查指定的扩展名是否为系统关键扩展名。
    /// </summary>
    /// <param name="extension">带点号的扩展名，如 <c>.exe</c>。</param>
    /// <returns>属于系统关键扩展名（不参与清理）时为 <c>true</c>。</returns>
    private static bool IsSystemExtension(string extension)
    {
        // 系统关键扩展名不应被清理
        var systemExtensions = new[]
        {
            ".exe", ".dll", ".sys", ".com", ".bat", ".cmd", ".ps1",
            ".txt", ".ini", ".log", ".tmp", ".dat",
        };

        return Array.Exists(systemExtensions, ext => ext.Equals(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 检查类键名是否为系统关键类键（删除会导致程序/快捷方式无法打开）。
    /// </summary>
    /// <param name="subKeyName">类根键名，如 <c>exefile</c>。</param>
    /// <returns>属于系统关键类键（不可删除）时为 <c>true</c>。</returns>
    private static bool IsSystemClassKey(string subKeyName)
    {
        var systemClassKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "exefile", "lnkfile", "piffile", "cmdfile", "comfile", "batfile", "scrfile",
            "regfile", "inffile", "dllfile", "ocxfile", "ttafile", "Directory", "Folder",
            "Drive", "AllFilesystemObjects", "Unknown", "CLSID", "Applications",
            "SystemFileAssociations", "http", "https", "htmlfile", "Microsoft.Website",
        };

        return systemClassKeys.Contains(subKeyName);
    }

    /// <summary>
    /// 检查指定的程序标识符（ProgId）是否有效。
    /// </summary>
    /// <param name="progId">程序标识符，如 <c>txtfile</c>。</param>
    /// <returns>HKEY_CLASSES_ROOT 下存在该 ProgId 时为 <c>true</c>；读取异常按无效处理。</returns>
    private static bool IsValidFileAssociation(string progId)
    {
        try
        {
            using var progIdKey = Registry.ClassesRoot.OpenSubKey(progId);
            return progIdKey != null;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 从命令行字符串中提取可执行文件路径。
    /// </summary>
    /// <param name="commandLine">命令行字符串，可含引号与参数。</param>
    /// <returns>展开环境变量后的绝对路径；含 <c>%</c> 占位符或非绝对路径时返回空串。</returns>
    private static string ExtractExecutablePath(string commandLine)
    {
        try
        {
            var path = commandLine.Trim();

            if (path.StartsWith("\""))
            {
                // 处理带引号的路径
                var endQuote = path.IndexOf("\"", 1);
                if (endQuote > 0)
                {
                    path = path.Substring(1, endQuote - 1);
                }
            }
            else
            {
                // 处理不带引号的路径，取第一个空格前的内容
                var spaceIndex = path.IndexOf(" ", StringComparison.Ordinal);
                if (spaceIndex > 0)
                {
                    path = path.Substring(0, spaceIndex);
                }
            }

            string expanded = Environment.ExpandEnvironmentVariables(path);
            // 仍含 %（如 %1、%* 占位符）或不是绝对路径（如 rundll32.exe）时，视为无效路径，避免误删系统关键类
            if (expanded.Contains('%') || !Path.IsPathRooted(expanded))
            {
                return string.Empty;
            }

            return expanded;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 从 DisplayIcon 值中提取图标/可执行文件路径（去掉引号与图标索引）。
    /// </summary>
    /// <param name="displayIcon">DisplayIcon 值原文，可能带图标索引（<c>app.exe,0</c>）。</param>
    /// <returns>展开环境变量后的路径；输入为空时返回空串。</returns>
    private static string ExtractIconPath(string displayIcon)
    {
        try
        {
            if (string.IsNullOrEmpty(displayIcon))
            {
                return string.Empty;
            }

            string path = displayIcon.Trim();

            // 处理带引号的路径
            if (path.StartsWith("\""))
            {
                int endQuote = path.IndexOf("\"", 1);
                if (endQuote > 0)
                {
                    path = path.Substring(1, endQuote - 1);
                }
            }

            // 去掉图标索引（最后一个逗号后的内容）
            int commaIndex = path.LastIndexOf(',');
            if (commaIndex > 0)
            {
                path = path.Substring(0, commaIndex);
            }

            return Environment.ExpandEnvironmentVariables(path);
        }
        catch
        {
            return string.Empty;
        }
    }
}
