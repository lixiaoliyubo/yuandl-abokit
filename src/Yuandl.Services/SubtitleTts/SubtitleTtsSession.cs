// 【模块】src/Yuandl.Services/SubtitleTts/SubtitleTtsSession.cs
// 【性质】服务编排层（Edge TTS 在线合成 + ffmpeg 探测/变速/拼接/编码）
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Yuandl.Entity.ExtModels;
using Yuandl.Services.Speech;

namespace Yuandl.Services.SubtitleTts;

/// <summary>
/// 字幕转语音会话：解析 SRT → edge-tts 逐句合成 → 实测时长 → 超长句变速 →
/// 按起始时间拼接垫轨 → 编码成品音频。
/// </summary>
/// <remarks>
/// <b>链路</b>（对齐需求流程图）：
/// ① 解析 SRT 得到时间轴；② 每句独立合成一个 mp3；③ 解码为 PCM 实测真实时长；
/// ④ 超过槽位的句子用 <c>atempo</c> 压缩（上限可配，默认 1.35x）；
/// ⑤ 全部句子按起始时间写入静音底轨（重叠区加法混音并削波保护）；
/// ⑥ ffmpeg 一步编码成目标格式。<br/>
/// 🔴 采样率固定 24000 Hz / 单声道 / s16le（Edge TTS 输出口径），全程不重采样。
/// </remarks>
public sealed class SubtitleTtsSession
{
    /// <summary>
    /// 合成与拼接的统一采样率（Hz）。
    /// </summary>
    private const int SampleRate = 24000;

    /// <summary>
    /// 整轨末尾额外保留的静音（秒），防止最后一句被截尾。
    /// </summary>
    private const double TailSeconds = 0.3;

    /// <summary>
    /// 每句单次合成失败后的最大重试次数（网络抖动重试；取消不重试）。
    /// </summary>
    private const int MaxAttemptsPerCue = 3;

    /// <summary>
    /// 整轨最长时长上限（秒）：2 小时对应的 s16le 缓冲约 345MB，超限直接拒绝。
    /// </summary>
    private const double MaxTotalSeconds = 7200;

    /// <summary>
    /// 阶段进度权重：合成占大头。
    /// </summary>
    private const double SynthWeight = 65;

    /// <summary>
    /// 阶段进度权重：变速段。
    /// </summary>
    private const double FitWeight = 15;

    /// <summary>
    /// ffmpeg 路径（变速与编码都要用）。
    /// </summary>
    private readonly string _ffmpegPath;

    /// <summary>
    /// 音色（含 SuggestedCodec / Locale / Name）。
    /// </summary>
    private readonly VoiceInfo _voice;

    /// <summary>
    /// 任务入参。
    /// </summary>
    private readonly SubtitleTtsOptions _options;

    /// <summary>
    /// Edge TTS 在线合成服务（逐句复用，内部每次新建连接）。
    /// </summary>
    private readonly EdgeTTSService _tts = new(Microsoft.Extensions.Logging.Abstractions.NullLogger<EdgeTTSService>.Instance);

    /// <summary>
    /// 取消令牌源（Cancel 时触发）。
    /// </summary>
    private CancellationTokenSource? _cancellationTokenSource;

    /// <summary>
    /// 是否已进入终态。
    /// </summary>
    private bool _finished;

    /// <summary>
    /// 进度回推事件。
    /// </summary>
    public event Action<SubtitleTtsProgress>? ProgressChanged;

    /// <summary>
    /// 终态事件（只发一次）。
    /// </summary>
    public event Action<SubtitleTtsResult>? Done;

    /// <summary>
    /// 是否正在执行。
    /// </summary>
    public bool IsRunning => _cancellationTokenSource is { IsCancellationRequested: false } && !_finished;

    /// <summary>
    /// 成品输出路径（构造时按 SRT 同名 + 重名序号规则确定）。
    /// </summary>
    public string OutputPath { get; }

    /// <summary>
    /// 构造会话。
    /// </summary>
    /// <param name="ffmpegPath">ffmpeg 可执行文件绝对路径。</param>
    /// <param name="voice">已解析好的音色。</param>
    /// <param name="options">任务入参。</param>
    public SubtitleTtsSession(string ffmpegPath, VoiceInfo voice, SubtitleTtsOptions options)
    {
        _ffmpegPath = ffmpegPath;
        _voice = voice;
        _options = options;
        OutputPath = BuildOutputPath();
    }

    /// <summary>
    /// 请求取消（幂等；已结束的会话无效果）。
    /// </summary>
    public void Cancel() => _cancellationTokenSource?.Cancel();

    /// <summary>
    /// 执行完整链路（后台任务调用；终态经 <see cref="Done"/> 事件回推）。
    /// </summary>
    /// <returns>异步任务。</returns>
    public async Task RunAsync()
    {
        _cancellationTokenSource = new CancellationTokenSource();
        CancellationToken token = _cancellationTokenSource.Token;
        var stopwatch = Stopwatch.StartNew();
        string tempDir = Path.Combine(
            Path.GetTempPath(),
            "yd-stts-" + Guid.NewGuid().ToString("N")[..8]);

        SubtitleTtsResult result;
        try
        {
            Directory.CreateDirectory(tempDir);
            result = await RunCoreAsync(tempDir, stopwatch, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            result = new SubtitleTtsResult("Canceled", string.Empty, string.Empty, 0, 0, 0);
        }
        catch (Exception ex)
        {
            result = new SubtitleTtsResult("Failed", string.Empty, ex.Message, 0, 0, 0);
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }

        stopwatch.Stop();
        if (!_finished)
        {
            _finished = true;
            Done?.Invoke(result);
        }
    }

    /// <summary>
    /// 主链路：解析 → 合成 → 变速 → 拼接 → 编码。
    /// </summary>
    /// <param name="tempDir">本次任务的临时目录（收尾自动删除）。</param>
    /// <param name="stopwatch">计时器（进度耗时字段共用）。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>终态快照。</returns>
    private async Task<SubtitleTtsResult> RunCoreAsync(string tempDir, Stopwatch stopwatch, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        List<SrtCue> cues = SrtParser.ParseFile(_options.SrtPath);
        if (cues.Count == 0)
        {
            throw new InvalidOperationException("字幕中解析不到任何有效台词");
        }

        double totalSeconds = cues[^1].End.TotalSeconds + TailSeconds;
        if (totalSeconds > MaxTotalSeconds)
        {
            throw new InvalidOperationException(
                $"字幕时间轴长度 {totalSeconds:F0}s 超过上限 {MaxTotalSeconds:F0}s");
        }

        // ① 逐句合成（每句独立 mp3，失败重试，取消即停）
        var cuePcmFiles = new List<string>();
        int speedAdjusted = 0;
        for (int i = 0; i < cues.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            Publish("synth", i + 1, cues.Count, i / (double)cues.Count * SynthWeight, stopwatch);
            string cueMp3 = Path.Combine(tempDir, $"cue{i:0000}.mp3");
            await SynthesizeCueAsync(cues[i], cueMp3, token).ConfigureAwait(false);

            // ② 实测时长（解码为统一 PCM，字节数即真实时长）
            string pcm = Path.Combine(tempDir, $"cue{i:0000}.pcm");
            await DecodeToPcmAsync(cueMp3, pcm, token).ConfigureAwait(false);

            // ③ 超长句变速：超过槽位就压缩，上限 MaxSpeed
            double duration = new FileInfo(pcm).Length / (SampleRate * 2d);
            double slot = cues[i].Slot.TotalSeconds;
            if (duration > slot + 0.02)
            {
                double factor = Math.Min(_options.MaxSpeed, duration / slot);
                if (factor > 1.01)
                {
                    string spedUp = Path.Combine(tempDir, $"cue{i:0000}fast.mp3");
                    await RunFfmpegAsync(
                        $"-y -hide_banner -loglevel error -i \"{cueMp3}\" " +
                        $"-filter:a atempo={factor.ToString("F2", CultureInfo.InvariantCulture)} " +
                        "-codec:a libmp3lame -q:a 4 \"" + spedUp + "\"",
                        token).ConfigureAwait(false);
                    await DecodeToPcmAsync(spedUp, pcm, token).ConfigureAwait(false);
                    speedAdjusted++;
                    Publish("fit", i + 1, cues.Count, SynthWeight + i / (double)cues.Count * FitWeight, stopwatch,
                        $"第 {i + 1} 句压缩 {factor:F2}x");
                }
            }

            cuePcmFiles.Add(pcm);
        }

        // ④ 按起始时间摆位拼接（静音底轨 + 重叠区加法混音）
        Publish("encode", cues.Count, cues.Count, SynthWeight + FitWeight, stopwatch);
        int totalSamples = (int)Math.Ceiling(totalSeconds * SampleRate);
        var track = new short[totalSamples];
        for (int i = 0; i < cues.Count; i++)
        {
            MixIntoTrack(track, (int)(cues[i].Start.TotalSeconds * SampleRate), await File.ReadAllBytesAsync(cuePcmFiles[i], token).ConfigureAwait(false));
        }

        string rawPcm = Path.Combine(tempDir, "track.pcm");
        await WritePcmAsync(track, rawPcm, token).ConfigureAwait(false);

        // ⑤ 编码成品
        string outputPath = OutputPath;
        await RunFfmpegAsync(BuildEncodeArguments(rawPcm, outputPath), token).ConfigureAwait(false);
        if (!File.Exists(outputPath))
        {
            throw new InvalidOperationException("ffmpeg 未产出成品音频");
        }

        double audioSeconds = new FileInfo(rawPcm).Length / (SampleRate * 2d);
        return new SubtitleTtsResult(
            "Completed",
            outputPath,
            string.Empty,
            cues.Count,
            speedAdjusted,
            audioSeconds);
    }

    /// <summary>
    /// 合成单句（带重试；取消不重试）。
    /// </summary>
    /// <param name="cue">字幕句。</param>
    /// <param name="savePath">本句 mp3 的落盘路径。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>异步任务。</returns>
    /// <exception cref="SpeechSynthesisUnavailableException">重试用尽仍失败。</exception>
    private async Task SynthesizeCueAsync(SrtCue cue, string savePath, CancellationToken token)
    {
        Exception? last = null;
        for (int attempt = 1; attempt <= MaxAttemptsPerCue; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await _tts.PalyAudioAsync(new Yuandl.Entity.VMModel.SpeechSettings
                {
                    Text = cue.Text,
                    ShortName = _voice.ShortName,
                    Name = _voice.Name,
                    Locale = _voice.Locale,
                    Codec = _voice.SuggestedCodec,
                    Rate = _options.Rate,
                    Volume = _options.Volume * 0.1f,
                    IsPlay = false,
                    SavePath = savePath,
                }, token).ConfigureAwait(false);

                if (File.Exists(savePath) && new FileInfo(savePath).Length > 0)
                {
                    return;
                }

                last = new InvalidOperationException("服务端未返回音频数据");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 网络抖动/风控瞬断：等一小段再试
                last = ex;
            }

            await Task.Delay(600 * attempt, token).ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"第 {cue.Index} 句合成失败（已重试 {MaxAttemptsPerCue} 次）：{last?.Message}");
    }

    /// <summary>
    /// 把 mp3 解码成统一的 s16le/24k/单声道 PCM。
    /// </summary>
    /// <param name="mp3Path">mp3 路径。</param>
    /// <param name="pcmPath">PCM 输出路径。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>异步任务。</returns>
    private Task DecodeToPcmAsync(string mp3Path, string pcmPath, CancellationToken token) =>
        RunFfmpegAsync(
            $"-y -hide_banner -loglevel error -i \"{mp3Path}\" -f s16le -ac 1 -ar {SampleRate} \"{pcmPath}\"",
            token);

    /// <summary>
    /// 把一句 PCM 按起始时间混入整轨（重叠区加法混音并做削波保护）。
    /// </summary>
    /// <param name="track">整轨缓冲（s16 采样）。</param>
    /// <param name="startSample">起始采样点。</param>
    /// <param name="pcm">本句 PCM 字节。</param>
    private static void MixIntoTrack(short[] track, int startSample, byte[] pcm)
    {
        int sampleCount = pcm.Length / 2;
        for (int i = 0; i < sampleCount; i++)
        {
            int pos = startSample + i;
            if (pos >= track.Length)
            {
                break;
            }

            short sample = (short)(pcm[i * 2] | (pcm[(i * 2) + 1] << 8));
            int mixed = track[pos] + sample;
            track[pos] = (short)Math.Clamp(mixed, short.MinValue, short.MaxValue);
        }
    }

    /// <summary>
    /// 把整轨 short 数组写成小端 s16le 文件。
    /// </summary>
    /// <param name="track">整轨缓冲。</param>
    /// <param name="path">输出路径。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>异步任务。</returns>
    private static async Task WritePcmAsync(short[] track, string path, CancellationToken token)
    {
        var bytes = new byte[track.Length * 2];
        for (int i = 0; i < track.Length; i++)
        {
            bytes[i * 2] = (byte)(track[i] & 0xFF);
            bytes[(i * 2) + 1] = (byte)((track[i] >> 8) & 0xFF);
        }

        await File.WriteAllBytesAsync(path, bytes, token).ConfigureAwait(false);
    }

    /// <summary>
    /// 组装成品编码参数（raw PCM → 目标格式）。
    /// </summary>
    /// <param name="rawPcm">整轨 PCM 路径。</param>
    /// <param name="outputPath">成品路径。</param>
    /// <returns>ffmpeg 参数串。</returns>
    private string BuildEncodeArguments(string rawPcm, string outputPath)
    {
        var sb = new StringBuilder(256);
        sb.Append("-y -hide_banner -nostdin -loglevel error ");
        sb.Append($"-f s16le -ar {SampleRate} -ac 1 -i \"{rawPcm}\" ");
        switch (_options.Format.ToLowerInvariant())
        {
            case "m4a":
                sb.Append("-c:a aac -b:a 160k ");
                break;
            case "wav":
                sb.Append("-c:a pcm_s16le ");
                break;
            default:
                sb.Append("-c:a libmp3lame -q:a 4 ");
                break;
        }

        sb.Append($"\"{outputPath}\"");
        return sb.ToString();
    }

    /// <summary>
    /// 生成成品输出路径（SRT 同名 + 扩展名；重名自动加序号）。
    /// </summary>
    /// <returns>成品绝对路径。</returns>
    private string BuildOutputPath()
    {
        string name = Path.GetFileNameWithoutExtension(_options.SrtPath);
        string ext = _options.Format.ToLowerInvariant() switch
        {
            "m4a" => "m4a",
            "wav" => "wav",
            _ => "mp3",
        };
        string candidate = Path.Combine(_options.OutputFolder, $"{name}.{ext}");
        int seq = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(_options.OutputFolder, $"{name}({seq}).{ext}");
            seq++;
        }

        return candidate;
    }

    /// <summary>
    /// 运行一次 ffmpeg（进程退出码非 0 抛错，错误取 stderr 尾行）。
    /// </summary>
    /// <param name="arguments">参数串。</param>
    /// <param name="token">取消令牌。</param>
    /// <returns>异步任务。</returns>
    private async Task RunFfmpegAsync(string arguments, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = new Process { StartInfo = psi };
        process.Start();

        string? errorTail = null;
        while (await process.StandardError.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            if (line.Trim().Length > 0)
            {
                errorTail = line.Trim();
            }
        }

        await process.WaitForExitAsync(token).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                errorTail is null
                    ? $"ffmpeg 退出码 {process.ExitCode}"
                    : $"ffmpeg 退出码 {process.ExitCode}：{errorTail}");
        }
    }

    /// <summary>
    /// 回推进度。
    /// </summary>
    /// <param name="phase">阶段。</param>
    /// <param name="index">当前句序号。</param>
    /// <param name="total">总句数。</param>
    /// <param name="progress">总进度 0~100。</param>
    /// <param name="stopwatch">计时器。</param>
    /// <param name="detail">补充说明，可空。</param>
    private void Publish(string phase, int index, int total, double progress, Stopwatch stopwatch, string? detail = null) =>
        ProgressChanged?.Invoke(
            new SubtitleTtsProgress(phase, index, total, Math.Min(progress, 99), stopwatch.Elapsed.TotalSeconds, detail));

    /// <summary>
    /// 尽力删除临时目录（失败不抛，留给系统盘清理）。
    /// </summary>
    /// <param name="dir">目录路径。</param>
    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
