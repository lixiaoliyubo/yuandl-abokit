using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Yuandl.Common.Helper;
using Yuandl.Extensions.AdbTool;
using Yuandl.Extensions.Windows;

namespace Yuandl.Extensions.Helpers;

/// <summary>
/// 进程操作相关的帮助类
/// </summary>
public class ProcessHelper
{
    /*
     Windows ® Installer. V 5.0.26100.1150
        msiexec /Option <Required Parameter> [Optional Parameter]

        安装选项
	        </package | /i> <Product.msi>
		        安装或配置产品
	        /a <Product.msi>
		        管理安装 - 在网络上安装产品
	        /j<u|m> <Product.msi> [/t <Transform List>] [/g <Language ID>]
		        公布产品 - m 公布到所有用户，u 公布到当前用户
	        </uninstall | /x> <Product.msi | ProductCode>
		        卸载产品
        显示选项
	        /quiet
		        安静模式，无用户交互
	        /passive
		        无人参与模式 - 只显示进度栏
	        /q[n|b|r|f]
		        设置用户界面级别
		        n - 无用户界面
		        b - 基本界面
		        r - 精简界面
		        f - 完整界面(默认值)
	        /help
		        帮助信息
        重新启动选项
	        /norestart
		        安装完成后不重新启动
	        /promptrestart
		        必要时提示用户重新启动
	        /forcerestart
		        安装后始终重新启动计算机
        日志选项
	        /l[i|w|e|a|r|u|c|m|o|p|v|x|+|!|*] <LogFile>
		        i - 状态消息
		        w - 非致命警告
		        e - 所有错误消息
		        a - 操作的启动
		        r - 操作特定记录
		        u - 用户请求
		        c - 初始用户界面参数
		        m - 内存不足或致命退出信息
		        o - 磁盘空间不足消息
		        p - 终端属性
		        v - 详细输出
		        x - 额外调试信息
		        + - 扩展到现有日志文件
		        ! - 每一行刷新到日志
		        * - 记录所有信息，除了 v 和 x 选项
	        /log <LogFile>
		        与 /l* <LogFile> 相同
        更新选项
	        /update <Update1.msp>[;Update2.msp]
		        应用更新
	        /uninstall <PatchCodeGuid>[;Update2.msp] /package <Product.msi | ProductCode>
		        删除产品的更新
        修复选项
	        /f[p|e|c|m|s|o|d|a|u|v] <Product.msi | ProductCode>
		        修复产品
		        p - 仅当文件丢失时
		        o - 如果文件丢失或安装了更旧的版本(默认值)
		        e - 如果文件丢失或安装了相同或更旧的版本
		        d - 如果文件丢失或安装了不同版本
		        c - 如果文件丢失或较验和与计算的值不匹配
		        a - 强制重新安装所有文件
		        u - 所有必要的用户特定注册表项(默认值)
		        m - 所有必要的计算机特定注册表项(默认值)
		        s - 所有现有的快捷键方式(默认值)
		        v - 从源运行并重新缓存本地安装包
     */
    /// <summary>
    /// 运行指定的命令行命令
    /// </summary>
    /// <param name="command">
    /// 要执行的命令
    /// </param>
    /// <param name="milliseconds">
    /// 等待进程退出的毫秒数，如果为 -1 则无限等待，默认为 -1
    /// </param>
    /// <returns>
    /// 命令的输出结果，如果执行过程中发生异常则返回空字符串
    /// </returns>
    public static string RunExeCommand(string command, int milliseconds = -1)
    {
        string result;
        try
        {
            using (Process process = new Process())
            {
                // 设置要启动的可执行文件名，这里是cmd.exe
                process.StartInfo.FileName = "cmd.exe";
                // 设置命令行参数
                process.StartInfo.Arguments = $"/c {command}";
                // 不使用系统外壳执行，以便能重定向输出等
                process.StartInfo.UseShellExecute = false;
                // 重定向标准输出，这样可以获取命令执行后的结果内容
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.StandardOutputEncoding = Encoding.UTF8;
                // 设置不创建窗口，以隐藏方式运行
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.WindowStyle = ProcessWindowStyle.Hidden;
                // 设置以管理员身份运行
                process.StartInfo.Verb = "runas";
                process.Start();
                string text = process.StandardOutput.ReadToEnd();
                process.WaitForExit(milliseconds);
                result = text;
                process.Close();
            }
        }
        catch
        {
            result = string.Empty;
        }
        return result;
    }

    /// <summary>
    /// 启动 应用 并捕获其输出信息。
    /// </summary>
    /// <param name="exePath">
    /// scrcpy.exe 的路径
    /// </param>
    /// <param name="param">
    /// 参数
    /// </param>
    /// <returns>
    /// 标准输出信息
    /// </returns>
    public static async Task<string> StartExE(string exePath, string param = "", string? workingDirectory = null)
    {
        string output = string.Empty;
        string error = string.Empty;

        ProcessStartInfo startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = param,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            //StandardOutputEncoding = Encoding.UTF8,
            //StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,//是否使用操作系统shell启动
            CreateNoWindow = true
        };
        if (!workingDirectory.IsNullOrEmpty()) {
            startInfo.WorkingDirectory = workingDirectory;
        }
        try
        {
            using Process? process = Process.Start(startInfo);

            if (process == null)
            {
                return "Failed to start the process";
            }

            // 读取标准输出和标准错误流
            error = await process.StandardError.ReadToEndAsync();
            output = await process.StandardOutput.ReadToEndAsync();


            // 先等待进程退出
            await process.WaitForExitAsync();
            // 如果有错误信息，添加到输出中
            if (!error.IsNullOrEmpty())
            {
                output += "\nstderr:\n" + error;
            }

        }
        catch (Exception ex)
        {
            output = $"Failed to start the process: {ex.ToString()}";
        }

        return output;
    }

    /// <summary>
    /// 使用Shell方式运行指定的命令行程序
    /// </summary>
    /// <param name="filename">
    /// 要执行的程序路径
    /// </param>
    /// <param name="arguments">
    /// 传递给程序的参数
    /// </param>
    /// <param name="workingDirectory">
    /// 工作目录，如果为空则使用默认目录
    /// </param>
    public static void ShellRun(string filename, string arguments, string workingDirectory = "")
    {
        ProcessStartInfo startInfo = new ProcessStartInfo();
        startInfo.CreateNoWindow = false;
        startInfo.UseShellExecute = true;  // 改为使用Shell执行，避免阻塞
        startInfo.RedirectStandardOutput = false;
        startInfo.RedirectStandardError = false;
        startInfo.FileName = filename;
        startInfo.Arguments = arguments;
        if (!workingDirectory.IsNullOrEmpty())
        startInfo.WorkingDirectory = workingDirectory;

        Process.Start(startInfo);
        // 移除了WaitForExit调用，让进程异步运行
    }
    /// <summary>
    /// 以管理员权限运行指定的可执行文件
    /// </summary>
    /// <param name="filename">
    /// 要运行的可执行文件的路径
    /// </param>
    /// <param name="arguments">
    /// 传递给可执行文件的参数
    /// </param>
    /// <param name="milliseconds">
    /// 等待进程退出的毫秒数，如果为 -1 则无限等待，默认为 -1
    /// </param>
    /// <returns>
    /// 进程的退出代码
    /// </returns>
    public static int RunWithElevation(string filename, string arguments, int milliseconds = -1)
    {
        if (string.IsNullOrEmpty(filename))
            throw new ArgumentNullException(nameof(filename));

        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = filename,
                Verb = "runas",
                UseShellExecute = true,
                RedirectStandardError = false,
                RedirectStandardOutput = false,
                CreateNoWindow = true,
                Arguments = arguments,
                WorkingDirectory = Path.GetDirectoryName(filename) ?? Directory.GetCurrentDirectory()
            });

            if (process == null)
                return -1;

            if (milliseconds == -1)
                process.WaitForExit();
            else
                process.WaitForExit(milliseconds);

            return process.ExitCode;
        }
        catch (Exception ex)
        {
            // 根据需要处理异常，这里返回-1表示执行失败
            return -1;
        }
    }
    /// <summary>
    /// 异步执行命令并返回执行结果
    /// </summary>
    /// <param name="command">
    /// 要执行的命令路径
    /// </param>
    /// <param name="arguments">
    /// 命令参数
    /// </param>
    /// <param name="acceptLicense">
    /// 是否接受许可协议，默认为false
    /// </param>
    /// <param name="acceptInput">
    /// 接受的输入内容，可为空
    /// </param>
    /// <param name="workingDirectory">
    /// 工作目录，可为空
    /// </param>
    /// <param name="isWait">
    /// 是否等待进程完成，默认为true
    /// </param>
    /// <param name="environmentVariables">
    /// 环境变量字典，可为空
    /// </param>
    /// <returns>
    /// 包含执行成功状态和输出信息的元组
    /// </returns>
    public static async Task<(bool success, string output)> ExecuteCommandAsync(
        string command,
        string arguments,
        bool acceptLicense = false,
        string? acceptInput = null,
        string? workingDirectory = null,
        bool isWait = true,
        Dictionary<string, string>? environmentVariables = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // 检查命令文件是否存在
            if (!File.Exists(command))
            {
                return (false, $"Command file not found: {command}");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = command,
                Arguments = arguments,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                Verb = "runas"  // 以管理员身份运行
            };

            if (environmentVariables != null)
            {
                startInfo.WorkingDirectory = workingDirectory;
            }
            // 设置环境变量
            if (environmentVariables != null)
            {
                foreach (var env in environmentVariables)
                {
                    startInfo.EnvironmentVariables[env.Key] = env.Value;
                }
            }

            if (acceptLicense)
            {
                startInfo.EnvironmentVariables["ANDROID_SDK_ROOT"] = EnvironmentConfig.Paths.SdkDir;
                startInfo.EnvironmentVariables["ANDROID_AVD_HOME"] = EnvironmentConfig.Paths.AvdDir;
                startInfo.EnvironmentVariables["ANDROID_HOME"] = EnvironmentConfig.Paths.SdkDir;
            }

            using var process = Process.Start(startInfo);
            if (process == null)
                throw new Exception("Failed to start the process");

            process.OutputDataReceived += (s, e) =>
            {
                if (!e.Data.IsNullOrEmpty())
                {
                }
            };

            process.ErrorDataReceived += (s, e) =>
            {
                if (!e.Data.IsNullOrEmpty())
                {
                }
            };
            if (isWait)
            {
                var output = new StringBuilder();
                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();

                if (acceptLicense || !acceptInput.IsNullOrEmpty())
                {
                    await Task.Delay(1000);
                    await process.StandardInput.WriteLineAsync(acceptLicense ? "y" : acceptInput);
                    await process.StandardInput.FlushAsync();
                }
                await process.WaitForExitAsync(cancellationToken);
                output.AppendLine(await outputTask);
                output.AppendLine(await errorTask);

                var outputStr = output.ToString();

                return (process.ExitCode == 0, outputStr);
            }

            return (true, "");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }
    /// <summary>
    /// 根据进程名称和会话 ID 获取进程列表
    /// </summary>
    /// <param name="processName">
    /// 进程名称
    /// </param>
    /// <param name="sessionId">
    /// 会话 ID，可为空，若为空则使用当前进程的会话 ID
    /// </param>
    /// <returns>
    /// 满足条件的进程列表
    /// </returns>
    public static List<Process> GetProcessesByNameAndSession(string processName, int? sessionId = null)
    {
        List<Process> result;
        using (Process currentProcess = Process.GetCurrentProcess())
        {
            int sid = (sessionId != null) ? sessionId.Value : currentProcess.SessionId;
            result = (from p in Process.GetProcessesByName(processName)
                      where p.Id != currentProcess.Id && p.SessionId == sid
                      select p).ToList<Process>();
        }
        return result;
    }

    /// <summary>
    /// 根据进程名称和会话 ID 获取未退出的进程及其主窗口句柄
    /// </summary>
    /// <param name="processName">
    /// 进程名称
    /// </param>
    /// <param name="sessionId">
    /// 会话 ID，可为空，若为空则使用当前进程的会话 ID
    /// </param>
    /// <param name="className">
    /// 窗口类名，可为空
    /// </param>
    /// <returns>
    /// 包含进程和主窗口句柄的元组，如果未找到匹配进程则进程为 null 且句柄为 IntPtr.Zero
    /// </returns>
    public static ValueTuple<Process, IntPtr> GetProcessAndWindowHandleByNameAndSession(string processName, int? sessionId = null, string? className = null)
    {
        Process? process2 = GetProcessesByNameAndSession(processName, sessionId).LastOrDefault(a => !a.HasExited);
        if (process2 == null)
        {
            return new ValueTuple<Process, IntPtr>(null, IntPtr.Zero);
        }
        IntPtr mainWindowsHandle = GetMainWindowsHandle(process2, className);
        return new ValueTuple<Process, IntPtr>(process2, mainWindowsHandle);
    }

    /// <summary>
    /// 获取父进程及其主窗口句柄
    /// </summary>
    /// <param name="className">
    /// 窗口类名，可为空
    /// </param>
    /// <returns>
    /// 包含父进程和主窗口句柄的元组，如果父进程为空则进程为 null 且句柄为 IntPtr.Zero
    /// </returns>
    public static ValueTuple<Process, IntPtr> GetParentProcessAndWindowsHandle(string? className = null)
    {
        Process currentProcess = Process.GetCurrentProcess();
        IntPtr item = IntPtr.Zero;
        if (currentProcess != null)
        {
            item = GetMainWindowsHandle(currentProcess, className);
        }
        return new ValueTuple<Process, IntPtr>(currentProcess, item);
    }

    /// <summary>
    /// 获取指定进程的主窗口句柄
    /// </summary>
    /// <param name="process">
    /// 进程对象
    /// </param>
    /// <param name="className">
    /// 窗口类名，可为空
    /// </param>
    /// <returns>
    /// 进程的主窗口句柄，如果未找到则为 IntPtr.Zero
    /// </returns>
    public static IntPtr GetMainWindowsHandle(Process process, string? className = null)
    {
        IntPtr mainWindowHandle = process.MainWindowHandle;
        if (mainWindowHandle == IntPtr.Zero)
        {
            Win32Api.EnumWindows(delegate (IntPtr hwnd, IntPtr pid)
            {
                int value;
                Win32Api.GetWindowThreadProcessId(hwnd, out value);
                if (value == pid)
                {
                    var sb = new StringBuilder(256);
                    Win32Api.GetClassName(hwnd, sb, sb.Capacity);
                    if (className != null && sb.ToString() != className)
                    {
                        return true;
                    }
                    if (Win32Api.GetWindow(hwnd, Win32Api.GetWindowCommands.GW_OWNER) == IntPtr.Zero)
                    {
                        mainWindowHandle = hwnd;
                        return false;
                    }
                }
                return true;
            }, process.Id);
        }
        return mainWindowHandle;
    }
}
