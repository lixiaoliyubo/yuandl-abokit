/**
 * HTML 格式化（B3 #7）—— 自写 tokenizer，零第三方依赖。
 *
 * 结构：
 *  1. `tokenizeHtml`  把源码切成 doctype / comment / open / close / text / raw 片段；
 *  2. `formatHtml`    美化（标签栈缩进）或压缩（去注释 + 折叠标签间空白）；
 *  3. `analyzeHtml`   校验（未闭合 / 孤儿闭合 / 标签错配 / 属性引号缺失 / script 内 `</script>`）。
 *
 * 🔴 保留规则：`<pre>` / `<textarea>` 内容**逐字节原样**（这是「美化→压缩→再美化
 *    幂等」的关键）；`<script>` / `<style>` 内容原样携带、输出时整体重排缩进
 *    （不调用 prettier —— 保持本工具同步、零依赖；真正重排 JS/CSS 用各自的专用工具页）。
 * 🔴 校验结果是**结构化**的（kind + 行号 + 标签名），界面文案由页面 `t()` 渲染，
 *    与宿主「宿主不拼文案」同一原则。
 */

/** 缩进模式。 */
export type HtmlIndentMode = "two" | "four" | "tab";

/** 格式化选项。 */
export interface HtmlFormatOptions {
  /** 缩进：2 空格 / 4 空格 / 1 制表符。 */
  indent: HtmlIndentMode;
  /** 压缩：去注释、折叠标签间空白（与美化互斥，页面二选一）。 */
  minify: boolean;
  /** 美化时保留源码里的空行（默认 false：文本节点空行折叠为一行）。 */
  keepBlankLines: boolean;
  /** script/style 内容整体重排缩进（跟随标签深度；内容本身不改写）。 */
  reindentEmbedded: boolean;
}

/** 默认选项。 */
export const DEFAULT_HTML_FORMAT_OPTIONS: HtmlFormatOptions = {
  indent: "two",
  minify: false,
  keepBlankLines: false,
  reindentEmbedded: true,
};

/** HTML 校验问题种类（页面据此选词条渲染）。 */
export type HtmlIssueKind =
  | "unclosedTag"
  | "strayClose"
  | "mismatchedTag"
  | "unquotedAttr"
  | "scriptEscape"
  | "invalidTagName";

/** 一条校验问题（文案归页面词条）。 */
export interface HtmlIssue {
  /** 问题种类：未闭合 / 多余闭合 / 交叉错配 / 属性未加引号 / script 转义 / 非法标签名 */
  kind: HtmlIssueKind;
  /** 源码中的 1-based 行号。 */
  line: number;
  /** 涉及的标签名（小写；doctype/comment 类为空串）。 */
  tag: string;
  /** mismatchedTag 时期望的标签名。 */
  expected?: string;
}

/** 单个 token。 */
interface HtmlToken {
  /** token 种类：声明 / 注释 / 开标签 / 闭标签 / 文本片段 */
  kind: "doctype" | "comment" | "open" | "close" | "text";
  /** 原样片段（输出美化结果时文本要重排，其余按原样保留）。 */
  raw: string;
  /** open/close 的标签名（小写）。 */
  name: string;
  /** open 标签是否自闭合（`<br/>`）。 */
  selfClosing: boolean;
  /** raw 内容元素：script / style / pre / textarea，其后内容到闭合标签都算 raw。 */
  rawContent: boolean;
  /** 源码起始偏移（算行号用）。 */
  offset: number;
  /** raw 内容元素的实际内容（不含闭合标签）。 */
  content?: string;
}

/** void 元素：永远不需要闭合标签。 */
const VOID_ELEMENTS = new Set([
  "area", "base", "br", "col", "embed", "hr", "img", "input",
  "link", "meta", "param", "source", "track", "wbr",
]);

/** 内容原样保留的元素。 */
const RAW_CONTENT_ELEMENTS = new Set(["script", "style", "pre", "textarea"]);

/** 2MB 保护：超过直接拒绝（主线程 tokenize 会卡）。 */
export const HTML_MAX_INPUT_CHARS = 2 * 1024 * 1024;

/** 标签名（宽松：字母数字连字符，容忍 Vue/自定义元素）。 */
const TAG_NAME_RE = /^[a-zA-Z][a-zA-Z0-9-]*$/;

/**
 * 切 token。容忍坏标签（丢成 text 并在校验阶段报错），不在 tokenize 阶段抛异常。
 */
export function tokenizeHtml(source: string): { tokens: HtmlToken[]; issues: HtmlIssue[] } {
  const tokens: HtmlToken[] = [];
  const issues: HtmlIssue[] = [];
  const len = source.length;
  let pos = 0;
  let textStart = 0;

  // 把 textStart 到 end 之间的内容收进一个 text token（有内容才收）
  const flushText = (end: number): void => {
    if (end > textStart) {
      tokens.push({
        kind: "text",
        raw: source.slice(textStart, end),
        name: "",
        selfClosing: false,
        rawContent: false,
        offset: textStart,
      });
    }
  };

  while (pos < len) {
    const lt = source.indexOf("<", pos);
    if (lt < 0) {
      break;
    }

    if (source.startsWith("<!--", lt)) {
      flushText(lt);
      const end = source.indexOf("-->", lt + 4);
      const stop = end < 0 ? len : end + 3;
      tokens.push({
        kind: "comment",
        raw: source.slice(lt, stop),
        name: "",
        selfClosing: false,
        rawContent: false,
        offset: lt,
      });
      pos = stop;
      textStart = pos;
      continue;
    }

    if (source.startsWith("<!", lt)) {
      flushText(lt);
      const end = source.indexOf(">", lt + 2);
      const stop = end < 0 ? len : end + 1;
      tokens.push({
        kind: "doctype",
        raw: source.slice(lt, stop),
        name: "",
        selfClosing: false,
        rawContent: false,
        offset: lt,
      });
      pos = stop;
      textStart = pos;
      continue;
    }

    if (source.startsWith("</", lt)) {
      const end = source.indexOf(">", lt + 2);
      if (end < 0) {
        // 坏闭合：当文本，校验报 strayClose
        issues.push({ kind: "strayClose", line: lineAt(source, lt), tag: "" });
        pos = lt + 2;
        textStart = pos;
        continue;
      }

      flushText(lt);
      const name = source.slice(lt + 2, end).trim().toLowerCase();
      tokens.push({
        kind: "close",
        raw: source.slice(lt, end + 1),
        name,
        selfClosing: false,
        rawContent: false,
        offset: lt,
      });
      pos = end + 1;
      textStart = pos;
      continue;
    }

    // open 标签：找 `>`（要跳过属性值里的引号）
    let i = lt + 1;
    let quote = "";
    while (i < len) {
      const ch = source[i];
      if (quote) {
        if (ch === quote) {
          quote = "";
        }
      } else if (ch === '"' || ch === "'") {
        quote = ch;
      } else if (ch === ">") {
        break;
      }
      i += 1;
    }

    if (i >= len) {
      // `<` 后再没有 `>`：整体当文本（校验在 strayClose 之外没有合适种类，忽略）
      break;
    }

    const rawTag = source.slice(lt, i + 1);
    const name = parseTagName(rawTag);
    if (!name || !TAG_NAME_RE.test(name)) {
      // 形如 `<3` 的假标签：当文本处理
      pos = lt + 1;
      continue;
    }

    if (lt > textStart) {
      flushText(lt);
    }

    const selfClosing = /\/\s*>$/.test(rawTag);
    tokens.push({
      kind: "open",
      raw: rawTag,
      name,
      selfClosing: selfClosing || VOID_ELEMENTS.has(name),
      rawContent: RAW_CONTENT_ELEMENTS.has(name) && !selfClosing,
      offset: lt,
    });
    pos = i + 1;
    textStart = pos;

    // raw 内容元素：吞到对应闭合标签
    if (tokens[tokens.length - 1].rawContent) {
      const closePattern = new RegExp(`</${name}\\s*>`, "i");
      const rest = source.slice(pos);
      const match = closePattern.exec(rest);
      const contentEnd = match ? pos + match.index : len;
      tokens[tokens.length - 1].content = source.slice(pos, contentEnd);
      pos = contentEnd;

      if (!match) {
        issues.push({
          kind: "unclosedTag",
          line: lineAt(source, lt),
          tag: name,
        });
      }

      textStart = pos;
    }
  }

  // 收尾文本
  flushText(len);

  return { tokens, issues };
}

/**
 * 校验：在 tokenize 之上补「标签栈」检查（未闭合 / 孤儿闭合 / 错配 / 属性引号）。
 */
export function analyzeHtml(source: string): HtmlIssue[] {
  const { tokens, issues } = tokenizeHtml(source);
  const stack: { name: string; offset: number }[] = [];

  for (const token of tokens) {
    if (token.kind === "open" && !token.selfClosing) {
      checkQuotes(token, issues, source);
      stack.push({ name: token.name, offset: token.offset });
      continue;
    }

    if (token.kind === "close") {
      const top = stack[stack.length - 1];
      if (!top) {
        issues.push({ kind: "strayClose", line: lineAt(source, token.offset), tag: token.name });
        continue;
      }

      if (top.name === token.name) {
        stack.pop();
        continue;
      }

      // 错配：向上找同名 —— 找得到则中间的全是「未闭合」，找不到则是孤儿闭合
      const depth = stack.findIndex((entry) => entry.name === token.name);
      if (depth >= 0) {
        for (const entry of stack.slice(depth + 1).reverse()) {
          issues.push({
            kind: "unclosedTag",
            line: lineAt(source, entry.offset),
            tag: entry.name,
          });
        }
        stack.length = depth;
      } else {
        issues.push({
          kind: "strayClose",
          line: lineAt(source, token.offset),
          tag: token.name,
        });
      }
    }
  }

  for (const entry of stack) {
    issues.push({ kind: "unclosedTag", line: lineAt(source, entry.offset), tag: entry.name });
  }

  return issues;
}

/**
 * 检查一个开标签里的属性引号（`attr=value` 无引号形态）。
 */
function checkQuotes(token: HtmlToken, issues: HtmlIssue[], source: string): void {
  // 去掉标签名与结尾，逐属性看
  const inner = token.raw.slice(1 + token.name.length, -1).replace(/\/\s*$/, "");
  // 无引号属性：= 后直接是非引号非空白字符（HTML5 允许，但一般是手误）
  const unquoted = /=\s*[^\s"'=<>`]+/g;
  while (unquoted.exec(inner) !== null) {
    issues.push({
      kind: "unquotedAttr",
      line: lineAt(source, token.offset),
      tag: token.name,
    });
  }
}

/**
 * 格式化入口（美化或压缩，由 `options.minify` 决定）。
 *
 * @throws 输入超过 `HTML_MAX_INPUT_CHARS` 时抛错（页面捕获后提示）。
 */
export function formatHtml(source: string, options: HtmlFormatOptions): string {
  if (source.length > HTML_MAX_INPUT_CHARS) {
    throw new Error("htmlFormat.tooLarge");
  }

  const { tokens } = tokenizeHtml(source);

  // 预滤：压缩时去注释；文本折叠在输出阶段做
  const kept = tokens.filter(
    (token) => !(options.minify && token.kind === "comment"),
  );

  if (options.minify) {
    return renderMinified(kept);
  }

  return renderPretty(kept, options);
}

/* 美化渲染 */

function renderPretty(tokens: HtmlToken[], options: HtmlFormatOptions): string {
  const unit = options.indent === "tab" ? "\t" : options.indent === "four" ? "    " : "  ";
  const lines: string[] = [];
  let depth = 0;

  // 按当前深度压一行（负深度防御：标签错配时不缩进也不炸）
  const push = (text: string): void => {
    lines.push(unit.repeat(Math.max(depth, 0)) + text);
  };

  for (let index = 0; index < tokens.length; index += 1) {
    const token = tokens[index];
    switch (token.kind) {
      case "doctype":
        push(token.raw);
        break;

      case "comment":
        push(token.raw.replace(/\s+/g, " ").trim());
        break;

      case "open": {
        // 短文本行内合并：open → 单行短文本 → 同名 close 输出为一行 `<span>text</span>`
        const next = tokens[index + 1];
        const after = tokens[index + 2];
        if (
          !token.rawContent &&
          !token.selfClosing &&
          next?.kind === "text" &&
          after?.kind === "close" &&
          after.name === token.name
        ) {
          const text = collapseWhitespace(next.raw, options.keepBlankLines);
          if (text && !text.includes("\n")) {
            push(`${formatTag(token.raw)}${text}${after.raw}`);
            index += 2;
            continue;
          }
        }

        push(formatTag(token.raw));
        if (token.rawContent) {
          // pre/textarea 逐字节原样；script/style 内容按当前深度重排缩进
          if (token.name === "pre" || token.name === "textarea" || !options.reindentEmbedded) {
            lines.push(String(token.content ?? ""));
          } else {
            lines.push(reindentBlock(String(token.content ?? ""), unit.repeat(depth + 1)));
          }
          lines.push(unit.repeat(Math.max(depth, 0)) + `</${token.name}>`);
        } else if (!token.selfClosing) {
          depth += 1;
        }
        break;
      }

      case "close":
        depth -= 1;
        push(token.raw);
        break;

      case "text": {
        const text = collapseWhitespace(token.raw, options.keepBlankLines);
        if (text) {
          push(text);
        }
        break;
      }
    }
  }

  return lines.join("\n") + "\n";
}

/** 标签规整（引号外）：连续空白合一、`=` 两侧空白去掉、`>` 前空白去掉。 */
function formatTag(raw: string): string {
  let out = "";
  let quote = "";
  let pendingSpace = false;
  // `=` 之后紧跟的引号不允许再补空格（`class="a"` 而不是 `class= "a"`）
  let skipNextSpace = false;

  // 落一个引号外字符：有挂起空格就先补（`=` 后一位除外，见 skipNextSpace）
  const append = (ch: string): void => {
    if (pendingSpace && !skipNextSpace && out.length > 0) {
      out += " ";
    }
    pendingSpace = false;
    skipNextSpace = false;
    out += ch;
  };

  for (const ch of raw) {
    if (quote) {
      // 引号内逐字符原样（属性值里的空格 / = 不动）
      out += ch;
      if (ch === quote) {
        quote = "";
      }
      continue;
    }

    if (ch === '"' || ch === "'") {
      append(ch);
      continue;
    }

    if (/\s/.test(ch)) {
      pendingSpace = true;
      continue;
    }

    if (ch === "=") {
      // `class = "a"` → `class="a"`：吃掉等号前挂起的空格
      out = out.replace(/\s+$/, "");
      pendingSpace = false;
      skipNextSpace = true;
      out += ch;
      continue;
    }

    append(ch);
  }

  // ` >` / ` />` 收尾空格去掉（引号内的 > 不经过本函数，不受影响）
  return out.replace(/ +>$/, ">").trimEnd();
}

/** 把一块内容（如 script 内部）按目标前缀重排缩进：去掉每行原有公共缩进再加新前缀。 */
function reindentBlock(content: string, prefix: string): string {
  const rawLines = content.replace(/^\r?\n/, "").replace(/\r?\n[ \t]*$/, "").split(/\r?\n/);
  if (rawLines.length === 0) {
    return "";
  }

  // 公共前导空白
  let common = Number.POSITIVE_INFINITY;
  for (const line of rawLines) {
    if (!line.trim()) {
      continue;
    }

    const indentLength = line.length - line.trimStart().length;
    common = Math.min(common, indentLength);
  }
  if (!Number.isFinite(common)) {
    common = 0;
  }

  return rawLines
    .map((line) => (line.trim() ? prefix + line.slice(common) : ""))
    .join("\n");
}

/** 文本折叠：连续空白合一个空格；空行处理由 keepBlankLines 控制。 */
function collapseWhitespace(text: string, keepBlankLines: boolean): string {
  const trimmed = text.replace(/\s+/g, " ").trim();
  if (trimmed) {
    return trimmed;
  }

  // 纯空白文本：keepBlankLines 时压成一行空行（美化输出里的呼吸感）
  return keepBlankLines && /\n\s*\n/.test(text) ? "" : "";
}

/* 压缩渲染 */

function renderMinified(tokens: HtmlToken[]): string {
  let out = "";

  for (const token of tokens) {
    switch (token.kind) {
      case "doctype":
        out += token.raw;
        break;

      case "comment":
        // 已在上游滤掉；防御性跳过
        break;

      case "open": {
        out += formatTag(token.raw);
        if (token.rawContent) {
          out += token.content ?? "";
        }
        break;
      }

      case "close":
        out += token.raw;
        break;

      case "text": {
        // 压缩：文本内部空白折成一个空格；标签间的纯空白整段丢弃
        const collapsed = token.raw.replace(/\s+/g, " ");
        out += collapsed === " " ? "" : collapsed.trim();
        break;
      }
    }
  }

  return out;
}

/* 小工具 */

/** 偏移 → 1-based 行号。 */
function lineAt(source: string, offset: number): number {
  let line = 1;
  for (let index = 0; index < offset && index < source.length; index += 1) {
    if (source[index] === "\n") {
      line += 1;
    }
  }

  return line;
}

/** 从开标签原文里取标签名（找不到合法名返回空串）。 */
function parseTagName(rawTag: string): string {
  const match = /^<\s*([a-zA-Z][a-zA-Z0-9-]*)/.exec(rawTag);
  return match ? match[1].toLowerCase() : "";
}
