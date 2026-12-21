using JasbyteArchive.Api.Domain;
using static JasbyteArchive.Api.ArchiveSettings;

namespace JasbyteArchive.Api.Repositories;

internal sealed class ImageRepository(ArchiveSettings data)
{
    private string PathFor(Guid id) => Path.Join(data.Images, $"{id:D}.png");

    public IEnumerable<Guid> Ids()
    {
        if (!Exists(data.Images, directory: true)) yield break;
        foreach (var path in Directory.EnumerateFileSystemEntries(data.Images))
        {
            var id = Fields.Id(Path.GetFileNameWithoutExtension(path));
            if (path != PathFor(id) || !Exists(path)) throw ArchiveError.Storage();
            yield return id;
        }
    }

    public byte[] Get(Guid id)
    {
        var path = PathFor(id);
        if (!Exists(data.Images, directory: true) || !Exists(path))
            throw new ArchiveError(404, "IMAGE_NOT_FOUND", "이미지를 찾을 수 없습니다.");
        using var stream = File.OpenRead(path);
        if (stream.Length > ClipboardPng.MaxBytes) throw ClipboardPng.TooLarge();
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        ClipboardPng.Validate(bytes);
        return bytes;
    }

    public void Save(Guid id, byte[] bytes, CancellationToken token)
    {
        ClipboardPng.Validate(bytes);
        var vault = Path.Join(data.Root, "vault");
        EnsureChild(vault, Path.GetFileName(data.Images));
        var target = PathFor(id);
        if (Exists(target))
        {
            if (!bytes.AsSpan().SequenceEqual(Get(id)))
                throw new ArchiveError(409, "IMAGE_CONFLICT", "같은 ID의 이미지가 있습니다. 이미지를 다시 붙여 넣으세요.");
            return;
        }

        var temp = Path.Join(vault, $".{Guid.NewGuid():N}.tmp");
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!bytes.AsSpan().SequenceEqual(Read(temp))) throw ArchiveError.Storage();
            RequireDirectory(data.Images);
            token.ThrowIfCancellationRequested();
            File.Move(temp, target);
            ownsTemp = false;
        }
        finally
        {
            if (ownsTemp && Exists(temp)) File.Delete(temp);
        }
    }
}
