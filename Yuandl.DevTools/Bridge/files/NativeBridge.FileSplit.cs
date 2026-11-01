// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.FileSplit.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 大文件切分 / 合并（FileSplit 页）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：要按字节区间随机访问几十 GB 的文件并逐块计算哈希。
/// WebView2 里只能"用户手选后整体读进内存"，大文件会直接 OOM。
/// </para>
/// <para>
/// <b>按什么切</b>：支持"按块大小"（如每 100 MB 一块）与"按份数均分"两种。
/// 切分严格按**字节**进行，不做任何编码假设 —— 文本按行切会破坏多字节字符，
/// 二进制切分必须保证合并后逐字节一致。
/// </para>
/// <para>
/// <b>合并怎么保证正确</b>：合并时按分片清单里的序号顺序拼接，边拼边算 SHA-256，
/// 与清单里记录的原始文件哈希比对。清单文件名固定为 <c>源文件名.splitinfo.json</c>，
/// 与分片放在同一目录。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 切分服务（无状态）
    /// </summary>
    private static readonly FileSplitService FileSplitServiceInstance = new();

    /// <summary>
    /// 探测文件信息（大小、可切分份数预估）。
    /// </summary>
    /// <param name="path">源文件绝对路径</param>
    /// <returns>成功时为含文件大小、可切分份数预估的 JSON；读取失败时为 <c>ok=false</c> 的错误 JSON（错误码 <c>ProbeFailed</c>）。</returns>
    public string FileSplitProbe(string path)
    {
        try
        {
            FileSplitService.ProbeResult outcome = FileSplitServiceInstance.Probe(path ?? "");
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ProbeFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 切分文件。
    /// </summary>
    /// <param name="path">源文件绝对路径</param>
    /// <param name="mode">切分模式：<c>size</c>（按块大小）或 <c>count</c>（按份数均分）</param>
    /// <param name="value">size 模式为每块 MB；count 模式为份数</param>
    /// <param name="outDir">输出目录；空串则与源文件同目录</param>
    /// <param name="computeHash">是否计算并记录 SHA-256（合并校验用，大文件较慢）</param>
    /// <returns>成功时为分片清单 JSON；失败时 <c>ok=false</c>，携带服务层词条键与参数（错误码 <c>SplitFailed</c>）。</returns>
    public async Task<string> FileSplitStart(string path, string mode, string value, string outDir, string computeHash)
    {
        _ = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double numeric);
        try
        {
            FileSplitService.SplitResult outcome = await FileSplitServiceInstance
                .SplitAsync(path ?? "", mode ?? "size", numeric, outDir ?? "", ParseBool(computeHash))
                .ConfigureAwait(false);

            if (outcome.Failure is not null)
            {
                // 服务层只给词条键与参数，宿主不再拼界面文案
                return BridgeResult.FailJson(
                    "SplitFailed",
                    outcome.Failure.Detail ?? string.Empty,
                    outcome.Failure.MessageKey,
                    outcome.Failure.MessageParams);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("SplitFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 合并分片。
    /// </summary>
    /// <param name="firstPartPath">任一已存在的分片路径（据此定位同目录下的清单与全部分片）</param>
    /// <param name="outputPath">合并后的输出路径；空串则以清单记录的原始文件名落到同目录</param>
    /// <returns>成功时为合并结果 JSON（含输出路径与哈希校验结论）；失败时 <c>ok=false</c> 并带词条键（错误码 <c>MergeFailed</c>）。</returns>
    public async Task<string> FileSplitMerge(string firstPartPath, string outputPath)
    {
        try
        {
            FileSplitService.MergeResult outcome = await FileSplitServiceInstance
                .MergeAsync(firstPartPath ?? "", outputPath ?? "")
                .ConfigureAwait(false);

            if (outcome.Failure is not null)
            {
                // 服务层只给词条键与参数，宿主不再拼界面文案
                return BridgeResult.FailJson(
                    "MergeFailed",
                    outcome.Failure.Detail ?? string.Empty,
                    outcome.Failure.MessageKey,
                    outcome.Failure.MessageParams);
            }
            return BridgeResult.OkJson(outcome);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("MergeFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }

    /// <summary>
    /// 读取清单，列出可合并的分片组（供页面展示"待合成分片"）。
    /// </summary>
    /// <param name="directory">要扫描的目录</param>
    /// <returns>形如 <c>{ groups: [...] }</c> 的 JSON，每项为一组待合并分片；扫描异常时为 <c>ok=false</c>（错误码 <c>ListFailed</c>）。</returns>
    public string FileSplitList(string directory)
    {
        try
        {
            return BridgeResult.OkJson(new { groups = FileSplitServiceInstance.ListGroups(directory ?? "") });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("ListFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    }
}
