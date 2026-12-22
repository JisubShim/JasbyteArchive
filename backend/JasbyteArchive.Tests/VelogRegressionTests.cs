using System.Net.Http.Json;
using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed partial class ArchiveTests
{
    [Fact]
    public void PngCopyExcludesAncillaryDataAndRejectsCorruptPayloads()
    {
        var pixel = Pixel();
        byte[] metadata = [0,0,0,28,116,69,88,116,83,111,117,114,99,101,0,112,114,105,118,97,116,101,45,115,111,117,114,99,101,45,109,97,114,107,101,114,67,9,32,9];
        byte[] tagged = [..pixel[..33], ..metadata, ..pixel[33..]];
        Assert.Equal(ClipboardPng.PublicCopy(pixel),ClipboardPng.PublicCopy(tagged));
        pixel[42] ^= 1;
        Assert.Throws<ArchiveError>(()=>ClipboardPng.PublicCopy(pixel));
    }

    [Fact]
    public async Task VelogEndpointsCheckSessionOriginScopeAndTicketBeforeApproval()
    {
        await Send("GET","blog/publications",status:403);
        await Send("POST",PreviewImport,Payload(Article),403);
        await Login();
        var draft = await Written();
        var url = Drafts + "/" + draft["id"];
        var prepare = url + "/prepare";
        var export = url + "/export";
        string csrf = client.DefaultRequestHeaders.GetValues("X-CSRF-Token").Single();
        client.DefaultRequestHeaders.Remove("X-CSRF-Token");
        await Send("POST",prepare,new {},403,Rev(draft));
        client.DefaultRequestHeaders.Add("X-CSRF-Token",csrf);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin","https://example.org");
        await Send("POST",prepare,new {},403,Rev(draft));
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin",Origin);
        await Send("POST",prepare,new {},422);
        await Send("POST",prepare,new {path="../fixture-marker"},422,Rev(draft));
        await Send("POST",PreviewImport,Payload(Article with {Body=new string('a',262145)}),413);
        await Send("GET","blog/publications?path=fixture-marker",status:422);
        var review = await Send("POST",url+"/preview",new {channel="velog"},revision:Rev(draft));
        await Send("POST",export,Payload(new ExportInput(review["review_id"]!.ToString(),Guid.NewGuid(),true,true)),409,Rev(draft));
        async Task<ExportInput> Prepare() => Approve(await Send("POST",prepare,new {},revision:Rev(draft)));
        var consent = await Prepare();
        await Send("POST",export,Payload(consent with {RightsChecked=false}),422,Rev(draft));
        var original = Directory.GetFiles(Notes).Single();
        var before = File.ReadAllBytes(original);
        File.AppendAllText(original,"수정");
        await Send("POST",export,Payload(consent),409,Rev(draft));
        File.WriteAllBytes(original,before);
        consent = await Prepare();
        var content = draft["content"]!;
        content["body"] = "수정한 본문";
        draft = await Send("PUT",url,content,revision:Rev(draft));
        await Send("POST",export,Payload(consent),409,Rev(draft));
        Assert.Empty((await Send("GET","blog/publications"))["items"]!.AsArray());
        var race = await Prepare();
        async Task<int> Submit()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,export);
            request.Headers.TryAddWithoutValidation("If-Match",$"\"{Rev(draft)}\"");
            request.Content = JsonContent.Create(Payload(race with {RequestId=Guid.NewGuid()}));
            using var response = await client.SendAsync(request,Token);
            return (int)response.StatusCode;
        }
        var results = await Task.WhenAll(Submit(),Submit());
        Assert.Equal(new[]{200,409},results.Order().ToArray());
        var list = await Send("GET","blog/publications");
        Assert.Single(list["items"]!.AsArray());
        Assert.DoesNotContain("수정한 본문",list.ToString());
    }

    [Fact]
    public async Task PublicationSnapshotsRestoreHistoryWithoutDownloadGrantsAndRejectMissingFiles()
    {
        await Login();
        var folder = Directory.CreateTempSubdirectory("jasbyte-velog-test-");
        try
        {
            var draft = await Written();
            var url = Drafts + "/" + draft["id"];
            var data = new ArchiveSettings(root.FullName);
            var original = Guid.Parse((await Send("POST","backups",status:201))["id"]!.ToString());
            var old = Path.Join(folder.FullName,"old");
            Assert.Equal(0,await RestoreCli(original,old));
            Assert.Empty(new PublicationFiles(new(old)).ReadAll());
            var export = await ExportDraft(draft);
            var path = "blog/publications/" + export["publication_id"];
            client.Dispose();
            await app.StopAsync(Token);
            await app.DisposeAsync();
            await InitializeAsync();
            await Login();
            await Send("GET",url + "/exports/" + export["export_id"] + "/images/1",status:409);
            var confirm = new ConfirmPost("publish",Guid.NewGuid(),true,Guid.Parse(export["export_id"]!.ToString()),
                "https://velog.io/@test/published",true);
            await Send("POST",path+"/confirm",Payload(confirm),revision:Rev(await Send("GET",path)));
            var preview = await Send("POST",PreviewImport,Payload(Article));
            await Send("POST",Import,Payload(Importing(Article,preview,"new")),revision:Rev(preview));
            var prepared = await Send("POST",url+"/prepare",new {},revision:Rev(draft));
            var snapshot = Guid.Parse((await Send("POST","backups",status:201))["id"]!.ToString());
            string restored = Path.Join(folder.FullName,"restored");
            Assert.Equal(0,await RestoreCli(snapshot,restored));
            var target = new ArchiveSettings(restored);
            var entries = new PublicationFiles(target).ReadAll();
            Assert.Equal(2,entries.Count);
            var entry = entries.Single(e=>e.Value.DraftId != null);
            Assert.Equal(confirm.Url,entry.Value.Events.Single().Url);
            var note = entries.Single(e=>e.Value.NoteId != null).Value.NoteId!.Value;
            Assert.Equal(Article.Title,new ArchiveService(target).Detail(note).Title);
            var service = new VelogService(TimeProvider.System);
            Assert.Throws<ArchiveError>(()=>service.Export(new(target),entry.Value.DraftId!.Value,Rev(draft),
                "fresh",Approve(prepared),Token));
            var file = Path.Join(data.Backups,snapshot.ToString(),"blog","publications",entry.Value.Id+".json");
            var json = File.ReadAllText(file);
            Assert.DoesNotContain(prepared["prepare_id"]!.ToString(),json);
            Assert.DoesNotContain("private-source-marker",json);
            var bad = Path.Join(folder.FullName,"bad");
            File.AppendAllText(file," ");
            Assert.Equal(1,await RestoreCli(snapshot,bad));
            File.Delete(file);
            Assert.Throws<ArchiveError>(()=>Backups.Restore(data,snapshot,bad));
            Assert.False(Directory.Exists(bad));
            var files = Backups.Inspect(data);
            File.AppendAllText(Path.Join(new PublicationFiles(data).Folder,entry.Value.Id+".json")," ");
            var stage = new ArchiveSettings(Directory.CreateDirectory(Path.Join(folder.FullName,"stage")).FullName);
            stage.Initialize();
            Assert.Equal("SNAPSHOT_CHANGED",Assert.Throws<ArchiveError>(()=>Backups.Copy(data,stage,files,Token)).Code);
        }
        finally { folder.Delete(true); }
    }
}
