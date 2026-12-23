using System.Text;
using YamlDotNet.Core;

namespace JasbyteArchive.Api.Services;

internal sealed record HarnessWorkflow(string Status, WorkflowRoute[]? Routes = null, HarnessDiagnostic? Error = null);
internal sealed record WorkflowRoute(string Id, string Agent, string Title, string Focus, WorkflowStep[] Steps);
internal sealed record WorkflowStep(string Id, string Title, string Summary, string Description, long Line,
    WorkflowReference[] Refs, string? Next, WorkflowBranch? Branch, WorkflowOption[] Options);
internal sealed record WorkflowReference(int Index, int? Line);
internal sealed record WorkflowBranch(string When, string Title, string Description, string? Resume);
internal sealed record WorkflowOption(string Label, string Description, int Check);

internal sealed partial class HarnessScan
{
    // Run after independent discovery. A sidecar never selects a directory or an extra target.
    private HarnessWorkflow? ReadWorkflow(ConventionReport declaration)
    {
        if (declaration.Status != "valid" || declaration.Selected is not int root) return null;
        if (TimeUp() || probes >= ProbeLimit || bytesLeft <= 0) return new("limit");
        try
        {
            probes++;
            var bytes = roots[root].ReadWorkflow(bytesLeft);
            bytesLeft -= bytes.Length;
            return HarnessConvention.ParseWorkflow(bytes, declaration);
        }
        catch (FileNotFoundException) { return null; }
        catch (InvalidDataException) { return new("limit"); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return new("unreadable"); }
    }
}

internal sealed partial class HarnessConvention
{
    internal static HarnessWorkflow ParseWorkflow(ReadOnlySpan<byte> bytes, ConventionReport declaration)
    {
        try
        {
            var value = HarnessYaml.Read(bytes);
            Allow(value, "version", "project", "routes");
            var version = Required(value, "version");
            if (!version.Plain || version.Text != "1")
                throw new HarnessInputError("unsupported-version", version.At);
            var project = Required(value, "project");
            if (project.Text != declaration.ProjectId) throw new HarnessInputError("invalid-reference", project.At);
            var routes = Bounded(value, "routes", 1, 8).Select(r => Route(r, declaration)).ToArray();
            if (routes.DistinctBy(r => r.Id).Count() != routes.Length ||
                routes.DistinctBy(r => (r.Agent, r.Title)).Count() != routes.Length)
                throw new HarnessInputError("duplicate", value.At, "routes");
            return new("valid", routes);
        }
        catch (HarnessInputError error) { return new("invalid", Error: error.Diagnostic); }
        catch (YamlException error) { return new("invalid", Error: new HarnessInputError("syntax", error.Start).Diagnostic); }
        catch (DecoderFallbackException) { return new("invalid", Error: new HarnessInputError("syntax", default).Diagnostic); }
    }

    private static HarnessValue[] Bounded(HarnessValue parent, string key, int min, int max)
    {
        var items = List(parent, key).ToArray();
        if (items.Length < min) throw new HarnessInputError("schema", parent.At, key);
        if (items.Length > max) throw new HarnessInputError("limit", parent.At, key);
        return items;
    }

    private static string Label(HarnessValue parent, string key, int max)
    {
        var value = Required(parent, key);
        if (value.Text is not string text || text.Trim() != text || !HarnessCaption.Safe(text, max))
            throw new HarnessInputError("schema", value.At, key);
        return text;
    }

    private static WorkflowRoute Route(HarnessValue route, ConventionReport declaration)
    {
        Allow(route, "id", "agent", "title", "focus", "steps");
        var agent = Required(route, "agent");
        var items = declaration.Items!;
        var tool = items.Find(i => i.Kind == "agent" && i.Id == agent.Text)
            ?? throw new HarnessInputError("invalid-reference", agent.At, "agent");
        var links = declaration.Links!.Where(l => l.From == tool.Index).ToArray();

        // Resolve typed IDs to this response only. Lines are author hints, never file reads.
        WorkflowReference Resolve(HarnessValue value)
        {
            var parts = value.Text?.Split('@') ?? [];
            int? line = null;
            if (parts.Length == 2 && parts[1].All(char.IsAsciiDigit) &&
                int.TryParse(parts[1], out var number) && number > 0) line = number;
            else if (parts.Length != 1) throw new HarnessInputError("schema", value.At, "refs");
            var target = items.Find(i => i.Kind switch
            {
                "instruction" => parts[0] == "instruction" && links.Any(l => l.To == i.Index),
                "skill" => parts[0] == "skill:" + i.Id && links.Any(l => l.To == i.Index),
                "rule" or "check" => parts[0] == i.Kind + ":" + i.Id,
                _ => false
            }) ?? throw new HarnessInputError("invalid-reference", value.At, "refs");
            return new(target.Index, line);
        }

        WorkflowOption Option(HarnessValue value)
        {
            Allow(value, "label", "description", "check");
            var check = Required(value, "check");
            var target = items.Find(i => i.Kind == "check" && i.Id == check.Text)
                ?? throw new HarnessInputError("invalid-reference", check.At, "check");
            return new(Label(value, "label", 16), Label(value, "description", 200), target.Index);
        }

        var ids = new HashSet<string>();
        var steps = new List<WorkflowStep>();
        foreach (var step in Bounded(route, "steps", 1, 12))
        {
            Allow(step, "id", "title", "summary", "description", "refs", "next", "branch", "options");
            var id = Id(Required(step, "id"), "id");
            if (!ids.Add(id)) throw new HarnessInputError("duplicate", step.At, "id");
            WorkflowBranch? branch = null;
            if (step.Fields!.TryGetValue("branch", out var b))
            {
                Allow(b, "when", "title", "description", "resume");
                var resume = b.Fields!.TryGetValue("resume", out var back) ? Id(back, "resume") : null;
                if (resume != null && !ids.Contains(resume))
                    throw new HarnessInputError("invalid-reference", b.At, "resume");
                branch = new(Label(b, "when", 12), Label(b, "title", 32), Label(b, "description", 200), resume);
            }
            var refs = Bounded(step, "refs", 1, 6).Select(Resolve).ToArray();
            var options = Bounded(step, "options", 0, 4).Select(Option).ToArray();
            if (refs.Distinct().Count() != refs.Length || options.DistinctBy(o => o.Label).Count() != options.Length)
                throw new HarnessInputError("duplicate", step.At);
            steps.Add(new(id, Label(step, "title", 40), Label(step, "summary", 60),
                Label(step, "description", 200), step.At.Line, refs,
                step.Fields.ContainsKey("next") ? Label(step, "next", 12) : null, branch, options));
        }
        if (steps[^1].Next != null) throw new HarnessInputError("schema", route.At, "next");
        var focus = route.Fields!.TryGetValue("focus", out var active) ? Id(active, "focus") : steps[0].Id;
        if (!ids.Contains(focus)) throw new HarnessInputError("invalid-reference", route.At, "focus");
        return new(Id(Required(route, "id"), "id"), tool.Id!, Label(route, "title", 40), focus, [.. steps]);
    }
}
