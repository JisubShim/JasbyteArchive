using JasbyteArchive.Api;
using JasbyteArchive.Api.Domain;
using JasbyteArchive.Api.Repositories;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed class OrganizationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("jasbyte-organize-");
    public void Dispose() => root.Delete(true);

    [Fact]
    public void WritesOnlyOnChangeAndPreservesThePreviousGenerationOnFailure()
    {
        var settings = new ArchiveSettings(root.FullName);
        var repo = new OrganizationRepository(settings);
        var empty = repo.Load();
        Assert.Empty(root.EnumerateFileSystemInfos());
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var canceled = new CancellationToken(true);
        Organization Add(Organization o) => o.SaveFolder(a, "  Unity ", null, true);
        Assert.Throws<OperationCanceledException>(() => repo.Change(empty.Revision, Add, canceled));
        Assert.Empty(root.EnumerateFileSystemInfos());
        var saved = repo.Change(empty.Revision, Add, TestContext.Current.CancellationToken);
        Assert.Equal("Unity", Assert.Single(saved.State.Folders).Name);
        Assert.Throws<ArchiveError>(() => repo.Change(empty.Revision, Add, TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => repo.Change(saved.Revision, o => o.Star(b, true), canceled));
        Assert.Equal(saved.Bytes, repo.Load().Bytes);
        var assigned = repo.Change(saved.Revision, o => o.Star(b, true).Place(b, a), TestContext.Current.CancellationToken);
        Assert.Equal(assigned.Revision, repo.Change(assigned.Revision, o => o.Star(b, true), TestContext.Current.CancellationToken).Revision);
        Assert.Throws<ArchiveError>(() => repo.Change(assigned.Revision, o => o.Delete(a), TestContext.Current.CancellationToken));
        var path = Path.Join(root.FullName, OrganizationRepository.Relative);
        File.WriteAllText(path, "{}");
        Assert.Equal(503, Assert.Throws<ArchiveError>(() => repo.Load()).Status);
        Assert.Throws<ArchiveError>(() => repo.Change(assigned.Revision, Add, TestContext.Current.CancellationToken));
        Assert.Equal("{}", File.ReadAllText(path));
        File.Delete(path);
        Assert.Throws<ArchiveError>(() => repo.Load());
        Directory.Delete(Path.GetDirectoryName(path)!);
        Assert.Throws<ArchiveError>(() => repo.Load());
    }

    [Fact]
    public void ChecksWholeSubtreeNamesAndDepthBeforeReplacement()
    {
        var repo = new OrganizationRepository(new(root.FullName));
        var file = repo.Load();
        var ids = Enumerable.Range(0, 9).Select(_ => Guid.NewGuid()).ToArray();
        for (var i = 0; i < 8; i++)
            file = repo.Change(file.Revision, o => o.SaveFolder(ids[i], new string('가', 60),
                i == 0 ? null : ids[i - 1], true), TestContext.Current.CancellationToken);
        void Reject(Func<Organization, Organization> change) =>
            Assert.Throws<ArchiveError>(() => repo.Change(file.Revision, change, TestContext.Current.CancellationToken));
        Reject(o => o.SaveFolder(ids[8], "child", ids[7], true));
        Reject(o => o.SaveFolder(ids[0], "cycle", ids[1], false));
        Reject(o => o.SaveFolder(ids[1], "self", ids[1], false));
        Reject(o => o.SaveFolder(ids[8], "missing", Guid.NewGuid(), true));
        foreach (var name in new[] { new string('가', 61), " ", "../", new string('가', 60) })
            Reject(o => o.SaveFolder(ids[8], name, null, true));
        file = repo.Change(file.Revision, o => o.SaveFolder(ids[8], "new", null, true), TestContext.Current.CancellationToken);
        Reject(o => o.SaveFolder(ids[0], "moved", ids[8], false));
        Reject(o => o.SaveFolder(ids[0], "NEW", null, false));
        Assert.Equal(file.Bytes, repo.Load().Bytes);
    }

    [Fact]
    public void RejectsExcessFoldersAndMalformedState()
    {
        var many = Enumerable.Range(0, 500).Select(i => new Folder(Guid.NewGuid(), null, $"f{i}", i)).ToArray();
        var state = new Organization(1, Guid.NewGuid(), many, [], []);
        state.Validate();
        Assert.Throws<ArchiveError>(() => state.SaveFolder(Guid.NewGuid(), "extra", null, true).Validate());
        Assert.Throws<ArchiveError>(() => (state with { SchemaVersion = 2 }).Validate());
        Assert.Throws<ArchiveError>(() => (state with { SchemaVersion = 3, Relations = [] }).Validate());
        var ab = new Relation(Guid.NewGuid(), "compares", Guid.NewGuid()).Canonical();
        var ba = new Relation(ab.TargetId, ab.Kind, ab.SourceId);
        var changed = state.SetRelation(ba, true);
        Assert.Same(changed, changed.SetRelation(ab, true));
        Assert.Throws<ArchiveError>(() => (changed with { Relations = [ba] }).Validate());
        Assert.Throws<ArchiveError>(() => (changed with { Relations = [ab, ab] }).Validate());
        Assert.Throws<ArchiveError>(() => (state with { Relations = [] }).Validate());
        var cleared = changed.SetRelation(ab, false);
        Assert.Empty(cleared.Relations!);
        Assert.Equal(2, cleared.SchemaVersion);
        Assert.Throws<ArchiveError>(() => (state with { Folders = [many[0], many[0]] }).Validate());
        var repo = new OrganizationRepository(new(root.FullName));
        var path = Path.Join(root.FullName, OrganizationRepository.Relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = File.Create(path)) stream.SetLength(8 * 1024 * 1024 + 1);
        Assert.Throws<ArchiveError>(() => repo.Load());
    }
}
