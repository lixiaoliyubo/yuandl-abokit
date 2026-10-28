using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using static Yuandl.Platform.Interop.GdiCaptureInterop;
using static Yuandl.Platform.Interop.NativeMethods;
using Point = System.Drawing.Point;
using Yuandl.Services.Gif;

#nullable disable

namespace Yuandl.Services.Desktop.Gif;

public class RectangleProvider : IImageProvider
{
    readonly Rect _rect;
    readonly bool _includeCursor;
    const int CursorShowing = 1;

    readonly IntPtr _hdcSrc;
    readonly ITargetDeviceContext _dcTarget;

    public RectangleProvider(Rect rect, bool includeCursor = false)
    {
        _rect = rect;
        _includeCursor = includeCursor;
        Width = (int)rect.Size.Width;
        Height = (int)rect.Size.Height;

        _hdcSrc = GetDC(IntPtr.Zero);
        _dcTarget = new GdiTargetDeviceContext(_hdcSrc, Width, Height);
    }

    private void OnCapture()
    {
        Rect rect = _rect;
        IntPtr hdcDest = _dcTarget.GetDc();

        StretchBlt(hdcDest, 0, 0, Width, Height, _hdcSrc, (int)rect.X, (int)rect.Y, Width, Height, (int)CopyPixelOperation.SourceCopy);

        if (_includeCursor)
        {
            MouseDraw(hdcDest, p => new Point(p.X - (int)_rect.X, p.Y - (int)_rect.Y));
        }
    }

    private void MouseDraw(IntPtr deviceContext, Func<Point, Point> transform = null)
    {
        var hIcon = GetIcon(transform, out var location);

        if (hIcon == IntPtr.Zero)
            return;

        try
        {
            // Select DC_PEN so you can change the color of the pen with COLORREF SetDCPenColor(HDC hdc, COLORREF color)
            SelectObject(deviceContext, GetStockObject(StockObjects.DC_PEN));
            SelectObject(deviceContext, GetStockObject(StockObjects.NULL_BRUSH));
            // Gdi32.SetDCBrushColor(deviceContext, 0x0000FF00); // 0x00bbggrr
            SetDCPenColor(deviceContext, 0x000000FF);
            int width = 32;
            Ellipse(deviceContext, location.X - width, location.Y - width, location.X + width, location.Y + width);
            DrawIconEx(deviceContext,
                location.X, location.Y,
                hIcon,
                0, 0, 0, IntPtr.Zero,
                DrawIconExFlags.Normal);
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
    private IntPtr GetIcon(Func<Point, Point> transform, out Point location)
    {
        location = Point.Empty;

        var cursorInfo = new CursorInfo { cbSize = Marshal.SizeOf<CursorInfo>() };

        if (!GetCursorInfo(ref cursorInfo))
            return IntPtr.Zero;

        if (cursorInfo.flags != CursorShowing)
            return IntPtr.Zero;
        var hIcon = CopyIcon(cursorInfo.hCursor);

        if (hIcon == IntPtr.Zero)
            return IntPtr.Zero;

        if (!GetIconInfo(hIcon, out var icInfo))
            return IntPtr.Zero;

        var hotspot = new Point(icInfo.xHotspot, icInfo.yHotspot);

        location = new Point(cursorInfo.ptScreenPos.X - hotspot.X, cursorInfo.ptScreenPos.Y - hotspot.Y);

        if (transform != null)
            location = transform(location);

        DeleteObject(icInfo.hbmColor);
        DeleteObject(icInfo.hbmMask);

        return hIcon;
    }
    public Bitmap Capture()
    {
        OnCapture();
        Bitmap img = _dcTarget.GetBitmap();
        return img;
    }

    /// <summary>
    /// Height of Captured image.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Width of Captured image.
    /// </summary>
    public int Width { get; }

    public void Dispose()
    {
        _dcTarget.Dispose();
        ReleaseDC(IntPtr.Zero, _hdcSrc);
    }
}
