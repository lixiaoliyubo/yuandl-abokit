// 【模块】Yuandl.Services.Desktop/Music/MusicPlayerEngine.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using NAudio.Wave;

namespace Yuandl.Services.Desktop.Music;

/// <summary>
/// NAudio 播放引擎 —— 解码与输出。
/// </summary>
/// <remarks>
/// <para>
/// 采用 <see cref="WaveOutEvent"/> + <see cref="AudioFileReader"/>：
/// 引擎不依赖任何窗口（窗口关了播放不断），桌面歌词窗 / 灵动岛 / WebView2 页面只是它的三个"视图"。
/// </para>
/// <para>
/// 🔴 <b>线程约定</b>：所有公开方法只从 UI 线程调用（由 <c>MusicPlayerSession</c> 保证）；
/// <see cref="PlaybackEnded"/> 从 NAudio 的音频线程回调，<b>订阅方必须自行切线程</b>。
/// </para>
/// </remarks>
internal sealed class MusicPlayerEngine : IDisposable
{
    private WaveOutEvent? _output;
    private AudioFileReader? _reader;

    /// <summary>
    /// 主动 Stop 时置位，用于把 <c>PlaybackStopped</c> 区分为"人为停止"而非"自然播完"。
    /// </summary>
    /// <remarks>
    /// 🔴 只在 <see cref="Open"/> 里复位，<b>不在</b> <see cref="StopInternal"/> 里复位 —— 原因见
    /// <see cref="StopInternal"/> 的注释（迟到的 <c>PlaybackStopped</c> 会把「停止」变成「播下一首」）。
    /// </remarks>
    private bool _stopping;

    /// <summary>
    /// 当前打开的文件路径；空表示空闲。
    /// </summary>
    public string? CurrentFile { get; private set; }

    /// <summary>
    /// 是否正在播放（暂停时为 false）。
    /// </summary>
    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

    /// <summary>
    /// 播放位置（秒）。
    /// </summary>
    public double PositionSeconds => _reader?.CurrentTime.TotalSeconds ?? 0;

    /// <summary>
    /// 总时长（秒）。
    /// </summary>
    public double TotalSeconds => _reader?.TotalTime.TotalSeconds ?? 0;

    /// <summary>
    /// 音量（0.0 ~ 1.0，与旧 MediaElement.Volume 同口径）。
    /// </summary>
    public double Volume
    {
        get => _output?.Volume ?? 1f;
        set
        {
            if (_output is not null)
            {
                _output.Volume = (float)Math.Clamp(value, 0, 1);
            }
        }
    }

    /// <summary>
    /// 自然播完时触发（人为 <see cref="Stop"/> 不触发）。
    /// </summary>
    public event Action? PlaybackEnded;

    /// <summary>
    /// 打开文件并停在起点（不自动播放）。
    /// </summary>
    /// <param name="path">音频文件绝对路径（NAudio 按内容嗅探格式，不挑扩展名）。</param>
    /// <returns>总时长（秒）。文件损坏 / 格式不支持时抛异常，由会话层转为错误提示。</returns>
    public double Open(string path)
    {
        StopInternal();
        _reader = new AudioFileReader(path);
        _output = new WaveOutEvent();
        _stopping = false;
        _output.PlaybackStopped += OnPlaybackStopped;
        _output.Init(_reader);
        CurrentFile = path;
        return _reader.TotalTime.TotalSeconds;
    }

    public void Play() => _output?.Play();

    public void Pause() => _output?.Pause();

    /// <summary>
    /// 停止并释放解码器（下次播放需重新 <see cref="Open"/>，与旧 MediaElement.Stop + 重设 Source 的口径一致）。
    /// </summary>
    public void Stop() => StopInternal();

    /// <summary>
    /// 跳转到指定秒数。
    /// </summary>
    /// <param name="seconds">目标播放位置（秒），内部会夹到 <c>[0, 总时长]</c>；未打开文件时忽略。</param>
    public void Seek(double seconds)
    {
        if (_reader is null)
        {
            return;
        }

        double clamped = Math.Clamp(seconds, 0, _reader.TotalTime.TotalSeconds);
        _reader.CurrentTime = TimeSpan.FromSeconds(clamped);
    }

    /// <summary>
    /// NAudio 播放线程的停止回调：只在「当前输出」且非人为停止（<c>_stopping</c> 为 false）时上报播完。
    /// </summary>
    /// <param name="sender">事件源（发起回调的 <see cref="WaveOutEvent"/>，用于排除已换代的旧设备）。</param>
    /// <param name="e">包含停止原因（异常 / 播完）的参数。</param>
    /// <remarks>
    /// 🔴 <b>为什么必须校验 <paramref name="sender"/></b>（2026-11-15 实锤 bug）：
    /// 换歌时 <see cref="Open"/> 先 <see cref="StopInternal"/> 再建新输出，而旧设备的
    /// <c>PlaybackStopped</c> 可能在 <c>Stop()</c> 返回**之后**才真正投递 —— 那时订阅虽已摘掉，
    /// 但事件早已在投递队列里，回调照样会执行；同时 <c>_stopping</c> 已被新 <see cref="Open"/> 复位为
    /// <see langword="false"/>，于是这次"人为换歌"被误判成"自然播完"，
    /// 会话层据此「自动下一首」—— 用户双击哪首，刚开播就被顶掉（表现为"双击播不了/乱跳歌"）。
    /// 只认当前输出实例即可彻底排除这类迟到回调。
    /// </remarks>
    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (!ReferenceEquals(sender, _output))
        {
            return;
        }

        // 人为 Stop（含换歌）不当作播完 —— 会话层据此决定要不要"播放下一首"
        if (!_stopping)
        {
            PlaybackEnded?.Invoke();
        }
    }

    private void StopInternal()
    {
        if (_output is not null)
        {
            _stopping = true;
            _output.Stop();
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Dispose();
            _output = null;
        }

        _reader?.Dispose();
        _reader = null;

        // 🔴 这里**不能**把 `_stopping` 复位（曾经复位，导致"停止后约 1 秒自己又播起来"）：
        // NAudio 的 `PlaybackStopped` 是**播放线程**在 `Stop()` 返回之后才抛的，
        // 复位会让那次迟到的回调被当成"自然播完" —— 会话层于是照常"播下一首"，
        // 用户点的「停止」被撤销（还有待播队列时症状最明显：会重播队列第一首）。
        // 复位只发生在 `Open()`：那时旧输出已卸载，新输出还没订阅，没有迟到回调的可能。
        CurrentFile = null;
    }

    public void Dispose() => StopInternal();
}
