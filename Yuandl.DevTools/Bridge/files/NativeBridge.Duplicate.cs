// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.Duplicate.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Runtime.InteropServices;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 重复文件扫描（DuplicateFiles 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：需要递归遍历真实目录并读文件内容算哈希。WebView2 的
/// 文件能力只有"用户手选几个文件"，做不了目录扫描。
/// </para>
/// <para>
/// <b>为什么同步等</b>：扫描 10 万文件量级在 SSD 上通常 3–10 秒，有明确上界
/// （<see cref="DuplicateFileService"/> 内部条目上限 50 万）。前端用 loading 态兜住，
/// 不让用户连点。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 重复文件扫描服务（无状态）
    /// </summary>
    private static readonly DuplicateFileService DuplicateFileServiceInstance = new();

    /// <summary>
    /// 扫描一个目录下的重复文件。
    /// </summary>
    /// <param name="path">根目录绝对路径</param>
    /// <param name="minSize">最小文件字节数（默认 1024）</param>
    /// <param name="includeEmpty">是否把 0 字节文件也算重复（"1" 为是）</param>
    /// <param name="skipSystemDirs">是否跳过 Windows / node_modules 等目录（"1" 为是）</param>
    /// <param name="maxGroups">最多返回多少组，钳制在 10–5000</param>
    /// <returns>JSON 文本：成功为扫描结果（分组、统计、是否被取消）；失败为错误码 + 词条键。</returns>
    public async Task<string> DuplicateScan(string path, string minSize, string includeEmpty, string skipSystemDirs, string maxGroups)
    {
        _ = long.TryParse(minSize, out long min);
        _ = int.TryParse(maxGroups, out int groups);
        // 同一域同时只允许一个扫描：新扫描自动取消旧的（用户快速改参数重扫的场景）
        CancellationToken token = CancelableJobs.Begin("duplicate-scan");
        try
        {
            DuplicateFileService.DuplicateOutcome outcome = await DuplicateFileServiceInstance
                .ScanAsync(path ?? "", min, IsTrue(includeEmpty), IsTrue(skipSystemDirs), groups, progress =>
                {
                    // 扫描跑在后台线程，_eventHub.Publish 内部已做 UI 线程封送
                    _eventHub.Publish(HostMessageNames.DuplicateScanProgress, new
                    {
                        phase = progress.Phase,
                        currentDir = progress.CurrentDir,
                        scannedFiles = progress.ScannedFiles,
                        duplicateFiles = progress.DuplicateFiles,
                        percent = progress.Percent,
                        elapsedMs = progress.ElapsedMs,
                    });
                }, token)
                .ConfigureAwait(false);

            if (outcome.Failure is not null)
            {
                // 服务层只给词条键与参数，宿主不再拼中文文案
                return BridgeResult.FailJson(
                    "ScanFailed",
                    outcome.Failure.Detail ?? string.Empty,
                    outcome.Failure.MessageKey,
                    outcome.Failure.MessageParams);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ScanFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
        finally
        {
            CancelableJobs.Complete("duplicate-scan");
        }
    }

    /// <summary>
    /// 停止当前正在进行的重复文件扫描（前端「停止」按钮）。
    /// </summary>
    /// <remarks>
    /// 幂等：没有任务在跑时也返回成功。取消后服务层返回
    /// <c>canceled=true</c> 的部分结果，已扫到的分组保留。
    /// </remarks>
    /// <returns>JSON 文本 <c>{ cancelled }</c>：<c>false</c> 表示当时没有扫描在跑。</returns>
    public string DuplicateScanStop()
    {
        bool cancelled = CancelableJobs.Cancel("duplicate-scan");
        return BridgeResult.OkJson(new { cancelled });
    }

    /// <summary>
    /// 把指定路径的文件移入<b>回收站</b>（重复文件清理用）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 走回收站而不是 <see cref="File.Delete"/>：去重扫描的结果依赖哈希，但用户在
    /// 界面上是"看着文件名点删除"。误删一个其实不想删的文件必须能捞回来，
    /// 这是这类工具唯一能被接受的行为。
    /// </para>
    /// <para>
    /// 用 <c>SHFileOperationW</c> + <c>FOF_ALLOWUNDO</c> 而不是 <c>IFileOperation</c>：
    /// 后者要 COM 初始化与类型转换，前者一个结构体就够，且对本用途（一批独立文件）
    /// 行为一致。注意 <c>pFrom</c> 必须是**双 null 结尾**的路径列表，
    /// 这是这个 API 最经典的坑。
    /// </para>
    /// </remarks>
    /// <param name="pathsJson">JSON 字符串数组，如 <c>["D:\\a.txt","D:\\b.txt"]</c></param>
    /// <returns>JSON 文本：<c>{ removed, failed, removedCount, failedCount }</c>；空清单或异常时为失败回复。</returns>
    public string DuplicateRecycle(string pathsJson)
    {
        try
        {
            List<string>? paths = BridgeJson.Deserialize<List<string>>(pathsJson);
            if (paths is null || paths.Count == 0)
            {
                return BridgeResult.FailJson("NothingToDo", string.Empty, "pages.host.errors.NothingToDo");
            }

            var removed = new List<string>();
            var failed = new List<object>();

            foreach (string path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }
                if (!File.Exists(path))
                {
                    failed.Add(new { path, message = "The file does not exist" });
                    continue;
                }
                string? error = TryRecycle(path);
                if (error is null)
                {
                    removed.Add(path);
                }
                else
                {
                    failed.Add(new { path, message = error });
                }
            }

            return BridgeResult.OkJson(new
            {
                removed,
                failed,
                removedCount = removed.Count,
                failedCount = failed.Count,
            });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("DeleteFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 把单个文件送进回收站；成功返回 null，失败返回原因。
    /// </summary>
    /// <param name="path">要删除的文件绝对路径。</param>
    /// <returns>成功返回 <c>null</c>；失败返回英文原因（含 Win32 错误码或异常消息）。</returns>
    private static string? TryRecycle(string path)
    {
        // pFrom 是以 \0 分隔、以两个 \0 结尾的路径列表
        string from = path + '\0' + '\0';
        var op = new ShFileOpStruct
        {
            hwnd = IntPtr.Zero,
            wFunc = FO_DELETE,
            pFrom = from,
            pTo = null,
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };

        try
        {
            int result = SHFileOperation(ref op);
            if (result != 0)
            {
                return $"Failed to move to recycle bin (0x{result:X})";
            }
            if (op.fAnyOperationsAborted)
            {
                return "The operation was aborted";
            }
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    /// <summary>
    /// <c>SHFileOperationW</c> 的入参结构体（字段布局须与 Win32 定义严格一致）。
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    /// <summary>
    /// 调用 Shell 文件操作 API（此处只用于「删除到回收站」）。
    /// </summary>
    /// <param name="fileOp">操作参数，<c>pFrom</c> 须为双 null 结尾的路径列表。</param>
    /// <returns>0 表示成功；非 0 为 Win32 错误码。</returns>
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);
}
