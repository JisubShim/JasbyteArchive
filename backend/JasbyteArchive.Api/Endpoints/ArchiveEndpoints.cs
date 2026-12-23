using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.Sqlite;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints(string? dataDirectory, GetImage? imageTransport = null,
    Func<Task<string?>>? pickProject = null, IHarnessProtection? protection = null)
{
    private ArchiveSettings? activeSettings;
    private readonly Guid instanceId = Guid.NewGuid();
    private const string CookieName = "jasbyte_session";
    private readonly Dictionary<string, string> sessions = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal void Map(WebApplication app)
    {
        Func<HttpContext, Task<IResult>> Handler(Operation op) => ctx => HandleAsync(ctx, op);
        var group = app.MapGroup("/api/v1");
        group.MapGet("/session", IssueSession);
        MapHarness(group.MapGroup("/harness"));
        group.MapPost("/image-imports/{action}", Handler(Operation.ImportImage));
        group.MapGet("/organization/documents/{id}/relations", Handler(Operation.Relations));
        group.MapPut("/organization/relations", Handler(Operation.SetRelation));
        group.MapPost("/navigation/recent", Handler(Operation.Recent));
        group.MapPost("/navigation/titles", Handler(Operation.Titles));
        group.MapGet("/search", Handler(Operation.Search));
        group.MapGet("/documents", Handler(Operation.List));
        group.MapPost("/documents", Handler(Operation.Create));
        group.MapGet("/documents/{id}/export", Handler(Operation.Export));
        group.MapGet("/documents/{id}/backlinks", Handler(Operation.Backlinks));
        group.MapGet("/documents/{id}", Handler(Operation.Detail));
        group.MapPut("/documents/{id}", Handler(Operation.Update));
        group.MapDelete("/documents/{id}", Handler(Operation.Delete));
        group.MapGet("/trash", Handler(Operation.Trash));
        group.MapPost("/trash/{id}/restore", Handler(Operation.Restore));
        group.MapGet("/index/status", Handler(Operation.Status));
        group.MapPost("/index/rebuild", Handler(Operation.Rebuild));
        group.MapPost("/index/missing/{id}/acknowledge", Handler(Operation.Acknowledge));
        group.MapGet("/images/{id}", Handler(Operation.Image));
        group.MapPut("/images/{id}", Handler(Operation.SaveImage));
        group.MapPost("/backups", Handler(Operation.Backup));
        MapBlog(group.MapGroup("/blog"));
        MapOrganization(group.MapGroup("/organization"));
    }

    private enum Operation { ImportImage, Recent, Relations, SetRelation, Titles, Tree, NewFolder, EditFolder, RemoveFolder, Place, Star, Blog, Image, SaveImage, Export, Backlinks, Search, List, Create, Detail, Update, Delete, Trash, Restore, Status, Rebuild, Acknowledge, Backup }

    private IResult IssueSession(HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        string token;
        lock (sessions)
        {
            var cookie = ctx.Request.Cookies[CookieName];
            if (cookie == null || !sessions.TryGetValue(cookie, out token!))
            {
                if (sessions.Count >= 128)
                {
                    var oldest = sessions.Keys.First();
                    sessions.Remove(oldest);
                    reviews.EndSession(oldest);
                    velog.EndSession(oldest);
                    EndImport(oldest);
                    projects.Remove(oldest);
                }
                cookie = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
                token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
                sessions.Add(cookie, token);
                ctx.Response.Cookies.Append(CookieName, cookie,
                    new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/api/v1" });
            }
        }
        return Results.Json(new { csrf_token = token, instance_id = instanceId });
    }

    private bool Authorized(HttpRequest request)
    {
        var cookie = request.Cookies[CookieName];
        lock (sessions)
        {
            if (cookie == null || !sessions.TryGetValue(cookie, out var token)) return false;
            if (HttpMethods.IsGet(request.Method)) return true;
            var supplied = request.Headers["X-CSRF-Token"];
            return request.Headers.Origin.Count == 1 && supplied.Count == 1 && supplied[0] == token;
        }
    }

    private static IResult Error(ArchiveError error) => Results.Json(
        new { error = new { code = error.Code, message = error.Message } }, statusCode: error.Status);

    private static async Task<byte[]> ReadImage(HttpRequest request, CancellationToken token)
    {
        if (request.ContentLength > ClipboardPng.MaxBytes) throw ClipboardPng.TooLarge();
        if (request.ContentLength is not > 0 || request.ContentType != "image/png")
            throw ClipboardPng.Invalid();
        var bytes = new byte[request.ContentLength.Value];
        await request.Body.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    private static IResult Png(HttpContext ctx, byte[] bytes)
    {
        ctx.Response.Headers.XContentTypeOptions = "nosniff";
        ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        return Results.Bytes(bytes, "image/png");
    }

    private async Task<IResult> HandleAsync(HttpContext ctx, Operation operation, BlogAction action = default)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var request = ctx.Request;
        var token = ctx.RequestAborted;
        try
        {
            if (!Authorized(request))
                return Error(new(403, "FORBIDDEN", "세션과 요청 출처를 확인하세요."));
            if (operation is not (Operation.List or Operation.Trash or Operation.Search or Operation.Backlinks or Operation.Relations) && request.Query.Count != 0)
                throw ArchiveError.Invalid();

            if (operation == Operation.ImportImage) return await ImportAsync(ctx, token);
            var id = request.RouteValues["id"] is string raw ? Fields.Id(raw) : Guid.Empty;
            var revision = operation is Operation.Update or Operation.Delete or Operation.Export or Operation.Acknowledge ? ArchiveInput.Revision(request) : null;
            Func<BlogService, object>? blog = null;
            Fields? fields = null;
            byte[]? image = null;
            Func<OrganizationService, object>? organization = null;
            Func<ArchiveService, object>? navigation = null;
            if (operation is Operation.Titles or Operation.Recent)
                navigation = await ReadNavigation(ctx, operation, token);
            else if (operation == Operation.SetRelation)
                organization = await ReadRelation(ctx, token);
            else if (operation is Operation.Tree or Operation.NewFolder or Operation.EditFolder or Operation.RemoveFolder
                or Operation.Place or Operation.Star)
                organization = await ReadOrganization(ctx, operation, id, token);
            else if (operation == Operation.Blog)
                blog = await ReadBlog(ctx, action, id, token);
            else if (operation is Operation.Create or Operation.Update)
            {
                if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
                    limits.MaxRequestBodySize = 4 * 1024 * 1024;
                fields = await ArchiveInput.ReadAsync(request, token);
            }
            else if (operation == Operation.SaveImage)
            {
                image = await ReadImage(request, token);
            }
            else if (ctx.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
                throw ArchiveError.Invalid();

            var waiting = System.Diagnostics.Stopwatch.GetTimestamp();
            await gate.WaitAsync(token);
            try
            {
                ArchiveMetrics.RecordWait(waiting);
                var settings = activeSettings ??= new ArchiveSettings(dataDirectory);
                settings.Initialize();
                if (operation == Operation.SaveImage)
                {
                    new ImageRepository(settings).Save(id, image!, token);
                    return Results.NoContent();
                }
                if (operation == Operation.Image)
                {
                    return Png(ctx, new ImageRepository(settings).Get(id));
                }
                if (organization != null)
                {
                    if (!Authorized(request)) return Error(new(403, "FORBIDDEN", "세션을 다시 확인하세요."));
                    var response = JsonSerializer.SerializeToElement(organization(new OrganizationService(settings)), Json);
                    ctx.Response.Headers.ETag = $"\"{response.GetProperty("revision").GetString()}\"";
                    return Results.Json(response, statusCode: operation == Operation.NewFolder ? 201 : 200);
                }
                if (blog != null)
                {
                    if (!Authorized(request)) return Error(new(403, "FORBIDDEN", "세션을 다시 확인하세요."));
                    var resultBlog = blog(new BlogService(settings));
                    if (resultBlog is byte[] png) return Png(ctx, png);
                    var json = JsonSerializer.SerializeToElement(resultBlog, Json);
                    if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("revision", out var tag))
                        ctx.Response.Headers.ETag = $"\"{tag.GetString()}\"";
                    return Results.Json(json, statusCode: action == BlogAction.Create ? 201 : 200);
                }
                var service = new ArchiveService(settings);
                if (operation == Operation.Export)
                {
                    var bytes = service.Export(id, revision!);
                    return Results.Bytes(bytes, "text/markdown; charset=utf-8", $"{id:D}.md",
                        entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{revision}\""));
                }
                if (operation == Operation.Create)
                {
                    Guid? key = request.Headers.TryGetValue("Idempotency-Key", out var rawKey)
                        ? Fields.Id(rawKey.ToString()) : null;
                    var (created, replay) = service.Create(fields!, key, token);
                    ctx.Response.Headers.ETag = $"\"{created.Revision}\"";
                    return Results.Json(created, Json, statusCode: replay ? 200 : 201);
                }
                object result = operation switch
                {
                    Operation.Relations => ReadRelations(settings, id, request.Query),
                    Operation.Titles or Operation.Recent => navigation!(service),
                    Operation.Search => service.Find(ArchiveInput.Search(request.Query)),
                    Operation.List => service.List(ArchiveInput.Query(request.Query, false), false),
                    Operation.Trash => service.List(ArchiveInput.Query(request.Query, true), true),
                    Operation.Detail => service.Detail(id),
                    Operation.Backlinks => service.Backlinks(id, ArchiveInput.Revision(request, backlink:true),
                        ArchiveInput.BacklinkPage(request.Query)),
                    Operation.Update => service.Save(fields!, id, revision, token),
                    Operation.Delete => service.Move(id, false, revision, token),
                    Operation.Restore => service.Move(id, true, null, token),
                    Operation.Status => service.Status(),
                    Operation.Rebuild => service.Rebuild(),
                    Operation.Acknowledge => service.Acknowledge(id, revision!),
                    Operation.Backup => Backups.Create(settings, token),
                    _ => throw ArchiveError.Invalid()
                };
                if (result is RelationPage relations) ctx.Response.Headers.ETag = $"\"{relations.Revision}\"";
                if (result is DocumentView view) ctx.Response.Headers.ETag = $"\"{view.Revision}\"";
                return Results.Json(result, Json, statusCode: operation == Operation.Backup ? 201 : 200);
            }
            finally { gate.Release(); }
        }
        catch (ArchiveError error) { return Error(error); }
        catch (JsonException) { return Error(ArchiveError.Invalid()); }
        catch (BadHttpRequestException error)
        {
            return Error(error.StatusCode == 413 ? ArchiveError.Large() : ArchiveError.Invalid());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
            or ArgumentException or NotSupportedException or FormatException)
        {
            return Error(ArchiveError.Storage());
        }
    }
}
