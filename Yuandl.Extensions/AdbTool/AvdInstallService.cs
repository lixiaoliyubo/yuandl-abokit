using Microsoft.Extensions.Logging;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using Yuandl.Common.Helper;
using Yuandl.Entity.ExtModels;
using Yuandl.Extensions.AdbTool.Exceptions;
using Yuandl.Extensions.Helpers;
using static Yuandl.Extensions.AdbTool.EnvironmentConfig;

namespace Yuandl.Extensions.AdbTool;

/// <summary>
/// 安装服务实现类，负责Android开发环境的安装和配置
/// </summary>
public class AvdInstallService : IAvdInstallService, IDisposable
{
    private readonly ILogger<AvdInstallService> _logger;
    private readonly AvdCommandService _avdCommandService;
    private readonly IDeviceInfoService _deviceInfo;
    private EnvironmentCheckResult _lastCheckResult;
    private readonly HttpClient _httpClient;
    private bool _disposed = false;

    public event Action<string> OnLogMessage;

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

    private void LogMessage(string message)
    {
        OnLogMessage?.Invoke(message);
        _logger.LogInformation(message);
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
            LogMessage("开始环境检查...");

            // 检查 Java 环境
            LogMessage("\n检查 Java 环境...");
            _lastCheckResult.HasJava = await CheckJavaEnvironment();
            LogMessage($"Java 环境: {(_lastCheckResult.HasJava ? "存在" : "未找到")}");
            if (!_lastCheckResult.HasJava) needsInstallation = true;

            // 检查 ADB
            LogMessage("\n检查 ADB 工具...");
            _lastCheckResult.HasPlatformTools = await CheckAdbAvailable();
            LogMessage($"ADB 工具: {(_lastCheckResult.HasPlatformTools ? "存在" : "未找到")}");
            if (!_lastCheckResult.HasPlatformTools) needsInstallation = true;

            // 检查 SDK 目录
            LogMessage("\n检查 Android SDK 目录...");
            var sdkDirExists = Directory.Exists(Paths.SdkDir);
            LogMessage($"SDK目录: {(sdkDirExists ? "存在" : "不存在")}");
            if (!sdkDirExists) needsInstallation = true;

            // 检查 SDK Manager 是否存在
            var hasSdkManager = File.Exists(Paths.SdkManagerPath);
            LogMessage($"SDK Manager: {(hasSdkManager ? "存在" : "不存在")}");

            // 初始化已安装组件列表
            List<string> installedComponents = new List<string>();

            // 如果 SDK Manager 存在，使用 sdkmanager --list_installed 检查已安装组件
            if (hasSdkManager)
            {
                LogMessage("\n使用 sdkmanager --list_installed 检查已安装组件...");
                var (listSuccess, components) = await _avdCommandService.ExecuteSdkManagerListInstalledCommand();
                if (listSuccess && components.Count > 0)
                {
                    installedComponents = components;
                    LogMessage($"检测到 {installedComponents.Count} 个已安装组件");
                    
                    // 显示部分已安装组件（最多显示10个）
                    foreach (var component in installedComponents)
                    {
                        LogMessage($"  - {component}");
                    }
                }
                else
                {
                    LogMessage("未能获取已安装组件列表，将使用目录检查作为备选方案");
                }
            }

            // 检查组件是否已安装
            LogMessage("\n检查所需组件是否已安装...");
            
            // 检查 platform-tools
            _lastCheckResult.HasPlatformTools = CheckComponentInstalled(installedComponents, "platform-tools", Paths.PlatformToolsDir);
            LogMessage($"platform-tools: {(_lastCheckResult.HasPlatformTools ? "已安装" : "未安装")}");
            if (!_lastCheckResult.HasPlatformTools) needsInstallation = true;
            
            // 检查 platforms;android-{Versions.AndroidApiLevel}
            var hasPlatform = CheckComponentInstalled(installedComponents, $"platforms;android-", Paths.PlatformDir);
            LogMessage($"platforms: {(hasPlatform ? "已安装" : "未安装")}");
            if (!hasPlatform) needsInstallation = true;
            
            // 检查 build-tools
            _lastCheckResult.HasbuildTools = CheckComponentInstalled(installedComponents, "build-tools", Paths.BuildToolsDir);
            LogMessage($"build-tools: {(_lastCheckResult.HasbuildTools ? "已安装" : "未安装")}");
            if (!_lastCheckResult.HasbuildTools) needsInstallation = true;
            
            // 检查 system-images
            _lastCheckResult.HasSystemImages = CheckComponentInstalled(installedComponents, "system-images;android-", Paths.SystemImagesDir);
            LogMessage($"system-images: {(_lastCheckResult.HasSystemImages ? "已安装" : "未安装")}");
            if (!_lastCheckResult.HasSystemImages) needsInstallation = true;
            
            // 检查 emulator
            _lastCheckResult.HasEmulator = CheckComponentInstalled(installedComponents, "emulator", Paths.EmulatorDir);
            LogMessage($"emulator: {(_lastCheckResult.HasEmulator ? "已安装" : "未安装")}");
            if (!_lastCheckResult.HasEmulator) needsInstallation = true;

            // 检查 AVD 目录
            LogMessage("\n检查 AVD 目录...");
            _lastCheckResult.HasAvdHome = Directory.Exists(Paths.AndroidHome);
            LogMessage($"AVD主目录: {(_lastCheckResult.HasAvdHome ? "存在" : "不存在")}");
            if (!_lastCheckResult.HasAvdHome) needsInstallation = true;

            // 检查模拟器
            LogMessage("\n检查模拟器...");
            try
            {
                _lastCheckResult.Simulators = await _deviceInfo.GetAvailableSimulators();
                _lastCheckResult.HasSimulator = _lastCheckResult.Simulators.Any();
                if (!_lastCheckResult.HasSimulator)
                {
                    LogMessage("未检测到模拟器，需要安装");
                    needsInstallation = true;
                }
                else
                {
                    LogMessage($"检测到 {_lastCheckResult.Simulators.Count} 个模拟器");
                    needsInstallation = false;
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                LogMessage($"访问模拟器配置失败: {ex.Message}");
                _lastCheckResult.HasSimulator = false;
                needsInstallation = true;
            }
            catch (IOException ex)
            {
                LogMessage($"读取模拟器配置失败: {ex.Message}");
                _lastCheckResult.HasSimulator = false;
                needsInstallation = true;
            }

            var result = !needsInstallation ? "通过" : "未通过";
            LogMessage($"\n环境检查{result}");

            return _lastCheckResult;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogMessage($"环境检查失败：权限不足 - {ex.Message}");
            throw new EnvironmentCheckException("环境检查失败：权限不足", ex);
        }
        catch (IOException ex)
        {
            LogMessage($"环境检查失败：IO错误 - {ex.Message}");
            throw new EnvironmentCheckException("环境检查失败：文件系统错误", ex);
        }
        catch (Exception ex)
        {
            LogMessage($"环境检查失败：未知错误 - {ex.Message}");
            throw new EnvironmentCheckException("环境检查失败：未知错误", ex);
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
            LogMessage($"目录检查失败: {fallbackDir} - {ex.Message}");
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
                LogMessage($"ADB工具不存在: {adbPath}");
                return false;
            }
            var result = await _avdCommandService.ExecuteAdbCommand("version");
            var isValid = result.Contains("Android Debug Bridge");
            if (isValid)
            {
                var match = Regex.Match(result, @"Version (\d+\.\d+\.\d+)");
                if (match.Success)
                {
                    LogMessage($"检测到 ADB 版本: {match.Groups[1].Value}");
                }
            }

            return isValid;
        }
        catch (Exception ex)
        {
            LogMessage($"检查 ADB 可用性时出错: {ex.Message}");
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
                    LogMessage($"检测到 Java 版本: {version}");

                    // 检查版本是否满足要求（>= 17）
                    var majorVersion = int.Parse(version.Split('.')[0]);
                    return majorVersion >= 17;
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            LogMessage($"检查 Java 环境时出错: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 检查系统是否支持虚拟化
    /// </summary>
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
                LogMessage("警告: CPU虚拟化未启用！");
                LogMessage("请在BIOS中启用以下任一选项:");
                LogMessage("- Intel Virtualization Technology (Intel VT)");
                LogMessage("- AMD Virtualization (AMD-V)");
                LogMessage("- Virtual Machine Technology");
                return false;
            }

            LogMessage("CPU虚拟化已启用");
            return true;
        }
        catch (Exception ex)
        {
            LogMessage($"检查虚拟化支持时出错: {ex.Message}");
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
                LogMessage($"创建目录: {directoryPath}");
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InstallationException($"无法创建目录 {directoryPath}：权限不足", ex);
        }
        catch (IOException ex)
        {
            throw new InstallationException($"无法创建目录 {directoryPath}：文件系统错误", ex);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"无法创建目录 {directoryPath}", ex);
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
                LogMessage($"删除目录: {directoryPath}");
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new InstallationException($"无法删除目录 {directoryPath}：权限不足", ex);
            }
            catch (IOException ex)
            {
                throw new InstallationException($"无法删除目录 {directoryPath}：文件正在使用或被锁定", ex);
            }
            catch (Exception ex)
            {
                throw new InstallationException($"无法删除目录 {directoryPath}", ex);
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
                LogMessage($"删除文件: {filePath}");
            }
            catch (Exception ex)
            {
                LogMessage($"警告：无法删除文件 {filePath} - {ex.Message}");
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
            LogMessage($"开始解压文件: {zipFilePath} 到 {extractPath}");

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

            LogMessage($"解压文件完成: {zipFilePath} 到 {extractPath}");
        }
        catch (FileNotFoundException ex) when (ex.FileName == zipFilePath)
        {
            throw new InstallationException($"解压失败：找不到Zip文件 {zipFilePath}", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new InstallationException($"压缩包损坏：{zipFilePath} 解压失败", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InstallationException($"无法解压 {zipFilePath}：权限不足", ex);
        }
        catch (IOException ex)
        {
            throw new InstallationException($"无法解压 {zipFilePath}：文件系统错误", ex);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"解压 {zipFilePath} 失败", ex);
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
            LogMessage($"移动目录: {sourcePath} 到 {destinationPath}");
        }
        catch (IOException ex)
        {
            throw new InstallationException($"无法移动目录 {sourcePath} 到 {destinationPath}：文件正在使用或路径无效", ex);
        }
        catch (Exception ex)
        {
            throw new InstallationException($"移动目录 {sourcePath} 到 {destinationPath} 失败", ex);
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
                    return (false, "环境检查失败");
                }
            }

            LogMessage("\n开始配置环境...");
            var success = true;

            // 根据检查结果安装缺失的组件
            if (!_lastCheckResult.HasJava)
            {
                LogMessage("\n安装 Java 环境...");
                var (javaSuccess, javaMessage) = await InstallJava(cancellationToken);
                if (!javaSuccess)
                {
                    LogMessage(javaMessage);
                    return (false, javaMessage);
                }
            }

            // 设置环境变量
            LogMessage("\n配置环境变量...");
            SetSystemEnvironmentVariables();

            if (!_lastCheckResult.HasPlatformTools || !File.Exists(Paths.SdkManagerPath))
            {
                // 安装 Android SDK Command-line Tools
                LogMessage("\n安装 Android SDK 命令行工具...");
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
                LogMessage($"\n正在安装 {package}...");
                var (pkgSuccess, pkgMessage) = await _avdCommandService.ExecuteSdkManagerCommand($"--install \"{package}\"", (string msg) => LogMessage(msg), cancellationToken);
                if (!pkgSuccess)
                {
                    LogMessage($"{package} 安装失败: {pkgMessage}");
                    success = false;
                    continue;
                }
                LogMessage($"{package} 安装完成");
            }

            if (!success)
            {
                return (false, "部分 SDK 组件安装失败");
            }

            // 如果没有 AVD 或模拟器，创建一个
            if (!_lastCheckResult.HasAvdHome || !_lastCheckResult.HasSimulator)
            {
                LogMessage("\n创建 Android 虚拟设备...");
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

            LogMessage("\n环境配置完成");
            return (true, "完成");
        }
        catch (Exception ex)
        {
            var message = $"环境配置失败: {ex.Message}";
            LogMessage(message);
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, message);
        }
    }
    /// <summary>
    /// 安装Java Development Kit (JDK) 环境
    /// </summary>
    /// <param name="cancellationToken">用于取消安装过程的令牌</param>
    /// <returns>
    /// 返回一个元组，包含：
    /// <para><c>success</c>: 安装是否成功</para>
    /// <para><c>message</c>: 安装结果的详细消息</para>
    /// </returns>
    /// <exception cref="DownloadException">当所有下载源均不可用时抛出</exception>
    /// <exception cref="InstallationException">当安装过程中发生错误时抛出</exception>
    /// <exception cref="UnauthorizedAccessException">当需要管理员权限来配置环境变量时抛出</exception>
    private async Task<(bool success, string message)> InstallJava(CancellationToken cancellationToken = default)
    {
        try
        {
            LogMessage("开始安装 Java 环境...");

            var jdkZip = Path.Combine(Paths.TempDir, "jdk.zip");
            var jdkDir = Path.Combine(Paths.ToolsDir, "jdk");

            // 确保临时目录存在
            EnsureDirectoryExists(Paths.TempDir);
            EnsureDirectoryExists(Paths.ToolsDir);

            // 尝试下载 JDK
            var success = await TryDownloadWithMirrors(Downloads.JavaUrl, jdkZip, "下载 JDK", cancellationToken);
            if (!success)
            {
                throw new DownloadException("JDK下载失败：所有下载源均不可用");
            }

            // 解压 JDK
            LogMessage("解压 JDK...");
            DeleteDirectoryIfExists(jdkDir);
            ExtractZipFile(jdkZip, Paths.ToolsDir);

            // 重命名 JDK 目录
            var extractedDir = Directory.GetDirectories(Paths.ToolsDir).FirstOrDefault(d => Path.GetFileName(d).StartsWith("jdk"));
            if (extractedDir != null && extractedDir != jdkDir)
            {
                MoveDirectory(extractedDir, jdkDir);
            }

            // 设置环境变量
            LogMessage("配置环境变量...");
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
                    throw new InstallationException("无法配置环境变量：需要管理员权限", ex);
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
                LogMessage("Java 环境安装成功");
                return (true, "Java 环境安装成功");
            }
            else
            {
                throw new Exception("Java 环境安装后验证失败");
            }
        }
        catch (Exception ex)
        {
            LogMessage($"Java 环境安装失败: {ex.Message}");
            return (false, $"Java 环境安装失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 安装Android SDK命令行工具（cmdline-tools）
    /// </summary>
    /// <param name="cancellationToken">用于取消安装过程的令牌</param>
    /// <returns>
    /// 返回一个元组，包含：
    /// <para><c>success</c>: 安装是否成功</para>
    /// <para><c>message</c>: 安装结果的详细消息</para>
    /// </returns>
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
            var success = await TryDownloadWithMirrors(Downloads.CommandLineToolsUrl, cmdlineToolsZip, "下载Android SDK Cmdline-Tools命令行工具", cancellationToken);
            if (!success)
            {
                throw new DownloadException("Cmdline-Tools 命令行工具下载失败：所有下载源均不可用");
            }

            // 解压到临时目录
            LogMessage("解压命令行工具...");
            var tempExtractDir = Path.Combine(Paths.TempDir, "cmdline-tools");
            DeleteDirectoryIfExists(tempExtractDir);
            EnsureDirectoryExists(tempExtractDir);
            ExtractZipFile(cmdlineToolsZip, tempExtractDir);

            // 移动到正确位置
            LogMessage("安装命令行工具...");
            var targetCmdlineToolsDir = Path.GetDirectoryName(Paths.CmdlineToolsDir);
            if (targetCmdlineToolsDir == null)
            {
                throw new InstallationException("无法获取命令行工具目标目录");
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
                throw new InstallationException("命令行工具安装后未找到 sdkmanager");
            }

            LogMessage("SDK命令行工具安装完成");
            return (true, "SDK命令行工具安装成功");
        }
        catch (DownloadException ex)
        {
            LogMessage($"SDK命令行工具下载失败: {ex.Message}");
            return (false, $"SDK命令行工具下载失败: {ex.Message}");
        }
        catch (InstallationException ex)
        {
            LogMessage($"SDK命令行工具安装失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, $"SDK命令行工具安装失败: {ex.Message}");
        }
        catch (Exception ex)
        {
            LogMessage($"SDK命令行工具安装失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, $"SDK命令行工具安装失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 安装Android Debug Bridge (ADB) 工具
    /// </summary>
    /// <param name="cancellationToken">用于取消安装过程的令牌</param>
    /// <returns>
    /// 返回一个元组，包含：
    /// <para><c>success</c>: 安装是否成功</para>
    /// <para><c>message</c>: 安装结果的详细消息</para>
    /// </returns>
    /// <exception cref="DownloadException">当下载Platform Tools失败时抛出</exception>
    /// <exception cref="InstallationException">当安装或验证过程中发生错误时抛出</exception>
    private async Task<(bool success, string message)> InstallAdb(CancellationToken cancellationToken = default)
    {
        try
        {
            LogMessage("开始安装 ADB 工具...");

            // 创建必要的目录
            Directory.CreateDirectory(Paths.SdkDir);

            // 清理旧目录
            DeleteDirectoryIfExists(Paths.PlatformToolsDir);

            // 下载 Platform Tools
            var platformToolsZip = Path.Combine(Paths.TempDir, "platform-tools.zip");
            var success = await TryDownloadWithMirrors(Downloads.PlatformToolsUrl, platformToolsZip, "下载 Platform Tools 命令行工具", cancellationToken);
            if (!success)
            {
                throw new DownloadException("Platform Tools下载失败：所有下载源均不可用");
            }

            // 解压缩
            LogMessage("正在解压 Platform Tools...");
            ExtractZipFile(platformToolsZip, Paths.SdkDir);

            // 清理临时文件
            DeleteFileIfExists(platformToolsZip);

            // 等待文件系统操作完成
            await Task.Delay(500);

            // 验证 ADB 文件是否存在
            if (!File.Exists(Paths.AdbPath))
            {
                throw new InstallationException($"找不到 ADB 可执行文件: {Paths.AdbPath}");
            }

            // 验证安装
            var retries = 3;
            while (retries > 0)
            {
                if (await CheckAdbAvailable())
                {
                    LogMessage("ADB 工具安装成功");
                    return (true, "ADB 工具安装成功");
                }
                retries--;
                if (retries > 0)
                {
                    LogMessage($"ADB 验证失败，重试剩余次数: {retries}");
                    await Task.Delay(1000);
                }
            }

            throw new InstallationException("ADB 工具安装后验证失败，请检查安装路径和权限");
        }
        catch (DownloadException ex)
        {
            LogMessage($"ADB 工具下载失败: {ex.Message}");
            return (false, $"ADB 工具下载失败: {ex.Message}");
        }
        catch (InstallationException ex)
        {
            LogMessage($"ADB 工具安装失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, $"ADB 工具安装失败: {ex.Message}");
        }
        catch (Exception ex)
        {
            LogMessage($"ADB 工具安装失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, $"ADB 工具安装失败: {ex.Message}");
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
            LogMessage("\n开始安装 Android 模拟器程序...");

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
            var success = await TryDownloadWithMirrors(Downloads.EmulatorUrl, emulatorZip, "下载 Emulator 模拟器程序", cancellationToken);
            if (!success)
            {
                throw new DownloadException("Emulator模拟器下载失败：所有下载源均不可用");
            }

            // 解压模拟器
            LogMessage("正在解压模拟器程序...");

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
                throw new InstallationException("解压后未找到模拟器目录");
            }

            // 移动文件而不是整个目录
            foreach (var file in Directory.GetFiles(extractedEmulatorDir, "*.*", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(extractedEmulatorDir, file);
                var targetPath = Path.Combine(Paths.EmulatorDir, relativePath);

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath));
                    File.Move(file, targetPath, true);
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new InstallationException($"无法移动模拟器文件 {file}：权限不足", ex);
                }
                catch (IOException ex)
                {
                    throw new InstallationException($"无法移动模拟器文件 {file}：文件正在使用或路径无效", ex);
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
                catch (UnauthorizedAccessException ex)
                {
                    LogMessage($"警告：无法删除模拟器临时目录 {tempExtractDir}：权限不足");
                }
                catch (IOException ex)
                {
                    LogMessage($"警告：无法删除模拟器临时目录 {tempExtractDir}：文件正在使用或被锁定");
                }
            }

            // 验证安装
            if (!File.Exists(Paths.EmulatorPath))
            {
                throw new InstallationException("模拟器程序安装后未找到可执行文件");
            }

            LogMessage("模拟器程序安装成功");
            return (true, "模拟器程序安装成功");
        }
        catch (DownloadException ex)
        {
            LogMessage($"模拟器程序下载失败: {ex.Message}");
            return (false, $"模拟器程序下载失败: {ex.Message}");
        }
        catch (InstallationException ex)
        {
            LogMessage($"模拟器程序安装失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, $"模拟器程序安装失败: {ex.Message}");
        }
        catch (Exception ex)
        {
            LogMessage($"模拟器程序安装失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            return (false, $"模拟器程序安装失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 安装Android虚拟设备
    /// </summary>
    /// <returns>返回安装结果和消息的元组</returns>
    private async Task<(bool success, string message)> InstallAvd(CancellationToken cancellationToken = default)
    {
        try
        {
            LogMessage("开始创建 Android 虚拟设备...");

            // 创建手机模拟器
            var phoneAvdName = SdkConfig.AvdName;
            var phoneArguments = $"--verbose create avd -n {phoneAvdName} -k \"{SdkConfig.SystemImagePath}\" -d \"pixel\" --force";

            LogMessage("正在创建手机模拟器..." + phoneArguments);
            var (phoneSuccess, phoneOutput) = await _avdCommandService.ExecuteAvdManagerCommand(phoneArguments, cancellationToken);
            if (!phoneSuccess)
            {
                LogMessage($"创建手机模拟器失败: {phoneOutput}");
                return (false, $"创建手机模拟器失败: {phoneOutput}");
            }

            // 配置手机 AVD
            await ConfigureAvd(phoneAvdName);
            LogMessage($"手机模拟器 {phoneAvdName} 创建成功");

            return (true, "Android 虚拟设备安装完成");
        }
        catch (Exception ex)
        {
            LogMessage($"创建 Android 虚拟设备失败: {ex.Message}");
            return (false, $"创建 Android 虚拟设备失败: {ex.Message}");
        }
    }

    #endregion


    /// <summary>
    /// 下载文件，带进度报告
    /// </summary>
    /// <param name="url">下载URL</param>
    /// <param name="destinationPath">目标文件路径</param>
    /// <param name="operationName">操作名称（用于日志）</param>
    /// <param name="cancellationToken">取消令牌</param>
    private async Task DownloadFileWithProgressAsync(string url, string destinationPath, string operationName, CancellationToken cancellationToken = default)
    {
        try
        {
            LogMessage($"开始{operationName}...");

            // 确保目标目录存在
            var directory = Path.GetDirectoryName(destinationPath);
            if (directory != null)
            {
                EnsureDirectoryExists(directory);
            }

            // 使用HttpCompletionOption.ResponseHeadersRead以便在读取响应内容之前获取内容长度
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
                        LogMessage($"{operationName}进度: {progress}%");
                        lastProgressReported = progress;
                    }
                }
            }

            LogMessage($"{operationName}完成");
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.RequestTimeout)
        {
            LogMessage($"{operationName}超时: {ex.Message}");
            throw;
        }
        catch (TaskCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            LogMessage($"{operationName}已取消: {ex.Message}");
            throw;
        }
        catch (TaskCanceledException ex) // 超时导致的取消
        {
            LogMessage($"{operationName}超时: {ex.Message}");
            throw;
        }
        catch (Exception ex)
        {
            LogMessage($"{operationName}失败: {ex.Message}");
            if (ex.InnerException != null)
            {
                LogMessage($"内部错误: {ex.InnerException.Message}");
            }
            throw;
        }
    }

    /// <summary>
    /// 尝试从多个镜像源下载文件
    /// </summary>
    /// <param name="urls">原始URL</param>
    /// <param name="destinationPath">目标文件路径</param>
    /// <param name="operationName">操作名称（用于日志）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>下载成功返回true，否则返回false</returns>
    private async Task<bool> TryDownloadWithMirrors(string[] urls, string destinationPath, string operationName, CancellationToken cancellationToken = default)
    {
        foreach (var url in urls)
        {
            var result = await TryDownload(url, destinationPath, operationName, cancellationToken);
            if (!result)
            {
                if (url != urls[^1]) // 如果不是最后一个地址
                {
                    LogMessage("尝试使用其他镜像源...");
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
    /// <param name="operationName">操作名称（用于日志）</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>下载成功返回true，否则返回false</returns>
    private async Task<bool> TryDownload(string url, string destinationPath, string operationName, CancellationToken cancellationToken = default)
    {
        try
        {
            await DownloadFileWithProgressAsync(url, destinationPath, operationName, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            // 取消操作时重新抛出异常，让上层处理
            throw;
        }
        catch (Exception ex)
        {
            LogMessage($"从 {url} 下载失败: {ex.Message}");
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
                    LogMessage($"添加到PATH: {entry}");
                }
            }

            if (modified)
            {
                Environment.SetEnvironmentVariable("Path", string.Join(";", paths), EnvironmentVariableTarget.Machine);
                Environment.SetEnvironmentVariable("Path", string.Join(";", paths), EnvironmentVariableTarget.Process);
            }
            LogMessage("已更新系统环境变量");
        }
        catch (Exception ex)
        {
            LogMessage($"设置环境变量时出错: {ex.Message}");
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
            LogMessage($"AVD 配置文件不存在: {configPath}");
            return (false, "AVD 配置文件不存在");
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
                LogMessage("已更新 AVD 配置");
            }
        }
        catch (Exception ex)
        {
            LogMessage($"更新 AVD 配置失败: {ex.Message}");
            return (false, $"更新 AVD 配置失败: {ex.Message}");
        }

        return (true, "AVD 配置成功");
    }

    #endregion

}
