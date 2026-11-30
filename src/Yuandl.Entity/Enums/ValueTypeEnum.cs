// 【模块】src/Yuandl.Entity/Enums/ValueTypeEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 参数行的取值形态（仅 <c>form-data</c> 使用）。
/// </summary>
/// <remarks>
/// 该值随 <c>HeaderParamsModel</c> 一起被 <c>[SugarColumn(IsJson = true)]</c>
/// 序列化进 <c>Request_info.FormData</c> 的 JSON 里 ——
/// Newtonsoft 默认规则把枚举序列化为<b>整数</b>，故数值不可改。
/// </remarks>
public enum ValueTypeEnum
{
    /// <summary>
    /// 未指定（历史遗留，界面上不存在此选项）。
    /// </summary>
    None = 0,

    /// <summary>
    /// 文本值。
    /// </summary>
    Text = 1,

    /// <summary>
    /// 文件值（<c>Value</c> 存绝对路径）。
    /// </summary>
    File = 2,
}
