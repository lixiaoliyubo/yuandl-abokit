// 【模块】src/Yuandl.Services.Desktop/Views/ColorPickerHudWindow.xaml.cs
// 【性质】桌面辅助服务（宿主 WPF 侧专用）
using System.Windows;
using System.Windows.Media;
using Yuandl.Platform.Interop;

namespace Yuandl.Services.Desktop.Views;

/// <summary>
/// 取色浮窗。
/// </summary>
/// <remarks>
/// <para>
/// 内容是"色块 + 十六进制 + 中文色名"。其中**色块由宿主自己上色**（采样到就立刻显示，
/// 不经任何往返），而十六进制文本与色名由前端算好后填进来 —— 见
/// <c>NativeBridge.UpdatePickerOverlay</c>：格式化/命名是纯逻辑，归前端；
/// 宿主只负责"必须由宿主负责"的那部分。
/// </para>
/// <para>
/// <b>定位</b>：光标右下 (+5,+10)，靠近显示器右/下边时翻到光标另一侧。
/// 判定用两个固定的"死区"常量（285 / 90），而非实际窗口尺寸。
/// </para>
/// </remarks>
public partial class ColorPickerHudWindow : Window
{
    // 定位参数
    private const int MonitorRightSideDeadZone = 285;
    private const int MonitorBottomSideDeadZone = 90;
    private const int WindowOffsetWhenInDeadZone = 10;
    private const int YOffset = 10;
    private const int XOffset = 5;

    private readonly SolidColorBrush _swatchBrush = new(Colors.White);

    /// <summary>
    /// 上次实际写进窗口的位置（DIP）。用于跳过多余的整窗重合成。
    /// </summary>
    /// <remarks>
    /// 分层窗口（<c>AllowsTransparency</c>）走软件渲染，每次赋 <c>Left</c>/<c>Top</c>
    /// 都会触发一次整窗重合成（实测 ~0.9ms）。而 DPI 缩放 > 1 时，
    /// 物理像素移动 1 格往往**落在同一个 DIP** 上 —— 那时这次重合成纯属白做。
    /// </remarks>
    private double _appliedLeft = double.NaN;
    private double _appliedTop = double.NaN;

    public ColorPickerHudWindow()
    {
        InitializeComponent();

        ColorSwatch.Background = _swatchBrush;

        // 屏幕捕获排除只能在 HWND 就绪后设置
        SourceInitialized += (_, _) => OverlayCaptureExclusion.Apply(this);
    }

    /// <summary>
    /// 更新色块（物理采样值，立即生效）。
    /// </summary>
    /// <param name="color">屏幕采样到的 RGBA 颜色（0~255 各通道），直接刷到色块上、不经前端往返。</param>
    internal void SetColor(Rgba32 color) =>
        _swatchBrush.Color = Color.FromArgb(color.A, color.R, color.G, color.B);

    /// <summary>
    /// 更新文本（由前端回填；未回填前只是空字符串，色块照常可用）。
    /// </summary>
    /// <param name="hex">十六进制文本，如 <c>#FF8800</c>；空串表示尚未回填。</param>
    /// <param name="name">中文色名，如「橙色」；空串表示尚未回填。</param>
    internal void SetText(string hex, string name)
    {
        HexText.Text = hex;
        NameText.Text = name;
    }

    /// <summary>
    /// 显示并贴到光标右下（物理像素坐标）。
    /// </summary>
    /// <param name="cursorX">光标屏幕 X（物理像素）。</param>
    /// <param name="cursorY">光标屏幕 Y（物理像素）。</param>
    internal void ShowNear(int cursorX, int cursorY)
    {
        // 先 Show 再定位：DPI 缩放要等窗口有了 PresentationSource 才取得准
        if (!IsVisible)
        {
            Show();
        }

        PlaceNear(cursorX, cursorY);
    }

    /// <summary>
    /// 只更新位置（会话进行中每次鼠标移动调用）。
    /// </summary>
    /// <param name="cursorX">光标屏幕 X（物理像素）。</param>
    /// <param name="cursorY">光标屏幕 Y（物理像素）。</param>
    internal void PlaceNear(int cursorX, int cursorY)
    {
        double dpiScale = MonitorLayout.GetDpiScale(this);
        ScreenRect monitor = MonitorLayout.FindContaining(cursorX, cursorY);
        Point dip = MonitorLayout.ToDips(cursorX, cursorY, dpiScale);

        double left = dip.X + XOffset;
        double top = dip.Y + YOffset;

        // 右/下边不够放时翻到光标另一侧（用固定的 285/90 死区，而非实际窗口尺寸）
        if (left + MonitorRightSideDeadZone > monitor.Right / dpiScale)
        {
            left -= Width + WindowOffsetWhenInDeadZone;
        }

        if (top + MonitorBottomSideDeadZone > monitor.Bottom / dpiScale)
        {
            top -= Height + WindowOffsetWhenInDeadZone;
        }

        // 位置没变就不动窗口：赋值本身会触发一次分层窗口重合成，白花 ~0.9ms
        if (left == _appliedLeft && top == _appliedTop)
        {
            return;
        }

        _appliedLeft = left;
        _appliedTop = top;
        Left = left;
        Top = top;
    }

    /// <summary>
    /// 取色结束后收起浮窗（不关闭，下次直接复用）。
    /// </summary>
    internal void HideOverlay()
    {
        // 收起后下次显形要重新定位（位置缓存作废，否则会跳过第一次定位）
        _appliedLeft = double.NaN;
        _appliedTop = double.NaN;

        if (IsVisible)
        {
            Hide();
        }
    }
}
