using System.Text.Json;
using System.Text.Json.Serialization;
using JasbyteArchive.Api.Domain;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed record OrganizationFile(Organization State, byte[] Bytes)
{
    public string Revision { get; } = Frontmatter.Revision(Bytes);
    public bool Present => Bytes.Length != 0;
}

internal sealed class OrganizationRepository(ArchiveSettings data)
{
    public const string Relative = "organization/state.json";
    private const int MaxSize = 8 * 1024 * 1024;
    private readonly string directory = Path.Join(data.Root, "organization");
    private readonly string file = Path.Join(data.Root, Relative);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static ArchiveError Unavailable() =>
        new(503, "ORGANIZATION_UNAVAILABLE", "정리 정보를 확인할 수 없습니다. 설정에서 복원 안내를 확인하세요.");

    public OrganizationFile Load()
    {
        try
        {
            if (!Exists(directory, directory: true))
            {
                if (data.OrganizationObserved) throw Unavailable();
                return new(Organization.Empty, []);
            }
            data.OrganizationObserved = true;
            RequireDirectory(directory);
            if (!Exists(file) || new FileInfo(file).Length > MaxSize ||
                Directory.EnumerateFileSystemEntries(directory).Any(p => Path.GetFileName(p) != "state.json"))
                throw Unavailable();
            var bytes = Read(file);
            var state = JsonSerializer.Deserialize<Organization>(bytes, Format) ?? throw Unavailable();
            if (state.SchemaVersion == 1)
            {
                using var json = JsonDocument.Parse(bytes);
                if (json.RootElement.TryGetProperty("relations", out _)) throw Unavailable();
            }
            state.Validate();
            return new(state, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArchiveError or
            JsonException or ArgumentException or InvalidOperationException)
        {
            throw Unavailable();
        }
    }

    public OrganizationFile Change(string revision, Func<Organization, Organization> apply, CancellationToken token)
    {
        OrganizationFile Current()
        {
            var disk = Load();
            return disk.Revision == revision ? disk : throw ArchiveError.Conflict("ORGANIZATION_CHANGED");
        }
        var before = Current();
        var next = apply(before.State);
        if (ReferenceEquals(next, before.State)) return before;
        next = next with { Generation = Guid.NewGuid() };
        next.Validate();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next, Format);
        if (bytes.Length > MaxSize) throw ArchiveError.Invalid();

        // Stage beside the directory so reads never mistake our temporary file for user data.
        var temp = Path.Join(data.Root, $".organize-{Guid.NewGuid():N}");
        var first = !before.Present;
        if (first) EnsureChild(data.Root, Path.GetFileName(temp));
        var staged = first ? Path.Join(temp, "state.json") : temp;
        try
        {
            CreateFile(staged, bytes);
            token.ThrowIfCancellationRequested();
            Current();
            if (!Exists(staged)) throw Unavailable();
            if (first) Directory.Move(temp, directory);
            else File.Move(staged, file, overwrite: true);
            data.OrganizationObserved = true;
            return new(next, bytes);
        }
        finally
        {
            if (first && Exists(temp, directory: true))
            {
                if (Exists(staged)) File.Delete(staged);
                Directory.Delete(temp);
            }
            else if (!first && Exists(staged)) File.Delete(staged);
        }
    }
}
