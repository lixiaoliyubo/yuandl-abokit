using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Yuandl.DevTools.Services.Music;
using Yuandl.Entity.Enums;

namespace Yuandl.DevTools.Views;

/// <summary>
/// 音乐小窗口 —— 复刻旧 <c>MusicWindow</c> 的悬浮迷你播放器。
/// </summary>
/// <remarks>
/// <para>
/// 与旧版逐项对应：320×100 无边框置顶悬浮窗、左侧 75px 圆形进度、
/// 右侧"歌曲信息 ⇄ 悬浮控制"悬停切换、可拖动、右上角关闭、
/// 默认停靠工作区右上角（<c>SystemParameters.WorkArea</c>）。
/// 旧版 <c>ui:Arc</c> 是 WPF UI 库控件，宿主侧禁第三方 UI —— 这里用
/// <see cref="Path"/> + <see cref="ArcSegment"/> 手绘等价弧线。
/// </para>
/// <para>
/// <b>播放能力全部来自 <see cref="MusicPlayerSession"/></b>（旧版 MediaElement 藏在本窗口里，
/// 窗口一关播放就断；现在引擎与会话独立于窗口存活，关小窗不影响播放）。
/// </para>
/// </remarks>
public partial class MusicMiniWindow : Window
{
    private readonly MusicPlayerSession _session;

    public MusicMiniWindow(MusicPlayerSession session)
    {
        InitializeComponent();
        _session = session;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        MouseEnter += (_, _) => ShowControls(show: true);
        MouseLeave += (_, _) => ShowControls(show: false);
        Loaded += (_, _) =>
        {
            // 旧版首次加载停靠工作区右上角
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Right - Width - 8;
            Top = 10;
        };
    }

    /// <summary>会话每帧推送的状态（含播放位置）。</summary>
    public void UpdateState(MusicSnapshot s)
    {
        SongNameText.Text = s.Active ? s.SongName : "未在播放";
        AuthorText.Text = s.Author;
        TimeText.Text = FormatTime(s.PositionSeconds);
        PlayIcon.Text = s.Playing ? "\uE769" : "\uE768"; // Pause / Play

        // 当前歌词行（用户 2026-10-11 需求）：有带时间戳歌词才显示，无则整行折叠不占位
        bool showLyric = s.Active && s.HasLyric && !string.IsNullOrWhiteSpace(s.LyricLine);
        LyricText.Text = showLyric ? s.LyricLine : string.Empty;
        LyricText.Visibility = showLyric ? Visibility.Visible : Visibility.Collapsed;

        // 播放模式（旧 SetPlayModelStat 的图标与文案映射）
        (string glyph, string text) = s.Mode switch
        {
            nameof(PlayModelEnum.ListLoop) => ("\uE8EE", "列表循环"),
            nameof(PlayModelEnum.SimpleLoop) => ("\uEC57", "单曲循环"),
            nameof(PlayModelEnum.RandomPlay) => ("\uE8B1", "随机循环"),
            _ => ("\uE90B", "顺序循环"),
        };
        ModeIcon.Text = glyph;
        ModeToolTip.Content = text;

        UpdateArc(s.TotalSeconds > 0 ? Math.Clamp(s.PositionSeconds / s.TotalSeconds, 0, 1) : 0);
    }

    private void ShowControls(bool show)
    {
        SongInfo.Visibility = show ? Visibility.Hidden : Visibility.Visible;
        SongControl.Visibility = show ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>
    /// 画进度弧：起点 12 点钟方向，顺时针扫 <c>fraction × 360°</c>。
    /// </summary>
    private void UpdateArc(double fraction)
    {
        // 圆盘 76px、边框 1px → 内容区 74px，圆心 (37,37)，弧半径 34.5 距环内缘留 2px 余量
        const double cx = 37, cy = 37, r = 34.5;
        if (fraction <= 0)
        {
            ArcProgress.Data = Geometry.Empty;
            return;
        }

        double radians = (Math.PI / 180) * (-90 + 360 * Math.Min(fraction, 1));
        var end = new Point(cx + r * Math.Cos(radians), cy + r * Math.Sin(radians));
        var start = new Point(cx, cy - r);

        var figure = new PathFigure(start, [new ArcSegment(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true)], false);
        ArcProgress.Data = new PathGeometry([figure]);
    }

    private static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.ToString(@"mm\:ss");
    }

    // ---- 按钮回调（会话方法内部已含状态推送；播放操作是异步 DB 访问，async void 由这里兜异常） ----

    private async void ModeButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => Task.FromResult(_session.CycleMode()));

    private async void PrevButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => _session.PreviousAsync());

    private async void PlayButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => _session.TogglePlayAsync());

    private async void NextButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => _session.NextAsync());

    private void LyricButton_Click(object sender, RoutedEventArgs e) => _session.ToggleLyric();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => _session.ToggleMini();

    private async Task SafeAsync(Func<Task<MusicSnapshot>> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            // 小窗口没有通知服务，错误直接显示在歌名行（下一帧状态推送会覆盖回来）
            SongNameText.Text = ex.Message;
        }
    }
}
