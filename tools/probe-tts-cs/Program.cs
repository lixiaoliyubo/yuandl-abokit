/*
 * 文本转语音：C# 合成链路探针
 * ----------------------------------------------------------------------------
 * 判据（全部满足才算通过）：
 *   1. PalyAudioAsync 不抛异常；
 *   2. 落盘文件 > 1KB；
 *   3. 头 3 字节是 MPEG 帧同步（FF Ex）或 ID3v2（"ID3"）。
 *
 * 退出码：0 = 通过，1 = 不通过（可直接用于 CI / 脚本判定）。
 * 用法：dotnet run --project tools/probe-tts-cs [落盘路径]
 */

using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Yuandl.Entity.VMModel;
using Yuandl.Extensions.Speech;

string outPath = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "tts-cs-probe.mp3");
if (File.Exists(outPath))
{
    File.Delete(outPath);
}

var service = new EdgeTTSService(NullLogger<EdgeTTSService>.Instance);
var voice = service.GetVoiceInfos().FirstOrDefault(v => v.ShortName == "zh-CN-XiaoxiaoNeural");
if (voice is null)
{
    Console.WriteLine("❌ 音色清单里找不到 zh-CN-XiaoxiaoNeural");
    return 1;
}

var settings = new SpeechSettings
{
    Text = "你好，这是一次由 C# 侧发起的语音合成验证。",
    ShortName = voice.ShortName,
    Name = voice.Name,
    Locale = voice.Locale,
    Codec = voice.SuggestedCodec,
    Rate = 0,
    Volume = 8f,      // 对齐桥接口径：UI 80 × 0.1
    IsPlay = false,   // 探针只验通路，不发声
    SavePath = outPath,
};

Console.WriteLine($"音色    = {voice.ShortName} | {voice.Locale} | codec={voice.SuggestedCodec}");

var sw = Stopwatch.StartNew();
try
{
    await service.PalyAudioAsync(settings, CancellationToken.None);
}
catch (Exception ex)
{
    sw.Stop();
    Console.WriteLine($"❌ 合成抛异常（{sw.ElapsedMilliseconds} ms）: {ex.Message}");
    return 1;
}
sw.Stop();

long size = File.Exists(outPath) ? new FileInfo(outPath).Length : 0;
byte[] head = size >= 3 ? File.ReadAllBytes(outPath)[..3] : [];
bool mp3Frame = head.Length == 3 && head[0] == 0xFF && (head[1] & 0xE0) == 0xE0;
bool id3 = head.Length == 3 && head[0] == 0x49 && head[1] == 0x44 && head[2] == 0x33;

Console.WriteLine($"耗时    = {sw.ElapsedMilliseconds} ms");
Console.WriteLine($"落盘    = {outPath}");
Console.WriteLine($"字节    = {size}");
Console.WriteLine($"头字节  = {Convert.ToHexString(head)}  MPEG帧同步={mp3Frame}  ID3v2={id3}");
Console.WriteLine($"LastAudioLength = {service.LastAudioLength}");
Console.WriteLine($"LastError       = {service.LastError ?? "(null)"}");

bool ok = size > 1000 && (mp3Frame || id3);
Console.WriteLine(ok ? "\n✅ C# 合成链路可用" : "\n❌ C# 合成链路不可用");
return ok ? 0 : 1;
