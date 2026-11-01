using System.Windows;
using System.Windows.Media.Animation;
using Yuandl.Platform.Shell;

namespace Yuandl.DevTools;

/// <summary>
/// 启动加载动画窗口。
/// </summary>
/// <remarks>
/// <para>
/// 生命周期由 <see cref="App.OnStartup"/> 掌管：主窗口创建时被挪到屏幕外，
/// 加载动画显示在最前；主窗口内容就绪（
/// <see cref="MainWindow.ContentReady"/>）后调用 <see cref="FadeOutAndClose"/> 收尾。
/// </para>
/// <para>
/// 🔴 文案复用前端推送的原生壳文案快照（<see cref="NativeShellText"/>），不在 XAML 里写死：
/// 前端尚未启动时它是一份内置默认值，启动后又会被前端回推覆盖 —— 与本应用
/// 「界面文案只有前端一个源头」的约定一致。
/// </para>
/// </remarks>
public partial class StartupSplash : Window
{
    /// <summary>
    /// 构造并填好文案（动画在 <see cref="Window.Loaded"/> 后开始，此时布局尺寸才是真实的）。
    /// </summary>
    public StartupSplash()
    {
        InitializeComponent();

        NativeShellText text = NativeShellText.Current;
        BrandText.Text = text.AppTitle;
        StatusText.Text = text.Loading;

        Loaded += OnLoaded;
    }

    /// <summary>
    /// 首次显示：淡入 + 启动进度条动画。
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        StartProgressAnimation();
    }

    /// <summary>
    /// 进度条往返滑动。
    /// </summary>
    /// <remarks>
    /// 🔴 滑动距离按**实测宽度**算（轨道宽 − 光条宽），不写死像素：
    /// 窗口宽度是 DIP 固定的，但字体缩放会改变内边距，静态值会让光条半途停住或冲出轨道。
    /// </remarks>
    private void StartProgressAnimation()
    {
        double distance = Math.Max(0, ProgressTrack.ActualWidth - ProgressGlow.Width);
        if (distance <= 0)
        {
            return;
        }

        ProgressTranslate.BeginAnimation(
            System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation
            {
                From = 0,
                To = distance,
                Duration = TimeSpan.FromMilliseconds(1100),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
    }

    /// <summary>
    /// 淡出并关闭（主窗口内容已就绪时调用）。
    /// </summary>
    public void FadeOutAndClose()
    {
        if (!IsVisible)
        {
            Close();
            return;
        }

        DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}
