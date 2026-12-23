using System.Text.Json;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using JasbyteArchive.Launcher;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    private const string Procedure = """
        version: 1
        project: demo
        routes:
          - id: build
            agent: codex
            title: private-marker
            steps:
              - id: edit
                title: 구현
                summary: 화면 변경
                description: 승인한 변경을 확인해요.
                refs: [instruction@12]
                branch: {when: 보류, title: 범위 확인, description: 확인 후 재개해요., resume: edit}
        """;

    [Fact]
    public void ReadsOnlyBesideSelectedManifestAndKeepsWorkflowOutOfHistory()
    {
        var first = Folder("first");
        var second = Folder("second");
        var file = Path.Join(second, "harness.workflow.yaml");
        var roots = new[] { Select(first), Select(second) };
        HarnessReport Scan() => new HarnessScan(roots, default).Read();
        File.WriteAllText(Path.Join(first, "harness.workflow.yaml"), Procedure);
        Assert.Null(Scan().Workflow);
        File.WriteAllText(Path.Join(second, "harness.yaml"), SingleRoot);
        File.WriteAllText(Path.Join(second, "AGENTS.md"), "ok");
        var before = Scan();
        Assert.Null(before.Workflow);
        File.WriteAllText(file, Procedure);
        var report = Scan();
        Assert.Equal("valid", report.Workflow!.Status);
        Assert.Equal(12, report.Workflow.Routes![0].Steps[0].Refs[0].Line);
        Assert.Equal(before.Budget, report.Budget);
        Assert.Equal(before.Convention.Links, report.Convention.Links);
        var data = Folder("book");
        var protection = new WindowsHarnessProtection();
        var store = new HarnessArchive(data, protection);
        var time = DateTimeOffset.UtcNow;
        var ticket = store.Access(roots, report, time, roots[0].Check).State.Ticket;
        store.Access(roots, report, time, roots[0].Check, "30", ticket);
        var saved = Assert.Single(Directory.GetFiles(Path.Join(data, "harness-history")));
        var bytes = protection.Unprotect(File.ReadAllBytes(saved), Convert.FromHexString(Path.GetFileNameWithoutExtension(saved)));
        using var history = JsonDocument.Parse(bytes);
        var frame = Assert.Single(history.RootElement.GetProperty("Frames").EnumerateArray());
        Assert.Null(frame.GetProperty("Report").Deserialize<HarnessReport>()!.Workflow);
        File.WriteAllText(file, Procedure.Replace("private-marker", "updated"));
        Assert.False(store.Access(roots, Scan(), time, roots[0].Check).State.Due);
        File.WriteAllBytes(file, new byte[65537]);
        Assert.Equal("limit", Scan().Workflow!.Status);
        File.Delete(file);
        Assert.True(CreateHardLinkW(file, Path.Join(first, "harness.workflow.yaml"), IntPtr.Zero));
        Assert.Equal("unreadable", Scan().Workflow!.Status);
    }

    [Theory]
    [InlineData("project: demo", "project: other")]
    [InlineData("agent: codex", "agent: claude-code")]
    [InlineData("instruction@12", "rule:missing")]
    [InlineData("instruction@12", "specification:demo")]
    [InlineData("instruction@12", "instruction@0")]
    [InlineData("resume: edit", "resume: forward")]
    [InlineData("화면 변경", "https://example.org")]
    [InlineData("화면 변경", "<script>")]
    [InlineData("steps:", "run: command\n    steps:")]
    [InlineData("steps:", "focus: absent\n    steps:")]
    [InlineData("steps:", "steps: &alias")]
    public void MalformedWorkflowCannotInvalidateOrLeakIntoTheDeclaration(string from, string to)
    {
        var dir = Folder("untrusted");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), SingleRoot);
        File.WriteAllText(Path.Join(dir, "harness.workflow.yaml"), Procedure.Replace(from, to));
        var report = new HarnessScan([Select(dir)], default).Read();
        Assert.Equal("valid", report.Convention.Status);
        Assert.Equal("invalid", report.Workflow!.Status);
        Assert.Null(report.Workflow.Routes);
        Assert.NotNull(report.Workflow.Error);
        Assert.DoesNotContain("private-marker", JsonSerializer.Serialize(report));
    }
}
