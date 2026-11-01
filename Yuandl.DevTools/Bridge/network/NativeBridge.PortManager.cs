// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.PortManager.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Diagnostics;
using System.IO;
using Yuandl.Services.Network;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——端口管理（PortManager 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在 C# 侧</b>：端口表来自内核（<c>GetExtendedTcpTable</c>）、进程信息来自
/// <c>System.Diagnostics</c> 与 PEB 读取、进程结束与重新拉起都是操作系统调用 ——
/// 浏览器一概做不到。
/// </para>
/// <para>
/// <b>无会话状态</b>：本页只做即时查询与一次性动作，没有需要跨调用保存的会话，
/// 因此不像 Socket / 串口 / 数据库同步那样有 <c>Reset</c> 方法，
/// 页面卸载无需回报宿主。
/// </para>
/// <para>
/// <b>提示文案归 Vue</b>：宿主只回事实（列表、<c>stopped</c> / <c>restarted</c> / <c>killed</c>）
/// 与错误码，"已停止进程 {name}"、"工作目录不存在: {path}"…这类话术
/// 由页面拼；只有底层抛出的原始错误消息经 <c>BridgeResult.Failure</c> 原样透出。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 端口管理服务（无状态，全应用共用一个实例即可）。
    /// </summary>
    private static readonly PortManagerService PortManagerServiceInstance = new();

    // 端口查询

    /// <summary>
    /// 枚举全部活动端口（含占用进程的完整画像）。
    /// </summary>
    /// <returns><c>{ ports: [...] }</c> 的结果 JSON；查询抛异常时为 <c>ok:false</c> 并带错误码 <c>ListFailed</c>。</returns>
    /// <remarks>
    /// 枚举与进程信息读取都是同步阻塞调用（<c>Process.MainModule</c> 会去开进程句柄，
    /// 几十上百个端口时会明显占时间），故放到线程池，避免卡住 WebView2 的调用线程。
    /// </remarks>
    public async Task<string> PortManagerListPorts()
    {
        try
        {
            List<PortInfo> ports = await Task.Run(PortManagerServiceInstance.GetAllActivePorts)
                .ConfigureAwait(false);
            return BridgeResult.OkJson(new { ports });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ListFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    // 进程动作

    /// <summary>
    /// 停止指定进程。
    /// </summary>
    /// <param name="pid">进程 ID（桥接参数只支持字符串）。</param>
    /// <returns><c>{ stopped: true }</c> 表示已终止；PID 非法为 <c>InvalidPid</c>，终止失败为 <c>StopFailed</c>。</returns>
    public Task<string> PortManagerStopProcess(string pid)
    {
        if (!int.TryParse(pid, out int processId) || processId <= 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPid", string.Empty, "pages.host.errors.InvalidPid"));
        }

        try
        {
            bool stopped = PortManagerServiceInstance.StopProcess(processId);
            return Task.FromResult(BridgeResult.OkJson(new { stopped }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("StopFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 重启指定进程：杀掉后用原可执行文件路径重新拉起。
    /// </summary>
    /// <param name="pid">进程 ID。</param>
    /// <param name="commandLine">命令行（拿不到原路径时用它兜底）。</param>
    /// <param name="workingDirectory">工作目录（兜底）。</param>
    /// <returns><c>{ restarted: true }</c> 表示新旧进程交接完成；PID 非法为 <c>InvalidPid</c>，重启失败为 <c>RestartFailed</c>。</returns>
    public Task<string> PortManagerRestartProcess(string pid, string commandLine, string workingDirectory)
    {
        if (!int.TryParse(pid, out int processId) || processId <= 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPid", string.Empty, "pages.host.errors.InvalidPid"));
        }

        try
        {
            bool restarted = PortManagerServiceInstance.RestartProcess(processId, commandLine, workingDirectory);
            return Task.FromResult(BridgeResult.OkJson(new { restarted }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("RestartFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 强制释放端口（结束占用它的进程）。
    /// </summary>
    /// <param name="port">端口号。</param>
    /// <returns><c>{ killed: true }</c> 表示占用进程已结束；端口非法为 <c>InvalidPort</c>，结束失败为 <c>KillFailed</c>。</returns>
    public Task<string> PortManagerKillPort(string port)
    {
        if (!int.TryParse(port, out int portNumber) || portNumber <= 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPort", string.Empty, "pages.host.errors.InvalidPort"));
        }

        try
        {
            bool killed = PortManagerServiceInstance.KillPort(portNumber);
            return Task.FromResult(BridgeResult.OkJson(new { killed }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("KillFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    // 打开位置

    /// <summary>
    /// 在资源管理器中选中并显示指定文件（<c>explorer /select</c>）。
    /// </summary>
    /// <param name="path">文件完整路径。</param>
    /// <returns><c>{ revealed: true, isDirectory }</c>；路径为空为 <c>InvalidPath</c>，不存在为 <c>NotFound</c>，启动失败为 <c>LaunchFailed</c>。</returns>
    /// <remarks>
    /// 实现体已提升为 <see cref="RevealInExplorerJson"/>：启动项页也要用同一动作，
    /// 保留本方法只是不破坏既有桥接契约（前端 <c>portManager.revealInExplorer</c> 仍在调它）。
    /// "打开文件夹"直接复用已有的
    /// <see cref="OpenPath"/> —— 语义完全一致，不重复造一个方法。
    /// </remarks>
    public Task<string> PortManagerRevealInExplorer(string path) => Task.FromResult(RevealInExplorerJson(path));

    /// <summary>
    /// 在资源管理器中定位指定路径（文件则选中，目录则打开该目录）的共用实现。
    /// </summary>
    /// <param name="path">文件或目录的完整路径。</param>
    /// <returns>成功为 <c>{ revealed: true, isDirectory }</c>；空路径 <c>InvalidPath</c>、不存在 <c>NotFound</c>、启动失败 <c>LaunchFailed</c>。</returns>
    /// <remarks>
    /// <para>
    /// 🔴 目录与文件都要支持：软件管理页的「打开位置」拿到的
    /// <c>InstallLocation</c> 来自注册表，**多数应用是目录，但部分应用把它写成
    /// exe 路径**（或从 <c>UninstallString</c> 去文件名失败后回落成 exe）。
    /// 只支持文件时，目录会被判成 NotFound；而若改用 <c>openPath</c>「用默认程序打开」，
    /// exe 路径会**直接启动那个程序** —— 这正是「打开位置却打开了程序」的成因。
    /// </para>
    /// </remarks>
    internal static string RevealInExplorerJson(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return BridgeResult.FailJson("InvalidPath", string.Empty, "pages.host.errors.InvalidPath");
        }

        bool isFile = File.Exists(path);
        bool isDirectory = Directory.Exists(path);

        if (!isFile && !isDirectory)
        {
            return BridgeResult.FailJson("NotFound", string.Empty, "pages.host.errors.NotFound");
        }

        try
        {
            // 文件 → 打开所在目录并选中；目录 → 直接打开该目录
            ProcessStartInfo startInfo = isFile
                ? new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true,
                }
                : new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true,
                };

            Process.Start(startInfo)?.Dispose();

            // 🔴 explorer.exe 对已运行的实例会返回非 0 退出码，不能用退出码判断失败
            return BridgeResult.OkJson(new { revealed = true, isDirectory });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("LaunchFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }
}
