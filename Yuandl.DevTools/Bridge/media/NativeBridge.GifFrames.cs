// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.GifFrames.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Bridge;
using Yuandl.Services.Media;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— GIF 拆帧 / 合成（#43）。
/// </summary>
/// <remarks>
/// 与录制（`GifBegin` / `gif.state` / `gif.done`）无关：这里是**离线**处理，
/// 一次调用同步返回结果，产物直接落盘。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 读取 GIF 基本信息（总帧数 / 尺寸 / 时长）。
    /// </summary>
    /// <param name="path">GIF 绝对路径。</param>
    /// <returns><see cref="GifInfoResult"/> 的 JSON。</returns>
    public async Task<string> GifFramesInspect(string path)
    {
        try
        {
            GifInfoResult result = await Task.Run(() => GifFramesService.Inspect(path ?? string.Empty));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("GifFramesInspectFailed", ex);
        }
    }

    /// <summary>
    /// 把 GIF 的指定帧区间导出为 PNG。
    /// </summary>
    /// <param name="requestJson"><see cref="GifSplitRequest"/> 的 JSON。</param>
    /// <returns><see cref="GifSplitResult"/> 的 JSON。</returns>
    public async Task<string> GifFramesSplit(string requestJson)
    {
        try
        {
            GifSplitRequest request = BridgeJson.Deserialize<GifSplitRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.gifFrames.errors.inputMissing");

            GifSplitResult result = await Task.Run(() => GifFramesService.Split(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("GifFramesSplitFailed", ex);
        }
    }

    /// <summary>
    /// 把多张图片合成为 GIF。
    /// </summary>
    /// <param name="requestJson"><see cref="GifComposeRequest"/> 的 JSON。</param>
    /// <returns><see cref="GifComposeResult"/> 的 JSON。</returns>
    public async Task<string> GifFramesCompose(string requestJson)
    {
        try
        {
            GifComposeRequest request = BridgeJson.Deserialize<GifComposeRequest>(requestJson ?? string.Empty)
                ?? throw new HostMessageException("pages.gifFrames.errors.noInput");

            GifComposeResult result = await Task.Run(() => GifFramesService.Compose(request));
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("GifFramesComposeFailed", ex);
        }
    }
}
