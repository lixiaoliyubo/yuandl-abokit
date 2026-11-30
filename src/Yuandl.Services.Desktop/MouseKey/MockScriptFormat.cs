// 【模块】src/Yuandl.Services.Desktop/MouseKey/MockScriptFormat.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
namespace Yuandl.Services.Desktop.MouseKey;

/// <summary>
/// 录制脚本的一行 —— 解析结果。
/// </summary>
/// <param name="Kind"><c>Mouse</c> / <c>Keyboard</c>。</param>
/// <param name="Button">鼠标键名（Mouse 行有效）。</param>
/// <param name="Delta">滚轮增量（Mouse+Wheel 有效）。</param>
/// <param name="X">物理像素 X（Mouse 行有效）。</param>
/// <param name="Y">物理像素 Y（Mouse 行有效）。</param>
/// <param name="Keys">虚拟键码集合（Keyboard 行有效）。</param>
internal readonly record struct MockActionLine(
    string Kind,
    string Button,
    int Delta,
    int X,
    int Y,
    IReadOnlyList<ushort> Keys);

/// <summary>
/// 键鼠脚本的**行格式**解析 —— 录制与回放共用的唯一权威。
/// </summary>
/// <remarks>
/// <para>
/// 格式约定：
/// <list type="bullet">
///   <item>鼠标：<c>Mouse,{按钮},{Delta},{X},{Y}</c></item>
///   <item>键盘：<c>Keyboard,{Key1+Key2}</c>（按键用 <c>+</c> 连接）</item>
/// </list>
/// 每行一条，行尾 <c>\n</c>。
/// </para>
/// <para>
/// <b>为什么解析放宿主</b>：回放必须由宿主做（<c>SendInput</c>），
/// 若解析在前端、宿主只收"已解析的指令"，就得在两处维护同一套格式。
/// 这里让宿主直接从脚本文本解析，前端只负责"编辑与保存文本"。
/// </para>
/// <para>
/// <b>容错</b>：无法解析的行**跳过**而不是抛异常 —— 脚本是用户手改过的文本，
/// 一行写坏不该让整次回放失败（逐行 <c>TryParse</c> 的宽容度）。
/// </para>
/// </remarks>
internal static class MockScriptFormat
{
    /// <summary>
    /// 键名 → 虚拟键码（仅收录录制端会产出的键）。
    /// </summary>
    /// <remarks>
    /// 键名用 .NET <c>Keys</c> 枚举名的大写形式（如 <c>A</c> / <c>CONTROL</c> / <c>F5</c>）。
    /// </remarks>
    private static readonly Dictionary<string, ushort> KeyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // 字母
        ["A"] = 0x41, ["B"] = 0x42, ["C"] = 0x43, ["D"] = 0x44, ["E"] = 0x45, ["F"] = 0x46,
        ["G"] = 0x47, ["H"] = 0x48, ["I"] = 0x49, ["J"] = 0x4A, ["K"] = 0x4B, ["L"] = 0x4C,
        ["M"] = 0x4D, ["N"] = 0x4E, ["O"] = 0x4F, ["P"] = 0x50, ["Q"] = 0x51, ["R"] = 0x52,
        ["S"] = 0x53, ["T"] = 0x54, ["U"] = 0x55, ["V"] = 0x56, ["W"] = 0x57, ["X"] = 0x58,
        ["Y"] = 0x59, ["Z"] = 0x5A,
        // 数字（主键盘）
        ["D0"] = 0x30, ["D1"] = 0x31, ["D2"] = 0x32, ["D3"] = 0x33, ["D4"] = 0x34,
        ["D5"] = 0x35, ["D6"] = 0x36, ["D7"] = 0x37, ["D8"] = 0x38, ["D9"] = 0x39,
        // 功能键
        ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73, ["F5"] = 0x74, ["F6"] = 0x75,
        ["F7"] = 0x76, ["F8"] = 0x77, ["F9"] = 0x78, ["F10"] = 0x79, ["F11"] = 0x7A, ["F12"] = 0x7B,
        // 修饰键
        ["SHIFT"] = 0x10, ["CONTROL"] = 0x11, ["ALT"] = 0x12,
        ["LWIN"] = 0x5B, ["RWIN"] = 0x5C, ["LSHIFT"] = 0xA0, ["RSHIFT"] = 0xA1,
        ["LCONTROL"] = 0xA2, ["RCONTROL"] = 0xA3, ["LALT"] = 0xA4, ["RALT"] = 0xA5,
        // 编辑与导航
        ["RETURN"] = 0x0D, ["ENTER"] = 0x0D, ["ESCAPE"] = 0x1B, ["SPACE"] = 0x20,
        ["TAB"] = 0x09, ["BACK"] = 0x08, ["DELETE"] = 0x2E, ["INSERT"] = 0x2D,
        ["HOME"] = 0x24, ["END"] = 0x23, ["PRIOR"] = 0x21, ["NEXT"] = 0x22,
        ["UP"] = 0x26, ["DOWN"] = 0x28, ["LEFT"] = 0x25, ["RIGHT"] = 0x27,
        // 符号
        ["OEM_MINUS"] = 0xBD, ["OEM_PLUS"] = 0xBB, ["OEM_COMMA"] = 0xBC, ["OEM_PERIOD"] = 0xBE,
        ["OEM_1"] = 0xBA, ["OEM_2"] = 0xBF, ["OEM_3"] = 0xC0,
        ["OEM_4"] = 0xDB, ["OEM_5"] = 0xDC, ["OEM_6"] = 0xDD, ["OEM_7"] = 0xDE,
    };

    /// <summary>
    /// 虚拟键码 → 录制时写入脚本的键名（录制端用）。
    /// </summary>
    /// <remarks>
    /// 反向表由 <see cref="KeyNames"/> 派生。归一名（<c>CONTROL</c> 优先于 <c>LCONTROL</c>）
    /// 靠**先注册者胜**保证 —— 字典插入顺序里 <c>CONTROL</c> 在 <c>LCONTROL</c> 之前。
    /// </remarks>
    private static readonly Dictionary<ushort, string> ReverseKeyNames = BuildReverse();

    /// <summary>
    /// 由 <see cref="KeyNames"/> 派生出「虚拟键码 → 键名」的反向表。
    /// </summary>
    /// <returns>覆盖 <see cref="KeyNames"/> 中全部键码的字典；同码多别名时保留先注册的规范名。</returns>
    private static Dictionary<ushort, string> BuildReverse()
    {
        Dictionary<ushort, string> map = [];
        foreach ((string name, ushort vk) in KeyNames)
        {
            // 先到先得：语义等价的别名（LWIN/CONTROL/RETURN…）不覆盖已注册的规范名
            map.TryAdd(vk, name);
        }

        return map;
    }

    /// <summary>
    /// 把虚拟键码转成脚本里的键名；未收录时回退为 <c>VK_XX</c> 并在解析端跳过。
    /// </summary>
    /// <param name="virtualKey">Win32 虚拟键码（如 <c>0x41</c> 即 A 键）。</param>
    /// <returns>脚本键名（如 <c>A</c> / <c>CONTROL</c>）；未收录时返回 <c>VK_XX</c>（两位大写十六进制）。</returns>
    public static string KeyNameOf(ushort virtualKey) =>
        ReverseKeyNames.TryGetValue(virtualKey, out string? name) ? name : $"VK_{virtualKey:X2}";

    /// <summary>
    /// 解析键名；未知返回 <see langword="false"/>。
    /// </summary>
    /// <param name="name">脚本中的键名，大小写不敏感且会先 Trim（如 <c>ctrl</c>、<c>F5</c>）。</param>
    /// <param name="virtualKey">输出：对应的 Win32 虚拟键码；解析失败时为 <c>0</c>。</param>
    /// <returns>键名在表内时返回 <c>true</c>；未知键名返回 <c>false</c>。</returns>
    public static bool TryParseKey(string name, out ushort virtualKey) =>
        KeyNames.TryGetValue(name.Trim(), out virtualKey);

    /// <summary>
    /// 解析一行脚本；不是合法的一行时返回 <see langword="false"/>（调用方跳过该行）。
    /// </summary>
    /// <param name="line">脚本文本中的一行，允许前后空白；空行视为非法。</param>
    /// <param name="action">输出：解析出的动作；解析失败时为 <c>default</c>。</param>
    /// <returns>该行合法（<c>Mouse</c> 五段且数值可解析，或 <c>Keyboard</c> 至少含一个已知键）时返回 <c>true</c>；否则 <c>false</c>。</returns>
    public static bool TryParseLine(string line, out MockActionLine action)
    {
        action = default;

        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        string[] parts = line.Trim().Split(',');
        if (parts.Length < 2)
        {
            return false;
        }

        if (string.Equals(parts[0], "Mouse", StringComparison.OrdinalIgnoreCase))
        {
            if (parts.Length < 5)
            {
                return false;
            }

            if (!int.TryParse(parts[2], out int delta) ||
                !int.TryParse(parts[3], out int x) ||
                !int.TryParse(parts[4], out int y))
            {
                return false;
            }

            action = new MockActionLine("Mouse", parts[1].Trim(), delta, x, y, []);
            return true;
        }

        if (string.Equals(parts[0], "Keyboard", StringComparison.OrdinalIgnoreCase))
        {
            // 键名本身可能含逗号（理论上不会，但容错把第 2 段之后全并回来）
            string joined = string.Join(',', parts.Skip(1));
            List<ushort> keys = [];
            foreach (string key in joined.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                if (TryParseKey(key, out ushort vk))
                {
                    keys.Add(vk);
                }
            }

            if (keys.Count == 0)
            {
                return false;
            }

            action = new MockActionLine("Keyboard", string.Empty, 0, 0, 0, keys);
            return true;
        }

        return false;
    }
}
