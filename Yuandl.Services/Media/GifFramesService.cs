// 【模块】Yuandl.Services/Media/GifFramesService.cs
// 【前端入口】经宿主桥接 NativeBridge.GifFrames 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Yuandl.Common.Bridge;
using Yuandl.Services.Gif;

namespace Yuandl.Services.Media;

/// <summary>
/// GIF 拆帧 / 合成（#43）：复用 <c>Yuandl.Services.Gif</c> 的编码器，只补"读帧"与"对齐画布"。
/// </summary>
/// <remarks>
/// <para>
/// <b>拆帧</b>：GDI+ 的 <c>SelectActiveFrame</c> 一次只能取一帧，逐帧保存为 PNG；
/// 帧延时从 GIF 的 0x5100 属性块（单位 1/100 秒）读出来一并返回，前端可直接展示时间轴。
/// </para>
/// <para>
/// <b>合成</b>：GIF 要求所有帧同尺寸，输入图尺寸不一时统一铺到"最大宽高"的画布上居中；
/// 指定最大宽度时按比例整体缩放，避免生成几十 MB 的巨型 GIF。
/// </para>
/// </remarks>
public static class GifFramesService
{
    /// <summary>
    /// 单次拆帧的帧数上限（防止把几百 MB 的长 GIF 拆成上万张图）。
    /// </summary>
    private const int MaxFrames = 3000;

    /// <summary>
    /// 合成后的最大画布边长（像素）。
    /// </summary>
    private const int MaxCanvasSide = 4096;

    /// <summary>
    /// GIF 帧延时属性 ID（单位：1/100 秒）。
    /// </summary>
    private const int FrameDelayPropertyId = 0x5100;

    /// <summary>
    /// 读取 GIF 基本信息（总帧数、画布尺寸、总时长）。
    /// </summary>
    /// <param name="path">GIF 路径。</param>
    /// <returns>帧数 / 尺寸 / 时长 / 文件大小。</returns>
    /// <exception cref="HostMessageException">文件不存在或不是 GIF。</exception>
    public static GifInfoResult Inspect(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new HostMessageException(
                "pages.gifFrames.errors.inputMissing",
                new Dictionary<string, string> { ["path"] = path ?? string.Empty });
        }

        using var image = Image.FromFile(path);
        if (image.FrameDimensionsList.Length == 0)
        {
            throw new HostMessageException("pages.gifFrames.errors.notGif");
        }

        var dimension = new FrameDimension(image.FrameDimensionsList[0]);
        int totalFrames = image.GetFrameCount(dimension);
        int[] delays = ReadDelays(image, totalFrames);
        var info = new FileInfo(path);
        return new GifInfoResult(totalFrames, image.Width, image.Height, delays.Sum(), info.Length);
    }

    /// <summary>
    /// 把 GIF 指定区间导出为 PNG 帧。
    /// </summary>
    /// <param name="request">输入 GIF / 输出目录 / 帧区间。</param>
    /// <returns>导出的帧清单与统计。</returns>
    /// <exception cref="HostMessageException">文件不存在、不是 GIF、帧区间非法。</exception>
    public static GifSplitResult Split(GifSplitRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.InputPath) || !File.Exists(request.InputPath))
        {
            throw new HostMessageException(
                "pages.gifFrames.errors.inputMissing",
                new Dictionary<string, string> { ["path"] = request.InputPath ?? string.Empty });
        }

        if (!string.Equals(Path.GetExtension(request.InputPath), ".gif", StringComparison.OrdinalIgnoreCase))
        {
            throw new HostMessageException("pages.gifFrames.errors.notGif");
        }

        string outputDirectory = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? Path.Combine(Path.GetDirectoryName(request.InputPath) ?? ".", Path.GetFileNameWithoutExtension(request.InputPath) + "_frames")
            : request.OutputDirectory;
        Directory.CreateDirectory(outputDirectory);

        using var image = Image.FromFile(request.InputPath);
        if (image.FrameDimensionsList.Length == 0)
        {
            throw new HostMessageException("pages.gifFrames.errors.notGif");
        }

        var dimension = new FrameDimension(image.FrameDimensionsList[0]);
        int totalFrames = image.GetFrameCount(dimension);
        if (totalFrames <= 0)
        {
            throw new HostMessageException("pages.gifFrames.errors.notGif");
        }

        if (totalFrames > MaxFrames)
        {
            throw new HostMessageException(
                "pages.gifFrames.errors.tooManyFrames",
                new Dictionary<string, string> { ["count"] = totalFrames.ToString(), ["max"] = MaxFrames.ToString() });
        }

        int[] delays = ReadDelays(image, totalFrames);

        // 区间：1-based 且两端都含；to <= 0 表示"到最后一帧"
        int from = Math.Clamp(request.FromFrame <= 0 ? 1 : request.FromFrame, 1, totalFrames);
        int to = request.ToFrame <= 0 ? totalFrames : Math.Clamp(request.ToFrame, 1, totalFrames);
        if (to < from)
        {
            throw new HostMessageException("pages.gifFrames.errors.invalidRange");
        }

        string baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(request.InputPath));
        var frames = new List<GifFrameResult>();
        for (int index = from - 1; index < to; index += 1)
        {
            image.SelectActiveFrame(dimension, index);
            string fileName = $"{baseName}_{index + 1:D3}.png";
            string fullPath = Path.Combine(outputDirectory, fileName);
            image.Save(fullPath, ImageFormat.Png);
            frames.Add(new GifFrameResult(index + 1, delays[index], fullPath, image.Width, image.Height));
        }

        return new GifSplitResult(totalFrames, from, to, outputDirectory, frames);
    }

    /// <summary>
    /// 把多张图片合成为 GIF。
    /// </summary>
    /// <param name="request">输入图列表 / 输出路径 / 延时 / 循环 / 最大宽度。</param>
    /// <returns>合成结果与成品尺寸。</returns>
    /// <exception cref="HostMessageException">没有输入、文件缺失、输出路径非法。</exception>
    public static GifComposeResult Compose(GifComposeRequest request)
    {
        var paths = (request.InputPaths ?? []).Where(path => !string.IsNullOrWhiteSpace(path)).ToList();
        if (paths.Count == 0)
        {
            throw new HostMessageException("pages.gifFrames.errors.noInput");
        }

        string? missing = paths.FirstOrDefault(path => !File.Exists(path));
        if (missing is not null)
        {
            throw new HostMessageException(
                "pages.gifFrames.errors.inputMissing",
                new Dictionary<string, string> { ["path"] = missing });
        }

        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            throw new HostMessageException("pages.gifFrames.errors.outputRequired");
        }

        int delay = Math.Clamp(request.DelayMs <= 0 ? 100 : request.DelayMs, 10, 10_000);
        int repeat = Math.Clamp(request.LoopCount, 0, 65_535);
        GifQuality quality = ParseQuality(request.Quality);

        var images = new List<Image>();
        try
        {
            foreach (string path in paths)
            {
                images.Add(Image.FromFile(path));
            }

            int canvasWidth = images.Max(item => item.Width);
            int canvasHeight = images.Max(item => item.Height);

            int maxWidth = request.MaxWidth;
            if (maxWidth > 0 && canvasWidth > maxWidth)
            {
                double factor = (double)maxWidth / canvasWidth;
                canvasWidth = maxWidth;
                canvasHeight = Math.Max(1, (int)Math.Round(canvasHeight * factor));
            }

            if (canvasWidth > MaxCanvasSide || canvasHeight > MaxCanvasSide)
            {
                throw new HostMessageException(
                    "pages.gifFrames.errors.canvasTooLarge",
                    new Dictionary<string, string> { ["width"] = canvasWidth.ToString(), ["height"] = canvasHeight.ToString() });
            }

            string? directory = Path.GetDirectoryName(request.OutputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            int frameCount = 0;
            using (var creator = new AnimatedGifCreator(request.OutputPath, delay, repeat))
            {
                foreach (Image source in images)
                {
                    using var canvas = new Bitmap(canvasWidth, canvasHeight, PixelFormat.Format32bppArgb);
                    using (Graphics graphics = Graphics.FromImage(canvas))
                    {
                        graphics.Clear(Color.White);
                        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

                        double scale = Math.Min((double)canvasWidth / source.Width, (double)canvasHeight / source.Height);
                        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
                        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
                        int x = (canvasWidth - width) / 2;
                        int y = (canvasHeight - height) / 2;
                        graphics.DrawImage(source, x, y, width, height);
                    }

                    creator.AddFrame(canvas, delay, quality);
                    frameCount += 1;
                }
            }

            var info = new FileInfo(request.OutputPath);
            return new GifComposeResult(frameCount, request.OutputPath, canvasWidth, canvasHeight, info.Exists ? info.Length : 0);
        }
        finally
        {
            foreach (Image image in images)
            {
                image.Dispose();
            }
        }
    }

    /// <summary>
    /// 读每帧延时（毫秒）；属性缺失时按 100ms 兜底。
    /// </summary>
    /// <param name="image">已加载的 GIF。</param>
    /// <param name="frameCount">帧数。</param>
    /// <returns>与帧数等长的延时数组。</returns>
    private static int[] ReadDelays(Image image, int frameCount)
    {
        var delays = new int[frameCount];
        Array.Fill(delays, 100);

        try
        {
            PropertyItem? property = image.GetPropertyItem(FrameDelayPropertyId);
            if (property?.Value is null)
            {
                return delays;
            }

            for (int index = 0; index < frameCount && (index + 1) * 4 <= property.Value.Length; index += 1)
            {
                int centiseconds = BitConverter.ToInt32(property.Value, index * 4);
                if (centiseconds > 0)
                {
                    delays[index] = centiseconds * 10;
                }
            }
        }
        catch (ArgumentException)
        {
            // 有些 GIF 没有该属性块：用默认延时
        }

        return delays;
    }

    /// <summary>
    /// 前端字符串 → 量化档位。
    /// </summary>
    /// <param name="quality">`default` / `bit8` / `bit4` / `grayscale`。</param>
    /// <returns>量化档位。</returns>
    private static GifQuality ParseQuality(string? quality) => (quality ?? string.Empty).ToLowerInvariant() switch
    {
        "default" => GifQuality.Default,
        "bit4" => GifQuality.Bit4,
        "grayscale" => GifQuality.Grayscale,
        _ => GifQuality.Bit8,
    };

    /// <summary>
    /// 清掉文件名里的非法字符（帧文件名要能直接双击打开）。
    /// </summary>
    /// <param name="name">原文件名。</param>
    /// <returns>安全文件名。</returns>
    private static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder(name.Length);
        foreach (char ch in name)
        {
            builder.Append(invalid.Contains(ch) ? '_' : ch);
        }

        string result = builder.ToString().Trim();
        return string.IsNullOrEmpty(result) ? "frame" : result;
    }
}

/// <summary>
/// GIF 基本信息。
/// </summary>
/// <param name="TotalFrames">总帧数。</param>
/// <param name="Width">宽。</param>
/// <param name="Height">高。</param>
/// <param name="DurationMs">总时长（毫秒，按帧延时累加）。</param>
/// <param name="SizeBytes">文件大小（字节）。</param>
public sealed record GifInfoResult(int TotalFrames, int Width, int Height, int DurationMs, long SizeBytes);

/// <summary>
/// 拆帧请求。
/// </summary>
/// <param name="InputPath">GIF 路径。</param>
/// <param name="OutputDirectory">输出目录（空则用 GIF 同级的 `名称_frames`）。</param>
/// <param name="FromFrame">起始帧（1 起，含）。</param>
/// <param name="ToFrame">结束帧（1 起，含；0 表示到最后一帧）。</param>
public sealed record GifSplitRequest(string InputPath, string OutputDirectory, int FromFrame, int ToFrame);

/// <summary>
/// 单帧导出结果。
/// </summary>
/// <param name="Index">帧序号（1 起）。</param>
/// <param name="DelayMs">该帧延时（毫秒）。</param>
/// <param name="Path">PNG 路径。</param>
/// <param name="Width">宽。</param>
/// <param name="Height">高。</param>
public sealed record GifFrameResult(int Index, int DelayMs, string Path, int Width, int Height);

/// <summary>
/// 拆帧结果。
/// </summary>
/// <param name="TotalFrames">GIF 总帧数。</param>
/// <param name="FromFrame">实际起始帧。</param>
/// <param name="ToFrame">实际结束帧。</param>
/// <param name="OutputDirectory">输出目录。</param>
/// <param name="Frames">导出的帧。</param>
public sealed record GifSplitResult(
    int TotalFrames,
    int FromFrame,
    int ToFrame,
    string OutputDirectory,
    IReadOnlyList<GifFrameResult> Frames);

/// <summary>
/// 合成请求。
/// </summary>
/// <param name="InputPaths">输入图片（按顺序成帧）。</param>
/// <param name="OutputPath">输出 GIF 路径。</param>
/// <param name="DelayMs">帧延时（毫秒）。</param>
/// <param name="LoopCount">循环次数（0 = 无限）。</param>
/// <param name="MaxWidth">最大宽度（0 = 不缩放）。</param>
/// <param name="Quality">量化档位（bit8 / bit4 / grayscale / default）。</param>
public sealed record GifComposeRequest(
    IReadOnlyList<string> InputPaths,
    string OutputPath,
    int DelayMs,
    int LoopCount,
    int MaxWidth,
    string Quality);

/// <summary>
/// 合成结果。
/// </summary>
/// <param name="FrameCount">写入的帧数。</param>
/// <param name="Path">GIF 路径。</param>
/// <param name="Width">画布宽。</param>
/// <param name="Height">画布高。</param>
/// <param name="SizeBytes">文件大小（字节）。</param>
public sealed record GifComposeResult(int FrameCount, string Path, int Width, int Height, long SizeBytes);
