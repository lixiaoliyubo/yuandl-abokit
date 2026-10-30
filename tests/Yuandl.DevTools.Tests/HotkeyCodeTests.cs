using Xunit;
using Yuandl.Platform.Models;

namespace Yuandl.DevTools.Tests;

/// <summary>
/// 快捷键规则单测（方案第 13 条 13.4）。
/// </summary>
/// <remarks>
/// 覆盖三类约束：
/// <list type="bullet">
///   <item>至少一个修饰键 + 主键（只按字母不算快捷键）；</item>
///   <item>Tab / Shift+Tab 属于辅助功能键，不接收；</item>
///   <item>系统保留组合（Win+E / Win+Shift+S / Alt+Tab / Ctrl+Alt+Del）不可占用。</item>
/// </list>
/// </remarks>
public class HotkeyCodeTests
{
    /// <summary>
    /// 虚拟键码：A。
    /// </summary>
    private const int VkA = 0x41;

    /// <summary>
    /// 虚拟键码：K。
    /// </summary>
    private const int VkK = 0x4B;

    /// <summary>
    /// 虚拟键码：Tab。
    /// </summary>
    private const int VkTab = 0x09;

    /// <summary>
    /// 虚拟键码：Delete。
    /// </summary>
    private const int VkDelete = 0x2E;

    /// <summary>
    /// 只按字母（无修饰键）不是有效快捷键。
    /// </summary>
    [Fact]
    public void SingleKeyWithoutModifier_IsInvalid()
    {
        var hotkey = new HotkeyCode { Code = VkA };

        Assert.False(hotkey.IsValid());
    }

    /// <summary>
    /// 🔴 两个键的组合（Shift+A）键数不足下限，直接判无效。
    /// </summary>
    /// <remarks>
    /// 需求（用户明确要求，2026-10-30）：「两个键的组合（如 Ctrl+F）直接拦截，
    /// 会跟系统冲突」。键数不足 ≠ 被系统占用，两者提示口径不同。
    /// </remarks>
    [Fact]
    public void TwoKeyCombo_IsInvalid_TooFewKeys()
    {
        var hotkey = new HotkeyCode { Shift = true, Code = VkA };

        Assert.True(hotkey.HasTooFewKeys());
        Assert.False(hotkey.IsValid());
        Assert.False(hotkey.IsSystemReservedShortcut());
    }

    /// <summary>
    /// Ctrl+Shift+K 是有效组合。
    /// </summary>
    [Fact]
    public void CtrlShiftPlusK_IsValid()
    {
        var hotkey = new HotkeyCode { Ctrl = true, Shift = true, Code = VkK };

        Assert.True(hotkey.IsValid());
    }

    /// <summary>
    /// Win+E 被系统占用（资源管理器）。
    /// </summary>
    [Fact]
    public void WinPlusE_IsSystemReserved()
    {
        var hotkey = new HotkeyCode { Win = true, Code = 0x45 };

        Assert.True(hotkey.IsSystemReservedShortcut());
    }

    /// <summary>
    /// Win+Shift+S 被系统占用（截图）。
    /// </summary>
    [Fact]
    public void WinShiftPlusS_IsSystemReserved()
    {
        var hotkey = new HotkeyCode { Win = true, Shift = true, Code = 0x53 };

        Assert.True(hotkey.IsSystemReservedShortcut());
    }

    /// <summary>
    /// Alt+Tab 被系统占用（任务切换）。
    /// </summary>
    [Fact]
    public void AltPlusTab_IsSystemReserved()
    {
        var hotkey = new HotkeyCode { Alt = true, Code = VkTab };

        Assert.True(hotkey.IsSystemReservedShortcut());
    }

    /// <summary>
    /// Ctrl+Alt+Del 被系统占用（安全界面）。
    /// </summary>
    [Fact]
    public void CtrlAltPlusDelete_IsSystemReserved()
    {
        var hotkey = new HotkeyCode { Ctrl = true, Alt = true, Code = VkDelete };

        Assert.True(hotkey.IsSystemReservedShortcut());
    }

    /// <summary>
    /// Tab 与 Shift+Tab 属于辅助功能键，不可作为快捷键。
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TabShortcuts_AreInvalid(bool withShift)
    {
        var hotkey = new HotkeyCode { Shift = withShift, Code = VkTab };

        Assert.False(hotkey.IsValid());
    }

    /// <summary>
    /// 空组合被识别为空快捷键。
    /// </summary>
    [Fact]
    public void EmptyHotkey_IsEmpty()
    {
        var hotkey = new HotkeyCode();

        Assert.True(hotkey.IsEmpty());
    }
}
