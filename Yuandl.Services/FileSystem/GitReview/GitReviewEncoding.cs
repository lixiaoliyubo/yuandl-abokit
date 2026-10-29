using System.Text;

namespace Yuandl.Services.FileSystem.GitReview;

/// <summary>
/// 字节解码与 git <c>-z</c> 输出切分（移植自 GitDiffReviewer EncodingUtil）。
/// </summary>
/// <remarks>
/// 🔴 顺序不能反：先按**严格 UTF-8** 解码，失败才回退 GB18030 —— 这是「GBK 文件不乱码」的根。
/// 另外在源实现之上补了 <see cref="Detect"/>（BOM/启发式编码探测）与 <see cref="WriteWithEncoding"/>，
/// 供「编辑保存保留原编码」使用（源实现保存时一律 UTF-8，会把 GBK 文件改编码，属缺陷不照搬）。
/// </remarks>
public static class GitReviewEncoding
{
    static GitReviewEncoding()
    {
        // GB18030 解码需要注册 CodePages provider
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>受支持的输出编码名（随 FileContent 下发给前端展示）。</summary>
    public const string Utf8 = "utf-8";
    public const string Utf8Bom = "utf-8-bom";
    public const string Utf16Le = "utf-16-le";
    public const string Gb18030 = "gb18030";

    /// <summary>先按严格 UTF-8 解码，失败再回退 GB18030。</summary>
    public static string Decode(byte[] bytes)
    {
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding("GB18030").GetString(bytes);
        }
    }

    /// <summary>
    /// 按 0x00 字节切分。必须先切字节再逐段解码，
    /// 禁止整段先 <c>UTF8.GetString</c> 再切 —— 否则 GBK 路径会被解坏。
    /// </summary>
    public static List<byte[]> SplitNul(byte[] buf)
    {
        var list = new List<byte[]>();
        int start = 0;
        for (int i = 0; i < buf.Length; i++)
        {
            if (buf[i] == 0)
            {
                list.Add(buf[start..i]);
                start = i + 1;
            }
        }
        if (start < buf.Length)
        {
            list.Add(buf[start..]);
        }
        return list;
    }

    /// <summary>
    /// 探测文件字节流的编码（编辑保存「保留原编码」用）。
    /// 优先级：UTF-8 BOM → UTF-16 LE/BE BOM → 严格 UTF-8 → GB18030。
    /// </summary>
    public static string Detect(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Utf8Bom;
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Utf16Le;
        }
        // UTF-16 BE BOM：按 LE 之外的 BOM 记，保存时补写回
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Utf16Le;
        }
        try
        {
            new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return Utf8;
        }
        catch (DecoderFallbackException)
        {
            return Gb18030;
        }
    }

    /// <summary>按 <see cref="Detect"/> 给出的编码名取写回编码（无 BOM 的 UTF-8 写回时也不带 BOM）。</summary>
    public static Encoding Resolve(string encodingName) => encodingName switch
    {
        Utf8Bom => new UTF8Encoding(true),
        Utf16Le => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
        Gb18030 => Encoding.GetEncoding("GB18030"),
        _ => new UTF8Encoding(false),
    };

    /// <summary>按探测到的编码把内容写回文件（原子替换：临时文件 + Move）。</summary>
    public static void WriteWithEncoding(string fullPath, string content, string encodingName)
    {
        string dir = Path.GetDirectoryName(fullPath) ?? string.Empty;
        if (dir.Length > 0)
        {
            Directory.CreateDirectory(dir);
        }
        string tmp = fullPath + ".gitreview.tmp";
        File.WriteAllText(tmp, content, Resolve(encodingName));
        File.Move(tmp, fullPath, overwrite: true);
    }
}
