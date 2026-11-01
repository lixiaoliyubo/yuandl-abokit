// 【模块】Yuandl.Platform/Models/HotkeyCode.cs
// 【前端入口】经宿主桥接 NativeBridge.Home 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Input;

namespace Yuandl.Platform.Models;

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
    /// <summary>
    /// VK_TAB —— 辅助功能快捷键判定用。
    /// </summary>
    private const int VkTab = 0x09;

    /// <summary>
    /// VK_ESCAPE —— Esc。
    /// </summary>
    private const int VkEsc = 0x1B;

    /// <summary>
    /// VK_SPACE —— 空格。
    /// </summary>
    private const int VkSpace = 0x20;

    /// <summary>
    /// VK_LEFT —— 方向键左。
    /// </summary>
    private const int VkLeft = 0x25;

    /// <summary>
    /// VK_UP —— 方向键上。
    /// </summary>
    private const int VkUp = 0x26;

    /// <summary>
    /// VK_RIGHT —— 方向键右。
    /// </summary>
    private const int VkRight = 0x27;

    /// <summary>
    /// VK_DOWN —— 方向键下。
    /// </summary>
    private const int VkDown = 0x28;

    /// <summary>
    /// VK_SNAPSHOT —— Print Screen。
    /// </summary>
    private const int VkPrintScreen = 0x2C;

    /// <summary>
    /// VK_DELETE —— Delete。
    /// </summary>
    private const int VkDel = 0x2E;

    /// <summary>
    /// VK_E —— 字母 E。
    /// </summary>
    private const int VkE = 0x45;

    /// <summary>
    /// VK_B —— 字母 B。
    /// </summary>
    private const int VkB = 0x42;

    /// <summary>
    /// VK_D —— 字母 D。
    /// </summary>
    private const int VkD = 0x44;

    /// <summary>
    /// VK_N —— 字母 N。
    /// </summary>
    private const int VkN = 0x4E;

    /// <summary>
    /// VK_P —— 字母 P。
    /// </summary>
    private const int VkP = 0x50;

    /// <summary>
    /// VK_S —— 字母 S。
    /// </summary>
    private const int VkS = 0x53;

    /// <summary>
    /// VK_T —— 字母 T。
    /// </summary>
    private const int VkT = 0x54;

    /// <summary>
    /// VK_W —— 字母 W。
    /// </summary>
    private const int VkW = 0x57;

    /// <summary>
    /// VK_F1 —— F1。
    /// </summary>
    private const int VkF1 = 0x70;

    /// <summary>
    /// VK_F4 —— F4。
    /// </summary>
    private const int VkF4 = 0x73;

    /// <summary>
    /// Win 键在键列表里的占位值（92 = Windows 键）。
    /// </summary>
    public const int WinKeyPlaceholder = 92;

    /// <summary>
    /// 全局热键要求的**最少按键数**（修饰键 + 主键合计）。
    /// </summary>
    /// <remarks>
    /// 🔴 需求（用户明确要求，2026-10-30）：「快捷键只有两个组合就直接拦截，
    /// 不能这样设置，因为会跟系统冲突，比如 Ctrl+F」。
    /// 两个键的组合（1 修饰键 + 1 主键）几乎必然与某个应用/系统快捷键撞车
    /// （Ctrl+F 查找、Ctrl+W 关标签、Alt+F4 关窗…），而
    /// <see cref="GetSystemReservedReason"/> 的静态名单只覆盖 Windows 自身的
    /// 保留组合，覆盖不了浩如烟海的应用快捷键 —— 干脆把下限抬到 3 个键
    /// （如 Ctrl+Shift+F / Ctrl+Alt+F）。
    /// </remarks>
    public const int MinHotkeyKeyCount = 3;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        // 不设命名策略 → 用属性名原样（PascalCase）
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// 是否使用 Windows 键。
    /// </summary>
    public bool Win { get; set; }

    /// <summary>
    /// 是否使用 Ctrl 键。
    /// </summary>
    public bool Ctrl { get; set; }

    /// <summary>
    /// 是否使用 Alt 键。
    /// </summary>
    public bool Alt { get; set; }

    /// <summary>
    /// 是否使用 Shift 键。
    /// </summary>
    public bool Shift { get; set; }

    /// <summary>
    /// 虚拟键码（<c>0</c> 表示只按了修饰键）。
    /// </summary>
    public int Code { get; set; }

    /// <summary>
    /// JSON 往返用的键名字段，恒为空串。
    /// </summary>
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

    /// <summary>
    /// 写回 <c>Shortcut</c> 列的 JSON 文本（PascalCase，与存量行同形）。
    /// </summary>
    /// <returns>可直接写入数据库列的 JSON 文本。</returns>
    public string ToJson() => JsonSerializer.Serialize(this, WriteOptions);

    /// <summary>
    /// 生成快捷键文本，如 <c>Ctrl + Alt + NumPad3</c>。空组合返回空串。
    /// </summary>
    /// <returns>按 Win → Ctrl → Alt → Shift → 主键顺序拼接的文本；空组合为空串。</returns>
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
    /// <returns>按按下顺序排列的逐键元素；空组合返回空列表。</returns>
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

    /// <summary>
    /// 组合是否有效：含至少一个修饰键、有主键、不是辅助功能键、不占用系统保留快捷键、
    /// 且按键总数不少于 <see cref="MinHotkeyKeyCount"/>。
    /// </summary>
    /// <remarks>
    /// 🔴 需求（用户明确要求）：「快捷键必须以 Windows 键、Ctrl、Alt 或 Shift 开头才有效，
    ///    而且不能占用电脑快捷键」——系统保留组合由 <see cref="IsSystemReservedShortcut"/> 判定。
    /// 🔴 需求（用户明确要求，2026-10-30）：「两个键的组合（如 Ctrl+F）直接拦截」
    ///    —— 见 <see cref="HasTooFewKeys"/>。收进 <see cref="IsValid"/> 是刻意的：
    ///    描述（对话框实时校验）、保存、热键重建三条路径都只认这一个判定，
    ///    不会出现「对话框说无效、重建却注册上了」的漂移。
    /// </remarks>
    /// <returns>可注册为全局热键返回 <c>true</c>。</returns>
    public bool IsValid()
    {
        if (IsAccessibleShortcut())
        {
            return false;
        }

        if (IsSystemReservedShortcut())
        {
            return false;
        }

        if (HasTooFewKeys())
        {
            return false;
        }

        return (Alt || Ctrl || Win || Shift) && Code != 0;
    }

    /// <summary>
    /// 按键总数（修饰键 + 主键）是否少于 <see cref="MinHotkeyKeyCount"/>。
    /// </summary>
    /// <remarks>
    /// 只有「有主键」的组合才谈得上键数（纯修饰键本来就过不了
    /// <see cref="IsValid"/> 的主键门槛）；这里仍按完整定义实现，
    /// 让该方法**单独成立**，描述接口可以区分「键数不足」与笼统的「无效」。
    /// </remarks>
    /// <returns>按键总数少于 <see cref="MinHotkeyKeyCount"/> 返回 <c>true</c>。</returns>
    public bool HasTooFewKeys() =>
        (Alt ? 1 : 0)
            + (Ctrl ? 1 : 0)
            + (Win ? 1 : 0)
            + (Shift ? 1 : 0)
            + (Code > 0 ? 1 : 0)
        < MinHotkeyKeyCount;

    /// <summary>
    /// 是否为空组合（无修饰键、无主键）。
    /// </summary>
    /// <returns>无修饰键且主键码为 0 返回 <c>true</c>。</returns>
    public bool IsEmpty() => !Alt && !Ctrl && !Win && !Shift && Code == 0;

    /// <summary>
    /// 是否为辅助功能快捷键（单独 Tab 或 Shift+Tab）。
    /// </summary>
    /// <remarks>
    /// 这类组合被系统用于焦点切换，不能占用为全局热键。
    /// </remarks>
    /// <returns>单独 Tab 或 Shift+Tab 返回 <c>true</c>。</returns>
    public bool IsAccessibleShortcut()
    {
        return (!Alt && !Ctrl && !Win && Shift && Code == VkTab)
            || (!Alt && !Ctrl && !Win && !Shift && Code == VkTab);
    }

    /// <summary>
    /// 是否占用了 Windows / 系统级保留快捷键。
    /// </summary>
    /// <remarks>
    /// 🔴 需求（用户明确要求）：「不能占用电脑快捷键」。
    /// 见 <see cref="GetSystemReservedReason"/> 的完整说明。
    /// </remarks>
    /// <returns>命中系统保留组合返回 <c>true</c>。</returns>
    public bool IsSystemReservedShortcut() => GetSystemReservedReason() is not null;

    /// <summary>
    /// 取该组合被系统占用的**原因标识**（<see langword="null"/> = 没被占用）。
    /// </summary>
    /// <returns>一个稳定的英文标识（如 <c>taskManager</c>）—— 前端据此查词条渲染，宿主**不回传成品文案**（与「键名换算只有宿主一份实现」同一原则：可枚举的原因标识放宿主，界面文案放 i18n 词条）。</returns>
    /// <remarks>
    /// <para>
    /// 🔴 需求（用户明确要求）：「不能占用电脑快捷键」。
    /// 注册全局热键时若目标组合已被系统占用，<c>RegisterHotKey</c> 会返回
    /// <c>ERROR_HOTKEY_ALREADY_REGISTERED (1409)</c>，热键**静默失效** ——
    /// 用户设了却没反应，且没有任何提示。这里就是那道「设之前先拦一道」的闸。
    /// </para>
    /// <para>
    /// 🔴 这里列的是**Windows 自身的系统级保留组合**（Win 键系列、Ctrl+Shift+Esc、
    /// Alt+Tab、Ctrl+Alt+Del 等），不是应用内部快捷键 ——
    /// 应用内部重复由「快捷键重复」判定（见 <c>HomeSetShortcut</c>）负责。
    /// </para>
    /// <para>
    /// ⚠️ 名单是**保守**的：只列「一定会被系统占用」的组合。
    /// 少列一个的后果是热键注册失败（用户能在保存时看到提示）；
    /// 多列一个的后果是用户设不了某个本来能用的组合（更糟）——
    /// 所以宁可漏，不可多。
    /// </para>
    /// <para>
    /// 🔴 <b>不是所有「别的程序占用」都能静态判定</b>：某个第三方 App 抢先注册了
    /// <c>Ctrl+Alt+K</c>，静态名单无从得知。那一类由**注册期真值探测**兜底
    /// （见 <c>NativeBridge.Home</c> 的试注册逻辑）—— 两层互补，缺一不可。
    /// </para>
    /// </remarks>
    public string? GetSystemReservedReason()
    {
        if (Code <= 0)
        {
            // 还没按主键，谈不上占用
            return null;
        }

        // 规则一：精确匹配表（修饰键集合 + 主键都必须完全一致）
        //    🔴 顺序很重要：**先查表再查通则**。
        //    通则（Win + 单键）会把 Win+Esc / Win+Tab / Win+Space 一并吞掉，
        //    原因就退化成了「Windows 系统功能」—— 表里更精确的说法会变成死条目。
        if (SystemReservedCombos.TryGetValue(Signature(ModifierBits(), Code), out string? reason))
        {
            return reason;
        }

        // 规则二：Win + 方向键（带任何修饰键）——窗口贴靠 / 虚拟桌面切换
        //   Win+← / Win+→ / Win+↑ / Win+↓ / Win+Ctrl+← …
        if (Win && Code is >= VkLeft and <= VkDown)
        {
            return ReasonSnapLayout;
        }

        // 规则三：Win + 单个主键（没有第二个修饰键）——Windows shell 全占
        //   Win+E 资源管理器 / Win+R 运行 / Win+D 桌面 / Win+L 锁屏 / Win+I 设置 /
        //   Win+S 搜索 / Win+X 关机菜单 / Win+1..9 任务栏切换 …
        if (Win && !Ctrl && !Alt && !Shift)
        {
            return ReasonWinShell;
        }

        return null;
    }

    /// <summary>
    /// 取当前修饰键的位标志（组合签名用；与 Win32 <c>MOD_*</c> 无关，只是内部编码）。
    /// </summary>
    /// <returns>Ctrl / Alt / Shift / Win 对应的位标志按位或结果。</returns>
    private int ModifierBits()
    {
        int bits = 0;

        if (Ctrl)
        {
            bits |= ModCtrl;
        }

        if (Alt)
        {
            bits |= ModAlt;
        }

        if (Shift)
        {
            bits |= ModShift;
        }

        if (Win)
        {
            bits |= ModWin;
        }

        return bits;
    }

    /// <summary>
    /// 把「修饰键位标志 + 主键码」拼成一个可放进字典的签名。
    /// </summary>
    /// <remarks>
    /// 高 32 位放修饰键、低 32 位放主键 —— 两者都不可能相互干扰，
    /// 因此一个 <see cref="long"/> 就能唯一表示一个组合。
    /// </remarks>
    /// <param name="modifiers">修饰键位标志。</param>
    /// <param name="virtualKey">主键虚拟键码。</param>
    /// <returns>高 32 位为修饰键、低 32 位为主键的组合签名。</returns>
    private static long Signature(int modifiers, int virtualKey) => ((long)modifiers << 32) | (uint)virtualKey;

    // 系统保留组合的原因标识（前端据此查 i18n 词条）

    /// <summary>
    /// 原因标识：Windows 安全序列（Ctrl+Alt+Del）。
    /// </summary>
    public const string ReasonSafeSequence = "safeSequence";

    /// <summary>
    /// 原因标识：系统任务管理器（Ctrl+Shift+Esc）。
    /// </summary>
    public const string ReasonTaskManager = "taskManager";

    /// <summary>
    /// 原因标识：开始菜单（Ctrl+Esc）。
    /// </summary>
    public const string ReasonStartMenu = "startMenu";

    /// <summary>
    /// 原因标识：窗口 / 任务切换（Alt+Tab）。
    /// </summary>
    public const string ReasonSwitchWindow = "switchWindow";

    /// <summary>
    /// 原因标识：取消当前菜单（Alt+Esc）。
    /// </summary>
    public const string ReasonCancelMenu = "cancelMenu";

    /// <summary>
    /// 原因标识：关闭窗口（Alt+F4 / Win+Esc）。
    /// </summary>
    public const string ReasonCloseWindow = "closeWindow";

    /// <summary>
    /// 原因标识：任务视图（Win+Tab）。
    /// </summary>
    public const string ReasonTaskView = "taskView";

    /// <summary>
    /// 原因标识：输入法切换（Win+Space）。
    /// </summary>
    public const string ReasonInputMethod = "inputMethod";

    /// <summary>
    /// 原因标识：关闭标签页（Ctrl+W / Ctrl+F4）。
    /// </summary>
    public const string ReasonCloseTab = "closeTab";

    /// <summary>
    /// 原因标识：浏览器重开最近标签页（Ctrl+Shift+T）。
    /// </summary>
    public const string ReasonBrowserReopenTab = "browserReopenTab";

    /// <summary>
    /// 原因标识：浏览器隐身窗口（Ctrl+Shift+N）。
    /// </summary>
    public const string ReasonBrowserIncognito = "browserIncognito";

    /// <summary>
    /// 原因标识：浏览器搜索栏（Ctrl+Shift+E）。
    /// </summary>
    public const string ReasonBrowserSearch = "browserSearch";

    /// <summary>
    /// 原因标识：系统截图（Win+Shift+S / Win+Alt+PrintScreen）。
    /// </summary>
    public const string ReasonScreenshot = "screenshot";

    /// <summary>
    /// 原因标识：打开文件资源管理器（Win+Shift+E）。
    /// </summary>
    public const string ReasonOpenExplorer = "openExplorer";

    /// <summary>
    /// 原因标识：新建虚拟桌面（Win+Ctrl+D）。
    /// </summary>
    public const string ReasonVirtualDesktop = "virtualDesktop";

    /// <summary>
    /// 原因标识：新建通知（Win+Ctrl+N）。
    /// </summary>
    public const string ReasonNotification = "notification";

    /// <summary>
    /// 原因标识：重置显卡驱动（Win+Ctrl+Shift+B）。
    /// </summary>
    public const string ReasonGraphicsReset = "graphicsReset";

    /// <summary>
    /// 原因标识：投影模式（Win+Alt+P）。
    /// </summary>
    public const string ReasonProjectMode = "projectMode";

    /// <summary>
    /// 原因标识：Windows 保留组合（Win + 单键）。
    /// </summary>
    public const string ReasonWinShell = "winShell";

    /// <summary>
    /// 原因标识：窗口贴靠布局（Win + 方向键）。
    /// </summary>
    public const string ReasonSnapLayout = "snapLayout";

    /// <summary>
    /// 原因标识：帮助键（F1，系统级）。
    /// </summary>
    public const string ReasonHelp = "help";

    // 组合签名用的修饰键位标志（仅内部编码，与 Win32 MOD_* 无关）

    private const int ModCtrl = 0x01;
    private const int ModAlt = 0x02;
    private const int ModShift = 0x04;
    private const int ModWin = 0x08;

    /// <summary>
    /// 系统级保留组合的精确匹配表：签名 → 原因标识。
    /// </summary>
    /// <remarks>
    /// 🔴 「修饰键集合必须完全一致」：<c>Ctrl+Shift+Esc</c> 被占用，
    /// 但 <c>Ctrl+Alt+Shift+Esc</c>（多按一个 Alt）系统并不拦 —— 所以不能用
    /// 「包含关系」判定，只能用精确签名。
    /// </remarks>
    private static readonly Dictionary<long, string> SystemReservedCombos = new()
    {
        // 安全序列与任务管理器（系统级，拦不住）
        [Signature(ModCtrl | ModAlt, VkDel)] = ReasonSafeSequence,
        [Signature(ModCtrl | ModShift, VkEsc)] = ReasonTaskManager,
        [Signature(ModCtrl | ModShift | ModWin, VkEsc)] = ReasonTaskManager,

        // 开始菜单 / 窗口与任务切换
        [Signature(ModCtrl, VkEsc)] = ReasonStartMenu,
        [Signature(ModAlt, VkTab)] = ReasonSwitchWindow,
        [Signature(ModAlt | ModWin, VkTab)] = ReasonSwitchWindow,
        [Signature(ModAlt, VkEsc)] = ReasonCancelMenu,
        [Signature(ModAlt, VkF4)] = ReasonCloseWindow,
        [Signature(ModWin, VkEsc)] = ReasonCloseWindow,
        [Signature(ModWin, VkTab)] = ReasonTaskView,
        [Signature(ModWin, VkSpace)] = ReasonInputMethod,

        // 关闭标签页 / 文档（几乎所有应用都占）
        [Signature(ModCtrl, VkF4)] = ReasonCloseTab,
        [Signature(ModCtrl, VkW)] = ReasonCloseTab,
        [Signature(ModCtrl | ModShift, VkW)] = ReasonCloseWindow,

        // 浏览器通用组合
        [Signature(ModCtrl | ModShift, VkT)] = ReasonBrowserReopenTab,
        [Signature(ModCtrl | ModShift, VkN)] = ReasonBrowserIncognito,
        [Signature(ModCtrl | ModShift, VkE)] = ReasonBrowserSearch,

        // 单键帮助（F1 本身就是系统级帮助键）
        [Signature(0, VkF1)] = ReasonHelp,

        // Win 键 + 其他修饰键（Windows 10/11 保留）
        [Signature(ModShift | ModWin, VkS)] = ReasonScreenshot,
        [Signature(ModShift | ModWin, VkE)] = ReasonOpenExplorer,
        [Signature(ModCtrl | ModWin, VkD)] = ReasonVirtualDesktop,
        [Signature(ModCtrl | ModWin, VkN)] = ReasonNotification,
        [Signature(ModCtrl | ModShift | ModWin, VkB)] = ReasonGraphicsReset,
        [Signature(ModAlt | ModWin, VkD)] = ReasonSnapLayout,
        [Signature(ModAlt | ModWin, VkP)] = ReasonProjectMode,
        [Signature(ModAlt | ModWin, VkPrintScreen)] = ReasonScreenshot,
    };

    /// <summary>
    /// 是否应提示「Alt Gr 可能干扰」。
    /// </summary>
    /// <remarks>
    /// 判定规则：含 Ctrl 且含 Alt 且**不含 Win** 且已按下主键。
    /// （Alt Gr 在 Windows 上就是 Ctrl+Alt，与热键冲突。）
    /// </remarks>
    /// <returns>需提示 Alt Gr 干扰返回 <c>true</c>。</returns>
    public bool ShouldWarnAltGr() => Ctrl && Alt && !Win && Code > 0;

    /// <summary>
    /// 转成 Win32 热键注册用的修饰键标志；无修饰键时返回 <see cref="ModifierKeys.None"/>。
    /// </summary>
    /// <returns>可用于 <c>RegisterHotKey</c> 的修饰键组合。</returns>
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

    /// <summary>
    /// 把虚拟键码翻成键名（供前端「当前按键」逐键展示兜底）。
    /// </summary>
    /// <param name="code">虚拟键码。</param>
    /// <returns>键名文本；键码非正数时返回空串。</returns>
    public static string DescribeKey(int code)
    {
        if (code <= 0)
        {
            return string.Empty;
        }

        return KeyInterop.KeyFromVirtualKey(code).ToString();
    }

    /// <summary>
    /// 格式化成两位数以内的 16 进制文本，排障用。
    /// </summary>
    /// <returns>含四个修饰键状态与键码（十进制 + 两位十六进制）的单行文本。</returns>
    public string ToDebugString()
        => string.Create(CultureInfo.InvariantCulture, $"Win={Win} Ctrl={Ctrl} Alt={Alt} Shift={Shift} Code={Code}(0x{Code:X2})");
}
