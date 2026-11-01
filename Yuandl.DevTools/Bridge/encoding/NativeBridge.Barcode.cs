// 【宿主桥接】Yuandl.DevTools/Bridge/encoding/NativeBridge.Barcode.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using Yuandl.Services.Barcode;
using Yuandl.Services.Desktop.Barcode;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 二维码 / 条形码的**图片仓库与另存**（§6.54）。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>生成 / 识别 / 格式清单已全前端化</b>（bwip-js 出图 + zxing-wasm 识别，
/// 见前端 <c>api/web/barcode.ts</c>），本类原有的 <c>BarcodeGenerate</c> /
/// <c>BarcodeDecode</c> / <c>BarcodeFormats</c> 与 ZXing 引用已随之下线。
/// 留在宿主的只剩<b>文件 IO</b>：图片仓库（历史行 <c>BarCode_Info.ImgSource</c>
/// 关联的本机文件）与「另存为」的 WPF 编码器。
/// </para>
/// <para>
/// 🔴 <b>持久化</b>：本类只负责"图 → 本地文件 → 相对路径"，入库仍走通用表桥接
/// （<c>data.insertBarCode</c>）。PNG 的 Base64 不能直接写进 <c>varchar(255)</c> 的
/// <c>ImgSource</c> 列 —— 在 <c>STRICT_TRANS_TABLES</c> 下 100% 抛 1406，又会被全局异常处理器
/// <c>e.Handled = true</c> 静默吞掉。处置见 <see cref="BarcodeImageStore"/>。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 把生成/识别出的图落进本地图片仓库，返回**入库用的相对路径**。
    /// </summary>
    /// <param name="imageBase64">PNG 的 Base64。</param>
    /// <returns>桥接 JSON：成功含 <c>path</c>（入库相对路径）；Base64 为空时为失败结构。</returns>
    /// <remarks>
    /// 需要两处都写：<c>BarCode_Info.ImgSource</c> 列存这个相对路径（<c>BarCode\xxx.png</c>），
    /// 历史行的缩略图再由 <see cref="BarcodeReadImage"/> 按路径读回。
    /// </remarks>
    public Task<string> BarcodeStoreImage(string imageBase64)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyImage", string.Empty, "pages.host.errors.EmptyImage"));
        }

        return RunJob(() => BridgeResult.OkJson(new { path = BarcodeImageStore.Save(imageBase64) }));
    }

    /// <summary>
    /// 按入库的相对路径读回 PNG 的 Base64（历史行缩略图用）。
    /// </summary>
    /// <param name="storedPath">入库值（<c>BarCode\xxx.png</c>）。</param>
    /// <returns>桥接 JSON：含 <c>base64</c> 与 <c>found</c>；文件缺失时 <c>base64</c> 为空串、<c>found</c> 为 <c>false</c>。</returns>
    /// <remarks>
    /// 文件不存在**不是**错误：库里是共享的，别台机器写的行在本机就没有文件。
    /// 此时回 <c>ok:true</c> + 空 Base64，由前端回退到"按参数重新生成缩略图"。
    /// </remarks>
    public Task<string> BarcodeReadImage(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.qrCode.err.imagePathRequired"));
        }

        return RunJob(() =>
        {
            string base64 = BarcodeImageStore.ReadBase64(storedPath);
            return BridgeResult.OkJson(new { base64, found = base64.Length > 0 });
        });
    }

    /// <summary>
    /// 删除本地图片仓库里的一张图（历史行被删时顺手清理）。
    /// </summary>
    /// <param name="storedPath">入库值（<c>BarCode\xxx.png</c>）。</param>
    /// <returns>桥接 JSON：<c>removed</c> 表示是否真的删掉了文件；路径为空时直接返回 <c>false</c>。</returns>
    public Task<string> BarcodeDeleteImage(string storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return Task.FromResult(BridgeResult.OkJson(new { removed = false }));
        }

        return RunJob(() => BridgeResult.OkJson(new { removed = BarcodeImageStore.Delete(storedPath) }));
    }

    /// <summary>
    /// 把 Base64 图另存到用户选定的路径。
    /// </summary>
    /// <param name="imageBase64">PNG 的 Base64。</param>
    /// <param name="filePath">目标路径（来自 <c>file.PickSave</c>）。</param>
    /// <returns>桥接 JSON：成功含绝对路径 <c>path</c>；Base64 或路径为空时为失败结构。</returns>
    /// <remarks>
    /// 🔴 <b>编码器怪癖</b>：只有 <c>.png</c> 落成 PNG，其余扩展名（含对话框默认的
    /// <c>.bmp</c>）都会落成 <b>JPEG</b> 字节。保持既有行为而非修正 —— 详见
    /// <see cref="BarcodeWpfCodec.SaveImageToFile"/> 的备注。
    /// </remarks>
    public Task<string> BarcodeSaveToFile(string imageBase64, string filePath)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
        {
            return Task.FromResult(BridgeResult.FailJson("EmptyImage", string.Empty, "pages.host.errors.EmptyImage"));
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPath", string.Empty, "pages.qrCode.err.savePathRequired"));
        }

        return RunJob(() =>
        {
            BarcodeWpfCodec.SaveImageToFile(BarcodeWpfCodec.Base64ToBitmapSource(imageBase64), filePath);
            return BridgeResult.OkJson(new { path = Path.GetFullPath(filePath) });
        });
    }

    // 内部辅助

    /// <summary>
    /// 在线程池上执行文件 IO 作业，并把意外异常收敛成统一失败结果。
    /// </summary>
    /// <param name="job">作业（内部已把可预期的失败表达成 <c>ok:false</c>）。</param>
    /// <returns>作业产出的桥接 JSON；作业抛异常时返回统一的 <c>BarcodeError</c> 失败结构。</returns>
    /// <remarks>
    /// 这里只兜"意外"（磁盘满的 <c>IOException</c>、损坏图片的 <c>ArgumentException</c> 等）：
    /// 跨 COM 边界抛异常会被包成无法辨识的 HRESULT，前端拿不到可读原因。
    /// </remarks>
    private static Task<string> RunJob(Func<string> job) => Task.Run(() =>
    {
        try
        {
            return job();
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("BarcodeError", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
        }
    });
}
