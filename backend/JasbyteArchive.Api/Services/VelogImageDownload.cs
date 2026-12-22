using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using JasbyteArchive.Api.Domain;

namespace JasbyteArchive.Api.Services;

internal delegate Task<(byte[] Data,string Type)> GetImage(string url,Action<int> count,CancellationToken token);

internal static class VelogImageDownload
{
    internal static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (b.Length == 16)
            return (b[0] & 0xe0) == 0x20 && address.ScopeId == 0 &&
                !(b[0] == 0x20 && (b[1] == 2 || b[1] == 1 && (b[2] < 2 || b[2] == 0xd && b[3] == 0xb8))) &&
                !(b[0] == 0x3f && (b[1] & 0xf0) == 0xf0);
        return b[0] switch
        {
            0 or 10 or 127 or >= 224 => false,
            100 when b[1] is >= 64 and < 128 => false,
            169 when b[1] == 254 => false,
            172 when b[1] is >= 16 and < 32 => false,
            192 when b[1] is 0 or 168 || b[1] == 88 && b[2] == 99 => false,
            198 when b[1] is 18 or 19 || b[1] == 51 && b[2] == 100 => false,
            203 when b[1] == 0 && b[2] == 113 => false,
            _ => true
        };
    }

    private static ArchiveError Denied() => new(422,"IMAGE_ADDRESS","허용된 Velog 이미지 주소가 아닙니다.");
    private static ArchiveError FormatError() => new(422,"IMAGE_FORMAT","정적 PNG, JPEG, WebP 이미지인지 확인하세요.");

    internal static async Task<(byte[] Data,string Type)> ReadAsync(string url, Action<int> count,
        CancellationToken token, Func<string,CancellationToken,Task<IPAddress[]>>? resolve = null,
        HttpMessageHandler? testHandler = null)
    {
        if (!ImportPictures.Allowed(url)) throw Denied();
        var uri = new Uri(url);
        var ips = await (resolve == null ? Dns.GetHostAddressesAsync(uri.Host,token) : resolve(uri.Host,token));
        if (ips.Length == 0 || !ips.All(PublicAddress)) throw Denied();
        var ip = ips.FirstOrDefault(x=>x.AddressFamily == AddressFamily.InterNetwork) ?? ips[0];
        using var client = new HttpClient(testHandler ?? new SocketsHttpHandler
        {
            UseCookies = false, UseProxy = false, AllowAutoRedirect = false,
            ActivityHeadersPropagator = null, MaxResponseHeadersLength = 32,
            ConnectCallback = async (ctx, cancellation) =>
            {
                if (ctx.DnsEndPoint.Host != uri.Host || ctx.DnsEndPoint.Port != 443) throw Denied();
                var socket = new Socket(ip.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(ip,443),cancellation);
                    return new NetworkStream(socket,ownsSocket:true);
                }
                catch { socket.Dispose(); throw; }
            }
        },disposeHandler:testHandler == null);
        using var response = await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new ArchiveError(502,"IMAGE_REMOTE","이미지를 받을 수 없습니다. 주소와 공개 상태를 확인하세요.");
        var headers = response.Content.Headers;
        if (headers.ContentLength > ClipboardPng.MaxBytes) throw ClipboardPng.TooLarge();
        var type = headers.ContentType?.MediaType?.ToLowerInvariant();
        if (type is not ("image/png" or "image/jpeg" or "image/webp") || headers.ContentEncoding.Count != 0)
            throw FormatError();
        using var output = new MemoryStream();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[32768];
        int n;
        while ((n = await input.ReadAsync(buffer,token)) > 0)
        {
            count(n);
            if (output.Length+n > ClipboardPng.MaxBytes) throw ClipboardPng.TooLarge();
            output.Write(buffer,0,n);
        }
        var bytes = output.ToArray();
        Validate(bytes,type);
        return (bytes,type);
    }

    // Bound dimensions before sending binary data to the browser decoder. Full pixel decoding
    // and canvas re-encoding are required before a PNG can enter the existing image store.
    internal static void Validate(ReadOnlySpan<byte> bytes,string type)
    {
        static void Size(uint w,uint h)
        {
            if (w == 0 || h == 0 || w > 8192 || h > 8192 || w*h > 16777216) throw FormatError();
        }
        if (bytes.Length < 24) throw FormatError();
        if (type == "image/png" && bytes[0]==137 && bytes[1..8].SequenceEqual("PNG\r\n\u001a\n"u8)
            && bytes[8..16].SequenceEqual("\0\0\0\rIHDR"u8))
        {
            Size(BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]),BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]));
            bool data = false;
            for(int i=8; i<=bytes.Length-12;)
            {
                var length = BinaryPrimitives.ReadUInt32BigEndian(bytes[i..]);
                var name = bytes.Slice(i+4,4);
                if(length > bytes.Length-i-12 || name.SequenceEqual("acTL"u8)) throw FormatError();
                if(name.SequenceEqual("IDAT"u8)) data = true;
                if(name.SequenceEqual("IEND"u8) && length==0 && i+12==bytes.Length && data) return;
                i+=12+(int)length;
            }
        }
        if (type == "image/jpeg" && bytes[0]==255 && bytes[1]==216 && bytes[^2]==255 && bytes[^1]==217)
        {
            for(int i=2;i<=bytes.Length-10 && bytes[i]==255;)
            {
                int marker=bytes[i+1];
                if (marker==255) { i++; continue; }
                int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i+2)..]);
                if (length<2 || length>bytes.Length-i-2 || marker==218) throw FormatError();
                if(marker is 192 or 193 or 194 && length>=8)
                {
                    Size(BinaryPrimitives.ReadUInt16BigEndian(bytes[(i+7)..]),BinaryPrimitives.ReadUInt16BigEndian(bytes[(i+5)..]));
                    return;
                }
                i+=length+2;
            }
        }
        if (type == "image/webp" && bytes.StartsWith("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..])==bytes.Length-8)
        {
            bool found = false;
            for(int i=12;i<=bytes.Length-8;)
            {
                var name=bytes.Slice(i,4);
                uint length=BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i+4)..]);
                if(length>bytes.Length-i-8 || name.SequenceEqual("ANIM"u8) || name.SequenceEqual("ANMF"u8)) throw FormatError();
                var data=bytes.Slice(i+8,(int)length);
                if(name.SequenceEqual("VP8X"u8))
                {
                    if(length!=10 || (data[0]&2)!=0) throw FormatError();
                    Size(1+Read24(data[4..]),1+Read24(data[7..]));
                }
                if(name.SequenceEqual("VP8 "u8) && length>=10)
                {
                    Size(BinaryPrimitives.ReadUInt16LittleEndian(data[6..])&16383u,BinaryPrimitives.ReadUInt16LittleEndian(data[8..])&16383u);
                    found=true;
                }
                if(name.SequenceEqual("VP8L"u8) && length>=5 && data[0]==47)
                {
                    uint bits=BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
                    Size((bits&16383)+1,((bits>>14)&16383)+1);
                    found=true;
                }
                i+=8+(int)length+(int)(length&1);
                if(i==bytes.Length && found) return;
            }
        }
        throw FormatError();
    }

    private static uint Read24(ReadOnlySpan<byte> bytes) => (uint)(bytes[0] | bytes[1]<<8 | bytes[2]<<16);
}
