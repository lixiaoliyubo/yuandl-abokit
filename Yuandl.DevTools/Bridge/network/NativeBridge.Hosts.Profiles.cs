// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Hosts.Profiles.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.<域>.<方法> → invokeDomain → 本文件方法 → Yuandl.Platform / Yuandl.Services 服务层
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Yuandl.Entity.Models;
using Yuandl.Services.Data;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象——hosts「方案」分组（清单 ⑧.69）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么要方案</b>：开发时常在「本地全指向 127.0.0.1」「指向测试环境」「官方干净 hosts」
/// 之间来回切，手改一遍要十几行。方案 = 把整份 hosts 存成一个命名快照，一键换回去。
/// </para>
/// <para>
/// <b>存储走 <c>data</c> 域</b>（方案原文口径）：<c>HostsProfile_Info</c> 已登记进
/// <see cref="AppTableRegistry"/>，与其它页面同一套 CRUD，前端也能直接看到这份数据。
/// 🔴 远程库要先执行 <c>docs/sql/2026-10-29-hosts-profile.sql</c>；
/// 表不存在时这些方法会回 <c>UnknownTable</c> / 库报错，前端据此提示「先建表」。
/// </para>
/// <para>
/// <b>切换方案</b>复用 <c>HostsWrite</c> 的写入路径（管理员直写 / 否则临时文件 + UAC），
/// 所以「保存 hosts」与「切方案」的权限行为完全一致。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 方案所在的表名（与 <see cref="AppTableRegistry"/> 白名单逐字一致）
    /// </summary>
    private const string HostsProfileTable = "HostsProfile_Info";

    /// <summary>
    /// 方案名白名单：中英文 / 数字 / 空格 / 下划线 / 点 / 连字符，1–64 字符。
    /// </summary>
    /// <remarks>
    /// 名字只进数据库列（不再当文件名），但仍限制字符集：
    /// 控制字符与奇怪符号会让「看起来一样的两个方案名」分不清。
    /// </remarks>
    private static readonly Regex HostsProfileNamePattern = new(
        @"^[A-Za-z0-9_.\-\u4e00-\u9fa5 ]{1,64}$", RegexOptions.Compiled);

    /// <summary>
    /// 生效条目行（只认 IP + 域名，忽略注释行）
    /// </summary>
    private static readonly Regex HostsActiveEntryPattern = new(
        @"^\s*[0-9a-fA-F.:]+\s+\S+", RegexOptions.Compiled);

    /// <summary>
    /// 列出全部方案（**不含 hosts 全文**，列表只要元数据；按修改时间倒序）。
    /// </summary>
    /// <returns><c>{ items, table }</c> 的 JSON，每项含 id / 名称 / 备注 / 生效条数 / 行数 / 保存时间戳；表不可用时为失败 JSON。</returns>
    public Task<string> HostsListProfiles() => ListProfilesCore();

    /// <summary>
    /// 读取某个方案的 hosts 全文（预览用；应用方案走 <see cref="HostsApplyProfile"/>）。
    /// </summary>
    /// <param name="id">方案主键（WebView2 桥只传字符串）</param>
    /// <returns><c>{ id, name, content }</c> 的 JSON；主键非法 / 方案不存在 / 表不可用时为失败 JSON。</returns>
    public Task<string> HostsReadProfile(string id) => ReadProfileCore(id);

    /// <summary>
    /// 把**当前 hosts** 存成方案（同名覆盖，保留原主键）。
    /// </summary>
    /// <param name="name">方案名</param>
    /// <param name="description">备注（可空）</param>
    /// <returns><c>{ saved, id, name, activeCount, updated }</c> 的 JSON，<c>updated</c> 区分覆盖还是新建；名称非法 / 落库失败时为失败 JSON。</returns>
    public Task<string> HostsSaveProfile(string name, string description = "") =>
        SaveProfileCore(name, description);

    /// <summary>
    /// 应用某个方案：把方案内容写进 hosts，可选刷新 DNS 缓存。
    /// </summary>
    /// <param name="id">方案主键</param>
    /// <param name="flushDns">"true" = 写完后 flushdns</param>
    /// <returns><c>{ applied, id, name, flushed, flushError, activeCount }</c> 的 JSON；写 hosts 或查表失败时为失败 JSON。</returns>
    public Task<string> HostsApplyProfile(string id, string flushDns = "true") =>
        ApplyProfileCore(id, flushDns);

    /// <summary>
    /// 删除某个方案（只删表里这一行，不碰 hosts 文件）。
    /// </summary>
    /// <param name="id">方案主键</param>
    /// <returns><c>{ removed, id, name }</c> 的 JSON；主键非法 / 方案不存在 / 表不可用时为失败 JSON。</returns>
    public Task<string> HostsDeleteProfile(string id) => DeleteProfileCore(id);

    /// <summary>
    /// 列出全部方案的实现体（静态，便于 <c>--selftest</c> 直接调用）。
    /// </summary>
    /// <returns><c>{ items, table }</c> 的 JSON；表不在白名单或查询异常时为失败 JSON。</returns>
    private static Task<string> ListProfilesCore()
    {
        AppTableLookup lookup = AppTableRegistry.Resolve(HostsProfileTable);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code ?? "UnknownTable", string.Empty));
        }

        return GuardProfileTable(() =>
        {
            List<HostsProfile_Info> rows = LoadRows(lookup.Table!);
            var items = rows
                .OrderByDescending(row => row.ModifyTime ?? row.CreateTime)
                .Select(row => new
                {
                    id = row.Id,
                    name = row.Name,
                    description = row.Description,
                    activeCount = row.ActiveCount,
                    lines = CountLines(row.Content),
                    savedAtMs = new DateTimeOffset(row.ModifyTime ?? row.CreateTime).ToUnixTimeMilliseconds(),
                })
                .ToList();

            return BridgeResult.OkJson(new { items, table = HostsProfileTable });
        });
    }

    /// <summary>
    /// 读取方案原文的实现体。
    /// </summary>
    /// <param name="id">方案主键字符串</param>
    /// <returns><c>{ id, name, content }</c> 的 JSON；主键非法 / 方案不存在 / 表不可用时为失败 JSON。</returns>
    private static Task<string> ReadProfileCore(string id)
    {
        if (!TryParseProfileId(id, out int profileId))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.hostsEditor.errors.profileIdInvalid"));
        }

        AppTableLookup lookup = AppTableRegistry.Resolve(HostsProfileTable);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code ?? "UnknownTable", string.Empty));
        }

        return GuardProfileTable(() =>
        {
            HostsProfile_Info? row = LoadRows(lookup.Table!).FirstOrDefault(item => item.Id == profileId);
            return row is null
                ? BridgeResult.FailJson(
                    "ProfileNotFound", string.Empty, "pages.hostsEditor.errors.profileNotFound", new { name = profileId })
                : BridgeResult.OkJson(new { id = row.Id, name = row.Name, content = row.Content });
        });
    }

    /// <summary>
    /// 保存当前 hosts 为方案的实现体。
    /// </summary>
    /// <param name="name">方案名</param>
    /// <param name="description">备注</param>
    /// <returns><c>{ saved, id, name, activeCount, updated }</c> 的 JSON；名称不合规 / 插库失败 / 表不可用时为失败 JSON。</returns>
    private static Task<string> SaveProfileCore(string name, string description)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (!HostsProfileNamePattern.IsMatch(trimmed) || trimmed.Trim('.').Trim().Length == 0)
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.hostsEditor.errors.profileNameInvalid"));
        }

        AppTableLookup lookup = AppTableRegistry.Resolve(HostsProfileTable);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code ?? "UnknownTable", string.Empty));
        }

        return GuardProfileTable(() =>
        {
            string content = File.ReadAllText(HostsPath, Encoding.Default);
            int activeCount = CountActiveEntries(content);
            HostsProfile_Info? existing = LoadRows(lookup.Table!).FirstOrDefault(
                item => string.Equals(item.Name, trimmed, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                // PATCH 语义：只提交要改的列，审计列不会被 CLR 默认值冲掉
                string patch = JsonSerializer.Serialize(new
                {
                    id = existing.Id,
                    content,
                    description = description ?? string.Empty,
                    activeCount,
                    modifyTime = DateTime.Now,
                });
                lookup.Table!.Update(patch);
                return BridgeResult.OkJson(new
                {
                    saved = true,
                    id = existing.Id,
                    name = existing.Name,
                    activeCount,
                    updated = true,
                });
            }

            string json = JsonSerializer.Serialize(new
            {
                name = trimmed,
                content,
                description = description ?? string.Empty,
                activeCount,
                createTime = DateTime.Now,
            });
            int newId = lookup.Table!.Insert(json);
            return newId > 0
                ? BridgeResult.OkJson(new { saved = true, id = newId, name = trimmed, activeCount, updated = false })
                : BridgeResult.FailJson("InsertFailed", string.Empty, "pages.host.errors.InsertFailed");
        });
    }

    /// <summary>
    /// 应用方案的实现体。
    /// </summary>
    /// <param name="id">方案主键字符串</param>
    /// <param name="flushDns">"true" = 写完后 flushdns</param>
    /// <returns><c>{ applied, id, name, flushed, flushError, activeCount }</c> 的 JSON；方案不存在、写 hosts 失败或表不可用时为失败 JSON。</returns>
    private static async Task<string> ApplyProfileCore(string id, string flushDns)
    {
        bool flush = ParseBool(flushDns, true);
        if (!TryParseProfileId(id, out int profileId))
        {
            return BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.hostsEditor.errors.profileIdInvalid");
        }

        AppTableLookup lookup = AppTableRegistry.Resolve(HostsProfileTable);
        if (!lookup.Ok)
        {
            return BridgeResult.FailJson(lookup.Code ?? "UnknownTable", string.Empty);
        }

        HostsProfile_Info? row;
        try
        {
            // 🔴 这里在 async 方法里拿不到 Guard 的同步包裹（取行在写 hosts 之前），
            //    表缺失的库异常必须就地收敛，否则会以未处理异常穿透到 COM 边界
            row = LoadRows(lookup.Table!).FirstOrDefault(item => item.Id == profileId);
        }
        catch (Exception ex) when (IsTableMissing(ex))
        {
            return BridgeResult.FailJson("UnknownTable", ex.Message);
        }

        if (row is null)
        {
            return BridgeResult.FailJson(
                "ProfileNotFound", string.Empty, "pages.hostsEditor.errors.profileNotFound", new { name = profileId });
        }

        string? writeError = await WriteHostsContentAsync(row.Content);
        if (writeError is not null)
        {
            return writeError;
        }

        string? flushError = null;
        if (flush)
        {
            flushError = RunFlushDns();
        }
        return BridgeResult.OkJson(new
        {
            applied = true,
            id = row.Id,
            name = row.Name,
            flushed = flush,
            flushError,
            activeCount = row.ActiveCount,
        });
    }

    /// <summary>
    /// 删除方案的实现体。
    /// </summary>
    /// <param name="id">方案主键字符串</param>
    /// <returns><c>{ removed, id, name }</c> 的 JSON；主键非法 / 方案不存在 / 表不可用时为失败 JSON。</returns>
    private static Task<string> DeleteProfileCore(string id)
    {
        if (!TryParseProfileId(id, out int profileId))
        {
            return Task.FromResult(BridgeResult.FailJson(
                "InvalidParams", string.Empty, "pages.hostsEditor.errors.profileIdInvalid"));
        }

        AppTableLookup lookup = AppTableRegistry.Resolve(HostsProfileTable);
        if (!lookup.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(lookup.Code ?? "UnknownTable", string.Empty));
        }

        return GuardProfileTable(() =>
        {
            HostsProfile_Info? row = LoadRows(lookup.Table!).FirstOrDefault(item => item.Id == profileId);
            if (row is null)
            {
                return BridgeResult.FailJson(
                    "ProfileNotFound", string.Empty, "pages.hostsEditor.errors.profileNotFound", new { name = profileId });
            }
            lookup.Table!.Delete(profileId);
            return BridgeResult.OkJson(new { removed = true, id = profileId, name = row.Name });
        });
    }

    /// <summary>
    /// 取整张方案表（数据量极小，整表取回再筛，与 <c>DataList</c> 同口径）。
    /// </summary>
    /// <param name="table">已解析的表包装</param>
    /// <returns>方案表全部行；类型不匹配或为空时返回空列表（不抛异常）。</returns>
    private static List<HostsProfile_Info> LoadRows(IAppTable table)
    {
        return table.ListAll() as List<HostsProfile_Info> ?? new List<HostsProfile_Info>();
    }

    /// <summary>
    /// 方案表专用的异常收敛：比 <see cref="Guard"/> 多识别一种「表还没建」。
    /// </summary>
    /// <remarks>
    /// 🔴 <see cref="AppTableRegistry.Resolve"/> 只查白名单，**不探物理表**——
    /// 远程库没执行 DDL 时异常从 <c>ListAll</c> 里冒出来，被 <see cref="Guard"/>
    /// 包成 <c>DataError</c>，前端就分不出「环境未就绪」和「真故障」。
    /// 这里把它收敛成 <c>UnknownTable</c>，前端据此在卡片里给建表指引而不是弹错误。
    /// </remarks>
    /// <param name="action">实际动作</param>
    /// <returns>动作的成功 JSON；表缺失归为 <c>UnknownTable</c>，其它异常归为 <c>DataError</c>。</returns>
    /// <remarks>
    /// 🔴 与 <see cref="Guard"/> 一样走 <c>Task.Run</c>：宿主对象方法体在 UI 线程执行，
    /// 方案表的读写是真实数据库 IO，不能占住主线程。
    /// </remarks>
    private static Task<string> GuardProfileTable(Func<string> action) =>
        Task.Run(() =>
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (IsTableMissing(ex))
            {
                return BridgeResult.FailJson("UnknownTable", ex.Message);
            }
            catch (Exception ex)
            {
                return DataFail(ex);
            }
        });

    /// <summary>
    /// 判断异常链里是否是「表不存在」（MySQL：Table 'x' doesn't exist；SQLite：no such table）。
    /// </summary>
    /// <param name="ex">捕获到的异常</param>
    /// <returns>异常链上任意一层的消息命中"表不存在"时为 <c>true</c>。</returns>
    private static bool IsTableMissing(Exception ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase) ||
                current.Message.Contains("no such table", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 桥接层收到的参数都是字符串，这里统一解析成主键。
    /// </summary>
    /// <param name="raw">前端传来的主键字符串</param>
    /// <param name="id">解析结果</param>
    /// <returns>解析成功为 <c>true</c></returns>
    private static bool TryParseProfileId(string? raw, out int id)
    {
        id = 0;
        return int.TryParse((raw ?? string.Empty).Trim(), out id) && id > 0;
    }

    /// <summary>
    /// 统计文本行数（与前端 <c>inspectLineEndings().lines</c> 同口径：以换行结尾不额外算一行）。
    /// </summary>
    /// <param name="content">文本</param>
    /// <returns>行数（CRLF / CR / LF 均算一次换行，末尾无换行时补一行；空文本为 0）。</returns>
    private static int CountLines(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return 0;
        }
        int breaks = 0;
        for (int index = 0; index < content.Length; index++)
        {
            char current = content[index];
            if (current == '\r')
            {
                breaks++;
                if (index + 1 < content.Length && content[index + 1] == '\n')
                {
                    index++;
                }
                continue;
            }
            if (current == '\n')
            {
                breaks++;
            }
        }
        bool trailing = content[^1] == '\n' || content[^1] == '\r';
        return breaks + (trailing ? 0 : 1);
    }

    /// <summary>
    /// 统计生效映射条数（非注释行且形如「IP 域名」）。
    /// </summary>
    /// <param name="content">hosts 文本</param>
    /// <returns>生效映射条数；空文本或全是注释/空行时为 0。</returns>
    private static int CountActiveEntries(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return 0;
        }
        int count = 0;
        foreach (string rawLine in content.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            string trimmed = line.TrimStart();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }
            if (HostsActiveEntryPattern.IsMatch(line))
            {
                count++;
            }
        }
        return count;
    }
}
