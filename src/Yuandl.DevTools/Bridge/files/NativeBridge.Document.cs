// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.Document.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.document.*
// 【调用链】页面 .vue → hostApi.document.* → invokeDomain → 本文件方法 → Yuandl.Services.Document.DocumentConvertService
using Yuandl.Common.Bridge;
using Yuandl.Services.Document;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— Word/PDF/图片互转的宿主侧能力（只承担 Word→PDF 渲染，其余方向在前端完成）。
/// </summary>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 探测 LibreOffice 引擎（Word→PDF 的渲染引擎）。
    /// </summary>
    /// <returns>JSON 文本 <c>{ available, path, version, downloadUrl }</c>。</returns>
    public string DocumentProbe()
    {
        try
        {
            return BridgeResult.OkJson(DocumentConvertService.Probe());
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJson("DocumentProbeFailed", ex.Message);
        }
    }

    /// <summary>
    /// 把 Word 文档转换成 PDF（LibreOffice headless；一次一个文件，前端按任务队列串行调用）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>交互形态：直接 await</b>：单文件转换通常 2~10 秒（冷启动更久），
    /// 与视频解析一致走「同步等待 + 停止按钮取消」，不引入进度消息通道。
    /// </para>
    /// <para>
    /// 输出目录缺省为源文件所在目录；同名 PDF 已存在时自动加序号，不覆盖。
    /// </para>
    /// </remarks>
    /// <param name="optionsJson"><c>{ inputPath, outputDir? }</c></param>
    /// <returns>JSON 文本：成功 <c>{ outputPath }</c>；取消 <c>{ canceled: true }</c>。</returns>
    public async Task<string> DocumentWordToPdf(string optionsJson)
    {
        try
        {
            var options = BridgeJson.Deserialize<DocumentWordToPdfOptions>(optionsJson ?? string.Empty)
                ?? throw new ArgumentException("optionsJson is required");
            if (string.IsNullOrWhiteSpace(options.InputPath))
            {
                throw new ArgumentException("inputPath is required");
            }

            CancellationToken token = CancelableJobs.Begin("doc-word-pdf");
            try
            {
                string outputPath = await DocumentConvertService
                    .WordToPdfAsync(options.InputPath, options.OutputDir, token)
                    .ConfigureAwait(false);
                return BridgeResult.OkJson(new { outputPath });
            }
            catch (OperationCanceledException)
            {
                // 用户取消：与视频解析同一约定，返回 canceled=true 而非错误
                return BridgeResult.OkJson(new { canceled = true });
            }
            finally
            {
                CancelableJobs.Complete("doc-word-pdf");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BridgeResult.FailJson("DocumentWordToPdfFailed", ex.Message);
        }
    }

    /// <summary>
    /// 停止当前 Word→PDF 转换（杀掉 soffice 进程树，清理临时配置目录）。
    /// </summary>
    /// <remarks>
    /// 幂等：没有任务在跑时也返回成功。
    /// </remarks>
    /// <returns>JSON 文本 <c>{ cancelled }</c>：<c>false</c> 表示当时没有转换在跑。</returns>
    public string DocumentWordToPdfStop()
    {
        bool cancelled = CancelableJobs.Cancel("doc-word-pdf");
        return BridgeResult.OkJson(new { cancelled });
    }
}

/// <summary>
/// Word→PDF 入参。
/// </summary>
/// <param name="InputPath">源文档绝对路径（.doc/.docx/.rtf/.odt/.wps）。</param>
/// <param name="OutputDir">输出目录（空 = 源文件所在目录）。</param>
public sealed record DocumentWordToPdfOptions(string InputPath, string? OutputDir);
