// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.VideoTranscript.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.videoTranscript.*
// 【调用链】页面 .vue → hostApi.native.<方法> → invokeDomain → 本文件方法 → Yuandl.Services.VideoTranscript
using System.Text.Json;
using Yuandl.Services.FFConverter;
using Yuandl.Services.VideoTranscript;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 视频文案提取（VideoTranscript 页：本地 Whisper 转写）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么全在宿主</b>：抽音要 <c>ffmpeg.exe</c> 子进程；转写用 Whisper.net 进程内推理
/// （模型 150MB~1.5GB，不可能进浏览器）；模型下载要落盘 <c>%LOCALAPPDATA%</c>。
/// </para>
/// <para>
/// <b>交互形态：一次发起 + 消息回推</b>（与 FFConverter 同构）：
/// <see cref="VideoTranscriptStart"/> 立即返回 taskId，进度走
/// <see cref="HostMessageNames.VideoTranscriptProgress"/>，终态走
/// <see cref="HostMessageNames.VideoTranscriptDone"/>。
/// </para>
/// <para>
/// ⚠️ <b>会话是窗口级的</b>：同一时刻一个转写任务（Whisper 不可重入且吃内存）；
/// 页面卸载调 <see cref="VideoTranscriptReset"/> 取消并丢弃。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 当前转写会话；页面未发起过任务时为 <c>null</c>。
    /// </summary>
    private WhisperTranscribeSession? _videoTranscriptSession;

    /// <summary>
    /// 保护会话创建、取消与释放的互斥锁。
    /// </summary>
    private readonly object _videoTranscriptGate = new();

    /// <summary>
    /// 探测转写环境：ffmpeg 是否可用 + 模型清单落盘状态。
    /// </summary>
    /// <remarks>
    /// 页面挂载时调一次。模型清单来自 <see cref="WhisperModelCatalog.Models"/>（静态），
    /// <c>available</c> 为本地是否已有完整文件。
    /// </remarks>
    /// <returns>桥接 JSON：<c>{ ffmpegAvailable, modelsDir, models: [{ id, fileName, sizeBytes, available }] }</c>。</returns>
    public Task<string> VideoTranscriptProbe()
    {
        try
        {
            string? ffmpeg = FFmpegLocator.Resolve();
            return Task.FromResult(BridgeResult.OkJson(new
            {
                ffmpegAvailable = ffmpeg is not null,
                modelsDir = WhisperModelCatalog.ModelsDir,
                models = WhisperModelCatalog.Models.Select(m => new
                {
                    id = m.Id,
                    fileName = m.FileName,
                    sizeBytes = m.SizeBytes,
                    available = WhisperModelCatalog.Exists(m),
                }).ToList(),
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("VideoTranscriptProbeFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 启动一次转写（抽音 + Whisper 进程内转写）。
    /// </summary>
    /// <remarks>
    /// 入参 JSON：<c>{ input, modelId, language }</c>（language 空串 = zh）。
    /// 校验失败 / 已有任务在跑回 <c>ok:false</c> + 词条键。
    /// </remarks>
    /// <param name="inputJson">入参 JSON。</param>
    /// <returns>桥接 JSON：成功为 <c>{ taskId }</c>，失败为 <c>ok:false</c> + 词条键。</returns>
    public Task<string> VideoTranscriptStart(string inputJson)
    {
        try
        {
            string? ffmpeg = FFmpegLocator.Resolve();
            if (ffmpeg is null)
            {
                return Task.FromResult(BridgeResult.FailJson("VideoTranscriptNoFfmpeg", string.Empty, "pages.host.errors.FFConverterNoFfmpeg"));
            }

            WhisperTranscribeSession session;
            lock (_videoTranscriptGate)
            {
                if (_videoTranscriptSession is { IsRunning: true })
                {
                    return Task.FromResult(BridgeResult.FailJson("VideoTranscriptBusy", string.Empty, "pages.videoTranscript.errors.busy"));
                }

                _videoTranscriptSession = new WhisperTranscribeSession(ffmpeg);
                session = _videoTranscriptSession;
            }

            WhisperTranscribeSession.StartInfo info = session.Start(inputJson, _eventHub);
            return Task.FromResult(BridgeResult.OkJson(new { taskId = info.TaskId }));
        }
        catch (HostMessageException ex)
        {
            return Task.FromResult(BridgeResult.FailJson("VideoTranscriptInvalid", ex.Message, ex.MessageKey, ex.MessageParams));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VideoTranscriptStartFailed", ex));
        }
    }

    /// <summary>
    /// 下载（或断点续传）一个 Whisper 模型；进度与完成走消息回推。
    /// </summary>
    /// <remarks>
    /// 入参 JSON：<c>{ modelId }</c>。回推的 taskId 为 <c>model:&lt;id&gt;</c>，
    /// 与转写任务的 GUID taskId 天然不冲突。
    /// </remarks>
    /// <param name="inputJson">入参 JSON。</param>
    /// <returns>桥接 JSON：成功为 <c>{ started: true }</c>。</returns>
    public Task<string> VideoTranscriptDownloadModel(string inputJson)
    {
        try
        {
            WhisperModelDef? def = WhisperModelCatalog.Find(ExtractModelId(inputJson));
            if (def is null)
            {
                return Task.FromResult(BridgeResult.FailJson("VideoTranscriptModelUnknown", string.Empty, "pages.videoTranscript.errors.modelUnknown"));
            }

            if (WhisperModelCatalog.Exists(def))
            {
                return Task.FromResult(BridgeResult.OkJson(new { started = false }));
            }

            // 下载与转写互不占用会话（模型下好了才能转写，两者生命周期天然错开）
            _ = Task.Run(async () =>
            {
                try
                {
                    await WhisperModelCatalog.DownloadAsync(def, _eventHub, CancellationToken.None);
                }
                catch (HostMessageException ex)
                {
                    _eventHub.Publish(HostMessageNames.VideoTranscriptDone, new
                    {
                        taskId = "model:" + def.Id,
                        status = "Failed",
                        messageKey = ex.MessageKey,
                        error = ex.Message,
                    });
                }
                catch (Exception ex)
                {
                    _eventHub.Publish(HostMessageNames.VideoTranscriptDone, new
                    {
                        taskId = "model:" + def.Id,
                        status = "Failed",
                        messageKey = "pages.videoTranscript.errors.downloadFailed",
                        error = ex.Message,
                    });
                }
            });

            return Task.FromResult(BridgeResult.OkJson(new { started = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VideoTranscriptDownloadFailed", ex));
        }
    }

    /// <summary>
    /// 删除已下载的模型文件。
    /// </summary>
    /// <param name="inputJson">入参 JSON：<c>{ modelId }</c>。</param>
    /// <returns>桥接 JSON：<c>{ deleted }</c>。</returns>
    public Task<string> VideoTranscriptDeleteModel(string inputJson)
    {
        try
        {
            WhisperModelDef? def = WhisperModelCatalog.Find(ExtractModelId(inputJson));
            bool deleted = def is not null && WhisperModelCatalog.Delete(def);
            return Task.FromResult(BridgeResult.OkJson(new { deleted }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VideoTranscriptDeleteModelFailed", ex));
        }
    }

    /// <summary>
    /// 取消当前任务（转写 / 模型下载都掐 —— 模型下载直接放弃连接，残留 .part 下次续传）。
    /// </summary>
    /// <remarks>
    /// 🔴 模型下载目前没有独立取消通道（<see cref="VideoTranscriptDownloadModel"/> 未接会话令牌），
    /// <see cref="WhisperModelCatalog.DownloadAsync"/> 内部以 <see cref="CancellationToken.None"/> 运行；
    /// 页面的「取消」只掐转写。模型下载取消靠 HttpClient 超时兜底 —— 属已知一期限制。
    /// </remarks>
    /// <returns>桥接 JSON：<c>{ canceled }</c>。</returns>
    public Task<string> VideoTranscriptCancel()
    {
        try
        {
            bool canceled;
            lock (_videoTranscriptGate)
            {
                canceled = _videoTranscriptSession?.Cancel() ?? false;
            }

            return Task.FromResult(BridgeResult.OkJson(new { canceled }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VideoTranscriptCancelFailed", ex));
        }
    }

    /// <summary>
    /// 页面卸载时释放：取消在跑的任务并丢弃会话。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ ok: true }</c>。</returns>
    public Task<string> VideoTranscriptReset()
    {
        try
        {
            lock (_videoTranscriptGate)
            {
                _videoTranscriptSession?.Reset();
                _videoTranscriptSession = null;
            }

            return Task.FromResult(BridgeResult.OkJson(new { ok = true }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJsonFromException("VideoTranscriptResetFailed", ex));
        }
    }

    /// <summary>
    /// 从下载/删除模型的入参 JSON 里抠 modelId（两处共用）。
    /// </summary>
    /// <param name="inputJson">入参 JSON：<c>{ modelId }</c>。</param>
    /// <returns>模型 Id；解析失败为空串。</returns>
    private static string ExtractModelId(string inputJson)
    {
        try
        {
            var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(inputJson);
            if (parsed is not null && parsed.TryGetValue("modelId", out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString() ?? string.Empty;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // 非法 JSON —— 走空串由调用方报「模型未知」
        }

        return string.Empty;
    }
}
