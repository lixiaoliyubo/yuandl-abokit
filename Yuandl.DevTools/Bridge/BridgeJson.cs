using System.Text.Json;
using System.Text.Json.Serialization;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// 桥接层统一的 JSON 序列化设置。
/// </summary>
/// <remarks>
/// 契约的唯一出口：宿主对象的所有复杂返回值、以及 <c>PostWebMessageAsJson</c> 的消息负载，
/// 都必须经由此处序列化。否则各处各写一份 <c>JsonSerializerOptions</c>，
/// 命名策略一旦漂移就会出现"有的字段 camelCase、有的原样"的隐形契约破坏。
/// </remarks>
internal static class BridgeJson
{
    /// <summary>
    /// 对前端可见的序列化设置（camelCase + 忽略 null）。
    /// </summary>
    public static readonly JsonSerializerOptions Api = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Api);

    public static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Api);
}
