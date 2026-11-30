// 【模块】src/Yuandl.Services/AdbTool/AvdCommandService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.Diagnostics;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Services.Helpers;

namespace Yuandl.Services.AdbTool;

/// <summary>
/// AVD / SDK / ADB 命令行封装：把 Android 命令行工具的输出拉成结构化结果。
/// </summary>
public class AvdCommandService
{
    /// <summary>
    /// ADB 路径覆盖（由宿主层在启动时注入，如设置页配置的 adb.exe）。
    /// 为 null 时 <see cref="ExecuteAdbCommand"/> 回退 <see cref="EnvironmentConfig.Paths.FindAdbPath"/>。
    /// </summary>
    public string? AdbPathOverride { get; set; }

    /// <summary>
    /// 解析本次要用的 ADB 路径：优先覆盖值，其次动态查找。
    /// </summary>
    /// <returns>可执行的 adb 路径（可能是裸命令名 <c>adb</c>，交给 PATH 解析）。</returns>
    private string ResolveAdbPath()
    {
        if (!string.IsNullOrWhiteSpace(AdbPathOverride) && File.Exists(AdbPathOverride))
        {
            return AdbPathOverride;
        }

        return EnvironmentConfig.Paths.FindAdbPath();
    }

    /// <summary>
    /// 执行SDK管理器命令
    /// </summary>
    /// <param name="arguments">命令参数</param>
    /// <param name="action">逐行输出回调（stdout 原样、stderr 加 <c>[error]</c> 前缀），用于把进度推给界面。</param>
    /// <param name="cancellationToken">取消令牌，取消时抛 <see cref="OperationCanceledException"/> 并返回失败。</param>
    /// <returns>返回执行结果和消息的元组</returns>
    public async Task<(bool success, string message)> ExecuteSdkManagerCommand(string arguments, Action<string> action, CancellationToken cancellationToken = default)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = EnvironmentConfig.Paths.SdkManagerPath,
                Arguments = $"{arguments} --sdk_root=\"{EnvironmentConfig.Paths.SdkDir}\" --verbose",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            // 设置环境变量
            startInfo.EnvironmentVariables["REPO_URL"] = "https://mirrors.cloud.tencent.com/android/repository/";
            startInfo.EnvironmentVariables["ANDROID_SDK_ROOT"] = EnvironmentConfig.Paths.SdkDir;
            startInfo.EnvironmentVariables["ANDROID_AVD_HOME"] = EnvironmentConfig.Paths.AvdDir;
            startInfo.EnvironmentVariables["ANDROID_HOME"] = EnvironmentConfig.Paths.SdkDir;

            using var process = Process.Start(startInfo);
            if (process == null)
            {
                throw new Exception("Failed to start the SDK Manager process");
            }

            var output = new StringBuilder();
            var error = new StringBuilder();

            // 异步读取输出
            process.OutputDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    var line = e.Data.Trim();
                    output.AppendLine(line);

                    action.Invoke($"{line}");
                }
            };

            process.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrEmpty(e.Data))
                {
                    error.AppendLine(e.Data);
                    action.Invoke($"[error] {e.Data}");
                }
            };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // 自动接受许可协议
            if (arguments.Contains("--install"))
            {
                await Task.Delay(1000); // 等待进程启动
                process.StandardInput.WriteLine("y");
                process.StandardInput.WriteLine("y");
            }

            await process.WaitForExitAsync(cancellationToken);

            var success = process.ExitCode == 0;
            var message = success ? output.ToString() : error.ToString();

            if (!success)
            {
                throw new Exception($"SDK Manager command failed: {message}");
            }

            return (true, message);
        }
        catch (Exception ex)
        {
            return (false, $"SDK Manager command failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 执行AVD管理器命令
    /// </summary>
    /// <param name="arguments">命令行参数</param>
    /// <param name="cancellationToken">取消令牌，取消时返回失败并带取消原因。</param>
    /// <returns>返回命令执行结果和输出消息的元组</returns>
    /// <remarks>
    /// 此方法会：
    /// 1. 验证AVD管理器路径
    /// 2. 设置必要的环境变量
    /// 3. 执行指定的AVD管理器命令
    /// 4. 处理命令执行结果
    /// </remarks>
    public async Task<(bool success, string output)> ExecuteAvdManagerCommand(string arguments, CancellationToken cancellationToken)
    {
        try
        {
            var (success, output) = await ProcessHelper.ExecuteCommandAsync(
                EnvironmentConfig.Paths.AvdManagerPath,
                arguments,
                acceptLicense: false,
                environmentVariables: new Dictionary<string, string>
                {
                    ["ANDROID_SDK_ROOT"] = EnvironmentConfig.Paths.SdkDir,
                    ["ANDROID_AVD_HOME"] = EnvironmentConfig.Paths.AvdDir,
                    ["ANDROID_HOME"] = EnvironmentConfig.Paths.SdkDir
                }, cancellationToken: cancellationToken);

            if (!success)
            {
                throw new Exception($"AVD Manager command failed: {output}");
            }

            // 检查是否需要接受创建 AVD 的提示
            if (output.Contains("Do you wish to create a custom hardware profile"))
            {
                (success, output) = await ProcessHelper.ExecuteCommandAsync(
                    EnvironmentConfig.Paths.AvdManagerPath,
                    arguments,
                    acceptInput: "no", // 使用默认硬件配置
                    environmentVariables: new Dictionary<string, string>
                    {
                        ["ANDROID_SDK_ROOT"] = EnvironmentConfig.Paths.SdkDir,
                        ["ANDROID_AVD_HOME"] = EnvironmentConfig.Paths.AvdDir,
                        ["ANDROID_HOME"] = EnvironmentConfig.Paths.SdkDir
                    }, cancellationToken: cancellationToken);
            }

            return (success, output);
        }
        catch (Exception ex)
        {
            return (false, $"AVD Manager command failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 执行ADB命令
    /// </summary>
    /// <param name="arguments">命令行参数</param>
    /// <returns>返回命令执行的输出结果</returns>
    /// <remarks>
    /// 此方法会：
    /// 1. 检查ADB工具是否可用
    /// 2. 执行指定的ADB命令
    /// 3. 捕获并处理可能的异常
    /// 4. 记录命令执行日志
    /// </remarks>
    public async Task<string> ExecuteAdbCommand(string arguments)
    {
        // 动态解析 ADB 路径：优先设置页配置的覆盖值，其次 ANDROID_HOME / 常见安装目录，
        // 回退自管 SDK，再回退 PATH 里的 adb。
        // 🔴 不能再用 EnvironmentConfig.Paths.AdbPath（那是指向自管 SDK 的静态路径）——
        // 用户实际连手机用的往往是系统里另一套 adb（如 Android Studio 的），
        // 两个 adb server 不互通，会导致「设备已连上但这里查不到」。
        var adbPath = ResolveAdbPath();
        if (adbPath.IsNullOrEmpty() || (!File.Exists(adbPath) && adbPath != "adb"))
        {
            throw new Exception("ADB is unavailable or its path is misconfigured");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = adbPath,
                Arguments = arguments,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(adbPath) ?? EnvironmentConfig.Paths.PlatformToolsDir
            };

            using var process = Process.Start(startInfo);
            if (process == null)
                throw new Exception("Failed to start the ADB process");

            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            if (process.ExitCode != 0)
            {
                throw new Exception($"ADB command failed (exit code {process.ExitCode}): {error}");
            }

            return output;
        }
        catch (Exception ex)
        {
            throw new Exception($"ADB command error: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// 异步执行ADB命令
    /// </summary>
    /// <param name="arguments">命令行参数</param>
    /// <returns>包含执行结果和错误信息的元组</returns>
    public async Task<(bool success, string result)> ExecuteAdbCommandAsync(string arguments)
    {
        try
        {
            var result = await ExecuteAdbCommand(arguments);
            return (true, result);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>
    /// 执行SDK管理器的--list_installed命令，获取已安装组件列表
    /// </summary>
    /// <returns>返回已安装组件列表和执行结果的元组</returns>
    public async Task<(bool success, List<string> installedComponents)> ExecuteSdkManagerListInstalledCommand()
    {
        try
        {
            // 设置命令参数
            var arguments = $"--list_installed --sdk_root=\"{EnvironmentConfig.Paths.SdkDir}\"";
            
            // 设置环境变量
            var environmentVariables = new Dictionary<string, string>
            {
                ["REPO_URL"] = "https://mirrors.cloud.tencent.com/android/repository/",
                ["ANDROID_SDK_ROOT"] = EnvironmentConfig.Paths.SdkDir,
                ["ANDROID_AVD_HOME"] = EnvironmentConfig.Paths.AvdDir,
                ["ANDROID_HOME"] = EnvironmentConfig.Paths.SdkDir
            };
            
            // 使用 ProcessHelper.ExecuteCommandAsync 执行命令
            var (success, output) = await ProcessHelper.ExecuteCommandAsync(
                command: EnvironmentConfig.Paths.SdkManagerPath,
                arguments: arguments,
                acceptLicense: false,
                acceptInput: null,
                workingDirectory: null,
                isWait: true,
                environmentVariables: environmentVariables);

            if (!success)
            {
                throw new Exception($"SDK Manager command failed: {output}");
            }

            // 解析已安装组件
            var installedComponents = ParseInstalledComponents(output);
            return (true, installedComponents);
        }
        catch (Exception)
        {
            return (false, new List<string>());
        }
    }

    /// <summary>
    /// 解析SDK Manager --list_installed命令的输出，提取已安装组件列表
    /// </summary>
    /// <param name="output">命令输出文本</param>
    /// <returns>已安装组件列表</returns>
    private List<string> ParseInstalledComponents(string output)
    {
        var components = new List<string>();
        
        // 分割输出为行
        var lines = output.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        
        // 查找已安装组件的开始标记
        var inInstalledSection = false;
        var inTableSection = true;
        
        foreach (var line in lines)
        {
            var trimmedLine = line.Trim();

            // 跳过空行
            if (trimmedLine.IsNullOrEmpty() || !trimmedLine.Contains("|"))
            {
                continue;
            }
            // 找到已安装组件的开始
            if (!inInstalledSection && trimmedLine.Contains("-------"))
            {
                inInstalledSection = true;
                continue;
            }
            
            
            // 如果是表格行，解析组件
            if (inTableSection && inInstalledSection)
            {
                // 使用 " | " 分割行，提取第一个字段作为组件名称
                var parts = trimmedLine.Split(new[] { " | " }, StringSplitOptions.None);
                if (parts.Length > 0)
                {
                    var componentName = parts[0].Trim();
                    if (!string.IsNullOrWhiteSpace(componentName))
                    {
                        components.Add(componentName);
                    }
                }
            }
            // 兼容旧格式
            else
            {
                // 解析组件行，格式示例: "  platform-tools;34.0.5          "
                // 提取组件名称和版本
                var match = System.Text.RegularExpressions.Regex.Match(trimmedLine, @"^\s*([\w\-;\.]+)\s*$|\s*([\w\-;\.]+)\s+\d+\.\d+(\.\d+)*\s*$");
                if (match.Success)
                {
                    var componentName = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                    if (!string.IsNullOrWhiteSpace(componentName))
                    {
                        components.Add(componentName);
                    }
                }
            }
        }
        
        return components;
    }
}