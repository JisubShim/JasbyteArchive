using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private sealed record Grant(string Owner, Project Project, DateTimeOffset Until);
    private Grant? grant;
    private static readonly JsonSerializerOptions Preview = new(Json)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.HangulSyllables,
            UnicodeRanges.HangulJamo, UnicodeRanges.CjkUnifiedIdeographs)
    };

    // Only the desktop host mounts this switch. The HTTP API never accepts an MCP query.
    internal void MapMcp(WebApplication app, TimeProvider? clock = null)
    {
        time = clock ?? TimeProvider.System;
        app.MapMethods("/api/v1/mcp", ["GET", "DELETE"], Switch);
        app.MapPost("/api/v1/mcp/{id:guid}", Switch);
    }

    private TimeProvider time = TimeProvider.System;
    private Grant? Active()
    {
        if (grant is { } g && g.Until > time.GetUtcNow() &&
            projects.TryGetValue(g.Owner, out var list) && list.Any(p => ReferenceEquals(p, g.Project))) return g;
        return grant = null;
    }

    private IResult Switch(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        lock (sessions)
        {
            if (!Authorized(request)) return Error(new(403, "FORBIDDEN", "세션과 요청 출처를 확인하세요."));
            if (request.Query.Count != 0 || request.ContentLength is > 0 || request.Headers.ContainsKey("Transfer-Encoding"))
                return Error(ArchiveError.Invalid());
            var owner = request.Cookies[CookieName]!;
            if (HttpMethods.IsPost(request.Method))
            {
                if (!projects.TryGetValue(owner, out var list) ||
                    list.Find(p => p.Id.ToString() == request.RouteValues["id"] as string) is not { } project)
                    return Error(ArchiveError.Missing());
                if (Active() is { } previous && previous.Owner != owner)
                    return Error(new(409, "MCP_BUSY", "다른 창에서 켜 둔 MCP 조회를 먼저 꺼 주세요."));
                grant = new(owner, project, time.GetUtcNow().AddMinutes(30));
            }
            var current = Active();
            if (HttpMethods.IsDelete(request.Method) && current?.Owner == owner) current = grant = null;
            return Results.Json(new { active = current != null, id = current?.Owner == owner ? current.Project.Id : (Guid?)null,
                until = current?.Until }, Json);
        }
    }

    internal async Task<string?> QueryAsync(string tool, JsonElement args,
        Func<string, string, CancellationToken, Task<bool>> approve, CancellationToken token)
    {
        var query = McpQuery.Parse(tool, args);
        Grant scope;
        lock (sessions)
        {
            if (Active() is not { } selected ||
                Path.GetFileName(selected.Project.Roots[0].PathName) != query.Project) return null;
            scope = selected;
        }
        var project = scope.Project;
        var context = tool is "get_project_context" or "read_project_document";
        var guard = context ? scans : gate;
        async Task<string?> ReadAsync()
        {
            await guard.WaitAsync(token);
            try
            {
                lock (sessions) if (!ReferenceEquals(Active(), scope)) return null;
                foreach (var root in project.Roots) root.Check();
                object result = context ? query.Context(project.Id, project.Roots, project.Choice, token)
                    : query.Knowledge(new ArchiveSettings(dataDirectory), project.Knowledge ?? []);
                var json = JsonSerializer.Serialize(result, Preview);
                token.ThrowIfCancellationRequested();
                lock (sessions) return ReferenceEquals(Active(), scope) ? json : null;
            }
            finally { guard.Release(); }
        }

        var preview = await ReadAsync();
        if (preview == null || preview.Length > 100000 ||
            !await approve(tool + " " + JsonSerializer.Serialize(args, Preview), preview, token)) return null;
        return await ReadAsync() == preview ? preview : null;
    }
}
