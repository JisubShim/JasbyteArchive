using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private sealed record Project(Guid Id, HarnessRoot[] Roots, HarnessChoice? Choice = null,
        Guid? Registration = null, Guid[]? Knowledge = null)
    {
        public object Summary => new { id = Id, names = Roots.Select(root => Path.GetFileName(root.PathName)), registration = Registration };
    }

    private sealed class Connections : List<Project>
    {
        internal bool Opened;
        internal readonly HashSet<Guid> Unavailable = [];
    }

    // Membership and session eviction share one lock. Never hold it across a dialog or disk I/O.
    private readonly Dictionary<string, Connections> projects = [];
    private readonly SemaphoreSlim picker = new(1, 1);
    private readonly SemaphoreSlim scans = new(2, 2);

    private void MapHarness(RouteGroupBuilder group)
    {
        Func<HttpContext, Task<IResult>> handler = HarnessAsync;
        group.MapGet("/", handler);
        group.MapPost("/", handler);
        group.MapPost("/{id:guid}/attach", handler);
        Func<HttpContext, Guid, Guid, Task<IResult>> document = HarnessDocumentAsync;
        group.MapPost("/{id:guid}/documents/{key:guid}", document);
        group.MapPut("/{id:guid}/documents/{key:guid}", document);
        group.MapPost("/{id:guid}/convention/{candidate}/{source}/{documentation}", handler);
        group.MapPost("/{id:guid}/history/{operation}/{ticket}", handler);
        group.MapPost("/{id:guid}/history/compare/{ticket}/{from:long}/{to:long}", handler);
        group.MapGet("/{id:guid}", handler);
        group.MapDelete("/{id:guid}", handler);
        MapConnections(group.MapGroup("/connections"));
    }

    private static HarnessChoice? Choice(HttpRequest request, int count)
    {
        int? Slot(string field) => (request.RouteValues[field] as string) switch
        {
            "-" => null,
            "0" => 0,
            "1" when count == 2 => 1,
            _ => throw ArchiveError.Invalid()
        };
        var candidate = Slot("candidate");
        var source = Slot("source");
        var documentation = Slot("documentation");
        if (source != null && source == documentation) throw ArchiveError.Invalid();
        if (candidate != null) return new(candidate.Value, source, documentation);
        if (source != null || documentation != null) throw ArchiveError.Invalid();
        return null;
    }

    private async Task<IResult> HarnessAsync(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        var token = context.RequestAborted;
        var id = request.RouteValues["id"] is string raw ? Guid.Parse(raw) : (Guid?)null;
        var forbidden = new ArchiveError(403, "FORBIDDEN", "세션과 요청 출처를 확인하세요.");
        var missing = new ArchiveError(404, "PROJECT_GONE", "연결이 해제되었어요. 목록을 새로고침하세요.");
        var busy = new ArchiveError(409, "PROJECT_BUSY", "다른 폴더 선택이나 분석이 진행 중입니다. 잠시 후 다시 시도하세요.");
        try
        {
            Connections list;
            Project? current;
            lock (sessions)
            {
                if (!Authorized(request)) throw forbidden;
                if (request.Query.Count != 0 || request.ContentLength is > 0 || request.Headers.ContainsKey("Transfer-Encoding"))
                    throw ArchiveError.Invalid();
                if (pickProject is null || !OperatingSystem.IsWindows())
                    throw new ArchiveError(409, "DESKTOP_REQUIRED", "Windows용 Jasbyte Archive 실행기에서 프로젝트를 연결하세요.");
                var key = request.Cookies[CookieName]!;
                if (!projects.TryGetValue(key, out list!)) projects[key] = list = [];
                if (id is null && HttpMethods.IsGet(request.Method))
                {
                    if (protection != null) context.Response.Headers["X-Jasbyte-Connections"] = "1";
                    return Results.Json(list.Select(item => item.Summary).ToArray(), Json);
                }
                current = list.Find(item => item.Id == id);
                if (id.HasValue && current is null) throw missing;
                if (HttpMethods.IsDelete(request.Method))
                {
                    list.Remove(current!);
                    return Results.Json(new { removed = true });
                }
            }

            bool configure = request.RouteValues.ContainsKey("candidate");
            bool compare = request.RouteValues.ContainsKey("from");
            string? operation = compare ? "compare" : request.RouteValues["operation"] as string;
            if (operation != null && (protection == null || (!compare && operation is not ("sync" or "off" or "clear" or "30" or "90" or "365"))))
                throw ArchiveError.Invalid();
            if (HttpMethods.IsPost(request.Method) && !configure && operation == null)
            {
                if (!picker.Wait(0)) throw busy;
                try
                {
                    lock (sessions)
                    {
                        if (current?.Roots.Length >= 2 || (current is null && list.Count >= 12))
                            throw new ArchiveError(409, "PROJECT_LIMIT", "프로젝트 12개, 프로젝트당 폴더 2개까지 연결할 수 있어요.");
                    }
                    var path = await pickProject();
                    token.ThrowIfCancellationRequested();
                    if (path is null) return Results.Json(new { cancelled = true });
                    var root = HarnessRoot.Select(path, dataDirectory!);
                    lock (sessions)
                    {
                        if (!Authorized(request)) throw forbidden;
                        if (current is not null && !list.Any(item => ReferenceEquals(item, current))) throw missing;
                        if (list.Any(item => item.Roots.Any(other => other.Identity == root.Identity)))
                            throw new ArchiveError(409, "PROJECT_DUPLICATE", "이미 연결된 폴더입니다.");
                        if (current == null && list.Count >= 12) throw busy;
                        var connected = current is null ? new Project(Guid.NewGuid(), [root])
                            : current with { Roots = [.. current.Roots, root], Knowledge = null };
                        if (current is null) list.Add(connected);
                        else list[list.IndexOf(current)] = connected;
                        return Results.Json(connected.Summary);
                    }
                }
                finally { picker.Release(); }
            }

            if (!scans.Wait(0)) throw busy;
            try
            {
                var choice = configure ? Choice(request, current!.Roots.Length) : current!.Choice;
                var report = new HarnessScan(current.Roots, token).Read(choice);
                if (configure && choice != null)
                {
                    if (!report.Convention.Candidates.Contains(choice.Candidate)) throw ArchiveError.Invalid();
                    if (choice.Source != null || choice.Documentation != null)
                    {
                        if (report.Convention.Roots is not { Length: 2 } aliases) throw ArchiveError.Invalid();
                        choice = choice with
                        {
                            SourceAlias = aliases.Single(b => b.Role == "source").Alias,
                            DocumentationAlias = aliases.Single(b => b.Role == "documentation").Alias
                        };
                    }
                }
                void CheckConnection()
                {
                    foreach (var root in current.Roots) root.Check();
                    lock (sessions)
                    {
                        token.ThrowIfCancellationRequested();
                        if (!Authorized(request)) throw forbidden;
                        if (!list.Any(p => ReferenceEquals(p,current))) throw missing;
                    }
                }
                HistoryResult? history = null;
                if (protection != null)
                {
                    long? Time(string field) => long.TryParse(request.RouteValues[field] as string, out var time) ? time : null;
                    history = new HarnessArchive(dataDirectory!, protection).Access(current.Roots, report,
                        DateTimeOffset.UtcNow, CheckConnection, operation, request.RouteValues["ticket"] as string,
                        Time("from"), Time("to"));
                    report = report with { Archive = history.State,
                        ConnectionTicket = ProjectScope.From(current.Roots, report.Convention)?.Ticket(current.Id) };
                }
                lock (sessions)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Authorized(request)) throw forbidden;
                    int index = list.FindIndex(item => ReferenceEquals(item, current));
                    if (index < 0) throw missing;
                    if (configure) list[index] = current with { Choice = choice, Knowledge = null };
                    if (operation != null) return Results.Json(history, Json);
                    return Results.Json(report with { Documents = HarnessFile.List(current.Id, report) }, Json);
                }
            }
            finally { scans.Release(); }
        }
        catch (ArchiveError error) { return Error(error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return Error(new(409, "PROJECT_UNAVAILABLE", "로컬 프로젝트 폴더와 읽기 권한을 확인하세요. 이동하거나 교체한 폴더는 다시 연결하세요."));
        }
    }
}
