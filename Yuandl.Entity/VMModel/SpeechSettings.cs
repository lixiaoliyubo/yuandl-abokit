using Yuandl.Entity.Enums;
using Yuandl.Entity.ExtModels;

namespace Yuandl.Entity.VMModel;

/// <summary>
/// 语音合成参数（迁移自旧 <c>Yuandl.Entity/VMModel/SpeechSettings.cs</c>）。
/// </summary>
/// <remarks>
/// 旧版继承 <c>ObservableObject</c>（纯数据传输对象，通知机制从未被页面使用）——
/// 新工程 <c>Yuandl.Entity</c> 不引 CommunityToolkit，改为 <c>record</c>（合成记录
/// <c>with</c> 克隆供批量复用模板），属等价改写（已登记）。
/// </remarks>
public record SpeechSettings
{
    /// <summary>语言简名（如 zh-CN-XiaoxiaoNeural）。</summary>
    public string ShortName { get; set; } = string.Empty;

    /// <summary>语言全名（VoiceInfo.Name）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>速率（UI -50~50 原样传入；SSML 转百分比 + 播放侧转音高）。</summary>
    public float Rate { get; set; }

    /// <summary>音频编码器（VoiceInfo.SuggestedCodec）。</summary>
    public string Codec { get; set; } = string.Empty;

    /// <summary>音量（旧页面传 UI 值 ×0.1 → 0.1~10.0；SSML 与播放侧共用）。</summary>
    public float Volume { get; set; }

    /// <summary>性别（默认 Female，照留）。</summary>
    public SexEnum Gender { get; set; } = SexEnum.Female;

    /// <summary>性别名（默认 Female，照留）。</summary>
    public string GenderName { get; set; } = SexEnum.Female.ToString();

    /// <summary>语言区域（如 zh-CN）。</summary>
    public string Locale { get; set; } = string.Empty;

    /// <summary>要转换为语音的文本内容。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>是否播放，默认 true（批量场景 false）。</summary>
    public bool IsPlay { get; set; } = true;

    /// <summary>保存路径，可为 null（非空时合成后写文件）。</summary>
    public string? SavePath { get; set; }
}
