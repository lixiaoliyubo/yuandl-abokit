// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.FileLock.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 文件占用解锁（#38，基于 Restart Manager）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 查询占用文件的进程列表。
    /// </summary>
    /// <param name="requestJson"><c>{ "filePath": "D:\\a.log" }</c></param>
    /// <returns>返回占用者列表（进程名 / PID / 是否可结束）；路径为空或非法回 <c>InvalidPath</c>，查询异常回 <c>FileLockFindFailed</c>。</returns>
    public async Task<string> FileLockFind(string requestJson)
    {
        try
        {
            FileLockKillRequestLike request = BridgeJson.Deserialize<FileLockKillRequestLike>(requestJson ?? string.Empty)
                ?? throw new ArgumentException("requestJson is required");

            if (string.IsNullOrWhiteSpace(request.FilePath))
            {
                return BridgeResult.FailJson("InvalidPath", string.Empty);
            }

            // 归一化校验：非法路径（坏字符/全空设备名等）直接拒绝
            try
            {
                _ = Path.GetFullPath(request.FilePath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return BridgeResult.FailJson("InvalidPath", ex.Message);
            }

            FileLockQueryResult result = await Task.Run(() => FileLockService.FindLockers(request.FilePath));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("FileLockFindFailed", ex.Message);
        }
    }

    /// <summary>
    /// 结束占用进程（提权场景由前端确认后调用）。
    /// </summary>
    /// <param name="requestJson"><c>{ "filePath": "...", "pids": [123, 456] }</c></param>
    /// <returns>返回逐个 PID 的结束结果；PID 列表为空或含非正值回 <c>InvalidParams</c>，执行异常回 <c>FileLockKillFailed</c>。</returns>
    public async Task<string> FileLockKill(string requestJson)
    {
        try
        {
            FileLockKillRequest request = BridgeJson.Deserialize<FileLockKillRequest>(requestJson ?? string.Empty)
                ?? throw new ArgumentException("requestJson is required");

            if (request.Pids.Length == 0 || request.Pids.Any(static pid => pid <= 0))
            {
                return BridgeResult.FailJson("InvalidParams", string.Empty);
            }

            FileLockKillResult result = await Task.Run(() => FileLockService.KillLockers(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("FileLockKillFailed", ex.Message);
        }
    }
}

/// <summary>
/// 查询入参（与 <see cref="FileLockKillRequest"/> 区分开，只带路径）。
/// </summary>
/// <param name="FilePath">文件绝对路径。</param>
public sealed record FileLockKillRequestLike(string FilePath);
