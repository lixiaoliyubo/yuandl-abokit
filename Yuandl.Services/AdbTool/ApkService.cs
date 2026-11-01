// 【模块】Yuandl.Services/AdbTool/ApkService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Collections.ObjectModel;
using Yuandl.Entity.VMModel;
using Yuandl.Common.Helper;
using System.Diagnostics;
using Yuandl.Services.Helpers;

namespace Yuandl.Services.AdbTool;

/// <summary>
/// APK管理服务实现类，提供APK文件解析、安装、卸载等功能
/// </summary>
public class ApkService : IApkService
{
    /// <summary>
    /// 日志记录器。
    /// </summary>
    private readonly ILogger<ApkService> _logger;

    /// <summary>
    /// 执行 adb 命令的服务。
    /// </summary>
    private readonly AvdCommandService _avdCommandService;

    /// <summary>
    /// 取不到应用图标时使用的默认图标（相对程序目录）。
    /// </summary>
    private const string DefaultAndroidIcon = "Assets\\img\\android.png";

    /// <summary>
    /// 构造 APK 管理服务。
    /// </summary>
    /// <param name="logger">日志记录器。</param>
    /// <param name="avdCommandService">adb 命令执行服务。</param>
    public ApkService(ILogger<ApkService> logger, AvdCommandService avdCommandService)
    {
        _logger = logger;
        _avdCommandService = avdCommandService;
    }

    /// <summary>
    /// 管理ADB服务器状态
    /// </summary>
    private async Task EnsureSingleAdbServer()
    {
        try
        {
            // 先尝试终止所有adb进程
            foreach (var process in Process.GetProcessesByName("adb"))
            {
                try
                {
                    process.Kill();
                    await Task.Delay(100); // 等待进程结束
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"终止ADB进程失败: {ex.Message}");
                }
            }

            // 等待一段时间确保所有进程都已终止
            await Task.Delay(1000);

            // 重新启动ADB服务器
            await ProcessHelper.ExecuteCommandAsync("adb", "start-server", false);

            // 等待服务器完全启动
            await Task.Delay(2000);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "管理ADB服务器失败");
            throw;
        }
    }

    /// <summary>
    /// 安装APK
    /// </summary>
    /// <param name="deviceId">目标设备序列号（adb -s 的值）。</param>
    /// <param name="filePath">本地 APK 文件绝对路径。</param>
    /// <param name="reinstall">是否带 <c>-r</c> 覆盖安装，默认 <see langword="false"/>。</param>
    /// <returns>元组：第一项表示 adb 输出含 <c>Success</c>，第二项为失败时的异常信息（成功为空串）。</returns>
    public async Task<(bool, string)> InstallApk(string deviceId, string filePath, bool reinstall = false)
    {
        // 确保只有一个ADB服务器在运行
        await EnsureSingleAdbServer();
        try
        {
            var options = reinstall ? "-r" : "";
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} install  -g {options} \"{filePath}\"");
            return (result.Contains("Success"), string.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "安装APK失败");
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 卸载应用
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要卸载的应用包名。</param>
    /// <param name="keepData">是否带 <c>-k</c> 保留应用数据，默认 <see langword="false"/>。</param>
    /// <returns>元组：第一项表示 adb 输出含 <c>Success</c>，第二项为失败时的异常信息（成功为空串）。</returns>
    public async Task<(bool, string)> UninstallApp(string deviceId, string packageName, bool keepData = false)
    {
        try
        {
            var options = keepData ? "-k" : "";
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} uninstall {options} {packageName}");
            return (result.Contains("Success"), string.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "卸载应用失败");
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 获取设备已安装的应用列表
    /// </summary>
    /// <param name="apps">结果收集集合，每解析出一个应用就追加一项。</param>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="systemApps">是否包含系统应用（true 不加 <c>-3</c> 过滤）。</param>
    /// <param name="token">取消令牌，取消时提前结束并返回 <see langword="false"/>。</param>
    /// <returns><see langword="true"/> 表示至少取到了应用列表；命令失败、空输出或被取消返回 <see langword="false"/>。</returns>
    public async Task<bool> GetInstalledApps(ObservableCollection<ApkInfo> apps, string deviceId, bool systemApps, CancellationToken token)
    {
        try
        {
            // 构建命令参数
            var options = new List<string>();
            options.Add("-f");  // 显示应用的完整路径
            if (!systemApps)
            {
                options.Add("-3");  // 只显示第三方应用
            }
            options.Add("-i");  // 显示应用的安装器包名
            // 构建完整命令
            var command = $"-s {deviceId} shell pm list packages {string.Join(" ", options)}";
            _logger.LogInformation($"执行命令: {command}");
            var output = await _avdCommandService.ExecuteAdbCommand(command);
            if (string.IsNullOrEmpty(output))
            {
                _logger.LogWarning($"未能获取到设备 {deviceId} 的应用列表");
                return false;
            }

            // 解析输出获取包名列表
            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var packageInfos = lines.Select(package =>
            {
                // 定义正则表达式模式
                string pattern = @"package:((.+?)\.apk)=([^\s]+)\s?";
                Match match = Regex.Match(package, pattern);
                if (match.Success)
                {
                    Debug.WriteLine("提取的包名: " + match.Groups[3].Value);
                    return (apkPath: match.Groups[1].Value, packageName: match.Groups[3].Value);
                }
                return default;
            }).Where(x => x != default).ToList();

            // 创建信号量限制并发数
            using var semaphore = new SemaphoreSlim(20); // 最多5个并发任务

            // 创建任务列表
            var tasks = packageInfos.Select(async package =>
            {
                // 检查是否取消
                if (token.IsCancellationRequested)
                    return null;

                await semaphore.WaitAsync(token);
                try
                {
                    ApkInfo? apkInfo = await GetApkInfo(deviceId, package.packageName);
                    if (apkInfo != null)
                    {
                        apkInfo.IsSystem = package.apkPath.StartsWith("/system/");
                        apkInfo.FilePath = package.apkPath;
                        // 服务层只装载数据、由桥接层以快照 JSON 回传前端，无需 UI 线程亲和，直接 Add。
                        apps.Add(apkInfo);
                    }
                    return apkInfo;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"获取应用 {package.packageName} 信息失败: {ex.Message}");
                    return null;
                }
                finally
                {
                    semaphore.Release();
                }
            }).ToList();

            try
            {
                // 等待所有任务完成或取消
                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("获取应用列表操作已取消");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取已安装应用列表失败");
            return false;
        }
    }

    /// <summary>
    /// 清除应用数据
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要清空数据的应用包名。</param>
    /// <returns><see langword="true"/> 表示 adb 回显含 <c>Success</c>；异常时返回 <see langword="false"/>。</returns>
    public async Task<bool> ClearAppData(string deviceId, string packageName)
    {
        try
        {
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell pm clear {packageName}");
            return result.Contains("Success");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "清除应用数据失败");
            return false;
        }
    }

    /// <summary>
    /// 启动应用
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要启动的应用包名。</param>
    /// <returns><see langword="true"/> 表示 adb 输出未含 <c>error</c> / <c>Exception</c>；异常时返回 <see langword="false"/>。</returns>
    public async Task<bool> StartApp(string deviceId, string packageName)
    {
        try
        {
            // 获取启动Activity
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell monkey -p {packageName} -c android.intent.category.LAUNCHER 1");
            return !result.Contains("error") && !result.Contains("Exception");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "启动应用失败");
            return false;
        }
    }

    /// <summary>
    /// 停止应用
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="packageName">要停止的应用包名。</param>
    /// <returns><see langword="true"/> 表示 adb 无输出或输出未含 <c>error</c>；异常时返回 <see langword="false"/>。</returns>
    public async Task<bool> StopApp(string deviceId, string packageName)
    {
        try
        {
            var result = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell am force-stop {packageName}");
            return string.IsNullOrEmpty(result) || !result.Contains("error");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "停止应用失败");
            return false;
        }
    }

    /// <summary>
    /// 获取APK文件的详细信息
    /// </summary>
    /// <param name="packageName">应用包名</param>
    /// <param name="deviceId">设备ID</param>
    /// <returns>APK信息对象，如果解析失败则返回null</returns>
    public async Task<ApkInfo?> GetApkInfo(string deviceId, string packageName)
    {
        var apkInfo = new ApkInfo
        {
            PackageName = packageName,
            IsInstalled = true
        };
        try
        {

            var tempDir = Path.Combine(Path.GetTempPath(), "Yuandl.ToolsApp");
            Directory.CreateDirectory(tempDir);

            // 设置临时APK和图标路径
            var tempApkPath = Path.Combine(tempDir, $"{packageName}.apk");
            var iconPath = Path.Combine(tempDir, $"{packageName}_icon.png");

            // 获取APK路径
            var pathOutput = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell pm path {packageName}");
            if (!pathOutput.IsNullOrEmpty())
            {
                if (!File.Exists(tempApkPath))
                {
                    // 提取APK路径
                    // 提取APK路径
                    var apkPath = pathOutput.Split('\n').FirstOrDefault(line => line.StartsWith("package:"))?.Substring(8).Trim();
                    if (apkPath.IsNullOrEmpty())
                    {
                        _logger.LogWarning($"应用 {packageName} 路径解析失败");
                        return apkInfo;
                    }
                    // 将APK拉取到临时目录
                    await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} pull {apkPath} \"{tempApkPath}\"");
                    if (!File.Exists(tempApkPath))
                    {
                        _logger.LogWarning($"拉取应用 {packageName} APK文件失败");
                        return apkInfo;
                    }

                }
                apkInfo.FileSize = FormatSize(new FileInfo(tempApkPath).Length);
                // 使用aapt2获取APK信息
                var (success, output) = await ProcessHelper.ExecuteCommandAsync("tools\\aapt.exe", $"dump badging \"{tempApkPath}\"");
                if (success)
                {
                    if (!output.IsNullOrEmpty())
                    {
                        // 解析应用名称
                        var labelMatch = Regex.Match(output, @"application-label:'([^']+)'");
                        if (labelMatch.Success)
                        {
                            apkInfo.AppName = labelMatch.Groups[1].Value;
                        }
                        else
                        {
                            // 尝试匹配中文标签
                            var zhLabelMatch = Regex.Match(output, @"application-label-zh(?:-CN)?:'([^']+)'");
                            if (zhLabelMatch.Success)
                            {
                                apkInfo.AppName = zhLabelMatch.Groups[1].Value;
                            }
                        }

                        // 解析版本信息
                        var versionMatch = Regex.Match(output, @"versionName='([^']+)'");
                        if (versionMatch.Success)
                        {
                            apkInfo.VersionName = versionMatch.Groups[1].Value;
                        }

                        var versionCodeMatch = Regex.Match(output, @"versionCode='(\d+)'");
                        if (versionCodeMatch.Success)
                        {
                            apkInfo.VersionCode = int.Parse(versionCodeMatch.Groups[1].Value);
                        }

                        // 解析SDK版本
                        var sdkMatch = Regex.Match(output, @"sdkVersion:'(\d+)'");
                        if (sdkMatch.Success)
                        {
                            apkInfo.MinSdkVersion = int.Parse(sdkMatch.Groups[1].Value);
                        }

                        var targetSdkMatch = Regex.Match(output, @"targetSdkVersion:'(\d+)'");
                        if (targetSdkMatch.Success)
                        {
                            apkInfo.TargetSdkVersion = int.Parse(targetSdkMatch.Groups[1].Value);
                        }
                    }
                    apkInfo = await ExtractAppIcon(apkInfo, output, iconPath, tempApkPath);


                    // 如果仍然没有获取到名称，使用包名作为备选
                    if (apkInfo.AppName.IsNullOrEmpty())
                    {
                        apkInfo.AppName = packageName;
                    }
                    return apkInfo;
                }
                else {
                    return null;
                }

            }


        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"获取应用 {packageName} 信息失败");
        }
        return null;
    }

    /// <summary>
    /// 从设备中提取应用图标
    /// </summary>
    /// <param name="apkInfo">已填好包名等基础信息的 APK 对象，会被就地补充 <c>Icon</c>。</param>
    /// <param name="output">aapt dump badging 的原始输出，用于定位图标资源路径。</param>
    /// <param name="iconPath">图标落盘路径（临时目录下的 png）。</param>
    /// <param name="tempApkPath">已拉取到本地的 APK 文件路径，图标从其中解压。</param>
    /// <returns>已设置 <c>Icon</c> 的同一对象；取不到时指向默认图标。</returns>
    private async Task<ApkInfo> ExtractAppIcon(ApkInfo apkInfo, string output, string iconPath, string tempApkPath)
    {
        try
        {
            if (!File.Exists(iconPath))
            {

                // 从aapt输出中获取图标路径
                var iconMatches = Regex.Matches(output, @"application-icon-\d+:'([^']+)'");
                if (iconMatches.Count > 0)
                {
                    var iconXmlPath = iconMatches[0].Groups[1].Value;

                    // 尝试从APK中直接提取图标
                    using (var zip = ZipFile.OpenRead(tempApkPath))
                    {
                        // 尝试不同的图标路径
                        var possiblePaths = new[] { iconXmlPath };

                        foreach (var path in possiblePaths)
                        {
                            var entry = zip.GetEntry(path);
                            if (entry != null)
                            {
                                using (var iconStream = entry.Open())
                                using (var fileStream = File.Create(iconPath))
                                {
                                    await iconStream.CopyToAsync(fileStream);
                                }
                                break;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"获取应用 {apkInfo.PackageName} 图标失败: {ex.Message}");
        }
        finally
        {
            apkInfo.Icon = File.Exists(iconPath) ? iconPath : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DefaultAndroidIcon);
        }
        return apkInfo;
    }

    /// <summary>
    /// 格式化文件大小。
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <returns>如 "1.5 MB"</returns>
    private static string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB" };
        int order = 0;
        double len = bytes;
        while (len >= 1024 && order < sizes.Length - 1)
        {
            order++;
            len = len / 1024;
        }
        return $"{len:0.##} {sizes[order]}";
    }
}