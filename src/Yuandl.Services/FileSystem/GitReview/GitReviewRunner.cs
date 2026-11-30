// 【模块】src/Yuandl.Services/FileSystem/GitReview/GitReviewRunner.cs
// 【前端入口】经宿主桥接 NativeBridge.GitReview 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Diagnostics;
using System.Text;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// git 进程执行结果：退出码 + stdout 原始字节 + stderr 文本。
/// </summary>
/// <param name="ExitCode">退出码。</param>
/// <param name="StdOut">stdout 原始字节（解码由调用方按需做）。</param>
/// <param name="StdErr">stderr 文本。</param>
public sealed record GitReviewResult(int ExitCode, byte[] StdOut, string StdErr);

/// <summary>
/// git 进程唯一出口（移植自 GitDiffReviewer GitRunner）。所有 git 调用都走这里：
/// 只允许 <see cref="ProcessStartInfo.ArgumentList"/>（禁止拼接命令行）、
/// 拿原始字节（解码在调用方按字段做）、stdout 有上限（避免大仓库撑爆内存）。
/// </summary>
/// <param name="repoRoot">仓库根目录，作为每条 git 命令的工作目录。</param>
public sealed class GitReviewRunner(string repoRoot)
{
    private static readonly string[] Prefix =
    [
        "--no-pager", "-c", "core.quotepath=false",
    ];

    /// <summary>
    /// 执行一条 git 命令。
    /// </summary>
    /// <param name="args">参数列表（不含 git 本体与前缀）。</param>
    /// <param name="timeoutMs">超时毫秒数。</param>
    /// <param name="maxBytes">stdout 上限（字节）。</param>
    /// <param name="ct">取消令牌；触发后终止 git 进程并抛 <see cref="GitReviewException"/>。</param>
    /// <returns>退出码 + stdout 原始字节（最多 <paramref name="maxBytes"/>）+ stderr 文本。</returns>
    /// <exception cref="GitReviewException">git 不存在、超时或被取消时抛出。</exception>
    public async Task<GitReviewResult> RunAsync(
        IReadOnlyList<string> args,
        int timeoutMs = 30_000,
        int maxBytes = 32 << 20,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            // 不设置 StandardOutputEncoding：要拿原始字节
        };
        foreach (string a in Prefix)
        {
            psi.ArgumentList.Add(a);
        }
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["GIT_PAGER"] = "cat";
        psi.Environment["LC_ALL"] = "C.UTF-8";

        Process p;
        try
        {
            p = Process.Start(psi)
                ?? throw new GitReviewException("GitNotFound", "git executable not found");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new GitReviewException("GitNotFound", "git executable not found");
        }

        using (p)
        {
            using var ms = new MemoryStream();
            Task readTask = ReadLimitedAsync(p.StandardOutput.BaseStream, ms, maxBytes, ct);
            Task<string> errTask = p.StandardError.ReadToEndAsync(ct);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            try
            {
                await Task.WhenAll(readTask, errTask).WaitAsync(cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { p.Kill(entireProcessTree: true); } catch { /* 超时强杀失败时随进程退出回收 */ }
                throw new GitReviewException("GitTimeout", $"git timed out after {timeoutMs}ms");
            }

            await p.WaitForExitAsync(ct);
            return new GitReviewResult(p.ExitCode, ms.ToArray(), await errTask);
        }
    }

    /// <summary>
    /// 带上限读取：超过 maxBytes 就截断，不把整个 stdout 无上限地读进内存。
    /// </summary>
    /// <param name="src">源流（git 的 stdout）。</param>
    /// <param name="dst">目标缓冲，写入到上限为止。</param>
    /// <param name="maxBytes">允许写入的最大字节数。</param>
    /// <param name="ct">取消令牌。</param>
    private static async Task ReadLimitedAsync(Stream src, MemoryStream dst, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[81920];
        int total = 0;
        int read;
        while ((read = await src.ReadAsync(buffer, ct)) > 0)
        {
            if (total + read > maxBytes)
            {
                int remain = maxBytes - total;
                if (remain > 0)
                {
                    dst.Write(buffer.AsSpan(0, remain));
                }
                return;
            }
            dst.Write(buffer.AsSpan(0, read));
            total += read;
        }
    }
}
