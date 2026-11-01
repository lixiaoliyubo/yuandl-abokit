// 【模块】Yuandl.Services.Desktop/Views/GifToolbarWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;
using System.Windows.Input;
using Yuandl.Services.Gif;
using Yuandl.Platform.Shell;
using Yuandl.Services.Desktop.Gif;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// GIF 录制控制条（独立小窗，永远可点）。
/// </summary>
/// <remarks>
/// <para>
/// 本窗口是独立窗口（不内嵌覆盖层），对外用普通 CLR 事件 ——
/// 窗口之间没有可视化树关系，冒泡路由事件无从谈起。
/// </para>
/// <para>
/// <b>计时口径</b>：计时由会话（<see cref="GifRecorderService.ElapsedSeconds"/>）统一下发 ——
/// 计时只有一处真相，不会出现"按钮状态和计时各算各的"。
/// </para>
/// <para>
/// <b>拖走</b>：按住计时区拖动可移动工具条（计时区光标设为 <c>SizeAll</c>）。
/// </para>
/// </remarks>
public partial class GifToolbarWindow : Window
{
    /// <summary>
    /// 点"开始录制"/"暂停"/"继续"。
    /// </summary>
    public event Action? ToggleRequested;

    /// <summary>
    /// 点"取消"。
    /// </summary>
    public event Action? CancelRequested;

    /// <summary>
    /// 点"完成"。
    /// </summary>
    public event Action? FinishRequested;

    public GifToolbarWindow()
    {
        InitializeComponent();

        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        NativeShellText text = NativeShellText.Current;
        CancelButton.Content = text.GifCancel;
        CancelButton.ToolTip = text.GifCancelTip;
        FinishButton.Content = text.GifFinish;
        FinishButton.ToolTip = text.GifFinishTip;
        ToggleButton.Content = text.GifStart;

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
            GifRecorderPhase.Paused => NativeShellText.Current.GifResume,
            GifRecorderPhase.Recording => NativeShellText.Current.GifPause,
            _ => NativeShellText.Current.GifStart,
        };

        // 还没开始录时"完成"没有意义（没有帧可写）
        FinishButton.IsEnabled = recording;
    }

    /// <summary>
    /// 主按钮点击：抛出「开始 / 暂停 / 继续」请求，由会话决定实际动作。
    /// </summary>
    /// <param name="sender">事件源（主按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnToggleClick(object sender, RoutedEventArgs e) => ToggleRequested?.Invoke();

    /// <summary>
    /// 取消按钮点击：抛出取消请求（丢弃已录帧）。
    /// </summary>
    /// <param name="sender">事件源（取消按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnCancelClick(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();

    /// <summary>
    /// 完成按钮点击：抛出完成请求（停止录制并保存 GIF）。
    /// </summary>
    /// <param name="sender">事件源（完成按钮）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnFinishClick(object sender, RoutedEventArgs e) => FinishRequested?.Invoke();

    /// <summary>
    /// 按住计时区拖动工具条（仅左键按下时响应）。
    /// </summary>
    /// <param name="sender">事件源（计时文本）。</param>
    /// <param name="e">鼠标按键事件参数，用于判断是否左键按下。</param>
    private void OnTimerDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
