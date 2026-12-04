using System.Text;
using ZhiTi.Core.Models;

namespace ZhiTi.OpenType.Tables;

public sealed record HeadTableInfo(
    ushort UnitsPerEm,
    uint CheckSumAdjustment,
    ushort MacStyle,
    DateTimeOffset CreatedUtc,
    DateTimeOffset ModifiedUtc);

public sealed record HheaTableInfo(short Ascender, short Descender, short LineGap);

public sealed record Os2TableInfo(
    ushort Version,
    int WeightClass,
    int WidthClass,
    ushort FsType,
    ushort FamilyClass,
    byte[] Panose,
    string VendorId,
    ushort FsSelection,
    uint UnicodeRange1,
    uint UnicodeRange2,
    uint UnicodeRange3,
    uint UnicodeRange4);

public sealed record PostTableInfo(bool IsFixedPitch, double ItalicAngle);

public static class CoreTablesParser
{
    private static readonly DateTimeOffset MacEpoch = new(1904, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static HeadTableInfo? ReadHead(ReadOnlySpan<byte> table)
    {
        if (table.Length < 54) return null;
        uint checkSumAdj = table.U32(8);
        ushort unitsPerEm = table.U16(18);
        long createdSec = ((long)table.I32(20) << 32) | table.U32(24);
        long modifiedSec = ((long)table.I32(28) << 32) | table.U32(32);
        ushort macStyle = table.U16(44);

        return new HeadTableInfo(
            unitsPerEm,
            checkSumAdj,
            macStyle,
            SafeMacDate(createdSec),
            SafeMacDate(modifiedSec));
    }

    private static DateTimeOffset SafeMacDate(long seconds)
    {
        if (seconds <= 0 || seconds > 6_000_000_000L) return DateTimeOffset.MinValue;
        try { return MacEpoch.AddSeconds(seconds); }
        catch { return DateTimeOffset.MinValue; }
    }

    public static HheaTableInfo? ReadHhea(ReadOnlySpan<byte> table)
    {
        if (table.Length < 10) return null;
        return new HheaTableInfo(table.I16(4), table.I16(6), table.I16(8));
    }

    public static int ReadMaxpGlyphCount(ReadOnlySpan<byte> table) =>
        table.Length >= 6 ? table.U16(4) : 0;

    public static Os2TableInfo? ReadOs2(ReadOnlySpan<byte> table)
    {
        if (table.Length < 68) return null;
        ushort version = table.U16(0);
        int weight = table.U16(4);
        int width = table.U16(6);
        ushort fsType = table.U16(8);
        ushort familyClass = table.U16(30);
        byte[] panose = table.Slice(32, 10).ToArray();
        uint u1 = table.U32(42);
        uint u2 = table.U32(46);
        uint u3 = table.U32(50);
        uint u4 = table.U32(54);
        string vendId = CleanAscii(table.Slice(58, 4));
        ushort fsSelection = table.U16(62);

        return new Os2TableInfo(version, weight, width, fsType, familyClass, panose, vendId, fsSelection, u1, u2, u3, u4);
    }

    public static PostTableInfo? ReadPost(ReadOnlySpan<byte> table)
    {
        if (table.Length < 16) return null;
        double italicAngle = table.Fixed1616(4);
        uint isFixedPitch = table.U32(12);
        return new PostTableInfo(isFixedPitch != 0, italicAngle);
    }

    public static List<VariableAxisInfo> ReadFvar(ReadOnlySpan<byte> table, IReadOnlyList<NameEntry> names)
    {
        var axes = new List<VariableAxisInfo>();
        if (table.Length < 16) return axes;

        int axesArrayOffset = table.U16(4);
        int axisCount = table.U16(8);
        int axisSize = table.U16(10);
        if (axisSize < 20 || axisCount > 64) return axes;

        for (int i = 0; i < axisCount; i++)
        {
            int p = axesArrayOffset + i * axisSize;
            if (p + 20 > table.Length) break;

            string tag = table.Tag(p);
            double minVal = table.Fixed1616(p + 4);
            double defVal = table.Fixed1616(p + 8);
            double maxVal = table.Fixed1616(p + 12);
            ushort axisNameId = table.U16(p + 18);
            string axisName = names.BestByNameId(axisNameId) ?? tag;

            axes.Add(new VariableAxisInfo(tag, axisName, Math.Round(minVal, 2), Math.Round(defVal, 2), Math.Round(maxVal, 2)));
        }
        return axes;
    }

    /// <summary>
    /// Extracts unique OpenType layout feature tags (e.g. liga, kern, smcp, ss01, vert) and script tags from GSUB / GPOS tables.
    /// </summary>
    public static (HashSet<string> Scripts, HashSet<string> Features) ReadLayoutTags(ReadOnlySpan<byte> table)
    {
        var scripts = new HashSet<string>(StringComparer.Ordinal);
        var features = new HashSet<string>(StringComparer.Ordinal);
        if (table.Length < 10) return (scripts, features);

        int scriptListOffset = table.U16(4);
        int featureListOffset = table.U16(6);

        if (scriptListOffset > 0 && scriptListOffset + 2 <= table.Length)
        {
            int scriptCount = table.U16(scriptListOffset);
            for (int i = 0; i < scriptCount && i < 256; i++)
            {
                int p = scriptListOffset + 2 + i * 6;
                if (p + 6 > table.Length) break;
                string tag = CleanAscii(table.Slice(p, 4));
                if (tag.Length > 0) scripts.Add(tag);
            }
        }

        if (featureListOffset > 0 && featureListOffset + 2 <= table.Length)
        {
            int featureCount = table.U16(featureListOffset);
            for (int i = 0; i < featureCount && i < 1024; i++)
            {
                int p = featureListOffset + 2 + i * 6;
                if (p + 6 > table.Length) break;
                string tag = CleanAscii(table.Slice(p, 4));
                if (tag.Length > 0) features.Add(tag);
            }
        }

        return (scripts, features);
    }

    public static bool IsColorFont(IReadOnlyDictionary<string, TableRecord> tables) =>
        tables.ContainsKey("COLR") || tables.ContainsKey("SVG ") || tables.ContainsKey("sbix") || tables.ContainsKey("CBDT");

    private static string CleanAscii(ReadOnlySpan<byte> raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (byte b in raw)
        {
            if (b is >= 0x20 and <= 0x7E) sb.Append((char)b);
        }
        return sb.ToString().Trim();
    }
}
