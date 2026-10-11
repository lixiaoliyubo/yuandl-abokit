using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;
using Yuandl.Extensions.Speech;

namespace Yuandl.DevTools.Services.Speech;

/// <summary>合成/批量状态快照（经 <c>tts.state</c> 推送前端）。</summary>
/// <param name="Playing">正在合成/播放。</param>
/// <param name="BatchRunning">批量任务执行中。</param>
/// <param name="Progress">批量进度文案（逐字对齐旧 ProgressValue）。</param>
public sealed record TtsSnapshot(bool Playing, bool BatchRunning, string Progress);

/// <summary>
/// 文本转语音会话（迁移自旧 <c>TextToSpeechPageViewModel</c> 的编排部分；合成与播放本体在
/// <see cref="EdgeTTSService"/> / <see cref="AudioPlayer"/>，两文件逐字搬运）。
/// </summary>
/// <remarks>
/// 🔴 <b>照留的旧语义</b>：① 播放与批量<b>共用同一个取消令牌</b>（旧 VM 的
/// <c>tokenSource</c> 单字段——一方取消会连带取消另一方）；② 批量单条失败不中断，只写进度；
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
    private string _progress = string.Empty;

    /// <summary>状态变化（合成开始/结束、批量进度/收尾）。</summary>
    public event Action<TtsSnapshot>? StateChanged;

    /// <summary>音色清单（内嵌 voices_list.json，322 条；懒加载一次）。</summary>
    public List<VoiceInfo> GetVoiceInfos() => _voices ??= _tts.GetVoiceInfos();

    /// <summary>取指定简名的音色；找不到返回 null（调用方转"请先选择语言、人物"）。</summary>
    public VoiceInfo? FindVoice(string shortName) =>
        GetVoiceInfos().FirstOrDefault(a => a.ShortName == shortName);

    /// <summary>
    /// 合成并（可选）播放。旧 <c>OnPlayButton</c> 的对应物：按钮状态机归前端，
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

    /// <summary>停止合成/播放/批量（旧 Tag=0 分支：取消共用令牌）。幂等。</summary>
    public TtsSnapshot Stop()
    {
        _token?.Cancel();
        return Snapshot();
    }

    /// <summary>把上一次合成留在内存里的音频字节写到指定路径（旧 <see cref="IEdgeTTSService.DownloadAudio"/>）。</summary>
    public bool DownloadAudio(string savePath) => _tts.DownloadAudio(savePath);

    /// <summary>
    /// 批量任务（旧 <c>OnBatchTaskButton</c> 的 Task.Run 部分）：递归枚举 <c>*.txt</c>，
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
                SetProgress($"正在处理：({i + 1}/{textFiles.Length})");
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
                    // 单条失败容忍（旧 VM:396-403）：只写进度，继续下一条
                    SetProgress($"处理{textFiles[i]}发生错误");
                }
            }

            SetProgress($"全部处理完成，完成{compCount}个");
        }
        finally
        {
            SetState(batchRunning: false);
        }

        return Snapshot();
    }

    private TtsSnapshot Snapshot() => new(_playing, _batchRunning, _progress);

    private void SetState(bool? playing = null, bool? batchRunning = null)
    {
        _playing = playing ?? _playing;
        _batchRunning = batchRunning ?? _batchRunning;
        StateChanged?.Invoke(Snapshot());
    }

    private void SetProgress(string text)
    {
        _progress = text;
        StateChanged?.Invoke(Snapshot());
    }
}
