using System.Buffers.Binary;
using System.Text;

namespace ZhiTi.OpenType;

/// <summary>
/// 基于 C# 14 扩展成员（extension members）实现的 OpenType 大端二进制安全读写与校验和计算工具。
/// </summary>
public static class FontSpanExtensions
{
    extension(ReadOnlySpan<byte> data)
    {
        public ushort U16(int offset) => BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        public short I16(int offset) => BinaryPrimitives.ReadInt16BigEndian(data.Slice(offset, 2));
        public uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
        public int I32(int offset) => BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));
        public double Fixed1616(int offset) => BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4)) / 65536.0;
        public string Tag(int offset) => Encoding.ASCII.GetString(data.Slice(offset, 4));

        public bool IsTrueTypeCollection => data.Length >= 4 && data[0] == (byte)'t' && data[1] == (byte)'t' && data[2] == (byte)'c' && data[3] == (byte)'f';
        public bool IsWoff1 => data.Length >= 4 && data[0] == (byte)'w' && data[1] == (byte)'O' && data[2] == (byte)'F' && data[3] == (byte)'F';
        public bool IsWoff2 => data.Length >= 4 && data[0] == (byte)'w' && data[1] == (byte)'O' && data[2] == (byte)'F' && data[3] == (byte)'2';

        public uint CalcOpenTypeChecksum()
        {
            uint sum = 0;
            int fullWords = data.Length / 4;
            for (int i = 0; i < fullWords; i++)
            {
                sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i * 4, 4)));
            }
            int rem = data.Length % 4;
            if (rem > 0)
            {
                uint tail = 0;
                for (int i = 0; i < rem; i++)
                {
                    tail |= (uint)data[fullWords * 4 + i] << (24 - i * 8);
                }
                sum = unchecked(sum + tail);
            }
            return sum;
        }
    }

    extension(Span<byte> data)
    {
        public void WriteU16(int offset, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(data.Slice(offset, 2), value);
        public void WriteI16(int offset, short value) => BinaryPrimitives.WriteInt16BigEndian(data.Slice(offset, 2), value);
        public void WriteU32(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(data.Slice(offset, 4), value);
        public void WriteTag(int offset, string tag)
        {
            for (int i = 0; i < 4; i++)
            {
                data[offset + i] = i < tag.Length ? (byte)tag[i] : (byte)' ';
            }
        }
    }
}

/// <summary>
/// 纯托管 Macintosh Roman（Platform 1, Encoding 0）字符串解码器，无需额外注册旧版代码页提供程序。
/// </summary>
public static class MacRomanDecoder
{
    private static readonly char[] HighChars =
    [
        '\u00C4','\u00C5','\u00C7','\u00C9','\u00D1','\u00D6','\u00DC','\u00E1',
        '\u00E0','\u00E2','\u00E4','\u00E3','\u00E5','\u00E7','\u00E9','\u00E8',
        '\u00EA','\u00EB','\u00ED','\u00EC','\u00EE','\u00EF','\u00F1','\u00F3',
        '\u00F2','\u00F4','\u00F6','\u00F5','\u00FA','\u00F9','\u00FB','\u00FC',
        '\u2020','\u00B0','\u00A2','\u00A3','\u00A7','\u2022','\u00B6','\u00DF',
        '\u00AE','\u00A9','\u2122','\u00B4','\u00A8','\u2260','\u00C6','\u00D8',
        '\u221E','\u00B1','\u2264','\u2265','\u00A5','\u00B5','\u2202','\u2211',
        '\u220F','\u03C0','\u222B','\u00AA','\u00BA','\u03A9','\u00E6','\u00F8',
        '\u00BF','\u00A1','\u00AC','\u221A','\u0192','\u2248','\u2206','\u00AB',
        '\u00BB','\u2026','\u00A0','\u00C0','\u00C3','\u00D5','\u0152','\u0153',
        '\u2013','\u2014','\u201C','\u201D','\u2018','\u2019','\u00F7','\u25CA',
        '\u00FF','\u0178','\u2044','\u20AC','\u2039','\u203A','\uFB01','\uFB02',
        '\u2021','\u00B7','\u201A','\u201E','\u2030','\u00C2','\u00CA','\u00C1',
        '\u00CB','\u00C8','\u00CD','\u00CE','\u00CF','\u00CC','\u00D3','\u00D4',
        '\uF8FF','\u00D2','\u00DA','\u00DB','\u00D9','\u0131','\u02C6','\u02DC',
        '\u00AF','\u02D8','\u02D9','\u02DA','\u00B8','\u02DD','\u02DB','\u02C7',
    ];

    public static string GetString(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return string.Empty;
        return string.Create(bytes.Length, bytes, static (chars, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                byte b = src[i];
                chars[i] = b < 0x80 ? (char)b : HighChars[b - 0x80];
            }
        });
    }
}
