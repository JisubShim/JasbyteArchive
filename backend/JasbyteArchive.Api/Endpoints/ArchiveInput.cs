using System.Text.Json;
using System.Text.RegularExpressions;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api.Endpoints;

internal static class ArchiveInput
{
    private static readonly string[] Names =
        ["title", "category", "tags", "type", "status", "ai_policy", "related_ids", "body"];

    internal static async Task<Fields> ReadAsync(HttpRequest request, CancellationToken token)
    {
        if (!request.HasJsonContentType()) throw ArchiveError.Invalid();
        using var doc = await JsonDocument.ParseAsync(request.Body,
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 3 }, token);
        var json = doc.RootElement;
        var create = HttpMethods.IsPost(request.Method);
        if (json.ValueKind != JsonValueKind.Object ||
            json.EnumerateObject().Any(p => !Names.Contains(p.Name)) ||
            (!create && Names.Any(key => !json.TryGetProperty(key, out _))))
            throw ArchiveError.Invalid();

        static string Text(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.String) throw ArchiveError.Invalid();
            try { return value.GetString()!; }
            catch (InvalidOperationException) { throw ArchiveError.Invalid(); }
        }
        string Get(string key, string? fallback = null) =>
            json.TryGetProperty(key, out var item) ? Text(item) : fallback ?? throw ArchiveError.Invalid();
        string[] Array(string key)
        {
            if (!json.TryGetProperty(key, out var value)) return [];
            if (value.ValueKind != JsonValueKind.Array) throw ArchiveError.Invalid();
            return value.EnumerateArray().Select(Text).ToArray();
        }
        return new Fields(Get("title", ""), Get("category", "Inbox"), Array("tags"),
            Get("type", "knowledge"), Get("status", "inbox"), Get("ai_policy", "local_only"),
            Array("related_ids").Select(Fields.Id).ToArray(), Get("body"));
    }

    public static string Revision(HttpRequest request, bool backlink = false)
    {
        var header = request.Headers.IfMatch;
        if (header.Count != 1 || header[0] is not string tag ||
            !Regex.IsMatch(tag, "\\A\"[0-9a-f]{64}\"\\z", RegexOptions.CultureInvariant))
            throw backlink ? ArchiveError.Invalid() : new ArchiveError(422, "IF_MATCH_REQUIRED", "조회한 ETag를 If-Match에 지정하세요.");
        return tag[1..^1];
    }

    public static int BacklinkPage(IQueryCollection query)
    {
        if (query.Count == 0) return 1;
        if (query.Count != 1) throw ArchiveError.Invalid();
        var item = query.Single();
        if (item.Key != "page" || item.Value.Count != 1 ||
            !int.TryParse(item.Value[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var page) || page < 1)
            throw ArchiveError.Invalid();
        return page;
    }

    public static SearchQuery Search(IQueryCollection query)
    {
        if (query.Any(p => p.Value.Count != 1 || p.Key == "sort")) throw ArchiveError.Invalid();
        var text = query["q"].ToString().Trim();
        var scope = query.ContainsKey("scope") ? query["scope"].ToString() : "all";
        if (text.EnumerateRunes().Count() is < 1 or > 200 || scope is not ("all" or "title"))
            throw ArchiveError.Invalid();
        var filters = new QueryCollection(query.Where(p => p.Key is not ("scope" or "q"))
            .ToDictionary(p => p.Key, p => p.Value));
        return new(Query(filters, false), text, scope == "title");
    }

    public static Listing Query(IQueryCollection query, bool trash)
    {
        string[] keys = trash ? ["page", "limit"] : ["page", "limit", "tag", "type", "status", "category", "sort",
            "folder", "include_descendants", "favorite"];
        if (query.Any(p => !keys.Contains(p.Key) || p.Value.Count != 1)) throw ArchiveError.Invalid();
        int Number(string name, int fallback)
        {
            if (!query.TryGetValue(name, out var value)) return fallback;
            if (int.TryParse(value[0], out var number) && number > 0) return number;
            throw ArchiveError.Invalid();
        }
        string? Filter(string key, string[] options)
        {
            if (!query.TryGetValue(key, out var value)) return null;
            return options.Contains(value[0]) ? value[0] : throw ArchiveError.Invalid();
        }

        int limit = Number("limit", 20);
        string? tag = query.TryGetValue("tag", out var tags) ? tags[0]?.Trim() : null;
        if (limit > 100 || tag?.EnumerateRunes().Count() is 0 or > 40) throw ArchiveError.Invalid();
        var folder = query.ContainsKey("folder") ? query["folder"].ToString() : null;
        var unplaced = folder == "none";
        Guid? folderId = folder is null || unplaced ? null : Fields.Id(folder);
        var descendants = Filter("include_descendants", ["true"]) != null;
        var favorite = Filter("favorite", ["true"]) != null;
        if (descendants && folderId == null) throw ArchiveError.Invalid();
        return new(Number("page", 1), limit, Filter("category", Fields.Categories), tag,
            Filter("status", Fields.States), Filter("type", Fields.Types),
            Filter("sort", ["title", "updated_at"]) ?? "updated_at",
            folder != null || favorite ? new OrganizationFilter(folderId, unplaced, descendants, favorite) : null);
    }
}
