// 【宿主桥接】Yuandl.DevTools/Bridge/common/NativeBridge.Data.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using Yuandl.Common.Helper;
using Yuandl.Services.Data;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 页面领域数据的通用 CRUD。
/// </summary>
/// <remarks>
/// <para>
/// <b>背景</b>：按 D2 决策（README §6.47），书签 / 剪贴板历史 / 常用颜色 /
/// 文件搜索过滤目录 / 远程桌面连接这 5 个页面的数据落在**远程库**。
/// 它们的取数逻辑是清一色的单表 CRUD，
/// 差别只在表名与列 —— 因此不写 5 套 Store + 5 套桥接，而是收拢到**泛型实现
/// （<see cref="AppTable{T}"/>）+ 白名单注册表（<see cref="AppTableRegistry"/>）**，
/// 桥接层只暴露 5 个按表名分发的方法。
/// </para>
/// <para>
/// <b>为什么在宿主侧</b>：数据库连接是进程级资源，且浏览器沙箱不允许页面直连数据库。
/// </para>
/// <para>
/// 🔴 <b>安全</b>：表名来自前端字符串，必须过 <see cref="AppTableRegistry"/> 白名单，
/// 未登记的表名回 <c>UnknownTable</c> —— 绝不允许把表名直接拼进 SQL。
/// </para>
/// <para>
/// <b>契约</b>：全部走统一 <c>BridgeResult</c>；实体 JSON 用 camelCase（<c>BridgeJson.Api</c>）。
/// 数据量都很小（最大的是书签 597 行），故 <see cref="DataList"/> 整表返回，筛选排序由前端做
/// —— 与改造前的 <c>localStorage</c> 行为一致，避免引入不必要的查询协议。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 取某张表的全部行。
    /// </summary>
    /// <param name="table">表名（须在白名单内）。</param>
    /// <returns>返回 <c>{ rows }</c>；表名未登记回 <c>UnknownTable</c> 等白名单错误码，查询异常回 <c>DataError</c>。</returns>
    public Task<string> DataList(string table)
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(table);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code!, string.Empty));
        }

        return Guard(() => BridgeResult.OkJson(new { rows = lookup.Table!.ListAll() }));
    }

    /// <summary>
    /// 向某张表插入一行，返回自增主键。
    /// </summary>
    /// <param name="table">表名（须在白名单内）。</param>
    /// <param name="json">实体 JSON。</param>
    /// <returns>返回 <c>{ id }</c>（自增主键）；插入失败回 <c>InsertFailed</c>，表名未登记回白名单错误码。</returns>
    public Task<string> DataInsert(string table, string json)
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(table);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code!, string.Empty));
        }

        return Guard(() =>
        {
            int id = lookup.Table!.Insert(json);
            return id > 0
                ? BridgeResult.OkJson(new { id })
                : BridgeResult.FailJson("InsertFailed", string.Empty, "pages.host.errors.InsertFailed");
        });
    }

    /// <summary>
    /// 向某张表批量插入（导入场景），返回受影响行数。
    /// </summary>
    /// <param name="table">表名（须在白名单内）。</param>
    /// <param name="jsonArray">实体 JSON 数组。</param>
    /// <returns>返回 <c>{ inserted }</c>（受影响行数）；JSON 非法或表名未登记时返回对应错误码。</returns>
    public Task<string> DataInsertMany(string table, string jsonArray)
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(table);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code!, string.Empty));
        }

        return Guard(() => BridgeResult.OkJson(new { inserted = lookup.Table!.InsertMany(jsonArray) }));
    }

    /// <summary>
    /// 更新一行（主键取自 JSON 里的 <c>id</c>）。
    /// </summary>
    /// <param name="table">表名（须在白名单内）。</param>
    /// <param name="json">实体 JSON。</param>
    /// <returns>返回 <c>{ affected }</c>（受影响行数，主键不存在时为 0）；JSON 非法或表名未登记时返回对应错误码。</returns>
    public Task<string> DataUpdate(string table, string json)
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(table);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code!, string.Empty));
        }

        return Guard(() => BridgeResult.OkJson(new { affected = lookup.Table!.Update(json) }));
    }

    /// <summary>
    /// 按主键删除一行。
    /// </summary>
    /// <param name="table">表名（须在白名单内）。</param>
    /// <param name="id">主键（字符串形态，桥接参数只支持字符串）。</param>
    /// <returns>返回 <c>{ removed }</c>（影响行数）；主键非整数回 <c>InvalidId</c>，表名未登记回白名单错误码。</returns>
    public Task<string> DataDelete(string table, string id)
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(table);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code!, string.Empty));
        }

        if (!int.TryParse(id, out int key))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        return Guard(() => BridgeResult.OkJson(new { removed = lookup.Table!.Delete(key) }));
    }

    /// <summary>
    /// 按主键批量删除（多选删除场景）。
    /// </summary>
    /// <param name="table">表名（须在白名单内）。</param>
    /// <param name="idList">逗号分隔的主键列表。</param>
    /// <returns>返回 <c>{ removed }</c>（影响行数）；列表为空 / 含非整数回 <c>InvalidId</c>，表名未登记回白名单错误码。</returns>
    public Task<string> DataDeleteMany(string table, string idList)
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(table);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code!, string.Empty));
        }

        if (!TryParseIdList(idList, out int[] keys))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        return Guard(() => BridgeResult.OkJson(new { removed = lookup.Table!.DeleteMany(keys) }));
    }

    /// <summary>
    /// 批量 DES 加密（字符串数组进、字符串数组出；一次往返处理一整列）。
    /// </summary>
    /// <param name="jsonArray">明文 JSON 数组，如 <c>["a","b"]</c>。</param>
    /// <returns>返回 <c>{ values }</c>（与入参等长的密文数组）；JSON 非法回 <c>InvalidPayload</c>。</returns>
    /// <remarks>
    /// 远程桌面连接的 <c>Host</c> / <c>UserName</c> / <c>PassWord</c> 三列在库里是
    /// <c>EncodeHelper.DESEncrypt</c> 的密文（旧 <c>RemoteDesktopPageViewModel</c> 写入前加密、
    /// 读取后解密）。前端不该自己实现 DES（密钥在宿主、算法要逐字节一致），故经此桥接。
    /// 之所以<b>批量</b>：逐字段调用会让 N 条连接产生 3N 次跨进程往返。
    /// </remarks>
    public Task<string> DesEncryptMany(string jsonArray) =>
        Guard(() => TransformCipher(jsonArray, EncodeHelper.DESEncrypt));

    /// <summary>
    /// 批量 DES 解密（对应 <see cref="DesEncryptMany"/>）。
    /// </summary>
    /// <param name="jsonArray">密文 JSON 数组。</param>
    /// <returns>返回 <c>{ values }</c>（与入参等长的明文数组）；JSON 非法回 <c>InvalidPayload</c>。</returns>
    public Task<string> DesDecryptMany(string jsonArray) =>
        Guard(() => TransformCipher(jsonArray, EncodeHelper.DESDecrypt));

    /// <summary>
    /// 把批量加/解密映射到统一的桥接返回结构。
    /// </summary>
    /// <param name="jsonArray">输入字符串数组的 JSON。</param>
    /// <param name="transform">单值转换（加或解）。</param>
    /// <returns>序列化后的 <c>{ values }</c> 成功结果；入参反序列化不出数组时返回 <c>InvalidPayload</c>。</returns>
    private static string TransformCipher(string jsonArray, Func<string, string> transform)
    {
        List<string>? values = BridgeJson.Deserialize<List<string>>(jsonArray);
        if (values is null)
        {
            return BridgeResult.FailJson("InvalidPayload", string.Empty, "pages.host.errors.InvalidPayload");
        }

        return BridgeResult.OkJson(new { values = values.Select(v => transform(v ?? string.Empty)).ToList() });
    }

    /// <summary>
    /// 把数据访问异常收敛成统一失败结果（与其它桥接方法同一约定），并**在线程池执行**。
    /// </summary>
    /// <param name="action">实际动作。</param>
    /// <returns>动作返回的 JSON；动作抛异常时返回 <c>DataError</c> 失败结果。</returns>
    /// <remarks>
    /// 🔴 <b>必须 <c>Task.Run</c></b>：宿主对象的方法体是在 <b>UI 线程</b>（创建 WebView2 的线程）
    /// 上同步执行的，而这里的动作是真实的数据库 IO（整表查询 / 批量插入 / DES 加解密）。
    /// 在 UI 线程跑完会把主窗口连同 WebView 一起冻住 —— 表现为「切换页面时卡一下、
    /// 有时直接无响应」（用户 2026-11-05 反馈）。同 <c>GetFileIcons</c> 的处理。
    /// <para>
    /// 线程安全：数据库客户端是 <c>SqlSugarScope</c>（官方文档明确可单例多线程使用，
    /// 内部按线程上下文取 client），无需额外加锁。
    /// </para>
    /// </remarks>
    private static Task<string> Guard(Func<string> action) =>
        Task.Run(() =>
        {
            try
            {
                return action();
            }
            catch (Exception ex)
            {
                // 业务失败不回异常（跨 COM 会被包成 E_INVALIDARG，前端无法辨识）
                return DataFail(ex);
            }
        });

    /// <summary>
    /// 把数据访问异常收敛成统一失败 JSON（<see cref="Guard"/> 与「表缺失特判」共用一份映射）。
    /// </summary>
    /// <param name="ex">捕获到的异常。</param>
    /// <returns>错误码 <c>DataError</c> + 异常原文作为 <c>detail</c> 的失败 JSON。</returns>
    private static string DataFail(Exception ex)
    {
        return BridgeResult.FailJson("DataError", ex.Message, "pages.host.detail.failed", new { detail = ex.Message });
    }

    /// <summary>
    /// 解析逗号分隔的主键列表。
    /// </summary>
    /// <param name="value">形如 <c>1,2,3</c> 的字符串。</param>
    /// <param name="ids">解析结果；失败时为空数组。</param>
    /// <returns>全部片段都是整数且至少有一个时返回 <c>true</c>。</returns>
    private static bool TryParseIdList(string value, out int[] ids)
    {
        ids = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parsed = new List<int>();
        foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, out int id))
            {
                return false;
            }

            parsed.Add(id);
        }

        ids = [.. parsed];
        return parsed.Count > 0;
    }
}
