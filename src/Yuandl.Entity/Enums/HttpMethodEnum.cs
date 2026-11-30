// 【模块】src/Yuandl.Entity/Enums/HttpMethodEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// HTTP 请求方法。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>数值不可改、成员不可删</b>：<c>Request_info.Method</c> 在库里以
/// <see langword="int"/> 存（远程库列类型 <c>int NOT NULL</c>），
/// 重排或删除成员都会让历史请求的方法全部错位或读不出来。
/// </para>
/// <para>
/// <c>HHEAD</c> 是历史拼写遗留（疑似 <c>HEAD</c> 的重复项），此处
/// <b>故意保留</b>以占住 6 号位 —— 删掉它会让 <c>HEAD</c> 从 7 变成 6，同样错位。
/// 界面上不展示该方法（展示顺序由前端 <c>HTTP_METHODS</c> 决定）。
/// </para>
/// </remarks>
public enum HttpMethodEnum
{
    /// <summary>
    /// GET。
    /// </summary>
    GET = 0,

    /// <summary>
    /// POST。
    /// </summary>
    POST = 1,

    /// <summary>
    /// PATCH。
    /// </summary>
    PATCH = 2,

    /// <summary>
    /// DELETE。
    /// </summary>
    DELETE = 3,

    /// <summary>
    /// PUT。
    /// </summary>
    PUT = 4,

    /// <summary>
    /// OPTIONS。
    /// </summary>
    OPTIONS = 5,

    /// <summary>
    /// 历史拼写遗留，占位用，界面不展示。
    /// </summary>
    HHEAD = 6,

    /// <summary>
    /// HEAD。
    /// </summary>
    HEAD = 7,
}
