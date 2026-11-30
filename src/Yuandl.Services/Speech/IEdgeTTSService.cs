// 【模块】src/Yuandl.Services/Speech/IEdgeTTSService.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;

namespace Yuandl.Services.Speech;

/// <summary>
/// Edge TTS 在线合成服务契约：连接语音服务、下发 SSML、接收音频流并播放或保存。
/// </summary>
public interface IEdgeTTSService
{
    /// <summary>
    /// 连接到服务器，发送音频配置和 SSML 数据，接收并处理语音数据 <see cref="SpeechSettings"/>"/>
    /// </summary>
    /// <param name="settings">设置</param>
    /// <param name="cancellationToken">取消</param>
    /// <returns>异步任务</returns>
    Task PalyAudioAsync(SpeechSettings settings, CancellationToken cancellationToken);

    /// <summary>
    /// 获取支持的音频列表
    /// </summary>
    /// <returns>语音信息列表</returns>
    List<VoiceInfo> GetVoiceInfos();
    /// <summary>
    /// 直接下载音频文件
    /// </summary>
    /// <returns>语音信息列表</returns>
    bool DownloadAudio(string savePath);
}