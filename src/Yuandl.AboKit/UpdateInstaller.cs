// 【模块】src/Yuandl.AboKit/UpdateInstaller.cs
// 【调用链】NativeBridge.UpdateInstallNow → 本文件 —— 前端设置页「一键升级」按钮
// 【移植来源】E:\一键激活windows工具\src\MasActivator\UpdateService.cs 的安装段
//   （下载 → 校验文件版本 → 批处理等待退出 → 覆盖替换 → 重启），适配本项目差异：
//   ① 本项目是**框架依赖多文件目录发布**（exe + DLL + web/），不能只替换 exe，
//      必须下载 zip 解压覆盖整个安装目录；② 更新包与哈希都来自平台 Release
//      （UpdateChecker 取 assets 与描述里的 SHA-256），下载后先校验哈希再解压。
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Yuandl.AboKit;

/// <summary>
/// 一键升级的进度快照。<c>Stage</c> 为 download 时按字节计百分比；其余阶段按步提示。
/// </summary>
/// <param name="Received">已下载字节（非下载阶段为 0）。</param>
/// <param name="Total">总字节（服务器未给 Content-Length 时为 0）。</param>
/// <param name="Stage">当前阶段：download / extract / verify / ready。</param>
public readonly record struct UpdateInstallProgress(long Received, long Total, string Stage)
{
    /// <summary>
    /// 下载百分比（0~100）；总数未知时为 0。
    /// </summary>
    public int Percent => Total > 0 ? (int)(Received * 100 / Total) : 0;
}

/// <summary>
/// 自更新安装器：下载更新 zip → 校验哈希 → 解压到暂存目录并校验包内 AboKit.exe 版本 →
/// 生成批处理（等待本进程退出 → robocopy 覆盖安装目录 → 重启）→ 隐藏执行后由宿主退出。
/// </summary>
/// <remarks>
/// <para>
/// **为什么用暂存目录 + 批处理**：运行中的 exe 与 DLL 被系统锁定，无法在进程内
/// 替换自身 —— 唯一可行路径是「先下载并校验完，再由外部脚本等进程退出后替换」。
/// 批处理等待 PID 退出、替换失败自动重试 10 次（刚退出时文件偶尔仍被占用），
/// 与移植来源一致；路径带引号传递，不依赖 8.3 短路径（多文件目录太长，短路径不可靠）。
/// </para>
/// <para>
/// **覆盖式升级的安全性**：robocopy /E 只增改不删除，用户数据（abokit.db 等）不会被清掉；
/// 但发布包里带了一份 `appsettings.json`（脱敏模板，由流水线用 appsettings.example.json 生成），
/// 若随包覆盖会冲掉用户安装目录里的真实配置（数据库连接串、AI 密钥、主题等），
/// 因此解压后先清掉暂存区配置、robocopy 再用 /XF 排除，两处都保证 **appsettings*.json 只更新不覆盖**。
/// 下载包先比 SHA-256（防换包），包内 AboKit.exe
/// 的文件版本必须 ≥ 声明版本（防旧包回装后反复提示更新）—— 两道校验都在解压前/后完成，
/// 任一不通过都不进入替换流程。
/// </para>
/// </remarks>
internal static class UpdateInstaller
{
    /// <summary>
    /// 更新工作目录（下载 zip、暂存解压、批处理脚本都放这里）。
    /// </summary>
    private static readonly string WorkDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.AboKit",
        "update");

    /// <summary>
    /// 下载的更新包文件名。
    /// </summary>
    private const string ZipName = "abokit-update.zip";

    /// <summary>
    /// 解压暂存目录名（WorkDir 下）。
    /// </summary>
    private const string StageDirName = "staged";

    /// <summary>
    /// 应用更新批处理脚本名（WorkDir 下）。
    /// </summary>
    private const string ScriptName = "apply-update.cmd";

    /// <summary>
    /// 宿主可执行文件名（zip 内平铺同名，校验与重启都指它）。
    /// </summary>
    private const string ExeName = "AboKit.exe";

    /// <summary>
    /// 执行一键升级的完整流程。返回即表示替换脚本已启动，宿主应尽快退出。
    /// </summary>
    /// <param name="downloadUrl">更新包 zip 直链（Release 附件，来自 <see cref="UpdateChecker"/>）。</param>
    /// <param name="expectedVersion">Release 声明的版本号（不带 v 前缀）。</param>
    /// <param name="expectedSha256">Release 描述里公布的 SHA-256；null/空表示该版本没公布，跳过哈希校验。</param>
    /// <param name="processId">当前宿主进程 ID，批处理据此等待退出。</param>
    /// <param name="progress">进度回调（download 按字节，verify/extract/ready 按阶段）。</param>
    /// <param name="cancellationToken">取消令牌（下载与解压可中断）。</param>
    /// <exception cref="InvalidOperationException">哈希不符、包内缺 AboKit.exe、版本不达标等业务性失败。</exception>
    public static async Task InstallAsync(
        string downloadUrl,
        string expectedVersion,
        string? expectedSha256,
        int processId,
        IProgress<UpdateInstallProgress> progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            throw new InvalidOperationException("缺少更新包下载地址");
        }

        Directory.CreateDirectory(WorkDir);
        string zipPath = Path.Combine(WorkDir, ZipName);
        string stageDir = Path.Combine(WorkDir, StageDirName);

        // 1) 下载：流式写盘 + 实时进度（HttpClient 默认会整体缓冲到内存，27MB 也没事，
        //    但流式可以边下边报进度，用户体验更好）
        progress.Report(new UpdateInstallProgress(0, 0, "download"));
        using (HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan })
        using (HttpResponseMessage resp = await http.GetAsync(
                   downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using Stream source = await resp.Content.ReadAsStreamAsync(cancellationToken);
            await using FileStream target = File.Create(zipPath);
            byte[] buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                progress.Report(new UpdateInstallProgress(received, total, "download"));
            }
        }

        // 2) 校验下载包完整性：先算 SHA-256 比对，不符立即丢弃，不进入解压覆盖
        //
        //    哈希与版本号管的是两件事：版本号防「旧包回装」，哈希防「包被换过」
        //    （代理截断、CDN 回源到旧文件、中间人替换）。更新走第三方 Release，
        //    只能靠发布页公布的哈希做自证 —— 这也是对外承诺的「包可自检」在客户端的落点。
        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            progress.Report(new UpdateInstallProgress(0, 0, "verify"));
            string actual = await ComputeSha256Async(zipPath, cancellationToken);
            string expectedHash = expectedSha256.Trim().ToLowerInvariant();
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(zipPath);
                throw new InvalidOperationException(
                    $"更新包校验失败：期望 {Short(expectedHash)}，实际 {Short(actual)}，已丢弃");
            }
        }

        // 3) 解压到暂存目录（tar 是 Win10 1803+ 系统自带，解 zip 比 Expand-Archive 快一个量级）
        progress.Report(new UpdateInstallProgress(0, 0, "extract"));
        if (Directory.Exists(stageDir))
        {
            Directory.Delete(stageDir, recursive: true);
        }
        Directory.CreateDirectory(stageDir);
        RunHidden("tar.exe", $"-xf \"{zipPath}\" -C \"{stageDir}\"", timeoutMs: 120_000);

        // 配置不进更新：发布包里的 appsettings.json 是脱敏模板，覆盖到安装目录会丢失用户的
        // 数据库连接串 / 密钥 / 主题。解压后先删暂存区里的 appsettings*.json，
        // 批处理里 robocopy 还会再 /XF 排除一遍（双保险，防止日后改脚本时漏掉）。
        foreach (string configFile in Directory.EnumerateFiles(stageDir, "appsettings*.json"))
        {
            TryDelete(configFile);
        }

        // 4) 校验暂存包内的 AboKit.exe 版本 ≥ 声明版本 —— 防旧包回装（移植来源的核心校验）
        progress.Report(new UpdateInstallProgress(0, 0, "verify"));
        string stagedExe = Path.Combine(stageDir, ExeName);
        if (!File.Exists(stagedExe))
        {
            throw new InvalidOperationException("更新包内缺少 AboKit.exe，包不完整");
        }
        Version? fileVersion = ReadFileVersion(stagedExe)
            ?? throw new InvalidOperationException("无法读取更新包的版本号");
        if (Version.TryParse(expectedVersion, out Version? expected) && fileVersion < expected)
        {
            throw new InvalidOperationException(
                $"更新包版本（{fileVersion}）低于服务器声明版本（{expected}），已中止替换");
        }

        // 5) 生成替换脚本并隐藏启动；宿主随后退出，脚本接管
        //
        //    ⚠ 脚本内容必须是纯 ASCII，含本机路径的变量一律走环境变量传入：
        //    cmd.exe 按控制台代码页（中文系统为 936/GBK）逐行读取 .cmd，
        //    而 .NET（Core）里 Encoding.Default 恒为 UTF-8 —— 用 Encoding.Default 写
        //    UTF-8 中文路径会被 cmd 当 GBK 解码（「开发者工具箱」→「寮€鍙戣€呭伐鍏风」），
        //    robocopy 便在错误路径下新建一个乱码目录、原目录纹丝不动。
        //    环境变量经 CreateProcessW 以 UTF-16 传递，cmd 展开后再以 Unicode 传给
        //    robocopy/start，与代码页无关。
        progress.Report(new UpdateInstallProgress(0, 0, "ready"));
        string scriptPath = Path.Combine(WorkDir, ScriptName);
        File.WriteAllText(scriptPath, BuildScript(processId), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        using (Process starter = new Process())
        {
            starter.StartInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            starter.StartInfo.Environment["ABOKIT_STAGE"] = stageDir;
            starter.StartInfo.Environment["ABOKIT_TARGET"] = AppContext.BaseDirectory.TrimEnd('\\');
            starter.StartInfo.Environment["ABOKIT_ZIP"] = zipPath;
            starter.Start();
        }
    }

    /// <summary>
    /// 流式计算文件的 SHA-256（小写十六进制）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>64 位十六进制小写哈希。</returns>
    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// 删除文件，失败不抛 —— 用于丢弃校验失败的包（删不掉下次覆盖也行）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // 被占用就算了，下次下载会覆盖
        }
        catch (UnauthorizedAccessException)
        {
            // 同上
        }
    }

    /// <summary>
    /// 哈希截断展示（错误提示里够定位问题，又不至于刷屏）。
    /// </summary>
    /// <param name="hash">完整哈希。</param>
    /// <returns>前 8 位加省略号。</returns>
    private static string Short(string hash) => hash.Length <= 8 ? hash : hash[..8] + "…";

    /// <summary>
    /// 运行一个外部命令并等待退出（tar 解压用）；超时或非零退出抛异常。
    /// </summary>
    /// <param name="fileName">可执行文件名（在 PATH 中解析）。</param>
    /// <param name="arguments">参数。</param>
    /// <param name="timeoutMs">超时毫秒数。</param>
    private static void RunHidden(string fileName, string arguments, int timeoutMs)
    {
        using Process proc = new Process();
        proc.StartInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        proc.Start();
        if (!proc.WaitForExit(timeoutMs))
        {
            proc.Kill(entireProcessTree: true);
            throw new InvalidOperationException("解压更新包超时");
        }
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"解压更新包失败（exit {proc.ExitCode}）");
        }
    }

    /// <summary>
    /// 生成应用更新批处理：等待宿主进程退出 → robocopy 暂存目录覆盖安装目录 → 重启宿主。
    /// </summary>
    /// <remarks>
    /// <para>
    /// robocopy 退出码 0~7 都是成功（1=复制了文件），≥8 才是错误 —— 判断 <c>errorlevel 8</c>。
    /// 替换失败重试 10 次；彻底失败也把旧程序拉起来，不让用户停在"应用没了"的状态。
    /// 脚本最后清理 zip 与暂存目录。
    /// </para>
    /// <para>
    /// 脚本只含 ASCII：暂存目录、安装目录、zip 路径由调用方通过环境变量
    /// <c>ABOKIT_STAGE</c> / <c>ABOKIT_TARGET</c> / <c>ABOKIT_ZIP</c> 注入，避免中文路径
    /// 被 cmd 按 OEM 代码页误解码而装到乱码目录。
    /// </para>
    /// </remarks>
    /// <param name="processId">宿主进程 ID。</param>
    /// <returns>批处理脚本内容（纯 ASCII）。</returns>
    private static string BuildScript(int processId)
    {
        return
            "@echo off\r\n" +
            "setlocal\r\n" +
            ":wait\r\n" +
            "tasklist /FI \"PID eq " + processId + "\" 2>NUL | find \"" + processId + "\" >NUL\r\n" +
            "if %ERRORLEVEL%==1 goto replace\r\n" +
            "ping -n 2 127.0.0.1 >NUL\r\n" +
            "goto wait\r\n" +
            ":replace\r\n" +
            "set TRIES=0\r\n" +
            ":copy\r\n" +
            "robocopy \"%ABOKIT_STAGE%\" \"%ABOKIT_TARGET%\" /E /XF appsettings.json appsettings.*.json /NFL /NDL /NJH /NJS /NP >NUL 2>&1\r\n" +
            "if errorlevel 8 goto retry\r\n" +
            "goto done\r\n" +
            ":retry\r\n" +
            "set /a TRIES+=1\r\n" +
            "if %TRIES% GEQ 10 goto startold\r\n" +
            "ping -n 3 127.0.0.1 >NUL\r\n" +
            "goto copy\r\n" +
            ":startold\r\n" +
            "start \"\" \"%ABOKIT_TARGET%\\" + ExeName + "\"\r\n" +
            "exit /b 1\r\n" +
            ":done\r\n" +
            "start \"\" \"%ABOKIT_TARGET%\\" + ExeName + "\"\r\n" +
            "del \"%ABOKIT_ZIP%\" >NUL 2>&1\r\n" +
            "rd /s /q \"%ABOKIT_STAGE%\" >NUL 2>&1\r\n" +
            "exit /b 0\r\n";
    }

    /// <summary>
    /// 读取 exe 的文件版本号（与 -p:Version 注入的程序集版本一致），用于防旧包回装。
    /// </summary>
    /// <param name="path">exe 路径。</param>
    /// <returns>解析成功返回版本号，失败返回 null。</returns>
    private static Version? ReadFileVersion(string path)
    {
        try
        {
            string? text = FileVersionInfo.GetVersionInfo(path).FileVersion;
            return Version.TryParse(text, out Version? version) ? version : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
