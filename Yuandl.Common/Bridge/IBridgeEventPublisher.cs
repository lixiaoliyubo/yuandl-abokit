// 【模块】Yuandl.Common/Bridge/IBridgeEventPublisher.cs
// 【性质】通用工具库（宿主与 Services 共用，无前端直连）
namespace Yuandl.Common.Bridge;

/// <summary>
/// 宿主 → 前端的事件推送出口（会话类只依赖这个抽象）。
/// </summary>
/// <remarks>
/// <para>
/// 方案第 19 条：<c>FFmpegConvertSession</c> / <c>FrontEnvDevSession</c> / <c>ApiWebSocketManager</c>
/// 这类长任务会话边跑边把进度推给页面时，只依赖本接口，从而与绑定了 WPF <c>Dispatcher</c>
/// 与 WebView2 的宿主解耦，可下沉到类库。
/// </para>
/// <para>
/// 会话只认识「按名字推一条消息」，具体怎么送到渲染进程由宿主实现
/// （<c>HostEventHub</c> 实现本接口，内部使用 <c>Dispatcher</c> + WebView2 消息通道）。
/// </para>
/// </remarks>
public interface IBridgeEventPublisher
{
    /// <summary>
    /// 推送一条消息给前端。
    /// </summary>
    /// <param name="name">消息名（取值见 <see cref="HostMessageNames"/>）。</param>
    /// <param name="payload">负载对象（匿名对象即可，序列化方式由宿主决定）。</param>
    void Publish(string name, object? payload = null);
}
