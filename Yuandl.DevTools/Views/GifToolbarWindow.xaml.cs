using System.Windows;
using System.Windows.Input;
using Yuandl.DevTools.Services.Gif;

namespace Yuandl.DevTools.Views;

/// <summary>
/// GIF 录制控制条（独立小窗，永远可点）。
/// </summary>
/// <remarks>
/// <para>
/// 迁移自旧工程 <c>Controls/GifGatherTools.xaml(.cs)</c>。旧版是覆盖层内部的一个
/// 用户控件，靠 <c>RoutedEvent</c> 冒泡回 VM；这里改成独立窗口 + 普通 CLR 事件 ——
/// 窗口之间没有可视化树关系，冒泡路由事件无从谈起。
/// </para>
/// <para>
/// <b>计时口径</b>：旧版自己拿一个 1 秒 <c>DispatcherTimer</c> 累加
/// <c>_elapsedSeconds</c>，只在 <c>Start</c>/<c>Resume</c> 状态下才 ++。
/// 这里改为由会话（<see cref="GifRecorderService.ElapsedSeconds"/>）统一下发 ——
/// 计时只有一处真相，不会出现"按钮状态和计时各算各的"。
/// </para>
/// <para>
/// <b>拖走</b>：按住计时区拖动可移动工具条（旧版给 <c>RecordingTimer</c> 设了
/// <c>Cursor="SizeAll"</c>，但没有任何拖动实现 —— 属未接线的暗示，这里补上）。
/// </para>
/// </remarks>
public partial class GifToolbarWindow : Window
{
    /// <summary>点"开始录制"/"暂停"/"继续"。</summary>
    public event Action? ToggleRequested;

    /// <summary>点"取消"。</summary>
    public event Action? CancelRequested;

    /// <summary>点"完成"。</summary>
    public event Action? FinishRequested;

    public GifToolbarWindow()
    {
        InitializeComponent();

        TimerText.MouseLeftButtonDown += OnTimerDrag;
        // Esc 取消不依赖覆盖层的键盘焦点：用户点过本条上的按钮后，焦点会留在
        // 控制条上，覆盖层的 PreviewKeyDown 从此收不到 Esc（用户反馈"Esc 取消不了"）——
        // 这里就地接住并转成取消请求。
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelRequested?.Invoke();
            }
        };
    }

    /// <summary>
    /// 按会话阶段刷新按钮文案与可用性。
    /// </summary>
    /// <param name="phase">当前阶段。</param>
    /// <param name="timerText">计时文本（<c>mm:ss</c>）。</param>
    /// <param name="infoText">右侧信息（区域尺寸 / 帧数）。</param>
    public void UpdateState(GifRecorderPhase phase, string timerText, string infoText)
    {
        TimerText.Text = timerText;
        InfoText.Text = infoText;

        bool recording = phase is GifRecorderPhase.Recording or GifRecorderPhase.Paused;

        ToggleButton.Content = phase switch
        {
            GifRecorderPhase.Paused => "继续",
            GifRecorderPhase.Recording => "暂停",
            _ => "开始录制",
        };

        // 还没开始录时"完成"没有意义（没有帧可写）
        FinishButton.IsEnabled = recording;
    }

    private void OnToggleClick(object sender, RoutedEventArgs e) => ToggleRequested?.Invoke();

    private void OnCancelClick(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();

    private void OnFinishClick(object sender, RoutedEventArgs e) => FinishRequested?.Invoke();

    private void OnTimerDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
