using System.IO.Compression;
using ZhiTi.Core.Models;

namespace ZhiTi.OpenType;

/// <summary>
/// 纯托管无损格式转换器：支持 TTF / OTF / TTC 单字面与 WOFF 1.0 网页字体双向转换（遵循 WOFF 1.0 压缩回退规范）。
/// </summary>
public static class WoffConverter
{
    private const uint WoffSignature = 0x774F4646; // 'wOFF'

    /// <summary>
    /// Converts a TTF or OTF font (or a specific face of a TTC/OTC) into a spec-compliant WOFF 1.0 file.
    /// </summary>
    public static byte[] ConvertSfntToWoff1(ReadOnlySpan<byte> sfntOrTtc, int faceIndex = 0)
    {
        ReadOnlySpan<byte> sfnt = sfntOrTtc;
        byte[]? unwrapped = null;
        if (sfnt.IsWoff1)
        {
            unwrapped = SfntReader.UnwrapWoff1ToSfnt(sfntOrTtc);
            sfnt = unwrapped;
        }
        else if (sfnt.IsWoff2)
        {
            throw new InvalidFontException("暂不支持将 WOFF2 转换为 WOFF 1.0。");
        }

        var offsets = SfntReader.ReadCollectionOffsets(sfnt);
        if (faceIndex < 0 || faceIndex >= offsets.Count)
            throw new InvalidFontException($"Face index {faceIndex} 超出范围。");

        var dir = SfntReader.ReadTableDirectory(sfnt, offsets[faceIndex]);
        var sorted = dir.Tables.Values.OrderBy(t => t.Tag, StringComparer.Ordinal).ToList();

        // Re-assemble clean sfnt first so checksums & head.checkSumAdjustment are guaranteed valid
        var rawTableDict = new Dictionary<string, byte[]>(sorted.Count, StringComparer.Ordinal);
        foreach (var rec in sorted)
        {
            rawTableDict[rec.Tag] = SfntReader.SliceTable(sfnt, rec).ToArray();
        }
        byte[] cleanSfnt = OpenTypeWriter.AssembleSfnt(dir.SfntVersion, rawTableDict);
        var cleanDir = SfntReader.ReadTableDirectory(cleanSfnt, 0);
        var cleanSorted = cleanDir.Tables.Values.OrderBy(t => t.Tag, StringComparer.Ordinal).ToList();

        ushort majorVersion = 1, minorVersion = 0;
        if (cleanDir.Tables.TryGetValue("head", out var headRec) && headRec.Length >= 8)
        {
            var hs = SfntReader.SliceTable(cleanSfnt, headRec);
            majorVersion = hs.U16(4);
            minorVersion = hs.U16(6);
        }

        var compressedEntries = new List<(string Tag, uint OrigLen, uint Checksum, byte[] Payload)>(cleanSorted.Count);
        int headerAndDirSize = 44 + cleanSorted.Count * 20;
        long woffTotalLen = headerAndDirSize;

        foreach (var rec in cleanSorted)
        {
            byte[] orig = SfntReader.SliceTable(cleanSfnt, rec).ToArray();
            byte[] comp = CompressZlib(orig);
            // WOFF 1.0 spec: store compressed only if strictly smaller than original
            byte[] payload = comp.Length < orig.Length ? comp : orig;
            compressedEntries.Add((rec.Tag, rec.Length, rec.Checksum, payload));
            woffTotalLen += (payload.Length + 3) & ~3;
        }

        var output = new byte[woffTotalLen];
        var span = output.AsSpan();

        // WOFF 1.0 44-byte Header
        span.WriteU32(0, WoffSignature);
        span.WriteU32(4, cleanDir.SfntVersion);
        span.WriteU32(8, checked((uint)woffTotalLen));
        span.WriteU16(12, checked((ushort)cleanSorted.Count));
        span.WriteU16(14, 0); // reserved
        span.WriteU32(16, checked((uint)cleanSfnt.Length)); // totalSfntSize
        span.WriteU16(20, majorVersion);
        span.WriteU16(22, minorVersion);
        // metaOffset..privLength (bytes 24..43) remain 0

        int dataPos = headerAndDirSize;
        for (int i = 0; i < compressedEntries.Count; i++)
        {
            var (tag, origLen, checksum, payload) = compressedEntries[i];
            int p = 44 + i * 20;
            span.WriteTag(p, tag);
            span.WriteU32(p + 4, checked((uint)dataPos));
            span.WriteU32(p + 8, checked((uint)payload.Length));
            span.WriteU32(p + 12, origLen);
            span.WriteU32(p + 16, checksum);

            payload.CopyTo(span.Slice(dataPos, payload.Length));
            dataPos += (payload.Length + 3) & ~3;
        }

        return output;
    }

    /// <summary>
    /// Converts a WOFF 1.0 webfont back into a standard installable TTF or OTF binary with verified checksums.
    /// </summary>
    public static (byte[] SfntBytes, string Extension) ConvertWoff1ToSfnt(ReadOnlySpan<byte> woffBytes)
    {
        byte[] rawSfnt = SfntReader.UnwrapWoff1ToSfnt(woffBytes);
        var dir = SfntReader.ReadTableDirectory(rawSfnt, 0);
        var tables = new Dictionary<string, byte[]>(dir.Tables.Count, StringComparer.Ordinal);
        foreach (var (tag, rec) in dir.Tables)
        {
            tables[tag] = SfntReader.SliceTable(rawSfnt, rec).ToArray();
        }
        byte[] clean = OpenTypeWriter.AssembleSfnt(dir.SfntVersion, tables);
        return (clean, dir.IsCff ? ".otf" : ".ttf");
    }

    private static byte[] CompressZlib(byte[] input)
    {
        using var ms = new MemoryStream(input.Length);
        using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            z.Write(input, 0, input.Length);
        }
        return ms.ToArray();
    }
}
