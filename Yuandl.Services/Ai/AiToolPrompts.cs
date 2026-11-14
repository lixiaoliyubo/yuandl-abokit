// 【模块】Yuandl.Services/Ai/AiToolPrompts.cs
// 【前端入口】经宿主桥接 NativeBridge.Ai 暴露 —— 前端 hostApi.native.*（Yuandl.Web/src/api/host.ts）
namespace Yuandl.Services.Ai;

/// <summary>
/// AI 工具的种类。
/// </summary>
/// <remarks>
/// 🔴 与前端 <c>utils/aiTools.ts</c> 的 <c>AiToolKey</c> 一一对应（字符串在两处都是契约，
/// 拼错不会编译报错，只会得到一条 <c>ai.notConfigured</c>）。
/// </remarks>
public enum AiToolKind
{
    /// <summary>
    /// 代码审查。
    /// </summary>
    CodeReview,

    /// <summary>
    /// 正则生成。
    /// </summary>
    Regex,

    /// <summary>
    /// 报错诊断。
    /// </summary>
    Diagnose,

    /// <summary>
    /// SQL 优化。
    /// </summary>
    SqlOptimize,

    /// <summary>
    /// 代码解释 / 注释生成。
    /// </summary>
    Explain,
}

/// <summary>
/// 5 个 AI 工具的系统提示词与用户消息拼装（方案 §5.1）。
/// </summary>
/// <remarks>
/// <para>
/// <b>为什么提示词在宿主</b>：它是"输出契约"的一半 —— 前端按 <c>AiToolOutput*</c> 的结构渲染，
/// 提示词一变，字段就得跟着变。放在宿主侧与 <see cref="AiToolService"/> 同一程序集，
/// 改契约只有一个落点；前端只负责"按已知结构渲染 + 解析失败降级为纯文本"。
/// </para>
/// <para>
/// 🔴 <b>JSON 硬约束</b>：请求体固定带 <c>response_format = json_object</c>
/// （见 <c>ChatAiClient.BuildRequest</c>），所以提示词里必须明确"只输出一个 JSON 对象"，
/// 并且把字段名、取值枚举**逐条写死** —— 少写一条，模型就会自由发挥出没法渲染的结构。
/// </para>
/// </remarks>
public static class AiToolPrompts
{
    /// <summary>
    /// 所有工具共用的角色与硬性要求（拼在每个工具的专属提示词前面）。
    /// </summary>
    private const string CommonRules = """
        你是「源动力技术栈工具箱」内置的 AI 助手，服务对象是有经验的软件工程师。
        硬性要求：
        1. 只输出**一个 JSON 对象**。不要 Markdown 代码围栏、不要任何解释性前后缀。
        2. 面向用户的文字一律用简体中文；代码、标识符、命令、错误原文保持原样不翻译。
        3. 严格按给定字段输出，字段一个都不能少；没有内容的字段给空数组 [] 或空串 ""。
        4. 不确定的地方必须写明"可能 / 建议核实"，不要编造不存在的 API、配置项或行号。
        5. 不要输出思考过程，只给结论；单个字段控制在 200 字以内（代码字段除外）。
        """;

    /// <summary>
    /// 代码审查的专属提示词。
    /// </summary>
    private const string CodeReviewRules = """
        任务是**代码审查**（输入可能是一段 diff，也可能是一份完整代码）。
        输出结构：
        {
          "summary": "一句话总体结论",
          "issues": [
            {
              "severity": "blocker | major | minor | nit",
              "title": "问题短标题（15 字内）",
              "location": "文件路径:行号，或函数/方法名",
              "detail": "为什么是问题、会导致什么后果",
              "suggestion": "怎么改（文字说明）",
              "patch": "可直接替换的代码片段；无需补丁时给空串"
            }
          ],
          "positives": ["做得好的地方，最多 3 条"],
          "nextSteps": ["建议的后续动作，最多 5 条"]
        }
        severity 判据：blocker = 会丢数据/崩溃/安全漏洞；major = 逻辑错误或明显性能问题；
        minor = 可维护性问题；nit = 风格。**只报真实问题**，没问题时 issues 给空数组。
        """;

    /// <summary>
    /// 正则生成的专属提示词。
    /// </summary>
    private const string RegexRules = """
        任务是**按自然语言需求生成正则表达式**。
        输出结构：
        {
          "pattern": "正则主体（不含分隔符与 flags）",
          "flags": "标志位，如 gi；没有则空串",
          "flavor": "JavaScript | PCRE | .NET",
          "explanation": [ { "part": "正则片段", "meaning": "这一段在做什么" } ],
          "cases": [ { "input": "示例文本", "shouldMatch": true, "note": "为什么" } ],
          "caveats": ["边界情况与已知坑"]
        }
        cases 至少 3 条、最多 8 条，必须同时包含 shouldMatch 为 true 与 false 的用例。
        默认按 JavaScript 语法（前端可直接 new RegExp 测试）；需要 PCRE 特性时 flavors 明确标注。
        """;

    /// <summary>
    /// 报错诊断的专属提示词。
    /// </summary>
    private const string DiagnoseRules = """
        任务是**根据异常栈 / 错误日志定位根因**。
        输出结构：
        {
          "summary": "对问题的一句话判断",
          "causes": [
            {
              "probability": "high | medium | low",
              "title": "根因",
              "reason": "判断依据（对应栈里哪一帧 / 哪条日志）",
              "verify": "怎么验证这一条（具体命令或代码）",
              "fix": "怎么修"
            }
          ],
          "nextSteps": ["按顺序执行的排查动作"],
          "patch": "修复代码片段（可选，无则空串）"
        }
        causes 按 probability 从高到低排列，最多 4 条。宁可给"可能性 + 验证方法"，也不要武断下结论。
        若用户给了追问（followUp），围绕追问回答，不要重复已经给出的完整结构。
        """;

    /// <summary>
    /// SQL 优化的专属提示词。
    /// </summary>
    private const string SqlOptimizeRules = """
        任务是**SQL 性能审查与重写**（输入含 SQL，可能附带建表语句 / 索引 / 执行计划）。
        输出结构：
        {
          "summary": "一句话结论",
          "issues": [
            {
              "severity": "high | medium | low",
              "title": "问题短标题",
              "detail": "为什么慢 / 为什么有风险",
              "suggestion": "怎么改"
            }
          ],
          "rewrittenSql": "重写后的完整 SQL；无法安全重写时给空串",
          "indexes": [
            { "table": "表名", "columns": ["列1", "列2"], "type": "BTREE", "reason": "为什么这个顺序" }
          ],
          "risks": ["改写带来的语义变化 / 回滚建议"]
        }
        不许臆造表里没有的列；只能引用输入中出现的表名与列名。
        重写必须保持语义等价；做不到时 rewrittenSql 给空串并在 risks 说明原因。
        """;

    /// <summary>
    /// 代码解释的专属提示词。
    /// </summary>
    private const string ExplainRules = """
        任务是**解释代码并生成中文注释**。
        输出结构：
        {
          "summary": "这段代码整体在做什么（3 句以内）",
          "segments": [
            { "title": "段落标题", "lines": "行号范围或关键语句", "explanation": "这一段在做什么、为什么这么写" }
          ],
          "complexity": { "time": "O(?)", "space": "O(?)", "note": "推导依据" },
          "risks": ["潜在问题 / 边界未处理的地方"],
          "commentedCode": "在原代码上补全中文注释后的完整代码"
        }
        commentedCode 必须是**可直接编译运行的完整代码**：注释只做补充，不删改原逻辑；
        注释风格按 C# / TypeScript 惯例用 // 或 ///，说明"为什么"而不是复述"做了什么"。
        """;

    /// <summary>
    /// 解析工具名（前端传来的是字符串）。
    /// </summary>
    /// <param name="name">工具名，取 <c>codeReview</c> / <c>regex</c> / <c>diagnose</c> / <c>sqlOptimize</c> / <c>explain</c>；大小写不敏感。</param>
    /// <param name="kind">解析结果（失败时为 <see cref="AiToolKind.CodeReview"/>，调用方必须判返回值）。</param>
    /// <returns>名称非空且能匹配到某个工具时为 <c>true</c>；否则 <c>false</c>。</returns>
    public static bool TryParse(string? name, out AiToolKind kind)
    {
        switch (name?.Trim().ToLowerInvariant())
        {
            case "codereview":
                kind = AiToolKind.CodeReview;
                return true;
            case "regex":
                kind = AiToolKind.Regex;
                return true;
            case "diagnose":
                kind = AiToolKind.Diagnose;
                return true;
            case "sqloptimize":
                kind = AiToolKind.SqlOptimize;
                return true;
            case "explain":
                kind = AiToolKind.Explain;
                return true;
            default:
                kind = AiToolKind.CodeReview;
                return false;
        }
    }

    /// <summary>
    /// 取某个工具的系统提示词（共用规则 + 专属规则）。
    /// </summary>
    /// <param name="kind">工具种类。</param>
    /// <returns>可直接作为 <c>system</c> 消息的正文字符串（共用规则 + 该工具的专属规则）。</returns>
    public static string System(AiToolKind kind)
    {
        string rules = kind switch
        {
            AiToolKind.CodeReview => CodeReviewRules,
            AiToolKind.Regex => RegexRules,
            AiToolKind.Diagnose => DiagnoseRules,
            AiToolKind.SqlOptimize => SqlOptimizeRules,
            _ => ExplainRules,
        };

        return CommonRules + "\n\n" + rules;
    }

    /// <summary>
    /// 把用户输入拼成一条 <c>user</c> 消息正文。
    /// </summary>
    /// <remarks>
    /// 各段按"标签 + 代码围栏"拼：模型对围栏内的内容不会当指令执行，
    /// 也便于它在回答里精确引用行号。空段直接跳过，不留空标题。
    /// </remarks>
    /// <param name="kind">工具种类。</param>
    /// <param name="text">主输入（代码 / 异常栈 / SQL / 需求描述）。</param>
    /// <param name="context">附加上下文（相关代码、日志、建表语句），可空。</param>
    /// <param name="language">代码语言（仅代码审查 / 代码解释使用），可空。</param>
    /// <param name="followUp">追问文本（仅报错诊断的多轮追问使用），可空。</param>
    /// <returns>拼好的 <c>user</c> 消息正文，各段以代码围栏包裹，空的可选段已省略。</returns>
    public static string BuildUser(
        AiToolKind kind,
        string text,
        string? context,
        string? language,
        string? followUp)
    {
        var builder = new System.Text.StringBuilder();

        string mainLabel = kind switch
        {
            AiToolKind.CodeReview => "【待审查的代码 / diff】",
            AiToolKind.Regex => "【需求描述】",
            AiToolKind.Diagnose => "【异常栈 / 错误日志】",
            AiToolKind.SqlOptimize => "【待优化的 SQL】",
            _ => "【待解释的代码】",
        };

        if (!string.IsNullOrWhiteSpace(language))
        {
            builder.Append("语言：").Append(language.Trim()).Append('\n');
        }

        builder.Append(mainLabel).Append('\n')
            .Append("```\n").Append(text.Trim()).Append("\n```\n");

        if (!string.IsNullOrWhiteSpace(context))
        {
            builder.Append('\n').Append(ContextLabel(kind)).Append('\n')
                .Append("```\n").Append(context.Trim()).Append("\n```\n");
        }

        if (!string.IsNullOrWhiteSpace(followUp))
        {
            builder.Append("\n【追问】\n").Append(followUp.Trim()).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// 取附加上下文段的标题（不同工具叫法不同，避免模型把日志当代码）。
    /// </summary>
    /// <param name="kind">工具种类。</param>
    /// <returns>该工具附加上下文段的标题，含中文方括号。</returns>
    private static string ContextLabel(AiToolKind kind) => kind switch
    {
        AiToolKind.CodeReview => "【相关上下文】",
        AiToolKind.Regex => "【示例文本】",
        AiToolKind.Diagnose => "【相关代码 / 日志】",
        AiToolKind.SqlOptimize => "【表结构 / 索引 / 执行计划】",
        _ => "【调用方上下文】",
    };
}
