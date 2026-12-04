using System.Net;
using System.Text;
using ZhiTi.Core.Interfaces;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;

namespace ZhiTi.Application.Services;

/// <summary>
/// 字体样张与企业合规报表导出服务（借鉴 Printer's Apprentice）：
/// 生成可打印/另存 PDF 的 HTML5 样张（目录、瀑布图、字符映射表、详情单页）及带 UTF-8 BOM 的 Excel 兼容 CSV 报表。
/// </summary>
public sealed class SpecimenExportService(IAuditLog auditLog) : ISpecimenExportService
{
    private static readonly int[] WaterfallSizes = [10, 12, 14, 18, 24, 30, 36, 48, 60];

    /// <summary>生成可直接在浏览器中打印或另存为 PDF 的独立 HTML5 字体样张（支持目录、瀑布图、字符表、详情单页）。</summary>
    public string GenerateHtmlSpecimen(IReadOnlyList<FontFaceRecord> faces, SpecimenKind kind, string sampleText, double fontSize = 36)
    {
        var sb = new StringBuilder(8192);
        string safeSample = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(sampleText)
            ? "永和九年，岁在癸丑，暮春之初。The quick brown fox jumps over the lazy dog. 0123456789"
            : sampleText);

        sb.AppendLine("<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>Xiaoru Comprehensive Font Manager 字体样张 - {kind}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("""
            @page { size: A4; margin: 14mm; }
            body { font-family: 'Segoe UI', 'Microsoft YaHei UI', sans-serif; color: #1b1b1b; background: #fff; margin: 24px; line-height: 1.45; }
            header { border-bottom: 2px solid #0067c0; padding-bottom: 10px; margin-bottom: 20px; display: flex; justify-content: space-between; align-items: baseline; }
            header h1 { margin: 0; font-size: 20px; color: #0067c0; }
            header .meta { font-size: 12px; color: #555; }
            .card { border: 1px solid #e0e0e0; border-radius: 8px; padding: 14px 18px; margin-bottom: 14px; page-break-inside: avoid; }
            .card-head { display: flex; justify-content: space-between; font-size: 12px; color: #555; border-bottom: 1px dashed #e5e5e5; padding-bottom: 6px; margin-bottom: 10px; }
            .card-head strong { font-size: 14px; color: #111; }
            .sample { word-break: break-word; }
            .wf-row { display: flex; gap: 12px; align-items: baseline; margin: 4px 0; }
            .wf-size { width: 42px; flex-shrink: 0; font-size: 11px; color: #666; text-align: right; }
            .glyph-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(56px, 1fr)); gap: 6px; margin-top: 10px; }
            .glyph-cell { border: 1px solid #e5e5e5; border-radius: 4px; text-align: center; padding: 6px 2px; }
            .glyph-char { font-size: 26px; line-height: 1.3; }
            .glyph-code { font-size: 9px; color: #777; font-family: Consolas, monospace; }
            table.info { width: 100%; border-collapse: collapse; font-size: 12px; margin-top: 8px; }
            table.info th, table.info td { border: 1px solid #e0e0e0; padding: 5px 8px; text-align: left; }
            table.info th { background: #f6f8fa; width: 140px; }
            @media print { .no-print { display: none; } body { margin: 0; } }
            """);

        // Emit @font-face declarations referencing local file URIs so uninstalled fonts also print accurately
        for (int i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            if (!string.IsNullOrEmpty(f.FilePath) && File.Exists(f.FilePath))
            {
                string fileUri = new Uri(f.FilePath).AbsoluteUri;
                sb.AppendLine($"@font-face {{ font-family: 'ZhiTiSpecimen_{i}'; src: url('{fileUri}'); }}");
            }
        }
        sb.AppendLine("</style></head><body>");
        sb.AppendLine($"<header><h1>Xiaoru Comprehensive Font Manager · 字体样张 ({kind})</h1><div class=\"meta\">生成时间: {DateTime.Now:yyyy-MM-dd HH:mm} · 共 {faces.Count} 款字体 <button class=\"no-print\" onclick=\"window.print()\">打印 / 另存为 PDF</button></div></header>");

        for (int i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            string cssFont = $"'ZhiTiSpecimen_{i}', '{WebUtility.HtmlEncode(f.DisplayFamily)}', sans-serif";
            string title = WebUtility.HtmlEncode(f.DisplayName);
            string meta = WebUtility.HtmlEncode($"{f.Format} · 字重 {f.Weight} · {f.GlyphCount:N0} 字形 · {f.VendorName}");

            sb.AppendLine("<div class=\"card\">");
            sb.AppendLine($"<div class=\"card-head\"><strong>{title}</strong><span>{meta}</span></div>");

            switch (kind)
            {
                case SpecimenKind.Catalog:
                    sb.AppendLine($"<div class=\"sample\" style=\"font-family:{cssFont}; font-size:{fontSize:F0}px;\">{safeSample}</div>");
                    break;

                case SpecimenKind.Waterfall:
                    foreach (int sz in WaterfallSizes)
                    {
                        sb.AppendLine($"<div class=\"wf-row\"><span class=\"wf-size\">{sz}pt</span><span class=\"sample\" style=\"font-family:{cssFont}; font-size:{sz}px;\">{safeSample}</span></div>");
                    }
                    break;

                case SpecimenKind.CharacterMap:
                    sb.AppendLine("<div class=\"glyph-grid\">");
                    for (int cp = 0x21; cp <= 0x7E; cp++)
                    {
                        string ch = WebUtility.HtmlEncode(char.ConvertFromUtf32(cp));
                        sb.AppendLine($"<div class=\"glyph-cell\"><div class=\"glyph-char\" style=\"font-family:{cssFont};\">{ch}</div><div class=\"glyph-code\">U+{cp:X4}</div></div>");
                    }
                    sb.AppendLine("</div>");
                    break;

                case SpecimenKind.DetailSheet:
                    sb.AppendLine($"<div class=\"sample\" style=\"font-family:{cssFont}; font-size:42px; margin-bottom:12px;\">{safeSample}</div>");
                    sb.AppendLine("<table class=\"info\">");
                    AppendRow(sb, "家族 / 子族", $"{f.DisplayFamily} / {f.DisplaySubfamily}");
                    AppendRow(sb, "PostScript 名称", f.PostScriptName);
                    AppendRow(sb, "版本", f.Version);
                    AppendRow(sb, "厂商 / 设计师", $"{f.VendorName} ({f.VendorId}) · {f.Designer}");
                    AppendRow(sb, "版权信息", f.Copyright);
                    AppendRow(sb, "嵌入权限 (fsType)", ComplianceAnalyzer.DescribeFsType(f.FsType));
                    AppendRow(sb, "合规风险", f.ComplianceRisk.ToString());
                    AppendRow(sb, "字形与度量", $"{f.GlyphCount:N0} 字形 · UPM {f.UnitsPerEm} · Asc {f.Ascender} / Desc {f.Descender}");
                    AppendRow(sb, "字符集覆盖", $"拉丁 {f.BasicLatinCoverage:F1}% · GB2312核心 {f.Gb2312Coverage:F1}% · CJK全集 {f.CjkCoverage:F1}%");
                    AppendRow(sb, "OpenType 特性", f.OpenTypeFeatures);
                    AppendRow(sb, "文件路径", f.FilePath);
                    sb.AppendLine("</table>");
                    break;
            }

            sb.AppendLine("</div>");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    /// <summary>将 HTML5 字体样张写入磁盘并记录导出审计日志。</summary>
    public async Task ExportHtmlSpecimenAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, SpecimenKind kind, string sampleText, double fontSize = 36, CancellationToken ct = default)
    {
        string html = GenerateHtmlSpecimen(faces, kind, sampleText, fontSize);
        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(outputPath, html, Encoding.UTF8, ct);
        await auditLog.WriteAsync(AuditAction.ExportSpecimen, null, Path.GetFileName(outputPath), new { kind = kind.ToString(), count = faces.Count, outputPath }, ct);
    }

    /// <summary>导出带 UTF-8 BOM 的全字段字体清单 CSV（双击可直接在 Excel 中正确显示中文）。</summary>
    public async Task ExportInventoryCsvAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Family,Subfamily,FullName,PostScriptName,Format,Weight,Italic,Variable,Category,Glyphs,Vendor,VendorId,ComplianceRisk,FsType,Status,ActivationState,GB2312%,FilePath,SHA256");
        foreach (var f in faces)
        {
            sb.AppendLine(string.Join(',',
                Csv(f.DisplayFamily), Csv(f.DisplaySubfamily), Csv(f.FullName), Csv(f.PostScriptName),
                Csv(f.Format.ToString()), f.Weight, f.IsItalic, f.IsVariable,
                Csv(f.Category.ToString()), f.GlyphCount, Csv(f.VendorName), Csv(f.VendorId),
                Csv(f.ComplianceRisk.ToString()), Csv(ComplianceAnalyzer.DescribeFsType(f.FsType)),
                Csv(f.FileStatus.ToString()), Csv(f.ActivationState.ToString()),
                f.Gb2312Coverage.ToString("F1"), Csv(f.FilePath), Csv(f.Sha256)));
        }

        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
    }

    /// <summary>按高风险优先排序导出企业商业字体合规审计报表 CSV。</summary>
    public async Task ExportComplianceReportCsvAsync(string outputPath, IReadOnlyList<FontFaceRecord> faces, IReadOnlyList<LicenseRecord> licenses, CancellationToken ct = default)
    {
        var licMap = licenses.ToDictionary(l => l.Id);
        var sb = new StringBuilder();
        sb.AppendLine("RiskLevel,Vendor,VendorId,Family,FullName,ActivationState,FsTypeDescription,RegisteredLicenseNo,LicenseExpires,Copyright,FilePath");
        foreach (var f in faces.OrderByDescending(x => x.ComplianceRisk == ComplianceRisk.High).ThenBy(x => x.VendorName))
        {
            LicenseRecord? lic = f.LicenseId is { } id && licMap.TryGetValue(id, out var l) ? l : null;
            sb.AppendLine(string.Join(',',
                Csv(f.ComplianceRisk.ToString()), Csv(f.VendorName), Csv(f.VendorId),
                Csv(f.DisplayFamily), Csv(f.FullName), Csv(f.ActivationState.ToString()),
                Csv(ComplianceAnalyzer.DescribeFsType(f.FsType)),
                Csv(lic?.LicenseNumber ?? "未登记"),
                Csv(lic?.ExpiresOn?.ToString("yyyy-MM-dd") ?? "-"),
                Csv(f.Copyright), Csv(f.FilePath)));
        }

        string? dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
        await auditLog.WriteAsync(AuditAction.ExportSpecimen, null, Path.GetFileName(outputPath), new { type = "ComplianceReport", count = faces.Count }, ct);
    }

    private static void AppendRow(StringBuilder sb, string label, string value) =>
        sb.AppendLine($"<tr><th>{WebUtility.HtmlEncode(label)}</th><td>{WebUtility.HtmlEncode(value)}</td></tr>");

    private static string Csv(string? v) =>
        string.IsNullOrEmpty(v) ? "\"\"" : "\"" + v.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
}
