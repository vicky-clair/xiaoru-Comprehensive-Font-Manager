using System.IO.Compression;
using ZhiTi.Core.Models;

namespace ZhiTi.OpenType;

/// <summary>OpenType/TrueType 表目录条目（4 字符标签、校验和、文件偏移、字节长度）。</summary>
public readonly record struct TableRecord(string Tag, uint Checksum, uint Offset, uint Length);

/// <summary>单个字面（Face）的 sfnt 表目录解析结果。</summary>
public sealed record SfntFaceDirectory(
    uint SfntVersion,
    int FaceOffset,
    IReadOnlyDictionary<string, TableRecord> Tables)
{
    public bool IsCff => SfntVersion == 0x4F54544F || Tables.ContainsKey("CFF ") || Tables.ContainsKey("CFF2");
}

/// <summary>
/// sfnt 容器读取器：识别 TTF / OTF / TTC / OTC / WOFF / WOFF2 格式，解包 WOFF 1.0，并安全读取表目录。
/// </summary>
public static class SfntReader
{
    public const uint SfntTrueType = 0x00010000;
    public const uint SfntOpenTypeCff = 0x4F54544F; // 'OTTO'
    public const uint SfntAppleTrue = 0x74727565;   // 'true'

    public static bool IsValidSfntVersion(uint v) =>
        v is SfntTrueType or SfntOpenTypeCff or SfntAppleTrue;

    public static FontFormat DetectFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12) return FontFormat.Unknown;
        if (data.IsWoff1) return FontFormat.Woff;
        if (data.IsWoff2) return FontFormat.Woff2;
        if (data.IsTrueTypeCollection)
        {
            if (data.Length >= 16)
            {
                uint firstOffset = data.U32(12);
                if (firstOffset + 4 <= (uint)data.Length && data.U32((int)firstOffset) == SfntOpenTypeCff)
                    return FontFormat.OpenTypeCollection;
            }
            return FontFormat.TrueTypeCollection;
        }
        uint sfnt = data.U32(0);
        return sfnt switch
        {
            SfntOpenTypeCff => FontFormat.OpenTypeCff,
            SfntTrueType or SfntAppleTrue => FontFormat.TrueType,
            _ => FontFormat.Unknown,
        };
    }

    /// <summary>单个 WOFF 1.0 表的解压安全上限（64 MB）。</summary>
    public const long MaxWoffSingleTableBytes = 64L * 1024 * 1024;
    /// <summary>整个 WOFF 1.0 解包后的累计 sfnt 安全上限（256 MB，防范多表压缩炸弹 OOM）。</summary>
    public const long MaxWoffUncompressedTotalBytes = 256L * 1024 * 1024;

    /// <summary>
    /// 解包 WOFF 1.0 容器为内存 sfnt 字节流：先汇总校验全部表头与累计解压总量，再按流式限额解压，杜绝压缩炸弹与恶意 origLen 预分配。
    /// </summary>
    public static byte[] UnwrapWoff1ToSfnt(ReadOnlySpan<byte> woff)
    {
        if (woff.Length < 44 || !woff.IsWoff1)
            throw new InvalidFontException("Not a valid WOFF 1.0 container.");

        uint flavor = woff.U32(4);
        int numTables = woff.U16(12);
        if (numTables is 0 or > 512)
            throw new InvalidFontException($"Invalid WOFF table count: {numTables}");

        int dirEnd = 44 + numTables * 20;
        if (dirEnd > woff.Length)
            throw new InvalidFontException("WOFF table directory exceeds file length.");

        // 第一阶段：先校验全部表头、偏移与累计解压总量，尚未分配任何表缓冲区
        var headers = new (string Tag, uint Offset, uint CompLen, uint OrigLen, uint Checksum)[numTables];
        long totalSfntLength = 12L + numTables * 16L;

        for (int i = 0; i < numTables; i++)
        {
            int p = 44 + i * 20;
            string tag = woff.Tag(p);
            uint offset = woff.U32(p + 4);
            uint compLen = woff.U32(p + 8);
            uint origLen = woff.U32(p + 12);
            uint origChecksum = woff.U32(p + 16);

            if ((ulong)offset + compLen > (ulong)woff.Length)
                throw new InvalidFontException($"WOFF table '{tag}' exceeds file length.");
            if (compLen > origLen)
                throw new InvalidFontException($"WOFF table '{tag}' compressed length ({compLen}) exceeds original length ({origLen}).");
            if (origLen > MaxWoffSingleTableBytes)
                throw new InvalidFontException($"WOFF table '{tag}' uncompressed size exceeds safety limit.");

            long paddedLen = ((long)origLen + 3L) & ~3L;
            totalSfntLength += paddedLen;
            if (totalSfntLength > MaxWoffUncompressedTotalBytes)
                throw new InvalidFontException($"WOFF cumulative uncompressed size ({totalSfntLength:N0} bytes) exceeds 256 MB safety limit.");

            headers[i] = (tag, offset, compLen, origLen, origChecksum);
        }

        // 第二阶段：安全流式解压并写入已验证容量的最终 sfnt 缓冲区（避免重复持有双份拷贝）
        var output = new byte[(int)totalSfntLength];
        var span = output.AsSpan();
        span.WriteU32(0, flavor);
        span.WriteU16(4, (ushort)numTables);
        WriteSearchRangeFields(span, numTables);

        int dataPos = 12 + numTables * 16;
        byte[] chunk = new byte[65536];
        for (int i = 0; i < headers.Length; i++)
        {
            var (tag, offset, compLen, origLen, checksum) = headers[i];
            int recPos = 12 + i * 16;
            span.WriteTag(recPos, tag);
            span.WriteU32(recPos + 4, checksum);
            span.WriteU32(recPos + 8, (uint)dataPos);
            span.WriteU32(recPos + 12, origLen);

            if (compLen < origLen)
            {
                using var ms = new MemoryStream(woff.Slice((int)offset, (int)compLen).ToArray(), writable: false);
                using var z = new ZLibStream(ms, CompressionMode.Decompress);
                int written = 0;
                while (written < (int)origLen)
                {
                    int toRead = Math.Min(chunk.Length, (int)origLen - written);
                    int n = z.Read(chunk, 0, toRead);
                    if (n == 0) break;
                    chunk.AsSpan(0, n).CopyTo(span.Slice(dataPos + written, n));
                    written += n;
                }
                if (written != (int)origLen)
                    throw new InvalidFontException($"WOFF table '{tag}' decompression truncated.");
                // 检查压缩流是否夹带超出声明 origLen 的额外数据
                if (z.Read(chunk, 0, 1) > 0)
                    throw new InvalidFontException($"WOFF table '{tag}' decompressed payload exceeds declared origLen.");
            }
            else
            {
                woff.Slice((int)offset, (int)origLen).CopyTo(span.Slice(dataPos, (int)origLen));
            }

            dataPos += ((int)origLen + 3) & ~3;
        }

        return output;
    }

    public static IReadOnlyList<int> ReadCollectionOffsets(ReadOnlySpan<byte> font)
    {
        if (!font.IsTrueTypeCollection) return [0];
        if (font.Length < 12) throw new InvalidFontException("Truncated TTC header.");

        uint numFonts = font.U32(8);
        if (numFonts is 0 or > 1024)
            throw new InvalidFontException($"Invalid TTC font count: {numFonts}");
        if (12 + (ulong)numFonts * 4 > (ulong)font.Length)
            throw new InvalidFontException("TTC offset table exceeds file bounds.");

        var offsets = new int[numFonts];
        for (int i = 0; i < numFonts; i++)
        {
            uint off = font.U32(12 + i * 4);
            if (off + 12 > (uint)font.Length)
                throw new InvalidFontException($"TTC face {i} offset {off} out of range.");
            offsets[i] = (int)off;
        }
        return offsets;
    }

    public static SfntFaceDirectory ReadTableDirectory(ReadOnlySpan<byte> font, int faceOffset = 0)
    {
        if (faceOffset < 0 || faceOffset + 12 > font.Length)
            throw new InvalidFontException("Sfnt offset table out of range.");

        var s = font[faceOffset..];
        uint sfntVersion = s.U32(0);
        if (!IsValidSfntVersion(sfntVersion))
            throw new InvalidFontException($"Unsupported sfnt signature: 0x{sfntVersion:X8}");

        int numTables = s.U16(4);
        if (numTables is 0 or > 512)
            throw new InvalidFontException($"Invalid numTables: {numTables}");
        if (12 + numTables * 16 > s.Length)
            throw new InvalidFontException("Table directory exceeds file length.");

        var tables = new Dictionary<string, TableRecord>(numTables, StringComparer.Ordinal);
        for (int i = 0; i < numTables; i++)
        {
            int p = 12 + i * 16;
            string tag = s.Tag(p);
            uint checksum = s.U32(p + 4);
            uint offset = s.U32(p + 8);
            uint length = s.U32(p + 12);

            if ((ulong)offset + length > (ulong)font.Length)
                throw new InvalidFontException($"Table '{tag}' (offset={offset}, len={length}) exceeds file size {font.Length}.");

            tables[tag] = new TableRecord(tag, checksum, offset, length);
        }

        return new SfntFaceDirectory(sfntVersion, faceOffset, tables);
    }

    public static ReadOnlySpan<byte> SliceTable(ReadOnlySpan<byte> font, TableRecord record) =>
        font.Slice((int)record.Offset, (int)record.Length);

    public static void WriteSearchRangeFields(Span<byte> header, int numTables)
    {
        int maxPower2 = 1;
        int entrySelector = 0;
        while (maxPower2 * 2 <= numTables)
        {
            maxPower2 *= 2;
            entrySelector++;
        }
        ushort searchRange = (ushort)(maxPower2 * 16);
        ushort rangeShift = (ushort)(numTables * 16 - searchRange);
        header.WriteU16(6, searchRange);
        header.WriteU16(8, (ushort)entrySelector);
        header.WriteU16(10, rangeShift);
    }
}
