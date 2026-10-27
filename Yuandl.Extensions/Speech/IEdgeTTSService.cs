using Yuandl.Entity.ExtModels;
using Yuandl.Entity.VMModel;

namespace Yuandl.Extensions.Speech;

public interface IEdgeTTSService
{
    /// <summary>
    /// 连接到服务器，发送音频配置和 SSML 数据，接收并处理语音数据 <see cref="SpeechSettings"/>"/>
    /// </summary>
    /// <param name="settings">
    /// 设置
    /// </param>
    /// <param name="cancellationToken">
    /// 取消
    /// </param>
    /// <returns>
    /// 异步任务
    /// </returns>
    Task PalyAudioAsync(SpeechSettings settings, CancellationToken cancellationToken);

    /// <summary>
    /// 获取支持的音频列表
    /// </summary>
    /// <returns>
    /// 语音信息列表
    /// </returns>
    List<VoiceInfo> GetVoiceInfos();
    /// <summary>
    /// 直接下载音频文件
    /// </summary>
    /// <returns>
    /// 语音信息列表
    /// </returns>
    bool DownloadAudio(string savePath);
}