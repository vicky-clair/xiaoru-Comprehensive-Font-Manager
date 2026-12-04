using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;

namespace ZhiTi.Application.Services;

/// <summary>
/// 纯本地离线文档缺字检测器：
/// 零外部依赖解析 Office（.docx/.pptx/.xlsx）、PDF（/BaseFont 含子集前缀）、SVG/HTML/CSS 引用的字体名称，
/// 并与本地索引库匹配出“已就绪 / 库中可一键激活 / 本机缺失”状态。
/// </summary>
public sealed partial class DocumentFontAnalyzer(IFontRepository repository) : IDocumentFontAnalyzer
{
    private static readonly HashSet<string> GenericCssFamilies = new(StringComparer.OrdinalIgnoreCase)
    {
        "serif", "sans-serif", "monospace", "cursive", "fantasy", "system-ui",
        "ui-serif", "ui-sans-serif", "ui-monospace", "ui-rounded", "emoji", "math",
        "fangsong", "inherit", "initial", "unset", "revert", "-apple-system", "blinkmacsystemfont",
    };

    [GeneratedRegex(@"/BaseFont\s*/([^\s/\[\]<>()]+)", RegexOptions.CultureInvariant)]
    private static partial Regex PdfBaseFontRegex();

    [GeneratedRegex(@"font-family\s*:\s*([^;}\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CssFontFamilyRegex();

    [GeneratedRegex(@"font-family\s*=\s*(?:""([^""]+)""|'([^']+)')", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex XmlFontFamilyAttrRegex();

    /// <summary>分析本地文档引用的全部字体并与全库索引比对，返回「已就绪 / 库中可一键激活 / 本机缺失」清单。</summary>
    public async Task<DocumentFontCheckResult> AnalyzeDocumentAsync(string documentPath, CancellationToken ct = default)
    {
        if (!File.Exists(documentPath))
            throw new FileNotFoundException("待检测文档不存在。", documentPath);

        string ext = Path.GetExtension(documentPath).ToLowerInvariant();
        var discovered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        switch (ext)
        {
            case ".docx" or ".pptx" or ".xlsx":
                ExtractFromOoxml(documentPath, discovered);
                break;
            case ".pdf":
                await ExtractFromPdfAsync(documentPath, discovered, ct);
                break;
            case ".svg" or ".html" or ".htm" or ".css":
                await ExtractFromWebTextAsync(documentPath, discovered, ct);
                break;
            default:
                // Fallback: try CSS/text scan
                await ExtractFromWebTextAsync(documentPath, discovered, ct);
                break;
        }

        // Load local library index across all pages to match discovered fonts accurately
        var allFaces = new List<FontFaceRecord>();
        int skip = 0;
        const int pageSize = 2000;
        while (true)
        {
            var page = await repository.QueryFacesAsync(new FontQueryFilter { Skip = skip, Take = pageSize }, ct);
            allFaces.AddRange(page.Items);
            skip += page.Items.Count;
            if (page.Items.Count < pageSize || allFaces.Count >= page.TotalCount) break;
        }
        var index = BuildLookupIndex(allFaces);

        var usages = new List<DocumentFontUsage>(discovered.Count);
        foreach (var (fontName, srcDetail) in discovered.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            FontFaceRecord? match = MatchFont(fontName, index, allFaces);
            DocumentFontStatus status = match switch
            {
                null => DocumentFontStatus.Missing,
                { ActivationState: ActivationState.InstalledMachine or ActivationState.InstalledUser or ActivationState.SessionActivated }
                    => DocumentFontStatus.Ready,
                _ => DocumentFontStatus.ActivatableFromLibrary,
            };

            usages.Add(new DocumentFontUsage(fontName, status, match, srcDetail));
        }

        return new DocumentFontCheckResult(
            documentPath,
            ext.TrimStart('.').ToUpperInvariant(),
            usages.OrderByDescending(u => u.Status).ThenBy(u => u.ReferencedName, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static void ExtractFromOoxml(string path, Dictionary<string, string> discovered)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName.ToLowerInvariant();
            if (!name.EndsWith(".xml", StringComparison.Ordinal)) continue;
            bool relevant = name.Contains("fonttable") || name.Contains("styles") || name.Contains("document.xml")
                            || name.Contains("slide") || name.Contains("theme");
            if (!relevant) continue;

            try
            {
                using var stream = entry.Open();
                var doc = XDocument.Load(stream);
                foreach (var el in doc.Descendants())
                {
                    string local = el.Name.LocalName;
                    if (local == "font")
                    {
                        AddCandidate(el.Attribute(XName.Get("name", el.Name.NamespaceName))?.Value ?? el.Attribute("name")?.Value, entry.FullName, discovered);
                    }
                    else if (local == "rFonts")
                    {
                        foreach (var attr in el.Attributes())
                        {
                            if (attr.Name.LocalName is "ascii" or "hAnsi" or "eastAsia" or "cs")
                                AddCandidate(attr.Value, entry.FullName, discovered);
                        }
                    }
                    else if (local is "latin" or "ea" or "cs")
                    {
                        AddCandidate(el.Attribute("typeface")?.Value, entry.FullName, discovered);
                    }
                    else if (local == "name" && el.Parent?.Name.LocalName == "font")
                    {
                        AddCandidate(el.Attribute("val")?.Value, entry.FullName, discovered);
                    }
                }
            }
            catch
            {
                // Ignore malformed inner XML parts
            }
        }
    }

    private const long MaxPdfInspectBytes = 64L * 1024 * 1024; // 64 MB 内存保护上限
    private const int MaxDecompressedStreamBytes = 2 * 1024 * 1024; // 单流最大解压 2 MB 防压缩炸弹

    private static async Task ExtractFromPdfAsync(string path, Dictionary<string, string> discovered, CancellationToken ct)
    {
        var fi = new FileInfo(path);
        if (fi.Length > MaxPdfInspectBytes)
            throw new InvalidOperationException($"PDF 文件过大（{fi.Length / 1024.0 / 1024.0:F1} MB），已超出离线扫描 64 MB 安全上限。");

        byte[] bytes = await File.ReadAllBytesAsync(path, ct);
        string latin1 = Encoding.Latin1.GetString(bytes);

        // 1. 扫描明文 PDF 对象中的 /BaseFont
        ExtractBaseFontsFromPdfText(latin1, "PDF /BaseFont", discovered);

        // 2. 扫描 PDF 1.5+ FlateDecode 压缩流（/ObjStm 等）以检出压缩对象内的 /BaseFont
        int pos = 0;
        byte[] startMarker = "stream"u8.ToArray();
        byte[] endMarker = "endstream"u8.ToArray();
        while (pos < bytes.Length)
        {
            int sIdx = bytes.AsSpan(pos).IndexOf(startMarker);
            if (sIdx < 0) break;
            sIdx += pos;
            int dataStart = sIdx + startMarker.Length;
            if (dataStart < bytes.Length && bytes[dataStart] == '\r') dataStart++;
            if (dataStart < bytes.Length && bytes[dataStart] == '\n') dataStart++;

            int eRel = bytes.AsSpan(dataStart).IndexOf(endMarker);
            if (eRel < 0) break;
            int dataEnd = dataStart + eRel;
            pos = dataEnd + endMarker.Length;

            int streamLen = dataEnd - dataStart;
            // ZLib 头部通常以 0x78 (0x01 / 0x5E / 0x9C / 0xDA) 开头
            if (streamLen > 8 && bytes[dataStart] == 0x78)
            {
                if (TryDecompressZlib(bytes, dataStart, streamLen, out string? inflated) &&
                    inflated is not null &&
                    inflated.Contains("/BaseFont", StringComparison.Ordinal))
                {
                    ExtractBaseFontsFromPdfText(inflated, "PDF /ObjStm (/BaseFont)", discovered);
                }
            }
        }
    }

    private static void ExtractBaseFontsFromPdfText(string text, string source, Dictionary<string, string> discovered)
    {
        foreach (Match m in PdfBaseFontRegex().Matches(text))
        {
            string raw = DecodePdfName(m.Groups[1].Value);
            // Strip 6-char uppercase subset tag like "ABCDEF+SimHei"
            int plus = raw.IndexOf('+');
            if (plus == 6 && raw[..6].All(c => c is >= 'A' and <= 'Z'))
            {
                raw = raw[(plus + 1)..];
            }
            AddCandidate(raw, source, discovered);
        }
    }

    private static bool TryDecompressZlib(byte[] source, int offset, int count, out string? text)
    {
        text = null;
        try
        {
            using var input = new MemoryStream(source, offset, count, writable: false);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[8192];
            int total = 0;
            int read;
            while ((read = zlib.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxDecompressedStreamBytes) return false;
                output.Write(buffer, 0, read);
            }
            text = Encoding.Latin1.GetString(output.GetBuffer(), 0, (int)output.Length);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task ExtractFromWebTextAsync(string path, Dictionary<string, string> discovered, CancellationToken ct)
    {
        string text = await File.ReadAllTextAsync(path, ct);
        foreach (Match m in CssFontFamilyRegex().Matches(text))
        {
            ParseFontFamilyList(m.Groups[1].Value, "CSS font-family", discovered);
        }
        foreach (Match m in XmlFontFamilyAttrRegex().Matches(text))
        {
            string val = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            ParseFontFamilyList(val, "SVG/HTML font-family", discovered);
        }
    }

    private static void ParseFontFamilyList(string list, string source, Dictionary<string, string> discovered)
    {
        foreach (string part in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string cleaned = part.Trim('"', '\'', ' ');
            if (!GenericCssFamilies.Contains(cleaned))
            {
                AddCandidate(cleaned, source, discovered);
            }
        }
    }

    private static void AddCandidate(string? rawName, string source, Dictionary<string, string> discovered)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return;
        string name = rawName.Trim();
        // Skip OOXML theme placeholders (+mj-lt, +mn-ea, etc.)
        if (name.StartsWith('+') || name.Length < 2) return;
        discovered.TryAdd(name, source);
    }

    private static string DecodePdfName(string raw)
    {
        if (!raw.Contains('#')) return raw;
        var bytes = new List<byte>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '#' && i + 2 < raw.Length &&
                byte.TryParse(raw.AsSpan(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
            {
                bytes.Add(b);
                i += 2;
            }
            else
            {
                bytes.Add((byte)raw[i]);
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static Dictionary<string, FontFaceRecord> BuildLookupIndex(IReadOnlyList<FontFaceRecord> faces)
    {
        var map = new Dictionary<string, FontFaceRecord>(StringComparer.OrdinalIgnoreCase);
        // Prioritize already-installed/activated faces first
        foreach (var f in faces.OrderByDescending(x => x.ActivationState))
        {
            RegisterKey(map, f.DisplayFamily, f);
            RegisterKey(map, f.FamilyName, f);
            RegisterKey(map, f.EnglishFamilyName, f);
            RegisterKey(map, f.FullName, f);
            RegisterKey(map, f.PostScriptName, f);
            int dash = f.PostScriptName.IndexOf('-');
            if (dash > 2) RegisterKey(map, f.PostScriptName[..dash], f);
        }
        return map;
    }

    private static void RegisterKey(Dictionary<string, FontFaceRecord> map, string key, FontFaceRecord f)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        map.TryAdd(key.Trim(), f);
        string compact = NormalizeKey(key);
        if (compact.Length >= 2) map.TryAdd(compact, f);
    }

    private static FontFaceRecord? MatchFont(string query, Dictionary<string, FontFaceRecord> index, IReadOnlyList<FontFaceRecord> all)
    {
        if (index.TryGetValue(query, out var exact)) return exact;
        string norm = NormalizeKey(query);
        if (index.TryGetValue(norm, out var normMatch)) return normMatch;

        // Handle PostScript style suffixes like "MicrosoftYaHei-Bold" -> "MicrosoftYaHei"
        int dash = query.IndexOf('-');
        if (dash > 2)
        {
            string prefix = query[..dash];
            if (index.TryGetValue(prefix, out var pMatch)) return pMatch;
            if (index.TryGetValue(NormalizeKey(prefix), out var pNorm)) return pNorm;
        }

        // Last resort: prefix containment on normalized family
        return all.FirstOrDefault(f =>
            NormalizeKey(f.PostScriptName).Equals(norm, StringComparison.OrdinalIgnoreCase) ||
            NormalizeKey(f.DisplayFamily).Equals(norm, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeKey(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (char.IsLetterOrDigit(c) || c > 0x7F) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
