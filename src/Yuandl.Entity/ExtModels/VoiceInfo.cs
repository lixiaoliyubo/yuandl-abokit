// 【模块】src/Yuandl.Entity/ExtModels/VoiceInfo.cs
// 【性质】数据实体层（数据库/服务共用模型）
using System;

namespace Yuandl.Entity.ExtModels;



/// <summary>
/// 该类用于表示语音信息，对应 JSON 数据中的整体结构
/// </summary>
public class VoiceInfo
{

    /// <summary>
    /// 所属国家，例如 "Algeria"
    /// </summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>
    /// 语音的完整名称，例如 "Microsoft Server Speech Text to Speech Voice (ar-DZ, AminaNeural)"
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 语音的短名称，例如 "ar-DZ-AminaNeural"
    /// </summary>
    public string ShortName { get; set; } = string.Empty;

    /// <summary>
    /// 语音的性别，值为 "Female" 或 "Male" 等
    /// </summary>
    public string Gender { get; set; } = string.Empty;

    /// <summary>
    /// 语音所使用的语言和地区代码，例如 "ar-DZ" 表示阿拉伯语（阿尔及利亚）
    /// </summary>
    public string Locale { get; set; } = string.Empty;

    /// <summary>
    /// 建议使用的音频编解码器，例如 "audio-24khz-48kbitrate-mono-mp3"
    /// </summary>
    public string SuggestedCodec { get; set; } = string.Empty;

    /// <summary>
    /// 语音的友好名称，用于更方便地识别语音，例如 "Microsoft Amina Online (Natural) - Arabic (Algeria)"
    /// </summary>
    public string FriendlyName { get; set; } = string.Empty;

    /// <summary>
    /// 语音的状态，例如 "GA"（一般可用性）
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 语音的标签信息，包含内容类别和语音个性等信息
    /// </summary>
    public VoiceTag VoiceTag { get; set; } = new();
}

// 该类用于表示语音的标签信息，对应 JSON 数据中的 VoiceTag 部分
public class VoiceTag
{
    /// <summary>
    /// 语音的内容类别列表，例如 ["General"]
    /// </summary>
    public List<string> ContentCategories { get; set; } = [];

    /// <summary>
    /// 语音的个性特点列表，例如 ["Friendly", "Positive"]
    /// </summary>
    public List<string> VoicePersonalities { get; set; } = [];
}
