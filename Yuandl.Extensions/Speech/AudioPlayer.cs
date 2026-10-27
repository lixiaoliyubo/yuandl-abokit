using NAudio.Wave.SampleProviders;
using NAudio.Wave;
using System.IO;
using System.Net.Http;
namespace Yuandl.Extensions.Speech;

public class AudioPlayer
{
    /// <summary>
    /// 从流中播放音频，支持调整音量和速度
    /// </summary>
    /// <param name="source">
    /// 音频流
    /// </param>
    /// <param name="volume">
    /// 音量，范围从 0 到 1，默认值为 1
    /// </param>
    /// <param name="speed">
    /// 速度调整，默认值为 0
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌，用于取消播放操作
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    public static async Task PlayToStreamAsync(Stream source, float volume = 1f, float speed = 0f, CancellationToken cancellationToken = default)
    {
        try
        {
            // 创建音频流读取器
            using var streamReader = new StreamMediaFoundationReader(source);
            // 创建音高调整提供器
            var pitchShiftingProvider = new SmbPitchShiftingSampleProvider(streamReader.ToSampleProvider());
            pitchShiftingProvider.PitchFactor = (float)Math.Pow(2.0, speed / 100.0);

            // 创建音量调整提供器
            var volumeProvider = new VolumeSampleProvider(pitchShiftingProvider);
            volumeProvider.Volume = volume;

            // 初始化音频输出设备
            using var directSoundOut = new DirectSoundOut();
            directSoundOut.Init(volumeProvider.ToWaveProvider());
            directSoundOut.Play();

            // 循环检查播放状态，处理取消请求
            while (directSoundOut.PlaybackState == PlaybackState.Playing)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    directSoundOut.Stop();
                    break;
                }

                await Task.Delay(1000, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            // 处理异常，可根据需要记录日志等
            Console.WriteLine($"播放音频流时出错: {ex.Message}");
        }
    }

    /// <summary>
    /// 从字节数组中播放音频，支持调整音量和速度
    /// </summary>
    /// <param name="source">
    /// 音频字节数组
    /// </param>
    /// <param name="volume">
    /// 音量，范围从 0 到 1，默认值为 1
    /// </param>
    /// <param name="speed">
    /// 速度调整，默认值为 0
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌，用于取消播放操作
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    public static async Task PlayToByteAsync(byte[] source, float volume = 1.0f, float speed = 0.0f, CancellationToken cancellationToken = default)
    {
        try
        {
            using var ms = new MemoryStream(source);
            ms.Position = 0;
            await PlayToStreamAsync(ms, volume, speed, cancellationToken);
        }
        catch (Exception ex)
        {
            // 处理异常，可根据需要记录日志等
            Console.WriteLine($"播放音频字节数组时出错: {ex.Message}");
        }
    }

    /// <summary>
    /// 从本地文件路径播放音频，支持调整音量和速度
    /// </summary>
    /// <param name="audioPath">
    /// 音频文件的本地路径
    /// </param>
    /// <param name="volume">
    /// 音量，范围从 0 到 1，默认值为 1
    /// </param>
    /// <param name="speed">
    /// 速度调整，默认值为 0
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌，用于取消播放操作
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    public static async Task PlayAudioAsync(string audioPath, float volume = 1.0f, float speed = 0.0f, CancellationToken cancellationToken = default)
    {
        try
        {
            using var audioFile = new AudioFileReader(audioPath);
            var sampleProvider = audioFile.ToSampleProvider();
            var pitchShiftingProvider = new SmbPitchShiftingSampleProvider(sampleProvider);

            using var directSoundOut = new DirectSoundOut();
            pitchShiftingProvider.PitchFactor = (float)Math.Pow(2.0, speed / 100.0);
            var waveProvider = pitchShiftingProvider.ToWaveProvider();
            directSoundOut.Init(waveProvider);
            directSoundOut.Volume = volume;
            directSoundOut.Play();

            while (directSoundOut.PlaybackState == PlaybackState.Playing)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    directSoundOut.Stop();
                    break;
                }
                await Task.Delay(1000, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            // 处理异常，可根据需要记录日志等
            Console.WriteLine($"播放本地音频文件时出错: {ex.Message}");
        }
    }

    /// <summary>
    /// 从URL播放音频，支持调整音量和速度
    /// </summary>
    /// <param name="url">
    /// 音频文件的URL
    /// </param>
    /// <param name="volume">
    /// 音量，范围从 0 到 1，默认值为 1
    /// </param>
    /// <param name="speed">
    /// 速度调整，默认值为 0
    /// </param>
    /// <param name="cancellationToken">
    /// 取消令牌，用于取消播放操作
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    public static async Task PlayAudioFromUrlAsync(string url, float volume = 1.0f, float speed = 0.0f, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = new HttpClient();
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var stream = await response.Content.ReadAsByteArrayAsync();
            await PlayToByteAsync(stream, volume, speed, cancellationToken);
        }
        catch (Exception ex)
        {
            // 处理异常，可根据需要记录日志等
            Console.WriteLine($"从URL播放音频时出错: {ex.Message}");
        }
    }
}
