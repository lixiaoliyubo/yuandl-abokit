// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.FileTime.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— 文件时间戳批量修改（#46）。
/// </summary>
/// <remarks>
/// 枚举 + 写入可能涉及上千个文件（机械盘上尤其慢），因此整体放
/// <see cref="Task.Run(Action)"/> 里，不占桥接调用线程。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 预览或写入文件时间戳。
    /// </summary>
    /// <param name="requestJson"><see cref="FileTimeRequest"/> 的 JSON；<c>dryRun=true</c> 只读不写。</param>
    /// <returns>处理结果的 JSON。</returns>
    public async Task<string> FileTimeApply(string requestJson)
    {
        try
        {
            FileTimeRequest? request = BridgeJson.Deserialize<FileTimeRequest>(requestJson ?? string.Empty);
            if (request is null)
            {
                return BridgeResult.FailJson("InvalidParams", "requestJson is required");
            }

            FileTimeResult result = await Task.Run(() => FileTimeService.Execute(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("FileTimeApplyFailed", ex);
        }
    }
}
