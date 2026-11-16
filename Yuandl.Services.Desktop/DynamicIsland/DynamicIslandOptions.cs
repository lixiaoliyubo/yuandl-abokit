// 【模块】Yuandl.Services.Desktop/DynamicIsland/DynamicIslandOptions.cs
// 【前端入口】经宿主桥接 NativeBridge 暴露 —— 前端 hostApi.dynamicIsland.*（Yuandl.Web/src/api/host.ts）
// 【性质】灵动岛的持久化偏好（是否启用、吸附位置），存 dynamic-island.json

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Yuandl.Services.Desktop.DynamicIsland;

/// <summary>
/// 灵动岛吸附位置（锚点边）。
/// </summary>
/// <remarks>
/// 四档是"锚点边固定、向另一侧生长"的产品语义：收起与展开共用同一条锚点边，
/// 展开时只朝屏幕内侧生长（<c>top</c>/<c>bottom</c> 垂直生长、
/// <c>left</c>/<c>right</c> 水平生长），与原型
/// <c>docs/DYNAMIC_ISLAND_PROTOTYPE.html</c> 的 <c>data-anchor</c> 一致。
/// <see cref="Free"/> 是用户自由拖放后不靠边的档位：位置由用户松手点决定，
/// 展开时从停靠点向下生长（放不下则向上），不与任何一条边绑定。
/// </remarks>
internal static class IslandAnchor
{
    /// <summary>吸附在屏幕顶部居中（默认）。</summary>
    public const string Top = "top";

    /// <summary>吸附在屏幕底部居中（任务栏上方）。</summary>
    public const string Bottom = "bottom";

    /// <summary>吸附在屏幕左侧垂直居中。</summary>
    public const string Left = "left";

    /// <summary>吸附在屏幕右侧垂直居中。</summary>
    public const string Right = "right";

    /// <summary>自由停靠（用户拖放松手点，不靠边）。</summary>
    public const string Free = "free";

    /// <summary>默认锚点。</summary>
    public const string Default = Top;

    /// <summary>
    /// 归一化外部传入的锚点名。
    /// </summary>
    /// <param name="anchor">锚点名，可为 <see langword="null"/> 或未知值。</param>
    /// <returns>合法锚点名；未知时返回默认值。</returns>
    public static string Normalize(string? anchor) =>
        anchor?.Trim().ToLowerInvariant() switch
        {
            Bottom => Bottom,
            Left => Left,
            Right => Right,
            Free => Free,
            _ => Top,
        };
}

/// <summary>
/// 灵动岛的持久化偏好。
/// </summary>
/// <remarks>
/// <para>
/// 存 <c>%LOCALAPPDATA%\Yuandl.DevTools\dynamic-island.json</c>，与日历挂件同款口径：
/// 屏位类会话状态不进 appsettings，读写全程吞异常（岛是锦上添花的能力，
/// 偏好丢失最多回到默认位置，绝不能拖垮启动）。
/// </para>
/// </remarks>
internal sealed class DynamicIslandOptions
{
    /// <summary>
    /// 是否启用灵动岛（默认关 —— 常驻屏幕的悬浮物必须由用户显式打开）。
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// 吸附位置（<see cref="IslandAnchor"/> 四档 + 自由停靠之一）。
    /// </summary>
    public string Anchor { get; set; } = IslandAnchor.Default;

    /// <summary>
    /// 自由停靠点的左坐标（屏幕 DIP；<see cref="Anchor"/> 为 <see cref="IslandAnchor.Free"/> 时使用）。
    /// </summary>
    public double? FreeX { get; set; }

    /// <summary>
    /// 自由停靠点的上坐标（屏幕 DIP；<see cref="Anchor"/> 为 <see cref="IslandAnchor.Free"/> 时使用）。
    /// </summary>
    public double? FreeY { get; set; }

    /// <summary>
    /// 上次退出时岛是否处于显示状态（启用时下次启动据此恢复）。
    /// </summary>
    public bool Visible { get; set; }

    /// <summary>
    /// 偏好文件完整路径。
    /// </summary>
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "dynamic-island.json");

    /// <summary>
    /// 序列化用的 JSON 选项。
    /// </summary>
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>
    /// 读取偏好；文件不存在或内容损坏时返回默认值。
    /// </summary>
    /// <returns>可用的偏好实例（永不为 <see langword="null"/>）。</returns>
    public static DynamicIslandOptions Load()
    {
        try
        {
            string path = FilePath;
            if (!File.Exists(path))
            {
                return new DynamicIslandOptions();
            }

            string json = File.ReadAllText(path);
            DynamicIslandOptions? loaded = JsonSerializer.Deserialize<DynamicIslandOptions>(json, SerializerOptions);
            if (loaded is null)
            {
                return new DynamicIslandOptions();
            }

            loaded.Anchor = IslandAnchor.Normalize(loaded.Anchor);
            return loaded;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 读取偏好失败（按默认值处理）：{ex.Message}");
            return new DynamicIslandOptions();
        }
    }

    /// <summary>
    /// 写回偏好（失败只记日志）。
    /// </summary>
    public void Save()
    {
        try
        {
            string path = FilePath;
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(this, SerializerOptions));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[灵动岛] 保存偏好失败（已忽略）：{ex.Message}");
        }
    }
}
