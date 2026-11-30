// 【模块】src/Yuandl.Services/AdbTool/ApkService.cs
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
    /// aapt.exe 路径缓存：首次解析后复用，避免每个应用都扫描一次 SDK 目录。
    /// </summary>
    private string? _aaptPath;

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
            // 只查一次列表：-f 输出 APK 完整路径，-3 只保留第三方应用
            var command = $"-s {deviceId} shell pm list packages -f{(systemApps ? "" : " -3")}";
            _logger.LogInformation($"执行命令: {command}");
            var output = await _avdCommandService.ExecuteAdbCommand(command);
            if (string.IsNullOrEmpty(output))
            {
                _logger.LogWarning($"未能获取到设备 {deviceId} 的应用列表");
                return false;
            }

            // 输出行形如 package:/data/app/~~x==/com.foo-y==/base.apk=com.foo
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (token.IsCancellationRequested) break;

                var text = line.Trim();
                if (!text.StartsWith("package:", StringComparison.Ordinal)) continue;

                // 包名在最后一个 '=' 之后；路径中可能含 '='（如 ~~xxx==），不能用第一个
                var body = text["package:".Length..];
                var separator = body.LastIndexOf('=');
                if (separator <= 0) continue;

                var apkPath = body[..separator].Trim();
                var packageName = body[(separator + 1)..].Trim();
                if (apkPath.IsNullOrEmpty() || packageName.IsNullOrEmpty()) continue;

                // 基础信息先用包名占位，真实名称/版本/图标由后台补全
                apps.Add(new ApkInfo
                {
                    PackageName = packageName,
                    AppName = packageName,
                    FilePath = apkPath,
                    IsSystem = IsSystemApkPath(apkPath),
                    IsInstalled = true,
                    Icon = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DefaultAndroidIcon),
                });
            }

            _logger.LogInformation($"设备 {deviceId} 应用列表解析完成，共 {apps.Count} 个");
            return apps.Count > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取已安装应用列表失败");
            return false;
        }
    }

    /// <summary>
    /// 后台补全应用信息（名称/版本/图标/体积）。
    /// 只补全第三方应用：系统应用数量多、单个体积大，全量拉取会长时间占满 adb 通道。
    /// </summary>
    /// <param name="deviceId">目标设备序列号。</param>
    /// <param name="baseApps"><see cref="GetInstalledApps"/> 得到的基础列表。</param>
    /// <param name="token">取消令牌，切换设备或重新刷新时取消。</param>
    /// <param name="onItem">每补全一个应用回调一次，供上层增量推送。</param>
    public async Task EnrichAppsAsync(string deviceId, IReadOnlyList<ApkInfo> baseApps, CancellationToken token, Action<ApkInfo>? onItem = null)
    {
        try
        {
            // 仅补全第三方应用，避免系统应用产生海量传输
            var targets = baseApps.Where(a => !a.IsSystem && !a.FilePath.IsNullOrEmpty()).ToList();
            if (targets.Count == 0) return;

            _logger.LogInformation($"开始补全设备 {deviceId} 的 {targets.Count} 个第三方应用信息");

            // 并发数压到 4：adb 单通道并发过高会互相抢占，反而更慢甚至超时
            using var semaphore = new SemaphoreSlim(4);
            var tasks = targets.Select(async app =>
            {
                try
                {
                    await semaphore.WaitAsync(token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                try
                {
                    if (token.IsCancellationRequested) return;

                    // 直接复用列表里的 APK 路径，省掉一次 pm path
                    var info = await GetApkInfo(deviceId, app.PackageName, app.FilePath, token);
                    if (info != null) onItem?.Invoke(info);
                }
                catch (OperationCanceledException)
                {
                    // 取消属于正常流程
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"补全应用 {app.PackageName} 信息失败: {ex.Message}");
                }
                finally
                {
                    semaphore.Release();
                }
            }).ToList();

            await Task.WhenAll(tasks);
            _logger.LogInformation($"设备 {deviceId} 应用信息补全结束");
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("应用信息补全已取消");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "应用信息补全失败");
        }
    }

    /// <summary>
    /// 判断 APK 路径是否属于系统分区。
    /// </summary>
    /// <param name="apkPath">设备上的 APK 绝对路径。</param>
    /// <returns><see langword="true"/> 表示系统应用。</returns>
    private static bool IsSystemApkPath(string apkPath) =>
        apkPath.StartsWith("/system/", StringComparison.Ordinal)
        || apkPath.StartsWith("/system_ext/", StringComparison.Ordinal)
        || apkPath.StartsWith("/product/", StringComparison.Ordinal)
        || apkPath.StartsWith("/vendor/", StringComparison.Ordinal)
        || apkPath.StartsWith("/odm/", StringComparison.Ordinal)
        || apkPath.StartsWith("/apex/", StringComparison.Ordinal);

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
    /// 获取APK文件的详细信息（先查包名对应的设备路径）
    /// </summary>
    /// <param name="packageName">应用包名</param>
    /// <param name="deviceId">设备ID</param>
    /// <returns>APK信息对象，如果解析失败则返回null</returns>
    public Task<ApkInfo?> GetApkInfo(string deviceId, string packageName) =>
        GetApkInfo(deviceId, packageName, null, CancellationToken.None);

    /// <summary>
    /// 获取APK文件的详细信息
    /// </summary>
    /// <param name="deviceId">设备ID</param>
    /// <param name="packageName">应用包名</param>
    /// <param name="knownApkPath">列表阶段已解析出的 APK 路径；传空则再执行一次 <c>pm path</c>。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>APK信息对象，如果解析失败则返回null</returns>
    public async Task<ApkInfo?> GetApkInfo(string deviceId, string packageName, string? knownApkPath, CancellationToken token)
    {
        var apkInfo = new ApkInfo
        {
            PackageName = packageName,
            IsInstalled = true
        };
        try
        {
            token.ThrowIfCancellationRequested();

            var tempDir = Path.Combine(Path.GetTempPath(), "Yuandl.ToolsApp");
            Directory.CreateDirectory(tempDir);

            // 设置临时APK和图标路径
            var tempApkPath = Path.Combine(tempDir, $"{packageName}.apk");
            var iconPath = Path.Combine(tempDir, $"{packageName}_icon.png");

            // 优先使用调用方传入的路径，省掉一次 pm path
            var apkPath = knownApkPath;
            if (apkPath.IsNullOrEmpty())
            {
                var pathOutput = await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} shell pm path {packageName}");
                apkPath = pathOutput
                    .Split('\n')
                    .Select(line => line.Trim())
                    .FirstOrDefault(line => line.StartsWith("package:", StringComparison.Ordinal))
                    ?.Substring("package:".Length)
                    .Trim();
            }

            if (apkPath.IsNullOrEmpty())
            {
                _logger.LogWarning($"应用 {packageName} 路径解析失败");
                return apkInfo;
            }

            // 本地已有缓存时直接复用，跳过拉取
            if (!File.Exists(tempApkPath))
            {
                token.ThrowIfCancellationRequested();
                await _avdCommandService.ExecuteAdbCommand($"-s {deviceId} pull \"{apkPath}\" \"{tempApkPath}\"");
                if (!File.Exists(tempApkPath))
                {
                    _logger.LogWarning($"拉取应用 {packageName} APK文件失败");
                    return apkInfo;
                }
            }

            apkInfo.FileSize = FormatSize(new FileInfo(tempApkPath).Length);
            // 使用aapt获取APK信息（aapt 优先取随包工具，其次取 SDK build-tools）
            var (success, output) = await ProcessHelper.ExecuteCommandAsync(ResolveAaptPath(), $"dump badging \"{tempApkPath}\"");
            if (!success)
            {
                _logger.LogWarning("aapt 解析 {Package} 失败，路径：{Aapt}", packageName, ResolveAaptPath());
                return null;
            }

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
        catch (OperationCanceledException)
        {
            // 取消属于正常流程（切换设备/重新刷新），不记错误
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"获取应用 {packageName} 信息失败");
            return null;
        }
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
                // 汇总 aapt 输出中的图标候选：按密度从高到低，避免取到 120dpi 的模糊图标
                var candidates = Regex.Matches(output, @"application-icon-(\d+):'([^']+)'")
                    .Select(match =>
                    {
                        var density = int.TryParse(match.Groups[1].Value, out var value) ? value : 0;
                        // 65534 是 anydpi-v26 自适应图标（xml），65535 是普通 anydpi，按最大密度看待
                        if (density == 65534) density = 0;
                        else if (density == 65535) density = int.MaxValue;
                        return (Density: density, Path: match.Groups[2].Value);
                    })
                    .OrderByDescending(item => item.Density)
                    .Select(item => item.Path)
                    .Distinct()
                    .ToList();
                var applicationIcon = Regex.Match(output, @"application:\s+label='[^']*'\s+icon='([^']+)'");
                if (applicationIcon.Success && !candidates.Contains(applicationIcon.Groups[1].Value))
                {
                    candidates.Add(applicationIcon.Groups[1].Value);
                }

                using var zip = ZipFile.OpenRead(tempApkPath);

                // 优先挑位图：自适应图标是 anydpi 下的 xml，不能直接当图片显示
                var rasterPath = candidates
                    .FirstOrDefault(path => IsRasterImage(path) && zip.GetEntry(path) != null);

                if (rasterPath.IsNullOrEmpty())
                {
                    // 自适应图标兜底：按 xml 同名的位图去 mipmap/drawable 里找
                    var baseName = candidates
                        .Select(Path.GetFileNameWithoutExtension)
                        .FirstOrDefault(name => !name.IsNullOrEmpty());
                    if (!baseName.IsNullOrEmpty())
                    {
                        rasterPath = zip.Entries
                            .Where(entry => IsRasterImage(entry.FullName)
                                            && Path.GetFileNameWithoutExtension(entry.FullName)
                                                .StartsWith(baseName!, StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(entry => entry.FullName.Contains("xxxhdpi") ? 4
                                : entry.FullName.Contains("xxhdpi") ? 3
                                : entry.FullName.Contains("xhdpi") ? 2 : 1)
                            .Select(entry => entry.FullName)
                            .FirstOrDefault();
                    }
                }

                if (!rasterPath.IsNullOrEmpty())
                {
                    var entry = zip.GetEntry(rasterPath!);
                    if (entry != null)
                    {
                        using var iconStream = entry.Open();
                        using var fileStream = File.Create(iconPath);
                        await iconStream.CopyToAsync(fileStream);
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
    /// 判断 APK 内的资源路径是否为可直接显示的位图。
    /// </summary>
    /// <param name="path">APK 内资源路径。</param>
    /// <returns>png / webp / jpg 返回 <c>true</c>。</returns>
    private static bool IsRasterImage(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 解析 aapt.exe 路径：随包 tools 目录 → Android SDK build-tools（版本最高）→ 系统 PATH。
    /// </summary>
    /// <returns>可用于启动的 aapt 路径。</returns>
    private string ResolveAaptPath()
    {
        if (_aaptPath is not null)
        {
            return _aaptPath;
        }

        try
        {
            // 1. 优先使用随程序发布的 tools\aapt.exe
            var bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "aapt.exe");
            if (File.Exists(bundled))
            {
                _aaptPath = bundled;
                return _aaptPath;
            }

            // 2. 退回 Android SDK build-tools，取版本号最高的一层
            var buildToolsDir = EnvironmentConfig.Paths.BuildToolsDir;
            if (!buildToolsDir.IsNullOrEmpty() && Directory.Exists(buildToolsDir))
            {
                var candidate = Directory.GetDirectories(buildToolsDir)
                    .Select(dir => Path.Combine(dir, "aapt.exe"))
                    .Where(File.Exists)
                    .OrderByDescending(path =>
                        Version.TryParse(Path.GetFileName(Path.GetDirectoryName(path)), out var version)
                            ? version
                            : new Version(0, 0))
                    .FirstOrDefault();
                if (!candidate.IsNullOrEmpty())
                {
                    _logger.LogInformation("使用 SDK build-tools 中的 aapt：{Path}", candidate);
                    _aaptPath = candidate!;
                    return _aaptPath;
                }
            }

            _logger.LogWarning("未找到 aapt.exe（tools 目录与 SDK build-tools 均不存在），应用名称和图标将无法解析");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "解析 aapt.exe 路径失败");
        }

        // 3. 交给系统 PATH
        _aaptPath = "aapt";
        return _aaptPath;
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