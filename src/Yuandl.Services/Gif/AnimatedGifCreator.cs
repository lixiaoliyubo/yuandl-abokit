// 【模块】src/Yuandl.Services/Gif/AnimatedGifCreator.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）

using System;
using System.Drawing;
using System.IO;

#nullable disable

namespace Yuandl.Services.Gif;

/// <summary>
/// 用于创建动画 GIF 的类。
/// </summary>
public class AnimatedGifCreator : IDisposable
{
    // 是否已创建 GIF 文件头部的标志
    private bool _createdHeader;
    // 输出流
    private readonly Stream _stream;

    /// <summary>
    /// 构造函数，接受流作为参数，并设置延迟和重复次数。
    /// </summary>
    /// <param name="stream">输出流。</param>
    /// <param name="delay">帧之间的延迟时间（毫秒），默认为 33。</param>
    /// <param name="repeat">重复次数，默认为 0。</param>
    public AnimatedGifCreator(Stream stream, int delay = 33, int repeat = 0)
    {
        Delay = delay;
        Repeat = repeat;

        _stream = stream;
    }

    /// <summary>
    /// 构造函数，接受文件路径作为参数，并设置延迟和重复次数。
    /// </summary>
    /// <param name="filePath">文件路径。</param>
    /// <param name="delay">帧之间的延迟时间（毫秒），默认为 33。</param>
    /// <param name="repeat">重复次数，默认为 0。</param>
    public AnimatedGifCreator(string filePath, int delay = 33, int repeat = 0)
    {
        FilePath = filePath;
        Delay = delay;
        Repeat = repeat;

        _stream = new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
    }

    /// <summary>
    /// 输出文件路径；用流构造时为 <c>null</c>。
    /// </summary>
    public string FilePath { get; }

    /// <summary>
    /// 默认帧间隔（毫秒），未逐帧指定时使用。
    /// </summary>
    public int Delay { get; }

    /// <summary>
    /// 循环次数：<c>0</c> 表示无限循环。
    /// </summary>
    public int Repeat { get; }

    /// <summary>
    /// 已写入的帧数。
    /// </summary>
    public int FrameCount { get; private set; }

    /// <summary>
    /// 实现 IDisposable 接口，用于清理资源。
    /// </summary>
    public void Dispose()
    {
        Finish();
    }

    /// <summary>
    /// 向 GIF 添加一帧图像。
    /// </summary>
    /// <param name="image">要添加到 GIF 中的图像。</param>
    /// <param name="delay">此帧的延迟时间（毫秒），-1 表示使用类属性中的延迟时间。</param>
    /// <param name="quality">GIF 的质量。</param>
    public void AddFrame(Image image, int delay = -1, GifQuality quality = GifQuality.Default)
    {
        var gif = new GifClass();
        gif.LoadGifPicture(image, quality);

        if (!_createdHeader)
        {
            AppendToStream(CreateHeaderBlock());
            AppendToStream(gif.ScreenDescriptor.ToArray());
            AppendToStream(CreateApplicationExtensionBlock(Repeat));
            _createdHeader = true;
        }

        AppendToStream(CreateGraphicsControlExtensionBlock(delay > -1 ? delay : Delay));
        AppendToStream(gif.ImageDescriptor.ToArray());
        AppendToStream(gif.ColorTable.ToArray());
        AppendToStream(gif.ImageData.ToArray());

        FrameCount++;
    }

    /// <summary>
    /// 从指定路径加载图像并添加为 GIF 的一帧。
    /// </summary>
    /// <param name="path">图像文件路径。</param>
    /// <param name="delay">此帧的延迟时间（毫秒），-1 表示使用类属性中的延迟时间。</param>
    /// <param name="quality">GIF 的质量。</param>
    public void AddFrame(string path, int delay = -1, GifQuality quality = GifQuality.Default)
    {
        using (var img = GifHelper.LoadImage(path))
        {
            AddFrame(img, delay, quality);
        }
    }

    /// <summary>
    /// 同步写入一段字节到输出流。
    /// </summary>
    /// <param name="data">要写入的 GIF 块字节。</param>
    private void AppendToStream(byte[] data)
    {
        _stream.Write(data, 0, data.Length);
    }

    /// <summary>
    /// 异步向 GIF 添加一帧图像。
    /// </summary>
    /// <param name="image">要添加到 GIF 中的图像。</param>
    /// <param name="delay">此帧的延迟时间（毫秒），-1 表示使用类属性中的延迟时间。</param>
    /// <param name="quality">GIF 的质量。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task AddFrameAsync(Image image, int delay = -1, GifQuality quality = GifQuality.Default,
        CancellationToken cancellationToken = default(CancellationToken))
    {
        var gif = new GifClass();
        gif.LoadGifPicture(image, quality);

        if (!_createdHeader)
        {
            await AppendToStreamAsync(CreateHeaderBlock(), cancellationToken);
            await AppendToStreamAsync(gif.ScreenDescriptor.ToArray(), cancellationToken);
            await AppendToStreamAsync(CreateApplicationExtensionBlock(Repeat), cancellationToken);
            _createdHeader = true;
        }

        await AppendToStreamAsync(CreateGraphicsControlExtensionBlock(delay > -1 ? delay : Delay), cancellationToken);
        await AppendToStreamAsync(gif.ImageDescriptor.ToArray(), cancellationToken);
        await AppendToStreamAsync(gif.ColorTable.ToArray(), cancellationToken);
        await AppendToStreamAsync(gif.ImageData.ToArray(), cancellationToken);

        FrameCount++;
    }

    /// <summary>
    /// 从指定路径异步加载图像并添加为 GIF 的一帧。
    /// </summary>
    /// <param name="path">图像文件路径。</param>
    /// <param name="delay">此帧的延迟时间（毫秒），-1 表示使用类属性中的延迟时间。</param>
    /// <param name="quality">GIF 的质量。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task AddFrameAsync(string path, int delay = -1, GifQuality quality = GifQuality.Default,
        CancellationToken cancellationToken = default(CancellationToken))
    {
        using (var img = GifHelper.LoadImage(path))
        {
            await AddFrameAsync(img, delay, quality, cancellationToken);
        }
    }

    /// <summary>
    /// 异步写入一段字节到输出流。
    /// </summary>
    /// <param name="data">要写入的 GIF 块字节。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>写入完成的任务。</returns>
    private Task AppendToStreamAsync(byte[] data, CancellationToken cancellationToken = default(CancellationToken))
    {
        return _stream.WriteAsync(data, 0, data.Length, cancellationToken);
    }

    /// <summary>
    /// 完成 GIF 创建并开始刷新。
    /// </summary>
    private void Finish()
    {
        if (_stream == null)
            return;
        _stream.WriteByte(0x3B); // Image terminator
        if (_stream.GetType() == typeof(FileStream))
            _stream.Dispose();
    }

    /// <summary>
    /// 创建 GIF 文件头部块（GIF89a）。
    /// </summary>
    /// <returns>长度 6 字节的签名块：<c>GIF89a</c>。</returns>
    private static byte[] CreateHeaderBlock()
    {
        return new[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' };
    }

    /// <summary>
    /// 创建应用程序扩展块。
    /// </summary>
    /// <param name="repeat">重复次数。</param>
    /// <returns>长度 19 字节的 NETSCAPE2.0 应用扩展块（含循环次数，<c>0</c> 为无限）。</returns>
    private static byte[] CreateApplicationExtensionBlock(int repeat)
    {
        byte[] buffer = new byte[19];
        buffer[0] = 0x21; // Extension introducer
        buffer[1] = 0xFF; // Application extension
        buffer[2] = 0x0B; // Size of block
        buffer[3] = (byte)'N'; // NETSCAPE2.0
        buffer[4] = (byte)'E';
        buffer[5] = (byte)'T';
        buffer[6] = (byte)'S';
        buffer[7] = (byte)'C';
        buffer[8] = (byte)'A';
        buffer[9] = (byte)'P';
        buffer[10] = (byte)'E';
        buffer[11] = (byte)'2';
        buffer[12] = (byte)'.';
        buffer[13] = (byte)'0';
        buffer[14] = 0x03; // Size of block
        buffer[15] = 0x01; // Loop indicator
        buffer[16] = (byte)(repeat % 0x100); // Number of repetitions
        buffer[17] = (byte)(repeat / 0x100); // 0 for endless loop
        buffer[18] = 0x00; // Block terminator
        return buffer;
    }

    /// <summary>
    /// 创建图形控制扩展块。
    /// </summary>
    /// <param name="delay">延迟时间（毫秒）。</param>
    /// <returns>长度 8 字节的图形控制扩展块，延迟按 GIF 规范以 1/100 秒为单位写入。</returns>
    private static byte[] CreateGraphicsControlExtensionBlock(int delay)
    {
        byte[] buffer = new byte[8];
        buffer[0] = 0x21; // Extension introducer
        buffer[1] = 0xF9; // Graphic control extension
        buffer[2] = 0x04; // Size of block
        buffer[3] = 0x09; // Flags: reserved, disposal method, user input, transparent color
        buffer[4] = (byte)(delay / 10 % 0x100); // Delay time low byte
        buffer[5] = (byte)(delay / 10 / 0x100); // Delay time high byte
        buffer[6] = 0xFF; // Transparent color index
        buffer[7] = 0x00; // Block terminator
        return buffer;
    }
}
