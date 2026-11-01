// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.AssemblyInspect.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.Text.Json;
using Yuandl.Common.Bridge;
using Yuandl.Services.Reflection;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域 —— .NET 程序集查看器（附录 B-4）。
/// </summary>
/// <remarks>
/// <para>
/// <b>解决什么问题</b>：拿到一个来路不明的 dll / exe，想知道它面向哪个框架、引了谁、
/// 有哪些公开类型 —— 以前要么装 ILSpy 要么写小项目试引。这里只读解析 PE + CLR 元数据
/// 即可回答，**不加载、不执行任何代码**，依赖缺失也不影响查看。
/// </para>
/// <para>
/// 🔴 解析放 <see cref="Task.Run(Action)"/>：几十 MB 的程序集读完元数据要几百毫秒，
/// 桥接调用线程是 WebView2 的消息线程，卡住会连带界面一起卡。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 解析一个 .NET 程序集（或任意 PE 文件）。
    /// </summary>
    /// <param name="path">文件绝对路径。</param>
    /// <param name="optionsJson">解析选项 JSON（<c>{ includeInternal }</c>；空串用默认）。</param>
    /// <returns>统一桥接结果 JSON，<c>data</c> 为 <see cref="AssemblyInspectResult"/>。</returns>
    public async Task<string> AssemblyInspect(string path, string optionsJson)
    {
        AssemblyInspectOptions? options;
        try
        {
            options = string.IsNullOrWhiteSpace(optionsJson)
                ? null
                : BridgeJson.Deserialize<AssemblyInspectOptions>(optionsJson);
        }
        catch (JsonException ex)
        {
            return BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.paramInvalid");
        }

        try
        {
            AssemblyInspectResult result = await Task.Run(() => AssemblyInspectService.Inspect(path ?? string.Empty, options))
                .ConfigureAwait(false);
            return BridgeResult.OkJson(result);
        }
        catch (Exception ex)
        {
            return BridgeResult.FailJsonFromException("AssemblyInspectFailed", ex);
        }
    }

    /// <summary>
    /// 程序集解析自检：解析宿主自身的 dll，验证托管身份、引用、类型与目标框架都能读出来。
    /// </summary>
    /// <returns>自检报告（逐行）。</returns>
    /// <remarks>
    /// 🔴 选宿主自身当标本：它一定是托管程序集、一定有引用和类型；
    /// 再拿一个原生 dll（WebView2Loader）验证「非托管文件」的降级路径。
    /// </remarks>
    internal static string SelfTestAssemblyInspect()
    {
        System.Text.StringBuilder sb = new();
        string baseDir = AppContext.BaseDirectory;
        string managed = System.IO.Path.Combine(baseDir, "Yuandl.Services.dll");
        // Debug 输出里原生 dll 在 runtimes/win-<arch>/native 下；两层兜底，都找不到就跳过非托管断言
        string native = new[]
        {
            System.IO.Path.Combine(baseDir, "WebView2Loader.dll"),
            System.IO.Path.Combine(baseDir, "runtimes", "win-arm64", "native", "WebView2Loader.dll"),
            System.IO.Path.Combine(baseDir, "runtimes", "win-x64", "native", "WebView2Loader.dll"),
        }.FirstOrDefault(System.IO.File.Exists) ?? string.Empty;

        try
        {
            AssemblyInspectResult result = AssemblyInspectService.Inspect(managed);
            sb.AppendLine($"[asm] managed={result.IsManaged} name={result.AssemblyName} ver={result.AssemblyVersion} machine={result.Machine}");
            sb.AppendLine($"[asm] tfm={result.TargetFramework} refs={result.References.Count} types={result.TypeCount} ns={result.NamespaceCount} attrs={result.Attributes.Count} {result.ElapsedMs}ms");
            string? systemRuntime = result.References.FirstOrDefault(r => r.Name == "System.Runtime")?.Version;
            sb.AppendLine($"[asm] 引用含 System.Runtime={systemRuntime is not null}（版本 {systemRuntime ?? "-"}）");
            sb.AppendLine($"[asm] 首个类型={result.Types.Count} 个中第一个：{result.Types[0].Namespace}.{result.Types[0].Name} kind={result.Types[0].Kind}");
        }
        catch (Exception ex)
        {
            sb.AppendLine($"[asm] 托管解析失败：{ex.GetType().Name}: {ex.Message}");
        }

        if (native.Length > 0)
        {
            try
            {
                AssemblyInspectResult result = AssemblyInspectService.Inspect(native);
                sb.AppendLine($"[asm/native] managed={result.IsManaged} machine={result.Machine} 名称={result.FileName}（应为非托管降级路径）");
            }
            catch (Exception ex)
            {
                sb.AppendLine($"[asm/native] 非托管解析失败：{ex.GetType().Name}: {ex.Message}");
            }
        }
        else
        {
            sb.AppendLine("[asm/native] 未找到原生 dll，跳过非托管降级断言");
        }

        return sb.ToString().TrimEnd();
    }
}
