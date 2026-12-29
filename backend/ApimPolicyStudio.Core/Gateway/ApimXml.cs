using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ApimPolicyStudio.Core.Gateway;

/// <summary>
/// APIM stores policies in "rawxml": C# inside <c>@(...)</c> / <c>@{...}</c> is NOT XML-escaped, so
/// <c>context.Variables["x"]</c> or <c>Body.As&lt;string&gt;()</c> appear literally inside attribute values
/// and text. That is not well-formed XML, so plain XML parsers reject most real-world policies.
/// This reader scans each expression as C# (strings, verbatim/interpolated strings, chars, nesting)
/// and escapes it before handing the document to <see cref="XDocument"/>; the writer reverses it.
/// </summary>
public static class ApimXml
{
    public static XDocument Parse(string raw, LoadOptions options = LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace)
        => XDocument.Parse(Escape(raw), options);

    public static XElement ParseElement(string raw)
        => XElement.Parse(Escape(raw), LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);

    public static bool TryParse(string raw, out XDocument? doc, out XmlException? error)
    {
        try
        {
            doc = Parse(raw);
            error = null;
            return true;
        }
        catch (XmlException ex)
        {
            doc = null;
            error = ex;
            return false;
        }
    }

    /// <summary>Turns rawxml into well-formed XML. Already-escaped (format=xml) input is left alone.</summary>
    public static string Escape(string raw)
    {
        var sb = new StringBuilder(raw.Length + 64);
        var i = 0;
        var n = raw.Length;
        while (i < n)
        {
            var c = raw[i];

            // Comments, CDATA and processing instructions pass through untouched
            if (c == '<' && Starts(raw, i, "<!--"))
            {
                var end = raw.IndexOf("-->", i + 4, StringComparison.Ordinal);
                end = end < 0 ? n : end + 3;
                sb.Append(raw, i, end - i);
                i = end;
                continue;
            }
            if (c == '<' && Starts(raw, i, "<![CDATA["))
            {
                var end = raw.IndexOf("]]>", i, StringComparison.Ordinal);
                end = end < 0 ? n : end + 3;
                sb.Append(raw, i, end - i);
                i = end;
                continue;
            }
            if (c == '<' && i + 1 < n && (char.IsLetter(raw[i + 1]) || raw[i + 1] == '_'))
            {
                i = CopyStartTag(raw, i, sb);
                continue;
            }
            if (c == '@' && i + 1 < n && (raw[i + 1] == '(' || raw[i + 1] == '{') && IsTextExpressionStart(raw, i))
            {
                var end = ScanExpression(raw, i + 1);
                if (end >= n)
                {
                    // Unterminated: stop at the closing tag so the XML still parses and the
                    // validator can report the expression itself rather than "unexpected EOF"
                    var close = raw.IndexOf("</", i, StringComparison.Ordinal);
                    if (close > i) end = close;
                }
                AppendEscaped(sb, raw, i, end - i, quote: null);
                i = end;
                continue;
            }

            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private static bool Starts(string s, int i, string token) => string.CompareOrdinal(s, i, token, 0, token.Length) == 0;

    /// <summary>An expression in text must be the first non-whitespace thing after '&gt;'.</summary>
    private static bool IsTextExpressionStart(string raw, int at)
    {
        for (var j = at - 1; j >= 0; j--)
        {
            if (char.IsWhiteSpace(raw[j])) continue;
            return raw[j] == '>';
        }
        return false;
    }

    private static int CopyStartTag(string raw, int i, StringBuilder sb)
    {
        var n = raw.Length;
        while (i < n)
        {
            var c = raw[i];
            if (c == '>')
            {
                sb.Append(c);
                return i + 1;
            }
            if (c == '"' || c == '\'')
            {
                var quote = c;
                sb.Append(c);
                i++;
                var valueStart = i;
                // Skip whitespace inside the value to see if it's an expression
                var k = i;
                while (k < n && char.IsWhiteSpace(raw[k])) k++;
                if (k + 1 < n && raw[k] == '@' && (raw[k + 1] == '(' || raw[k + 1] == '{'))
                {
                    sb.Append(raw, valueStart, k - valueStart);
                    var end = ScanExpression(raw, k + 1);
                    if (end >= n)
                    {
                        var q = raw.IndexOf(quote, k);
                        if (q > k) end = q;
                    }
                    AppendEscaped(sb, raw, k, end - k, quote);
                    i = end;
                    // Anything between the expression end and the closing quote is copied literally
                    while (i < n && raw[i] != quote)
                    {
                        AppendEscapedChar(sb, raw[i], quote);
                        i++;
                    }
                }
                else
                {
                    while (i < n && raw[i] != quote)
                    {
                        sb.Append(raw[i]);
                        i++;
                    }
                }
                if (i < n)
                {
                    sb.Append(quote);
                    i++;
                }
                continue;
            }
            sb.Append(c);
            i++;
        }
        return i;
    }

    /// <summary>
    /// Given the index of the opening '(' or '{', returns the index just past its matching closer,
    /// skipping C# string/char literals and comments.
    /// </summary>
    public static int ScanExpression(string s, int open)
    {
        var closer = s[open] == '(' ? ')' : '}';
        var depth = 0;
        var i = open;
        var n = s.Length;
        while (i < n)
        {
            var c = s[i];
            if (c == '/' && i + 1 < n && s[i + 1] == '/')
            {
                var nl = s.IndexOf('\n', i);
                i = nl < 0 ? n : nl;
                continue;
            }
            if (c == '/' && i + 1 < n && s[i + 1] == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? n : end + 2;
                continue;
            }
            if (c == '"' || c == '\'' || (c == '@' || c == '$') && i + 1 < n && (s[i + 1] == '"' || s[i + 1] is '@' or '$' && i + 2 < n && s[i + 2] == '"'))
            {
                i = SkipLiteral(s, i);
                continue;
            }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                depth--;
                if (depth == 0) return c == closer ? i + 1 : i + 1;
            }
            i++;
        }
        return n; // unterminated — let the XML parser / validator report it
    }

    private static int SkipLiteral(string s, int i)
    {
        var n = s.Length;
        var verbatim = false;
        var interpolated = false;
        while (i < n && (s[i] == '@' || s[i] == '$'))
        {
            if (s[i] == '@') verbatim = true; else interpolated = true;
            i++;
        }
        if (i >= n) return n;
        var quote = s[i];
        if (quote == '\'')
        {
            i++;
            while (i < n && s[i] != '\'')
            {
                if (s[i] == '\\') i++;
                i++;
            }
            return Math.Min(n, i + 1);
        }

        // Raw string literal """..."""
        if (!verbatim && Starts(s, i, "\"\"\""))
        {
            var end = s.IndexOf("\"\"\"", i + 3, StringComparison.Ordinal);
            return end < 0 ? n : end + 3;
        }

        i++; // opening "
        while (i < n)
        {
            var c = s[i];
            if (interpolated && c == '{')
            {
                if (i + 1 < n && s[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }
                i = ScanHole(s, i);
                continue;
            }
            if (!verbatim && c == '\\')
            {
                i += 2;
                continue;
            }
            if (c == '"')
            {
                if (verbatim && i + 1 < n && s[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        return n;
    }

    /// <summary>Interpolation hole {...} — may contain nested strings.</summary>
    private static int ScanHole(string s, int open)
    {
        var depth = 0;
        var i = open;
        var n = s.Length;
        while (i < n)
        {
            var c = s[i];
            if (c == '"' || c == '\'' || (c == '@' || c == '$') && i + 1 < n && s[i + 1] == '"')
            {
                i = SkipLiteral(s, i);
                continue;
            }
            if (c is '{' or '(' or '[') depth++;
            else if (c is '}' or ')' or ']')
            {
                depth--;
                if (depth == 0) return i + 1;
            }
            i++;
        }
        return n;
    }

    private static void AppendEscaped(StringBuilder sb, string s, int start, int length, char? quote)
    {
        for (var j = start; j < start + length; j++)
        {
            var c = s[j];
            if (c == '&' && LooksLikeEntity(s, j))
            {
                // Already-escaped (format="xml") content — keep it
                sb.Append(c);
                continue;
            }
            AppendEscapedChar(sb, c, quote);
        }
    }

    private static void AppendEscapedChar(StringBuilder sb, char c, char? quote)
    {
        switch (c)
        {
            case '<': sb.Append("&lt;"); break;
            case '>': sb.Append("&gt;"); break;
            case '&': sb.Append("&amp;"); break;
            case '"' when quote == '"': sb.Append("&quot;"); break;
            case '\'' when quote == '\'': sb.Append("&apos;"); break;
            case '\n' when quote != null: sb.Append("&#10;"); break;
            case '\r' when quote != null: sb.Append("&#13;"); break;
            case '\t' when quote != null: sb.Append("&#9;"); break;
            default: sb.Append(c); break;
        }
    }

    private static bool LooksLikeEntity(string s, int amp)
    {
        var semi = s.IndexOf(';', amp + 1);
        if (semi < 0 || semi - amp > 10) return false;
        var name = s.Substring(amp + 1, semi - amp - 1);
        return name is "lt" or "gt" or "amp" or "quot" or "apos" ||
               name.Length > 1 && name[0] == '#' && name.Skip(1).All(ch => char.IsDigit(ch) || ch is 'x' or 'X' || Uri.IsHexDigit(ch));
    }

    // ───────────────────────── writer ─────────────────────────

    /// <summary>Serialises back to APIM rawxml: expressions are written unescaped, like the extractor does.</summary>
    public static string ToRaw(XElement element, string indent = "    ")
    {
        var sb = new StringBuilder();
        Write(sb, element, 0, indent);
        return sb.ToString().TrimEnd();
    }

    private static void Write(StringBuilder sb, XElement el, int level, string indent)
    {
        var pad = string.Concat(Enumerable.Repeat(indent, level));
        sb.Append(pad).Append('<').Append(el.Name.LocalName);
        foreach (var a in el.Attributes())
        {
            sb.Append(' ').Append(a.Name.LocalName).Append("=\"");
            sb.Append(IsExpression(a.Value) ? a.Value : EscapeAttr(a.Value));
            sb.Append('"');
        }

        var nodes = el.Nodes().Where(n => n is not XText t || !string.IsNullOrWhiteSpace(t.Value) || el.Nodes().All(x => x is XText)).ToList();
        if (nodes.Count == 0 || nodes.All(x => x is XText t && t.Value.Length == 0))
        {
            sb.AppendLine(" />");
            return;
        }

        if (nodes.All(x => x is XText or XCData))
        {
            var text = string.Concat(nodes.Select(x => x is XCData c ? $"<![CDATA[{c.Value}]]>" : ((XText)x).Value));
            sb.Append('>');
            sb.Append(IsExpression(text) || nodes.Any(x => x is XCData) ? text : EscapeText(text));
            sb.Append("</").Append(el.Name.LocalName).AppendLine(">");
            return;
        }

        sb.AppendLine(">");
        foreach (var node in nodes)
        {
            switch (node)
            {
                case XElement child: Write(sb, child, level + 1, indent); break;
                case XComment comment: sb.Append(pad).Append(indent).Append("<!--").Append(comment.Value).AppendLine("-->"); break;
                case XCData cdata: sb.Append(pad).Append(indent).Append("<![CDATA[").Append(cdata.Value).AppendLine("]]>"); break;
                case XText text when !string.IsNullOrWhiteSpace(text.Value):
                    sb.Append(pad).Append(indent).AppendLine(IsExpression(text.Value) ? text.Value.Trim() : EscapeText(text.Value.Trim()));
                    break;
            }
        }
        sb.Append(pad).Append("</").Append(el.Name.LocalName).AppendLine(">");
    }

    public static bool IsExpression(string value)
    {
        var t = value.TrimStart();
        return t.Length > 1 && t[0] == '@' && (t[1] == '(' || t[1] == '{');
    }

    private static string EscapeAttr(string v) => v.Replace("&", "&amp;").Replace("<", "&lt;").Replace("\"", "&quot;");
    private static string EscapeText(string v) => v.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
