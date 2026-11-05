// 【宿主桥接】Yuandl.DevTools/Bridge/files/NativeBridge.BatchRename.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Text.Json;
using Yuandl.Common.Bridge;
using Yuandl.Services.FileSystem;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 文件批量重命名（§2.1）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么在宿主</b>：批量改名要拿到**完整路径**（网页拿不到）、要做两阶段原子化改名、
/// 要把撤销清单写到用户目录 —— 这些只有原生侧做得到。
/// </para>
/// <para>
/// 🔴 <b>干跑前置</b>：预览与执行走同一套规则链与冲突检测；执行阶段仍会再检一次
/// （预览后外部可能新建了同名文件），目标位被占的条目拒绝而不是覆盖。
/// </para>
/// <para>
/// 🔴 <b>宿主不产文案</b>：错误码（invalidChars / reservedName / pathTooLong /
/// duplicateTarget / targetExists）是稳定标识，说明文案由前端词条渲染。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 批量重命名服务（无状态）。
    /// </summary>
    private static readonly BatchRenameService BatchRenameServiceInstance = new();

    /// <summary>
    /// 干跑预览：返回逐条 <c>原名 → 新名</c> 判定（不落盘）。
    /// </summary>
    /// <param name="optionsJson">规则链选项 JSON（<see cref="BatchRenameService.RenameOptions"/>，camelCase）。</param>
    /// <returns>桥接 JSON：含 <c>total</c> / <c>changed</c> / <c>entries</c> 等预览字段；目录不存在时为失败结构。</returns>
    public Task<string> BatchRenamePreview(string optionsJson) =>
        // 预览要递归枚举整个目录并逐条算新名（上万文件时是秒级）→ 线程池
        Task.Run(() => BatchRenameCore(optionsJson, execute: false));

    /// <summary>
    /// 执行改名（两阶段），返回执行结果与撤销清单路径。
    /// </summary>
    /// <param name="optionsJson">规则链选项 JSON，同 <see cref="BatchRenamePreview"/>。</param>
    /// <returns>桥接 JSON：含实际改名条数与 <c>undoFile</c> 撤销清单路径；目录不存在时为失败结构。</returns>
    public Task<string> BatchRenameExecute(string optionsJson) =>
        // 真正落盘改名（两阶段，含逐条 IO）→ 线程池，绝对不能占 UI 线程
        Task.Run(() => BatchRenameCore(optionsJson, execute: true));

    /// <summary>
    /// 撤销上一次执行（按撤销清单逆序恢复）。
    /// </summary>
    /// <param name="undoFileJson">形如 <c>{"undoFile":"C:\\...\\rename-undo-xxx.json"}</c> 的 JSON。</param>
    /// <returns>桥接 JSON：含恢复条数 <c>restored</c> 与逐条错误 <c>errors</c>；清单缺失或解析失败时为失败结构。</returns>
    public Task<string> BatchRenameUndo(string undoFileJson) =>
        // 逆序恢复同样是一次次文件 IO → 线程池
        Task.Run(() => BatchRenameUndoCore(undoFileJson));

    /// <summary>
    /// <see cref="BatchRenameUndo"/> 的实际工作（线程池执行）。
    /// </summary>
    /// <param name="undoFileJson">撤销清单路径 JSON。</param>
    /// <returns>恢复结果的桥接 JSON。</returns>
    private Task<string> BatchRenameUndoCore(string undoFileJson)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(undoFileJson ?? "{}");
            string undoFile = document.RootElement.TryGetProperty("undoFile", out JsonElement element)
                ? element.GetString() ?? string.Empty
                : string.Empty;
            if (string.IsNullOrWhiteSpace(undoFile) || !File.Exists(undoFile))
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "UndoFileNotFound",
                    undoFile,
                    "pages.host.detail.failed",
                    new { detail = undoFile }));
            }

            (int restored, List<string> errors) = BatchRenameServiceInstance.Undo(undoFile);
            return Task.FromResult(BridgeResult.OkJson(new
            {
                restored,
                errors,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("UndoFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 预览 / 执行共用实现体。
    /// </summary>
    /// <param name="optionsJson">规则链选项 JSON。</param>
    /// <param name="execute">false 干跑；true 落盘改名。</param>
    /// <returns>桥接 JSON：成功含 <c>folder</c> / <c>total</c> / <c>changed</c> / <c>entries</c> / <c>undoFile</c>；异常时统一失败结构。</returns>
    private static Task<string> BatchRenameCore(string optionsJson, bool execute)
    {
        try
        {
            BatchRenameService.RenameOptions? options =
                BridgeJson.Deserialize<BatchRenameService.RenameOptions>(optionsJson ?? string.Empty);
            if (options is null || string.IsNullOrWhiteSpace(options.Folder) || !Directory.Exists(options.Folder))
            {
                return Task.FromResult(BridgeResult.FailJson(
                    "FolderNotFound",
                    options?.Folder ?? string.Empty,
                    "pages.host.detail.failed",
                    new { detail = options?.Folder ?? string.Empty }));
            }

            BatchRenameService.RenameOutcome outcome = execute
                ? BatchRenameServiceInstance.Execute(options)
                : BatchRenameServiceInstance.Preview(options);
            return Task.FromResult(BridgeResult.OkJson(new
            {
                folder = outcome.Folder,
                total = outcome.Total,
                changed = outcome.Changed,
                entries = outcome.Entries,
                undoFile = outcome.UndoFile,
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("BatchRenameFailed", ex.Message, "pages.host.detail.failed", new { detail = ex.Message }));
        }
    }
}
