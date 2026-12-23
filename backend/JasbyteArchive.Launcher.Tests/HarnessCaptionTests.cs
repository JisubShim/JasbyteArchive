using System.Text.Json;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;
using JasbyteArchive.Launcher;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public void CaptionsAreExplicitBoundedAndLiveOnly()
    {
        var dir = Folder("roles");
        var root = Select(dir);
        var file = Path.Join(dir, "harness.yaml");
        var yaml = """
            version: 1
            project: {id: demo, name: 예시}
            agents:
              codex:
                instructions: 'AGENTS.md'
            rules:
              - id: development
                path: AGENTS.md # 역할: 개발 순서 | 먼저 읽어요.
              - id: unseen
                path: unseen.md
              - id: hidden
                path: vault/private.md # 역할: hidden | hidden-marker
            checks:
              - id: test
                path: test.ps1 # 역할: 검사 | 변경을 검사해요.
            """;
        File.WriteAllText(file, yaml.ReplaceLineEndings("\r\n"));
        File.WriteAllText(Path.Join(dir, "AGENTS.md"), "# Heading\n> 역할: 첫 안내 | 시작해요.\nbody-marker");
        File.WriteAllText(Path.Join(dir, "unseen.md"), "# Heading\n> 역할: hidden | unseen-marker");
        File.WriteAllText(Path.Join(dir, "test.ps1"), "# Heading\n> 역할: hidden | script-marker");
        HarnessReport Scan() => new HarnessScan([root], default).Read();
        var report = Scan();
        Assert.Equal("valid", report.Convention.Status);
        Assert.Equal(3, report.Captions!.Count);
        Assert.Equal("첫 안내", report.Captions[1].Title);
        Assert.Equal("markdown", report.Captions[1].Source);
        Assert.Equal("개발 순서", report.Captions[2].Title);
        Assert.Equal(8, report.Convention.Items![2].Line);
        Assert.Equal("변경을 검사해요.", report.Captions[5].Description);
        Assert.DoesNotContain("marker", JsonSerializer.Serialize(report));

        var data = Folder("roles-data");
        var protection = new WindowsHarnessProtection();
        var store = new HarnessArchive(data, protection);
        var now = DateTimeOffset.UtcNow;
        var first = store.Access([root], report, now, root.Check);
        store.Access([root], report, now, root.Check, "30", first.State.Ticket);
        var saved = Assert.Single(Directory.GetFiles(Path.Join(data, "harness-history")));
        var bytes = protection.Unprotect(File.ReadAllBytes(saved), Convert.FromHexString(Path.GetFileNameWithoutExtension(saved)));
        using var history = JsonDocument.Parse(bytes);
        var frame = Assert.Single(history.RootElement.GetProperty("Frames").EnumerateArray());
        Assert.Null(frame.GetProperty("Report").Deserialize<HarnessReport>()!.Captions);
        File.WriteAllText(file, yaml.Replace("개발 순서", "바뀐 설명"));
        Assert.False(store.Access([root], Scan(), now, root.Check).State.Due);
    }

    [Theory]
    [InlineData(" # 일반 설명")]
    [InlineData(" # 역할: 잘못된 형식")]
    [InlineData(" # 역할: 검사 | https://example.org")]
    [InlineData(" # 역할: 검사 | <img>")]
    [InlineData(" # 역할: 검사 | C:\\user")]
    [InlineData(" # 역할: 검사 | 두 번째 | 항목")]
    public void InvalidCaptionDoesNotInvalidateDeclaration(string tail)
    {
        var dir = Folder("invalid-role");
        File.WriteAllText(Path.Join(dir, "harness.yaml"), SingleRoot + "checks:\n  - id: test\n    path: test.ps1" + tail);
        var report = new HarnessScan([Select(dir)], default).Read();
        Assert.Equal("valid", report.Convention.Status);
        Assert.Null(report.Captions);
        Assert.Null(HarnessCaption.Yaml(" # 역할: 검사 | " + new string('a', 201)));
        Assert.Null(HarnessCaption.Markdown("# Name\nbody\n> 역할: 검사 | 설명"));
        Assert.Equal("검사", HarnessCaption.Markdown("---\nname: a\n---\n\n# Name\n> 역할: 검사 | 설명")!.Title);
    }
}
