using System.Buffers.Binary;
using System.IO.Compression;

namespace JasbyteArchive.Api.Domain;

internal static class ClipboardPng
{
    public const int MaxBytes = 8 * 1024 * 1024;

    public static ArchiveError TooLarge() => new(413, "IMAGE_TOO_LARGE", "이미지는 8 MiB까지 저장할 수 있습니다.");
    public static ArchiveError Invalid() => new(422, "INVALID_IMAGE", "PNG 형식과 이미지 크기를 확인하세요.");

    // 입력은 편집기의 캔버스에서 만든 정적 PNG다. 파일명이나 요청 MIME만 신뢰하지 않는다.
    public static void Validate(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxBytes) throw TooLarge();
        if (bytes.Length < 57 || bytes[0] != 0x89 || !bytes[1..].StartsWith("PNG\r\n\u001a\n"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]) != 13 || !bytes[12..16].SequenceEqual("IHDR"u8))
            throw Invalid();
        uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]);
        if (width is 0 or > 8192 || height is 0 or > 8192 || width * height > 16777216 ||
            bytes[24] != 8 || bytes[25] is not (2 or 4 or 6) || bytes[26] != 0 || bytes[27] != 0 || bytes[28] != 0)
            throw Invalid();

        var chunks = bytes[33..];
        bool hasData = false;
        while (chunks.Length >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(chunks);
            if (length > chunks.Length - 12) throw Invalid();
            var type = chunks[4..8];
            if (type.SequenceEqual("IEND"u8))
            {
                if (hasData && length == 0 && chunks.Length == 12 &&
                    BinaryPrimitives.ReadUInt32BigEndian(chunks[8..]) == 0xae426082) return;
                throw Invalid();
            }
            if (type.SequenceEqual("IDAT"u8)) hasData |= length != 0;
            else if (type[0] < 'a' || type.SequenceEqual("acTL"u8)) throw Invalid();
            chunks = chunks[((int)length + 12)..];
        }
        throw Invalid();
    }
    // Rebuild only the pixel stream, excluding ancillary chunks and trailing compressed data.
    public static byte[] PublicCopy(byte[] bytes)
    {
        ArchiveMetrics.PublicCopies.Add(1);
        Validate(bytes);
        using var compressed = new MemoryStream();
        for (int offset = 8; offset < bytes.Length;)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset));
            var chunk = bytes.AsSpan(offset + 4, size + 4);
            if (Crc(chunk) != BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(offset + size + 8))) throw Invalid();
            if (chunk.StartsWith("IDAT"u8)) compressed.Write(chunk[4..]);
            if (chunk.StartsWith("tRNS"u8)) throw Invalid();
            offset += size + 12;
        }
        compressed.Position = 0;
        int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
        var row = new byte[1 + width * (bytes[25] switch { 2 => 3, 4 => 2, _ => 4 })];
        using var output = new MemoryStream();
        output.Write(bytes, 0, 33);
        output.Write(new byte[4]);
        output.Write("IDAT"u8);
        try
        {
            using var reader = new ZLibStream(compressed, CompressionMode.Decompress);
            using var writer = new ZLibStream(output, CompressionLevel.Fastest, true);
            for (int y = 0; y < height; y++)
            {
                reader.ReadExactly(row);
                if (row[0] > 4) throw Invalid();
                writer.Write(row);
                if (output.Length > MaxBytes) throw TooLarge();
            }
            if (reader.ReadByte() != -1) throw Invalid();
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException) { throw Invalid(); }
        int length = (int)output.Length;
        output.Write(new byte[4]);
        output.Write(bytes.AsSpan(bytes.Length - 12));
        var result = output.ToArray();
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(33), length - 41);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(length), Crc(result.AsSpan(37, length - 37)));
        Validate(result);
        return result;
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0);
        }
        return ~crc;
    }
}
