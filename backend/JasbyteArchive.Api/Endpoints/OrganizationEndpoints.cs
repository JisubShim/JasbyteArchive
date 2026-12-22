using System.Text.Json;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;
using Microsoft.AspNetCore.Http.Features;

namespace JasbyteArchive.Api.Endpoints;

internal sealed partial class ArchiveEndpoints
{
    private void MapOrganization(RouteGroupBuilder group)
    {
        Func<HttpContext, Task<IResult>> Handle(Operation op) => ctx => HandleAsync(ctx, op);
        group.MapGet("", Handle(Operation.Tree));
        group.MapPost("/folders", Handle(Operation.NewFolder));
        group.MapPut("/folders/{id}", Handle(Operation.EditFolder));
        group.MapDelete("/folders/{id}", Handle(Operation.RemoveFolder));
        group.MapPut("/documents/{id}/placement", Handle(Operation.Place));
        group.MapPut("/documents/{id}/favorite", Handle(Operation.Star));
    }

    private static async Task<Func<OrganizationService, object>> ReadOrganization(
        HttpContext ctx, Operation op, Guid id, CancellationToken token)
    {
        var request = ctx.Request;
        if (op is Operation.Tree or Operation.RemoveFolder)
        {
            if (ctx.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
                throw ArchiveError.Invalid();
            if (op == Operation.Tree) return service => service.Tree();
            var expected = ArchiveInput.Revision(request);
            return service => service.Folder(expected, id, null, null, token);
        }
        var revision = ArchiveInput.Revision(request);
        if (!request.HasJsonContentType()) throw ArchiveError.Invalid();
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
            limits.MaxRequestBodySize = 4096;
        using var doc = await JsonDocument.ParseAsync(request.Body,
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 2 }, token);
        var json = doc.RootElement;
        if (json.ValueKind != JsonValueKind.Object || json.EnumerateObject().Count() != 2)
            throw ArchiveError.Invalid();
        JsonElement Field(string key) => json.TryGetProperty(key, out var value) ? value : throw ArchiveError.Invalid();
        string Text(string key) => Field(key).ValueKind == JsonValueKind.String
            ? Field(key).GetString()! : throw ArchiveError.Invalid();
        Guid? OptionalId(string key) => Field(key).ValueKind == JsonValueKind.Null ? null : Fields.Id(Text(key));
        if (op is Operation.NewFolder or Operation.EditFolder)
        {
            var name = Text("name");
            var parent = OptionalId("parent_id");
            return service => service.Folder(revision, op == Operation.NewFolder ? null : id, name, parent, token);
        }
        var version = Text("document_revision");
        if (version.Length != 64 || !version.All(char.IsAsciiHexDigitLower)) throw ArchiveError.Invalid();
        if (op == Operation.Place)
        {
            var folder = OptionalId("folder_id");
            return service => service.Assign(id, revision, version, state => state.Place(id, folder), token);
        }
        if (Field("favorite").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw ArchiveError.Invalid();
        var star = Field("favorite").GetBoolean();
        return service => service.Assign(id, revision, version, state => state.Star(id, star), token);
    }
}
