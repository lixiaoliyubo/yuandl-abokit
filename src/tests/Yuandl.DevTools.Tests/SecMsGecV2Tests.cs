// 【模块】src/tests/Yuandl.DevTools.Tests/SecMsGecV2Tests.cs
// 【性质】测试：Sec-MS-GEC v2 令牌算法对拍（向量来自 edge-tts 官方 drm.py 真实输出）
using Yuandl.Services.Speech;
using Xunit;

namespace Yuandl.DevTools.Tests;

/// <summary>
/// Sec-MS-GEC v2 令牌的移植对拍测试。
/// </summary>
/// <remarks>
/// 向量用 Python 侧 edge-tts 官方 <c>drm.py</c>（<c>generate_sec_ms_gec_v2</c>）按相同时间戳算出；
/// 其中 1791888000 是社区公告的官方抓包向量（edge-tts issues/290 系列）。
/// C# 实现与 Python 实现逐字节一致才算移植成功——差一位全错且无法用标准库对照。
/// </remarks>
public class SecMsGecV2Tests
{
    /// <summary>
    /// 对拍固定时间戳向量（含官方向量、纪元起点、当前年份的两组同窗口时间戳）。
    /// </summary>
    /// <param name="unixTimestamp">Unix 时间戳（秒）。</param>
    /// <param name="expected">Python 侧算出的期望令牌。</param>
    [Theory]
    [InlineData(1791888000, "492D7694A183A45E-56E821F95D4579C5B7C7E33DC7303FF379EC36D510213555BBBB9EB17EF15876")]
    [InlineData(0, "52BC7A17B50DFEC9-28C4394775C8751CD2F6859C030C06DB1489ACAB3B3A7651831FC26895177ED6")]
    [InlineData(1762732800, "5191E245302DCE2D-9AF871B52E30B58D6D121C4D81EFA94C23823B01D8628F679D22AF0D9E202A17")]
    [InlineData(1762733000, "5191E245302DCE2D-9AF871B52E30B58D6D121C4D81EFA94C23823B01D8628F679D22AF0D9E202A17")]
    public void Generate_MatchesReferenceVectors(double unixTimestamp, string expected)
    {
        Assert.Equal(expected, SecMsGecV2.Generate(unixTimestamp));
    }

    /// <summary>
    /// 同一 5 分钟窗口内不同时间戳必须产出同一令牌（窗口对齐语义）。
    /// </summary>
    [Fact]
    public void Generate_RoundsToFiveMinuteWindow()
    {
        string first = SecMsGecV2.Generate(1762732800);
        string second = SecMsGecV2.Generate(1762732999);
        Assert.Equal(first, second);
    }
}
