// 【宿主桥接】Yuandl.DevTools/Bridge/common/NativeBridge.Icons.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json;
using Yuandl.Services.Icons;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——文件图标提取（进程管理 / 软件管理共用的图标列）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么单独一个批量方法</b>，而不是把图标塞进 <c>ListProcesses</c> /
/// <c>ListInstalledApps</c> 的每一行：
/// </para>
/// <list type="number">
/// <item>两个列表页的图标来源不同（进程取可执行文件路径，软件取注册表 <c>DisplayIcon</c>），
/// 但提取逻辑相同，抽成一条通道才不会两份实现。</item>
/// <item>列表可以先渲染（用户立刻看到行），图标随后补齐；把图标塞进列表会让
/// 首次渲染多等一个"最慢的那个图标"。</item>
/// <item>同一张 exe 会被多个进程/软件引用，批量去重 + 宿主侧缓存之后，
/// 第二次刷新的图标请求基本是纯查表。</item>
/// </list>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 批量取文件图标。入参是**路径数组的 JSON**（前端已去重，宿主仍会再去一次）。
    /// </summary>
    /// <param name="pathsJson">路径数组 JSON，如 <c>["C:\\a.exe","C:\\b.exe"]</c>。</param>
    /// <returns><c>{ ok:true, data:[{ path, dataUri }] }</c>。<c>path</c> 是**前端原样回传的串**，不是规范化后的路径 —— 前端按自己发来的串查表，省掉"前后端归一化口径不一致"的隐患。</returns>
    public Task<string> GetFileIcons(string pathsJson)
    {
        if (string.IsNullOrWhiteSpace(pathsJson))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.errors.InvalidParams"));
        }

        string[]? requested;
        try
        {
            requested = JsonSerializer.Deserialize<string[]>(pathsJson, BridgeJson.Api);
        }
        catch (JsonException ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }

        if (requested is null || requested.Length == 0)
        {
            return Task.FromResult(BridgeResult.OkJson(Array.Empty<FileIconDto>()));
        }

        // 🔴 必须丢到线程池：COM 宿主对象的方法体是在 **UI 线程**上执行的，
        // 而图标提取是纯 CPU/GDI+ 的重活（~150 个路径串行要几百毫秒）。
        // 在方法体里同步跑完会把主窗口连同 WebView 一起冻住 —— 表现为"刷新进程列表时界面卡一下"。
        return Task.Run(() =>
        {
            try
            {
                string[] normalized = new string[requested.Length];
                for (int i = 0; i < requested.Length; i++)
                {
                    normalized[i] = FileIconExtractor.Resolve(requested[i]);
                }

                // 先并行把"去重后的规范化路径"提取完，后面逐条回填就全是查表
                FileIconExtractor.Prefetch(normalized.Distinct(StringComparer.OrdinalIgnoreCase));

                var result = new List<FileIconDto>(requested.Length);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < requested.Length; i++)
                {
                    string key = requested[i] ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
                    {
                        continue;
                    }

                    result.Add(new FileIconDto
                    {
                        Path = key,
                        DataUri = FileIconExtractor.ToDataUri(normalized[i]),
                    });
                }

                return BridgeResult.OkJson(result);
            }
            catch (Exception ex)
            {
                return BridgeResult.FailJson("IconFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
            }
        });
    }
}
