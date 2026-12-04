using System.Text;
using ZhiTi.Core.Models;

namespace ZhiTi.OpenType.Tables;

public static class NameTableParser
{
    public const ushort LangZhCn = 0x0804;
    public const ushort LangZhTw = 0x0404;
    public const ushort LangEnUs = 0x0409;

    public static List<NameEntry> Read(ReadOnlySpan<byte> table)
    {
        if (table.Length < 6) return [];

        int count = table.U16(2);
        int storageOffset = table.U16(4);
        if (storageOffset > table.Length) return [];

        var list = new List<NameEntry>(Math.Min(count, 256));
        for (int i = 0; i < count; i++)
        {
            int p = 6 + i * 12;
            if (p + 12 > table.Length) break;

            ushort platformId = table.U16(p);
            ushort encodingId = table.U16(p + 2);
            ushort languageId = table.U16(p + 4);
            var nameId = (NameId)table.U16(p + 6);
            int length = table.U16(p + 8);
            int stringOffset = storageOffset + table.U16(p + 10);

            if (stringOffset < 0 || stringOffset + length > table.Length)
                continue;

            var raw = table.Slice(stringOffset, length);
            string? value = DecodeString(platformId, encodingId, raw);
            if (value is not null)
            {
                list.Add(new NameEntry(platformId, encodingId, languageId, nameId, value));
            }
        }
        return list;
    }

    private static string? DecodeString(ushort platformId, ushort encodingId, ReadOnlySpan<byte> raw) =>
        (platformId, encodingId) switch
        {
            (0, _) => Encoding.BigEndianUnicode.GetString(raw),
            (3, 0 or 1 or 10) => Encoding.BigEndianUnicode.GetString(raw),
            (1, 0) => MacRomanDecoder.GetString(raw),
            _ => null,
        };

    public static string? Best(this IReadOnlyList<NameEntry> entries, NameId id, ushort preferredLang = LangZhCn)
    {
        string? bestWin = entries
            .Where(n => n.NameId == id && n.PlatformId == 3 && !string.IsNullOrWhiteSpace(n.Value))
            .OrderBy(n => n.LanguageId == preferredLang ? 0 : n.LanguageId == LangEnUs ? 1 : n.LanguageId == LangZhTw ? 2 : 3)
            .Select(n => n.Value.Trim())
            .FirstOrDefault();

        if (bestWin is not null) return bestWin;

        return entries
            .Where(n => n.NameId == id && !string.IsNullOrWhiteSpace(n.Value))
            .OrderBy(n => n.PlatformId == 0 ? 0 : 1)
            .Select(n => n.Value.Trim())
            .FirstOrDefault();
    }

    public static string? BestByNameId(this IReadOnlyList<NameEntry> entries, ushort rawNameId, ushort preferredLang = LangZhCn) =>
        entries.Best((NameId)rawNameId, preferredLang);

    /// <summary>
    /// Serializes a list of NameEntry records into a spec-compliant Format 0 OpenType 'name' table.
    /// Records are sorted by (PlatformId, EncodingId, LanguageId, NameId) with deduplicated string storage.
    /// </summary>
    public static byte[] Write(IEnumerable<NameEntry> entries)
    {
        var encoded = new List<(ushort Platform, ushort Encoding, ushort Lang, ushort Id, byte[] Bytes)>();
        foreach (var e in entries)
        {
            byte[]? raw = (e.PlatformId, e.EncodingId) switch
            {
                (0, _) or (3, 0 or 1 or 10) => Encoding.BigEndianUnicode.GetBytes(e.Value),
                (1, 0) => Encoding.Latin1.GetBytes(e.Value),
                _ => null,
            };
            if (raw is not null)
            {
                encoded.Add((e.PlatformId, e.EncodingId, e.LanguageId, (ushort)e.NameId, raw));
            }
        }

        // Deduplicate by composite key, keeping last (updated) entry, then sort per OpenType spec
        var dedup = new Dictionary<(ushort, ushort, ushort, ushort), byte[]>();
        foreach (var item in encoded)
        {
            dedup[(item.Platform, item.Encoding, item.Lang, item.Id)] = item.Bytes;
        }

        var sorted = dedup
            .OrderBy(kv => kv.Key.Item1)
            .ThenBy(kv => kv.Key.Item2)
            .ThenBy(kv => kv.Key.Item3)
            .ThenBy(kv => kv.Key.Item4)
            .ToList();

        int count = sorted.Count;
        int storageOffset = 6 + count * 12;

        using var stringPool = new MemoryStream();
        var recordMeta = new List<((ushort P, ushort E, ushort L, ushort N) Key, ushort Len, ushort Off)>(count);

        foreach (var (key, bytes) in sorted)
        {
            ushort off = checked((ushort)stringPool.Position);
            ushort len = checked((ushort)bytes.Length);
            stringPool.Write(bytes, 0, bytes.Length);
            recordMeta.Add((key, len, off));
        }

        var poolBytes = stringPool.ToArray();
        var result = new byte[storageOffset + poolBytes.Length];
        var span = result.AsSpan();
        span.WriteU16(0, 0); // format 0
        span.WriteU16(2, checked((ushort)count));
        span.WriteU16(4, checked((ushort)storageOffset));

        for (int i = 0; i < count; i++)
        {
            var (key, len, off) = recordMeta[i];
            int p = 6 + i * 12;
            span.WriteU16(p, key.P);
            span.WriteU16(p + 2, key.E);
            span.WriteU16(p + 4, key.L);
            span.WriteU16(p + 6, key.N);
            span.WriteU16(p + 8, len);
            span.WriteU16(p + 10, off);
        }

        poolBytes.CopyTo(span.Slice(storageOffset));
        return result;
    }
}
