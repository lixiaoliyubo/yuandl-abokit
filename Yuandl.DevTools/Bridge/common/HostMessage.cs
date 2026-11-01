// 【宿主桥接】Yuandl.DevTools/Bridge/common/HostMessage.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— （方法名与前端词条未能自动配对，人工核对）
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json.Serialization;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 宿主 ↔ 前端 的统一消息信封（双向共用）。
/// </summary>
/// <remarks>
/// <para>
/// <b>前端 → 宿主</b>：<c>chrome.webview.postMessage(envelope)</c>，
/// 宿主在 <c>WebMessageReceived</c> 中由 <see cref="HostEventHub"/> 解析。
/// </para>
/// <para>
/// <b>宿主 → 前端</b>：<c>CoreWebView2.PostWebMessageAsJson(envelope)</c>，
/// 前端在 <c>chrome.webview.addEventListener('message')</c> 中按 <see cref="Name"/> 分发。
/// </para>
/// <para>
/// <b>为什么要统一信封</b>：前端只需要**一个**订阅入口、按 Name 过滤即可，
/// 不必为每类事件定义不同传输格式；宿主侧也只需一处解析。
/// </para>
/// </remarks>
internal sealed class HostMessage
{
    /// <summary>
    /// 消息名。约定为 <c>域.动作</c> 的点分小写形式，如 <c>route.changed</c>。
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 消息负载（任意可序列化对象；前端发来时为 <c>JsonElement</c>）。
    /// </summary>
    public object? Payload { get; init; }

    /// <summary>
    /// UTC 毫秒时间戳，便于前端排查时序问题。
    /// </summary>
    public long Timestamp { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// 随消息一并送达的**拖拽文件绝对路径**（前端 → 宿主方向）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 不是 JSON 字段，而是 WebView2 的<i>侧信道</i>：前端用
    /// <c>chrome.webview.postMessageWithAdditionalObjects(envelope, files)</c> 把
    /// DOM <c>File</c> 对象一起送过来，宿主在
    /// <c>WebMessageReceived</c> 的 <c>AdditionalObjects</c> 中拿到
    /// <see cref="Microsoft.Web.WebView2.Core.CoreWebView2File"/> 并读出 <c>Path</c>。
    /// </para>
    /// <para>
    /// <b>为什么必须绕这一圈</b>：WebView2 里 <c>DataTransferItem.getAsFileSystemHandle()</c>
    /// 与 <c>webkitGetAsEntry()</c> 均不可用，前端<b>拿不到</b>拖入文件的真实路径
    /// （只能拿到 <c>File</c> 对象本身，读内容还要经 <c>FileReader</c> 走一趟内存）。
    /// 而本应用大量页面要的是「路径」（交给 C# 侧读文件 / 定位 / 属性），
    /// 故必须由宿主把路径回填。详见 README §6.48。
    /// </para>
    /// </remarks>
    [JsonIgnore]
    public IReadOnlyList<string> Files { get; set; } = Array.Empty<string>();
}
