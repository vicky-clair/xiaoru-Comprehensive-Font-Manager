using System.Text;
using ZhiTi.Core.Models;

namespace ZhiTi.OpenType.Tables;

public sealed record UnicodeBlockDefinition(string Name, string DisplayName, int Start, int End);

public sealed record CmapCoverageSummary(
    IReadOnlyList<UnicodeRangeInfo> Ranges,
    double BasicLatinCoverage,
    double CjkCoverage,
    double Gb2312Coverage,
    IReadOnlyList<string> DetectedScripts)
{
    public static CmapCoverageSummary Empty { get; } = new([], 0, 0, 0, []);
}

public static class CmapParser
{
    public static readonly IReadOnlyList<UnicodeBlockDefinition> StandardBlocks =
    [
        new("BasicLatin", "基本拉丁字母 (Basic Latin)", 0x0020, 0x007E),
        new("Latin1", "拉丁文补充-1 (Latin-1 Supplement)", 0x00A0, 0x00FF),
        new("LatinExtA", "拉丁文扩展-A (Latin Extended-A)", 0x0100, 0x017F),
        new("Greek", "希腊文与科普特文 (Greek)", 0x0370, 0x03FF),
        new("Cyrillic", "西里尔字母 (Cyrillic)", 0x0400, 0x04FF),
        new("Punctuation", "常用标点 (General Punctuation)", 0x2000, 0x206F),
        new("Currency", "货币符号 (Currency Symbols)", 0x20A0, 0x20CF),
        new("Arrows", "箭头符号 (Arrows)", 0x2190, 0x21FF),
        new("Math", "数学运算符 (Mathematical Operators)", 0x2200, 0x22FF),
        new("Geometric", "几何图形 (Geometric Shapes)", 0x25A0, 0x25FF),
        new("CjkPunct", "中日韩标点 (CJK Symbols & Punctuation)", 0x3000, 0x303F),
        new("Hiragana", "平假名 (Hiragana)", 0x3040, 0x309F),
        new("Katakana", "片假名 (Katakana)", 0x30A0, 0x30FF),
        new("Bopomofo", "注音符号 (Bopomofo)", 0x3100, 0x312F),
        new("CjkUnified", "中日韩统一表意文字 (CJK Unified Ideographs)", 0x4E00, 0x9FFF),
        new("Hangul", "谚文音节 (Hangul Syllables)", 0xAC00, 0xD7AF),
        new("Fullwidth", "全角与半角形式 (Halfwidth & Fullwidth)", 0xFF00, 0xFFEF),
        new("Emoji", "绘文字 (Misc Symbols & Pictographs)", 0x1F300, 0x1F64F),
    ];

    // High-frequency Chinese benchmark characters (covering GB2312 Tier-1 & modern standard Chinese)
    private const string CommonSimplifiedSample =
        "的一是在不了有和人这中大为上个国我以要他时来用们生到作地于出就分对成会可主发年动同工也能下过子说产种面而方后多定行学法所民得经十三之进着等部度家电力里如水化高自二理起小物现实加量都两体制机当使点从业本去把性好应开它合还因由其些然前外天政四日那社义事平形相全表间样与关各重新线内数正心反你明看原又么利比或但质气第向道命此变条只没结解问意建月公无系军很情者最立代想已通并提直题党程展五果料象员革位入常文总次品式活设及管特件长求老头基资边流路级少图山统接知较将组见计别她手角期根论运农指几九区强放决西被干做必战先回则任取据处队南给色光门即保治北造百规热领七海口东导器压志世金增争济阶油思术极交受联什认六共权收证改清己美再采转更单风切打白教速花带安场身车例真务具万每目至达走积示议声报斗完类八离华名确才科张信马节话米整空元况今集温传土许步群广石记需段研界拉林律叫且究观越织装影算低持音众书布复容儿须际商非验连断深难近矿千周委素技备半办青省列习响约支般史感劳便团往酸历市克何除消构府称太准精值号率族维划选标写存候毛亲快效斯院查江型眼王按格养易置派层片始却专状育厂京识适属圆包火住调满县局照参红细引听该铁价严龙飞";

    /// <summary>
    /// Parses the best Unicode subtable (Format 12 preferred, then Format 4) into sorted, merged Unicode codepoint ranges.
    /// </summary>
    public static List<UnicodeRangeInfo> ReadUnicodeRanges(ReadOnlySpan<byte> cmap)
    {
        if (cmap.Length < 4) return [];
        int numTables = cmap.U16(2);

        int format12Offset = -1;
        int format4Offset = -1;

        for (int i = 0; i < numTables; i++)
        {
            int p = 4 + i * 8;
            if (p + 8 > cmap.Length) break;

            ushort platformId = cmap.U16(p);
            ushort encodingId = cmap.U16(p + 2);
            uint subtableOffset = cmap.U32(p + 4);
            if (subtableOffset + 2 > (uint)cmap.Length) continue;

            ushort format = cmap.U16((int)subtableOffset);
            bool isUnicode = platformId == 0 || (platformId == 3 && encodingId is 1 or 10);
            if (!isUnicode) continue;

            if (format == 12 && format12Offset < 0) format12Offset = (int)subtableOffset;
            else if (format == 4 && format4Offset < 0) format4Offset = (int)subtableOffset;
        }

        List<UnicodeRangeInfo> raw = format12Offset >= 0
            ? ParseFormat12(cmap[format12Offset..])
            : format4Offset >= 0
                ? ParseFormat4(cmap[format4Offset..])
                : [];

        return MergeRanges(raw);
    }

    private static List<UnicodeRangeInfo> ParseFormat12(ReadOnlySpan<byte> sub)
    {
        var ranges = new List<UnicodeRangeInfo>();
        if (sub.Length < 16) return ranges;

        uint numGroups = sub.U32(12);
        int maxGroups = Math.Min((int)Math.Min(numGroups, 100_000), (sub.Length - 16) / 12);
        for (int i = 0; i < maxGroups; i++)
        {
            int p = 16 + i * 12;
            uint start = sub.U32(p);
            uint end = sub.U32(p + 4);
            if (start <= end && end <= 0x10FFFF)
            {
                ranges.Add(new UnicodeRangeInfo((int)start, (int)end));
            }
        }
        return ranges;
    }

    private static List<UnicodeRangeInfo> ParseFormat4(ReadOnlySpan<byte> sub)
    {
        var ranges = new List<UnicodeRangeInfo>();
        if (sub.Length < 14) return ranges;

        int segCount = sub.U16(6) / 2;
        int endCodesOff = 14;
        int startCodesOff = endCodesOff + segCount * 2 + 2;
        if (startCodesOff + segCount * 2 > sub.Length) return ranges;

        for (int i = 0; i < segCount; i++)
        {
            ushort endCode = sub.U16(endCodesOff + i * 2);
            ushort startCode = sub.U16(startCodesOff + i * 2);
            if (startCode == 0xFFFF && endCode == 0xFFFF) break;
            if (startCode <= endCode)
            {
                ranges.Add(new UnicodeRangeInfo(startCode, endCode));
            }
        }
        return ranges;
    }

    private static List<UnicodeRangeInfo> MergeRanges(List<UnicodeRangeInfo> raw)
    {
        if (raw.Count <= 1) return raw;
        raw.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<UnicodeRangeInfo>(raw.Count);
        var cur = raw[0];
        for (int i = 1; i < raw.Count; i++)
        {
            var next = raw[i];
            if (next.Start <= cur.End + 1)
            {
                cur = new UnicodeRangeInfo(cur.Start, Math.Max(cur.End, next.End));
            }
            else
            {
                merged.Add(cur);
                cur = next;
            }
        }
        merged.Add(cur);
        return merged;
    }

    public static bool ContainsCodepoint(IReadOnlyList<UnicodeRangeInfo> sortedRanges, int cp)
    {
        int lo = 0, hi = sortedRanges.Count - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            var r = sortedRanges[mid];
            if (cp < r.Start) hi = mid - 1;
            else if (cp > r.End) lo = mid + 1;
            else return true;
        }
        return false;
    }

    public static int CountInInterval(IReadOnlyList<UnicodeRangeInfo> sortedRanges, int start, int end)
    {
        int count = 0;
        foreach (var r in sortedRanges)
        {
            if (r.End < start) continue;
            if (r.Start > end) break;
            int overlapStart = Math.Max(r.Start, start);
            int overlapEnd = Math.Min(r.End, end);
            if (overlapStart <= overlapEnd) count += overlapEnd - overlapStart + 1;
        }
        return count;
    }

    public static IReadOnlyList<int> GetCodepointsInRange(IReadOnlyList<UnicodeRangeInfo> sortedRanges, int start, int end, int maxCount = 4096)
    {
        var list = new List<int>();
        foreach (var r in sortedRanges)
        {
            if (r.End < start) continue;
            if (r.Start > end) break;
            int s = Math.Max(r.Start, start);
            int e = Math.Min(r.End, end);
            for (int cp = s; cp <= e && list.Count < maxCount; cp++)
            {
                list.Add(cp);
            }
            if (list.Count >= maxCount) break;
        }
        return list;
    }

    public static CmapCoverageSummary Summarize(IReadOnlyList<UnicodeRangeInfo> ranges)
    {
        if (ranges.Count == 0) return CmapCoverageSummary.Empty;

        int basicLatinPresent = CountInInterval(ranges, 0x0021, 0x007E);
        double basicLatinPct = Math.Round(basicLatinPresent * 100.0 / (0x007E - 0x0021 + 1), 1);

        const int cjkTotal = 0x9FFF - 0x4E00 + 1; // 20,992 CJK Unified Ideographs
        int cjkPresent = CountInInterval(ranges, 0x4E00, 0x9FFF);
        double cjkPct = Math.Round(cjkPresent * 100.0 / cjkTotal, 1);

        int gbPresent = 0;
        foreach (char ch in CommonSimplifiedSample)
        {
            if (ContainsCodepoint(ranges, ch)) gbPresent++;
        }
        // Estimate GB2312 Level 1+2 (6763 hanzi) combining common sample & total CJK count
        double samplePct = gbPresent * 100.0 / CommonSimplifiedSample.Length;
        double gb2312Pct = cjkPresent >= 6763 && samplePct >= 99.0
            ? 100.0
            : Math.Round(Math.Min(samplePct, cjkPresent * 100.0 / 6763.0), 1);

        var scripts = new List<string>();
        if (basicLatinPct >= 50) scripts.Add("Latin");
        if (cjkPresent >= 100) scripts.Add("Han");
        if (CountInInterval(ranges, 0x3040, 0x30FF) >= 40) scripts.Add("Kana");
        if (CountInInterval(ranges, 0xAC00, 0xD7AF) >= 100) scripts.Add("Hangul");
        if (CountInInterval(ranges, 0x0400, 0x04FF) >= 30) scripts.Add("Cyrillic");
        if (CountInInterval(ranges, 0x0370, 0x03FF) >= 24) scripts.Add("Greek");
        if (CountInInterval(ranges, 0x0600, 0x06FF) >= 24) scripts.Add("Arabic");
        if (CountInInterval(ranges, 0x1F300, 0x1F64F) >= 10) scripts.Add("Emoji");

        return new CmapCoverageSummary(ranges, basicLatinPct, cjkPct, gb2312Pct, scripts);
    }

    public static IReadOnlyList<CharacterSetCoverage> BuildDetailedCoverageReport(IReadOnlyList<UnicodeRangeInfo> ranges)
    {
        var report = new List<CharacterSetCoverage>();

        // Curated Simplified Chinese benchmark
        int gbHit = 0;
        var missingGb = new StringBuilder();
        foreach (char ch in CommonSimplifiedSample)
        {
            if (ContainsCodepoint(ranges, ch)) gbHit++;
            else if (missingGb.Length < 40) missingGb.Append(ch);
        }
        report.Add(new CharacterSetCoverage(
            "常用简体汉字基准 (GB2312 核心)",
            gbHit,
            CommonSimplifiedSample.Length,
            Math.Round(gbHit * 100.0 / CommonSimplifiedSample.Length, 1),
            missingGb.ToString()));

        AddBlock(report, ranges, "基本拉丁字母 (ASCII 可见字符)", 0x0021, 0x007E);
        AddBlock(report, ranges, "拉丁文补充-1 (Latin-1)", 0x00A0, 0x00FF);
        AddBlock(report, ranges, "CJK 统一表意文字 (U+4E00–U+9FFF)", 0x4E00, 0x9FFF);
        AddBlock(report, ranges, "中日韩标点符号", 0x3000, 0x303F);
        AddBlock(report, ranges, "日文平假名 / 片假名", 0x3040, 0x30FF);
        AddBlock(report, ranges, "西里尔字母 (Cyrillic)", 0x0400, 0x04FF);
        AddBlock(report, ranges, "希腊字母 (Greek)", 0x0370, 0x03FF);

        return report;
    }

    private static void AddBlock(List<CharacterSetCoverage> report, IReadOnlyList<UnicodeRangeInfo> ranges, string name, int start, int end)
    {
        int total = end - start + 1;
        int present = CountInInterval(ranges, start, end);
        var missing = new StringBuilder();
        if (present < total)
        {
            for (int cp = start; cp <= end && missing.Length < 32; cp++)
            {
                if (!ContainsCodepoint(ranges, cp) && cp >= 0x20)
                {
                    missing.Append(char.ConvertFromUtf32(cp));
                }
            }
        }
        report.Add(new CharacterSetCoverage(name, present, total, Math.Round(present * 100.0 / total, 1), missing.ToString()));
    }
}
