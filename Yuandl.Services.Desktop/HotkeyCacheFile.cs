// 【模块】Yuandl.Services.Desktop/HotkeyCacheFile.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.IO;
using System.Text.Json;

namespace Yuandl.Services.Desktop;

/// <summary>
/// 一条缓存下来的导航卡片热键。
/// </summary>
/// <param name="Id">卡片主键（<c>NavigationCard.Id</c>），用于还原注册名 <c>navcard:N</c>。</param>
/// <param name="Name">页面类名（<c>NavigationCard.Name</c>），热键命中时回推前端用。</param>
/// <param name="TitleKey">卡片标题词条 key。</param>
/// <param name="Route">已解析的前端路由；无落点为 <see langword="null"/>（该条不注册，仅保留快照）。</param>
/// <param name="KeyboardValue">组合键展示文本，如 <c>Ctrl + D</c>。</param>
/// <param name="Shortcut">组合键原始 JSON（<c>NavigationCard.Shortcut</c>），重建注册时重新解析。</param>
internal sealed record NavCardCacheEntry(
    int Id,
    string Name,
    string TitleKey,
    string? Route,
    string KeyboardValue,
    string Shortcut);

/// <summary>
/// 一条缓存下来的键鼠录制快捷键。
/// </summary>
/// <param name="Action">动作标识（<c>start</c> / <c>stop</c>）。</param>
/// <param name="Value">组合键原始 JSON（<c>Keyboard_Info.Value</c>），重建注册时重新解析。</param>
internal sealed record MouseKeyCacheEntry(string Action, string Value);

/// <summary>
/// 热键缓存文件的反序列化根（<c>hotkeys-cache.json</c>）。
/// </summary>
/// <param name="Version">结构版本，当前固定 <c>1</c>；未来字段不兼容时递增。</param>
/// <param name="NavCards">导航卡片热键缓存。</param>
/// <param name="MouseKeys">键鼠录制快捷键缓存。</param>
internal sealed record HotkeyCacheRoot(
    int Version,
    List<NavCardCacheEntry> NavCards,
    List<MouseKeyCacheEntry> MouseKeys)
{
    /// <summary>
    /// 当前结构版本。
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>
    /// 空根（新建缓存文件用）。
    /// </summary>
    public static HotkeyCacheRoot Empty { get; } = new(CurrentVersion, [], []);
}

/// <summary>
/// 数据驱动热键的本地缓存文件 —— <c>%LOCALAPPDATA%\Yuandl.DevTools\hotkeys-cache.json</c>。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要有它</b>：导航卡片 / 键鼠录制这两组热键是「查远程库再注册」，
/// 启动时同步查库能把首帧拖慢 1.9s（2026-10-30 实测）。改为「上次注册结果先落盘，
/// 下次启动先用缓存立即注册，后台查库回来再校正」的最终一致 —— 代价是极短时间
/// 内热键可能滞后于库里改动，已确认可接受（2026-10-30 评审）。
/// </para>
/// <para>
/// 🔴 <b>写策略</b>：两组热键各写各的会互相覆盖，统一走 <see cref="Update"/> 读改写
/// 并用进程内锁串行；文件写入用「临时文件 + 替换」防半截文件。
/// </para>
/// <para>
/// 🔴 <b>失败静默</b>：缓存只是加速，读写任何异常都不许影响热键注册主路径。
/// </para>
/// </remarks>
internal static class HotkeyCacheFile
{
    private static readonly object Gate = new();

    /// <summary>
    /// 缓存文件完整路径：<c>%LOCALAPPDATA%\Yuandl.DevTools\hotkeys-cache.json</c>。
    /// </summary>
    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "hotkeys-cache.json");

    /// <summary>
    /// 读取整个缓存根；文件不存在 / 损坏 / 版本不识别时返回空根。
    /// </summary>
    /// <returns>缓存根；任何读写或反序列化异常都被吞掉并返回 <see cref="HotkeyCacheRoot.Empty"/>，绝不抛异常。</returns>
    public static HotkeyCacheRoot Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return HotkeyCacheRoot.Empty;
            }

            string json = File.ReadAllText(FilePath);
            HotkeyCacheRoot? root = JsonSerializer.Deserialize<HotkeyCacheRoot>(json);
            if (root is null || root.Version != HotkeyCacheRoot.CurrentVersion)
            {
                return HotkeyCacheRoot.Empty;
            }

            return root;
        }
        catch
        {
            // 缓存损坏不挡主路径：当作没有缓存
            return HotkeyCacheRoot.Empty;
        }
    }

    /// <summary>
    /// 读改写更新缓存（两组热键共用一个文件，必须经由本方法避免互相覆盖）。
    /// </summary>
    /// <param name="mutate">对加载出的根做就地修改（替换自己的分组即可）。</param>
    public static void Update(Action<HotkeyCacheRoot> mutate)
    {
        lock (Gate)
        {
            try
            {
                HotkeyCacheRoot root = Load();
                mutate(root);

                string? dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(root);
                string tempPath = FilePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, FilePath, overwrite: true);
            }
            catch
            {
                // 写失败静默：下次启动退化为「直接查库」的老行为
            }
        }
    }

    /// <summary>
    /// 替换缓存里的导航卡片分组（单次读改写）。
    /// </summary>
    /// <param name="entries">最新一次查库注册成功的卡片快照（可为空列表 = 清空缓存）。</param>
    public static void SaveNavCards(List<NavCardCacheEntry> entries)
    {
        Update(root =>
        {
            root.NavCards.Clear();
            root.NavCards.AddRange(entries);
        });
    }

    /// <summary>
    /// 替换缓存里的键鼠录制分组（单次读改写）。
    /// </summary>
    /// <param name="entries">最新一次查库注册成功的快捷键快照（可为空列表 = 清空缓存）。</param>
    public static void SaveMouseKeys(List<MouseKeyCacheEntry> entries)
    {
        Update(root =>
        {
            root.MouseKeys.Clear();
            root.MouseKeys.AddRange(entries);
        });
    }
}
