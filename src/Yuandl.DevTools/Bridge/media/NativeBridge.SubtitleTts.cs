// 【宿主桥接】Yuandl.DevTools/Bridge/media/NativeBridge.SubtitleTts.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.subtitleTts.*
// 【调用链】页面 .vue → hostApi.subtitleTts.<方法> → invokeDomain → 本文件方法 → Yuandl.Services/SubtitleTts
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Entity.ExtModels;
using Yuandl.Services.FFConverter;
using Yuandl.Services.Speech;
using Yuandl.Services.SubtitleTts;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 字幕转语音（SubtitleTtsPage → /mediaing/subtitle-tts）桥接 —— <c>subtitleTts</c> 域。
/// </summary>
/// <remarks>
/// 链路：解析 SRT → Edge TTS 逐句合成 → 实测时长 → 超长句 atempo 变速 →
/// 按起始时间拼接垫轨 → 编码成品音频（见 <see cref="SubtitleTtsSession"/>）。
/// 进度经 <c>subtitletts.progress</c>、终态经 <c>subtitletts.done</c> 推送。
/// 同一时刻只允许一个任务（会话级单例，与 HTML 转视频互不影响）。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 进程内共享的字幕转语音会话；为 <see langword="null"/> 表示空闲。
    /// </summary>
    private static SubtitleTtsSession? _subtitleTtsSession;

    /// <summary>
    /// 保护 <see cref="_subtitleTtsSession"/> 与其生命周期操作的互斥锁。
    /// </summary>
    private static readonly object SubtitleTtsGate = new();

    /// <summary>
    /// 从内嵌音色清单里按短名解析音色。
    /// </summary>
    /// <param name="shortName">音色短名（如 <c>zh-CN-XiaoxiaoNeural</c>）。</param>
    /// <returns>命中的音色；没有则 <see langword="null"/>。</returns>
    private static VoiceInfo? FindVoice(string shortName) =>
        new EdgeTTSService(NullLogger<EdgeTTSService>.Instance)
            .GetVoiceInfos()
            .FirstOrDefault(v => string.Equals(v.ShortName, shortName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 启动一次字幕转语音任务。参数：<c>{ srtPath, shortName, rate, volume, maxSpeed, format, outputFolder }</c>。
    /// </summary>
    /// <remarks>
    /// 异步执行，立即返回；进度/终态走 <c>subtitletts.progress</c> / <c>subtitletts.done</c> 推送。
    /// </remarks>
    /// <param name="optionsJson">前端传入的选项 JSON。</param>
    /// <returns>成功返回 <c>{ outputPath }</c>（按时间轴推算的成品名）；失败返回对应错误码 + 词条键。</returns>
    public string SubtitleTtsStart(string optionsJson)
    {
        try
        {
            SubtitleTtsOptions? options = BridgeJson.Deserialize<SubtitleTtsOptions>(optionsJson);
            if (options is null ||
                string.IsNullOrWhiteSpace(options.SrtPath) ||
                string.IsNullOrWhiteSpace(options.ShortName))
            {
                return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.subtitleTts.errors.inputRequired");
            }

            if (!File.Exists(options.SrtPath))
            {
                return BridgeResult.FailJson("SrtNotFound", string.Empty, "pages.subtitleTts.errors.srtNotFound");
            }

            if (!Directory.Exists(options.OutputFolder))
            {
                return BridgeResult.FailJson("OutputFolderNotFound", string.Empty, "pages.subtitleTts.errors.outputFolderNotFound");
            }

            string? ffmpegPath = FFmpegLocator.Resolve();
            if (ffmpegPath is null)
            {
                return BridgeResult.FailJson("SubtitleTtsNoFfmpeg", string.Empty, "pages.subtitleTts.errors.noFfmpeg");
            }

            VoiceInfo? voice = FindVoice(options.ShortName);
            if (voice is null)
            {
                return BridgeResult.FailJson("VoiceNotFound", string.Empty, "pages.host.errors.VoiceNotFound");
            }

            double maxSpeed = Math.Clamp(options.MaxSpeed is <= 0 or >= 1 ? options.MaxSpeed : 1.35, 1.0, 2.0);
            var normalized = new SubtitleTtsOptions
            {
                SrtPath = options.SrtPath,
                ShortName = voice.ShortName,
                Rate = Math.Clamp(options.Rate, -50, 100),
                Volume = Math.Clamp(options.Volume, 1, 100),
                MaxSpeed = maxSpeed,
                Format = options.Format,
                OutputFolder = options.OutputFolder,
            };

            var session = new SubtitleTtsSession(ffmpegPath, voice, normalized);
            lock (SubtitleTtsGate)
            {
                if (_subtitleTtsSession is { IsRunning: true })
                {
                    return BridgeResult.FailJson("SubtitleTtsBusy", string.Empty, "pages.subtitleTts.errors.busy");
                }

                _subtitleTtsSession = session;
            }

            session.ProgressChanged += progress =>
                _eventHub.Publish(HostMessageNames.SubtitleTtsProgress, progress);
            session.Done += result =>
            {
                _eventHub.Publish(HostMessageNames.SubtitleTtsDone, result);
                lock (SubtitleTtsGate)
                {
                    if (ReferenceEquals(_subtitleTtsSession, session) && !session.IsRunning)
                    {
                        _subtitleTtsSession = null;
                    }
                }
            };

            _ = Task.Run(session.RunAsync);

            return BridgeResult.OkJson(new { outputPath = session.OutputPath });
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("SubtitleTtsStartFailed", ex);
        }
    }

    /// <summary>
    /// 取消当前任务（幂等）。
    /// </summary>
    /// <returns>桥接 JSON：<c>{ canceled }</c>，为是否实际取消了运行中的任务。</returns>
    public string SubtitleTtsCancel()
    {
        lock (SubtitleTtsGate)
        {
            SubtitleTtsSession? session = _subtitleTtsSession;
            if (session is { IsRunning: true })
            {
                session.Cancel();
                return BridgeResult.OkJson(new { canceled = true });
            }

            return BridgeResult.OkJson(new { canceled = false });
        }
    }
}
