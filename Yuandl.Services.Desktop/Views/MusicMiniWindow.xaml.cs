// 【模块】Yuandl.Services.Desktop/Views/MusicMiniWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Yuandl.Services.Desktop.Music;
using Yuandl.Platform.Shell;
using Yuandl.Entity.Enums;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 音乐小窗口 —— 悬浮迷你播放器。
/// </summary>
/// <remarks>
/// <para>
/// 结构：320×100 无边框置顶悬浮窗、左侧 75px 圆形进度、
/// 右侧"歌曲信息 ⇄ 悬浮控制"悬停切换、可拖动、右上角关闭、
/// 默认停靠工作区右上角（<c>SystemParameters.WorkArea</c>）。
/// 弧线用
/// <c>Path</c> + <see cref="ArcSegment"/> 手绘（不引第三方 UI 库）。
/// </para>
/// <para>
/// <b>播放能力全部来自 <see cref="MusicPlayerSession"/></b>：
/// 引擎与会话独立于窗口存活，关小窗不影响播放。
/// </para>
/// </remarks>
public partial class MusicMiniWindow : Window
{
    private readonly MusicPlayerSession _session;

    public MusicMiniWindow(MusicPlayerSession session)
    {
        InitializeComponent();
        _session = session;
        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        LyricToggleText.Text = NativeShellText.Current.MusicLyricToggle;
        SongNameText.Text = NativeShellText.Current.MusicNotPlaying;
        ModeToolTip.Content = NativeShellText.Current.MusicModeListLoop;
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
            // 首次加载停靠工作区右上角
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Right - Width - 8;
            Top = 10;
        };
    }

    /// <summary>
    /// 会话每帧推送的状态（含播放位置）。
    /// </summary>
    /// <param name="s">播放会话快照：歌名/歌手、播放位置与总时长（秒）、播放模式、歌词行；据此刷新小窗全部文本与进度弧。</param>
    public void UpdateState(MusicSnapshot s)
    {
        SongNameText.Text = s.Active ? s.SongName : NativeShellText.Current.MusicNotPlaying;
        AuthorText.Text = s.Author;
        TimeText.Text = FormatTime(s.PositionSeconds);
        PlayIcon.Text = s.Playing ? "\uE769" : "\uE768"; // Pause / Play

        // 当前歌词行（用户 2026-10-11 需求）：有带时间戳歌词才显示，无则整行折叠不占位
        bool showLyric = s.Active && s.HasLyric && !string.IsNullOrWhiteSpace(s.LyricLine);
        LyricText.Text = showLyric ? s.LyricLine : string.Empty;
        LyricText.Visibility = showLyric ? Visibility.Visible : Visibility.Collapsed;

        // 播放模式的图标与文案映射（文案一律取前端推来的快照）
        NativeShellText text = NativeShellText.Current;
        (string glyph, string tip) = s.Mode switch
        {
            nameof(PlayModelEnum.ListLoop) => ("\uE8EE", text.MusicModeListLoop),
            nameof(PlayModelEnum.SimpleLoop) => ("\uEC57", text.MusicModeSingleLoop),
            nameof(PlayModelEnum.RandomPlay) => ("\uE8B1", text.MusicModeRandom),
            _ => ("\uE90B", text.MusicModeSequential),
        };
        ModeIcon.Text = glyph;
        ModeToolTip.Content = tip;

        UpdateArc(s.TotalSeconds > 0 ? Math.Clamp(s.PositionSeconds / s.TotalSeconds, 0, 1) : 0);
    }

    /// <summary>
    /// 悬停切换「歌曲信息」与「播放控制」两种面板（用 <c>Visibility.Hidden</c> 而非
    /// <c>Collapsed</c>，保证切换时窗口尺寸不跳动）。
    /// </summary>
    /// <param name="show"><c>true</c> = 显示控制面板（鼠标进入）；<c>false</c> = 回到歌曲信息（鼠标离开）。</param>
    private void ShowControls(bool show)
    {
        SongInfo.Visibility = show ? Visibility.Hidden : Visibility.Visible;
        SongControl.Visibility = show ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>
    /// 画进度弧：起点 12 点钟方向，顺时针扫 <c>fraction × 360°</c>。
    /// </summary>
    /// <param name="fraction">播放进度比例（0–1，逻辑值非像素）；≤0 时清空弧线（不画）。</param>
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

    /// <summary>
    /// 把秒数格式化为 <c>mm:ss</c> 文本（超过 1 小时仍按分钟累计显示）。
    /// </summary>
    /// <param name="seconds">播放位置或总时长（秒）；负数按 0 处理由 <see cref="TimeSpan"/> 自行截断。</param>
    /// <returns><c>mm:ss</c> 形式的时长文本，直接赋给时间标签。</returns>
    private static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.ToString(@"mm\:ss");
    }

    // 按钮回调（会话方法内部已含状态推送；播放操作是异步 DB 访问，async void 由这里兜异常）

    /// <summary>
    /// 「播放模式」按钮的 <see cref="System.Windows.Controls.Primitives.ButtonBase.Click"/> 处理器：
    /// 按「列表循环 → 单曲循环 → 随机 → 顺序」轮换模式；UI 线程回调，异常由 <see cref="SafeAsync"/> 兜住。
    /// </summary>
    /// <param name="sender">事件源（模式按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private async void ModeButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => Task.FromResult(_session.CycleMode()));

    /// <summary>
    /// 「上一首」按钮的 <see cref="System.Windows.Controls.Primitives.ButtonBase.Click"/> 处理器；
    /// UI 线程回调，内部为异步 DB 访问。
    /// </summary>
    /// <param name="sender">事件源（上一首按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private async void PrevButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => _session.PreviousAsync());

    /// <summary>
    /// 「播放 / 暂停」按钮的 <see cref="System.Windows.Controls.Primitives.ButtonBase.Click"/> 处理器；
    /// UI 线程回调，内部为异步 DB 访问。
    /// </summary>
    /// <param name="sender">事件源（播放/暂停按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private async void PlayButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => _session.TogglePlayAsync());

    /// <summary>
    /// 「下一首」按钮的 <see cref="System.Windows.Controls.Primitives.ButtonBase.Click"/> 处理器；
    /// UI 线程回调，内部为异步 DB 访问。
    /// </summary>
    /// <param name="sender">事件源（下一首按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private async void NextButton_Click(object sender, RoutedEventArgs e) =>
        await SafeAsync(() => _session.NextAsync());

    /// <summary>
    /// 「桌面歌词」按钮的 <see cref="System.Windows.Controls.Primitives.ButtonBase.Click"/> 处理器：
    /// 显示/隐藏歌词窗（UI 线程回调）。
    /// </summary>
    /// <param name="sender">事件源（歌词开关按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void LyricButton_Click(object sender, RoutedEventArgs e) => _session.ToggleLyric();

    /// <summary>
    /// 「关闭」按钮的 <see cref="System.Windows.Controls.Primitives.ButtonBase.Click"/> 处理器：
    /// 关闭小窗但**不停止播放**（引擎与会话独立于窗口存活）；UI 线程回调。
    /// </summary>
    /// <param name="sender">事件源（关闭按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void CloseButton_Click(object sender, RoutedEventArgs e) => _session.ToggleMini();

    /// <summary>
    /// 统一的异常兜底：小窗没有通知服务，失败原因直接写进歌名行（下一帧状态推送会覆盖回来）。
    /// </summary>
    /// <param name="action">要执行并等待的播放操作（返回最新快照，本方法不取用其返回值）。</param>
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
