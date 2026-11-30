// 【模块】src/Yuandl.Services/AdbTool/AvdInstallService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using Microsoft.Extensions.Logging;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using Yuandl.Common.Helper;
using Yuandl.Entity.ExtModels;
using Yuandl.Services.AdbTool.Exceptions;
using Yuandl.Services.Helpers;
using static Yuandl.Services.AdbTool.EnvironmentConfig;

namespace Yuandl.Services.AdbTool;

/// <summary>
/// 安装服务实现类，负责Android开发环境的安装和配置
/// </summary>
public class AvdInstallService : IAvdInstallService, IDisposable
{
    /// <summary>
    /// 日志记录器。
    /// </summary>
    private readonly ILogger<AvdInstallService> _logger;
    /// <summary>
    /// ADB / AVD / sdkmanager 命令执行器。
    /// </summary>
    private readonly AvdCommandService _avdCommandService;
    /// <summary>
    /// 设备信息服务，用于枚举已有模拟器。
    /// </summary>
    private readonly IDeviceInfoService _deviceInfo;
    /// <summary>
    /// 最近一次环境检查结果；为 <c>null</c> 表示尚未检查。
    /// </summary>
    private EnvironmentCheckResult? _lastCheckResult;
    /// <summary>
    /// 下载用 HTTP 客户端（超时 5 分钟，自动解压 gzip/deflate）。
    /// </summary>
    private readonly HttpClient _httpClient;
    /// <summary>
    /// 是否已释放。
    /// </summary>
    private bool _disposed = false;

    /// <summary>
    /// 安装过程日志回调（模板日志 + 原始文本日志，后台线程触发）。
    /// </summary>
    public event Action<InstallLogEntry>? OnLogMessage;

    /// <summary>
    /// 初始化安装服务并配置下载用 HTTP 客户端。
    /// </summary>
    /// <param name="logger">日志记录器。</param>
    /// <param name="avdCommandService">ADB / AVD / sdkmanager 命令执行器。</param>
    /// <param name="deviceInfo">设备信息服务。</param>
    public AvdInstallService(
        ILogger<AvdInstallService> logger,
        AvdCommandService avdCommandService,
        IDeviceInfoService deviceInfo)
    {
        _logger = logger;
        _avdCommandService = avdCommandService;
        _deviceInfo = deviceInfo;

        // 优化 HttpClient 配置
        var httpClientHandler = new HttpClientHandler
        {
            // 启用连接池并设置最大连接数
            MaxConnectionsPerServer = 10,
            // 启用自动重定向
            AllowAutoRedirect = true,
            // 启用压缩
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
            // 禁用代理（如果不需要）
            UseProxy = false
        };

        _httpClient = new HttpClient(httpClientHandler);
        // 增加超时时间到5分钟
        _httpClient.Timeout = TimeSpan.FromMinutes(5);

        // 设置默认请求头
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Yuandl.AvdTool/1.0");
        _httpClient.DefaultRequestHeaders.AcceptEncoding.ParseAdd("gzip");
        _httpClient.DefaultRequestHeaders.AcceptEncoding.ParseAdd("deflate");
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 释放资源（受保护的虚方法）
    /// </summary>
    /// <param name="disposing">是否释放托管资源</param>
    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                // 释放托管资源
                _httpClient?.Dispose();
            }

            _disposed = true;
        }
    }

    /// <summary>
    /// 记录一条原始文本日志（外部工具输出 / 路径明细 / 异常原文，属数据）。
    /// </summary>
    /// <param name="detail">原始文本；为空白时直接忽略。</param>
    private void LogMessage(string detail)
    {
        if (string.IsNullOrWhiteSpace(detail)) return;
        OnLogMessage?.Invoke(new InstallLogEntry(Detail: detail));
        _logger.LogInformation(detail);
    }

    /// <summary>
    /// 记录一条模板日志（宿主只给词条键 + 参数，文案由前端渲染）。
    /// </summary>
    /// <param name="messageKey">前端词条键（<c>pages.adb.install.*</c>）。</param>
    /// <param name="parameters">词条占位符参数（可为空数组）。</param>
    /// <param name="detail">可选诊断原文（不上屏）。</param>
    private void LogEvent(string messageKey, (string Key, object? Value)[] parameters, string? detail = null)
    {
        var messageParams = new Dictionary<string, string>(parameters.Length);
        foreach ((string key, object? value) in parameters)
        {
            messageParams[key] = value?.ToString() ?? string.Empty;
        }

        OnLogMessage?.Invoke(new InstallLogEntry(messageKey, messageParams, detail));
        _logger.LogInformation("{MessageKey} {Detail}", messageKey, detail);
    }

    #region 检查环境

    /// <summary>
    /// 检查环境配置
    /// </summary>
    /// <returns>返回环境检查结果，包含各项环境检查的状态</returns>
    public async Task<EnvironmentCheckResult> CheckEnvironment()
    {
        var needsInstallation = false;
        _lastCheckResult = new EnvironmentCheckResult();

        try
        {
            LogEvent("pages.adb.install.checkStart", []);

            // 检查 Java 环境
            LogEvent("pages.adb.install.checkJava", []);
            _lastCheckResult.HasJava = await CheckJavaEnvironment();
            LogEvent(_lastCheckResult.HasJava ? "pages.adb.install.javaFound" : "pages.adb.install.javaMissing", []);
            if (!_lastCheckResult.HasJava) needsInstallation = true;

            // 检查 ADB
            LogEvent("pages.adb.install.checkAdb", []);
            _lastCheckResult.HasPlatformTools = await CheckAdbAvailable();
            LogEvent(_lastCheckResult.HasPlatformTools ? "pages.adb.install.adbFound" : "pages.adb.install.adbMissing", []);
            if (!_lastCheckResult.HasPlatformTools) needsInstallation = true;

            // 检查 SDK 目录
            LogEvent("pages.adb.install.checkSdkDir", []);
            var sdkDirExists = Directory.Exists(Paths.SdkDir);
            LogEvent(sdkDirExists ? "pages.adb.install.sdkDirFound" : "pages.adb.install.sdkDirMissing", []);
            if (!sdkDirExists) needsInstallation = true;

            // 检查 SDK Manager 是否存在
            var hasSdkManager = File.Exists(Paths.SdkManagerPath);
            LogEvent(hasSdkManager ? "pages.adb.install.sdkManagerFound" : "pages.adb.install.sdkManagerMissing", []);

            // 初始化已安装组件列表
            List<string> installedComponents = new List<string>();

            // 如果 SDK Manager 存在，使用 sdkmanager --list_installed 检查已安装组件
            if (hasSdkManager)
            {
                LogEvent("pages.adb.install.componentsListStart", []);
                var (listSuccess, components) = await _avdCommandService.ExecuteSdkManagerListInstalledCommand();
                if (listSuccess && components.Count > 0)
                {
                    installedComponents = components;
                    LogEvent("pages.adb.install.componentsFound", [("count", installedComponents.Count)]);
                    
                    // 显示部分已安装组件（最多显示10个）
                    foreach (var component in installedComponents)
                    {
                        LogMessage($"  - {component}");
                    }
                }
                else
                {
                    LogEvent("pages.adb.install.componentsListFallback", []);
                }
            }

            // 检查组件是否已安装
            LogEvent("pages.adb.install.requiredComponentsStart", []);
            
            // 检查 platform-tools
            _lastCheckResult.HasPlatformTools = CheckComponentInstalled(installedComponents, "platform-tools", Paths.PlatformToolsDir);
            LogEvent(_lastCheckResult.HasPlatformTools ? "pages.adb.install.platformToolsInstalled" : "pages.adb.install.platformToolsMissing", []);
            if (!_lastCheckResult.HasPlatformTools) needsInstallation = true;
            
            // 检查 platforms;android-{Versions.AndroidApiLevel}
            var hasPlatform = CheckComponentInstalled(installedComponents, $"platforms;android-", Paths.PlatformDir);
            LogEvent(hasPlatform ? "pages.adb.install.platformsInstalled" : "pages.adb.install.platformsMissing", []);
            if (!hasPlatform) needsInstallation = true;
            
            // 检查 build-tools
            _lastCheckResult.HasbuildTools = CheckComponentInstalled(installedComponents, "build-tools", Paths.BuildToolsDir);
            LogEvent(_lastCheckResult.HasbuildTools ? "pages.adb.install.buildToolsInstalled" : "pages.adb.install.buildToolsMissing", []);
            if (!_lastCheckResult.HasbuildTools) needsInstallation = true;
            
            // 检查 system-images
            _lastCheckResult.HasSystemImages = CheckComponentInstalled(installedComponents, "system-images;android-", Paths.SystemImagesDir);
            LogEvent(_lastCheckResult.HasSystemImages ? "pages.adb.install.systemImagesInstalled" : "pages.adb.install.systemImagesMissing", []);
            if (!_lastCheckResult.HasSystemImages) needsInstallation = true;
            
            // 检查 emulator
            _lastCheckResult.HasEmulator = CheckComponentInstalled(installedComponents, "emulator", Paths.EmulatorDir);
            LogEvent(_lastCheckResult.HasEmulator ? "pages.adb.install.emulatorInstalled" : "pages.adb.install.emulatorMissing", []);
            if (!_lastCheckResult.HasEmulator) needsInstallation = true;

            // 检查 AVD 目录
            LogEvent("pages.adb.install.checkAvdDir", []);
            _lastCheckResult.HasAvdHome = Directory.Exists(Paths.AndroidHome);
            LogEvent(_lastCheckResult.HasAvdHome ? "pages.adb.install.avdHomeFound" : "pages.adb.install.avdHomeMissing", []);
            if (!_lastCheckResult.HasAvdHome) needsInstallation = true;

            // 检查模拟器
            LogEvent("pages.adb.install.checkSimulators", []);
            try
            {
                _lastCheckResult.Simulators = await _deviceInfo.GetAvailableSimulators();
                _lastCheckResult.HasSimulator = _lastCheckResult.Simulators.Any();
                if (!_lastCheckResult.HasSimulator)
                {
                    LogEvent("pages.adb.install.noSimulators", []);
                    needsInstallation = true;
                }
                else
                {
                    LogEvent("pages.adb.install.simulatorsFound", [("count", _lastCheckResult.Simulators.Count)]);
                    needsInstallation = false;
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                LogEvent("pages.adb.install.simulatorAccessFailed", [("reason", ex.Message)]);
                _lastCheckResult.HasSimulator = false;
                needsInstallation = true;
            }
            catch (IOException ex)
            {
                LogEvent("pages.adb.install.simulatorReadFailed", [("reason", ex.Message)]);
                _lastCheckResult.HasSimulator = false;
                needsInstallation = true;
            }

            bool checkPassed = !needsInstallation;
            LogEvent(checkPassed ? "pages.adb.install.checkPassed" : "pages.adb.install.checkRejected", []);

            return _lastCheckResult;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogEvent("pages.adb.install.checkFailedPermission", [("reason", ex.Message)]);
            throw new EnvironmentCheckException("Environment check failed: access denied", ex);
        }
        catch (IOException ex)
        {
            LogEvent("pages.adb.install.checkFailedIo", [("reason", ex.Message)]);
            throw new EnvironmentCheckException("Environment check failed: file system error", ex);
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.checkFailedUnknown", [("reason", ex.Message)]);
            throw new EnvironmentCheckException("Environment check failed: unexpected error", ex);
        }
    }

    /// <summary>
    /// 检查组件是否已安装
    /// </summary>
    /// <param name="installedComponents">已安装组件列表</param>
    /// <param name="componentName">组件名称</param>
    /// <param name="fallbackDir">备选目录检查路径</param>
    /// <returns>如果组件已安装返回true，否则返回false</returns>
    private bool CheckComponentInstalled(List<string> installedComponents, string componentName, string fallbackDir)
    {
        // 首先检查已安装组件列表
        if (installedComponents != null && installedComponents.Any())
        {
            // 精确匹配组件名称
            if (installedComponents.Contains(componentName))
            {
                return true;
            }
            
            // 模糊匹配，例如 componentName 为 "platform-tools"，安装的是 "platform-tools;34.0.5"
            if (installedComponents.Any(c => c.StartsWith($"{componentName};", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        
        // 如果组件列表检查失败，使用目录检查作为备选方案
        try
        {
            return Directory.Exists(fallbackDir) && Directory.GetDirectories(fallbackDir).Length > 0;
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.dirCheckFailed", [("path", fallbackDir), ("reason", ex.Message)]);
            return false;
        }
    }

    /// <summary>
    /// 检查ADB工具是否可用
    /// </summary>
    /// <returns>如果ADB可用返回true，否则返回false</returns>
    private async Task<bool> CheckAdbAvailable()
    {
        try
        {
            var adbPath = Paths.AdbPath;
            if (!File.Exists(adbPath))
            {
                LogEvent("pages.adb.install.adbToolMissing", [("path", adbPath)]);
                return false;
            }
            var result = await _avdCommandService.ExecuteAdbCommand("version");
            var isValid = result.Contains("Android Debug Bridge");
            if (isValid)
            {
                var match = Regex.Match(result, @"Version (\d+\.\d+\.\d+)");
                if (match.Success)
                {
                    LogEvent("pages.adb.install.adbVersion", [("version", match.Groups[1].Value)]);
                }
            }

            return isValid;
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.adbCheckError", [("reason", ex.Message)]);
            return false;
        }
    }

    /// <summary>
    /// 检查Java环境是否正确配置
    /// </summary>
    /// <returns>如果Java环境正确配置返回true，否则返回false</returns>
    private async Task<bool> CheckJavaEnvironment()
    {
        try
        {
            string result = await ProcessHelper.StartExE("java", "-version");
            if (result.IsNullOrEmpty()) return false;
            // 检查是否包含任意一种 Java 版本信息
            var isValidJava = result.Contains("java version") ||
                             result.Contains("openjdk version") ||
                             result.Contains("version");

            if (isValidJava)
            {
                // 提取版本号
                var versionMatch = Regex.Match(result, @"version ""(\d+\.\d+\.\d+)");
                if (versionMatch.Success)
                {
                    var version = versionMatch.Groups[1].Value;
                    LogEvent("pages.adb.install.javaVersion", [("version", version)]);

                    // 检查版本是否满足要求（>= 17）
                    var majorVersion = int.Parse(version.Split('.')[0]);
                    return majorVersion >= 17;
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.javaCheckError", [("reason", ex.Message)]);
            return false;
        }
    }

    /// <summary>
    /// 检查系统是否支持虚拟化
    /// </summary>
    /// <returns>固件中已启用虚拟化（或 Hyper-V 要求项）时为 <c>true</c>；检测异常按 <c>false</c> 处理。</returns>
    private bool CheckVirtualization()
    {
        try
        {

            var output = ProcessHelper.RunExeCommand("systeminfo");
            // 检查输出中是否包含虚拟化启用的信息
            var virtualizationEnabled = output.Contains("固件中已启用虚拟化") ||
                                      output.Contains("Virtualization Enabled In Firmware") ||
                                      output.Contains("Hyper-V 要求") ||
                                      output.Contains("Hyper-V Requirements");

            if (!virtualizationEnabled)
            {
                LogEvent("pages.adb.install.virtualizationWarning", []);
                LogEvent("pages.adb.install.virtualizationHint", []);
                LogMessage("- Intel Virtualization Technology (Intel VT)");
                LogMessage("- AMD Virtualization (AMD-V)");
                LogMessage("- Virtual Machine Technology");
                return false;
            }

            LogEvent("pages.adb.install.virtualizationEnabled", []);
            return true;
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.virtualizationCheckError", [("reason", ex.Message)]);
            return false;
        }
    }

    #endregion


    #region 辅助方法

    /// <summary>
    /// 确保目录存在，不存在则创建
    /// </summary>
    /// <param name="directoryPath">目录路径</param>
    /// <exception cref="InstallationException">创建目录失败时抛出</exception>
    private void EnsureDirectoryExists(string directoryPath)
    {
        try
        {
            if (!Directory.Exists(directoryPath))
            {
                Directory.CreateDirectory(directoryPath);
                LogEvent("pages.adb.install.dirCreated", [("path", directoryPath)]);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InstallationException($"Failed to create directory {directoryPath}: access denied", ex);
        }
        catch (IOException ex)
        {
            throw new InstallationException($"Failed to create directory {directoryPath}: file system error", ex);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"Failed to create directory {directoryPath}", ex);
        }
    }

    /// <summary>
    /// 删除目录（如果存在）
    /// </summary>
    /// <param name="directoryPath">目录路径</param>
    /// <exception cref="InstallationException">删除目录失败时抛出</exception>
    private void DeleteDirectoryIfExists(string directoryPath)
    {
        if (Directory.Exists(directoryPath))
        {
            try
            {
                Directory.Delete(directoryPath, true);
                LogEvent("pages.adb.install.dirDeleted", [("path", directoryPath)]);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new InstallationException($"Failed to remove directory {directoryPath}: access denied", ex);
            }
            catch (IOException ex)
            {
                throw new InstallationException($"Failed to remove directory {directoryPath}: file is in use or locked", ex);
            }
            catch (Exception ex)
            {
                throw new InstallationException($"Failed to remove directory {directoryPath}", ex);
            }
        }
    }

    /// <summary>
    /// 删除文件（如果存在）
    /// </summary>
    /// <param name="filePath">文件路径</param>
    private void DeleteFileIfExists(string filePath)
    {
        if (File.Exists(filePath))
        {
            try
            {
                File.Delete(filePath);
                LogEvent("pages.adb.install.fileDeleted", [("path", filePath)]);
            }
            catch (Exception ex)
            {
                LogEvent("pages.adb.install.fileDeleteFailed", [("path", filePath), ("reason", ex.Message)]);
                // 不抛出异常，继续执行
            }
        }
    }

    /// <summary>
    /// 解压缩zip文件
    /// </summary>
    /// <param name="zipFilePath">zip文件路径</param>
    /// <param name="extractPath">解压路径</param>
    /// <exception cref="InstallationException">解压失败时抛出</exception>
    private void ExtractZipFile(string zipFilePath, string extractPath)
    {
        try
        {
            LogEvent("pages.adb.install.extractStart", [("file", zipFilePath), ("target", extractPath)]);

            // 确保目标目录存在
            EnsureDirectoryExists(extractPath);

            using (var archive = ZipFile.OpenRead(zipFilePath))
            {
                foreach (var entry in archive.Entries)
                {
                    var entryPath = Path.Combine(extractPath, entry.FullName);

                    // 确保目录存在
                    var entryDirectory = Path.GetDirectoryName(entryPath);
                    if (entryDirectory != null)
                    {
                        EnsureDirectoryExists(entryDirectory);
                    }

                    // 只解压文件，跳过目录项
                    if (!string.IsNullOrEmpty(entry.Name))
                    {
                        // 使用缓冲流提高效率
                        using (var entryStream = entry.Open())
                        using (var fileStream = new FileStream(
                            entryPath,
                            FileMode.Create,
                            FileAccess.Write,
                            FileShare.None,
                            bufferSize: 65536, // 64KB缓冲区
                            useAsync: false))
                        {
                            entryStream.CopyTo(fileStream, bufferSize: 65536);
                        }
                    }
                }
            }

            LogEvent("pages.adb.install.extractDone", [("file", zipFilePath), ("target", extractPath)]);
        }
        catch (FileNotFoundException ex) when (ex.FileName == zipFilePath)
        {
            throw new InstallationException($"Extraction failed: zip file not found {zipFilePath}", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new InstallationException($"Corrupted archive: failed to extract {zipFilePath}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InstallationException($"Failed to extract {zipFilePath}: access denied", ex);
        }
        catch (IOException ex)
        {
            throw new InstallationException($"Failed to extract {zipFilePath}: file system error", ex);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"Failed to extract {zipFilePath}", ex);
        }
    }

    /// <summary>
    /// 移动目录
    /// </summary>
    /// <param name="sourcePath">源路径</param>
    /// <param name="destinationPath">目标路径</param>
    /// <exception cref="InstallationException">移动目录失败时抛出</exception>
    private void MoveDirectory(string sourcePath, string destinationPath)
    {
        try
        {
            // 先确保目标目录的父目录存在
            var destinationParent = Path.GetDirectoryName(destinationPath);
            if (destinationParent != null)
            {
                EnsureDirectoryExists(destinationParent);
            }

            Directory.Move(sourcePath, destinationPath);
            LogEvent("pages.adb.install.dirMoved", [("source", sourcePath), ("target", destinationPath)]);
        }
        catch (IOException ex)
        {
            throw new InstallationException($"Failed to move directory {sourcePath} to {destinationPath}: file in use or invalid path", ex);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"Failed to move directory {sourcePath} to {destinationPath}", ex);
        }
    }

    #endregion 辅助方法

    #region 安装所需的开发环境

    /// <summary>
    /// 安装所需的开发环境
    /// </summary>
    /// <returns>返回安装结果和消息的元组</returns>
    public async Task<(bool success, string message)> InstallEnvironment(CancellationToken cancellationToken = default)
    {
        try
        {
            // 首先检查虚拟化
            if (!CheckVirtualization())
            {
                //return (false, "请在BIOS中启用CPU虚拟化后重试");
            }

            if (_lastCheckResult == null)
            {
                await CheckEnvironment();
                if (_lastCheckResult == null)
                {
                    return (false, string.Empty);
                }
            }

            LogEvent("pages.adb.install.configureStart", []);
            var success = true;

            // 根据检查结果安装缺失的组件
            if (!_lastCheckResult.HasJava)
            {
                LogEvent("pages.adb.install.installJavaStart", []);
                var (javaSuccess, javaMessage) = await InstallJava(cancellationToken);
                if (!javaSuccess)
                {
                    LogMessage(javaMessage);
                    return (false, javaMessage);
                }
            }

            // 设置环境变量
            LogEvent("pages.adb.install.configureEnvVarsStart", []);
            SetSystemEnvironmentVariables();

            if (!_lastCheckResult.HasPlatformTools || !File.Exists(Paths.SdkManagerPath))
            {
                // 安装 Android SDK Command-line Tools
                LogEvent("pages.adb.install.installCmdToolsStart", []);
                var (cmdSuccess, cmdMessage) = await InstallCommandLineTools(cancellationToken);
                if (!cmdSuccess)
                {
                    LogMessage(cmdMessage);
                    return (false, cmdMessage);
                }
            }
            // 检查并安装缺失的 SDK 组件
            var requiredPackages = new List<string>();

            if (!_lastCheckResult.HasPlatformTools)
                requiredPackages.Add("platform-tools");

            if (!_lastCheckResult.HasEmulator)
                requiredPackages.Add("emulator");

            if (!_lastCheckResult.HasbuildTools)
                requiredPackages.Add($"build-tools;{Versions.BuildToolsVersion}");

            if (!Directory.Exists(Path.Combine(Paths.SdkDir, "platforms", $"android-{Versions.AndroidApiLevel}")))
                requiredPackages.Add($"platforms;android-{Versions.AndroidApiLevel}");

            if (!_lastCheckResult.HasSystemImages)
                requiredPackages.Add(SdkConfig.SystemImagePath);

            // 安装缺失的组件
            foreach (var package in requiredPackages)
            {
                LogEvent("pages.adb.install.sdkPackageInstalling", [("package", package)]);
                var (pkgSuccess, pkgMessage) = await _avdCommandService.ExecuteSdkManagerCommand($"--install \"{package}\"", (string msg) => LogMessage(msg), cancellationToken);
                if (!pkgSuccess)
                {
                    LogEvent("pages.adb.install.sdkPackageFailed", [("package", package), ("detail", pkgMessage)]);
                    success = false;
                    continue;
                }
                LogEvent("pages.adb.install.sdkPackageDone", [("package", package)]);
            }

            if (!success)
            {
                return (false, string.Empty);
            }

            // 如果没有 AVD 或模拟器，创建一个
            if (!_lastCheckResult.HasAvdHome || !_lastCheckResult.HasSimulator)
            {
                LogEvent("pages.adb.install.createAvdStart", []);
                var (avdSuccess, avdMessage) = await InstallAvd(cancellationToken);
                if (!avdSuccess)
                {
                    LogMessage(avdMessage);
                    return (false, avdMessage);
                }
            }

            // 重新检查环境
            _lastCheckResult = null;
            await CheckEnvironment();

            LogEvent("pages.adb.install.configureDone", []);
            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            LogMessage(message);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, message);
        }
    }
    /// <summary>
    /// 安装Java Development Kit (JDK) 环境
    /// </summary>
    /// <param name="cancellationToken">用于取消安装过程的令牌</param>
    /// <returns>返回一个元组，包含：<para><c>success</c>: 安装是否成功</para> <para><c>message</c>: 安装结果的详细消息</para></returns>
    /// <exception cref="DownloadException">当所有下载源均不可用时抛出</exception>
    /// <exception cref="InstallationException">当安装过程中发生错误时抛出</exception>
    /// <exception cref="UnauthorizedAccessException">当需要管理员权限来配置环境变量时抛出</exception>
    private async Task<(bool success, string message)> InstallJava(CancellationToken cancellationToken = default)
    {
        try
        {
            LogEvent("pages.adb.install.installJavaBegin", []);

            var jdkZip = Path.Combine(Paths.TempDir, "jdk.zip");
            var jdkDir = Path.Combine(Paths.ToolsDir, "jdk");

            // 确保临时目录存在
            EnsureDirectoryExists(Paths.TempDir);
            EnsureDirectoryExists(Paths.ToolsDir);

            // 尝试下载 JDK
            var success = await TryDownloadWithMirrors(Downloads.JavaUrl, jdkZip, cancellationToken);
            if (!success)
            {
                throw new DownloadException("JDK download failed: all download mirrors are unavailable");
            }

            // 解压 JDK
            LogEvent("pages.adb.install.extractJdk", []);
            DeleteDirectoryIfExists(jdkDir);
            ExtractZipFile(jdkZip, Paths.ToolsDir);

            // 重命名 JDK 目录
            var extractedDir = Directory.GetDirectories(Paths.ToolsDir).FirstOrDefault(d => Path.GetFileName(d).StartsWith("jdk"));
            if (extractedDir != null && extractedDir != jdkDir)
            {
                MoveDirectory(extractedDir, jdkDir);
            }

            // 设置环境变量
            LogEvent("pages.adb.install.configureEnvVars", []);
            var javaHome = jdkDir;
            var path = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
            var paths = path.Split(Path.PathSeparator).ToList();
            var javaBinPath = Path.Combine(javaHome, "bin");

            if (!paths.Contains(javaBinPath))
            {
                paths.Add(javaBinPath);
                var newPath = string.Join(Path.PathSeparator, paths);

                try
                {
                    // 设置系统环境变量
                    Environment.SetEnvironmentVariable("JAVA_HOME", javaHome, EnvironmentVariableTarget.Machine);
                    Environment.SetEnvironmentVariable("PATH", newPath, EnvironmentVariableTarget.Machine);

                    // 设置当前进程环境变量
                    Environment.SetEnvironmentVariable("JAVA_HOME", javaHome);
                    Environment.SetEnvironmentVariable("PATH", newPath);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new InstallationException("Failed to configure environment variables: administrator privileges are required", ex);
                }
            }

            // 清理临时文件
            if (File.Exists(jdkZip))
            {
                File.Delete(jdkZip);
            }

            // 验证安装
            if (await CheckJavaEnvironment())
            {
                LogEvent("pages.adb.install.javaInstallDone", []);
                return (true, string.Empty);
            }
            else
            {
                throw new Exception("Java environment verification failed after installation");
            }
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.javaInstallFailed", [("reason", ex.Message)]);
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 安装Android SDK命令行工具（cmdline-tools）
    /// </summary>
    /// <param name="cancellationToken">用于取消安装过程的令牌</param>
    /// <returns>返回一个元组，包含：<para><c>success</c>: 安装是否成功</para> <para><c>message</c>: 安装结果的详细消息</para></returns>
    /// <exception cref="DownloadException">当下载命令行工具失败时抛出</exception>
    /// <exception cref="InstallationException">当安装过程中发生错误时抛出</exception>
    private async Task<(bool success, string message)> InstallCommandLineTools(CancellationToken cancellationToken = default)
    {
        try
        {
            // 创建必要的目录
            EnsureDirectoryExists(Paths.SdkDir);
            EnsureDirectoryExists(Paths.TempDir);

            // 下载 Command-line Tools
            var cmdlineToolsZip = Path.Combine(Paths.TempDir, "cmdline-tools.zip");
            var success = await TryDownloadWithMirrors(Downloads.CommandLineToolsUrl, cmdlineToolsZip, cancellationToken);
            if (!success)
            {
                throw new DownloadException("Cmdline-Tools download failed: all download mirrors are unavailable");
            }

            // 解压到临时目录
            LogEvent("pages.adb.install.extractCmdTools", []);
            var tempExtractDir = Path.Combine(Paths.TempDir, "cmdline-tools");
            DeleteDirectoryIfExists(tempExtractDir);
            EnsureDirectoryExists(tempExtractDir);
            ExtractZipFile(cmdlineToolsZip, tempExtractDir);

            // 移动到正确位置
            LogEvent("pages.adb.install.installCmdTools", []);
            var targetCmdlineToolsDir = Path.GetDirectoryName(Paths.CmdlineToolsDir);
            if (targetCmdlineToolsDir == null)
            {
                throw new InstallationException("Unable to determine the command-line tools target directory");
            }
            EnsureDirectoryExists(targetCmdlineToolsDir);
            DeleteDirectoryIfExists(Paths.CmdlineToolsDir);

            MoveDirectory(Path.Combine(tempExtractDir, "cmdline-tools"), Paths.CmdlineToolsDir);

            // 清理临时文件
            DeleteFileIfExists(cmdlineToolsZip);
            DeleteDirectoryIfExists(tempExtractDir);

            // 验证安装
            if (!File.Exists(Paths.SdkManagerPath))
            {
                throw new InstallationException("sdkmanager not found after installing the command-line tools");
            }

            LogEvent("pages.adb.install.cmdToolsDone", []);
            return (true, string.Empty);
        }
        catch (DownloadException ex)
        {
            LogEvent("pages.adb.install.cmdToolsDownloadFailed", [("reason", ex.Message)]);
            return (false, ex.Message);
        }
        catch (InstallationException ex)
        {
            LogEvent("pages.adb.install.cmdToolsInstallFailed", [("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, ex.Message);
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.cmdToolsInstallFailed", [("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 安装Android Debug Bridge (ADB) 工具
    /// </summary>
    /// <param name="cancellationToken">用于取消安装过程的令牌</param>
    /// <returns>返回一个元组，包含：<para><c>success</c>: 安装是否成功</para> <para><c>message</c>: 安装结果的详细消息</para></returns>
    /// <exception cref="DownloadException">当下载Platform Tools失败时抛出</exception>
    /// <exception cref="InstallationException">当安装或验证过程中发生错误时抛出</exception>
    private async Task<(bool success, string message)> InstallAdb(CancellationToken cancellationToken = default)
    {
        try
        {
            LogEvent("pages.adb.install.installAdbStart", []);

            // 创建必要的目录
            Directory.CreateDirectory(Paths.SdkDir);

            // 清理旧目录
            DeleteDirectoryIfExists(Paths.PlatformToolsDir);

            // 下载 Platform Tools
            var platformToolsZip = Path.Combine(Paths.TempDir, "platform-tools.zip");
            var success = await TryDownloadWithMirrors(Downloads.PlatformToolsUrl, platformToolsZip, cancellationToken);
            if (!success)
            {
                throw new DownloadException("Platform Tools download failed: all download mirrors are unavailable");
            }

            // 解压缩
            LogEvent("pages.adb.install.extractPlatformTools", []);
            ExtractZipFile(platformToolsZip, Paths.SdkDir);

            // 清理临时文件
            DeleteFileIfExists(platformToolsZip);

            // 等待文件系统操作完成
            await Task.Delay(500);

            // 验证 ADB 文件是否存在
            if (!File.Exists(Paths.AdbPath))
            {
                throw new InstallationException($"ADB executable not found: {Paths.AdbPath}");
            }

            // 验证安装
            var retries = 3;
            while (retries > 0)
            {
                if (await CheckAdbAvailable())
                {
                    LogEvent("pages.adb.install.adbInstallDone", []);
                    return (true, string.Empty);
                }
                retries--;
                if (retries > 0)
                {
                    LogEvent("pages.adb.install.adbVerifyRetry", [("count", retries)]);
                    await Task.Delay(1000);
                }
            }

            throw new InstallationException("ADB tool verification failed after installation; check the install path and permissions");
        }
        catch (DownloadException ex)
        {
            LogEvent("pages.adb.install.adbDownloadFailed", [("reason", ex.Message)]);
            return (false, ex.Message);
        }
        catch (InstallationException ex)
        {
            LogEvent("pages.adb.install.adbInstallFailed", [("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, ex.Message);
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.adbInstallFailed", [("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 安装Android模拟器
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>返回安装结果和消息的元组</returns>
    private async Task<(bool success, string message)> InstallEmulator(CancellationToken cancellationToken = default)
    {
        try
        {
            LogEvent("pages.adb.install.installEmulatorStart", []);

            // 清理可能存在的旧目录
            var emulatorDirs = Directory.GetDirectories(Paths.SdkDir)
                .Where(dir => Path.GetFileName(dir).StartsWith("emulator", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var dir in emulatorDirs)
            {
                DeleteDirectoryIfExists(dir);
            }

            // 创建新的模拟器目录
            EnsureDirectoryExists(Paths.EmulatorDir);

            // 下载 Emulator 模拟器程序
            var emulatorZip = Path.Combine(Paths.TempDir, "emulator.zip");
            var success = await TryDownloadWithMirrors(Downloads.EmulatorUrl, emulatorZip, cancellationToken);
            if (!success)
            {
                throw new DownloadException("Emulator download failed: all download mirrors are unavailable");
            }

            // 解压模拟器
            LogEvent("pages.adb.install.extractEmulator", []);

            // 创建临时解压目录
            var tempExtractDir = Path.Combine(Paths.TempDir, "emulator_temp");
            DeleteDirectoryIfExists(tempExtractDir);
            EnsureDirectoryExists(tempExtractDir);

            // 解压到临时目录
            ExtractZipFile(emulatorZip, tempExtractDir);

            // 移动文件到正确位置
            var extractedEmulatorDir = Directory.GetDirectories(tempExtractDir)
                .FirstOrDefault(dir => Path.GetFileName(dir).StartsWith("emulator", StringComparison.OrdinalIgnoreCase));

            if (extractedEmulatorDir == null)
            {
                throw new InstallationException("Emulator directory not found after extraction");
            }

            // 移动文件而不是整个目录
            foreach (var file in Directory.GetFiles(extractedEmulatorDir, "*.*", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(extractedEmulatorDir, file);
                var targetPath = Path.Combine(Paths.EmulatorDir, relativePath);

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                    File.Move(file, targetPath, true);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new InstallationException($"Failed to move emulator file {file}: access denied", ex);
                }
                catch (IOException ex)
                {
                    throw new InstallationException($"Failed to move emulator file {file}: file in use or invalid path", ex);
                }
            }

            // 清理临时文件
            DeleteFileIfExists(emulatorZip);
            if (Directory.Exists(tempExtractDir))
            {
                try
                {
                    Directory.Delete(tempExtractDir, true);
                }
                catch (UnauthorizedAccessException)
                {
                    LogEvent("pages.adb.install.emulatorTempDenied", [("path", tempExtractDir)]);
                }
                catch (IOException)
                {
                    LogEvent("pages.adb.install.emulatorTempLocked", [("path", tempExtractDir)]);
                }
            }

            // 验证安装
            if (!File.Exists(Paths.EmulatorPath))
            {
                throw new InstallationException("Emulator executable not found after installation");
            }

            LogEvent("pages.adb.install.emulatorInstallDone", []);
            return (true, string.Empty);
        }
        catch (DownloadException ex)
        {
            LogEvent("pages.adb.install.emulatorDownloadFailed", [("reason", ex.Message)]);
            return (false, ex.Message);
        }
        catch (InstallationException ex)
        {
            LogEvent("pages.adb.install.emulatorInstallFailed", [("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, ex.Message);
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.emulatorInstallFailed", [("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 安装Android虚拟设备
    /// </summary>
    /// <param name="cancellationToken">取消令牌，传给 avdmanager 子进程。</param>
    /// <returns>返回安装结果和消息的元组</returns>
    private async Task<(bool success, string message)> InstallAvd(CancellationToken cancellationToken = default)
    {
        try
        {
            LogEvent("pages.adb.install.createAvdBegin", []);

            // 创建手机模拟器
            var phoneAvdName = SdkConfig.AvdName;
            var phoneArguments = $"--verbose create avd -n {phoneAvdName} -k \"{SdkConfig.SystemImagePath}\" -d \"pixel\" --force";

            LogEvent("pages.adb.install.creatingPhoneAvd", [("detail", phoneArguments)]);
            var (phoneSuccess, phoneOutput) = await _avdCommandService.ExecuteAvdManagerCommand(phoneArguments, cancellationToken);
            if (!phoneSuccess)
            {
                LogEvent("pages.adb.install.phoneAvdFailed", [("detail", phoneOutput)]);
                return (false, phoneOutput);
            }

            // 配置手机 AVD
            await ConfigureAvd(phoneAvdName);
            LogEvent("pages.adb.install.phoneAvdDone", [("name", phoneAvdName)]);

            return (true, string.Empty);
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.createAvdFailed", [("reason", ex.Message)]);
            return (false, ex.Message);
        }
    }

    #endregion


    /// <summary>
    /// 下载文件，带进度报告
    /// </summary>
    /// <param name="url">下载URL</param>
    /// <param name="destinationPath">目标文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    private async Task DownloadFileWithProgressAsync(string url, string destinationPath, CancellationToken cancellationToken = default)
    {
        try
        {
            LogEvent("pages.adb.install.downloadStart", [("file", Path.GetFileName(destinationPath))]);

            // 确保目标目录存在
            var directory = Path.GetDirectoryName(destinationPath);
            if (directory != null)
            {
                EnsureDirectoryExists(directory);
            }

            // 使用 HttpCompletionOption.ResponseHeadersRead，在读取响应内容前先取得内容长度
            using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            // 获取内容长度
            var contentLength = response.Content.Headers.ContentLength;
            long totalRead = 0;
            int lastProgressReported = -1; // 记录上次报告的进度，避免重复报告

            // 使用FileOptions优化文件写入性能
            using var fileStream = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1024 * 1024, // 增加缓冲区大小到1MB，提高大文件写入性能
                options: FileOptions.SequentialScan | FileOptions.WriteThrough | FileOptions.Asynchronous);

            // 获取响应内容流
            using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);

            // 创建缓冲区
            var buffer = new byte[1024 * 1024]; // 1MB缓冲区
            int bytesRead;

            // 读取并写入数据，同时报告进度
            while ((bytesRead = await contentStream.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                totalRead += bytesRead;

                // 检查取消请求
                cancellationToken.ThrowIfCancellationRequested();

                // 报告进度（每增加10%时报告，避免过多日志）
                if (contentLength.HasValue && contentLength.Value > 0)
                {
                    var progress = (int)((double)totalRead / contentLength.Value * 100);
                    // 只在进度变化时记录日志，避免重复报告相同进度
                    if (progress != lastProgressReported && progress % 10 == 0)
                    {
                        LogEvent("pages.adb.install.downloadProgress", [("file", Path.GetFileName(destinationPath)), ("percent", progress)]);
                        lastProgressReported = progress;
                    }
                }
            }

            LogEvent("pages.adb.install.downloadDone", [("file", Path.GetFileName(destinationPath))]);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.RequestTimeout)
        {
            LogEvent("pages.adb.install.downloadTimeout", [("file", Path.GetFileName(destinationPath)), ("reason", ex.Message)]);
            throw;
        }
        catch (TaskCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            LogEvent("pages.adb.install.downloadCanceled", [("file", Path.GetFileName(destinationPath)), ("reason", ex.Message)]);
            throw;
        }
        catch (TaskCanceledException ex) // 超时导致的取消
        {
            LogEvent("pages.adb.install.downloadTimeout", [("file", Path.GetFileName(destinationPath)), ("reason", ex.Message)]);
            throw;
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.downloadFailed", [("file", Path.GetFileName(destinationPath)), ("reason", ex.Message)]);
            if (ex.InnerException != null)
            {
                LogEvent("pages.adb.install.innerError", [("reason", ex.InnerException.Message)]);
            }
            throw;
        }
    }

    /// <summary>
    /// 尝试从多个镜像源下载文件
    /// </summary>
    /// <param name="urls">原始URL</param>
    /// <param name="destinationPath">目标文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>下载成功返回true，否则返回false</returns>
    private async Task<bool> TryDownloadWithMirrors(string[] urls, string destinationPath, CancellationToken cancellationToken = default)
    {
        foreach (var url in urls)
        {
            var result = await TryDownload(url, destinationPath, cancellationToken);
            if (!result)
            {
                if (url != urls[^1]) // 如果不是最后一个地址
                {
                    LogEvent("pages.adb.install.downloadMirrorRetry", []);
                }
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 尝试下载文件
    /// </summary>
    /// <param name="url">下载URL</param>
    /// <param name="destinationPath">目标文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>下载成功返回true，否则返回false</returns>
    private async Task<bool> TryDownload(string url, string destinationPath, CancellationToken cancellationToken = default)
    {
        try
        {
            await DownloadFileWithProgressAsync(url, destinationPath, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            // 取消操作时重新抛出异常，让上层处理
            throw;
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.downloadUrlFailed", [("url", url), ("reason", ex.Message)]);
            return false;
        }
    }


    #region 设置环境变量
    /// <summary>
    /// 设置系统环境变量
    /// </summary>
    private void SetSystemEnvironmentVariables()
    {
        try
        {
            // 1. 验证目录
            Paths.ValidateDirectories();

            // 2. 设置环境变量
            var variables = new Dictionary<string, string>
                {
                { "ANDROID_SDK_HOME", Paths.ToolsDir },  // 这个是关键，控制.android目录位置
                { "ANDROID_AVD_HOME", Paths.AvdDir },
                { "ANDROID_HOME", Paths.SdkDir },
                { "ANDROID_SDK_ROOT", Paths.SdkDir }
            };

            foreach (var (key, value) in variables)
            {
                LogMessage($"{key} = {value}");
                Environment.SetEnvironmentVariable(key, value, EnvironmentVariableTarget.Process);
                Environment.SetEnvironmentVariable(key, value, EnvironmentVariableTarget.Machine);
            }

            // 3. 更新PATH
            var pathEntries = new[]
            {
                Paths.PlatformToolsDir,
                Paths.EmulatorDir,
                Path.Combine(Paths.CmdlineToolsDir, "bin")
            };
            var currentPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? string.Empty;
            var paths = new HashSet<string>(currentPath.Split(';', StringSplitOptions.RemoveEmptyEntries));
            var modified = false;

            foreach (var entry in pathEntries)
            {
                if (paths.Add(entry))
                {
                    modified = true;
                    LogEvent("pages.adb.install.pathEntryAdded", [("entry", entry)]);
                }
            }

            if (modified)
            {
                Environment.SetEnvironmentVariable("Path", string.Join(";", paths), EnvironmentVariableTarget.Machine);
                Environment.SetEnvironmentVariable("Path", string.Join(";", paths), EnvironmentVariableTarget.Process);
            }
            LogEvent("pages.adb.install.envVarsUpdated", []);
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.envVarsUpdateFailed", [("reason", ex.Message)]);
        }
    }


    #endregion

    #region 配置Android虚拟设备

    /// <summary>
    /// 配置Android虚拟设备
    /// </summary>
    /// <param name="avdName">模拟器名称</param>
    /// <param name="isTablet">是否为平板模式</param>
    /// <returns>返回配置结果和消息的元组</returns>
    /// <remarks>
    /// 此方法会：
    /// 1. 检查并创建AVD配置目录
    /// 2. 生成配置文件
    /// 3. 设置硬件参数（CPU、内存、存储等）
    /// 4. 配置显示参数（分辨率、DPI等）
    /// </remarks>
    public async Task<(bool success, string message)> ConfigureAvd(string avdName, bool isTablet = false)
    {
        var configPath = Path.Combine(Paths.AvdDir, $"{avdName}.avd", "config.ini");
        if (!File.Exists(configPath))
        {
            LogEvent("pages.adb.install.avdConfigMissing", [("path", configPath)]);
            return (false, string.Empty);
        }

        var config = InstallConfig.AvdConfig;

        try
        {
            var lines = await File.ReadAllLinesAsync(configPath);
            var modified = false;
            var newLines = new List<string>();

            foreach (var line in lines)
            {
                var parts = line.Split('=');
                if (parts.Length == 2)
                {
                    var key = parts[0].Trim();
                    if (config.ContainsKey(key))
                    {
                        newLines.Add($"{key}={config[key]}");
                        config.Remove(key);
                        modified = true;
                    }
                    else
                    {
                        newLines.Add(line);
                    }
                    if ((isTablet && key == "hw.initialOrientation") || key == "skin.path")
                    {
                        newLines.Remove(newLines.Last());
                    }
                }
                else
                {
                    newLines.Add(line);
                }
            }

            // 添加缺失的配置
            foreach (var item in config)
            {
                newLines.Add($"{item.Key}={item.Value}");
                modified = true;
            }

            if (modified)
            {
                await File.WriteAllLinesAsync(configPath, newLines);
                LogEvent("pages.adb.install.avdConfigUpdated", []);
            }
        }
        catch (Exception ex)
        {
            LogEvent("pages.adb.install.avdConfigUpdateFailed", [("reason", ex.Message)]);
            return (false, ex.Message);
        }

        return (true, string.Empty);
    }

    #endregion

}
