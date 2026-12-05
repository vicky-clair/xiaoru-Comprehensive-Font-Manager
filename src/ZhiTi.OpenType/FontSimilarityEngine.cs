using ZhiTi.Core.Models;

namespace ZhiTi.OpenType;

public sealed record SimilarFontMatch(
    FontFaceRecord Face,
    double SimilarityScore, // 0..100
    string MatchReasons);

/// <summary>
/// 纯本地离线相似字体匹配引擎（QuickMatch，借鉴 Suitcase Fusion）：
/// 综合 PANOSE 10 维加权距离、自动分类、字重、宽度、斜体、等宽、垂直比例与脚本重合度计算相似度，
/// 支持开启“仅推荐安全/已授权字体”来平替高风险商业字体。
/// </summary>
public static class FontSimilarityEngine
{
    // Weights emphasizing PANOSE Family(0), Serif(1), Weight(2), Proportion(3), Contrast(4), Stroke(5), Arm(6), Letterform(7), Midline(8), XHeight(9)
    private static readonly double[] PanoseWeights = [3.5, 2.5, 1.5, 2.0, 1.2, 1.0, 0.8, 1.2, 0.8, 1.2];

    public static IReadOnlyList<SimilarFontMatch> FindSimilar(
        FontFaceRecord target,
        IEnumerable<FontFaceRecord> candidates,
        int topK = 12,
        bool onlySafeOrLicensed = false)
    {
        byte[] targetPanose = ParsePanose(target.Panose);
        var targetScripts = ParseSet(target.Scripts);
        double targetAscRatio = target.UnitsPerEm > 0 ? (double)target.Ascender / target.UnitsPerEm : 0.8;

        var scored = new List<SimilarFontMatch>();

        foreach (var cand in candidates)
        {
            if ((cand.Id > 0 && cand.Id == target.Id) ||
                (string.Equals(cand.FilePath, target.FilePath, StringComparison.OrdinalIgnoreCase) && cand.FaceIndex == target.FaceIndex))
                continue;
            if (cand.FileStatus == FontFileStatus.Corrupted)
                continue;
            if (onlySafeOrLicensed && cand.ComplianceRisk is not (ComplianceRisk.Low or ComplianceRisk.Licensed))
                continue;

            var (score, reasons) = ScorePair(target, targetPanose, targetScripts, targetAscRatio, cand);
            if (score >= 25.0)
            {
                scored.Add(new SimilarFontMatch(cand, Math.Round(score, 1), reasons));
            }
        }

        return scored
            .OrderByDescending(s => s.SimilarityScore)
            .ThenBy(s => s.Face.ComplianceRisk == ComplianceRisk.Low || s.Face.ComplianceRisk == ComplianceRisk.Licensed ? 0 : 1)
            .Take(topK)
            .ToList();
    }

    private static (double Score, string Reasons) ScorePair(
        FontFaceRecord target,
        byte[] targetPanose,
        HashSet<string> targetScripts,
        double targetAscRatio,
        FontFaceRecord cand)
    {
        double totalWeight = 0;
        double earned = 0;
        var reasons = new List<string>(4);

        // 1. Category match (28 pts)
        totalWeight += 28;
        if (cand.Category == target.Category && target.Category != FontCategory.Uncategorized)
        {
            earned += 28;
            reasons.Add("同分类");
        }
        else if (IsRelatedCategory(target.Category, cand.Category))
        {
            earned += 16;
            reasons.Add("相近风格");
        }

        // 2. Weight closeness (16 pts)
        totalWeight += 16;
        int weightDiff = Math.Abs(target.Weight - cand.Weight);
        double weightSim = Math.Max(0, 1.0 - weightDiff / 500.0);
        earned += 16 * weightSim;
        if (weightDiff <= 100) reasons.Add($"字重相近({cand.Weight})");

        // 3. Italic & Monospace parity (14 pts)
        totalWeight += 14;
        if (cand.IsItalic == target.IsItalic) earned += 7;
        if (cand.IsMonospace == target.IsMonospace)
        {
            earned += 7;
            if (target.IsMonospace) reasons.Add("等宽");
        }

        // 4. Script / CJK coverage compatibility (18 pts)
        totalWeight += 18;
        var candScripts = ParseSet(cand.Scripts);
        if (targetScripts.Count > 0 && candScripts.Count > 0)
        {
            int inter = targetScripts.Count(s => candScripts.Contains(s));
            int union = targetScripts.Count + candScripts.Count - inter;
            double jaccard = union > 0 ? (double)inter / union : 0;
            earned += 18 * jaccard;
            if (targetScripts.Contains("Han") && candScripts.Contains("Han"))
                reasons.Add($"汉字覆盖 {cand.Gb2312Coverage:F0}%");
        }
        else if (Math.Abs(target.Gb2312Coverage - cand.Gb2312Coverage) < 15)
        {
            earned += 12;
        }

        // 5. PANOSE 10-D similarity (16 pts)
        byte[] candPanose = ParsePanose(cand.Panose);
        if (HasMeaningfulPanose(targetPanose) && HasMeaningfulPanose(candPanose))
        {
            totalWeight += 16;
            double pSum = 0, pMax = 0;
            for (int i = 0; i < 10; i++)
            {
                if (targetPanose[i] == 0 || candPanose[i] == 0) continue;
                pMax += PanoseWeights[i];
                double d = Math.Abs(targetPanose[i] - candPanose[i]);
                double s = Math.Max(0, 1.0 - d / (i == 0 ? 2.0 : 6.0));
                pSum += PanoseWeights[i] * s;
            }
            double pSim = pMax > 0 ? pSum / pMax : 0.5;
            earned += 16 * pSim;
            if (pSim >= 0.78) reasons.Add("PANOSE 高度匹配");
        }

        // 6. Vertical proportion / width (8 pts)
        totalWeight += 8;
        double candAscRatio = cand.UnitsPerEm > 0 ? (double)cand.Ascender / cand.UnitsPerEm : 0.8;
        double ascSim = Math.Max(0, 1.0 - Math.Abs(targetAscRatio - candAscRatio) / 0.3);
        double widthSim = Math.Max(0, 1.0 - Math.Abs(target.Width - cand.Width) / 4.0);
        earned += 4 * ascSim + 4 * widthSim;

        double pct = totalWeight > 0 ? earned * 100.0 / totalWeight : 0;
        if (reasons.Count == 0) reasons.Add("综合特征相近");
        return (pct, string.Join(" · ", reasons));
    }

    private static bool IsRelatedCategory(FontCategory a, FontCategory b) => (a, b) switch
    {
        (FontCategory.CjkHeiTi, FontCategory.SansSerif) or (FontCategory.SansSerif, FontCategory.CjkHeiTi) => true,
        (FontCategory.CjkSongTi, FontCategory.Serif) or (FontCategory.Serif, FontCategory.CjkSongTi) => true,
        (FontCategory.CjkKaiTi, FontCategory.CjkFangSong) or (FontCategory.CjkFangSong, FontCategory.CjkKaiTi) => true,
        (FontCategory.CjkShouXie, FontCategory.Script) or (FontCategory.Script, FontCategory.CjkShouXie) => true,
        _ => false,
    };

    private static byte[] ParsePanose(string panose)
    {
        var arr = new byte[10];
        if (string.IsNullOrWhiteSpace(panose)) return arr;
        var parts = panose.Split('-', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < Math.Min(10, parts.Length); i++)
        {
            _ = byte.TryParse(parts[i], out arr[i]);
        }
        return arr;
    }

    private static bool HasMeaningfulPanose(byte[] p) => p[0] != 0 || p[1] != 0 || p[2] != 0;

    private static HashSet<string> ParseSet(string csv)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(csv)) return set;
        foreach (string s in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            set.Add(s);
        return set;
    }
}
