// 【模块】src/Yuandl.Services/Gif/GifClass.cs
// 【宿主内部】支撑层，未发现桥接类直接引用（供宿主其它模块使用）

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

#nullable disable

namespace Yuandl.Services.Gif;

/// <summary>
/// GIF 结构解析器：把已编码的 GIF 字节流拆成签名、屏幕描述符、调色板、图像描述符与图像数据，
/// 供合成/重写工具按块处理。
/// </summary>
public class GifClass
{
    /// <summary>
    /// GIF 数据块类型标识字节。
    /// </summary>
    public enum GifBlockType
    {
        /// <summary>
        /// 图像描述符块（<c>0x2C</c>）。
        /// </summary>
        ImageDescriptor = 0x2C,
        /// <summary>
        /// 扩展块（<c>0x21</c>）。
        /// </summary>
        Extension = 0x21,
        /// <summary>
        /// 文件结束块（<c>0x3B</c>）。
        /// </summary>
        Trailer = 0x3B
    }

    /// <summary>
    /// GIF 版本号。
    /// </summary>
    public enum GifVersion
    {
        /// <summary>
        /// 87a 版本（不支持动画与透明）。
        /// </summary>
        GIF87a,
        /// <summary>
        /// 89a 版本（支持动画与透明）。
        /// </summary>
        GIF89a
    }

    /// <summary>
    /// 调色板字节（全局或最近一次局部调色板）。
    /// </summary>
    public List<byte> ColorTable = new List<byte>();
    /// <summary>
    /// 文件头 6 字节签名（<c>GIF87a</c> / <c>GIF89a</c>）。
    /// </summary>
    public List<byte> GifSignature = new List<byte>();
    /// <summary>
    /// 图像数据块（含 LZW 最小码长与各数据子块）。
    /// </summary>
    public List<byte> ImageData = new List<byte>();
    /// <summary>
    /// 图像描述符块 10 字节。
    /// </summary>
    public List<byte> ImageDescriptor = new List<byte>();
    /// <summary>
    /// 逻辑屏幕描述符块 7 字节。
    /// </summary>
    public List<byte> ScreenDescriptor = new List<byte>();

    /// <summary>
    /// 解析出的版本号，默认 <see cref="GifVersion.GIF87a"/>，由签名解析结果覆盖。
    /// </summary>
    public GifVersion Version = GifVersion.GIF87a;

    /// <summary>
    /// 把位图按指定质量编码为 GIF，并逐块解析填充各字段。
    /// </summary>
    /// <param name="img">源图像。</param>
    /// <param name="quality">GIF 编码质量。</param>
    public void LoadGifPicture(Image img, GifQuality quality)
    {
        List<byte> dataList;

        using (var ms = new MemoryStream())
        {
            img.SaveGif(ms, quality);
            dataList = new List<byte>(ms.ToArray());
        }

        if (!AnalyzeGifSignature(dataList)) throw new Exception("File is not a gif!");

        AnalyzeScreenDescriptor(dataList);

        var blockType = GetTypeOfNextBlock(dataList);

        while (blockType != GifBlockType.Trailer)
        {
            switch (blockType)
            {
                case GifBlockType.ImageDescriptor:
                    AnalyzeImageDescriptor(dataList);
                    break;
                case GifBlockType.Extension:
                    ThrowAwayExtensionBlock(dataList);
                    break;
            }

            blockType = GetTypeOfNextBlock(dataList);
        }
    }

    /// <summary>
    /// 读取前 6 字节签名并识别版本号。
    /// </summary>
    /// <param name="gifData">待解析的字节流，解析后会移除已消费的字节。</param>
    /// <returns>签名可识别时为 <c>true</c>；非 GIF 数据返回 <c>false</c>。</returns>
    private bool AnalyzeGifSignature(List<byte> gifData)
    {
        for (int i = 0; i < 6; i++) GifSignature.Add(gifData[i]);

        gifData.RemoveRange(0, 6);

        List<char> chars = GifSignature.ConvertAll(ByteToChar);

        string s = new string(chars.ToArray());

        if (s == GifVersion.GIF89a.ToString()) Version = GifVersion.GIF89a;
        else if (s == GifVersion.GIF87a.ToString()) Version = GifVersion.GIF87a;
        else return false;

        return true;
    }

    /// <summary>
    /// 单字节转字符（按 ASCII 直接强转）。
    /// </summary>
    /// <param name="b">待转换的字节。</param>
    /// <returns>对应的字符。</returns>
    private char ByteToChar(byte b)
    {
        return (char)b;
    }

    /// <summary>
    /// 解析逻辑屏幕描述符 7 字节，存在全局调色板时一并读入。
    /// </summary>
    /// <param name="gifData">待解析的字节流，解析后会移除已消费的字节。</param>
    private void AnalyzeScreenDescriptor(List<byte> gifData)
    {
        for (int i = 0; i < 7; i++) ScreenDescriptor.Add(gifData[i]);

        gifData.RemoveRange(0, 7);

        // if the first bit of the fifth byte is set the GlobelColorTable follows this block

        bool globalColorTableFollows = (ScreenDescriptor[4] & 0x80) != 0;

        if (globalColorTableFollows)
        {
            int pixel = ScreenDescriptor[4] & 0x07;

            int lengthOfColorTableInByte = 3 * (int)Math.Pow(2, pixel + 1);

            for (int i = 0; i < lengthOfColorTableInByte; i++) ColorTable.Add(gifData[i]);

            gifData.RemoveRange(0, lengthOfColorTableInByte);
        }

        ScreenDescriptor[4] = (byte)(ScreenDescriptor[4] & 0x7F);
    }

    /// <summary>
    /// 读取下一个块的类型标识（只看不消费）。
    /// </summary>
    /// <param name="gifData">待解析的字节流。</param>
    /// <returns>首字节对应的块类型。</returns>
    private GifBlockType GetTypeOfNextBlock(List<byte> gifData)
    {
        var blockType = (GifBlockType)gifData[0];

        return blockType;
    }

    /// <summary>
    /// 解析图像描述符 10 字节，处理局部调色板后继续读取图像数据。
    /// </summary>
    /// <param name="gifData">待解析的字节流，解析后会移除已消费的字节。</param>
    private void AnalyzeImageDescriptor(List<byte> gifData)
    {
        for (int i = 0; i < 10; i++) ImageDescriptor.Add(gifData[i]);

        gifData.RemoveRange(0, 10);

        // get ColorTable if exists

        bool localColorMapFollows = (ImageDescriptor[9] & 0x80) != 0;

        if (localColorMapFollows)
        {
            int pixel = ImageDescriptor[9] & 0x07;

            int lengthOfColorTableInByte = 3 * (int)Math.Pow(2, pixel + 1);

            ColorTable.Clear();

            for (int i = 0; i < lengthOfColorTableInByte; i++) ColorTable.Add(gifData[i]);

            gifData.RemoveRange(0, lengthOfColorTableInByte);
        }
        else
        {
            int lastThreeBitsOfGlobalTableDescription = ScreenDescriptor[4] & 0x07;

            ImageDescriptor[9] = (byte)(ImageDescriptor[9] & 0xF8);

            ImageDescriptor[9] = (byte)(ImageDescriptor[9] | lastThreeBitsOfGlobalTableDescription);
        }

        ImageDescriptor[9] = (byte)(ImageDescriptor[9] | 0x80);

        GetImageData(gifData);
    }

    /// <summary>
    /// 读取图像数据子块，直到遇到块终止符 <c>0x00</c>。
    /// </summary>
    /// <param name="gifData">待解析的字节流，解析后会移除已消费的字节。</param>
    private void GetImageData(List<byte> gifData)
    {
        ImageData.Add(gifData[0]);

        gifData.RemoveAt(0);

        while (gifData[0] != 0x00)
        {
            int countOfFollowingDataBytes = gifData[0];

            for (int i = 0; i <= countOfFollowingDataBytes; i++) ImageData.Add(gifData[i]);

            gifData.RemoveRange(0, countOfFollowingDataBytes + 1);
        }

        ImageData.Add(gifData[0]);

        gifData.RemoveAt(0);
    }

    /// <summary>
    /// 跳过扩展块：丢弃标识字节与各数据子块，直到块终止符。
    /// </summary>
    /// <param name="gifData">待解析的字节流，解析后会移除已消费的字节。</param>
    private void ThrowAwayExtensionBlock(List<byte> gifData)
    {
        gifData.RemoveRange(0, 2); // Delete ExtensionBlockIndicator and ExtensionDetermination

        while (gifData[0] != 0) gifData.RemoveRange(0, gifData[0] + 1);

        gifData.RemoveAt(0);
    }
}
