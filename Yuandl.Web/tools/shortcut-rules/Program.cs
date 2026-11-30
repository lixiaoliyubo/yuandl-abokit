using Yuandl.Platform.Models;

// 临时验证程序：把 HotkeyCode 的「系统保留组合」规则跑一遍期望表。
// 期望表覆盖系统保留组合的三条判定规则。

int passed = 0;
int failed = 0;

void Check(string label, bool win, bool ctrl, bool alt, bool shift, int code, bool expectReserved, string? expectReason)
{
    HotkeyCode hk = HotkeyCode.FromKeyPress(win, ctrl, alt, shift, code);
    string? reason = hk.GetSystemReservedReason();
    bool reserved = reason is not null;
    bool ok = reserved == expectReserved && (expectReason is null || reason == expectReason);

    if (ok)
    {
        passed++;
    }
    else
    {
        failed++;
        Console.WriteLine($"❌ {label}  期望 reserved={expectReserved}/{expectReason ?? "-"}  实际 reserved={reserved}/{reason ?? "-"}");
    }
}

// ---- 规则一：Win + 单键 → 全保留 ----
Check("Win+E", true, false, false, false, 0x45, true, HotkeyCode.ReasonWinShell);
Check("Win+R", true, false, false, false, 0x52, true, HotkeyCode.ReasonWinShell);
Check("Win+D", true, false, false, false, 0x44, true, HotkeyCode.ReasonWinShell);
Check("Win+L", true, false, false, false, 0x4C, true, HotkeyCode.ReasonWinShell);
Check("Win+1", true, false, false, false, 0x31, true, HotkeyCode.ReasonWinShell);
Check("Win+Space", true, false, false, false, 0x20, true, HotkeyCode.ReasonInputMethod);

// ---- 规则二：Win + 方向键（带别的修饰键也算）→ 保留 ----
Check("Win+←", true, false, false, false, 0x25, true, HotkeyCode.ReasonSnapLayout);
Check("Win+Ctrl+→", true, true, false, false, 0x27, true, HotkeyCode.ReasonSnapLayout);

// ---- 规则三：精确匹配表 ----
Check("Ctrl+Shift+Esc", false, true, false, true, 0x1B, true, HotkeyCode.ReasonTaskManager);
Check("Ctrl+Alt+Del", false, true, true, false, 0x2E, true, HotkeyCode.ReasonSafeSequence);
Check("Ctrl+Esc", false, true, false, false, 0x1B, true, HotkeyCode.ReasonStartMenu);
Check("Alt+Tab", false, false, true, false, 0x09, true, HotkeyCode.ReasonSwitchWindow);
Check("Alt+Esc", false, false, true, false, 0x1B, true, HotkeyCode.ReasonCancelMenu);
Check("Alt+F4", false, false, true, false, 0x73, true, HotkeyCode.ReasonCloseWindow);
Check("Win+Esc", true, false, false, false, 0x1B, true, HotkeyCode.ReasonCloseWindow);
Check("Win+Tab", true, false, false, false, 0x09, true, HotkeyCode.ReasonTaskView);
Check("Ctrl+W", false, true, false, false, 0x57, true, HotkeyCode.ReasonCloseTab);
Check("Ctrl+F4", false, true, false, false, 0x73, true, HotkeyCode.ReasonCloseTab);
Check("Ctrl+Shift+T", false, true, false, true, 0x54, true, HotkeyCode.ReasonBrowserReopenTab);
Check("Ctrl+Shift+N", false, true, false, true, 0x4E, true, HotkeyCode.ReasonBrowserIncognito);
Check("Ctrl+Shift+E", false, true, false, true, 0x45, true, HotkeyCode.ReasonBrowserSearch);
Check("Win+Shift+S", true, false, false, true, 0x53, true, HotkeyCode.ReasonScreenshot);
Check("Win+Ctrl+D", true, true, false, false, 0x44, true, HotkeyCode.ReasonVirtualDesktop);
Check("Win+Ctrl+Shift+B", true, true, false, true, 0x42, true, HotkeyCode.ReasonGraphicsReset);
Check("Win+Alt+P", true, false, true, false, 0x50, true, HotkeyCode.ReasonProjectMode);
Check("F1", false, false, false, false, 0x70, true, HotkeyCode.ReasonHelp);

// ---- 必须放行的普通组合（不能误杀！）----
Check("Ctrl+D", false, true, false, false, 0x44, false, null);
Check("Ctrl+C", false, true, false, false, 0x43, false, null);
Check("Ctrl+V", false, true, false, false, 0x56, false, null);
Check("Ctrl+Shift+S", false, true, false, true, 0x53, false, null);
Check("Ctrl+Alt+K", false, true, true, false, 0x4B, false, null);
Check("Alt+Shift+S", false, false, true, true, 0x53, false, null);
Check("Ctrl+Alt+Shift+Esc（多按一个修饰键 → 系统不拦）", false, true, true, true, 0x1B, false, null);
Check("Win+Ctrl+Alt+K（Win 带三键 → 系统不拦）", true, true, true, false, 0x4B, false, null);
Check("Win+Shift+方向键以外的 Win+Shift+字母", true, false, false, true, 0x5A, false, null);

// ---- 辅助功能键（Tab / Shift+Tab）----
Check("Tab", false, false, false, false, 0x09, false, null);
Check("Shift+Tab", false, false, false, true, 0x09, false, null);

// ---- 有效性：必须带修饰键 + 主键 ----
HotkeyCode bare = HotkeyCode.FromKeyPress(false, false, false, false, 0x44);
if (bare.IsValid()) { failed++; Console.WriteLine("❌ 裸键 D 不该有效"); } else { passed++; }

HotkeyCode modOnly = HotkeyCode.FromKeyPress(false, true, false, false, 0);
if (modOnly.IsValid()) { failed++; Console.WriteLine("❌ 只按 Ctrl 不该有效"); } else { passed++; }

HotkeyCode twoKeys = HotkeyCode.FromKeyPress(false, true, false, false, 0x44);
if (twoKeys.IsValid()) { failed++; Console.WriteLine("❌ 仅两个键的 Ctrl+D 不该有效（下限 3 键）"); } else { passed++; }

HotkeyCode good = HotkeyCode.FromKeyPress(false, true, false, true, 0x44);
if (!good.IsValid()) { failed++; Console.WriteLine("❌ Ctrl+Shift+D 该有效"); } else { passed++; }

HotkeyCode reserved = HotkeyCode.FromKeyPress(false, true, false, true, 0x1B);
if (reserved.IsValid()) { failed++; Console.WriteLine("❌ Ctrl+Shift+Esc 不该有效"); } else { passed++; }

Console.WriteLine($"\n通过 {passed} 项，失败 {failed} 项");
return failed == 0 ? 0 : 1;
