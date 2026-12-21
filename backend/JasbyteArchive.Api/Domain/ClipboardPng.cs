using System.Buffers.Binary;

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
}
