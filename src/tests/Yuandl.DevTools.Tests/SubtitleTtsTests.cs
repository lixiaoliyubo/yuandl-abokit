// 【模块】src/tests/Yuandl.DevTools.Tests/SubtitleTtsTests.cs
// 【性质】测试：SrtParser 解析单测 + 字幕转语音端到端（在线合成，失败跳过策略见用例内）
using System.IO;
using System.Text;
using Yuandl.Entity.ExtModels;
using Yuandl.Services.SubtitleTts;
using Xunit;

namespace Yuandl.DevTools.Tests;

/// <summary>
/// 字幕转语音的测试集。
/// </summary>
public class SubtitleTtsTests
{
    /// <summary>
    /// SRT 解析：BOM / CRLF / 多行文本 / 毫秒逗号 / 块序号缺失。
    /// </summary>
    [Fact]
    public void SrtParser_HandlesDirtyFormats()
    {
        string content = "\uFEFF1\r\n00:00:01,600 --> 00:00:04,200\r\n第一句第一行\r\n第一句第二行\r\n\r\n00:00:05.000 --> 00:00:08,000\r\n第二句\r\n\r\n00:00:09,000 --> 00:00:11,000\r\n缺序号的第三句\r\n";
        List<SrtCue> cues = SrtParser.Parse(content.Replace("\uFEFF", "").Split("\r\n"));

        Assert.Equal(3, cues.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(1600), cues[0].Start);
        Assert.Equal(TimeSpan.FromSeconds(4.2), cues[0].End);
        Assert.Equal("第一句第一行 第一句第二行", cues[0].Text);
        Assert.Equal(2, cues[1].Index);
        Assert.Equal(TimeSpan.FromSeconds(9), cues[2].Start);
    }

    /// <summary>
    /// SRT 解析：时间倒序的块被丢弃，空文本块被丢弃。
    /// </summary>
    [Fact]
    public void SrtParser_SkipsInvalidBlocks()
    {
        string content = "1\n00:00:09,000 --> 00:00:01,000\n倒序块\n\n2\n00:00:02,000 --> 00:00:05,000\n正常块\n\n3\n00:00:06,000 --> 00:00:09,000\n\n\n";
        List<SrtCue> cues = SrtParser.Parse(content.Split('\n'));

        Assert.Single(cues);
        Assert.Equal("正常块", cues[0].Text);
        Assert.Equal(1, cues[0].Index);
    }

    /// <summary>
    /// 端到端：两句 SRT → 合成 → 拼接 → mp4 成品。
    /// </summary>
    /// <remarks>
    /// 依赖外网（Edge TTS 在线服务）与本机 ffmpeg；环境不可用时直接跳过，不让 CI 误报。
    /// </remarks>
    [Fact]
    public async Task SubtitleTts_EndToEnd()
    {
        // 与 HtmlVideoSmokeTests 同口径：指向仓库内置 ffmpeg（否则定位器找不到）
        string bundledFfmpeg = Path.Combine(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")),
            "tools",
            "ffmpeg",
            "ffmpeg.exe");
        if (!File.Exists(bundledFfmpeg) || !NetworkProbeAvailable())
        {
            return;
        }

        Environment.SetEnvironmentVariable("YUANDL_FFMPEG", bundledFfmpeg);
        string? ffmpegPath = Yuandl.Services.FFConverter.FFmpegLocator.Resolve();
        if (ffmpegPath is null)
        {
            return;
        }

        string dir = Path.Combine(Path.GetTempPath(), "yd-stts-test-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            string srt = Path.Combine(dir, "sample.srt");
            await File.WriteAllTextAsync(
                srt,
                "1\n00:00:00,500 --> 00:00:03,000\n这是第一句测试台词。\n\n2\n00:00:03,000 --> 00:00:07,000\n这是第二句，稍微长一点的测试台词。\n",
                Encoding.UTF8);

            var voice = new VoiceInfo
            {
                ShortName = "zh-CN-XiaoxiaoNeural",
                Name = "Microsoft Xiaoxiao Online (Natural) - Chinese (Mainland)",
                Locale = "zh-CN",
                SuggestedCodec = "audio-24khz-48kbitrate-mono-mp3",
            };

            var session = new SubtitleTtsSession(ffmpegPath, voice, new SubtitleTtsOptions
            {
                SrtPath = srt,
                ShortName = voice.ShortName,
                Rate = 0,
                Volume = 100,
                MaxSpeed = 1.35,
                Format = "mp3",
                OutputFolder = dir,
            });

            var done = new TaskCompletionSource<SubtitleTtsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Done += result => done.TrySetResult(result);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            await using CancellationTokenRegistration registration =
                timeout.Token.Register(() => done.TrySetResult(
                    new SubtitleTtsResult("Failed", string.Empty, "timeout", 0, 0, 0)));

            await session.RunAsync();
            SubtitleTtsResult result = await done.Task;

            Console.WriteLine($"status={result.Status} error={result.Error}");
            Assert.Equal("Completed", result.Status);
            Assert.Equal(2, result.CueCount);
            Assert.True(File.Exists(result.OutputPath), $"成品不存在：{result.OutputPath}");
            Assert.True(result.AudioSeconds >= 6.5 && result.AudioSeconds <= 8.5,
                $"音频时长异常：{result.AudioSeconds:F2}s");
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 快速探测 Edge TTS 端点可达性（不可达时跳过在线用例）。
    /// </summary>
    /// <returns>可达返回 <see langword="true"/>。</returns>
    private static bool NetworkProbeAvailable()
    {
        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var response = client
                .GetAsync("https://speech.platform.bing.com/consumer/speech/synthesize/readaloud/voices/list?trustedclienttoken=6A5AA1D4EAFF4E9FB37E23D68491D6F4")
                .GetAwaiter()
                .GetResult();
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
