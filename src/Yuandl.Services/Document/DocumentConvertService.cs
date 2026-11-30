// 【模块】src/Yuandl.Services/Document/DocumentConvertService.cs
// 【前端入口】经宿主桥接 NativeBridge.Document 暴露 —— 前端 hostApi.document.*（Yuandl.Web/src/api/host.ts）
// 【性质】业务服务层（Word/PDF/图片互转页的 Word→PDF 环节：LibreOffice headless 转 PDF，其余方向全在前端完成）
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Yuandl.Services.Document;

/// <summary>
/// Word/PDF/图片互转 —— 宿主侧只承担「Word 文档渲染成 PDF」这一段（其余方向由前端 pdf.js / pdf-lib / docx 完成）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么只有 Word→PDF</b>：PDF 渲染（pdf.js）、图片合成 PDF（pdf-lib）、图片生成 docx（docx）
/// 都能在前端可靠完成且零外部依赖；唯独 .docx 的**版面渲染**没有任何纯托管方案，
/// 必须交给 LibreOffice 的排版引擎，否则表格/分栏/页眉页脚会明显走形。
/// </para>
/// <para>
/// <b>隔离用户配置</b>：每次转换都传 <c>-env:UserInstallation=file:///&lt;临时目录&gt;</c>，
/// 避免与用户已打开的 LibreOffice 抢同一份用户配置（否则会「委托给已有实例并立即返回」，
/// 我们拿不到任何转换结果）。临时配置目录转换完即删。
/// </para>
/// <para>
/// <b>先拷再转</b>：源文件常被 Word 独占打开，直接转换会失败；同时 LibreOffice 会把 PDF 写在
/// 源文件旁边的同一个临时的输出目录里，转换成功后再搬到用户指定目录，失败不会污染原目录。
/// </para>
/// </remarks>
public static class DocumentConvertService
{
    /// <summary>
    /// 单次转换的等待上限（毫秒）—— LibreOffice 冷启动 3~8 秒，复杂文档再久一些。
    /// </summary>
    public const int ConvertTimeoutMs = 180_000;

    /// <summary>
    /// 探测版本号的等待上限（毫秒）—— <c>soffice --version</c> 首启也要初始化配置。
    /// </summary>
    private const int VersionTimeoutMs = 20_000;

    /// <summary>
    /// 引擎探测结果。
    /// </summary>
    /// <param name="Available">引擎是否可用。</param>
    /// <param name="Path">soffice 可执行文件完整路径（不可用时为空串）。</param>
    /// <param name="Version">版本号首行（可能为空）。</param>
    /// <param name="DownloadUrl">引擎缺失时给用户的官方下载页。</param>
    public sealed record EngineInfo(bool Available, string Path, string Version, string DownloadUrl);

    /// <summary>
    /// 支持转换的 Word 文档扩展名（LibreOffice 能直接吃的文字处理格式）。
    /// </summary>
    private static readonly string[] WordExtensions = [".doc", ".docx", ".rtf", ".odt", ".wps"];

    /// <summary>
    /// 官方下载页（引擎缺失时前端引导用）。
    /// </summary>
    private const string DownloadUrl = "https://zh-cn.libreoffice.org/download/libreoffice/";

    /// <summary>
    /// 引擎是否属于本页支持的 Word 文档（扩展名白名单）。
    /// </summary>
    /// <param name="path">文件路径。</param>
    /// <returns>支持为 <see langword="true"/>。</returns>
    public static bool IsSupportedWordFile(string path) =>
        WordExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 探测 LibreOffice 引擎（路径 + 版本号）。
    /// </summary>
    /// <returns>探测结果；缺失时 <c>Available = false</c> 且 <c>Path</c> 为空。</returns>
    public static EngineInfo Probe()
    {
        string? path = LibreOfficeLocator.Resolve();
        if (path is null)
        {
            return new EngineInfo(false, string.Empty, string.Empty, DownloadUrl);
        }

        return new EngineInfo(true, path, ReadVersion(path), DownloadUrl);
    }

    /// <summary>
    /// 把 Word 文档转换成 PDF（LibreOffice headless；输出文件名与源文件同名，重名自动加序号）。
    /// </summary>
    /// <param name="inputPath">源文档绝对路径（.doc/.docx/.rtf/.odt/.wps）。</param>
    /// <param name="outputDir">输出目录（空或不存在时用源文件所在目录）。</param>
    /// <param name="token">取消令牌（取消会杀掉 soffice 进程树并清理临时文件）。</param>
    /// <returns>生成的 PDF 绝对路径。</returns>
    /// <exception cref="InvalidOperationException">引擎缺失 / 源文件不存在 / 转换失败（消息含 soffice stderr 尾部）。</exception>
    /// <exception cref="OperationCanceledException">用户取消。</exception>
    public static async Task<string> WordToPdfAsync(string inputPath, string? outputDir, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
        {
            throw new InvalidOperationException($"源文件不存在：{inputPath}");
        }

        if (!IsSupportedWordFile(inputPath))
        {
            throw new InvalidOperationException($"不支持的文档类型：{Path.GetExtension(inputPath)}");
        }

        string executable = LibreOfficeLocator.Resolve()
            ?? throw new InvalidOperationException("未找到 LibreOffice（Word→PDF 需要它做版面渲染），请先安装或配置引擎路径。");

        string finalDir = string.IsNullOrWhiteSpace(outputDir) ? Path.GetDirectoryName(inputPath)! : outputDir;
        Directory.CreateDirectory(finalDir);

        string workRoot = Path.Combine(Path.GetTempPath(), "Yuandl.DevTools", "docConvert", Guid.NewGuid().ToString("N"));
        string inputDir = Path.Combine(workRoot, "in");
        string outputTempDir = Path.Combine(workRoot, "out");
        string profileDir = Path.Combine(workRoot, "profile");
        Directory.CreateDirectory(inputDir);
        Directory.CreateDirectory(outputTempDir);
        Directory.CreateDirectory(profileDir);

        try
        {
            // 先拷一份：源文件可能被 Word 独占，且避免 LibreOffice 往用户目录写中间产物
            string copiedName = Path.GetFileName(inputPath);
            string copiedPath = Path.Combine(inputDir, copiedName);
            await CopyAsync(inputPath, copiedPath, token).ConfigureAwait(false);

            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            // 参数逐个加（路径含空格/中文都不需要额外引号处理）
            foreach (string argument in BuildArguments(outputTempDir, profileDir, copiedPath))
            {
                startInfo.ArgumentList.Add(argument);
            }

            (int exitCode, string stderrTail) = await RunAsync(startInfo, token).ConfigureAwait(false);

            string expected = Path.Combine(
                outputTempDir,
                Path.GetFileNameWithoutExtension(copiedName) + ".pdf");

            if (!File.Exists(expected))
            {
                // 极端情况：soffice.com 提前返回（委托给同配置实例）→ 再等最多 15 秒落盘
                expected = await WaitForOutputAsync(outputTempDir, copiedName, token).ConfigureAwait(false);
            }

            if (expected.Length == 0 || !File.Exists(expected))
            {
                string detail = stderrTail.Length > 0 ? stderrTail : $"soffice 退出码 {exitCode}";
                throw new InvalidOperationException($"转换失败：{detail}");
            }

            string finalPath = BuildUniquePath(finalDir, Path.GetFileNameWithoutExtension(copiedName), ".pdf");
            File.Move(expected, finalPath, overwrite: false);
            return finalPath;
        }
        finally
        {
            TryDeleteDirectory(workRoot);
        }
    }

    /// <summary>
    /// 拼 LibreOffice 命令行参数（headless + 独立用户配置 + 指定输出目录）。
    /// </summary>
    /// <param name="outputDir">临时输出目录。</param>
    /// <param name="profileDir">临时用户配置目录。</param>
    /// <param name="inputPath">已拷贝的工作副本路径。</param>
    /// <returns>参数序列（顺序有意义：<c>-env:</c> 必须在最前）。</returns>
    private static IEnumerable<string> BuildArguments(string outputDir, string profileDir, string inputPath)
    {
        // UserInstallation 必须是 file URI（反斜杠转正斜杠并补 file:///）
        string profileUri = "file:///" + profileDir.Replace('\\', '/');

        yield return $"-env:UserInstallation={profileUri}";
        yield return "--headless";
        yield return "--invisible";
        yield return "--nodefault";
        yield return "--nologo";
        yield return "--nolockcheck";
        yield return "--norestore";
        yield return "--convert-to";
        yield return "pdf:writer_pdf_Export";
        yield return "--outdir";
        yield return outputDir;
        yield return inputPath;
    }

    /// <summary>
    /// 启动 soffice 并等待退出（带超时、取消，超时/取消杀整棵进程树）。
    /// </summary>
    /// <param name="startInfo">进程启动参数。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>退出码与 stderr 尾部（最多 800 字符）。</returns>
    private static async Task<(int ExitCode, string StderrTail)> RunAsync(ProcessStartInfo startInfo, CancellationToken token)
    {
        using var process = new Process { StartInfo = startInfo };
        var stderrTail = new StringBuilder();
        object gate = new();

        // stdout 与 stderr 合流：soffice.com 把「convert … -> …」打 stdout，错误打 stderr，
        // 失败时两者都可能是唯一线索
        void Append(string? line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }

            lock (gate)
            {
                stderrTail.AppendLine(line);
                if (stderrTail.Length > 4000)
                {
                    stderrTail.Remove(0, stderrTail.Length - 4000);
                }
            }
        }

        process.OutputDataReceived += (_, args) => Append(args.Data);
        process.ErrorDataReceived += (_, args) => Append(args.Data);

        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        using var timeout = new CancellationTokenSource(ConvertTimeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            process.WaitForExit();

            string tail;
            lock (gate)
            {
                tail = stderrTail.ToString().Trim();
            }

            return (process.ExitCode, tail.Length > 800 ? tail[^800..] : tail);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            if (token.IsCancellationRequested)
            {
                throw;
            }

            throw new InvalidOperationException("转换超时（LibreOffice 无响应），已终止进程。");
        }
    }

    /// <summary>
    /// 轮询等待输出 PDF 落盘（应对 soffice 提前返回的情形）。
    /// </summary>
    /// <param name="outputDir">输出目录。</param>
    /// <param name="sourceName">源文件名（用于推导 PDF 名）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>PDF 绝对路径；超时返回空串。</returns>
    private static async Task<string> WaitForOutputAsync(string outputDir, string sourceName, CancellationToken token)
    {
        string expected = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(sourceName) + ".pdf");
        for (int attempt = 0; attempt < 30; attempt += 1)
        {
            if (File.Exists(expected))
            {
                return expected;
            }

            await Task.Delay(500, token).ConfigureAwait(false);
        }

        return string.Empty;
    }

    /// <summary>
    /// 异步复制文件（占位判断 + 流式拷贝，避免大文档一次性进内存）。
    /// </summary>
    /// <param name="source">源文件。</param>
    /// <param name="destination">目标文件。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>任务。</returns>
    private static async Task CopyAsync(string source, string destination, CancellationToken token)
    {
        await using var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, useAsync: true);
        await using var to = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
        await from.CopyToAsync(to, token).ConfigureAwait(false);
    }

    /// <summary>
    /// 生成不覆盖的最终路径（同名自动加序号）。
    /// </summary>
    /// <param name="directory">目标目录。</param>
    /// <param name="stem">文件名（不含扩展名）。</param>
    /// <param name="extension">扩展名（含点）。</param>
    /// <returns>可写入的绝对路径。</returns>
    private static string BuildUniquePath(string directory, string stem, string extension)
    {
        string candidate = Path.Combine(directory, stem + extension);
        int index = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{stem} ({index++}){extension}");
        }

        return candidate;
    }

    /// <summary>
    /// 读取 soffice 版本号（失败返回空串，不影响可用性判断）。
    /// </summary>
    /// <param name="executable">soffice 路径。</param>
    /// <returns>版本首行；取不到为空串。</returns>
    private static string ReadVersion(string executable)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            startInfo.ArgumentList.Add("--version");

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return string.Empty;
            }

            string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
            if (!process.WaitForExit(VersionTimeoutMs))
            {
                TryKill(process);
            }

            foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (line.Contains("LibreOffice", StringComparison.OrdinalIgnoreCase))
                {
                    return line;
                }
            }

            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 结束进程树（尽力而为，异常忽略）。
    /// </summary>
    /// <param name="process">目标进程。</param>
    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // 进程刚好自己退出：忽略
        }
    }

    /// <summary>
    /// 递归删除临时目录（失败忽略 —— 临时目录残留不影响功能）。
    /// </summary>
    /// <param name="directory">目录路径。</param>
    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch
        {
            // LibreOffice 偶尔还持有文件句柄：留给系统清理临时目录
        }
    }
}
