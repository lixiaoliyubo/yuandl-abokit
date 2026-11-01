// 【宿主桥接】Yuandl.DevTools/Bridge/string/NativeBridge.Tts.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
﻿﻿using Yuandl.Services.Desktop.Speech;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;
using Yuandl.Services.Speech;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 文本转语音（TextToSpeechPage → /string/texttospeech）桥接 —— <c>tts</c> 域。
/// </summary>
/// <remarks>
/// 合成走 Edge TTS 在线 WebSocket（<see cref="TextToSpeechSession"/>），无窗口/输入依赖，
/// 不需要 Dispatcher；批量进度经 <c>tts.state</c> 推送（<see cref="HostEventHub"/>）。
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 进程内共享的 TTS 会话，首次使用时惰性创建。
    /// </summary>
    private static TextToSpeechSession? _ttsSession;
    /// <summary>
    /// 保护 <see cref="_ttsSession"/> 创建过程的互斥锁。
    /// </summary>
    private static readonly object TtsSessionGate = new();

    /// <summary>
    /// 获取共享的 TTS 会话，不存在时创建并挂接状态推送事件。
    /// </summary>
    /// <returns>已挂接事件推送的会话实例。</returns>
    private TextToSpeechSession GetOrCreateTtsSession()
    {
        lock (TtsSessionGate)
        {
            if (_ttsSession is null)
            {
                var session = new TextToSpeechSession();
                session.StateChanged += OnTtsStateChanged;
                _ttsSession = session;
            }

            return _ttsSession;
        }
    }

    /// <summary>
    /// 会话状态变化回调，向 <c>tts.state</c> 推送快照。
    /// </summary>
    /// <param name="snapshot">当前播放或批量进度快照。</param>
    private void OnTtsStateChanged(TtsSnapshot snapshot) =>
        _eventHub.Publish(HostMessageNames.TtsState, snapshot);

    /// <summary>
    /// 音色清单（内嵌 voices_list.json；前端做 性别→语言→人物 三级联动）。
    /// </summary>
    /// <returns>成功时返回 <c>{ voices }</c>，每项含短名、性别、语言与区域信息。</returns>
    public Task<string> TtsGetVoices() => Task.FromResult(BridgeResult.OkJson(
        new { voices = GetOrCreateTtsSession().GetVoiceInfos() }));

    /// <summary>
    /// 合成并（可选）播放。参数：<c>{ text, shortName, name, locale, codec, rate, volume, savePath? }</c>。
    /// 音量按旧口径 ×0.1（UI 1~100 → 0.1~10.0）。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ text, shortName, name, locale, codec, rate, volume, savePath? }</c>。</param>
    /// <returns>成功时返回合成结果快照；文本或音色缺失返回 <c>InvalidOptions</c>，服务不可用返回 <c>TtsSynthesisUnavailable</c>。</returns>
    public async Task<string> TtsPlay(string optionsJson)
    {
        try
        {
            TtsPlayOptions? options = BridgeJson.Deserialize<TtsPlayOptions>(optionsJson);
            if (options is null || string.IsNullOrWhiteSpace(options.Text) || string.IsNullOrWhiteSpace(options.ShortName))
            {
                return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.textToSpeech.errors.inputRequired");
            }

            var session = GetOrCreateTtsSession();
            VoiceInfo? voice = session.FindVoice(options.ShortName);
            if (voice is null)
            {
                // 旧提示逐字："请先选择语言、人物"
                return BridgeResult.FailJson("VoiceNotFound", string.Empty, "pages.host.errors.VoiceNotFound");
            }

            var settings = new SpeechSettings
            {
                Text = options.Text,
                Rate = options.Rate,
                Volume = (float)(options.Volume * 0.1),
                SavePath = string.IsNullOrWhiteSpace(options.SavePath) ? null : options.SavePath,
                IsPlay = true,
                ShortName = voice.ShortName,
                Name = voice.Name,
                Locale = voice.Locale,
                Codec = voice.SuggestedCodec,
            };
            TtsSnapshot snapshot = await session.PlayAsync(settings);
            return BridgeResult.OkJson(snapshot);
        }
        catch (OperationCanceledException)
        {
            return BridgeResult.OkJson(new TtsSnapshot(false, false));
        }
        catch (SpeechSynthesisUnavailableException ex)
        {
            // 服务端拒绝 / 网络不可达 / 未返回音频帧：独立 code，前端据此降级到本机语音兜底（仅试听）
            return BridgeResult.FailJson(
                "TtsSynthesisUnavailable", ex.Detail ?? string.Empty, ex.MessageKey, ex.MessageParams);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("TtsPlayFailed", ex);
        }
    }

    /// <summary>
    /// 停止合成/播放/批量（共用令牌，幂等）。
    /// </summary>
    /// <returns>成功时返回停止后的空快照。</returns>
    public Task<string> TtsStop() => Task.FromResult(BridgeResult.OkJson(GetOrCreateTtsSession().Stop()));

    /// <summary>
    /// 把上一次合成的音频写到指定路径（依赖已试听/已合成）。参数：<c>{ path }</c>。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ path }</c>，为目标音频的绝对路径。</param>
    /// <returns>成功时返回 <c>{ saved: true }</c>；路径缺失或无可用音频返回对应错误码。</returns>
    public Task<string> TtsDownloadAudio(string optionsJson)
    {
        string? path = BridgeJson.Deserialize<TtsDownloadOptions>(optionsJson)?.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.textToSpeech.errors.saveLocationRequired"));
        }

        bool saved = GetOrCreateTtsSession().DownloadAudio(path);
        return Task.FromResult(saved
            ? BridgeResult.OkJson(new { saved })
            : BridgeResult.FailJson("NothingToDownload", string.Empty, "pages.host.errors.NothingToDownload"));
    }

    /// <summary>
    /// 批量转换。参数：<c>{ dir, shortName, rate, volume }</c> —— 递归枚举 <c>*.txt</c>，
    /// 输出 <c>{dir}/{文件名}.mp3</c>；进度经 <c>tts.state</c> 推送。
    /// </summary>
    /// <param name="optionsJson">前端传入的选项 JSON：<c>{ dir, shortName, rate, volume }</c>。</param>
    /// <returns>成功时返回批量任务快照；参数缺失返回 <c>InvalidOptions</c>，音色不存在返回 <c>VoiceNotFound</c>。</returns>
    public async Task<string> TtsBatchStart(string optionsJson)
    {
        try
        {
            TtsBatchOptions? options = BridgeJson.Deserialize<TtsBatchOptions>(optionsJson);
            if (options is null || string.IsNullOrWhiteSpace(options.Dir) || string.IsNullOrWhiteSpace(options.ShortName))
            {
                return BridgeResult.FailJson("InvalidOptions", string.Empty, "pages.textToSpeech.errors.batchInputRequired");
            }

            var session = GetOrCreateTtsSession();
            VoiceInfo? voice = session.FindVoice(options.ShortName);
            if (voice is null)
            {
                return BridgeResult.FailJson("VoiceNotFound", string.Empty, "pages.host.errors.VoiceNotFound");
            }

            var template = new SpeechSettings
            {
                Rate = options.Rate,
                Volume = (float)(options.Volume * 0.1),
                ShortName = voice.ShortName,
                Name = voice.Name,
                Locale = voice.Locale,
                Codec = voice.SuggestedCodec,
            };
            TtsSnapshot snapshot = await session.BatchStartAsync(options.Dir, template);
            return BridgeResult.OkJson(snapshot);
        }
        catch (OperationCanceledException)
        {
            return BridgeResult.OkJson(new TtsSnapshot(false, false, "canceled"));
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("TtsBatchFailed", ex);
        }
    }

    /// <summary>
    /// 停止批量执行。
    /// </summary>
    /// <returns>与 <see cref="TtsStop"/> 相同的停止结果快照。</returns>
    public Task<string> TtsBatchStop() => TtsStop();
}

/// <summary>
/// <see cref="NativeBridge.TtsPlay"/> 的参数。
/// </summary>
internal sealed class TtsPlayOptions
{
    /// <summary>
    /// 要朗读的文本内容。
    /// </summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>
    /// 音色短名（如 <c>zh-CN-XiaoxiaoNeural</c>）。
    /// </summary>
    public string ShortName { get; set; } = string.Empty;
    /// <summary>
    /// 语速调整百分比，0 为正常语速，正数加快。
    /// </summary>
    public int Rate { get; set; }
    /// <summary>
    /// 音量，UI 取值范围 1~100（内部按 ×0.1 换算为 0.1~10.0）。
    /// </summary>
    public int Volume { get; set; }
    /// <summary>
    /// 可选的落盘路径；为 <c>null</c> 或空串时仅播放不保存。
    /// </summary>
    public string? SavePath { get; set; }
}

/// <summary>
/// <see cref="NativeBridge.TtsDownloadAudio"/> 的参数。
/// </summary>
internal sealed class TtsDownloadOptions
{
    /// <summary>
    /// 音频保存的绝对路径（含文件名与扩展名）。
    /// </summary>
    public string Path { get; set; } = string.Empty;
}

/// <summary>
/// <see cref="NativeBridge.TtsBatchStart"/> 的参数。
/// </summary>
internal sealed class TtsBatchOptions
{
    /// <summary>
    /// 待转换文本所在的目录，递归枚举 <c>*.txt</c>。
    /// </summary>
    public string Dir { get; set; } = string.Empty;
    /// <summary>
    /// 音色短名（如 <c>zh-CN-XiaoxiaoNeural</c>）。
    /// </summary>
    public string ShortName { get; set; } = string.Empty;
    /// <summary>
    /// 语速调整百分比，0 为正常语速。
    /// </summary>
    public int Rate { get; set; }
    /// <summary>
    /// 音量，UI 取值范围 1~100（内部按 ×0.1 换算）。
    /// </summary>
    public int Volume { get; set; }
}
