using ZhiTi.Core.Models;
using ZhiTi.OpenType.Tables;

namespace ZhiTi.OpenType;

/// <summary>
/// OpenType/TrueType 二进制写入与重建引擎：
/// 支持修改 name 表与 OS/2 fsType，按 OpenType 规范对所有表按 Tag 排序、4 字节零填充对齐，
/// 自动重算每张表校验和及 head.checkSumAdjustment；同时支持将 TTC/OTC 集合拆包为独立 TTF/OTF 文件。
/// </summary>
public static class OpenTypeWriter
{
    public static byte[] EditSingleFace(
        ReadOnlySpan<byte> sourceFontBytes,
        int faceIndex,
        IReadOnlyDictionary<NameId, string>? updatedNames = null,
        ushort? newFsType = null,
        ushort languageId = NameTableParser.LangEnUs,
        bool alsoUpdateChinese = false,
        string? chineseFamilyName = null,
        string? chineseFullName = null)
    {
        ReadOnlySpan<byte> sfnt = sourceFontBytes;
        byte[]? unwrapped = null;
        if (sfnt.IsWoff1)
        {
            unwrapped = SfntReader.UnwrapWoff1ToSfnt(sourceFontBytes);
            sfnt = unwrapped;
        }
        else if (sfnt.IsWoff2)
        {
            throw new InvalidFontException("暂不支持直接编辑 WOFF2 压缩字体。");
        }

        var offsets = SfntReader.ReadCollectionOffsets(sfnt);
        if (faceIndex < 0 || faceIndex >= offsets.Count)
            throw new InvalidFontException($"Face index {faceIndex} 超出范围 (共 {offsets.Count} 个字面)。");

        var dir = SfntReader.ReadTableDirectory(sfnt, offsets[faceIndex]);
        var tableData = new Dictionary<string, byte[]>(dir.Tables.Count, StringComparer.Ordinal);
        foreach (var (tag, rec) in dir.Tables)
        {
            tableData[tag] = SfntReader.SliceTable(sfnt, rec).ToArray();
        }

        // 1. Apply name table updates
        if ((updatedNames is { Count: > 0 } || alsoUpdateChinese) && tableData.TryGetValue("name", out var oldNameBytes))
        {
            var entries = NameTableParser.Read(oldNameBytes);
            if (updatedNames is not null)
            {
                foreach (var (nameId, val) in updatedNames)
                {
                    UpsertNameEntry(entries, 3, 1, languageId, nameId, val);
                    // Also keep Mac Roman entry in sync if ASCII
                    if (val.All(c => c < 0x80))
                    {
                        UpsertNameEntry(entries, 1, 0, 0, nameId, val);
                    }
                }
            }

            if (alsoUpdateChinese)
            {
                if (!string.IsNullOrWhiteSpace(chineseFamilyName))
                {
                    UpsertNameEntry(entries, 3, 1, NameTableParser.LangZhCn, NameId.Family, chineseFamilyName);
                    UpsertNameEntry(entries, 3, 1, NameTableParser.LangZhCn, NameId.TypographicFamily, chineseFamilyName);
                }
                if (!string.IsNullOrWhiteSpace(chineseFullName))
                {
                    UpsertNameEntry(entries, 3, 1, NameTableParser.LangZhCn, NameId.FullName, chineseFullName);
                }
            }

            tableData["name"] = NameTableParser.Write(entries);
        }

        // 2. Apply OS/2 fsType update
        if (newFsType is { } fsType && tableData.TryGetValue("OS/2", out var os2Bytes) && os2Bytes.Length >= 10)
        {
            var clone = (byte[])os2Bytes.Clone();
            clone.AsSpan().WriteU16(8, fsType);
            tableData["OS/2"] = clone;
        }

        // 3. Remove digital signature table 'DSIG' if present (editing invalidates prior signature)
        tableData.Remove("DSIG");

        return AssembleSfnt(dir.SfntVersion, tableData);
    }

    public static IReadOnlyList<(string SuggestedFileName, byte[] Bytes)> UnpackCollection(ReadOnlySpan<byte> ttcBytes, string baseName)
    {
        if (!ttcBytes.IsTrueTypeCollection)
            throw new InvalidFontException("输入文件不是 TTC/OTC 字体集合。");

        var offsets = SfntReader.ReadCollectionOffsets(ttcBytes);
        var results = new List<(string, byte[])>(offsets.Count);

        for (int i = 0; i < offsets.Count; i++)
        {
            var dir = SfntReader.ReadTableDirectory(ttcBytes, offsets[i]);
            var tableData = new Dictionary<string, byte[]>(dir.Tables.Count, StringComparer.Ordinal);
            foreach (var (tag, rec) in dir.Tables)
            {
                tableData[tag] = SfntReader.SliceTable(ttcBytes, rec).ToArray();
            }

            string ext = dir.IsCff ? ".otf" : ".ttf";
            string faceLabel = $"{baseName}_face{i}";
            if (tableData.TryGetValue("name", out var nameBytes))
            {
                var names = NameTableParser.Read(nameBytes);
                string? ps = names.Best(NameId.PostScriptName, NameTableParser.LangEnUs) ?? names.Best(NameId.FullName);
                if (!string.IsNullOrWhiteSpace(ps))
                {
                    faceLabel = SanitizeFileName(ps);
                }
            }

            byte[] standalone = AssembleSfnt(dir.SfntVersion, tableData);
            results.Add(($"{faceLabel}{ext}", standalone));
        }

        return results;
    }

    public static byte[] AssembleSfnt(uint sfntVersion, IReadOnlyDictionary<string, byte[]> tables)
    {
        var sorted = tables.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        int numTables = sorted.Count;
        int headerLen = 12 + numTables * 16;

        int totalLen = headerLen;
        foreach (var (_, data) in sorted)
        {
            totalLen += (data.Length + 3) & ~3;
        }

        var output = new byte[totalLen];
        var span = output.AsSpan();
        span.WriteU32(0, sfntVersion);
        span.WriteU16(4, checked((ushort)numTables));
        SfntReader.WriteSearchRangeFields(span, numTables);

        int headOffset = -1;
        int writePos = headerLen;

        for (int i = 0; i < numTables; i++)
        {
            var (tag, raw) = sorted[i];
            byte[] dataToWrite = raw;

            if (tag == "head" && raw.Length >= 12)
            {
                // Zero out checkSumAdjustment before computing head table checksum and whole-font checksum
                dataToWrite = (byte[])raw.Clone();
                dataToWrite.AsSpan().WriteU32(8, 0);
                headOffset = writePos;
            }

            uint checksum = ((ReadOnlySpan<byte>)dataToWrite).CalcOpenTypeChecksum();
            int recPos = 12 + i * 16;
            span.WriteTag(recPos, tag);
            span.WriteU32(recPos + 4, checksum);
            span.WriteU32(recPos + 8, checked((uint)writePos));
            span.WriteU32(recPos + 12, checked((uint)dataToWrite.Length));

            dataToWrite.CopyTo(span.Slice(writePos, dataToWrite.Length));
            writePos += (dataToWrite.Length + 3) & ~3;
        }

        if (headOffset >= 0)
        {
            uint wholeChecksum = ((ReadOnlySpan<byte>)output).CalcOpenTypeChecksum();
            uint adjustment = unchecked(0xB1B0AFBAu - wholeChecksum);
            span.WriteU32(headOffset + 8, adjustment);
        }

        return output;
    }

    private static void UpsertNameEntry(List<NameEntry> entries, ushort platform, ushort encoding, ushort lang, NameId id, string value)
    {
        entries.RemoveAll(e => e.PlatformId == platform && e.EncodingId == encoding && e.LanguageId == lang && e.NameId == id);
        entries.Add(new NameEntry(platform, encoding, lang, id, value));
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
    }
}
