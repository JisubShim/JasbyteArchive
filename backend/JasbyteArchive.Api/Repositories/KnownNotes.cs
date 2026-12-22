using System.Text.Json;
using System.Text.Json.Serialization;
using JasbyteArchive.Api.Domain;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed record NoteState(int Version, Guid Generation, Guid[] Known, Guid[] Missing);

internal sealed class KnownNotes(ArchiveSettings settings)
{
    private readonly string directory = Path.Join(settings.Root, "integrity");
    private string FilePath => Path.Join(directory, "known-notes.json");
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    private static ArchiveError Invalid() => new(503, "INTEGRITY_UNAVAILABLE",
        "누락 확인 정보를 읽을 수 없습니다. 기존 파일을 보존하고 확인하세요.");

    private NoteState? ReadState()
    {
        if (!Exists(directory, directory: true) || !Exists(FilePath)) return null;
        try
        {
            var state = JsonSerializer.Deserialize<NoteState>(Read(FilePath), Json);
            if (state is not { Version: 1 } || state.Generation == Guid.Empty ||
                state.Known.Contains(Guid.Empty) || state.Known.Distinct().Count() != state.Known.Length ||
                state.Missing.Distinct().Count() != state.Missing.Length ||
                state.Missing.Except(state.Known).Any()) throw Invalid();
            return state;
        }
        catch (JsonException) { throw Invalid(); }
    }

    public NoteState Load()
    {
        if (ReadState() is { } state) return state;
        var legacy = new SqliteIndex(settings).LegacyIds() ?? throw Invalid();
        return new(1, Guid.Empty, legacy, []);
    }

    public static string Revision(NoteState state) =>
        Frontmatter.Revision(JsonSerializer.SerializeToUtf8Bytes(state, Json));

    public static NoteState Compare(NoteState state, Inventory inventory)
    {
        var present = inventory.Entries.Keys;
        var known = state.Known.Union(present).Order().ToArray();
        var uncertain = inventory.Issues.Select(i => i.Id).ToHashSet();
        var prior = state.Missing.ToHashSet();
        var missing = known.Where(id => !present.Contains(id) &&
            (prior.Contains(id) || !uncertain.Contains(id))).ToArray();
        return state with { Known = known, Missing = missing };
    }

    public NoteState Store(NoteState previous, NoteState next)
    {
        var initial = previous.Generation == Guid.Empty;
        if (!initial && previous.Known.SequenceEqual(next.Known) &&
            previous.Missing.SequenceEqual(next.Missing)) return previous;
        var updated = next with { Generation = Guid.NewGuid() };
        var parent = EnsureChild(settings.Root, "integrity");
        var temp = Path.Join(parent, $"{Guid.NewGuid():N}.partial");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(updated, Json);
        CreateFile(temp, bytes);
        try
        {
            var current = ReadState();
            if (!Read(temp).AsSpan().SequenceEqual(bytes) ||
                (initial ? current != null : current == null || Revision(current) != Revision(previous)))
                throw ArchiveError.Conflict();
            File.Move(temp, FilePath, overwrite: !initial);
        }
        finally { if (Exists(temp)) File.Delete(temp); }
        return updated;
    }
}
