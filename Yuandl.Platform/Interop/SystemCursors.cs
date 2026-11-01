// 【模块】Yuandl.Platform/Interop/SystemCursors.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）
using System.IO;
using Microsoft.Win32;

namespace Yuandl.Platform.Interop;

/// <summary>
/// 取色期间把系统光标换成"吸管"。
/// </summary>
/// <remarks>
/// <para>
/// <b>做法</b>：把
/// <c>HKCU\Control Panel\Cursors</c> 下的 <c>Arrow</c> / <c>IBeam</c> 指向自带的
/// <c>colorPicker.cur</c>，再广播 <c>SPI_SETCURSORS</c> 让系统立刻重载；
/// 结束后写回备份值。之所以不做成"只在宿主窗口上换光标"，
/// 是因为取色时鼠标其实在**别的进程**的窗口上，只有改系统设置才能让光标跟着变。
/// </para>
/// <para>
/// 🔴 <b>这是对用户系统的持久化修改</b>：正常路径靠 <see cref="Restore"/> 还原，
/// 异常/强杀路径下注册表里会残留自带的吸管光标。为此：
/// ① 备份值只在首次写入前读取（之后不再覆盖）；
/// ② 备份为空（原值本就缺失）时，还原退化为写回系统默认光标路径，
/// 避免"写完空串 → 光标消失"这种更糟的结果。
/// </para>
/// </remarks>
internal static class SystemCursors
{
    /// <summary>
    /// 光标注册表根路径（当前用户）。
    /// </summary>
    private const string CursorsRegistryPath = @"HKEY_CURRENT_USER\Control Panel\Cursors";

    /// <summary>
    /// 箭头光标对应的注册表值名。
    /// </summary>
    private const string ArrowValueName = "Arrow";

    /// <summary>
    /// 文本（I 形）光标对应的注册表值名。
    /// </summary>
    private const string IBeamValueName = "IBeam";

    /// <summary>
    /// <c>SPI_SETCURSORS</c>
    /// </summary>
    private const uint SpiSetCursors = 0x0057;

    /// <summary>
    /// <c>SPIF_SENDCHANGE</c> —— 不带它的话变更不会立即生效。
    /// </summary>
    private const uint SpifSendChange = 0x02;

    /// <summary>
    /// 保护备份值与写入过程的互斥锁。
    /// </summary>
    private static readonly object Gate = new();

    /// <summary>
    /// 首次替换前的 <c>Arrow</c> 原值；<c>null</c> 表示尚未备份。
    /// </summary>
    private static string? _originalArrow;
    /// <summary>
    /// 首次替换前的 <c>IBeam</c> 原值；<c>null</c> 表示尚未备份。
    /// </summary>
    private static string? _originalIBeam;

    /// <summary>
    /// 是否处于"已替换"状态（用于幂等与安全还原）。
    /// </summary>
    public static bool IsApplied { get; private set; }

    /// <summary>
    /// 把系统箭头/文本光标换成指定文件。文件不存在时不做任何事（返回 <see langword="false"/>）。
    /// </summary>
    /// <param name="cursorFilePath">自定义光标文件的绝对路径（.cur）。</param>
    /// <returns>写入并广播成功时为 <c>true</c>；文件不存在或写注册表失败时为 <c>false</c>。</returns>
    public static bool TryApply(string cursorFilePath)
    {
        if (!File.Exists(cursorFilePath))
        {
            AppLog.Info($"[取色] 光标文件不存在，跳过替换：{cursorFilePath}");
            return false;
        }

        lock (Gate)
        {
            Backup();

            try
            {
                Write(ArrowValueName, cursorFilePath);
                Write(IBeamValueName, cursorFilePath);

                // 每写一个值就广播一次；两次写的最终状态一致，合并成一次即可。
                Broadcast();

                IsApplied = true;
                return true;
            }
            catch (Exception ex)
            {
                // 改系统光标属于"锦上添花"，失败不能影响取色本身
                AppLog.Info($"[取色] 替换系统光标失败：{ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// 还原系统光标（幂等；未替换过时是空操作）。
    /// </summary>
    public static void Restore()
    {
        lock (Gate)
        {
            if (!IsApplied)
            {
                return;
            }

            try
            {
                Write(ArrowValueName, ResolveFallback(_originalArrow, "aero_arrow.cur"));
                Write(IBeamValueName, ResolveFallback(_originalIBeam, "aero_ibeam.cur"));
                Broadcast();
            }
            catch (Exception ex)
            {
                AppLog.Info($"[取色] 还原系统光标失败：{ex.Message}");
            }
            finally
            {
                IsApplied = false;
            }
        }
    }

    /// <summary>
    /// 首次替换前记录原值（只在为空时读取，避免把"我们写的值"当成原值）。
    /// </summary>
    private static void Backup()
    {
        if (_originalArrow is null)
        {
            _originalArrow = Read(ArrowValueName);
        }

        if (_originalIBeam is null)
        {
            _originalIBeam = Read(IBeamValueName);
        }
    }

    /// <summary>
    /// 原值缺失时退回系统默认光标路径；再取不到就返回原值（<c>Write</c> 会跳过空串）。
    /// </summary>
    /// <param name="original">备份的原值，可为 <c>null</c>。</param>
    /// <param name="defaultFileName">系统光标目录下的默认文件名，如 <c>aero_arrow.cur</c>。</param>
    /// <returns>可写回的路径；原值与默认文件都不存在时返回空串。</returns>
    private static string ResolveFallback(string? original, string defaultFileName)
    {
        if (!string.IsNullOrWhiteSpace(original))
        {
            return original;
        }

        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "..", "cursors", defaultFileName);

        fallback = Path.GetFullPath(fallback);
        return File.Exists(fallback) ? fallback : string.Empty;
    }

    /// <summary>
    /// 读取光标注册表值。
    /// </summary>
    /// <param name="valueName">注册表值名（<c>Arrow</c> / <c>IBeam</c>）。</param>
    /// <returns>路径原文；值不存在时返回空串。</returns>
    private static string Read(string valueName) =>
        Registry.GetValue(CursorsRegistryPath, valueName, null) as string ?? string.Empty;

    /// <summary>
    /// 写光标注册表值（空串直接跳过，避免写坏设置）。
    /// </summary>
    /// <param name="valueName">注册表值名（<c>Arrow</c> / <c>IBeam</c>）。</param>
    /// <param name="value">要写入的光标文件路径。</param>
    private static void Write(string valueName, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        Registry.SetValue(CursorsRegistryPath, valueName, value);
    }

    /// <summary>
    /// 广播 <c>SPI_SETCURSORS</c>，让系统立即重载光标设置。
    /// </summary>
    private static void Broadcast() =>
        NativeMethods.SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, SpifSendChange);
}
