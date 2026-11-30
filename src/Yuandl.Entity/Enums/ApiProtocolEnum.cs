// 【模块】src/Yuandl.Entity/Enums/ApiProtocolEnum.cs
// 【性质】数据实体层（数据库/服务共用模型）
namespace Yuandl.Entity.Enums;

/// <summary>
/// 请求协议（<c>Request_info.Protocol</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 本枚举为新增列所用，承载
/// <c>实现功能清单.txt</c> ①.1～①.5 的多协议要求。
/// </para>
/// <para>
/// <b>为什么 GraphQL / SOAP 不单列传输通道</b>：两者本质就是
/// 「HTTP + 特定 body」，复用同一套 HTTP 引擎与选项（代理/SSL/超时/重定向），
/// 只在 body 组装与默认 <c>Content-Type</c> 上分叉；WebSocket / gRPC
/// 才是真正的另一种传输层。因此 <c>Protocol</c> 的语义是
/// <b>「怎么组装请求」</b>，而不是「走哪条链路」。
/// </para>
/// <para>🔴 数值会被写进远程库，<b>不可重排</b>。</para>
/// </remarks>
public enum ApiProtocolEnum
{
    /// <summary>
    /// REST / HTTP 任意方法。
    /// </summary>
    Rest = 0,

    /// <summary>
    /// GraphQL：HTTP POST，body 为 <c>{query, variables, operationName}</c>。
    /// </summary>
    GraphQl = 1,

    /// <summary>
    /// SOAP：HTTP POST，body 为 XML 信封，<c>SOAPAction</c> 走请求头。
    /// </summary>
    Soap = 2,

    /// <summary>
    /// WebSocket：宿主侧 <c>ClientWebSocket</c> 长连接。
    /// </summary>
    WebSocket = 3,

    /// <summary>
    /// gRPC：HTTP/2 + protobuf，unary 调用。
    /// </summary>
    Grpc = 4,
}
