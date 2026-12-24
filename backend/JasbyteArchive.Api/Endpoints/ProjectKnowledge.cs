using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private async Task<IResult> ProjectKnowledgeAsync(HttpContext context, Guid target)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        var token = context.RequestAborted;
        var forbidden = new ArchiveError(403, "FORBIDDEN", "세션과 등록을 다시 확인하세요.");
        try
        {
            if (!Authorized(request) || protection == null || !OperatingSystem.IsWindows() ||
                request.Cookies[BrowserKey] is not { Length: 64 } key || !key.All(char.IsAsciiHexDigit))
                throw forbidden;
            if (request.Query.Count != 0 || !request.HasJsonContentType()) throw ArchiveError.Invalid();
            const int max = 4096;
            if (request.ContentLength > max) throw ArchiveError.Invalid();
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
                limits.MaxRequestBodySize = max;
            var input = await JsonSerializer.DeserializeAsync<KnowledgeRequest>(request.Body, DraftInput.Strict, token)
                ?? throw ArchiveError.Invalid();
            input.Validate();
            var owner = request.Cookies[CookieName]!;
            Project Current()
            {
                lock (sessions)
                {
                    if (!Authorized(request)) throw forbidden;
                    if (!projects.TryGetValue(owner, out var list) ||
                        list.Find(p => p.Id == target) is not { Registration: not null } project)
                        throw ProjectRegistry.Conflict();
                    return project;
                }
            }
            var selected = Current();
            void Check()
            {
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(selected, Current())) throw ProjectRegistry.Conflict();
            }

            await gate.WaitAsync(token);
            try
            {
                Check();
                foreach (var root in selected.Roots) root.Check();
                var settings = activeSettings ??= new ArchiveSettings(dataDirectory);
                settings.Initialize();
                var inventory = new MarkdownRepository(settings).Scan();
                var registry = new ProjectRegistry(dataDirectory!, protection);
                return registry.Access(Convert.FromHexString(key), (book, write) =>
                {
                    if (book.Revision != input.Version ||
                        book.Entries.Find(p => p.Id == selected.Registration) is not { } registration)
                        throw ProjectRegistry.Conflict();
                    var declaration = new HarnessScan(selected.Roots, token).ReadConvention(selected.Choice);
                    if (ProjectScope.From(selected.Roots, declaration)?.Ticket(target) != registration.Scope.Ticket(target))
                        throw ProjectRegistry.Conflict();
                    var links = input.Change(registration, inventory);
                    Check();
                    if (input.Action != "list")
                    {
                        book.Entries[book.Entries.IndexOf(registration)] = registration with { Knowledge = links };
                        book = book with { Revision = Guid.NewGuid() };
                        write(book, () =>
                        {
                            foreach (var root in selected.Roots) root.Check();
                            Check();
                        });
                        // Finish invalidating older grants even if the client has just disconnected.
                        lock (sessions)
                        {
                            foreach (var group in projects.Values)
                            {
                                // Other sessions may have changed their folders without saving them.
                                group.RemoveAll(p => p.Registration == registration.Id && !ReferenceEquals(p, selected));
                                int index = group.FindIndex(p => ReferenceEquals(p, selected));
                                if (index >= 0) group[index] = selected with { Knowledge = links };
                            }
                        }
                    }
                    return Results.Json(input.Page(inventory, links, book.Revision), Json);
                });
            }
            finally { gate.Release(); }
        }
        catch (ArchiveError e) { return Error(e); }
        catch (Exception e) when (e is JsonException or BadHttpRequestException) { return Error(ArchiveError.Invalid()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Error(ArchiveError.Storage());
        }
    }
}
