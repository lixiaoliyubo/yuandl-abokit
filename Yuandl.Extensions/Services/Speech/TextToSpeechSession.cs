using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;
using Yuandl.Extensions.Speech;

namespace Yuandl.Extensions.Services.Speech;

/// <summary>
/// 合成/批量状态快照（经 <c>tts.state</c> 推送前端）。
/// </summary>
/// <param name="Playing">
/// 正在合成/播放。
/// </param>
/// <param name="BatchRunning">
/// 批量任务执行中。
/// </param>
/// <param name="ProgressKey">
/// 批量进度词条键后缀（前端拼 `pages.textToSpeech.batchProgress.*`）。
/// </param>
/// <param name="ProgressParams">
/// 词条占位符参数（当前序号 / 总数 / 文件名等）。
/// </param>
public sealed record TtsSnapshot(
    bool Playing,
    bool BatchRunning,
    string? ProgressKey = null,
    object? ProgressParams = null);

/// <summary>
/// 文本转语音会话（编排部分；合成与播放本体在
/// <see cref="EdgeTTSService"/> / <see cref="AudioPlayer"/>）。
/// </summary>
/// <remarks>
/// 🔴 <b>语义要点</b>：① 播放与批量<b>共用同一个取消令牌</b>
/// ——一方取消会连带取消另一方；② 批量单条失败不中断，只写进度；
/// ③「下载」读的是<b>上一次合成</b>留在内存里的音频字节（没合成过就返回失败提示）。
/// 无 UI 依赖，不走 Dispatcher。
/// </remarks>
internal sealed class TextToSpeechSession
{
    private readonly EdgeTTSService _tts = new(NullLogger<EdgeTTSService>.Instance);
    private List<VoiceInfo>? _voices;

    private CancellationTokenSource? _token;
    private bool _playing;
    private bool _batchRunning;
    private string? _progressKey;
    private object? _progressParams;

    /// <summary>
    /// 状态变化（合成开始/结束、批量进度/收尾）。
    /// </summary>
    public event Action<TtsSnapshot>? StateChanged;

    /// <summary>
    /// 音色清单（内嵌 voices_list.json，322 条；懒加载一次）。
    /// </summary>
    public List<VoiceInfo> GetVoiceInfos() => _voices ??= _tts.GetVoiceInfos();

    /// <summary>
    /// 取指定简名的音色；找不到返回 null（调用方转"请先选择语言、人物"）。
    /// </summary>
    public VoiceInfo? FindVoice(string shortName) =>
        GetVoiceInfos().FirstOrDefault(a => a.ShortName == shortName);

    /// <summary>
    /// 合成并（可选）播放。按钮状态机归前端，
    /// 这里只负责"开令牌 → 合成 → 收尾复位"。
    /// </summary>
    public async Task<TtsSnapshot> PlayAsync(SpeechSettings settings)
    {
        _token = new CancellationTokenSource();
        SetState(playing: true);
        try
        {
            await _tts.PalyAudioAsync(settings, _token.Token);
        }
        finally
        {
            SetState(playing: false);
        }

        return Snapshot();
    }

    /// <summary>
    /// 停止合成/播放/批量（取消共用令牌）。幂等。
    /// </summary>
    public TtsSnapshot Stop()
    {
        _token?.Cancel();
        return Snapshot();
    }

    /// <summary>
    /// 把上一次合成留在内存里的音频字节写到指定路径。
    /// </summary>
    public bool DownloadAudio(string savePath) => _tts.DownloadAudio(savePath);

    /// <summary>
    /// 批量任务：递归枚举 <c>*.txt</c>，
    /// 逐条合成到 <c>{dir}/{文件名}.mp3</c>（IsPlay=false）；单条失败只写进度并继续；收尾汇总完成数。
    /// </summary>
    public async Task<TtsSnapshot> BatchStartAsync(string batchDir, SpeechSettings template)
    {
        string[] textFiles = Directory.GetFiles(batchDir, "*.txt", SearchOption.AllDirectories);
        _token = new CancellationTokenSource();
        SetState(batchRunning: true);
        try
        {
            int compCount = 0;
            for (int i = 0; i < textFiles.Length; i++)
            {
                SetProgress("processing", new { current = i + 1, total = textFiles.Length });
                try
                {
                    string fileName = Path.GetFileName(textFiles[i]).Replace(Path.GetExtension(textFiles[i]), string.Empty);
                    SpeechSettings settings = template with { };
                    settings.Text = await File.ReadAllTextAsync(textFiles[i], _token.Token);
                    settings.SavePath = Path.Combine(batchDir, $"{fileName}.mp3");
                    settings.IsPlay = false;
                    await _tts.PalyAudioAsync(settings, _token.Token);
                    compCount++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception)
                {
                    // 单条失败容忍：只写进度，继续下一条
                    SetProgress("itemFailed", new { file = textFiles[i] });
                }
            }

            SetProgress("done", new { count = compCount });
        }
        finally
        {
            SetState(batchRunning: false);
        }

        return Snapshot();
    }

    private TtsSnapshot Snapshot() => new(_playing, _batchRunning, _progressKey, _progressParams);

    private void SetState(bool? playing = null, bool? batchRunning = null)
    {
        _playing = playing ?? _playing;
        _batchRunning = batchRunning ?? _batchRunning;
        StateChanged?.Invoke(Snapshot());
    }

    private void SetProgress(string key, object? parameters = null)
    {
        _progressKey = key;
        _progressParams = parameters;
        StateChanged?.Invoke(Snapshot());
    }
}
