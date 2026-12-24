using System.Security.Cryptography;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private const string BrowserKey = "jasbyte_connections";
    private const string ConnectionPath = "/api/v1/harness/connections";

    private void MapConnections(RouteGroupBuilder group)
    {
        Func<HttpContext, IResult> handler = ConnectionRequest;
        group.MapPost("/open", handler);
        Func<HttpContext, Guid, Task<IResult>> knowledge = ProjectKnowledgeAsync;
        group.MapPost("/knowledge/{target:guid}", knowledge);
        group.MapPost("/save/{version:guid}/{target:guid}/{ticket}/{flags:int}", handler);
        group.MapPost("/{command}/{version:guid}/{target:guid}", handler);
    }

    private IResult ConnectionRequest(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        var token = context.RequestAborted;
        var forbidden = new ArchiveError(403, "FORBIDDEN", "세션과 요청 출처를 확인하세요.");
        void Authorize()
        {
            token.ThrowIfCancellationRequested();
            if (!Authorized(request)) throw forbidden;
        }
        try
        {
            Connections list;
            lock (sessions)
            {
                Authorize();
                if (request.Query.Count != 0 || request.ContentLength is > 0 || request.Headers.ContainsKey("Transfer-Encoding"))
                    throw ArchiveError.Invalid();
                if (protection == null || pickProject == null || !OperatingSystem.IsWindows()) throw forbidden;
                var session = request.Cookies[CookieName]!;
                if (!projects.TryGetValue(session, out list!)) projects[session] = list = [];
            }
            var routes = request.RouteValues;
            string command = routes.ContainsKey("ticket") ? "save" : routes["command"] as string ?? "open";
            if (routes.ContainsKey("command") && command is not ("restore" or "forget" or "last"))
                throw ArchiveError.Invalid();
            Guid.TryParse(routes["target"] as string, out var id);
            Guid.TryParse(routes["version"] as string, out var version);
            var key = request.Cookies[BrowserKey];
            var known = key is { Length: 64 } && key.All(char.IsAsciiHexDigit);
            var secret = known ? Convert.FromHexString(key!) : RandomNumberGenerator.GetBytes(32);
            var registry = new ProjectRegistry(dataDirectory!, protection);
            return registry.Access(secret, (book, write) =>
            {
                if (command != "open" && book.Revision != version) throw ProjectRegistry.Conflict();
                var options = new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = ConnectionPath };
                if (known && book.Revision == Guid.Empty)
                {
                    context.Response.Cookies.Delete(BrowserKey, options);
                    if (command != "open") throw ProjectRegistry.Conflict();
                }
                Project? selected;
                bool first;
                lock (sessions)
                {
                    Authorize();
                    selected = list.Find(p => p.Id == id);
                    first = !list.Opened;
                }
                var entry = book.Entries.Find(p => p.Id == id);
                Guid? focus = null;
                if (command is "open" or "restore")
                {
                    if (command == "restore" && entry == null) throw ProjectRegistry.Conflict();
                    foreach (var item in book.Entries)
                    {
                        if (command == "open" ? !first || !item.Auto : item != entry) continue;
                        lock (sessions)
                        {
                            Authorize();
                            if (list.Any(p => p.Registration == item.Id)) continue;
                        }
                        HarnessRoot[]? roots = null;
                        try { roots = item.Scope.Restore(dataDirectory!, token); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                            or NotSupportedException or ArchiveError) { /* Only this registration needs attention. */ }
                        lock (sessions)
                        {
                            Authorize();
                            if (roots == null || list.Count >= 12 ||
                                list.Any(p => p.Roots.Any(r => roots.Any(s => s.Identity == r.Identity))))
                            {
                                list.Unavailable.Add(item.Id);
                                continue;
                            }
                            var restored = new Project(Guid.NewGuid(), roots, item.Scope.Choice, item.Id, item.Knowledge);
                            list.Add(restored);
                            list.Unavailable.Remove(item.Id);
                            if (command == "restore") focus = restored.Id;
                        }
                    }
                    lock (sessions) { Authorize(); list.Opened = true; }
                }

                RegisteredProject? updated = null;
                bool sameScope = false;
                if (command == "save")
                {
                    if (!int.TryParse(routes["flags"] as string, out int flags) || flags is < 0 or > 7)
                        throw ArchiveError.Invalid();
                    if (selected == null) throw ProjectRegistry.Conflict();
                    foreach (var root in selected.Roots) root.Check();
                    var declaration = new HarnessScan(selected.Roots, token).ReadConvention(selected.Choice);
                    var scope = ProjectScope.From(selected.Roots, declaration);
                    if (scope == null || scope.Ticket(selected.Id) != routes["ticket"] as string)
                        throw ProjectRegistry.Conflict();
                    var old = book.Entries.Find(p => p.Id == selected.Registration);
                    sameScope = old != null && old.Scope.Ticket(selected.Id) == scope.Ticket(selected.Id);
                    if (old == null && selected.Registration != null) throw ProjectRegistry.Conflict();
                    if (old == null && book.Entries.Count >= 12)
                        throw new ArchiveError(409, "REGISTRATION_LIMIT", "프로젝트는 12개까지 등록할 수 있어요.");
                    if (book.Entries.Any(p => p != old && p.Scope.Folders.Any(f =>
                        selected.Roots.Any(r => r.Identity == (f.Volume, f.File)))))
                        throw new ArchiveError(409, "REGISTRATION_DUPLICATE", "이미 등록된 폴더예요. 기존 등록에서 다시 연결하거나 등록을 삭제하세요.");
                    // Ignore the retired bit 2 when an older client saves a registration.
                    updated = new(old?.Id ?? Guid.NewGuid(), scope, (flags & 1) != 0, old?.Knowledge);
                    if (old == null) book.Entries.Add(updated);
                    else book.Entries[book.Entries.IndexOf(old)] = updated;
                    var remember = (flags & 4) != 0;
                    book = book with { Remember = remember, Last = remember ? updated.Id : null };
                    focus = selected.Id;
                }
                if (command == "forget")
                {
                    if (entry == null) throw ProjectRegistry.Conflict();
                    book.Entries.Remove(entry);
                    if (book.Last == id) book = book with { Last = null };
                }
                if (command is "last" or "restore" && book.Remember)
                {
                    if (command == "last")
                    {
                        if (selected?.Registration == null || !book.Entries.Any(e => e.Id == selected.Registration))
                            throw ProjectRegistry.Conflict();
                        focus = selected.Id;
                    }
                    if (focus != null) book = book with { Last = command == "last" ? selected!.Registration : id };
                }
                void Check()
                {
                    lock (sessions)
                    {
                        Authorize();
                        if (selected != null && !list.Any(p => ReferenceEquals(p, selected)))
                            throw ProjectRegistry.Conflict();
                    }
                }
                if (command is "save" or "forget" || focus != null && book.Remember)
                {
                    book = book with { Revision = Guid.NewGuid() };
                    write(book, () =>
                    {
                        if (selected != null) foreach (var root in selected.Roots) root.Check();
                        Check();
                    });
                }
                lock (sessions)
                {
                    Check();
                    if (updated != null || command == "forget")
                    {
                        var changed = updated?.Id ?? id;
                        foreach (var group in projects.Values)
                        {
                            group.RemoveAll(p => p.Registration == changed && !ReferenceEquals(p, selected));
                            group.Unavailable.Remove(changed);
                        }
                        // Saving preferences on the same live scope must not revoke a pending MCP review.
                        // Attaching another folder or rebinding a role already replaces the project object.
                        if (updated != null && (!sameScope || (selected!.Knowledge == null && updated.Knowledge != null)))
                            list[list.IndexOf(selected!)] = selected! with { Registration = updated.Id, Knowledge = updated.Knowledge };
                    }
                    if (book.Revision != Guid.Empty)
                    {
                        options.MaxAge = TimeSpan.FromDays(365);
                        context.Response.Cookies.Append(BrowserKey, Convert.ToHexStringLower(secret), options);
                    }
                    return Results.Json(new
                    {
                        version = book.Revision, book.Remember, book.Last, focus,
                        projects = list.Select(p => p.Summary).ToArray(),
                        entries = book.Entries.Select(p => new
                        {
                            p.Id, p.Auto, unavailable = list.Unavailable.Contains(p.Id),
                            names = p.Scope.Folders.Select(f => Path.GetFileName(f.PathName)).ToArray()
                        }).ToArray()
                    }, Json);
                }
            });
        }
        catch (ArchiveError e) { return Error(e); }
    }
}
