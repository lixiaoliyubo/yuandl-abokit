using SqlSugar;
using Yuandl.Entity.Enums;
using Yuandl.Entity.RootTkey;

namespace Yuandl.Entity.Models;

/// <summary>
/// API 请求信息 —— API 客户端页面的核心持久化实体。
/// </summary>
/// <remarks>
/// <para>
/// 远程库表 <c>Request_info</c>：**0 行**（用户此前只建了分组，没存过请求）。
/// </para>
/// <para>
/// 🔴 <b>类名带下划线是历史遗留</b>（默认表名 = 类名），不要重命名。
/// </para>
/// <para>
/// 🔴 <b>本次对远程表做了最小 DDL 扩展</b>（见 <c>tools/migrate-apiclient-ddl.py</c>）：
/// <list type="bullet">
///   <item><c>Url</c> / <c>Raw</c> 由 <c>varchar(255)</c> 放宽为 <c>text</c> ——
///         原长度下带签名的长 URL 与任何像样的请求体都会触发
///         <c>1406 Data too long</c>，Postman 级能力无从谈起；</item>
///   <item>新增 <c>Protocol</c> / <c>Sort</c> / <c>AuthJson</c> / <c>OptionsJson</c> /
///         <c>VarsJson</c> / <c>Doc</c> / <c>MockJson</c> 七列。</item>
/// </list>
/// </para>
/// <para>
/// 🔴 <b><c>Headers</c> 等四个 JSON 列仍为 <c>varchar(4000)</c></b>（本次未动）——
/// 4000 字节放不下几百个请求头，但正常用量（十几个头）绰绰有余；
/// 超限会由数据库报 <c>1406</c>，宿主会把它翻成可读提示（见
/// <c>ApiClientBridge</c> 的 <c>DataTooLong</c> 错误码）。
/// </para>
/// </remarks>
public class Request_info : DateEntityTkey<int>
{
    /// <summary>
    /// 所属节点 Id（指向 <see cref="RequestGroup_info.Id"/>，可为任意层级节点）。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int GroupId { get; set; } = 0;

    /// <summary>
    /// 请求名称。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDataType = "nvarchar", Length = 255)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 请求地址（<b>含</b> <c>{{变量}}</c> 占位符原文，发送前由前端插值后再交给宿主）。
    /// </summary>
    /// <remarks>
    /// 本次由 <c>varchar(255)</c> 放宽为 <c>text</c>。
    /// </remarks>
    [SugarColumn(IsNullable = false, ColumnDataType = "text")]
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// HTTP 方法；数值见 <see cref="HttpMethodEnum"/>。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public HttpMethodEnum Method { get; set; } = HttpMethodEnum.GET;

    /// <summary>
    /// 请求体形态；数值见 <see cref="DataFormatEnum"/>。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public DataFormatEnum DataFormat { get; set; } = DataFormatEnum.None;

    /// <summary>
    /// 请求头表格（JSON 列）。
    /// </summary>
    [SugarColumn(IsJson = true, IsNullable = false, Length = 4000)]
    public List<HeaderParamsModel> Headers { get; set; } = [];

    /// <summary>
    /// 查询参数表格（JSON 列）。
    /// </summary>
    [SugarColumn(IsJson = true, IsNullable = false, Length = 4000)]
    public List<HeaderParamsModel> Params { get; set; } = [];

    /// <summary>
    /// <c>multipart/form-data</c> 表格（JSON 列）。
    /// </summary>
    [SugarColumn(IsJson = true, IsNullable = false, Length = 4000)]
    public List<HeaderParamsModel> FormData { get; set; } = [];

    /// <summary>
    /// <c>x-www-form-urlencoded</c> 表格（JSON 列）。
    /// </summary>
    [SugarColumn(IsJson = true, IsNullable = false, Length = 4000)]
    public List<HeaderParamsModel> XFormData { get; set; } = [];

    /// <summary>
    /// 原始请求体。
    /// </summary>
    /// <remarks>
    /// 本次由 <c>varchar(255)</c> 放宽为 <c>text</c>。
    /// 本列同时承载 GraphQL 查询文本与 SOAP 信封
    /// （协议分叉在组装阶段，不额外增列）。
    /// </remarks>
    [SugarColumn(IsNullable = false, ColumnDataType = "text")]
    public string Raw { get; set; } = string.Empty;

    /// <summary>
    /// 二进制请求体文件绝对路径（<see cref="DataFormatEnum.Binary"/> 时使用）。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDataType = "nvarchar", Length = 255)]
    public string BinaryFile { get; set; } = string.Empty;

    // ------------------------------------------------------------------
    // 以下为新增的列
    // ------------------------------------------------------------------

    /// <summary>
    /// 请求协议；数值见 <see cref="ApiProtocolEnum"/>。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public ApiProtocolEnum Protocol { get; set; } = ApiProtocolEnum.Rest;

    /// <summary>
    /// 同组内排序，越小越靠前。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Sort { get; set; } = 0;

    /// <summary>
    /// 请求级认证配置 JSON（作用域最高，覆盖上层的认证）。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? AuthJson { get; set; }

    /// <summary>
    /// 引擎选项 JSON：超时 / 是否跟随重定向 / 代理 / SSL 校验 / 客户端证书。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? OptionsJson { get; set; }

    /// <summary>
    /// 请求级变量 JSON（作用域最高）。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? VarsJson { get; set; }

    /// <summary>
    /// 请求级 Markdown 文档。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? Doc { get; set; }

    /// <summary>
    /// Mock 响应配置 JSON。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? MockJson { get; set; }
}

/// <summary>
/// API 资源树节点 —— 工作区 / 集合 / 文件夹三层共用本实体，外加一条全局配置单例行。
/// </summary>
/// <remarks>
/// <para>
/// 远程库表 <c>RequestGroup_info</c>：**2 行**（两张空分组，用户历史数据，未改动）。
/// </para>
/// <para>
/// 🔴 <b>为什么不新建表</b>：本次决策是「最小 DDL 扩展这两张既有表」。
/// 用 <c>NodeType</c> + <c>ParentId</c> 把本表升格为自引用树，
/// 旧数据因 <see cref="ApiNodeTypeEnum.Folder"/><c>= 0</c> 而**天然获得正确语义**，
/// 一行数据都不用改。
/// </para>
/// </remarks>
public class RequestGroup_info : DateEntityTkey<int>
{
    /// <summary>
    /// 节点名称。
    /// </summary>
    [SugarColumn(IsNullable = false, ColumnDataType = "nvarchar", Length = 255)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 「子请求快照」列（<c>varchar(4000) NOT NULL</c>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 🔴 <b>故意声明为 <see langword="string"/> 而不是 <c>List&lt;...&gt;</c></b>：
    /// 该列按 JSON 写入但从来不读 —— 请求一律按 <c>GroupId</c> 从 <c>Request_info</c> 查，
    /// 即这是一列**只写不读的死数据**。
    /// </para>
    /// <para>
    /// 声明为原始字符串后，读出来是什么就写回什么（前端 DTO 原样透传），
    /// 既天然保住了旧快照，也省掉「按新模型反序列化旧 JSON 可能失败」的风险。
    /// 列本身为 <c>NOT NULL</c>，故默认值给 <c>"[]"</c>。
    /// </para>
    /// </remarks>
    [SugarColumn(IsNullable = false, Length = 4000)]
    public string Children { get; set; } = "[]";

    // ------------------------------------------------------------------
    // 以下为新增的列
    // ------------------------------------------------------------------

    /// <summary>
    /// 父节点 Id；0 表示顶层。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int ParentId { get; set; } = 0;

    /// <summary>
    /// 节点类型；数值见 <see cref="ApiNodeTypeEnum"/>。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public ApiNodeTypeEnum NodeType { get; set; } = ApiNodeTypeEnum.Folder;

    /// <summary>
    /// 同级排序，越小越靠前。
    /// </summary>
    [SugarColumn(IsNullable = false)]
    public int Sort { get; set; } = 0;

    /// <summary>
    /// 节点级变量 JSON（Typed：string / number / boolean）。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? VarsJson { get; set; }

    /// <summary>
    /// 节点级认证配置 JSON，子节点可继承。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? AuthJson { get; set; }

    /// <summary>
    /// 节点级环境集合 JSON（多套环境，支持 <c>inherits</c> 指向父环境）。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? EnvJson { get; set; }

    /// <summary>
    /// 集合级 Cookie 存储 JSON。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? CookieJson { get; set; }

    /// <summary>
    /// 集合级请求历史 JSON。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "mediumtext")]
    public string? HistoryJson { get; set; }

    /// <summary>
    /// 节点级 Markdown 文档。
    /// </summary>
    [SugarColumn(IsNullable = true, ColumnDataType = "text")]
    public string? Doc { get; set; }
}
