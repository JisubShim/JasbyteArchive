using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private sealed record DocumentEdit(string Revision, string Body);

    private async Task<IResult> HarnessDocumentAsync(HttpContext context, Guid id, Guid key)
    {
        var request = context.Request;
        var token = context.RequestAborted;
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            Project Current()
            {
                lock (sessions)
                {
                    if (!Authorized(request)) throw new ArchiveError(403, "FORBIDDEN", "세션과 요청 출처를 확인하세요.");
                    if (!projects.TryGetValue(request.Cookies[CookieName]!, out var list) ||
                        list.Find(p => p.Id == id) is not { } project) throw Gone();
                    return project;
                }
            }
            var project = Current();
            void Check()
            {
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(project, Current())) throw Gone();
            }
            if (request.Query.Count != 0) throw ArchiveError.Invalid();
            DocumentEdit? edit = null;
            if (HttpMethods.IsPut(request.Method))
            {
                const int max = 2 * 1024 * 1024;
                if (!request.HasJsonContentType()) throw ArchiveError.Invalid();
                if (request.ContentLength > max) throw ArchiveError.Large();
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
                    limits.MaxRequestBodySize = max;
                edit = await JsonSerializer.DeserializeAsync<DocumentEdit>(request.Body, DraftInput.Strict, token)
                    ?? throw ArchiveError.Invalid();
            }
            else if (request.ContentLength is > 0 || request.Headers.ContainsKey("Transfer-Encoding"))
                throw ArchiveError.Invalid();

            if (!scans.Wait(0)) throw new ArchiveError(409, "PROJECT_BUSY", "분석 중입니다. 잠시 후 다시 시도하세요.");
            try
            {
                var report = new HarnessScan(project.Roots, token).Read(project.Choice);
                var file = HarnessFile.List(id, report).SingleOrDefault(f => f.Key == key) ?? throw Gone();
                var root = project.Roots[file.Root];
                Check();
                if (edit == null)
                {
                    var result = root.OpenDocument(file.Path);
                    Check();
                    return Results.Json(result, Json);
                }
                root.SaveDocument(file.Path, edit.Revision, edit.Body, Check);
                return Results.Json(new { saved = true });
            }
            finally { scans.Release(); }
        }
        catch (ArchiveError error) { return Error(error); }
        catch (JsonException) { return Error(ArchiveError.Invalid()); }
        catch (BadHttpRequestException) { return Error(ArchiveError.Large()); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or InvalidOperationException)
        {
            return Error(new(409, "DOCUMENT_UNAVAILABLE", "파일 위치와 권한을 확인하세요. 원본이 바뀌었다면 다시 열어 주세요."));
        }
        static ArchiveError Gone() => new(404, "DOCUMENT_GONE", "현재 연결에서 파일을 찾을 수 없어요. 다시 읽어 주세요.");
    }
}
