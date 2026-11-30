// 【模块】src/Yuandl.Services.Desktop/Views/ScreenPinWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Yuandl.Platform.Interop;
using Yuandl.Platform.Shell;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 钉图悬浮窗（微信截图"钉图"语义）：<b>置顶、无边框、可拖动</b>的截图成品。
/// </summary>
/// <remarks>
/// <para>交互：</para>
/// <list type="bullet">
/// <item>按住拖动 = 移动（最大化状态下不允许拖动，先还原再拖）；双击 / Esc = 关闭。</item>
/// <item>鼠标移入图片 = 弹出控制条（置顶切换 / 最大化 / 最小化 / 关闭），移出即隐藏。</item>
/// <item>控制条默认排在图片<b>下方</b>；图片贴近显示器下缘放不下时自动翻到上方，
/// 且全程以"图片左上角"为锚点回算窗口 <c>Top</c> —— 控制条出现/消失会改变窗口高度，
/// 若以窗口 Top 为准图片会上下跳动。</item>
/// <item>最大化 = 在显示器<b>工作区</b>（<c>rcWork</c>，排除任务栏）内放大到能容纳的最大
/// 尺寸（保持纵横比），底部预留控制条高度；再点一次恢复钉下时的原尺寸与位置。</item>
/// <item>最小化 = 收进任务栏：无边框 + <c>ShowInTaskbar=False</c> 的窗口最小化后无处可还原，
/// 因此最小化期间临时 <c>ShowInTaskbar=true</c>，从任务栏还原后立刻收回。</item>
/// </list>
/// <para>
/// 窗口生命周期独立于截图会话 —— 会话收尾（覆盖层关闭、宿主窗口还原）之后它必须继续活着。
/// 🔴 位置与尺寸按"物理像素 ≈ DIP"摆放：本机为 100% 缩放（dpr=1）两者相等（工作区取数
/// 已按 <c>MonitorLayout.GetDpiScale</c> 换算）；若未来支持高 DPI 缩放，钉下的原位坐标
/// 也要跟着换成按显示器 DPI 换算。
/// </para>
/// </remarks>
public partial class ScreenPinWindow : Window
{
    /// <summary>
    /// 控制条高度（按钮 26 + 上下 Padding 3×2；XAML 侧尺寸与此常量必须一致）。
    /// </summary>
    private const double BarHeight = 32;

    /// <summary>
    /// 控制条与图片边缘的间隙。
    /// </summary>
    private const double BarGap = 4;

    /// <summary>
    /// 控制条 + 间隙在布局里占据的总高度。
    /// </summary>
    private const double BarStripHeight = BarHeight + BarGap;

    /// <summary>
    /// 控制条当前是否排在图片上方（图片贴近屏幕下缘时自动翻转）。
    /// </summary>
    private bool _barAbove;

    /// <summary>
    /// 图片左上角（DIP，屏幕坐标）。布局与拖动的锚点 —— 见类注释的跳动问题。
    /// </summary>
    private double _imageLeftDip;
    private double _imageTopDip;

    /// <summary>
    /// 最大化前的图片尺寸与位置（还原用）。
    /// </summary>
    private Size _naturalSize;
    private Point _naturalTopLeft;

    private bool _maximized;

    /// <summary>
    /// DragMove 是模态移动循环，期间 MouseLeave 可能穿过窗口边缘 —— 拖动期间不许控制条翻面。
    /// </summary>
    private bool _dragging;

    public ScreenPinWindow(BitmapSource image, Rect physicalRect)
    {
        InitializeComponent();

        PinImage.Source = image;
        PinImage.Width = image.PixelWidth;
        PinImage.Height = image.PixelHeight;

        // 原生窗口文案一律取前端推来的快照（宿主不维护 i18n 资源）
        NativeShellText text = NativeShellText.Current;
        PinTopmostButton.ToolTip = text.PinTopmost;
        PinMaximizeButton.ToolTip = text.Maximize;
        PinMinimizeButton.ToolTip = text.Minimize;
        PinCloseButton.ToolTip = text.Close;

        // 钉在截图时的原位（物理坐标；见类注释的 DPI 说明）
        _imageLeftDip = physicalRect.Left;
        _imageTopDip = physicalRect.Top;
        Left = _imageLeftDip;
        Top = _imageTopDip;

        PinRoot.MouseEnter += (_, _) => ShowBar();
        PinRoot.MouseLeave += (_, _) =>
        {
            if (!_dragging)
            {
                HideBar();
            }
        };

        // 拖动只挂在图片上：控制条的按钮点击不能被 DragMove 抢走
        PinImage.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                Close();
                return;
            }

            if (_maximized)
            {
                return; // 最大化状态下不允许拖动（先还原再拖）
            }

            _dragging = true;
            try
            {
                DragMove();
                // 拖动结束后以窗口当前位置反推图片位置（控制条在上方时窗口比图片高出一截）
                _imageLeftDip = Left;
                _imageTopDip = Top + (IsBarShown && _barAbove ? BarStripHeight : 0);
            }
            catch
            {
                // DragMove 在非按下状态会抛 —— 忽略即可
            }
            finally
            {
                _dragging = false;
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };

        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Normal)
            {
                // 从任务栏还原后收回临时占位（见类注释"最小化"）
                ShowInTaskbar = false;
            }
        };
    }

    /// <summary>
    /// 控制条当前是否可见。
    /// </summary>
    /// <value>控制条可见为 <c>true</c>；随鼠标进出图片弹出/收起。</value>
    private bool IsBarShown => PinBar.Visibility == Visibility.Visible;

    private void ShowBar()
    {
        if (IsBarShown)
        {
            return;
        }

        PinBar.Visibility = Visibility.Visible;
        PlaceBar();
    }

    private void HideBar()
    {
        if (!IsBarShown)
        {
            return;
        }

        PinBar.Visibility = Visibility.Collapsed;
        _barAbove = false;
        // 控制条收起后窗口只剩图片，图片必须回到窗口顶部（见类注释的锚点问题）
        Top = _imageTopDip;
    }

    /// <summary>
    /// 决定控制条排在图片下方还是上方，并按图片锚点回算窗口位置。
    /// </summary>
    private void PlaceBar()
    {
        if (!IsBarShown)
        {
            return;
        }

        double scale = MonitorLayout.GetDpiScale(this);
        ScreenRect work = WorkAreaOf();
        double workTop = work.Top / scale;
        double workBottom = work.Bottom / scale;

        // 下方放不下才翻到上方；最大化时必然在下方预留了空间（见 MaximizeToWorkArea）
        bool below = _maximized || workBottom - (_imageTopDip + PinImage.Height) >= BarStripHeight;
        _barAbove = !below;

        if (below)
        {
            PinBar.Margin = new Thickness(0, BarGap, 0, 0);
            Grid.SetRow(PinBar, 1);
            Grid.SetRow(PinFrame, 0);
            Top = _imageTopDip;
        }
        else
        {
            PinBar.Margin = new Thickness(0, 0, 0, BarGap);
            Grid.SetRow(PinBar, 0);
            Grid.SetRow(PinFrame, 1);
            // 上方空间也不足时贴工作区上缘（此时图片会被控制条轻微下推，极端场景可接受）
            Top = Math.Max(workTop, _imageTopDip - BarStripHeight);
        }
    }

    /// <summary>
    /// 图片左上角（DIP）所在的显示器工作区（物理像素矩形）。
    /// </summary>
    /// <returns>该显示器的工作区（物理像素，虚拟桌面坐标，已排除任务栏）。</returns>
    private ScreenRect WorkAreaOf()
    {
        double scale = MonitorLayout.GetDpiScale(this);
        return MonitorLayout.GetWorkArea(
            (int)Math.Round(_imageLeftDip * scale),
            (int)Math.Round(_imageTopDip * scale));
    }

    /// <summary>
    /// 控制条「置顶」按钮 Click 事件处理：切换 <c>Topmost</c> 并同步按钮图标与提示（须在 UI 线程）。
    /// </summary>
    /// <param name="sender">事件源（<c>PinTopmostButton</c>）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnTopmostClick(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinTopmostButton.Content = Topmost ? "\uE840" : "\uE718";
        PinTopmostButton.ToolTip = Topmost
            ? NativeShellText.Current.PinUntopmost
            : NativeShellText.Current.PinTopmost;
    }

    /// <summary>
    /// 控制条「最大化」按钮 Click 事件处理：在工作区内最大化（保纵横比、预留控制条高度）与还原之间切换。
    /// </summary>
    /// <param name="sender">事件源（<c>PinMaximizeButton</c>）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        if (_maximized)
        {
            RestoreSize();
        }
        else
        {
            MaximizeToWorkArea();
        }
    }

    /// <summary>
    /// 控制条「最小化」按钮 Click 事件处理：先收起窗口再临时 <c>ShowInTaskbar=true</c> 进任务栏（顺序错了会闪一帧）。
    /// </summary>
    /// <param name="sender">事件源（<c>PinMinimizeButton</c>）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        // 先收起再进任务栏：ShowInTaskbar 触发 HWND 重建，若在可见状态重建会闪现一帧
        WindowState = WindowState.Minimized;
        ShowInTaskbar = true;
    }

    /// <summary>
    /// 控制条「关闭」按钮 Click 事件处理：关闭钉图窗口（钉图生命周期独立于截图会话）。
    /// </summary>
    /// <param name="sender">事件源（<c>PinCloseButton</c>）。</param>
    /// <param name="e">路由事件参数。</param>
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void MaximizeToWorkArea()
    {
        if (_maximized)
        {
            return;
        }

        double naturalW = PinImage.Width;
        double naturalH = PinImage.Height;
        if (naturalW <= 0 || naturalH <= 0)
        {
            return;
        }

        double scale = MonitorLayout.GetDpiScale(this);
        ScreenRect work = WorkAreaOf();
        double workW = work.Width / scale;
        double workH = work.Height / scale;

        _naturalSize = new Size(naturalW, naturalH);
        _naturalTopLeft = new Point(_imageLeftDip, _imageTopDip);
        _maximized = true;

        // 在工作区内放大到能容纳的最大尺寸（保持纵横比），底部预留控制条高度
        double factor = Math.Min((workW - 2) / naturalW, (workH - BarStripHeight - 2) / naturalH);
        double newW = Math.Max(1, Math.Floor(naturalW * factor));
        double newH = Math.Max(1, Math.Floor(naturalH * factor));
        PinImage.Width = newW;
        PinImage.Height = newH;

        _imageLeftDip = work.Left / scale + (workW - newW) / 2;
        _imageTopDip = work.Top / scale + Math.Max(0, (workH - newH - BarStripHeight) / 2);
        Left = _imageLeftDip;

        PinMaximizeButton.Content = "\uE923";
        PinMaximizeButton.ToolTip = NativeShellText.Current.Restore;

        PlaceBar();
    }

    private void RestoreSize()
    {
        if (!_maximized)
        {
            return;
        }

        _maximized = false;
        PinImage.Width = _naturalSize.Width;
        PinImage.Height = _naturalSize.Height;
        _imageLeftDip = _naturalTopLeft.X;
        _imageTopDip = _naturalTopLeft.Y;
        Left = _imageLeftDip;

        PinMaximizeButton.Content = "\uE922";
        PinMaximizeButton.ToolTip = NativeShellText.Current.Maximize;

        PlaceBar();
    }
}
