using System.Text;
using ZhiTi.Core.Models;
using ZhiTi.OpenType;
using ZhiTi.OpenType.Tables;
using Xunit;

namespace ZhiTi.OpenType.Tests;

public sealed class OpenTypeEngineTests
{
    /// <summary>
    /// Builds a minimal, spec-compliant synthetic TrueType font binary with valid checksums for deterministic testing.
    /// </summary>
    public static byte[] BuildSyntheticTtf(
        string family = "ZhiTiTestSans",
        string subfamily = "Regular",
        string vendorId = "FZ  ",
        string copyright = "Copyright 2026 Founder",
        ushort fsType = 0x0002)
    {
        var head = new byte[54];
        head.AsSpan().WriteU32(0, 0x00010000); // version 1.0
        head.AsSpan().WriteU32(12, 0x5F0F3CF5); // magicNumber
        head.AsSpan().WriteU16(18, 1000); // unitsPerEm

        var hhea = new byte[36];
        hhea.AsSpan().WriteU32(0, 0x00010000);
        hhea.AsSpan().WriteI16(4, 880);
        hhea.AsSpan().WriteI16(6, -120);

        var maxp = new byte[6];
        maxp.AsSpan().WriteU32(0, 0x00005000);
        maxp.AsSpan().WriteU16(4, 128);

        var os2 = new byte[78];
        os2.AsSpan().WriteU16(0, 4);
        os2.AsSpan().WriteU16(4, 400); // weight
        os2.AsSpan().WriteU16(6, 5);   // width
        os2.AsSpan().WriteU16(8, fsType);
        os2.AsSpan().WriteU16(30, 0x0800); // sFamilyClass Sans
        os2[32] = 2; os2[33] = 11; // PANOSE Sans
        Encoding.ASCII.GetBytes(vendorId.PadRight(4)[..4]).CopyTo(os2, 58);

        var post = new byte[32];
        post.AsSpan().WriteU32(0, 0x00030000);

        // Minimal cmap format 4 covering ASCII 0x20..0x7E and CJK 0x4E00..0x4E50
        var cmap = BuildFormat4Cmap([(0x0020, 0x007E), (0x4E00, 0x4E50)]);

        var nameEntries = new List<NameEntry>
        {
            new(3, 1, 0x0409, NameId.Copyright, copyright),
            new(3, 1, 0x0409, NameId.Family, family),
            new(3, 1, 0x0409, NameId.Subfamily, subfamily),
            new(3, 1, 0x0409, NameId.FullName, $"{family} {subfamily}"),
            new(3, 1, 0x0409, NameId.Version, "Version 1.00"),
            new(3, 1, 0x0409, NameId.PostScriptName, $"{family}-{subfamily}"),
            new(3, 1, 0x0409, NameId.Manufacturer, "Founder Corp"),
            new(3, 1, 0x0804, NameId.Family, "方正测试黑体"),
            new(3, 1, 0x0804, NameId.FullName, "方正测试黑体 常规"),
        };

        var tables = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["head"] = head,
            ["hhea"] = hhea,
            ["maxp"] = maxp,
            ["OS/2"] = os2,
            ["post"] = post,
            ["cmap"] = cmap,
            ["name"] = NameTableParser.Write(nameEntries),
            ["glyf"] = new byte[16],
            ["loca"] = new byte[8],
        };

        return OpenTypeWriter.AssembleSfnt(SfntReader.SfntTrueType, tables);
    }

    private static byte[] BuildFormat4Cmap((ushort Start, ushort End)[] segments)
    {
        int segCount = segments.Length + 1;
        int subLen = 14 + segCount * 8 + 2;
        var sub = new byte[subLen];
        var s = sub.AsSpan();
        s.WriteU16(0, 4); // format 4
        s.WriteU16(2, (ushort)subLen);
        s.WriteU16(6, (ushort)(segCount * 2));

        int endOff = 14;
        int startOff = endOff + segCount * 2 + 2;
        for (int i = 0; i < segments.Length; i++)
        {
            s.WriteU16(endOff + i * 2, segments[i].End);
            s.WriteU16(startOff + i * 2, segments[i].Start);
        }
        s.WriteU16(endOff + segments.Length * 2, 0xFFFF);
        s.WriteU16(startOff + segments.Length * 2, 0xFFFF);

        var cmap = new byte[12 + subLen];
        var c = cmap.AsSpan();
        c.WriteU16(0, 0);
        c.WriteU16(2, 1);
        c.WriteU16(4, 3);  // Windows
        c.WriteU16(6, 1);  // Unicode BMP
        c.WriteU32(8, 12); // subtable offset
        sub.CopyTo(cmap, 12);
        return cmap;
    }

    [Fact]
    public void ParseSyntheticTtf_ExtractsLocalizedMetadataCoverageAndCompliance()
    {
        byte[] ttf = BuildSyntheticTtf();
        var parsed = OpenTypeParser.ParseBytes(ttf, @"D:\Fonts\test.ttf");

        Assert.Equal(FontFormat.TrueType, parsed.Format);
        Assert.Equal(FontFileStatus.Valid, parsed.Status);
        Assert.Single(parsed.Faces);

        var face = parsed.Faces[0].Record;
        Assert.Equal("方正测试黑体", face.FamilyName);
        Assert.Equal(128, face.GlyphCount);
        Assert.Equal(100.0, face.BasicLatinCoverage);
        Assert.Equal(ComplianceRisk.High, face.ComplianceRisk);
        Assert.Contains("方正", face.VendorName);
        Assert.Equal(FontCategory.CjkHeiTi, face.Category);
    }

    [Fact]
    public void EditSingleFace_RoundTripPreservesValidityAndRecalculatesChecksums()
    {
        byte[] original = BuildSyntheticTtf();
        byte[] edited = OpenTypeWriter.EditSingleFace(
            original,
            faceIndex: 0,
            updatedNames: new Dictionary<NameId, string>
            {
                [NameId.Family] = "ZhiTiEditedPro",
                [NameId.FullName] = "ZhiTiEditedPro Bold",
                [NameId.Copyright] = "Licensed to Enterprise Corp",
            },
            newFsType: 0x0000,
            alsoUpdateChinese: true,
            chineseFamilyName: "智体企业定制黑",
            chineseFullName: "智体企业定制黑 粗体");

        var reparsed = OpenTypeParser.ParseBytes(edited, @"D:\Fonts\edited.ttf");
        Assert.Equal(FontFileStatus.Valid, reparsed.Status);
        Assert.Empty(reparsed.Faces[0].Validation.Issues);

        var r = reparsed.Faces[0].Record;
        Assert.Equal("智体企业定制黑", r.DisplayFamily);
        Assert.Equal((ushort)0x0000, r.FsType);

        string? enFam = reparsed.Faces[0].AllNames.Best(NameId.Family, NameTableParser.LangEnUs);
        Assert.Equal("ZhiTiEditedPro", enFam);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x00, 0x01, 0x00, 0x00, 0xFF, 0xFF })]
    [InlineData(new byte[] { 0x4E, 0x4F, 0x50, 0x45, 0, 0, 0, 0, 0, 0, 0, 0 })]
    public void ParseMalformedBytes_NeverThrowsAndMarksCorrupted(byte[] garbage)
    {
        var parsed = OpenTypeParser.ParseBytes(garbage, "bad.ttf");
        Assert.Equal(FontFileStatus.Corrupted, parsed.Status);
    }

    [Fact]
    public void ParseRealWindowsSystemFont_AndUnpackTtcIfPresent()
    {
        string segoe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts", "segoeui.ttf");
        if (File.Exists(segoe))
        {
            var parsed = OpenTypeParser.ParseFile(segoe);
            Assert.NotEqual(FontFileStatus.Corrupted, parsed.Status);
            Assert.True(parsed.Faces.Count >= 1);
            Assert.Contains("Segoe UI", parsed.Faces[0].Record.FamilyName, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(ComplianceRisk.Low, parsed.Faces[0].Record.ComplianceRisk);
        }

        string msyh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts", "msyh.ttc");
        if (File.Exists(msyh))
        {
            var parsed = OpenTypeParser.ParseFile(msyh);
            Assert.True(parsed.Faces.Count >= 2);
            var unpacked = OpenTypeWriter.UnpackCollection(File.ReadAllBytes(msyh), "msyh");
            Assert.Equal(parsed.Faces.Count, unpacked.Count);
            var firstReparsed = OpenTypeParser.ParseBytes(unpacked[0].Bytes, unpacked[0].SuggestedFileName);
            Assert.NotEqual(FontFileStatus.Corrupted, firstReparsed.Status);
        }
    }

    [Fact]
    public void ComplianceAnalyzer_RecognizesOpenSourceAsLowRisk()
    {
        var (_, risk) = ComplianceAnalyzer.Analyze("ADBE", "Adobe", "Copyright 2024", "SIL Open Font License 1.1", "Source Han Sans CN", 0, @"D:\Fonts\shs.otf");
        Assert.Equal(ComplianceRisk.Low, risk);
    }

    [Fact]
    public void WoffConverter_RoundTripSfntToWoff1AndBack_PreservesValidityAndMetadata()
    {
        byte[] ttf = BuildSyntheticTtf("WoffRoundTrip", "Regular", "GOOG", "SIL Open Font License", fsType: 0);

        byte[] woff = WoffConverter.ConvertSfntToWoff1(ttf);
        Assert.True(((ReadOnlySpan<byte>)woff).IsWoff1);

        var parsedWoff = OpenTypeParser.ParseBytes(woff, "test.woff");
        Assert.Equal(FontFormat.Woff, parsedWoff.Format);
        Assert.Equal(FontFileStatus.Valid, parsedWoff.Status);
        Assert.Equal("方正测试黑体", parsedWoff.Faces[0].Record.FamilyName);

        var (restoredSfnt, ext) = WoffConverter.ConvertWoff1ToSfnt(woff);
        Assert.Equal(".ttf", ext);
        var parsedRestored = OpenTypeParser.ParseBytes(restoredSfnt, "restored.ttf");
        Assert.Equal(FontFileStatus.Valid, parsedRestored.Status);
        Assert.Empty(parsedRestored.Faces[0].Validation.Issues);
    }

    [Fact]
    public void FontSimilarityEngine_QuickMatch_RanksSameCategoryAndFiltersSafeReplacements()
    {
        var target = new FontFaceRecord
        {
            Id = 1, FilePath = "a.ttf", FamilyName = "方正兰亭黑", FullName = "方正兰亭黑",
            Category = FontCategory.CjkHeiTi, Weight = 400, Width = 5, Scripts = "Han,Latin",
            Gb2312Coverage = 100, Panose = "2-11-6-0-0-0-0-0-0-0", ComplianceRisk = ComplianceRisk.High,
        };
        var freeHeiTi = new FontFaceRecord
        {
            Id = 2, FilePath = "b.otf", FamilyName = "思源黑体", FullName = "思源黑体 Regular",
            Category = FontCategory.CjkHeiTi, Weight = 400, Width = 5, Scripts = "Han,Latin",
            Gb2312Coverage = 100, Panose = "2-11-6-0-0-0-0-0-0-0", ComplianceRisk = ComplianceRisk.Low,
        };
        var commercialHeiTi = new FontFaceRecord
        {
            Id = 3, FilePath = "c.ttf", FamilyName = "汉仪旗黑", FullName = "汉仪旗黑 55S",
            Category = FontCategory.CjkHeiTi, Weight = 400, Width = 5, Scripts = "Han,Latin",
            Gb2312Coverage = 100, Panose = "2-11-6-0-0-0-0-0-0-0", ComplianceRisk = ComplianceRisk.High,
        };
        var latinSerif = new FontFaceRecord
        {
            Id = 4, FilePath = "d.ttf", FamilyName = "Georgia", FullName = "Georgia Bold Italic",
            Category = FontCategory.Serif, Weight = 700, Width = 5, IsItalic = true, Scripts = "Latin",
            Gb2312Coverage = 0, Panose = "2-4-8-2-5-4-5-2-2-3", ComplianceRisk = ComplianceRisk.Low,
        };

        var allMatches = FontSimilarityEngine.FindSimilar(target, [freeHeiTi, commercialHeiTi, latinSerif], topK: 5, onlySafeOrLicensed: false);
        Assert.True(allMatches.Count >= 2);
        Assert.Equal("思源黑体", allMatches[0].Face.FamilyName); // Tie-broken in favor of safe font

        var safeOnly = FontSimilarityEngine.FindSimilar(target, [freeHeiTi, commercialHeiTi, latinSerif], topK: 5, onlySafeOrLicensed: true);
        Assert.DoesNotContain(safeOnly, m => m.Face.ComplianceRisk == ComplianceRisk.High);
        Assert.Equal("思源黑体", safeOnly[0].Face.FamilyName);
    }

    [Fact]
    public void OpenTypeParser_ExtractsEnglishFamilyName_AlongsideLocalizedChineseName()
    {
        byte[] ttf = BuildSyntheticTtf(family: "ZhiTiTestSans");
        var parsed = OpenTypeParser.ParseBytes(ttf, @"D:\Fonts\test.ttf");
        var face = parsed.Faces[0].Record;
        Assert.Equal("方正测试黑体", face.FamilyName);
        Assert.Equal("ZhiTiTestSans", face.EnglishFamilyName);
    }

    [Fact]
    public void FontClassifier_WordBoundaries_AvoidSubstringFalsePositives()
    {
        // "Monotype" 不应因包含 "mono" 被误分为等宽字体
        Assert.NotEqual(FontCategory.Monospace, FontClassifier.Classify("Monotype Corsiva", "Monotype Corsiva Regular", null, isMonospace: false, cjkCoverage: 0));
        // "Decoder" 不应因包含 "code" 被误分为等宽字体
        Assert.NotEqual(FontCategory.Monospace, FontClassifier.Classify("Decoder Display", "Decoder Display", null, isMonospace: false, cjkCoverage: 0));
        // "International" 不应因包含 "inter" 被误分为无衬线字体
        Assert.NotEqual(FontCategory.SansSerif, FontClassifier.Classify("International Classic", "International Classic", null, isMonospace: false, cjkCoverage: 0));
        // "Heidelberg"（即使含 CJK 覆盖度）不应因 "hei" 前缀误判为中文黑体
        Assert.Equal(FontCategory.CjkSongTi, FontClassifier.Classify("Heidelberg Song", "Heidelberg Song", null, isMonospace: false, cjkCoverage: 50));
        // 真正的编程等宽与 Inter 仍正确命中
        Assert.Equal(FontCategory.Monospace, FontClassifier.Classify("JetBrains Mono", "JetBrains Mono Regular", null, isMonospace: false, cjkCoverage: 0));
        Assert.Equal(FontCategory.Monospace, FontClassifier.Classify("Fira Code", "Fira Code Regular", null, isMonospace: false, cjkCoverage: 0));
        Assert.Equal(FontCategory.SansSerif, FontClassifier.Classify("Inter", "Inter Regular", null, isMonospace: false, cjkCoverage: 0));
    }

    [Fact]
    public void Woff1DecompressionBomb_ExceedingCumulativeLimit_RejectedBeforeAllocation()
    {
        // A-2: 构造 10 张表、每张声称 origLen = 40MB（累计 400MB > 256MB 上限）但实际仅几百字节的畸形 WOFF1
        int numTables = 10;
        var woff = new byte[44 + numTables * 20 + 16];
        var s = woff.AsSpan();
        s.WriteTag(0, "wOFF");
        s.WriteU32(4, SfntReader.SfntTrueType);
        s.WriteU32(8, (uint)woff.Length);
        s.WriteU16(12, (ushort)numTables);

        for (int i = 0; i < numTables; i++)
        {
            int p = 44 + i * 20;
            s.WriteTag(p, $"T{i:000}");
            s.WriteU32(p + 4, (uint)(44 + numTables * 20)); // offset
            s.WriteU32(p + 8, 8);                           // compLen = 8 bytes
            s.WriteU32(p + 12, 40 * 1024 * 1024);           // origLen = 40 MB each -> 400 MB total
            s.WriteU32(p + 16, 0);
        }

        // OpenTypeParser 必须捕获 InvalidFontException 并标记为 Corrupted，绝不 OOM 崩溃
        var parsed = OpenTypeParser.ParseBytes(woff, "bomb.woff");
        Assert.Equal(FontFileStatus.Corrupted, parsed.Status);
        Assert.Contains("256 MB", parsed.ValidationMessage ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ComplianceAnalyzer_AndSimilarityEngine_RespectDirectoryBoundaryAndZeroId()
    {
        // A-8: C:\Windows\Fonts2\... 不得被前缀误判为 Windows 系统字体目录
        string fakeDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts2", "custom.ttf");
        var (_, risk) = ComplianceAnalyzer.Analyze("UNKN", "UnknownFoundry", "", "", "CustomFont", 0, fakeDir);
        Assert.Equal(ComplianceRisk.Unknown, risk);

        // FontSimilarityEngine: 未入库对象（Id == 0）不得全部被自己过滤跳过
        var t = new FontFaceRecord { Id = 0, FilePath = "t.ttf", FamilyName = "Alpha", Category = FontCategory.SansSerif, Weight = 400, Scripts = "Latin" };
        var c = new FontFaceRecord { Id = 0, FilePath = "c.ttf", FamilyName = "Beta", Category = FontCategory.SansSerif, Weight = 400, Scripts = "Latin" };
        var matches = FontSimilarityEngine.FindSimilar(t, [t, c], topK: 5);
        Assert.Single(matches);
        Assert.Equal("Beta", matches[0].Face.FamilyName);
    }
}
