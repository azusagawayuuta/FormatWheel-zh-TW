using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace FormatWheel;

public sealed record RichRun(string Text, double Size, bool Bold, bool Italic);

public sealed class RichParagraph
{
    public List<RichRun> Runs { get; } = new();
    public string Plain => string.Concat(Runs.Select(r => r.Text));
}

/// Paragraphs of styled runs: the Windows stand-in for NSAttributedString.
public sealed class RichText
{
    public List<RichParagraph> Paragraphs { get; } = new();
    public string Plain => string.Join("\n", Paragraphs.Select(p => p.Plain));
}

/// LibreOffice does what textutil does on the Mac.
public static class LibreOffice
{
    static readonly SemaphoreSlim gate = new(1, 1);

    public static readonly Dictionary<string, string> Filters = new()
    {
        ["txt"] = "txt:Text (encoded):UTF8",
        ["html"] = "html:HTML (StarWriter)",
        ["rtf"] = "rtf:Rich Text Format",
        ["doc"] = "doc:MS Word 97",
        ["docx"] = "docx:MS Word 2007 XML",
        ["odt"] = "odt:writer8",
        ["pdf"] = "pdf:writer_pdf_Export",
    };

    /// Converts `input` to `fmt` and returns the generated file inside `outDir`.
    public static async Task<string> Convert(string input, string fmt, string outDir, string? infilter = null)
    {
        var soffice = Shell.Find("soffice") ?? throw new FWError(Shell.InstallHint("soffice"));
        var profile = new Uri(Path.Combine(Platform.DataDir, "LibreOfficeProfile") + Path.DirectorySeparatorChar).AbsoluteUri;
        var args = new List<string> { "-env:UserInstallation=" + profile, "--headless", "--invisible", "--norestore", "--nolockcheck", "--nodefault",
                                      "--convert-to", Filters.GetValueOrDefault(fmt, fmt), "--outdir", outDir };
        if (infilter != null) args.Add("--infilter=" + infilter);
        args.Add(input);
        await gate.WaitAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            await Shell.Run(soffice, args, token: timeout.Token);
        }
        catch (OperationCanceledException)
        {
            throw new FWError("LibreOffice 轉換逾時");
        }
        finally { gate.Release(); }
        var generated = Path.Combine(outDir, Out.BaseName(input) + "." + fmt);
        if (!File.Exists(generated)) throw new FWError($"LibreOffice 沒能轉成 {fmt.ToUpperInvariant()}");
        return generated;
    }

    public static string? InFilter(string path) => Out.Ext(path).ToLowerInvariant() switch
    {
        "html" or "htm" => "HTML (StarWriter)",
        "txt" or "text" => "Text (encoded):UTF8",
        _ => null,
    };
}

public static class DocOps
{
    static DocOps() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static readonly HashSet<string> TextutilFormats = new() { "txt", "html", "rtf", "rtfd", "doc", "docx", "wordml", "odt", "webarchive" };

    public static bool IsMarkdown(string path) => Out.Ext(path).ToLowerInvariant() is "md" or "markdown";
    static bool IsText(string path) => Out.Ext(path).ToLowerInvariant() is "txt" or "text";

    /// Reads a text file as UTF-8, falling back to Big5 and GB18030 for older Chinese files.
    public static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿'); }
        catch (DecoderFallbackException) { }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        foreach (var cp in new[] { 950, 54936 })
        {
            try { return Encoding.GetEncoding(cp, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes); }
            catch (DecoderFallbackException) { }
        }
        return Encoding.UTF8.GetString(bytes);
    }

    /// A UTF-8 copy of a plain-text file, so LibreOffice reads it with the right encoding.
    static string Utf8Copy(string path, string tmp)
    {
        var copy = Path.Combine(tmp, Path.GetFileName(path));
        File.WriteAllText(copy, ReadText(path), new UTF8Encoding(false));
        return copy;
    }

    /// Any supported document as rich text (LibreOffice does the parsing out of process).
    public static async Task<RichText> Load(string path)
    {
        if (IsMarkdown(path)) return Html.Parse(Markdown.ToHtml(ReadText(path)));
        if (IsText(path))
        {
            var text = new RichText();
            foreach (var line in ReadText(path).Replace("\r\n", "\n").Split('\n'))
            {
                var p = new RichParagraph();
                if (line.Length > 0) p.Runs.Add(new RichRun(line, 12, false, false));
                text.Paragraphs.Add(p);
            }
            return text;
        }
        if (Out.Ext(path).ToLowerInvariant() is "html" or "htm") return Html.Parse(ReadText(path));
        var tmp = Out.TempDir();
        try
        {
            var html = await LibreOffice.Convert(path, "html", tmp);
            return Html.Parse(ReadText(html));
        }
        finally { Out.TryDelete(tmp); }
    }

    public static async Task Write(RichText text, string output, string fmt)
    {
        switch (fmt)
        {
            case "txt": await File.WriteAllTextAsync(output, text.Plain); return;
            case "md": await File.WriteAllTextAsync(output, Markdown.From(text)); return;
            case "html": await File.WriteAllTextAsync(output, Writers.Html(text)); return;
            case "rtf": await File.WriteAllTextAsync(output, Writers.Rtf(text), Encoding.ASCII); return;
            case "docx": Writers.Docx(text, output); return;
            case "pdf" or "odt" or "doc":
                var tmp = Out.TempDir();
                try
                {
                    var docx = Path.Combine(tmp, Out.BaseName(output) + ".docx");
                    Writers.Docx(text, docx);
                    var generated = await LibreOffice.Convert(docx, fmt, tmp);
                    File.Copy(generated, output);
                }
                finally { Out.TryDelete(tmp); }
                return;
            default:
                throw new FWError($"不支持寫入 {fmt.ToUpperInvariant()}");
        }
    }

    public static async Task<OpResult> Convert(string path, string fmt)
    {
        var output = Out.Url(path, fmt);
        if (!IsMarkdown(path) && (TextutilFormats.Contains(fmt) || fmt == "pdf") && Shell.Has("soffice"))
        {
            var tmp = Out.TempDir();
            try
            {
                var input = IsText(path) ? Utf8Copy(path, tmp) : path;
                var outDir = Path.Combine(tmp, "out");
                Directory.CreateDirectory(outDir);
                var generated = await LibreOffice.Convert(input, fmt, outDir, LibreOffice.InFilter(path));
                File.Copy(generated, output);
                return new OpResult(output);
            }
            catch
            {
                Out.TryDelete(output);
                throw;
            }
            finally { Out.TryDelete(tmp); }
        }
        if (IsMarkdown(path) && fmt == "txt")
        {
            await File.WriteAllTextAsync(output, Markdown.Plain(ReadText(path)));
            return new OpResult(output);
        }
        if (IsMarkdown(path) && fmt == "html")
        {
            await File.WriteAllTextAsync(output, Markdown.ToHtml(ReadText(path)));
            return new OpResult(output);
        }
        if (IsMarkdown(path) && fmt == "pdf")
        {
            var tmp = Out.TempDir();
            try
            {
                var html = Path.Combine(tmp, Out.BaseName(path) + ".html");
                await File.WriteAllTextAsync(html, Markdown.ToHtml(ReadText(path)));
                var generated = await LibreOffice.Convert(html, "pdf", tmp, "HTML (StarWriter)");
                File.Copy(generated, output);
                return new OpResult(output);
            }
            finally { Out.TryDelete(tmp); }
        }
        await Write(await Load(path), output, fmt);
        return new OpResult(output);
    }

    public static async Task<string> PlainText(string path)
    {
        if (IsMarkdown(path)) return Markdown.Plain(ReadText(path));
        if (IsText(path)) return ReadText(path);
        return (await Load(path)).Plain;
    }

    public static async Task<OpResult> Count(string path)
    {
        var text = await PlainText(path);
        int cjk = 0, other = 0, words = 0;
        bool inWord = false;
        for (int i = 0; i < text.Length; i++)
        {
            int v = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length) { v = char.ConvertToUtf32(text[i], text[i + 1]); i++; }
            if ((v >= 0x4E00 && v <= 0x9FFF) || (v >= 0x3400 && v <= 0x4DBF) || (v >= 0x20000 && v <= 0x2A6DF) || (v >= 0xF900 && v <= 0xFAFF))
            {
                cjk++;
                inWord = false;
                continue;
            }
            var s = char.ConvertFromUtf32(v);
            if (char.IsLetterOrDigit(s, 0))
            {
                if (!inWord) words++;
                inWord = true;
            }
            else inWord = false;
            if (!char.IsWhiteSpace(s, 0)) other++;
        }
        var total = cjk + words;
        var parts = new List<string> { $"共 {Fmt.Count(total)} 字" };
        if (cjk > 0 && words > 0) parts.Add($"中文 {Fmt.Count(cjk)} · 英文 {Fmt.Count(words)} 詞");
        parts.Add($"{Fmt.Count(cjk + other)} 個字元（不含空格）");
        return new OpResult { Note = string.Join(" · ", parts) };
    }

    public static async Task<OpResult> Copy(string path)
    {
        var text = (await PlainText(path)).Trim();
        if (text.Length == 0) throw new FWError("文件裡沒有文字");
        return new OpResult { Note = $"已複製 {Fmt.Count(text.Length)} 字", Clip = text };
    }
}

/// HTML (from LibreOffice or the Markdown renderer) into paragraphs of styled runs.
public static class Html
{
    static readonly HashSet<string> Blocks = new() { "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "li", "pre", "blockquote", "tr", "dt", "dd", "title", "table", "ul", "ol", "body", "center" };

    public static RichText Parse(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        var text = new RichText();
        var body = doc.DocumentNode.SelectSingleNode("//body") ?? doc.DocumentNode;
        var current = new RichParagraph();
        void Flush()
        {
            if (current.Runs.Count > 0 || (text.Paragraphs.Count > 0 && text.Paragraphs[^1].Runs.Count > 0)) text.Paragraphs.Add(current);
            current = new RichParagraph();
        }
        void Walk(HtmlNode node, double size, bool bold, bool italic, bool pre)
        {
            foreach (var child in node.ChildNodes)
            {
                if (child.NodeType == HtmlNodeType.Text)
                {
                    var s = WebUtility.HtmlDecode(child.InnerText);
                    if (!pre) s = Regex.Replace(s, @"\s+", " ");
                    if (current.Runs.Count == 0 && !pre) s = s.TrimStart();
                    if (s.Length == 0) continue;
                    if (pre && s.Contains('\n'))
                    {
                        var lines = s.Split('\n');
                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (i > 0) Flush();
                            if (lines[i].Length > 0) current.Runs.Add(new RichRun(lines[i], size, bold, italic));
                        }
                    }
                    else current.Runs.Add(new RichRun(s, size, bold, italic));
                    continue;
                }
                if (child.NodeType != HtmlNodeType.Element) continue;
                var tag = child.Name.ToLowerInvariant();
                if (tag is "script" or "style" or "head" or "title") continue;
                if (tag == "br") { Flush(); continue; }
                double s2 = size; bool b2 = bold, i2 = italic;
                switch (tag)
                {
                    case "h1": s2 = 24; b2 = true; break;
                    case "h2": s2 = 18; b2 = true; break;
                    case "h3": s2 = 15; b2 = true; break;
                    case "h4" or "h5" or "h6": s2 = 13; b2 = true; break;
                    case "b" or "strong" or "th": b2 = true; break;
                    case "i" or "em": i2 = true; break;
                    case "code" or "pre" or "tt": s2 = size * 0.9; break;
                    case "font":
                        var fs = child.GetAttributeValue("size", "");
                        if (int.TryParse(fs, out var n)) s2 = n switch { 1 => 8, 2 => 10, 3 => 12, 4 => 14, 5 => 18, 6 => 24, _ => 36 };
                        break;
                }
                var style = child.GetAttributeValue("style", "");
                var m = Regex.Match(style, @"font-size:\s*([\d.]+)\s*(pt|px)", RegexOptions.IgnoreCase);
                if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
                    s2 = m.Groups[2].Value.Equals("px", StringComparison.OrdinalIgnoreCase) ? v * 0.75 : v;
                if (Regex.IsMatch(style, @"font-weight:\s*(bold|[6-9]00)", RegexOptions.IgnoreCase)) b2 = true;
                if (Regex.IsMatch(style, @"font-style:\s*italic", RegexOptions.IgnoreCase)) i2 = true;
                var block = Blocks.Contains(tag);
                if (block) Flush();
                if (tag == "li") current.Runs.Add(new RichRun("• ", s2, b2, i2));
                Walk(child, s2, b2, i2, pre || tag == "pre");
                if (block) Flush();
            }
        }
        Walk(body, 12, false, false, false);
        Flush();
        while (text.Paragraphs.Count > 0 && text.Paragraphs[^1].Runs.Count == 0) text.Paragraphs.RemoveAt(text.Paragraphs.Count - 1);
        foreach (var p in text.Paragraphs)
            if (p.Runs.Count > 0) p.Runs[^1] = p.Runs[^1] with { Text = p.Runs[^1].Text.TrimEnd() };
        return text;
    }
}

/// HTML, RTF and Word writers for rich text (NSAttributedString's writers on the Mac).
public static class Writers
{
    static string Esc(string s) => WebUtility.HtmlEncode(s);
    static string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public static string Html(RichText text)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><style>body{font-family:'Segoe UI','Microsoft JhengHei',sans-serif;line-height:1.5;color:#111}p{margin:0 0 6px}</style></head><body>\n");
        foreach (var p in text.Paragraphs)
        {
            if (p.Runs.Count == 0) { sb.Append("<p><br></p>\n"); continue; }
            sb.Append("<p>");
            foreach (var r in p.Runs)
            {
                var inner = Esc(r.Text);
                if (r.Bold) inner = $"<b>{inner}</b>";
                if (r.Italic) inner = $"<i>{inner}</i>";
                sb.Append($"<span style=\"font-size:{F(r.Size)}pt\">{inner}</span>");
            }
            sb.Append("</p>\n");
        }
        sb.Append("</body></html>\n");
        return sb.ToString();
    }

    public static string Rtf(RichText text)
    {
        var sb = new StringBuilder();
        sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Segoe UI;}{\f1\fnil\fcharset136 Microsoft JhengHei;}}").Append('\n');
        foreach (var p in text.Paragraphs)
        {
            sb.Append(@"\pard\sa120 ");
            foreach (var r in p.Runs)
            {
                sb.Append('{');
                sb.Append($@"\f1\fs{(int)Math.Round(r.Size * 2)}");
                if (r.Bold) sb.Append(@"\b");
                if (r.Italic) sb.Append(@"\i");
                sb.Append(' ');
                foreach (var ch in r.Text)
                {
                    if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
                    else if (ch == '\t') sb.Append(@"\tab ");
                    else if (ch < 0x80) sb.Append(ch);
                    else sb.Append($@"\u{(short)ch}?");
                }
                sb.Append('}');
            }
            sb.Append(@"\par").Append('\n');
        }
        sb.Append('}');
        return sb.ToString();
    }

    static string X(string s) => System.Security.SecurityElement.Escape(s) ?? "";

    public static void Docx(RichText text, string path)
    {
        var body = new StringBuilder();
        foreach (var p in text.Paragraphs)
        {
            body.Append("<w:p>");
            foreach (var r in p.Runs)
            {
                body.Append("<w:r><w:rPr><w:rFonts w:ascii=\"Segoe UI\" w:hAnsi=\"Segoe UI\" w:eastAsia=\"Microsoft JhengHei\"/>");
                if (r.Bold) body.Append("<w:b/>");
                if (r.Italic) body.Append("<w:i/>");
                var hp = (int)Math.Round(r.Size * 2);
                body.Append($"<w:sz w:val=\"{hp}\"/><w:szCs w:val=\"{hp}\"/></w:rPr>");
                body.Append($"<w:t xml:space=\"preserve\">{X(r.Text)}</w:t></w:r>");
            }
            body.Append("</w:p>");
        }
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            w.Write(content);
        }
        Add("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
        Add("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        Add("word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
            + body + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1120\" w:right=\"1200\" w:bottom=\"1120\" w:left=\"1200\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
    }
}

/// Just enough Markdown for documents: headings, emphasis, code, lists, quotes, links.
public static class Markdown
{
    public static string ToHtml(string source)
    {
        var html = new List<string>();
        var paragraph = new List<string>();
        string? list = null;
        bool inCode = false;
        var code = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count > 0)
            {
                html.Add("<p>" + string.Join("<br>", paragraph.Select(Inline)) + "</p>");
                paragraph.Clear();
            }
        }
        void CloseList()
        {
            if (list != null) { html.Add($"</{list}>"); list = null; }
        }

        foreach (var raw in source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = raw.Trim(' ', '\t');
            if (line.StartsWith("```"))
            {
                if (inCode)
                {
                    html.Add("<pre><code>" + Escape(string.Join("\n", code)) + "</code></pre>");
                    code.Clear();
                }
                else { FlushParagraph(); CloseList(); }
                inCode = !inCode;
                continue;
            }
            if (inCode) { code.Add(raw); continue; }
            if (line.Length == 0) { FlushParagraph(); CloseList(); continue; }

            if (HeadingLevel(line) is int level)
            {
                FlushParagraph(); CloseList();
                var t = line.TrimStart('#').Trim(' ', '\t');
                html.Add($"<h{level}>{Inline(t)}</h{level}>");
            }
            else if (line is "---" or "***" or "___")
            {
                FlushParagraph(); CloseList();
                html.Add("<hr>");
            }
            else if (line.StartsWith('>'))
            {
                FlushParagraph(); CloseList();
                html.Add($"<blockquote>{Inline(line[1..].Trim(' ', '\t'))}</blockquote>");
            }
            else if (Bullet(line) is string item)
            {
                FlushParagraph();
                if (list != "ul") { CloseList(); html.Add("<ul>"); list = "ul"; }
                html.Add($"<li>{Inline(item)}</li>");
            }
            else if (Numbered(line) is string num)
            {
                FlushParagraph();
                if (list != "ol") { CloseList(); html.Add("<ol>"); list = "ol"; }
                html.Add($"<li>{Inline(num)}</li>");
            }
            else
            {
                CloseList();
                paragraph.Add(line);
            }
        }
        if (inCode) html.Add("<pre><code>" + Escape(string.Join("\n", code)) + "</code></pre>");
        FlushParagraph(); CloseList();
        const string style = "body{font-family:'Segoe UI','Microsoft JhengHei',sans-serif;font-size:14px;line-height:1.6;color:#111}h1,h2,h3{margin:18px 0 8px}p{margin:0 0 10px}ul,ol{margin:0 0 14px}code,pre{font-family:Consolas,monospace;font-size:12px}blockquote{color:#555}";
        return $"<html><head><meta charset=\"utf-8\"><style>{style}</style></head><body>{string.Join("\n", html)}</body></html>";
    }

    public static string Plain(string source) => string.Join("\n", source.Replace("\r\n", "\n").Split('\n').Select(raw =>
    {
        var line = raw;
        if (HeadingLevel(line.Trim(' ', '\t')) != null) line = line.Trim(' ', '\t').TrimStart('#').Trim(' ', '\t');
        foreach (var token in new[] { "**", "__", "`" }) line = line.Replace(token, "");
        return line;
    }));

    static int? HeadingLevel(string line)
    {
        int hashes = line.TakeWhile(c => c == '#').Count();
        if (hashes < 1 || hashes > 6 || line.Length <= hashes || line[hashes] != ' ') return null;
        return hashes;
    }

    static string? Bullet(string line)
    {
        foreach (var marker in new[] { "- ", "* ", "+ ", "• " })
            if (line.StartsWith(marker)) return line[marker.Length..];
        return null;
    }

    static string? Numbered(string line)
    {
        int digits = line.TakeWhile(char.IsDigit).Count();
        if (digits == 0) return null;
        var rest = line[digits..];
        if (!(rest.StartsWith(". ") || rest.StartsWith(") "))) return null;
        return rest[2..];
    }

    static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    static string Inline(string text)
    {
        var s = Escape(text);
        (string, string)[] rules =
        {
            (@"!\[([^\]]*)\]\(([^)]+)\)", "$1"),
            (@"\[([^\]]+)\]\(([^)]+)\)", "<a href=\"$2\">$1</a>"),
            (@"`([^`]+)`", "<code>$1</code>"),
            (@"\*\*([^*]+)\*\*", "<b>$1</b>"),
            (@"__([^_]+)__", "<b>$1</b>"),
            (@"(?<![*\w])\*([^*]+)\*(?!\*)", "<i>$1</i>"),
        };
        foreach (var (pattern, template) in rules) s = Regex.Replace(s, pattern, template);
        return s;
    }

    /// Rich text to Markdown, inferring headings from font size and weight.
    public static string From(RichText text)
    {
        var sizes = new Dictionary<double, int>();
        foreach (var r in text.Paragraphs.SelectMany(p => p.Runs))
        {
            var k = Math.Round(r.Size);
            sizes[k] = sizes.GetValueOrDefault(k) + r.Text.Length;
        }
        var body = sizes.Count > 0 ? sizes.MaxBy(kv => kv.Value).Key : 12;

        var lines = new List<string>();
        foreach (var paragraph in text.Paragraphs)
        {
            var plain = paragraph.Plain.Trim(' ');
            if (plain.Length == 0)
            {
                if (lines.Count == 0 || lines[^1] != "") lines.Add("");
                continue;
            }
            double largest = 0;
            bool allBold = true;
            foreach (var r in paragraph.Runs)
            {
                if (r.Text.Trim(' ').Length == 0) continue;
                largest = Math.Max(largest, r.Size);
                if (!r.Bold) allBold = false;
            }
            string line;
            if (largest >= body * 1.55) line = "# " + plain;
            else if (largest >= body * 1.28) line = "## " + plain;
            else if (largest >= body * 1.1 || (allBold && plain.Length <= 40)) line = "### " + plain;
            else
            {
                var md = Emphasised(paragraph).Trim(' ');
                if (md.Length > 0 && "•◦▪●·–".Contains(md[0])) md = "- " + md[1..].Trim(' ');
                line = md;
            }
            if (line.StartsWith('#') && lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
            lines.Add(line);
            if (line.StartsWith('#')) lines.Add("");
        }
        while (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines) + "\n";
    }

    static string Emphasised(RichParagraph paragraph)
    {
        var sb = new StringBuilder();
        foreach (var r in paragraph.Runs)
        {
            var trimmed = r.Text.Trim(' ');
            if (r.Bold && trimmed.Length > 0)
            {
                var lead = r.Text.Length - r.Text.TrimStart(' ').Length;
                var tail = r.Text.Length - r.Text.TrimEnd(' ').Length;
                sb.Append(new string(' ', lead)).Append("**").Append(trimmed).Append("**").Append(new string(' ', tail));
            }
            else sb.Append(r.Text);
        }
        return sb.ToString();
    }
}
