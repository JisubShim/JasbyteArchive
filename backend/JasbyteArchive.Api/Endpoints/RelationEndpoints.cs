using System.Text.Json;
using System.Text.Json.Serialization;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private sealed record RelationInput(string SourceId, string Kind, string TargetId, string SourceRevision,
        string TargetRevision, bool Present);
    private sealed record RecentInput(string InstanceId, string[] Ids);
    private sealed record TitleInput(string InstanceId, string Q, int Page);

    private static readonly JsonSerializerOptions StrictInput = new(Json)
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 3
    };

    private static async Task<T> ReadSmall<T>(HttpContext ctx, CancellationToken token) where T : class
    {
        if (!ctx.Request.HasJsonContentType()) throw ArchiveError.Invalid();
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
            limits.MaxRequestBodySize = 4096;
        return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, StrictInput, token)
            ?? throw ArchiveError.Invalid();
    }

    private static RelationPage ReadRelations(ArchiveSettings settings, Guid id, IQueryCollection query)
    {
        var service = new OrganizationService(settings);
        if (query.Count == 1 && query.Single().Key == "peer_id")
            return service.RelationPage(id, 1, Fields.Id(query["peer_id"].ToString()));
        return service.RelationPage(id, ArchiveInput.BacklinkPage(query), null);
    }

    private static async Task<Func<OrganizationService, object>> ReadRelation(HttpContext ctx, CancellationToken token)
    {
        var revision = ArchiveInput.Revision(ctx.Request);
        var data = await ReadSmall<RelationInput>(ctx, token);
        static bool Valid(string value) => value.Length == 64 && value.All(char.IsAsciiHexDigitLower);
        if (!Valid(data.SourceRevision) || !Valid(data.TargetRevision)) throw ArchiveError.Invalid();
        var edge = new Relation(Fields.Id(data.SourceId), data.Kind, Fields.Id(data.TargetId));
        return service => service.SetRelation(edge, revision, data.SourceRevision, data.TargetRevision, data.Present, token);
    }

    private async Task<Func<ArchiveService, object>> ReadNavigation(HttpContext ctx, Operation operation, CancellationToken token)
    {
        if (operation == Operation.Recent)
        {
            var recent = await ReadSmall<RecentInput>(ctx, token);
            if (Fields.Id(recent.InstanceId) != instanceId) throw ArchiveError.Conflict("INSTANCE_CHANGED");
            if (recent.Ids.Length > 10) throw ArchiveError.Invalid();
            var ids = recent.Ids.Select(Fields.Id).ToArray();
            if (ids.Distinct().Count() != ids.Length) throw ArchiveError.Invalid();
            return service => service.Recent(ids);
        }
        var input = await ReadSmall<TitleInput>(ctx, token);
        if (Fields.Id(input.InstanceId) != instanceId) throw ArchiveError.Conflict("INSTANCE_CHANGED");
        var q = input.Q.Trim();
        if (input.Page < 1 || q.EnumerateRunes().Count() is < 1 or > 200) throw ArchiveError.Invalid();
        var filters = new Listing(input.Page, 5, null, null, null, null, "updated_at");
        return service => service.Find(new SearchQuery(filters, q, true), summaries: true);
    }
}
