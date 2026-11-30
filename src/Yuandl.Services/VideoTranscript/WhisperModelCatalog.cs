// 【模块】src/Yuandl.Services/VideoTranscript/WhisperModelCatalog.cs
// 【性质】业务服务层（宿主 VideoTranscript 页的 Whisper 模型目录与下载器，无前端直连）
using System.Net.Http;
using System.Text.Json;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.VideoTranscript;

/// <summary>
/// Whisper ggml 模型目录：静态清单 + 本地落盘探测 + 带进度/断点续传的下载器。
/// </summary>
/// <remarks>
/// <para>
/// <b>模型放哪</b>：<c>%LOCALAPPDATA%\Yuandl.DevTools\WhisperModels\</c>，与条码缓存、
/// WebView2 用户数据同级（见 Yuandl.Services.Barcode.BarcodeImageStore 的 BaseDir 约定）。
/// </para>
/// <para>
/// <b>下载源</b>：默认 <c>hf-mirror.com</c>（HuggingFace 的国内镜像，直连可用、支持 Range 断点续传）；
/// 模型文件是 whisper.cpp 官方仓库的 ggml 单文件，不做任何二次分发。
/// </para>
/// <para>
/// <b>断点续传</b>：先写 <c>*.part</c>，存在则带 <c>Range: bytes=n-</c> 续传；
/// 服务端不支持 Range（416/206 之外的整 200）就从头重下。完成后原子改名为正式文件名。
/// </para>
/// </remarks>
public static class WhisperModelCatalog
{
    /// <summary>
    /// 模型落盘根目录：<c>%LOCALAPPDATA%\Yuandl.DevTools\WhisperModels</c>。
    /// </summary>
    public static string ModelsDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "WhisperModels");

    /// <summary>
    /// 下载临时文件后缀（完成时原子改名去掉）。
    /// </summary>
    private const string PartSuffix = ".part";

    /// <summary>
    /// 静态模型清单（Id 与前端下拉一一对应）。
    /// </summary>
    public static readonly IReadOnlyList<WhisperModelDef> Models = new[]
    {
        new WhisperModelDef(
            "base",
            "ggml-base.bin",
            147_951_465,
            "https://hf-mirror.com/ggerganov/whisper.cpp/resolve/main/ggml-base.bin"),
        new WhisperModelDef(
            "small",
            "ggml-small.bin",
            487_601_967,
            "https://hf-mirror.com/ggerganov/whisper.cpp/resolve/main/ggml-small.bin"),
        new WhisperModelDef(
            "medium",
            "ggml-medium.bin",
            1_533_763_059,
            "https://hf-mirror.com/ggerganov/whisper.cpp/resolve/main/ggml-medium.bin"),
    };

    /// <summary>
    /// 按 Id 查模型定义。
    /// </summary>
    /// <param name="id">模型 Id（<c>base</c> / <c>small</c> / <c>medium</c>）。</param>
    /// <returns>定义；未知 Id 回 <c>null</c>。</returns>
    public static WhisperModelDef? Find(string? id) =>
        Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 模型本地完整路径（不校验存在性）。
    /// </summary>
    /// <param name="def">模型定义。</param>
    /// <returns>绝对路径。</returns>
    public static string PathFor(WhisperModelDef def) => Path.Combine(ModelsDir, def.FileName);

    /// <summary>
    /// 模型是否已完整落盘。
    /// </summary>
    /// <param name="def">模型定义。</param>
    /// <returns>存在且字节数与清单一致为 <c>true</c>（截断/未下完的 <c>.part</c> 不算）。</returns>
    public static bool Exists(WhisperModelDef def)
    {
        string path = PathFor(def);
        return File.Exists(path) && new FileInfo(path).Length >= def.SizeBytes;
    }

    /// <summary>
    /// 校验模型可用，不可用时抛带词条键的异常（宿主桥接统一转 <c>ok:false</c>）。
    /// </summary>
    /// <param name="id">模型 Id。</param>
    /// <returns>模型定义。</returns>
    public static WhisperModelDef Require(string? id)
    {
        WhisperModelDef? def = Find(id);
        if (def is null)
        {
            throw new HostMessageException("pages.videoTranscript.errors.modelUnknown");
        }

        if (!Exists(def))
        {
            throw new HostMessageException("pages.videoTranscript.errors.modelMissing");
        }

        return def;
    }

    /// <summary>
    /// 下载模型（带进度回推与断点续传）。调用方自行放到后台线程。
    /// </summary>
    /// <param name="def">模型定义。</param>
    /// <param name="eventHub">消息通道（进度/终态回推）。</param>
    /// <param name="token">取消令牌（页面「取消」或会话 Reset 触发）。</param>
    /// <exception cref="HostMessageException">取消 / 下载失败（带词条键）。</exception>
    public static async Task DownloadAsync(WhisperModelDef def, IBridgeEventPublisher eventHub, CancellationToken token)
    {
        Directory.CreateDirectory(ModelsDir);
        string finalPath = PathFor(def);
        string partPath = finalPath + PartSuffix;

        long resumeFrom = 0;
        if (File.Exists(partPath))
        {
            resumeFrom = new FileInfo(partPath).Length;
            if (resumeFrom >= def.SizeBytes)
            {
                // 残留 .part 已经长过清单尺寸（多半是上次的脏数据）：直接重下
                File.Delete(partPath);
                resumeFrom = 0;
            }
        }

        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, def.Url);
        if (resumeFrom > 0)
        {
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(resumeFrom, null);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        }
        catch (OperationCanceledException)
        {
            throw new HostMessageException("pages.videoTranscript.errors.downloadCanceled");
        }
        catch (Exception ex)
        {
            throw HostMessageException.With("pages.videoTranscript.errors.downloadFailed", "detail", ex.Message);
        }

        using (response)
        {
            // 续传被拒（服务器不支持 Range 回了整 200）→ 从头重下
            bool resumed = resumeFrom > 0 && (int)response.StatusCode == 206;
            if (!resumed)
            {
                resumeFrom = 0;
            }

            response.EnsureSuccessStatusCode();

            long total = (response.Content.Headers.ContentLength ?? 0) + resumeFrom;
            await using var network = await response.Content.ReadAsStreamAsync(token);
            await using var disk = new FileStream(partPath, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write);

            var buffer = new byte[1024 * 256];
            long written = resumeFrom;
            long lastReported = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();

            int read;
            try
            {
                while ((read = await network.ReadAsync(buffer, token)) > 0)
                {
                    await disk.WriteAsync(buffer.AsMemory(0, read), token);
                    written += read;

                    // 进度节流：每 ~400ms 或每 4MB 推一条，避免 466MB 刷出上万条消息
                    if (sw.ElapsedMilliseconds >= 400 || written - lastReported >= 4 * 1024 * 1024)
                    {
                        sw.Restart();
                        lastReported = written;
                        long percent = total > 0 ? written * 100 / total : 0;
                        eventHub.Publish(HostMessageNames.VideoTranscriptProgress, new
                        {
                            taskId = "model:" + def.Id,
                            phase = "download",
                            percent,
                            bytesDone = written,
                            bytesTotal = total,
                        });
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw new HostMessageException("pages.videoTranscript.errors.downloadCanceled");
            }

            if (total > 0 && written < total)
            {
                throw new HostMessageException("pages.videoTranscript.errors.downloadTruncated");
            }
        }

        // 原子改名：.part → 正式名（同名残留先清）
        if (File.Exists(finalPath))
        {
            File.Delete(finalPath);
        }

        File.Move(partPath, finalPath);
        eventHub.Publish(HostMessageNames.VideoTranscriptDone, new
        {
            taskId = "model:" + def.Id,
            status = "Completed",
        });
    }

    /// <summary>
    /// 删除已下载的模型（页面「删除模型」用）。
    /// </summary>
    /// <param name="def">模型定义。</param>
    /// <returns>是否真的删了文件。</returns>
    public static bool Delete(WhisperModelDef def)
    {
        string path = PathFor(def);
        if (!File.Exists(path))
        {
            return false;
        }

        File.Delete(path);
        return true;
    }
}

/// <summary>
/// 单个 Whisper 模型的静态定义（Id / 文件名 / 尺寸 / 下载地址）。
/// </summary>
/// <param name="Id">模型 Id（前端下拉值）。</param>
/// <param name="FileName">ggml 文件名。</param>
/// <param name="SizeBytes">完整文件字节数（校验截断 / 判断是否已下载）。</param>
/// <param name="Url">下载地址（hf-mirror 镜像）。</param>
public sealed record WhisperModelDef(string Id, string FileName, long SizeBytes, string Url);
