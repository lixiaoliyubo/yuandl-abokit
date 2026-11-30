using Xunit;
using Yuandl.Services.Media;

namespace Yuandl.DevTools.Tests;

/// <summary>
/// 抖音链接识别单测（不联网，只校验域名判定与分发前提）。
/// </summary>
/// <remarks>
/// 联网解析由 <see cref="VideoLinkService.ParseAsync"/> 在宿主里执行，单测不覆盖网络路径，
/// 避免 CI 依赖外网与平台反爬状态。
/// </remarks>
public class DouyinLinkServiceTests
{
    /// <summary>
    /// 短链、主站、分享站都应命中抖音判定。
    /// </summary>
    /// <param name="url">待判定的链接。</param>
    [Theory]
    [InlineData("https://v.douyin.com/RCcgT3NRWd8/")]
    [InlineData("https://www.douyin.com/video/7634386250627091762")]
    [InlineData("https://www.iesdouyin.com/share/video/7634386250627091762/?region=CN")]
    [InlineData("https://m.douyin.com/share/video/7634386250627091762")]
    public void IsDouyinUrl_识别抖音系域名(string url) => Assert.True(DouyinLinkService.IsDouyinUrl(url));

    /// <summary>
    /// 其他站点与非链接文本不应命中抖音判定（否则会被错误分流到抖音解析器）。
    /// </summary>
    /// <param name="url">待判定的链接。</param>
    [Theory]
    [InlineData("https://www.bilibili.com/video/BV1xx411c7mD")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://notdouyin.com/video/123")]
    [InlineData("随便一段文字")]
    [InlineData("")]
    public void IsDouyinUrl_排除其他站点(string url) => Assert.False(DouyinLinkService.IsDouyinUrl(url));
}
