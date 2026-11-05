// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.HexFile.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 十六进制查看器（§2.10）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>只读</b>：本页只做查看 / 搜索 / 对比，不写文件 —— 写十六进制是另一套
/// 风险等级（损坏原文件），方案未授权。
/// </para>
/// <para>
/// 🔴 <b>分块</b>：单次读取上限 1 MB（方案要求），字节 Base64 过桥；
/// 虚拟滚动的取数窗口与缓存策略在前端。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 十六进制查看服务（无状态）。
    /// </summary>
    private static readonly HexFileService HexFileServiceInstance = new();

    /// <summary>
    /// 探测文件（大小 / 存在性）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <returns>成功为 <c>{ path, size }</c> 的 JSON；文件不存在或探测失败为失败 JSON。</returns>
    public Task<string> HexFileOpen(string path) => Task.Run(() => HexFileOpenCore(path));

    /// <summary>
    /// <see cref="HexFileOpen"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <returns>探测结果的桥接 JSON。</returns>
    private Task<string> HexFileOpenCore(string path)
    {
        try
        {
            HexFileInfo info = HexFileServiceInstance.Probe(path ?? string.Empty);
            return Task.FromResult(BridgeResult.OkJson(new { path = info.Path, size = info.Size }));
        }
        catch (FileNotFoundException)
        {
            return Task.FromResult(BridgeResult.FailJson("NotFound", path ?? string.Empty, "pages.host.detail.fileNotExist", new { path }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("HexOpenFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 按偏移读一段字节（Base64；单次 ≤ 1 MB）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="offset">起始偏移（十进制字符串）。</param>
    /// <param name="length">长度（十进制字符串）。</param>
    /// <returns>成功为 <c>{ offset, base64, length }</c> 的 JSON；参数非法或读取失败为失败 JSON。</returns>
    public Task<string> HexFileRead(string path, string offset, string length) =>
        Task.Run(() => HexFileReadCore(path, offset, length));

    /// <summary>
    /// <see cref="HexFileRead"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="offset">起始偏移（十进制字符串）。</param>
    /// <param name="length">长度（十进制字符串）。</param>
    /// <returns>读取结果的桥接 JSON。</returns>
    private Task<string> HexFileReadCore(string path, string offset, string length)
    {
        try
        {
            if (!long.TryParse(offset, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long offsetValue)
                || !int.TryParse(length, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int lengthValue))
            {
                return Task.FromResult(BridgeResult.FailJson("InvalidOffset", $"{offset}/{length}", "pages.host.detail.failed", new { detail = $"{offset}/{length}" }));
            }

            HexChunk chunk = HexFileServiceInstance.ReadChunk(path ?? string.Empty, offsetValue, lengthValue);
            return Task.FromResult(BridgeResult.OkJson(new
            {
                offset = chunk.Offset,
                base64 = chunk.Base64,
                length = chunk.Length,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("HexReadFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 搜索字节序列（支持 <c>??</c> 通配；单次最多 500 命中）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="patternHex">模式串，如 <c>50 4B ?? ??</c>。</param>
    /// <param name="fromOffset">起始偏移（十进制字符串，续扫用）。</param>
    /// <returns>成功为 <c>{ offsets, truncated, scanned }</c> 的 JSON；模式串非法或搜索失败为失败 JSON。</returns>
    public Task<string> HexFileSearch(string path, string patternHex, string fromOffset) =>
        Task.Run(() => HexFileSearchCore(path, patternHex, fromOffset));

    /// <summary>
    /// <see cref="HexFileSearch"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="patternHex">模式串。</param>
    /// <param name="fromOffset">起始偏移（十进制字符串）。</param>
    /// <returns>搜索结果（命中偏移表）的桥接 JSON。</returns>
    /// <remarks>
    /// 🔴 全文件字节搜索是纯 CPU + 顺序读，大文件能跑到秒级 —— 必须在池线程里跑，
    /// 否则搜索期间整个界面（含切页面）都是卡死的。
    /// </remarks>
    private Task<string> HexFileSearchCore(string path, string patternHex, string fromOffset)
    {
        try
        {
            _ = long.TryParse(fromOffset, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long offsetValue);
            HexSearchResult result = HexFileServiceInstance.Search(path ?? string.Empty, patternHex ?? string.Empty, offsetValue);
            return Task.FromResult(BridgeResult.OkJson(new
            {
                offsets = result.Offsets,
                truncated = result.Truncated,
                scanned = result.Scanned,
            }));
        }
        catch (FormatException ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPattern", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("HexSearchFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }
}
