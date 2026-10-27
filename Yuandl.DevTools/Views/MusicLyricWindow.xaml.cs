using System.Windows;
using System.Windows.Input;
using Yuandl.DevTools.Services.Music;
using Yuandl.Extensions.Services.Shell;

namespace Yuandl.DevTools.Views;

/// <summary>
/// 桌面歌词窗 —— 置顶透明悬浮窗，逐行显示当前歌词。
/// </summary>
/// <remarks>
/// <para>
/// 这是用户点名增强的"桌面歌词"。形态取桌面歌词的通用做法：
/// 无边框、透明、置顶、可拖动、白字黑影；关闭钮仅悬停时出现。
/// </para>
/// <para>
/// 🔴 本窗口<b>不做鼠标穿透</b>（与 GIF 覆盖层相反）—— 歌词窗需要可拖动；
/// 位置记忆仅在本次会话内（不入库，避免为窗口位置扩列）。
/// </para>
/// </remarks>
public partial class MusicLyricWindow : Window
{
    private readonly MusicPlayerSession _session;

    public MusicLyricWindow(MusicPlayerSession session)
    {
        InitializeComponent();
        _session = session;
        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        LyricText.Text = NativeShellText.Current.LyricEmpty;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        MouseEnter += (_, _) => CloseButton.Visibility = Visibility.Visible;
        MouseLeave += (_, _) => CloseButton.Visibility = Visibility.Hidden;
        Loaded += (_, _) =>
        {
            // 默认停靠工作区底部居中（首次显示时定位一次，之后随用户拖动）
            var workArea = SystemParameters.WorkArea;
            Left = (workArea.Right - Width) / 2;
            Top = workArea.Bottom - Height - 40;
        };
    }

    /// <summary>
    /// 会话每帧推送的歌词行。
    /// </summary>
    public void UpdateState(MusicSnapshot s) => LyricText.Text = s.LyricLine;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => _session.ToggleLyric();
}
