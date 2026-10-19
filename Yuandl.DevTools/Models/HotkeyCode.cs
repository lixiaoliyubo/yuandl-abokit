using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Input;

namespace Yuandl.DevTools.Models;

/// <summary>
/// 组合键（修饰键 + 虚拟键码）—— 「概览」页导航卡片快捷键的载体。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>【契约】<see cref="ToString"/> 的产出是全局唯一键</b>：它既写进
/// <c>NavigationCard.KeyboardValue</c>（用于「快捷键重复」判定），
/// 又用于注册全局热键。**任何改动都会破坏既有数据的匹配**，
/// 格式样例：<c>Code=68 → "Ctrl + D"</c>、<c>Code=101 → "Ctrl + NumPad5"</c>、
/// <c>Code=99 + Ctrl+Alt → "Ctrl + Alt + NumPad3"</c>。
/// </para>
/// <para>
/// 🔴 <b>【JSON 形态】刻意不加 <c>[JsonPropertyName]</c></b>：保持默认命名
/// （= <b>PascalCase</b>），与既有数据行的写法同形；读取则开启大小写不敏感，两种写法都能吃下。
/// </para>
/// </remarks>
public sealed class HotkeyCode
{
    /// <summary>VK_TAB —— 辅助功能快捷键判定用。</summary>
    private const int VkTab = 0x09;

    /// <summary>Win 键在键列表里的占位值（92 = Windows 键）。</summary>
    public const int WinKeyPlaceholder = 92;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        // 不设命名策略 → 用属性名原样（PascalCase）
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>是否使用 Windows 键。</summary>
    public bool Win { get; set; }

    /// <summary>是否使用 Ctrl 键。</summary>
    public bool Ctrl { get; set; }

    /// <summary>是否使用 Alt 键。</summary>
    public bool Alt { get; set; }

    /// <summary>是否使用 Shift 键。</summary>
    public bool Shift { get; set; }

    /// <summary>虚拟键码（<c>0</c> 表示只按了修饰键）。</summary>
    public int Code { get; set; }

    /// <summary>JSON 往返用的键名字段，恒为空串。</summary>
    /// <remarks>
    /// 键名是**算出来的**，不是存下来的。
    /// 保留只为让 JSON 往返形态稳定，业务上不使用。
    /// </remarks>
    public string Key { get; set; } = string.Empty;

    /// <summary>
    /// 从 <c>NavigationCard.Shortcut</c> 列的原始 JSON 文本解析。
    /// </summary>
    /// <param name="json">列文本；<c>null</c>/空串/<c>{}</c> 均视为空快捷键。</param>
    /// <returns>解析结果；文本不是合法 JSON 对象时返回全空的实例（**不抛异常**）。</returns>
    /// <remarks>
    /// 🔴 不抛异常是有意的：这一列是用户数据，
    /// 某一行坏掉不该让整个卡片墙打不开。
    /// </remarks>
    public static HotkeyCode Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HotkeyCode();
        }

        try
        {
            HotkeyCode? parsed = JsonSerializer.Deserialize<HotkeyCode>(json, ReadOptions);
            return parsed ?? new HotkeyCode();
        }
        catch (JsonException)
        {
            return new HotkeyCode();
        }
    }

    /// <summary>写回 <c>Shortcut</c> 列的 JSON 文本（PascalCase，与存量行同形）。</summary>
    public string ToJson() => JsonSerializer.Serialize(this, WriteOptions);

    /// <summary>生成快捷键文本，如 <c>Ctrl + Alt + NumPad3</c>。空组合返回空串。</summary>
    public override string ToString()
    {
        StringBuilder output = new();

        if (Win)
        {
            output.Append("Win + ");
        }

        if (Ctrl)
        {
            output.Append("Ctrl + ");
        }

        if (Alt)
        {
            output.Append("Alt + ");
        }

        if (Shift)
        {
            output.Append("Shift + ");
        }

        if (Code > 0)
        {
            output.Append(KeyInterop.KeyFromVirtualKey(Code).ToString());
        }
        else if (output.Length >= 2)
        {
            // 只有修饰键时砍掉尾部的 " + "
            output.Remove(output.Length - 2, 2);
        }

        return output.ToString();
    }

    /// <summary>
    /// 转成卡片底部逐键展示用的列表。
    /// </summary>
    /// <remarks>
    /// 元素**混类型**（前端需要分别处理）：
    /// Win 是 <see cref="int"/> 常量 <c>92</c>，方向键是 <see cref="int"/> 虚拟键码，
    /// 其余是键名字符串（<c>"Ctrl"</c> / <c>"Alt"</c> / <c>"Shift"</c> / <c>"D"</c> / <c>"NumPad5"</c>）。
    /// </remarks>
    public List<object> GetKeysList()
    {
        List<object> shortcutList = [];

        if (Win)
        {
            // Windows 键或按钮
            shortcutList.Add(WinKeyPlaceholder);
        }

        if (Ctrl)
        {
            shortcutList.Add("Ctrl");
        }

        if (Alt)
        {
            shortcutList.Add("Alt");
        }

        if (Shift)
        {
            shortcutList.Add("Shift");
        }

        if (Code > 0)
        {
            switch (Code)
            {
                // 方向键（上/下/左/右）按虚拟键码返回，前端显示成箭头图形
                case 38:
                case 40:
                case 37:
                case 39:
                    shortcutList.Add(Code);
                    break;
                default:
                    shortcutList.Add(KeyInterop.KeyFromVirtualKey(Code).ToString());
                    break;
            }
        }

        return shortcutList;
    }

    /// <summary>组合是否有效：含至少一个修饰键、有主键、且不是辅助功能键。</summary>
    public bool IsValid()
    {
        if (IsAccessibleShortcut())
        {
            return false;
        }

        return (Alt || Ctrl || Win || Shift) && Code != 0;
    }

    /// <summary>是否为空组合（无修饰键、无主键）。</summary>
    public bool IsEmpty() => !Alt && !Ctrl && !Win && !Shift && Code == 0;

    /// <summary>
    /// 是否为辅助功能快捷键（单独 Tab 或 Shift+Tab）。
    /// </summary>
    /// <remarks>这类组合被系统用于焦点切换，不能占用为全局热键。</remarks>
    public bool IsAccessibleShortcut()
    {
        return (!Alt && !Ctrl && !Win && Shift && Code == VkTab)
            || (!Alt && !Ctrl && !Win && !Shift && Code == VkTab);
    }

    /// <summary>
    /// 是否应提示「Alt Gr 可能干扰」。
    /// </summary>
    /// <remarks>
    /// 判定规则：含 Ctrl 且含 Alt 且**不含 Win** 且已按下主键。
    /// （Alt Gr 在 Windows 上就是 Ctrl+Alt，与热键冲突。）
    /// </remarks>
    public bool ShouldWarnAltGr() => Ctrl && Alt && !Win && Code > 0;

    /// <summary>转成 Win32 热键注册用的修饰键标志；无修饰键时返回 <see cref="ModifierKeys.None"/>。</summary>
    public ModifierKeys ToModifierKeys()
    {
        ModifierKeys result = ModifierKeys.None;

        if (Alt)
        {
            result |= ModifierKeys.Alt;
        }

        if (Ctrl)
        {
            result |= ModifierKeys.Control;
        }

        if (Shift)
        {
            result |= ModifierKeys.Shift;
        }

        if (Win)
        {
            result |= ModifierKeys.Windows;
        }

        return result;
    }

    /// <summary>
    /// 从浏览器上报的按键构造组合。
    /// </summary>
    /// <param name="win">Win 键按下。</param>
    /// <param name="ctrl">Ctrl 键按下。</param>
    /// <param name="alt">Alt 键按下。</param>
    /// <param name="shift">Shift 键按下。</param>
    /// <param name="code">虚拟键码（来自 <c>KeyboardEvent.keyCode</c>）。</param>
    /// <returns>新建的组合；<paramref name="code"/> 越界时钳到 0。</returns>
    /// <remarks>
    /// 前端只负责把「按了哪些修饰键 + 主键码」原样报上来，**键名与文本一律在宿主算**
    /// —— 这样 <see cref="ToString"/> 与 <see cref="GetKeysList"/> 不存在第二份实现，
    /// 也就不可能与写进 <c>KeyboardValue</c> 的值漂移。
    /// </remarks>
    public static HotkeyCode FromKeyPress(bool win, bool ctrl, bool alt, bool shift, int code)
    {
        return new HotkeyCode
        {
            Win = win,
            Ctrl = ctrl,
            Alt = alt,
            Shift = shift,
            Code = code is > 0 and <= 0xFF ? code : 0,
            Key = string.Empty,
        };
    }

    /// <summary>把虚拟键码翻成键名（供前端「当前按键」逐键展示兜底）。</summary>
    /// <param name="code">虚拟键码。</param>
    public static string DescribeKey(int code)
    {
        if (code <= 0)
        {
            return string.Empty;
        }

        return KeyInterop.KeyFromVirtualKey(code).ToString();
    }

    /// <summary>格式化成两位数以内的 16 进制文本，排障用。</summary>
    public string ToDebugString()
        => string.Create(CultureInfo.InvariantCulture, $"Win={Win} Ctrl={Ctrl} Alt={Alt} Shift={Shift} Code={Code}(0x{Code:X2})");
}
