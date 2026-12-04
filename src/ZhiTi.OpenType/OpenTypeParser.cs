using System.Security.Cryptography;
using System.Text.Json;
using ZhiTi.Core.Models;
using ZhiTi.OpenType.Tables;

namespace ZhiTi.OpenType;

public sealed record ParsedFontFace(
    FontFaceRecord Record,
    IReadOnlyList<NameEntry> AllNames,
    IReadOnlyList<VariableAxisInfo> VariableAxes,
    IReadOnlyList<UnicodeRangeInfo> UnicodeRanges,
    FontValidationResult Validation);

public sealed record ParsedFontFile(
    string FilePath,
    string Sha256,
    long FileSize,
    DateTimeOffset LastWriteTimeUtc,
    FontFormat Format,
    FontFileStatus Status,
    string? ValidationMessage,
    IReadOnlyList<ParsedFontFace> Faces);

/// <summary>
/// OpenType / TrueType / TTC / WOFF 高层解析门面：
/// 计算 SHA-256、校验表结构、提取多语言 name / OS2 / head / hhea / fvar / GSUB / GPOS / cmap，并执行自动分类与商业版权合规分析。
/// </summary>
public static class OpenTypeParser
{
    public const long MaxSafeFontBytes = 256L * 1024 * 1024; // 256 MB safety guard

    public static ParsedFontFile ParseFile(string path, ushort preferredLang = NameTableParser.LangZhCn)
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new FileNotFoundException("Font file not found.", path);
        if (fi.Length > MaxSafeFontBytes)
            throw new InvalidFontException($"字体文件大小 ({fi.Length:N0} 字节) 超出安全解析上限。");

        byte[] bytes = File.ReadAllBytes(path);
        return ParseBytes(bytes, path, fi.LastWriteTimeUtc, preferredLang);
    }

    public static ParsedFontFile ParseBytes(
        ReadOnlySpan<byte> rawBytes,
        string filePath,
        DateTimeOffset? lastWriteUtc = null,
        ushort preferredLang = NameTableParser.LangZhCn)
    {
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(rawBytes));
        DateTimeOffset mtime = lastWriteUtc ?? DateTimeOffset.UtcNow;
        FontFormat format = SfntReader.DetectFormat(rawBytes);

        if (format == FontFormat.Woff2)
        {
            // WOFF2 recognized as read-only webfont container
            string fallbackFamily = Path.GetFileNameWithoutExtension(filePath);
            var woff2Face = new FontFaceRecord
            {
                FilePath = filePath,
                Sha256 = sha256,
                FileSize = rawBytes.Length,
                Format = FontFormat.Woff2,
                FileStatus = FontFileStatus.Valid,
                FamilyName = fallbackFamily,
                EnglishFamilyName = fallbackFamily,
                FullName = fallbackFamily,
                SubfamilyName = "Regular",
                Category = FontCategory.Uncategorized,
                ComplianceRisk = ComplianceRisk.Unknown,
                IndexedAt = DateTimeOffset.UtcNow,
            };
            var val = new FontValidationResult(true, FontFileStatus.Valid, [new("Info", "WOFF2_READONLY", "WOFF2 网页字体（只读容器识别）")]);
            return new ParsedFontFile(filePath, sha256, rawBytes.Length, mtime, FontFormat.Woff2, FontFileStatus.Valid, null,
                [new ParsedFontFace(woff2Face, [], [], [], val)]);
        }

        if (format == FontFormat.Unknown)
        {
            return CreateCorruptedResult(filePath, sha256, rawBytes.Length, mtime, format, "无法识别的字体文件头签名");
        }

        try
        {
            ReadOnlySpan<byte> sfntBytes = rawBytes;
            byte[]? unwrapped = null;
            if (format == FontFormat.Woff)
            {
                unwrapped = SfntReader.UnwrapWoff1ToSfnt(rawBytes);
                sfntBytes = unwrapped;
            }

            bool isCollection = sfntBytes.IsTrueTypeCollection;
            var faceOffsets = SfntReader.ReadCollectionOffsets(sfntBytes);
            var parsedFaces = new List<ParsedFontFace>(faceOffsets.Count);
            var worstStatus = FontFileStatus.Valid;
            var messages = new List<string>();

            for (int idx = 0; idx < faceOffsets.Count; idx++)
            {
                var dir = SfntReader.ReadTableDirectory(sfntBytes, faceOffsets[idx]);
                var validation = FontValidator.ValidateSfnt(sfntBytes, dir, isCollection);
                if (validation.Status > worstStatus) worstStatus = validation.Status;
                foreach (var issue in validation.Issues)
                {
                    if (messages.Count < 5) messages.Add($"[Face {idx}] {issue.Message}");
                }

                var parsedFace = ParseSingleFace(sfntBytes, dir, idx, filePath, sha256, rawBytes.Length, format, validation, preferredLang);
                parsedFaces.Add(parsedFace);
            }

            // TTC/OTC 集合在 Windows 注册表中统一使用 "Face1 & Face2 (TrueType/OpenType)" 格式
            if (isCollection && parsedFaces.Count > 1)
            {
                string regSuffix = format == FontFormat.OpenTypeCollection ? "(OpenType)" : "(TrueType)";
                var distinctNames = parsedFaces
                    .Select(f => f.Record.FullName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (distinctNames.Count > 1)
                {
                    string combinedReg = $"{string.Join(" & ", distinctNames)} {regSuffix}";
                    for (int i = 0; i < parsedFaces.Count; i++)
                    {
                        var pf = parsedFaces[i];
                        parsedFaces[i] = pf with { Record = pf.Record with { RegistryValueName = combinedReg } };
                    }
                }
            }

            string? summaryMsg = messages.Count > 0 ? string.Join("; ", messages) : null;
            return new ParsedFontFile(filePath, sha256, rawBytes.Length, mtime, format, worstStatus, summaryMsg, parsedFaces);
        }
        catch (Exception ex) when (ex is InvalidFontException or ArgumentOutOfRangeException or OverflowException)
        {
            return CreateCorruptedResult(filePath, sha256, rawBytes.Length, mtime, format, ex.Message);
        }
    }

    private static ParsedFontFace ParseSingleFace(
        ReadOnlySpan<byte> sfnt,
        SfntFaceDirectory dir,
        int faceIndex,
        string filePath,
        string sha256,
        long originalFileSize,
        FontFormat format,
        FontValidationResult validation,
        ushort preferredLang)
    {
        List<NameEntry> names = dir.Tables.TryGetValue("name", out var nameRec)
            ? NameTableParser.Read(SfntReader.SliceTable(sfnt, nameRec))
            : [];

        HeadTableInfo? head = dir.Tables.TryGetValue("head", out var headRec)
            ? CoreTablesParser.ReadHead(SfntReader.SliceTable(sfnt, headRec))
            : null;

        HheaTableInfo? hhea = dir.Tables.TryGetValue("hhea", out var hheaRec)
            ? CoreTablesParser.ReadHhea(SfntReader.SliceTable(sfnt, hheaRec))
            : null;

        int glyphCount = dir.Tables.TryGetValue("maxp", out var maxpRec)
            ? CoreTablesParser.ReadMaxpGlyphCount(SfntReader.SliceTable(sfnt, maxpRec))
            : 0;

        Os2TableInfo? os2 = dir.Tables.TryGetValue("OS/2", out var os2Rec)
            ? CoreTablesParser.ReadOs2(SfntReader.SliceTable(sfnt, os2Rec))
            : null;

        PostTableInfo? post = dir.Tables.TryGetValue("post", out var postRec)
            ? CoreTablesParser.ReadPost(SfntReader.SliceTable(sfnt, postRec))
            : null;

        List<VariableAxisInfo> axes = dir.Tables.TryGetValue("fvar", out var fvarRec)
            ? CoreTablesParser.ReadFvar(SfntReader.SliceTable(sfnt, fvarRec), names)
            : [];

        var featureTags = new HashSet<string>(StringComparer.Ordinal);
        if (dir.Tables.TryGetValue("GSUB", out var gsubRec))
        {
            var (_, f) = CoreTablesParser.ReadLayoutTags(SfntReader.SliceTable(sfnt, gsubRec));
            featureTags.UnionWith(f);
        }
        if (dir.Tables.TryGetValue("GPOS", out var gposRec))
        {
            var (_, f) = CoreTablesParser.ReadLayoutTags(SfntReader.SliceTable(sfnt, gposRec));
            featureTags.UnionWith(f);
        }

        List<UnicodeRangeInfo> ranges = dir.Tables.TryGetValue("cmap", out var cmapRec)
            ? CmapParser.ReadUnicodeRanges(SfntReader.SliceTable(sfnt, cmapRec))
            : [];
        var coverage = CmapParser.Summarize(ranges);

        string fallbackName = Path.GetFileNameWithoutExtension(filePath);
        string family = names.Best(NameId.Family, preferredLang) ?? fallbackName;
        string englishFamily = names.Best(NameId.TypographicFamily, NameTableParser.LangEnUs)
                               ?? names.Best(NameId.Family, NameTableParser.LangEnUs)
                               ?? family;
        string subfamily = names.Best(NameId.Subfamily, preferredLang) ?? "Regular";
        string? typoFamily = names.Best(NameId.TypographicFamily, preferredLang);
        string? typoSubfamily = names.Best(NameId.TypographicSubfamily, preferredLang);
        string fullName = names.Best(NameId.FullName, preferredLang) ?? $"{family} {subfamily}".Trim();
        string postScript = names.Best(NameId.PostScriptName, NameTableParser.LangEnUs) ?? "";
        string version = names.Best(NameId.Version, NameTableParser.LangEnUs) ?? "";
        string manufacturer = names.Best(NameId.Manufacturer, preferredLang) ?? "";
        string designer = names.Best(NameId.Designer, preferredLang) ?? "";
        string copyright = names.Best(NameId.Copyright, preferredLang) ?? "";
        string licenseText = names.Best(NameId.License, preferredLang) ?? "";
        string licenseUrl = names.Best(NameId.LicenseUrl, NameTableParser.LangEnUs) ?? "";
        string sampleText = names.Best(NameId.SampleText, preferredLang) ?? "";

        bool isItalic = (os2 is not null && (os2.FsSelection & 0x0001) != 0)
                        || (head is not null && (head.MacStyle & 0x0002) != 0)
                        || subfamily.Contains("Italic", StringComparison.OrdinalIgnoreCase)
                        || subfamily.Contains("Oblique", StringComparison.OrdinalIgnoreCase);

        bool isMonospace = (post?.IsFixedPitch ?? false)
                           || (os2 is not null && os2.Panose.Length == 10 && os2.Panose[3] == 9);

        bool isColor = CoreTablesParser.IsColorFont(dir.Tables);
        ushort fsType = os2?.FsType ?? 0;
        string vendorId = os2?.VendorId ?? "";
        string panose = os2 is not null ? string.Join('-', os2.Panose) : "";

        var category = FontClassifier.Classify(typoFamily ?? family, fullName, os2, isMonospace, coverage.CjkCoverage);
        var (vendorName, risk) = ComplianceAnalyzer.Analyze(vendorId, manufacturer, copyright, licenseText, typoFamily ?? family, fsType, filePath);

        string regSuffix = format is FontFormat.OpenTypeCff or FontFormat.OpenTypeCollection ? "(OpenType)" : "(TrueType)";
        string registryName = $"{fullName} {regSuffix}";

        var record = new FontFaceRecord
        {
            FaceIndex = faceIndex,
            FilePath = filePath,
            Sha256 = sha256,
            FileSize = originalFileSize,
            Format = format,
            FileStatus = validation.Status,
            ValidationMessage = validation.Issues.Count > 0 ? string.Join("; ", validation.Issues.Select(i => i.Message)) : null,
            FamilyName = family,
            EnglishFamilyName = englishFamily,
            SubfamilyName = subfamily,
            TypographicFamily = typoFamily,
            TypographicSubfamily = typoSubfamily,
            FullName = fullName,
            PostScriptName = postScript,
            Version = version,
            Weight = os2 is { WeightClass: > 0 } ? os2.WeightClass : 400,
            Width = os2 is { WidthClass: > 0 } ? os2.WidthClass : 5,
            IsItalic = isItalic,
            IsMonospace = isMonospace,
            IsVariable = axes.Count > 0,
            IsColor = isColor,
            Panose = panose,
            FsType = fsType,
            VendorId = vendorId,
            VendorName = vendorName,
            Designer = designer,
            Copyright = copyright,
            LicenseText = licenseText,
            LicenseUrl = licenseUrl,
            SampleText = sampleText,
            GlyphCount = glyphCount,
            UnitsPerEm = head?.UnitsPerEm ?? 1000,
            Ascender = hhea?.Ascender ?? 800,
            Descender = hhea?.Descender ?? -200,
            Category = category,
            Scripts = string.Join(',', coverage.DetectedScripts),
            OpenTypeFeatures = string.Join(',', featureTags.Order(StringComparer.Ordinal)),
            VariableAxesJson = axes.Count > 0 ? JsonSerializer.Serialize(axes) : "",
            Gb2312Coverage = coverage.Gb2312Coverage,
            CjkCoverage = coverage.CjkCoverage,
            BasicLatinCoverage = coverage.BasicLatinCoverage,
            ComplianceRisk = risk,
            RegistryValueName = registryName,
            IndexedAt = DateTimeOffset.UtcNow,
        };

        return new ParsedFontFace(record, names, axes, ranges, validation);
    }

    private static ParsedFontFile CreateCorruptedResult(
        string filePath, string sha256, long size, DateTimeOffset mtime, FontFormat format, string error)
    {
        var fallbackName = Path.GetFileNameWithoutExtension(filePath);
        var record = new FontFaceRecord
        {
            FilePath = filePath,
            Sha256 = sha256,
            FileSize = size,
            Format = format,
            FileStatus = FontFileStatus.Corrupted,
            ValidationMessage = error,
            FamilyName = fallbackName,
            EnglishFamilyName = fallbackName,
            FullName = fallbackName,
            Category = FontCategory.Uncategorized,
            ComplianceRisk = ComplianceRisk.Unknown,
            IndexedAt = DateTimeOffset.UtcNow,
        };
        var val = new FontValidationResult(false, FontFileStatus.Corrupted, [new("Error", "PARSE_ERROR", error)]);
        return new ParsedFontFile(filePath, sha256, size, mtime, format, FontFileStatus.Corrupted, error,
            [new ParsedFontFace(record, [], [], [], val)]);
    }
}
