using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using JasbyteArchive.Api;
using JasbyteArchive.Api.Endpoints;
using JasbyteArchive.Api.Services;
using JasbyteArchive.Launcher;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace JasbyteArchive.Launcher.Tests;

public sealed partial class HarnessTests
{
    [Fact]
    public async Task RegistrationRequiresConsentAndRestoresOnlyVerifiedFoldersInTheSameProfile()
    {
        var backend = Folder("host/backend");
        File.WriteAllText(Path.Join(backend, "JasbyteArchive.slnx"), "");
        File.WriteAllText(Path.Join(Folder("host/frontend/dist"), "index.html"), "test");
        var first = Folder("first");
        var docs = Folder("manual");
        var other = Folder("other");
        var data = Folder("data");
        var manifest = Path.Join(docs, "harness.yaml");
        File.WriteAllText(manifest, TwoRoots);
        Queue<string> choices = new([first, docs, other]);
        await using var app = LocalServer.Create(ServerMode.Built, backend, 0, data,
            pickProject: () => Task.FromResult<string?>(choices.Dequeue()), protection: new WindowsHarnessProtection());
        var ct = TestContext.Current.CancellationToken;
        app.Services.GetRequiredService<ArchiveEndpoints>().MapMcp(app);
        await app.StartAsync(ct);
        try
        {
            var url = app.Urls.Single();
            const string route = "/api/v1/harness";
            const string registry = route + "/connections/";
            var jar = new CookieContainer();
            async Task<HttpClient> Login(CookieContainer cookies)
            {
                var client = new HttpClient(new HttpClientHandler { UseProxy = false, CookieContainer = cookies }) { BaseAddress = new(url) };
                var session = await client.GetFromJsonAsync<JsonElement>("/api/v1/session", ct);
                client.DefaultRequestHeaders.Add("Origin", url);
                client.DefaultRequestHeaders.Add("X-CSRF-Token", session.GetProperty("csrf_token").GetString());
                return client;
            }
            async Task<JsonElement> Post(HttpClient client, string path) =>
                await (await client.PostAsync(path, null, ct)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
            string Version(JsonElement response) => response.GetProperty("version").GetString()!;
            string Id(JsonElement row) => row.GetProperty("id").GetString()!;
            using var owner = await Login(jar);
            var empty = await Post(owner, registry + "open");
            var a = Id(await Post(owner, route));
            await Post(owner, route + "/" + a + "/attach");
            var mapped = await Post(owner, route + "/" + a + "/convention/1/0/1");
            var ticket = mapped.GetProperty("connection_ticket").GetString();
            var save = $"{registry}save/{Version(empty)}/{a}/{ticket}/7";
            Assert.Empty(Directory.GetFileSystemEntries(data));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await owner.PostAsJsonAsync(save, new { path = first }, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(save.Replace(ticket!, "wrong"), null, ct)).StatusCode);
            var one = await Post(owner, save);
            Assert.DoesNotContain(temp.Name, one.ToString());
            Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(save, null, ct)).StatusCode);
            var registration = Id(one.GetProperty("entries")[0]);
            const string mcp = "/api/v1/mcp";
            await Post(owner, mcp + "/" + a);
            one = await Post(owner, $"{registry}save/{Version(one)}/{a}/{ticket}/5");
            Assert.True((await owner.GetFromJsonAsync<JsonElement>(mcp, ct)).GetProperty("active").GetBoolean());
            one = await Post(owner, $"{registry}save/{Version(one)}/{a}/{ticket}/7");
            await Post(owner, route + "/" + a + "/convention/1/1/0");
            Assert.False((await owner.GetFromJsonAsync<JsonElement>(mcp, ct)).GetProperty("active").GetBoolean());
            await Post(owner, route + "/" + a + "/convention/1/0/1");
            var cookie = jar.GetCookies(new Uri(url + registry + "open"))["jasbyte_connections"]!;
            Assert.True(cookie.HttpOnly);
            Assert.True(cookie.Expires > DateTime.Now);
            Assert.Null(jar.GetCookies(new Uri(url + route))["jasbyte_connections"]);
            var file = Assert.Single(Directory.GetFiles(Path.Join(data, "project-connections")));
            Assert.DoesNotContain("manual", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
            using var stranger = await Login(new());
            Assert.Empty((await Post(stranger, registry + "open")).GetProperty("entries").EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(route + "/" + a, ct)).StatusCode);
            stranger.DefaultRequestHeaders.Remove("X-CSRF-Token");
            Assert.Equal(HttpStatusCode.Forbidden, (await stranger.PostAsync(registry + "open", null, ct)).StatusCode);

            var b = Id(await Post(owner, route));
            var report = await owner.GetFromJsonAsync<JsonElement>(route + "/" + b, ct);
            var manual = await Post(owner, $"{registry}save/{Version(one)}/{b}/{report.GetProperty("connection_ticket")}/4");
            var second = Id(manual.GetProperty("entries")[1]);
            var latest = await Post(owner, $"{registry}last/{Version(manual)}/{a}");
            Assert.Equal(registration, latest.GetProperty("last").GetString());
            Task<HttpClient> Restart()
            {
                var cookies = new CookieContainer();
                cookies.Add(new Uri(url), new Cookie(cookie.Name, cookie.Value, cookie.Path));
                return Login(cookies);
            }
            var protection = new WindowsHarnessProtection();
            var secret = Convert.FromHexString(cookie.Value);
            var legacy = JsonNode.Parse(protection.Unprotect(File.ReadAllBytes(file), secret))!;
            Assert.False(legacy["Entries"]![0]!.AsObject().ContainsKey("Watch"));
            legacy["Entries"]![0]!.AsObject().Remove("Knowledge");
            legacy["Entries"]![0]!["Watch"] = true;
            File.WriteAllBytes(file, protection.Protect(JsonSerializer.SerializeToUtf8Bytes(legacy), secret));
            using var next = await Restart();
            var opened = await Post(next, registry + "open");
            var restored = Id(Assert.Single(opened.GetProperty("projects").EnumerateArray()));
            Assert.NotEqual(a, restored);
            Assert.False(opened.GetProperty("entries")[0].TryGetProperty("watch", out _));
            var read = await next.GetFromJsonAsync<JsonElement>(route + "/" + restored, ct);
            Assert.Equal(1, read.GetProperty("convention").GetProperty("selected").GetInt32());
            Assert.DoesNotContain("unbound", read.ToString());
            var settings = new ArchiveSettings(data);
            settings.Initialize();
            var archive = new ArchiveService(settings);
            archive.Rebuild();
            var fields = new JasbyteArchive.Api.Domain.Fields("before","Inbox",["cache"],"decision","draft","local_only",[],"content");
            var note = archive.Save(fields,null,null,ct);
            async Task<JsonElement> LinksAsync(string action, string version, Guid? id = null)
            {
                var response = await next.PostAsJsonAsync(registry+"knowledge/"+restored,
                    new {version,action,note=id,query="CACHE"},ct);
                return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
            }
            var initial = await LinksAsync("list",Version(opened));
            Assert.Empty(initial.GetProperty("linked").EnumerateArray());
            Assert.Equal(1,initial.GetProperty("total").GetInt32());
            var linked = await LinksAsync("link",Version(opened),note.Id);
            note = archive.Save(fields with {Title="after"},note.Id,note.Revision,ct);
            Assert.Contains("after",(await LinksAsync("list",Version(linked))).GetProperty("linked").ToString());
            archive.Move(note.Id,false,note.Revision,ct);
            var hidden = await LinksAsync("list",Version(linked));
            Assert.False(hidden.GetProperty("linked")[0].TryGetProperty("title",out _));
            opened = await LinksAsync("unlink",Version(linked),note.Id);
            Assert.Empty(opened.GetProperty("linked").EnumerateArray());
            (await next.DeleteAsync(route + "/" + restored, ct)).EnsureSuccessStatusCode();
            Assert.Empty((await Post(next, registry + "open")).GetProperty("projects").EnumerateArray());
            var reconnected = await Post(next, $"{registry}restore/{Version(opened)}/{second}");
            var active = reconnected.GetProperty("focus").GetString();
            var single = await next.GetFromJsonAsync<JsonElement>(route + "/" + active, ct);
            var two = await Post(next, $"{registry}save/{Version(reconnected)}/{active}/{single.GetProperty("connection_ticket")}/5");

            File.WriteAllText(manifest, TwoRoots.Replace("id: demo", "id: renamed"));
            using var changed = await Restart();
            var missing = await Post(changed, registry + "open");
            Assert.True(missing.GetProperty("entries")[0].GetProperty("unavailable").GetBoolean());
            Assert.Single(missing.GetProperty("projects").EnumerateArray());
            File.WriteAllText(manifest, TwoRoots);
            Directory.Move(first, Path.Join(temp.FullName, "moved"));
            Directory.CreateDirectory(first);
            using var replaced = await Restart();
            var result = await Post(replaced, registry + "open");
            Assert.True(result.GetProperty("entries")[0].GetProperty("unavailable").GetBoolean());
            Assert.Equal(second, Assert.Single(result.GetProperty("projects").EnumerateArray()).GetProperty("registration").GetString());
            var removed = await Post(replaced, $"{registry}forget/{Version(two)}/{second}");
            Assert.Single(removed.GetProperty("entries").EnumerateArray());
            Assert.Empty(removed.GetProperty("projects").EnumerateArray());
            Assert.Equal(HttpStatusCode.NotFound, (await next.GetAsync(route + "/" + active, ct)).StatusCode);
            Assert.True(Directory.Exists(other));
            Assert.Empty(choices);
            var bytes = File.ReadAllBytes(file);
            bytes[^1] ^= 1;
            File.WriteAllBytes(file, bytes);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await replaced.PostAsync(registry + "open", null, ct)).StatusCode);
            Assert.Equal(bytes, File.ReadAllBytes(file));
            Assert.True(CreateHardLinkW(Path.Join(data, "link.bin"), file, IntPtr.Zero));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await replaced.PostAsync(registry + "open", null, ct)).StatusCode);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
