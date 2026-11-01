// 【模块】Yuandl.Services/Security/SecretVaultService.cs
// 【前端入口】经宿主桥接 NativeBridge.Vault 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.Security;

/// <summary>
/// API 密钥保险箱（#48）：DPAPI 加密的本地密钥库。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么不存数据库</b>：远程库（MySQL）一旦被拖库，AK/SK 就是明文资产；
/// 而保险箱的价值恰恰是「只在这台机器的这个用户下能解开」——
/// DPAPI 用当前用户的登录凭据派生密钥，换用户或换机器都解不开，
/// 比任何应用层口令加密都更贴合这个场景。
/// </para>
/// <para>
/// 🔴 <b>整包加密，不逐字段加密</b>：逐字段加密会把条目名、备注、
/// 分类这些元数据留成明文（等于告诉别人「这里有 AWS 生产密钥」）；
/// 整包序列化后一次性 <see cref="ProtectedData.Protect(byte[], byte[], DataProtectionScope)"/>
/// 连元数据一起加密。
/// </para>
/// <para>
/// <b>写入是原子的</b>：先写 <c>*.tmp</c> 再 <see cref="File.Move(string, string, bool)"/> 覆盖，
/// 避免写一半断电留下半个加密包（那种文件再也解不开，等于整库丢失）。
/// </para>
/// <para>
/// <b>明文出口只有两个</b>：编辑回填（<see cref="Reveal"/>）与复制到剪贴板
/// （<see cref="ResolveForCopy"/>，由桥接层直接写剪贴板，明文不进前端）。
/// 列表接口永远只回掩码。
/// </para>
/// </remarks>
public static class SecretVaultService
{
    /// <summary>
    /// 加密包版本（将来换算法时用来识别旧包）。
    /// </summary>
    private const int CurrentVersion = 1;

    /// <summary>
    /// DPAPI 附加熵（同一用户下的其它程序解不开本应用的包）。
    /// </summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Yuandl.SecretVault.v1");

    /// <summary>
    /// 单条密钥原文的最大长度（防止误粘贴整份配置文件）。
    /// </summary>
    private const int MaxValueLength = 8192;

    /// <summary>
    /// 条款目上限。
    /// </summary>
    private const int MaxEntries = 2000;

    /// <summary>
    /// 保险箱文件读写锁（保证读改写的原子性）。
    /// </summary>
    private static readonly object Gate = new();

    /// <summary>
    /// 加密包内 JSON 的序列化选项（camelCase、不缩进以减小体积）。
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    /// <summary>
    /// 加密包文件路径（<c>%LOCALAPPDATA%\Yuandl.DevTools\vault.bin</c>）。
    /// </summary>
    public static string VaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Yuandl.DevTools",
        "vault.bin");

    /// <summary>
    /// 列出全部条目（**不含明文**，只给掩码与元数据）。
    /// </summary>
    /// <returns>快照（按更新时间倒序）。</returns>
    public static SecretVaultSnapshot List()
    {
        lock (Gate)
        {
            VaultDocument document = Load();
            var items = document.Entries
                .OrderByDescending(static entry => entry.UpdatedUtc)
                .Select(ToView)
                .ToArray();

            return new SecretVaultSnapshot(VaultPath, File.Exists(VaultPath), items);
        }
    }

    /// <summary>
    /// 取单条明文（**仅供编辑回填**）。
    /// </summary>
    /// <param name="id">条目 Id。</param>
    /// <returns>明文；条目不存在时为 <see langword="null"/>。</returns>
    public static string? Reveal(string id)
    {
        lock (Gate)
        {
            return Load().Entries.FirstOrDefault(entry => entry.Id == id)?.Value;
        }
    }

    /// <summary>
    /// 取单条明文（**仅供桥接层写剪贴板**：明文不经前端往返）。
    /// </summary>
    /// <param name="id">条目 Id。</param>
    /// <returns>明文；条目不存在时为 <see langword="null"/>。</returns>
    public static string? ResolveForCopy(string id) => Reveal(id);

    /// <summary>
    /// 新增或更新一条密钥（<see cref="SecretVaultSaveRequest.Id"/> 为空 = 新增）。
    /// </summary>
    /// <param name="request">保存请求。</param>
    /// <returns>保存后的条目视图（掩码）。</returns>
    /// <exception cref="HostMessageException">
    /// 名称为空、名称重复、原文超长、条目超上限时抛出；
    /// 文案由前端词条 <c>pages.vault.errors.*</c> 渲染。
    /// </exception>
    public static SecretVaultItemView Save(SecretVaultSaveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string name = (request.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new HostMessageException("pages.vault.errors.nameRequired");
        }

        if (name.Length > 100)
        {
            throw new HostMessageException("pages.vault.errors.nameTooLong");
        }

        string value = request.Value ?? string.Empty;
        if (value.Length == 0)
        {
            throw new HostMessageException("pages.vault.errors.valueRequired");
        }

        if (value.Length > MaxValueLength)
        {
            throw new HostMessageException(
                "pages.vault.errors.valueTooLong",
                new Dictionary<string, string> { ["limit"] = MaxValueLength.ToString() });
        }

        lock (Gate)
        {
            VaultDocument document = Load();
            DateTime now = DateTime.UtcNow;
            string id = string.IsNullOrWhiteSpace(request.Id) ? Guid.NewGuid().ToString("N") : request.Id.Trim();

            // 同名视为同一条：名称是用户唯一的识别依据（与 hosts 方案同口径）
            SecretVaultEntry? duplicate = document.Entries.FirstOrDefault(
                entry => entry.Id != id && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null)
            {
                throw new HostMessageException(
                    "pages.vault.errors.nameDuplicated",
                    new Dictionary<string, string> { ["name"] = name });
            }

            SecretVaultEntry? existing = document.Entries.FirstOrDefault(entry => entry.Id == id);
            if (existing is null)
            {
                if (document.Entries.Count >= MaxEntries)
                {
                    throw new HostMessageException(
                        "pages.vault.errors.tooMany",
                        new Dictionary<string, string> { ["limit"] = MaxEntries.ToString() });
                }

                existing = new SecretVaultEntry { Id = id, CreatedUtc = now };
                document.Entries.Add(existing);
            }

            existing.Name = name;
            existing.Kind = (request.Kind ?? string.Empty).Trim();
            existing.Value = value;
            existing.Note = (request.Note ?? string.Empty).Trim();
            existing.Tags = (request.Tags ?? string.Empty).Trim();
            existing.UpdatedUtc = now;

            Persist(document);
            return ToView(existing);
        }
    }

    /// <summary>
    /// 删除条目。
    /// </summary>
    /// <param name="ids">要删除的条目 Id（不存在的忽略）。</param>
    /// <returns>实际删除条数。</returns>
    public static int Delete(IReadOnlyList<string> ids)
    {
        if (ids.Count == 0)
        {
            return 0;
        }

        lock (Gate)
        {
            VaultDocument document = Load();
            var targets = ids.Where(static id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
            int removed = document.Entries.RemoveAll(entry => targets.Contains(entry.Id));
            if (removed > 0)
            {
                Persist(document);
            }

            return removed;
        }
    }

    /// <summary>
    /// 读出并解密加密包（文件不存在 = 空库）。
    /// </summary>
    /// <returns>解密后的文档；文件缺失或为空时为新建的空文档。</returns>
    /// <exception cref="HostMessageException">文件无法解密或 JSON 损坏时抛出（错误码 <c>pages.vault.errors.unreadable</c>）。</exception>
    private static VaultDocument Load()
    {
        if (!File.Exists(VaultPath))
        {
            return new VaultDocument();
        }

        try
        {
            byte[] cipher = File.ReadAllBytes(VaultPath);
            if (cipher.Length == 0)
            {
                return new VaultDocument();
            }

            byte[] plain = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
            VaultDocument? document = JsonSerializer.Deserialize<VaultDocument>(plain, JsonOptions);
            return document ?? new VaultDocument();
        }
        catch (CryptographicException)
        {
            // 换用户 / 换机器 / 包被破坏 —— 无法解密。直接失败，绝不清空覆盖
            // （否则用户会以为"密钥都没了"，而原文其实还在这个文件里）。
            throw new HostMessageException("pages.vault.errors.unreadable");
        }
        catch (JsonException)
        {
            throw new HostMessageException("pages.vault.errors.unreadable");
        }
    }

    /// <summary>
    /// 加密并原子写盘。
    /// </summary>
    /// <param name="document">内存文档。</param>
    private static void Persist(VaultDocument document)
    {
        string? directory = Path.GetDirectoryName(VaultPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        document.Version = CurrentVersion;
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
        byte[] cipher = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

        string temp = VaultPath + ".tmp";
        File.WriteAllBytes(temp, cipher);
        File.Move(temp, VaultPath, overwrite: true);
    }

    /// <summary>
    /// 实体 → 前端视图（抹掉明文，只留长度与末四位）。
    /// </summary>
    /// <param name="entry">条目。</param>
    /// <returns>抹掉明文的前端视图（只保留掩码与原文长度）。</returns>
    private static SecretVaultItemView ToView(SecretVaultEntry entry) => new(
        entry.Id,
        entry.Name,
        entry.Kind,
        entry.Note,
        entry.Tags,
        Mask(entry.Value),
        entry.Value.Length,
        new DateTimeOffset(entry.CreatedUtc, TimeSpan.Zero),
        new DateTimeOffset(entry.UpdatedUtc, TimeSpan.Zero));

    /// <summary>
    /// 生成掩码：长度 ≤ 8 时全星号，否则 <c>••••abcd</c>。
    /// </summary>
    /// <param name="value">明文。</param>
    /// <returns>掩码文本；明文为空时为空串。</returns>
    private static string Mask(string value)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value.Length <= 8)
        {
            return new string('•', value.Length);
        }

        return "••••" + value[^4..];
    }
}

/// <summary>
/// 加密包（序列化后整体加密）。
/// </summary>
public sealed class VaultDocument
{
    /// <summary>
    /// 包版本。
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// 条目。
    /// </summary>
    public List<SecretVaultEntry> Entries { get; set; } = [];
}

/// <summary>
/// 单条密钥（**含明文**，仅存在于内存与加密包内）。
/// </summary>
public sealed class SecretVaultEntry
{
    /// <summary>
    /// 条目 Id（GUID，无连字符）。
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// 名称。
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 类型（自由文本，如 AK/SK、Token、密码）。
    /// </summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>
    /// 密钥原文。
    /// </summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// 备注。
    /// </summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>
    /// 标签（英文逗号分隔）。
    /// </summary>
    public string Tags { get; set; } = string.Empty;

    /// <summary>
    /// 创建时间（UTC）。
    /// </summary>
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// 更新时间（UTC）。
    /// </summary>
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// 新增 / 更新请求。
/// </summary>
/// <param name="Id">条目 Id（空 = 新增）。</param>
/// <param name="Name">名称（必填，全库唯一）。</param>
/// <param name="Kind">类型。</param>
/// <param name="Value">密钥原文（必填）。</param>
/// <param name="Note">备注。</param>
/// <param name="Tags">标签。</param>
public sealed record SecretVaultSaveRequest(
    string? Id,
    string? Name,
    string? Kind,
    string? Value,
    string? Note,
    string? Tags);

/// <summary>
/// 列表快照。
/// </summary>
/// <param name="Path">加密包路径（页面用于提示「密钥存在哪」）。</param>
/// <param name="Exists">加密包是否已存在。</param>
/// <param name="Items">条目（已抹掉明文）。</param>
public sealed record SecretVaultSnapshot(string Path, bool Exists, IReadOnlyList<SecretVaultItemView> Items);

/// <summary>
/// 列表条目视图（**不含明文**）。
/// </summary>
/// <param name="Id">条目 Id。</param>
/// <param name="Name">名称。</param>
/// <param name="Kind">类型。</param>
/// <param name="Note">备注。</param>
/// <param name="Tags">标签（英文逗号分隔）。</param>
/// <param name="Masked">掩码（如 <c>••••abcd</c>）。</param>
/// <param name="Length">原文长度。</param>
/// <param name="CreatedUtc">创建时间。</param>
/// <param name="UpdatedUtc">更新时间。</param>
public sealed record SecretVaultItemView(
    string Id,
    string Name,
    string Kind,
    string Note,
    string Tags,
    string Masked,
    int Length,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);
