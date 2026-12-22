using System.Net;
using System.Net.Http.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    private const string ImageUrl="https://velog.velcdn.com/images/example/post/a/image.png";
    private readonly ImageMock imagesMock = new();
    private sealed class ImageMock : HttpMessageHandler
    {
        public int Calls;
        public Task<(byte[],string)> ReadAsync(string url,Action<int> count,CancellationToken token) =>
            VelogImageDownload.ReadAsync(url,count,token,
                (_,_)=>Task.FromResult(new[]{IPAddress.Parse("93.184.216.34")}),this);
        public HttpStatusCode Status=HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Assert.Equal(ImageUrl,request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Empty(request.Headers);
            Interlocked.Increment(ref Calls);
            var content=new ByteArrayContent(Pixel());
            content.Headers.ContentType=new("image/png");
            return Task.FromResult(new HttpResponseMessage(Status){Content=content});
        }
    }

    [Fact]
    public async Task ImageSelectionIsBoundToInputSessionAndSingleUse()
    {
        var attempt_id=Guid.NewGuid();
        var body="😀\n\n<p align=\"center\">\n <img width='500' src=\""+ImageUrl+"\">\n</p>\n\n![b]("+ImageUrl+")\n\n![c](https://example.invalid/c)";
        var start = new {attempt_id,body};
        const string path="image-imports/";
        await Send("POST",path+"preview",start,403);
        await Login();
        var preview = await Send("POST",path+"preview",start);
        var rows = preview["items"]!.AsArray();
        Assert.Equal(3,rows.Count);
        Assert.Equal(body.IndexOf("<p",StringComparison.Ordinal),rows[0]!["start"]!.GetValue<int>());
        Assert.Equal("500px",rows[0]!["width"]!.ToString());
        var preview_id=preview["preview_id"]!.ToString();
        var occurrence_ids = new[]{1,2};
        await Send("POST",path+"prepare",new{attempt_id,body="changed",preview_id,occurrence_ids},409);
        await Send("POST",path+"prepare",new{attempt_id,body,preview_id,occurrence_ids=new[]{3}},422);
        var batch=await Send("POST",path+"prepare",new{attempt_id,body,preview_id,occurrence_ids});
        var batch_id=batch["batch_id"]!.ToString();
        var entry_id=Assert.Single(batch["entries"]!.AsArray())!["entry_id"]!.ToString();
        await Send("POST",path+"fetch",new{attempt_id,batch_id,entry_id},409);
        await Send("POST",path+"fetch",new{attempt_id,batch_id,entry_id=Guid.NewGuid(),confirmed=true},409);
        Assert.Equal(0,imagesMock.Calls);
        var input=new{attempt_id,batch_id,entry_id,confirmed=true};
        using var result=await client.PostAsJsonAsync(path+"fetch",input,Token);
        Assert.Equal(HttpStatusCode.OK,result.StatusCode);
        Assert.Equal(Pixel(),await result.Content.ReadAsByteArrayAsync(Token));
        await Send("POST",path+"fetch",input,409);
        Assert.Equal(1,imagesMock.Calls);
        Assert.False(Directory.Exists(Path.Join(root.FullName,"vault","jasbyte-images")));
    }

    [Fact]
    public void ImageSyntaxSkipsExamplesAndUnsafeMarkup()
    {
        var img="<img src='"+ImageUrl+"'>";
        var safe=ImportPictures.Read(img+"\n\n<p align=\"center\"> "+img+" </p>");
        Assert.Equal(2,safe.Length);
        Assert.True(safe[1].Center);
        Assert.Empty(ImportPictures.Read("~~~\n"+img+"\n~~~\n\n"+img.Replace(">", " onload='x'>")+"\n\n<!-- "+img+" -->"));
        foreach(var input in new[]{ImageUrl+"?q",ImageUrl+"#z",ImageUrl+"/..",ImageUrl+"/%2F",ImageUrl.Replace("https","http"),
            ImageUrl.Replace(".com/",".com.example/"),ImageUrl.Replace("velog.","x@velog.")})
            Assert.False(ImportPictures.Allowed(input));
    }

    [Fact]
    public async Task RejectsPrivateAddressMixedAnswersRedirectAndFakeContent()
    {
        foreach(var input in new[]{"192.168.2.1","127.0.0.1","::1","::ffff:10.0.0.1","fe80::1","169.254.169.254","fc00::1"})
            Assert.False(VelogImageDownload.PublicAddress(IPAddress.Parse(input)));
        var address=IPAddress.Parse("93.184.216.34");
        await Assert.ThrowsAsync<ArchiveError>(()=>VelogImageDownload.ReadAsync(ImageUrl,_=>{},Token,
            (_,_)=>Task.FromResult(new[]{address,IPAddress.Loopback}),imagesMock));
        Assert.Equal(0,imagesMock.Calls);
        imagesMock.Status=HttpStatusCode.Redirect;
        await Assert.ThrowsAsync<ArchiveError>(()=>VelogImageDownload.ReadAsync(ImageUrl,_=>{},Token,
            (_,_)=>Task.FromResult(new[]{address}),imagesMock));
        Assert.Equal(1,imagesMock.Calls);
        Assert.Throws<ArchiveError>(()=>VelogImageDownload.Validate(Pixel(),"image/jpeg"));
        Assert.Throws<ArchiveError>(()=>VelogImageDownload.Validate(Pixel()[..^2],"image/png"));
    }
}
