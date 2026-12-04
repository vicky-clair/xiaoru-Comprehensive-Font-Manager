using ZhiTi.Core.Models;

namespace ZhiTi.OpenType;

/// <summary>
/// 字体结构与完整性校验器（借鉴 Suitcase Fusion）：检查必需表、轮廓表、表区间重叠、逐表校验和与 head.checkSumAdjustment。
/// </summary>
public static class FontValidator
{
    private static readonly string[] RequiredTables = ["cmap", "head", "hhea", "maxp", "name", "OS/2", "post"];

    /// <summary>
    /// Validates OpenType/TrueType sfnt structure, required tables, non-overlapping regions, and checksums.
    /// </summary>
    public static FontValidationResult ValidateSfnt(ReadOnlySpan<byte> fontBytes, SfntFaceDirectory dir, bool isCollection)
    {
        var issues = new List<FontValidationIssue>();

        // 1. Required tables
        foreach (string req in RequiredTables)
        {
            if (!dir.Tables.ContainsKey(req))
            {
                issues.Add(new("Error", "MISSING_TABLE", $"缺少必需的 OpenType 表 '{req}'"));
            }
        }

        bool hasTrueTypeOutlines = dir.Tables.ContainsKey("glyf") && dir.Tables.ContainsKey("loca");
        bool hasCffOutlines = dir.Tables.ContainsKey("CFF ") || dir.Tables.ContainsKey("CFF2");
        bool hasBitmapOutlines = dir.Tables.ContainsKey("CBDT") || dir.Tables.ContainsKey("sbix") || dir.Tables.ContainsKey("EBDT");
        if (!hasTrueTypeOutlines && !hasCffOutlines && !hasBitmapOutlines)
        {
            issues.Add(new("Error", "NO_OUTLINES", "字体缺少轮廓表（glyf/loca、CFF/CFF2 或位图表）"));
        }

        // 2. Overlap detection (within a face; TTC intentionally shares tables across faces, not inside one face)
        var sortedByOffset = dir.Tables.Values.OrderBy(t => t.Offset).ToList();
        for (int i = 1; i < sortedByOffset.Count; i++)
        {
            var prev = sortedByOffset[i - 1];
            var cur = sortedByOffset[i];
            if ((ulong)prev.Offset + prev.Length > cur.Offset)
            {
                issues.Add(new("Error", "TABLE_OVERLAP", $"表 '{prev.Tag}' 与 '{cur.Tag}' 的字节区间重叠"));
            }
        }

        // 3. Per-table checksum verification
        int badChecksums = 0;
        foreach (var rec in dir.Tables.Values)
        {
            var slice = SfntReader.SliceTable(fontBytes, rec);
            uint computed = slice.CalcOpenTypeChecksum();
            if (rec.Tag == "head" && slice.Length >= 12)
            {
                // head checksum excludes checkSumAdjustment at offset 8
                computed = unchecked(computed - slice.U32(8));
            }

            if (computed != rec.Checksum)
            {
                badChecksums++;
                if (badChecksums <= 3)
                {
                    issues.Add(new("Warning", "BAD_CHECKSUM", $"表 '{rec.Tag}' 校验和不匹配 (期望 0x{rec.Checksum:X8}, 实际 0x{computed:X8})"));
                }
            }
        }

        // 4. Whole-font head.checkSumAdjustment verification (single-face sfnt only)
        if (!isCollection && dir.Tables.TryGetValue("head", out var headRec) && headRec.Length >= 12)
        {
            var headSlice = SfntReader.SliceTable(fontBytes, headRec);
            uint storedAdj = headSlice.U32(8);
            uint wholeSum = unchecked(fontBytes.CalcOpenTypeChecksum() - storedAdj);
            uint expectedAdj = unchecked(0xB1B0AFBAu - wholeSum);
            if (storedAdj != expectedAdj)
            {
                issues.Add(new("Warning", "BAD_HEAD_CHECKSUM_ADJ", $"head.checkSumAdjustment 不一致 (期望 0x{expectedAdj:X8}, 实际 0x{storedAdj:X8})"));
            }
        }

        bool hasErrors = issues.Any(i => i.Severity == "Error");
        bool hasWarnings = issues.Any(i => i.Severity == "Warning");
        var status = hasErrors ? FontFileStatus.Corrupted : hasWarnings ? FontFileStatus.Warning : FontFileStatus.Valid;
        return new FontValidationResult(!hasErrors, status, issues);
    }
}
