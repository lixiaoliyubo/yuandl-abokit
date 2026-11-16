// 【宿主桥接】Yuandl.DevTools/Bridge/network/NativeBridge.Rdp.cs
// 【前端入口】Yuandl.Web/src/api/host.ts —— hostApi.native.*
// 【调用链】页面 .vue → hostApi.native.* → invokeDomain → 本文件 → Credential Manager / mstsc / AppTableRegistry
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Yuandl.Entity.Models;
using Yuandl.Services.Data;

namespace Yuandl.DevTools.Bridge;

/// <summary>
/// <c>native</c> 域宿主对象 —— 远程桌面连接、凭据管理与分组级联清理。
/// </summary>
/// <remarks>
/// <para>
/// 原 <see cref="NativeBridge.ConnectRdp"/> 用 <c>cmdkey /pass:明文</c> 保存凭据，
/// 密码会出现在进程命令行（任何本地进程都能读到），且域账号与非 3389 端口均无法正确匹配。
/// 这里改用 Windows Credential Manager 的 <c>CredWriteW</c> 直接写入凭据，凭据内容不经命令行。
/// </para>
/// <para>
/// 远程库禁 DDL，故不新增列；收藏 / 最近连接等纯 UI 偏好由前端本地保存。
/// 删除分组时在此把其下连接的 <c>GroupId</c> 归零，避免留下悬空外键。
/// </para>
/// </remarks>
public sealed partial class NativeBridge
{
    /// <summary>
    /// 远程桌面凭据目标前缀（与 Windows RDP 客户端约定一致）。
    /// </summary>
    private const string RdpCredentialPrefix = "TERMSRV/";

    /// <summary>
    /// 用 Credential Manager 保存凭据并启动 mstsc 连接远程桌面。
    /// </summary>
    /// <param name="json">连接参数 JSON：<c>host</c>、<c>port</c>、<c>domain</c>、<c>userName</c>、<c>password</c>、<c>saveCredential</c>。</param>
    /// <returns>成功返回 <c>{ connected: true, targets: [...] }</c>；主机为空、凭据写入失败或启动 mstsc 失败时返回错误码。</returns>
    public Task<string> ConnectRdpEx(string json)
    {
        string host;
        int port;
        string domain;
        string userName;
        string password;
        bool saveCredential;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            host = ReadJsonString(root, "host");
            port = ReadJsonInt(root, "port", 3389);
            domain = ReadJsonString(root, "domain");
            userName = ReadJsonString(root, "userName");
            password = ReadJsonString(root, "password");
            saveCredential = root.TryGetProperty("saveCredential", out JsonElement saveElement) && saveElement.GetBoolean();
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", ex.Message, "pages.host.detail.paramInvalid"));
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidHost", string.Empty, "pages.host.errors.InvalidHost"));
        }

        if (port < 1 || port > 65535)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidPort", string.Empty, "pages.host.detail.integerRequired"));
        }

        try
        {
            string hostArg = port == 3389 ? host : $"{host}:{port}";
            string credentialUser = string.IsNullOrWhiteSpace(domain) ? userName : $"{domain}\\{userName}";

            // 非 3389 端口同时写两个目标：mstsc 在不同版本上分别查 TERMSRV/host 与 TERMSRV/host:port。
            string[] targets = port == 3389
                ? new[] { RdpCredentialPrefix + host }
                : new[] { RdpCredentialPrefix + hostArg, RdpCredentialPrefix + host };

            if (saveCredential && !string.IsNullOrEmpty(password))
            {
                string? problem = RdpCredentialStore.Write(targets, credentialUser, password);
                if (problem is not null)
                {
                    return Task.FromResult(BridgeResult.FailJson("CredentialFailed", problem, "pages.host.detail.credentialFailed", new { detail = problem }));
                }
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "mstsc.exe",
                Arguments = $"/v:{hostArg}",
                UseShellExecute = true,
                CreateNoWindow = false,
            })?.Dispose();

            return Task.FromResult(BridgeResult.OkJson(new { connected = true, targets }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("ConnectFailed", ex.Message, "pages.host.detail.connectFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 测试远程桌面端口是否可达（3 秒超时，不阻塞 UI 线程）。
    /// </summary>
    /// <param name="host">主机名或 IP。</param>
    /// <param name="port">端口号字符串。</param>
    /// <returns>返回 <c>{ reachable: bool, elapsedMs: int }</c>；参数非法返回 <c>InvalidParams</c>。</returns>
    public async Task<string> TestRdpPort(string host, string port)
    {
        if (string.IsNullOrWhiteSpace(host) || !int.TryParse(port, out int portNumber) || portNumber < 1 || portNumber > 65535)
        {
            return BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid");
        }

        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            using TcpClient client = new();
            using System.Threading.CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(host, portNumber, cts.Token).ConfigureAwait(false);
            watch.Stop();
            return BridgeResult.OkJson(new { reachable = true, elapsedMs = watch.ElapsedMilliseconds });
        }
        catch (Exception)
        {
            watch.Stop();
            return BridgeResult.OkJson(new { reachable = false, elapsedMs = watch.ElapsedMilliseconds });
        }
    }

    /// <summary>
    /// 列出当前用户保存的 RDP 凭据（只返回目标与用户名，绝不返回密码）。
    /// </summary>
    /// <returns>返回 <c>{ items: [{ target, userName }] }</c>；枚举失败返回 <c>CredentialListFailed</c>。</returns>
    public Task<string> ListRdpCredentials()
    {
        try
        {
            IReadOnlyList<RdpCredentialInfo> items = RdpCredentialStore.List(RdpCredentialPrefix);
            return Task.FromResult(BridgeResult.OkJson(new { items }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("CredentialListFailed", ex.Message, "pages.host.detail.credentialListFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 清除一条已保存的 RDP 凭据。
    /// </summary>
    /// <param name="target">凭据目标名（如 <c>TERMSRV/10.0.0.1</c>）。</param>
    /// <returns>返回 <c>{ removed: bool }</c>；目标非法或凭据不存在返回 <c>false</c>。</returns>
    public Task<string> DeleteRdpCredential(string target)
    {
        if (string.IsNullOrWhiteSpace(target) || !target.StartsWith(RdpCredentialPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidParams", string.Empty, "pages.host.detail.paramInvalid"));
        }

        try
        {
            return Task.FromResult(BridgeResult.OkJson(new { removed = RdpCredentialStore.Delete(target) }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(BridgeResult.FailJson("CredentialDeleteFailed", ex.Message, "pages.host.detail.credentialDeleteFailed", new { detail = ex.Message }));
        }
    }

    /// <summary>
    /// 删除分组并把其下连接的 GroupId 归零，避免留下悬空外键。
    /// </summary>
    /// <param name="id">分组主键字符串。</param>
    /// <returns>返回 <c>{ removed: int, ungrouped: int }</c>；主键非法或表未登记时返回对应错误码。</returns>
    public Task<string> RdpDeleteGroupCascade(string id)
    {
        if (!int.TryParse(id, out int groupId) || groupId <= 0)
        {
            return Task.FromResult(BridgeResult.FailJson("InvalidId", string.Empty, "pages.host.errors.InvalidId"));
        }

        AppTableLookup groupTable = AppTableRegistry.Resolve("RdpConnectionGroup_Info");
        if (!groupTable.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(groupTable.Code!, string.Empty));
        }

        AppTableLookup connTable = AppTableRegistry.Resolve("RdpConnection_Info");
        if (!connTable.Ok)
        {
            return Task.FromResult(BridgeResult.FailJson(connTable.Code!, string.Empty));
        }

        return Guard(() =>
        {
            int ungrouped = 0;
            if (connTable.Table!.ListAll() is IEnumerable<RdpConnection_Info> rows)
            {
                foreach (RdpConnection_Info row in rows.Where(r => r.GroupId == groupId))
                {
                    // Update 是 PATCH 语义：只提交 id 与 groupId，其余列保持原值。
                    if (connTable.Table.Update($"{{\"id\":{row.Id},\"groupId\":0}}") > 0)
                    {
                        ungrouped++;
                    }
                }
            }

            int removed = groupTable.Table!.Delete(groupId);
            return removed > 0
                ? BridgeResult.OkJson(new { removed, ungrouped })
                : BridgeResult.FailJson("NotFound", string.Empty, "pages.host.detail.notFound");
        });
    }

    /// <summary>
    /// 读 JSON 字符串属性；属性缺失或类型不符时返回空串。
    /// </summary>
    /// <param name="root">JSON 对象。</param>
    /// <param name="name">属性名。</param>
    /// <returns>属性值；缺失时为空串。</returns>
    private static string ReadJsonString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : string.Empty;

    /// <summary>
    /// 读 JSON 整数属性；缺失或类型不符时返回默认值。
    /// </summary>
    /// <param name="root">JSON 对象。</param>
    /// <param name="name">属性名。</param>
    /// <param name="fallback">默认值。</param>
    /// <returns>属性值或默认值。</returns>
    private static int ReadJsonInt(JsonElement root, string name, int fallback) =>
        root.TryGetProperty(name, out JsonElement element) && element.TryGetInt32(out int value) ? value : fallback;
}

/// <summary>
/// 一条 RDP 凭据的展示信息（不含密码）。
/// </summary>
/// <param name="Target">凭据目标名。</param>
/// <param name="UserName">保存的用户名（可能含域前缀）。</param>
internal sealed record RdpCredentialInfo(string Target, string UserName);

/// <summary>
/// Windows Credential Manager 的最小封装：写 / 删 / 枚举 RDP 通用凭据。
/// </summary>
/// <remarks>
/// <para>
/// <c>CREDENTIAL</c> 结构用 <see cref="IntPtr"/> 承载所有字符串与二进制字段，
/// 由调用方负责分配与释放——避免 <c>CharSet</c> 编组在不同 CLR 版本上的差异。
/// </para>
/// <para>
/// 密码以 UTF-16 字节写入 <c>CredentialBlob</c>（Windows 通用凭据的约定），
/// 写完立即清零托管缓冲区，且不经过任何进程命令行。
/// </para>
/// </remarks>
internal static class RdpCredentialStore
{
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    /// <summary>
    /// 写入凭据（多个目标共用同一份用户名与密码）。
    /// </summary>
    /// <param name="targets">凭据目标名集合。</param>
    /// <param name="userName">用户名（域环境含域前缀）。</param>
    /// <param name="password">明文密码。</param>
    /// <returns>成功返回 <c>null</c>；失败返回系统错误描述。</returns>
    public static string? Write(IEnumerable<string> targets, string userName, string password)
    {
        byte[] blob = Encoding.Unicode.GetBytes(password);
        try
        {
            foreach (string target in targets)
            {
                IntPtr targetPtr = Marshal.StringToHGlobalUni(target);
                IntPtr userPtr = Marshal.StringToHGlobalUni(userName);
                IntPtr blobPtr = Marshal.AllocHGlobal(blob.Length);
                try
                {
                    Marshal.Copy(blob, 0, blobPtr, blob.Length);
                    CREDENTIAL credential = new()
                    {
                        Type = CredTypeGeneric,
                        TargetName = targetPtr,
                        UserName = userPtr,
                        CredentialBlobSize = (uint)blob.Length,
                        CredentialBlob = blobPtr,
                        Persist = CredPersistLocalMachine,
                    };

                    if (!CredWriteW(ref credential, 0))
                    {
                        return new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(blobPtr);
                    Marshal.FreeHGlobal(userPtr);
                    Marshal.FreeHGlobal(targetPtr);
                }
            }

            return null;
        }
        finally
        {
            Array.Clear(blob);
        }
    }

    /// <summary>
    /// 枚举并筛选凭据。
    /// </summary>
    /// <param name="prefix">目标名前缀（如 <c>TERMSRV/</c>）。</param>
    /// <returns>凭据展示信息列表（不含密码）。</returns>
    public static IReadOnlyList<RdpCredentialInfo> List(string prefix)
    {
        if (!CredEnumerateW(null, 0, out uint count, out IntPtr credentials) || count == 0)
        {
            return Array.Empty<RdpCredentialInfo>();
        }

        List<RdpCredentialInfo> items = new();
        try
        {
            for (int i = 0; i < count; i++)
            {
                IntPtr itemPtr = Marshal.ReadIntPtr(credentials, i * IntPtr.Size);
                CREDENTIAL credential = Marshal.PtrToStructure<CREDENTIAL>(itemPtr);
                string target = Marshal.PtrToStringUni(credential.TargetName) ?? string.Empty;
                if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string user = credential.UserName == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(credential.UserName) ?? string.Empty;
                items.Add(new RdpCredentialInfo(target, user));
            }
        }
        finally
        {
            CredFree(credentials);
        }

        return items;
    }

    /// <summary>
    /// 删除一条凭据。
    /// </summary>
    /// <param name="target">凭据目标名。</param>
    /// <returns>成功返回 <c>true</c>；凭据不存在返回 <c>false</c>。</returns>
    public static bool Delete(string target) => CredDeleteW(target, CredTypeGeneric, 0);

    /// <summary>
    /// 与 wincred.h 的 CREDENTIALW 逐字段对应；顺序或对齐错误会让 CredWriteW 返回 ERROR_INVALID_PARAMETER。
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWriteW(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredEnumerateW(string? filter, uint flags, out uint count, out IntPtr credentials);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", SetLastError = false)]
    private static extern void CredFree(IntPtr buffer);
}
