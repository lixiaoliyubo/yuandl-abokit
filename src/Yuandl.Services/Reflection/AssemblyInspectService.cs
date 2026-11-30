// 【模块】src/Yuandl.Services/Reflection/AssemblyInspectService.cs
// 【前端入口】经宿主桥接 NativeBridge.AssemblyInspect 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using Yuandl.Common.Bridge;

namespace Yuandl.Services.Reflection;

/// <summary>
/// .NET 程序集（dll / exe）的只读解析结果。
/// </summary>
/// <remarks>
/// 字段一律给「稳定标识或原始事实」（架构用 <c>x64</c>、种类用 <c>class</c> 这类英文标识），
/// 中文说明由前端词条渲染 —— 宿主不拼界面文案。
/// </remarks>
public sealed record AssemblyInspectResult
{
    /// <summary>
    /// 文件名（不含路径）。
    /// </summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>
    /// 文件字节数。
    /// </summary>
    public long FileSizeBytes { get; init; }

    /// <summary>
    /// 体系结构：<c>x64</c> / <c>x86</c> / <c>AnyCPU</c> / <c>AnyCPU-32bit-preferred</c> / <c>arm64</c>；
    /// 非托管 PE 时是 <c>x64</c> / <c>x86</c> / <c>arm64</c> 这类原始架构。
    /// </summary>
    public string Machine { get; init; } = string.Empty;

    /// <summary>
    /// 是否托管程序集（带 CLR 元数据）。非托管文件只有基础信息 + 引用列表为空。
    /// </summary>
    public bool IsManaged { get; init; }

    /// <summary>
    /// 是否动态库（<c>.dll</c>；否则按 <c>.exe</c> 处理）。
    /// </summary>
    public bool IsLibrary { get; init; }

    /// <summary>
    /// 元数据版本（如 <c>v4.0.30319</c>；非托管为空串）。
    /// </summary>
    public string MetadataVersion { get; init; } = string.Empty;

    /// <summary>
    /// 程序集简单名（非托管为空串）。
    /// </summary>
    public string AssemblyName { get; init; } = string.Empty;

    /// <summary>
    /// 程序集版本（<c>major.minor.build.revision</c>）。
    /// </summary>
    public string AssemblyVersion { get; init; } = string.Empty;

    /// <summary>
    /// 区域性（中性程序集为空串）。
    /// </summary>
    public string Culture { get; init; } = string.Empty;

    /// <summary>
    /// 公钥令牌（十六进制 8 字节；未签名强命名时为空串）。
    /// </summary>
    public string PublicKeyToken { get; init; } = string.Empty;

    /// <summary>
    /// 文件版本（来自 Win32 版本资源）。
    /// </summary>
    public string FileVersion { get; init; } = string.Empty;

    /// <summary>
    /// 产品版本（来自 Win32 版本资源，通常含 SemVer 后缀）。
    /// </summary>
    public string ProductVersion { get; init; } = string.Empty;

    /// <summary>
    /// 公司名（版本资源，可能为空）。
    /// </summary>
    public string Company { get; init; } = string.Empty;

    /// <summary>
    /// 产品名（版本资源，可能为空）。
    /// </summary>
    public string Product { get; init; } = string.Empty;

    /// <summary>
    /// 文件说明（版本资源）。
    /// </summary>
    public string FileDescription { get; init; } = string.Empty;

    /// <summary>
    /// 目标框架（<c>TargetFrameworkAttribute</c> 的值，如 <c>.NETCoreApp,Version=v8.0</c>；缺省为空串）。
    /// </summary>
    public string TargetFramework { get; init; } = string.Empty;

    /// <summary>
    /// 程序集引用列表（AssemblyRef 表，按名字排序；非托管为空）。
    /// </summary>
    public IReadOnlyList<AssemblyRefInfo> References { get; init; } = [];

    /// <summary>
    /// 顶层公开类型（<see cref="AssemblyInspectOptions.IncludeInternal"/> 为真时含内部类型），按「命名空间 + 名称」排序。
    /// </summary>
    public IReadOnlyList<AssemblyTypeInfo> Types { get; init; } = [];

    /// <summary>
    /// 程序集级自定义特性（<c>命名空间.类型名</c> 文本，按名字排序；上限见 <see cref="AssemblyInspectService.MaxAttributes"/>）。
    /// </summary>
    public IReadOnlyList<string> Attributes { get; init; } = [];

    /// <summary>
    /// 顶层类型总数（受上限截断时仍返回真实总数）。
    /// </summary>
    public int TypeCount { get; init; }

    /// <summary>
    /// 去重后的命名空间数。
    /// </summary>
    public int NamespaceCount { get; init; }

    /// <summary>
    /// 类型列表是否因超过上限被截断（前端提示「只显示了前 N 个」用）。
    /// </summary>
    public bool TypesTruncated { get; init; }

    /// <summary>
    /// 解析耗时（毫秒，排障用）。
    /// </summary>
    public long ElapsedMs { get; init; }
}

/// <summary>
/// 一条程序集引用（AssemblyRef）。
/// </summary>
/// <param name="Name">引用的简单名。</param>
/// <param name="Version">引用声明的版本。</param>
public sealed record AssemblyRefInfo(string Name, string Version);

/// <summary>
/// 一个类型的摘要（树形展示用；嵌套类型挂 <see cref="Nested"/>）。
/// </summary>
/// <param name="Namespace">命名空间（全局类型为空串）。</param>
/// <param name="Name">类型名（不含命名空间）。</param>
/// <param name="Kind">种类标识：<c>class</c> / <c>static-class</c> / <c>interface</c> / <c>struct</c> / <c>enum</c> / <c>delegate</c>。</param>
/// <param name="Visibility">可见性标识：<c>public</c> / <c>internal</c> / <c>nested-public</c> / <c>nested-internal</c>。</param>
/// <param name="BaseType">基类型的完整名（<c>命名空间.名</c>；无基类型如接口为空串）。</param>
/// <param name="Methods">方法数（含属性访问器与事件方法，原始计数）。</param>
/// <param name="Fields">字段数。</param>
/// <param name="Properties">属性数。</param>
/// <param name="Events">事件数。</param>
/// <param name="Nested">嵌套公开类型（按名排序）。</param>
public sealed record AssemblyTypeInfo(
    string Namespace,
    string Name,
    string Kind,
    string Visibility,
    string BaseType,
    int Methods,
    int Fields,
    int Properties,
    int Events,
    IReadOnlyList<AssemblyTypeInfo> Nested);

/// <summary>
/// .NET 程序集只读检查器：解析 dll / exe 的 PE + CLR 元数据，回「目标框架 / 引用 / 类型树 / 特性」。
/// </summary>
/// <remarks>
/// <para>
/// 🔴 <b>为什么不用 <c>MetadataLoadContext</c></b>：那是独立 NuGet 包（本机 <c>dotnet restore</c> 恒失败，
/// 新增包依赖走不通）；而 <see cref="System.Reflection.Metadata"/>（PEReader/MetadataReader）在
/// 共享框架里自带。用 <see cref="MetadataReader"/> 直接读元数据表，**不加载、不执行任何代码**，
/// 依赖缺失也不会炸 —— 恰好是「查看别人发的程序集」场景最需要的行为。
/// </para>
/// <para>
/// 🔴 <b>上限裁剪</b>：类型 / 引用 / 特性都设了上限。客户写的巨型程序集（几万个类型）不允许
/// 把页面拖死 —— 超限截断并回真实总数（<see cref="AssemblyInspectResult.TypeCount"/>）。
/// </para>
/// </remarks>
public static class AssemblyInspectService
{
    /// <summary>
    /// 顶层类型最多返回多少个（超出截断）。
    /// </summary>
    private const int MaxTypes = 3000;

    /// <summary>
    /// 单个类型的嵌套类型最多返回多少个。
    /// </summary>
    private const int MaxNested = 200;

    /// <summary>
    /// 程序集引用最多返回多少条。
    /// </summary>
    private const int MaxReferences = 512;

    /// <summary>
    /// 程序集级特性最多返回多少条。
    /// </summary>
    private const int MaxAttributes = 200;

    /// <summary>
    /// 解析一个托管程序集（或任意 PE 文件）。
    /// </summary>
    /// <param name="path">dll / exe 的绝对路径。</param>
    /// <param name="options">解析选项（是否包含内部类型等；传 null 用默认）。</param>
    /// <returns>解析结果。</returns>
    /// <exception cref="HostMessageException">文件不存在 / 不是 PE / 读取失败（messageKey 前端渲染）。</exception>
    public static AssemblyInspectResult Inspect(string path, AssemblyInspectOptions? options = null)
    {
        AssemblyInspectOptions opts = options ?? new AssemblyInspectOptions();
        long startedAt = Stopwatch.GetTimestamp();

        if (string.IsNullOrWhiteSpace(path))
        {
            throw new HostMessageException("pages.host.errors.AsmPathEmpty");
        }

        FileInfo file = new(path);
        if (!file.Exists)
        {
            throw new HostMessageException("pages.host.errors.AsmNotFound", new Dictionary<string, string> { ["path"] = path });
        }

        // Win32 版本资源在任何 PE 上都能读，先取基础信息；元数据解析失败时也还有这些可回
        FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(file.FullName);
        Builder builder = new()
        {
            FileName = file.Name,
            FileSizeBytes = file.Length,
            FileVersion = versionInfo.FileVersion ?? string.Empty,
            ProductVersion = versionInfo.ProductVersion ?? string.Empty,
            Company = versionInfo.CompanyName ?? string.Empty,
            Product = versionInfo.ProductName ?? string.Empty,
            FileDescription = versionInfo.FileDescription ?? string.Empty,
            IsLibrary = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase),
        };

        try
        {
            // FileShare.ReadWrite：目标可能正被运行中的进程锁定（比如查看宿主自己），读也要能开
            using FileStream stream = File.Open(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using PEReader pe = new(stream);
            FillMachine(builder, pe);

            if (!pe.HasMetadata)
            {
                // 非托管 PE（原生 dll / exe）：回基础信息即可，前端提示「非托管文件」
                builder.IsManaged = false;
                return builder.Build(Stopwatch.GetElapsedTime(startedAt));
            }

            builder.IsManaged = true;
            MetadataReader reader = pe.GetMetadataReader();
            builder.MetadataVersion = reader.MetadataVersion;
            FillAssemblyInfo(builder, reader);
            builder.References = ReadReferences(reader);
            (builder.Types, builder.TypeCount, builder.TypesTruncated) = ReadTypes(reader, opts);
            builder.NamespaceCount = builder.Types.Select(t => t.Namespace).Distinct(StringComparer.Ordinal).Count();
            builder.Attributes = ReadAttributes(reader);
            return builder.Build(Stopwatch.GetElapsedTime(startedAt));
        }
        catch (HostMessageException)
        {
            throw;
        }
        catch (BadImageFormatException)
        {
            throw new HostMessageException("pages.host.errors.AsmNotManaged", new Dictionary<string, string> { ["name"] = file.Name });
        }
        catch (Exception ex)
        {
            throw new HostMessageException(
                "pages.host.errors.AsmReadFailed",
                new Dictionary<string, string> { ["name"] = file.Name, ["reason"] = ex.Message });
        }
    }

    /// <summary>
    /// 把 PE 头里的机器架构折算成稳定标识。
    /// </summary>
    /// <param name="builder">结果构建器。</param>
    /// <param name="pe">已打开的 PE 读取器。</param>
    private static void FillMachine(Builder builder, PEReader pe)
    {
        Machine machine = pe.PEHeaders.CoffHeader.Machine;
        CorHeader? cor = pe.PEHeaders.CorHeader;

        string architecture = machine switch
        {
            Machine.Amd64 => "x64",
            Machine.I386 => "x86",
            Machine.Arm64 => "arm64",
            Machine.Arm => "arm",
            _ => machine.ToString(),
        };

        if (cor is not null && machine == Machine.I386)
        {
            // AnyCPU 的三兄弟都长着 I386 的 PE 头：靠 CorFlags 区分
            bool require32 = (cor.Flags & CorFlags.Requires32Bit) != 0;
            bool prefer32 = (cor.Flags & CorFlags.Prefers32Bit) != 0;
            architecture = require32 ? "x86" : prefer32 ? "AnyCPU-32bit-preferred" : "AnyCPU";
        }

        builder.Machine = architecture;
    }

    /// <summary>
    /// 读取程序集身份（名称 / 版本 / 区域性 / 公钥令牌 / 目标框架）。
    /// </summary>
    /// <param name="builder">结果构建器。</param>
    /// <param name="reader">元数据读取器。</param>
    private static void FillAssemblyInfo(Builder builder, MetadataReader reader)
    {
        AssemblyDefinition assembly = reader.GetAssemblyDefinition();
        builder.AssemblyName = reader.GetString(assembly.Name);
        builder.AssemblyVersion = assembly.Version.ToString();
        builder.Culture = assembly.Culture.IsNil ? string.Empty : reader.GetString(assembly.Culture);
        builder.PublicKeyToken = assembly.PublicKey.IsNil ? string.Empty : ComputePublicKeyToken(reader.GetBlobBytes(assembly.PublicKey));
        builder.TargetFramework = FindTargetFramework(reader);
    }

    /// <summary>
    /// 计算强命名公钥令牌（公钥 blob 的 SHA-1 低 8 字节反序）。
    /// </summary>
    /// <param name="publicKey">公钥 blob 字节。</param>
    /// <returns>十六进制小写令牌；空公钥返回空串。</returns>
    private static string ComputePublicKeyToken(byte[] publicKey)
    {
        if (publicKey.Length == 0)
        {
            return string.Empty;
        }

        byte[] hash = SHA1.HashData(publicKey);
        byte[] token = hash[^8..];
        Array.Reverse(token);
        return Convert.ToHexString(token).ToLowerInvariant();
    }

    /// <summary>
    /// 从程序集级特性里找出 <c>TargetFrameworkAttribute</c> 的参数值。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <returns>目标框架文本（如 <c>.NETCoreApp,Version=v8.0</c>）；找不到为空串。</returns>
    private static string FindTargetFramework(MetadataReader reader)
    {
        foreach (CustomAttributeHandle handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute attribute = reader.GetCustomAttribute(handle);
            EntityHandle typeHandle = ResolveAttributeType(reader, attribute.Constructor);
            if (typeHandle.IsNil || !IsNamedType(reader, typeHandle, "TargetFrameworkAttribute", "System.Runtime.Versioning"))
            {
                continue;
            }

            // 该特性的构造函数只有一个 string 参数：blob 是「prolog + SerString」
            if (DecodeAttributeString(reader, attribute.Value) is { Length: > 0 } value)
            {
                return value;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// 读取程序集引用（AssemblyRef 表）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <returns>按名排序的引用列表（超限截断）。</returns>
    private static IReadOnlyList<AssemblyRefInfo> ReadReferences(MetadataReader reader)
    {
        var items = new List<AssemblyRefInfo>();
        foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
        {
            AssemblyReference reference = reader.GetAssemblyReference(handle);
            items.Add(new AssemblyRefInfo(reader.GetString(reference.Name), reference.Version.ToString()));
            if (items.Count >= MaxReferences)
            {
                break;
            }
        }

        return [.. items.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// 读取类型树（顶层类型 + 嵌套公开类型）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="options">解析选项。</param>
    /// <returns>类型列表、真实总数、是否截断。</returns>
    private static (IReadOnlyList<AssemblyTypeInfo> Types, int Total, bool Truncated) ReadTypes(
        MetadataReader reader,
        AssemblyInspectOptions options)
    {
        var result = new List<AssemblyTypeInfo>();
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition definition = reader.GetTypeDefinition(handle);
            if (!definition.GetDeclaringType().IsNil)
            {
                // 嵌套类型只随父类型一起出现，不在顶层重复列出
                continue;
            }

            bool isPublic = (definition.Attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public;
            if (!isPublic && !options.IncludeInternal)
            {
                continue;
            }

            result.Add(ReadType(reader, handle, definition, options.IncludeInternal, depth: 0));
        }

        List<AssemblyTypeInfo> ordered = [.. result.OrderBy(t => t.Namespace, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
        bool truncated = ordered.Count > MaxTypes;
        return (truncated ? ordered[..MaxTypes] : ordered, ordered.Count, truncated);
    }

    /// <summary>
    /// 读取单个类型（含嵌套公开类型）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="handle">类型定义句柄。</param>
    /// <param name="definition">类型定义。</param>
    /// <param name="includeInternal">是否包含非公开类型。</param>
    /// <param name="depth">当前嵌套深度（防循环保险，理论到不了 2 层以上）。</param>
    /// <returns>类型摘要。</returns>
    private static AssemblyTypeInfo ReadType(
        MetadataReader reader,
        TypeDefinitionHandle handle,
        TypeDefinition definition,
        bool includeInternal,
        int depth)
    {
        string ns = definition.Namespace.IsNil ? string.Empty : reader.GetString(definition.Namespace);
        string name = reader.GetString(definition.Name);
        TypeAttributes attributes = definition.Attributes;

        string visibility = depth == 0
            ? (attributes & TypeAttributes.VisibilityMask) == TypeAttributes.Public ? "public" : "internal"
            : IsNestedPublicEnough(attributes) ? "nested-public" : "nested-internal";

        return new AssemblyTypeInfo(
            ns,
            name,
            ResolveKind(reader, definition, attributes),
            visibility,
            ResolveBaseType(reader, definition.BaseType),
            definition.GetMethods().Count,
            definition.GetFields().Count,
            definition.GetProperties().Count,
            definition.GetEvents().Count,
            ReadNested(reader, handle, definition, includeInternal, depth));
    }

    /// <summary>
    /// 读取某个类型的嵌套类型（只收嵌套公开 / famORassem）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="handle">父类型句柄。</param>
    /// <param name="definition">父类型定义。</param>
    /// <param name="includeInternal">是否包含非公开类型。</param>
    /// <param name="depth">当前嵌套深度。</param>
    /// <returns>嵌套类型列表（按名排序，超限截断）。</returns>
    private static IReadOnlyList<AssemblyTypeInfo> ReadNested(
        MetadataReader reader,
        TypeDefinitionHandle handle,
        TypeDefinition definition,
        bool includeInternal,
        int depth)
    {
        if (depth >= 4)
        {
            return [];
        }

        var items = new List<AssemblyTypeInfo>();
        foreach (TypeDefinitionHandle child in definition.GetNestedTypes())
        {
            TypeDefinition childDefinition = reader.GetTypeDefinition(child);
            if (!IsNestedPublicEnough(childDefinition.Attributes) && !includeInternal)
            {
                continue;
            }

            items.Add(ReadType(reader, child, childDefinition, includeInternal, depth + 1));
            if (items.Count >= MaxNested)
            {
                break;
            }
        }

        return [.. items.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// 嵌套类型的可见性是否算「对外可见」（Public / FamORAssem 及家族可见族）。
    /// </summary>
    /// <param name="attributes">类型属性。</param>
    /// <returns>对外可见为真。</returns>
    private static bool IsNestedPublicEnough(TypeAttributes attributes)
    {
        TypeAttributes visibility = attributes & TypeAttributes.VisibilityMask;
        return visibility is TypeAttributes.NestedPublic
            or TypeAttributes.NestedFamily
            or TypeAttributes.NestedFamORAssem;
    }

    /// <summary>
    /// 推断类型种类（class / static-class / interface / struct / enum / delegate）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="definition">类型定义。</param>
    /// <param name="attributes">类型属性。</param>
    /// <returns>种类标识。</returns>
    private static string ResolveKind(MetadataReader reader, TypeDefinition definition, TypeAttributes attributes)
    {
        if ((attributes & TypeAttributes.Interface) != 0)
        {
            return "interface";
        }

        string baseName = ResolveBaseType(reader, definition.BaseType);
        if (baseName.EndsWith(".Enum", StringComparison.Ordinal))
        {
            return "enum";
        }

        if (baseName.EndsWith(".ValueType", StringComparison.Ordinal))
        {
            return "struct";
        }

        if (baseName.EndsWith(".MulticastDelegate", StringComparison.Ordinal))
        {
            return "delegate";
        }

        return (attributes & TypeAttributes.Abstract) != 0 && (attributes & TypeAttributes.Sealed) != 0
            ? "static-class"
            : "class";
    }

    /// <summary>
    /// 解析基类型的完整名。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="baseType">基类型句柄。</param>
    /// <returns><c>命名空间.名</c>；接口 / 泛型基类等无法直读的返回空串。</returns>
    private static string ResolveBaseType(MetadataReader reader, EntityHandle baseType)
    {
        if (baseType.IsNil)
        {
            return string.Empty;
        }

        return baseType.Kind switch
        {
            HandleKind.TypeReference => FormatTypeReference(reader, (TypeReferenceHandle)baseType),
            HandleKind.TypeDefinition => FormatDefinition(reader, reader.GetTypeDefinition((TypeDefinitionHandle)baseType)),
            _ => string.Empty, // TypeSpecification（泛型实例化基类）：不展开，留给详情页再挖
        };
    }

    /// <summary>
    /// 格式化一个 TypeReference 为完整名。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="handle">引用句柄。</param>
    /// <returns><c>命名空间.名</c>。</returns>
    private static string FormatTypeReference(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference reference = reader.GetTypeReference(handle);
        string ns = reference.Namespace.IsNil ? string.Empty : reader.GetString(reference.Namespace);
        string name = reader.GetString(reference.Name);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    /// <summary>
    /// 格式化一个 TypeDefinition 为完整名。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="definition">类型定义。</param>
    /// <returns><c>命名空间.名</c>。</returns>
    private static string FormatDefinition(MetadataReader reader, TypeDefinition definition)
    {
        string ns = definition.Namespace.IsNil ? string.Empty : reader.GetString(definition.Namespace);
        string name = reader.GetString(definition.Name);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    /// <summary>
    /// 读取程序集级自定义特性（只取「命名空间.类型名」文本）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <returns>排序去重后的特性名列表（超限截断）。</returns>
    private static IReadOnlyList<string> ReadAttributes(MetadataReader reader)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (CustomAttributeHandle handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute attribute = reader.GetCustomAttribute(handle);
            EntityHandle typeHandle = ResolveAttributeType(reader, attribute.Constructor);
            string name = typeHandle.IsNil ? string.Empty : FormatTypeHandle(reader, typeHandle);
            if (name.Length > 0)
            {
                names.Add(name);
            }

            if (names.Count >= MaxAttributes)
            {
                break;
            }
        }

        return [.. names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// 解析特性构造函数所属的类型句柄。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="constructor">特性构造函数句柄。</param>
    /// <returns>类型句柄（解析不了为 nil）。</returns>
    private static EntityHandle ResolveAttributeType(MetadataReader reader, EntityHandle constructor)
    {
        return constructor.Kind switch
        {
            HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            _ => default,
        };
    }

    /// <summary>
    /// 把特性类型句柄格式化成完整名。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="typeHandle">类型句柄。</param>
    /// <returns><c>命名空间.名</c>；解析不了为空串。</returns>
    private static string FormatTypeHandle(MetadataReader reader, EntityHandle typeHandle)
    {
        return typeHandle.Kind switch
        {
            HandleKind.TypeReference => FormatTypeReference(reader, (TypeReferenceHandle)typeHandle),
            HandleKind.TypeDefinition => FormatDefinition(reader, reader.GetTypeDefinition((TypeDefinitionHandle)typeHandle)),
            _ => string.Empty,
        };
    }

    /// <summary>
    /// 判断句柄指向的类型是否为指定全名的类型（找 <c>TargetFrameworkAttribute</c> 用）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="typeHandle">类型句柄。</param>
    /// <param name="name">期望的类型名。</param>
    /// <param name="expectedNamespace">期望的命名空间。</param>
    /// <returns>匹配为真。</returns>
    private static bool IsNamedType(MetadataReader reader, EntityHandle typeHandle, string name, string expectedNamespace)
    {
        return typeHandle.Kind switch
        {
            HandleKind.TypeReference => IsNamedReference(reader, (TypeReferenceHandle)typeHandle, name, expectedNamespace),
            HandleKind.TypeDefinition => IsNamedDefinition(reader, (TypeDefinitionHandle)typeHandle, name, expectedNamespace),
            _ => false,
        };
    }

    /// <summary>
    /// 判断 TypeReference 是否为指定全名的类型。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="handle">引用句柄。</param>
    /// <param name="name">期望的类型名。</param>
    /// <param name="expectedNamespace">期望的命名空间。</param>
    /// <returns>匹配为真。</returns>
    private static bool IsNamedReference(MetadataReader reader, TypeReferenceHandle handle, string name, string expectedNamespace)
    {
        TypeReference reference = reader.GetTypeReference(handle);
        return reader.GetString(reference.Name) == name
            && !reference.Namespace.IsNil
            && reader.GetString(reference.Namespace) == expectedNamespace;
    }

    /// <summary>
    /// 判断 TypeDefinition 是否为指定全名的类型。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="handle">定义句柄。</param>
    /// <param name="name">期望的类型名。</param>
    /// <param name="expectedNamespace">期望的命名空间。</param>
    /// <returns>匹配为真。</returns>
    private static bool IsNamedDefinition(MetadataReader reader, TypeDefinitionHandle handle, string name, string expectedNamespace)
    {
        TypeDefinition definition = reader.GetTypeDefinition(handle);
        return reader.GetString(definition.Name) == name
            && !definition.Namespace.IsNil
            && reader.GetString(definition.Namespace) == expectedNamespace;
    }

    /// <summary>
    /// 解码特性的单个 string 固定参数（CustomAttribute blob：prolog + 压缩长度 + UTF8）。
    /// </summary>
    /// <param name="reader">元数据读取器。</param>
    /// <param name="blob">特性值 blob 句柄。</param>
    /// <returns>字符串值；格式不符 / 无值为空串。</returns>
    private static string DecodeAttributeString(MetadataReader reader, BlobHandle blob)
    {
        if (blob.IsNil)
        {
            return string.Empty;
        }

        ImmutableArray<byte> bytes = reader.GetBlobContent(blob);
        // prolog：固定参数个数(0x01) + 命名参数个数低位(0x00)
        if (bytes.Length < 3 || bytes[0] != 0x01 || bytes[1] != 0x00)
        {
            return string.Empty;
        }

        int offset = 2;
        int first = bytes[offset];
        int length;
        if ((first & 0x80) == 0)
        {
            length = first;
            offset += 1;
        }
        else if ((first & 0xC0) == 0x80)
        {
            if (bytes.Length < offset + 2)
            {
                return string.Empty;
            }

            length = ((first & 0x3F) << 8) | bytes[offset + 1];
            offset += 2;
        }
        else
        {
            if (bytes.Length < offset + 4)
            {
                return string.Empty;
            }

            length = ((first & 0x1F) << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3];
            offset += 4;
        }

        if (length == 0 || bytes.Length < offset + length)
        {
            return string.Empty;
        }

        return Encoding.UTF8.GetString(bytes.AsSpan(offset, length));
    }

    /// <summary>
    /// 解析结果的增量构建器（内部用；字段随解析步骤逐步填充）。
    /// </summary>
    internal sealed class Builder
    {
        /// <summary>
        /// 文件名。
        /// </summary>
        public string FileName { get; init; } = string.Empty;

        /// <summary>
        /// 文件字节数。
        /// </summary>
        public long FileSizeBytes { get; init; }

        /// <summary>
        /// 体系结构标识。
        /// </summary>
        public string Machine { get; set; } = string.Empty;

        /// <summary>
        /// 是否托管。
        /// </summary>
        public bool IsManaged { get; set; }

        /// <summary>
        /// 是否动态库。
        /// </summary>
        public bool IsLibrary { get; init; }

        /// <summary>
        /// 元数据版本。
        /// </summary>
        public string MetadataVersion { get; set; } = string.Empty;

        /// <summary>
        /// 程序集简单名。
        /// </summary>
        public string AssemblyName { get; set; } = string.Empty;

        /// <summary>
        /// 程序集版本。
        /// </summary>
        public string AssemblyVersion { get; set; } = string.Empty;

        /// <summary>
        /// 区域性。
        /// </summary>
        public string Culture { get; set; } = string.Empty;

        /// <summary>
        /// 公钥令牌。
        /// </summary>
        public string PublicKeyToken { get; set; } = string.Empty;

        /// <summary>
        /// 文件版本。
        /// </summary>
        public string FileVersion { get; init; } = string.Empty;

        /// <summary>
        /// 产品版本。
        /// </summary>
        public string ProductVersion { get; init; } = string.Empty;

        /// <summary>
        /// 公司名。
        /// </summary>
        public string Company { get; init; } = string.Empty;

        /// <summary>
        /// 产品名。
        /// </summary>
        public string Product { get; init; } = string.Empty;

        /// <summary>
        /// 文件说明。
        /// </summary>
        public string FileDescription { get; init; } = string.Empty;

        /// <summary>
        /// 目标框架。
        /// </summary>
        public string TargetFramework { get; set; } = string.Empty;

        /// <summary>
        /// 程序集引用。
        /// </summary>
        public IReadOnlyList<AssemblyRefInfo> References { get; set; } = [];

        /// <summary>
        /// 类型列表。
        /// </summary>
        public IReadOnlyList<AssemblyTypeInfo> Types { get; set; } = [];

        /// <summary>
        /// 类型总数。
        /// </summary>
        public int TypeCount { get; set; }

        /// <summary>
        /// 命名空间数。
        /// </summary>
        public int NamespaceCount { get; set; }

        /// <summary>
        /// 是否截断。
        /// </summary>
        public bool TypesTruncated { get; set; }

        /// <summary>
        /// 程序集级特性。
        /// </summary>
        public IReadOnlyList<string> Attributes { get; set; } = [];

        /// <summary>
        /// 构建最终结果。
        /// </summary>
        /// <param name="elapsed">解析耗时。</param>
        /// <returns>完整解析结果。</returns>
        public AssemblyInspectResult Build(TimeSpan elapsed) => new()
        {
            FileName = FileName,
            FileSizeBytes = FileSizeBytes,
            Machine = Machine,
            IsManaged = IsManaged,
            IsLibrary = IsLibrary,
            MetadataVersion = MetadataVersion,
            AssemblyName = AssemblyName,
            AssemblyVersion = AssemblyVersion,
            Culture = Culture,
            PublicKeyToken = PublicKeyToken,
            FileVersion = FileVersion,
            ProductVersion = ProductVersion,
            Company = Company,
            Product = Product,
            FileDescription = FileDescription,
            TargetFramework = TargetFramework,
            References = References,
            Types = Types,
            Attributes = Attributes,
            TypeCount = TypeCount,
            NamespaceCount = NamespaceCount,
            TypesTruncated = TypesTruncated,
            ElapsedMs = (long)elapsed.TotalMilliseconds,
        };
    }
}

/// <summary>
/// 程序集解析选项。
/// </summary>
/// <param name="IncludeInternal">是否包含非公开（internal）类型；默认只回公开类型。</param>
public sealed record AssemblyInspectOptions(bool IncludeInternal = false);
