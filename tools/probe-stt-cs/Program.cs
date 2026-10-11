/*
 * 语音转文字（STT）：C# 离线转写链路探针
 * ----------------------------------------------------------------------------
 * 判据（全部满足才算通过）：
 *   1. 原生库能在本进程加载（sherpa-onnx-c-api.dll + onnxruntime.dll）；
 *   2. 每个输入音频都解出非空 16k mono 采样；
 *   3. 每个输入音频都转出非空文本；
 *   4. 打印「音频时长 / 解码耗时 / 推理耗时 / 实时率 RTF」备查。
 *
 * 退出码：0 = 通过，1 = 不通过（可直接用于 CI / 脚本判定）。
 * 用法：dotnet run 到本项目，参数为「模型目录 音频1 [音频2 …]」
 *   模型目录须含 model.int8.onnx 与 tokens.txt。
 *
 * 说明：本探针刻意不引宿主、不走桥接，只回答「库能不能跑、中文能不能出字」。
 */

using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using SherpaOnnx;

const int SampleRate = 16000;

if (args.Length < 2)
{
    Console.WriteLine("用法：dotnet run 到本项目，参数：<模型目录> <音频1> [音频2 …]");
    return 1;
}

string modelDir = args[0];
string modelFile = Path.Combine(modelDir, "model.int8.onnx");
string tokensFile = Path.Combine(modelDir, "tokens.txt");
if (!File.Exists(modelFile) || !File.Exists(tokensFile))
{
    Console.WriteLine($"❌ 模型目录不完整：{modelDir}");
    Console.WriteLine($"   model.int8.onnx = {File.Exists(modelFile)}, tokens.txt = {File.Exists(tokensFile)}");
    return 1;
}

Console.WriteLine($"模型   = {modelFile} ({new FileInfo(modelFile).Length / 1024.0 / 1024.0:F1} MiB)");
Console.WriteLine($"词表   = {tokensFile}");
Console.WriteLine($"进程   = {(Environment.Is64BitProcess ? "x64" : "非 x64")}");

var config = new OfflineRecognizerConfig();
config.FeatConfig.SampleRate = SampleRate;
config.FeatConfig.FeatureDim = 80;
config.ModelConfig.Tokens = tokensFile;
config.ModelConfig.NumThreads = 4;
config.ModelConfig.Provider = "cpu";
config.ModelConfig.Debug = 0;
config.ModelConfig.SenseVoice.Model = modelFile;
config.ModelConfig.SenseVoice.Language = "auto";
config.ModelConfig.SenseVoice.UseInverseTextNormalization = 1;

OfflineRecognizer recognizer;
var swLoad = Stopwatch.StartNew();
try
{
    recognizer = new OfflineRecognizer(config);
}
catch (Exception ex)
{
    swLoad.Stop();
    Console.WriteLine($"❌ 识别器构造失败（原生库加载 / 配置错误），{swLoad.ElapsedMilliseconds} ms：");
    Console.WriteLine($"   {ex.GetType().Name}: {ex.Message}");
    return 1;
}
swLoad.Stop();
Console.WriteLine($"✅ 原生库加载 + 识别器就绪，{swLoad.ElapsedMilliseconds} ms");
Console.WriteLine();

int failures = 0;
foreach (string audio in args.Skip(1))
{
    string name = Path.GetFileName(audio);
    if (!File.Exists(audio))
    {
        Console.WriteLine($"❌ {name}：文件不存在");
        failures++;
        continue;
    }

    float[] samples;
    double audioSeconds;
    long decodeMs;
    try
    {
        var swDecode = Stopwatch.StartNew();
        (samples, audioSeconds) = DecodeTo16kMono(audio);
        swDecode.Stop();
        decodeMs = swDecode.ElapsedMilliseconds;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"❌ {name}：解码失败 —— {ex.GetType().Name}: {ex.Message}");
        failures++;
        continue;
    }

    if (samples.Length == 0)
    {
        Console.WriteLine($"❌ {name}：解码得到 0 个采样点");
        failures++;
        continue;
    }

    string text;
    long inferMs;
    var swInfer = Stopwatch.StartNew();
    try
    {
        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(SampleRate, samples);
        recognizer.Decode(stream);
        text = stream.Result.Text ?? string.Empty;
    }
    catch (Exception ex)
    {
        swInfer.Stop();
        Console.WriteLine($"❌ {name}：推理失败 —— {ex.GetType().Name}: {ex.Message}");
        failures++;
        continue;
    }
    swInfer.Stop();
    inferMs = swInfer.ElapsedMilliseconds;

    double rtf = audioSeconds > 0 ? inferMs / 1000.0 / audioSeconds : 0;
    Console.WriteLine($"── {name}");
    Console.WriteLine($"   音频 {audioSeconds:F2}s | 解码 {decodeMs}ms | 推理 {inferMs}ms | RTF {rtf:F3}（越小越快）");
    if (string.IsNullOrWhiteSpace(text))
    {
        Console.WriteLine("   ❌ 文本为空");
        failures++;
    }
    else
    {
        Console.WriteLine($"   文本 {text}");
    }
    Console.WriteLine();
}

recognizer.Dispose();
Console.WriteLine(failures == 0 ? "✅ 全部通过" : $"❌ 失败 {failures} 项");
return failures == 0 ? 0 : 1;

// 任意格式音频 → 16k 单声道 float（-1..1）。走 Media Foundation，可吃 wav/mp3/m4a/flac/wma。
static (float[] Samples, double Seconds) DecodeTo16kMono(string path)
{
    using var reader = new MediaFoundationReader(path);
    using var resampler = new MediaFoundationResampler(reader, new WaveFormat(SampleRate, 16, 1));
    resampler.ResamplerQuality = 60;

    var buffer = new byte[SampleRate * 2];
    using var acc = new MemoryStream();
    int read;
    while ((read = resampler.Read(buffer, 0, buffer.Length)) > 0)
    {
        acc.Write(buffer, 0, read);
    }

    byte[] pcm = acc.ToArray();
    var samples = new float[pcm.Length / 2];
    for (int i = 0; i < samples.Length; i++)
    {
        short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
        samples[i] = s / 32768f;
    }

    double seconds = samples.Length / (double)SampleRate;
    return (samples, seconds);
}
