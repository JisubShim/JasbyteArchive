using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private readonly Dictionary<string,ImageBatch> imports = [];
    private sealed record Download(Guid EntryId,string Url,int[] OccurrenceIds);
    private sealed record ImageBatch(Guid Id, string Context, string Hash, Picture[] Pictures)
    {
        public DateTimeOffset ExpiresAt { get; } = DateTimeOffset.UtcNow.AddMinutes(10);
        public Dictionary<Guid,Download>? Entries { get; set; }
        public CancellationTokenSource Stop { get; } = new(TimeSpan.FromMinutes(10));
        public int Bytes;
        public bool Busy;
    }

    private void EndImport(string session)
    {
        if (imports.Remove(session,out var old))
        {
            old.Stop.Cancel();
            old.Stop.Dispose();
        }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record ImageInput(string? Body, Guid? AttemptId, Guid? NoteId, Guid? PreviewId,
        int[]? OccurrenceIds, Guid? BatchId, Guid? EntryId, bool? Confirmed);
    private static readonly JsonSerializerOptions ImportJson = new(Json) { AllowDuplicateProperties = false, MaxDepth = 3 };

    private async Task CheckImageNoteAsync(Guid id, string revision, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            var settings = activeSettings ??= new ArchiveSettings(dataDirectory);
            settings.Initialize();
            var item = new MarkdownRepository(settings).Scan().Find(id);
            if (item.InTrash || item.Note.Fields.Status == "archived" || item.Revision != revision)
                throw ArchiveError.Conflict();
        }
        finally { gate.Release(); }
    }

    private async Task<IResult> ImportAsync(HttpContext ctx,CancellationToken token)
    {
        var request=ctx.Request;
        if(!request.HasJsonContentType()) throw ArchiveError.Invalid();
        if(ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly:false } limit)
            limit.MaxRequestBodySize=2*1024*1024;
        var input = await JsonSerializer.DeserializeAsync<ImageInput>(request.Body,ImportJson,token) ?? throw ArchiveError.Invalid();
        var session=request.Cookies[CookieName]!;
        string? action=request.RouteValues["action"] as string;
        if(action=="cancel")
        {
            lock(sessions)
            {
                if(imports.TryGetValue(session,out var cancel) && cancel.Id==input.BatchId) EndImport(session);
            }
            return Results.NoContent();
        }
        if((input.NoteId==null)==(input.AttemptId==null) || input.NoteId==Guid.Empty || input.AttemptId==Guid.Empty)
            throw ArchiveError.Invalid();
        var version = input.NoteId == null ? null : ArchiveInput.Revision(request);
        var context = input.NoteId == null ? "new:"+input.AttemptId : input.NoteId+":"+version;
        if(input.NoteId is Guid noteId) await CheckImageNoteAsync(noteId,version!,token);
        var hash = input.Body == null ? null : Convert.ToHexString(SHA256.HashData(Fields.Utf8.GetBytes(input.Body)));
        if(action=="preview" && input.Body!=null)
        {
            Picture[] pictures;
            try { pictures=ImportPictures.Read(input.Body); }
            catch (Exception error) when (error is ArgumentException or System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                throw ArchiveError.Invalid();
            }
            if (pictures.Length>1000) throw new ArchiveError(422,"IMAGE_COUNT","이미지 위치가 1,000개를 넘습니다.");
            lock(sessions)
            {
                if(!Authorized(request)) throw Expired();
                EndImport(session);
                var preview = imports[session]=new(Guid.NewGuid(),context,hash!,pictures);
                return Results.Json(new {preview_id=preview.Id,preview.ExpiresAt,items=pictures},Json);
            }
        }

        ImageBatch batch;
        Download entry;
        CancellationTokenSource timeout;
        lock(sessions)
        {
            if(!imports.TryGetValue(session,out var current) || current.Context!=context ||
                current.Stop.IsCancellationRequested || current.ExpiresAt<=DateTimeOffset.UtcNow) throw Expired();
            batch=current;
            if(action=="prepare" && batch.Entries==null && batch.Id==input.PreviewId && batch.Hash==hash)
            {
                var ids = input.OccurrenceIds ?? [];
                if(ids.Length is 0 or >1000 || ids.Distinct().Count()!=ids.Length ||
                    ids.Any(i=>i<1 || i>batch.Pictures.Length || !batch.Pictures[i-1].Allowed)) throw ArchiveError.Invalid();
                var entries=ids.Select(i=>batch.Pictures[i-1]).GroupBy(p=>p.Url)
                    .Select(g=>new Download(Guid.NewGuid(),g.Key,g.Select(p=>p.OccurrenceId).ToArray())).ToArray();
                if(entries.Length>20) throw new ArchiveError(422,"IMAGE_COUNT","한 번에 서로 다른 주소 20개까지 선택하세요.");
                batch.Entries=entries.ToDictionary(e=>e.EntryId);
                return Results.Json(new {batch_id=batch.Id,batch.ExpiresAt,entries},Json);
            }
            if(action!="fetch" || input.BatchId!=batch.Id || !input.Confirmed.GetValueOrDefault() ||
                batch.Busy || batch.Entries==null || input.EntryId is not Guid key ||
                !batch.Entries.Remove(key,out var selected)) throw Expired();
            if(batch.Bytes>=32*1024*1024) throw TotalLimit();
            entry=selected;
            batch.Busy=true;
            timeout=CancellationTokenSource.CreateLinkedTokenSource(token,batch.Stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
        }
        try
        {
            void Count(int n)
            {
                if(Interlocked.Add(ref batch.Bytes,n)>32*1024*1024) throw TotalLimit();
            }
            var result = imageTransport == null
                ? await VelogImageDownload.ReadAsync(entry.Url,Count,timeout.Token)
                : await imageTransport(entry.Url,Count,timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if(input.NoteId is Guid id) await CheckImageNoteAsync(id,version!,timeout.Token);
            ctx.Response.Headers.XContentTypeOptions="nosniff";
            ctx.Response.Headers.ContentSecurityPolicy="default-src 'none'; sandbox";
            ctx.Response.Headers["Cross-Origin-Resource-Policy"]="same-origin";
            return Results.Bytes(result.Data,result.Type);
        }
        catch(OperationCanceledException)
        {
            throw new ArchiveError(504,"IMAGE_TIMEOUT","가져오기가 중단되었거나 시간이 초과됐습니다.");
        }
        catch(Exception e) when(e is HttpRequestException or IOException or SocketException)
        {
            throw new ArchiveError(502,"IMAGE_REMOTE","이미지 서버에 연결할 수 없습니다.");
        }
        finally
        {
            timeout.Dispose();
            lock(sessions) batch.Busy=false;
        }

        static ArchiveError Expired() => new(409,"IMAGE_SELECTION_CHANGED","선택이 변경되거나 만료됐습니다. 이미지를 다시 확인하세요.");
        static ArchiveError TotalLimit() => new(413,"IMAGE_BATCH_LIMIT","이번 가져오기가 32 MiB에 도달했습니다. 나눠서 선택하세요.");
    }
}
