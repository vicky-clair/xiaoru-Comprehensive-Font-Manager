using ZhiTi.Core.Models;
using ZhiTi.OpenType.Tables;

namespace ZhiTi.OpenType;

/// <summary>
/// 字体自动分类器（借鉴 Summitsoft 2000 Fonts Multi）：结合中文名称启发式、PANOSE、OS/2 sFamilyClass 与等宽标志自动归类。
/// </summary>
public static class FontClassifier
{
    /// <summary>
    /// Automatically classifies a font using CJK name heuristics, PANOSE, OS/2 sFamilyClass, and monospace flags
    /// (inspired by Summitsoft 2000 Fonts Multi's pre-categorized font library).
    /// </summary>
    public static FontCategory Classify(
        string familyName,
        string fullName,
        Os2TableInfo? os2,
        bool isMonospace,
        double cjkCoverage)
    {
        string combined = $"{familyName} {fullName}";
        string lower = combined.ToLowerInvariant();

        if (lower.Contains("symbol") || lower.Contains("wingding") || lower.Contains("webding") ||
            lower.Contains("emoji") || lower.Contains("icon") || lower.Contains("marlett"))
        {
            return FontCategory.Symbol;
        }

        // CJK-specific typography classification
        bool isCjk = cjkCoverage >= 5.0 || ContainsCjkName(combined);
        if (isCjk)
        {
            if (lower.Contains("仿宋") || lower.Contains("fangsong")) return FontCategory.CjkFangSong;
            if (lower.Contains('楷') || lower.Contains("kaiti") || ContainsWord(lower, "kai")) return FontCategory.CjkKaiTi;
            if (lower.Contains("手写") || lower.Contains("行书") || lower.Contains("草书") || lower.Contains("书法") || lower.Contains("隶书") || lower.Contains("xingkai"))
                return FontCategory.CjkShouXie;
            if (lower.Contains('宋') || lower.Contains('明') || ContainsWordOrSuffix(lower, "song") || ContainsWordOrSuffix(lower, "ming") || lower.Contains("mincho") || ContainsWord(lower, "serif"))
                return FontCategory.CjkSongTi;
            if (lower.Contains('黑') || lower.Contains("雅黑") || lower.Contains("兰亭") || ContainsWordOrSuffix(lower, "hei") || lower.Contains("heiti") || lower.Contains("gothic") || ContainsWord(lower, "sans") || lower.Contains("dengxian") || lower.Contains("等线") || lower.Contains('圆'))
                return FontCategory.CjkHeiTi;
        }

        if (isMonospace || ContainsWordOrSuffix(lower, "mono") || ContainsWord(lower, "code") ||
            lower.Contains("firacode") || lower.Contains("sourcecode") || lower.Contains("cascadiacode") ||
            lower.Contains("consolas") || lower.Contains("courier"))
            return FontCategory.Monospace;

        if (os2 is not null && os2.Panose.Length == 10)
        {
            byte familyType = os2.Panose[0];
            byte serifStyle = os2.Panose[1];
            byte proportion = os2.Panose[3];

            if (familyType == 3) return FontCategory.Script;
            if (familyType == 4) return FontCategory.Display;
            if (familyType == 5) return FontCategory.Symbol;
            if (proportion == 9) return FontCategory.Monospace;
            if (familyType == 2)
            {
                if (serifStyle is >= 2 and <= 10) return FontCategory.Serif;
                if (serifStyle is >= 11 and <= 15) return FontCategory.SansSerif;
            }
        }

        if (os2 is not null)
        {
            int classId = (os2.FamilyClass >> 8) & 0xFF;
            switch (classId)
            {
                case 1 or 2 or 3 or 4 or 5 or 7: return FontCategory.Serif;
                case 8: return FontCategory.SansSerif;
                case 10: return FontCategory.Script;
                case 9 or 12: return FontCategory.Display;
                case 14: return FontCategory.Symbol;
            }
        }

        if (ContainsWord(lower, "script") || ContainsWord(lower, "brush") || ContainsWord(lower, "hand") || lower.Contains("handwrit") || lower.Contains("cursive"))
            return FontCategory.Script;
        if (ContainsWord(lower, "serif") || ContainsWord(lower, "times") || lower.Contains("garamond") || lower.Contains("georgia") || lower.Contains("cambria"))
            return FontCategory.Serif;
        if (ContainsWord(lower, "sans") || lower.Contains("arial") || lower.Contains("segoe") || lower.Contains("helvetica") || ContainsWord(lower, "inter") || lower.Contains("roboto"))
            return FontCategory.SansSerif;
        if (ContainsWord(lower, "display") || ContainsWord(lower, "poster") || ContainsWord(lower, "impact") || lower.Contains("decorative"))
            return FontCategory.Display;

        return isCjk ? FontCategory.CjkHeiTi : FontCategory.Uncategorized;
    }

    private static bool ContainsCjkName(string s) =>
        s.Any(c => c is >= '\u4E00' and <= '\u9FFF');

    /// <summary>
    /// 独立英文词边界匹配（避免 "inter" 误中 "international"、"hand" 误中 "chandelier"）。
    /// </summary>
    private static bool ContainsWord(string text, string word)
    {
        int idx = 0;
        while ((idx = text.IndexOf(word, idx, StringComparison.Ordinal)) >= 0)
        {
            bool leftOk = idx == 0 || !char.IsAsciiLetter(text[idx - 1]);
            int end = idx + word.Length;
            bool rightOk = end >= text.Length || !char.IsAsciiLetter(text[end]);
            if (leftOk && rightOk) return true;
            idx += word.Length;
        }
        return false;
    }

    /// <summary>
    /// 词尾边界匹配（允许 "SimHei"/"YaHei"/"DejaVuSansMono" 等复合词后缀命中，但拒绝 "Heidelberg"/"Monotype" 前缀误判）。
    /// </summary>
    private static bool ContainsWordOrSuffix(string text, string suffix)
    {
        int idx = 0;
        while ((idx = text.IndexOf(suffix, idx, StringComparison.Ordinal)) >= 0)
        {
            int end = idx + suffix.Length;
            bool rightOk = end >= text.Length || !char.IsAsciiLetter(text[end]);
            if (rightOk) return true;
            idx += suffix.Length;
        }
        return false;
    }
}

/// <summary>
/// 企业商业字体厂商与合规风险分析器：识别方正、汉仪、华康、造字工房、Monotype 等商用字库与 SIL OFL/Apache 等开源协议，并解读 OS/2 fsType 嵌入位。
/// </summary>
public static class ComplianceAnalyzer
{
    private static readonly (string VendorName, string[] VendorIds, string[] Keywords, bool Commercial)[] FoundryRules =
    [
        ("方正字库 (Founder)", ["FZ", "FND", "FNDR"], ["方正", "founder", "fzz", "fzlt", "fzht", "fzst"], true),
        ("汉仪字库 (Hanyi)", ["HY", "HANY"], ["汉仪", "hanyi"], true),
        ("华康字库 (DynaComware)", ["DF", "DYNA"], ["华康", "dynacomware", "dfp"], true),
        ("造字工房 (MakeFont)", ["MF"], ["造字工房", "makefont"], true),
        ("文鼎字库 (Arphic)", ["ARPH"], ["文鼎", "arphic"], true),
        ("Monotype / Linotype", ["MT", "MONO", "LINO", "ITC", "URW"], ["monotype", "linotype", "neue haas", "helvetica"], true),
        ("Adobe (Commercial)", ["ADBE"], ["adobe"], false), // Checked carefully with OFL below
        ("Microsoft (Windows Built-in)", ["MSFT"], ["microsoft", "segoe", "consolas", "calibri", "cambria", "simsun", "simhei", "msyh"], false),
        ("Google / Open Source", ["GOOG", "UKWN"], ["google", "noto", "roboto", "inter", "open sans", "source han", "思源"], false),
    ];

    public static (string VendorName, ComplianceRisk Risk) Analyze(
        string vendorId,
        string manufacturer,
        string copyright,
        string licenseText,
        string familyName,
        ushort fsType,
        string filePath)
    {
        string allText = $"{manufacturer} {copyright} {licenseText} {familyName}".ToLowerInvariant();
        string normVend = vendorId.Trim().ToUpperInvariant();

        // Check open-source / free-for-commercial licenses first
        if (allText.Contains("sil open font license") ||
            allText.Contains("open font license") ||
            allText.Contains("apache license") ||
            allText.Contains("mit license") ||
            allText.Contains("gnu general public license") ||
            allText.Contains("ubuntu font licence") ||
            allText.Contains("思源") ||
            allText.Contains("source han"))
        {
            string vend = string.IsNullOrWhiteSpace(manufacturer) ? "Open Source (OFL/Apache)" : manufacturer;
            return (vend, ComplianceRisk.Low);
        }

        // 严格按目录分隔符边界判断是否位于 Windows 系统字体目录内（避免 Fonts2 等前缀误判）
        string winFontsRoot = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        bool inWinFonts = false;
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            try
            {
                inWinFonts = Path.GetFullPath(filePath).StartsWith(winFontsRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                inWinFonts = false;
            }
        }

        foreach (var rule in FoundryRules)
        {
            bool idMatch = !string.IsNullOrEmpty(normVend) && rule.VendorIds.Contains(normVend);
            bool kwMatch = rule.Keywords.Any(k => allText.Contains(k));
            if (idMatch || kwMatch)
            {
                if (rule.Commercial)
                {
                    if (inWinFonts)
                        return ($"{rule.VendorName} (Windows 预装，商业出版需确认授权)", ComplianceRisk.Medium);
                    return (rule.VendorName, ComplianceRisk.High);
                }
                if (rule.VendorName.StartsWith("Microsoft", StringComparison.Ordinal) || inWinFonts)
                {
                    return (rule.VendorName, ComplianceRisk.Low);
                }
                if (rule.VendorName.StartsWith("Adobe", StringComparison.Ordinal))
                {
                    return ("Adobe", ComplianceRisk.High);
                }
                return (rule.VendorName, ComplianceRisk.Low);
            }
        }

        string detectedVendor = !string.IsNullOrWhiteSpace(manufacturer)
            ? manufacturer
            : !string.IsNullOrWhiteSpace(normVend)
                ? normVend
                : "未知厂商";

        if (inWinFonts)
            return (detectedVendor, ComplianceRisk.Low);

        if ((fsType & (ushort)FsTypeFlags.RestrictedLicense) != 0)
            return (detectedVendor, ComplianceRisk.Medium);

        return (detectedVendor, ComplianceRisk.Unknown);
    }

    public static string DescribeFsType(ushort fsType)
    {
        ushort level = (ushort)(fsType & 0x000F);
        string baseDesc = level switch
        {
            0x0000 => "可安装嵌入 (Installable)",
            0x0002 => "禁止嵌入 (Restricted License)",
            0x0004 => "仅限预览与打印 (Preview & Print)",
            0x0008 => "可编辑嵌入 (Editable)",
            _ => $"组合标志 (0x{level:X4})",
        };

        var extras = new List<string>();
        if ((fsType & 0x0100) != 0) extras.Add("禁止子集化");
        if ((fsType & 0x0200) != 0) extras.Add("仅位图嵌入");

        return extras.Count == 0 ? baseDesc : $"{baseDesc} · {string.Join(" · ", extras)}";
    }
}
