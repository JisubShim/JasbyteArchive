using System.Net;
using System.Text.Json;
using JasbyteArchive.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace JasbyteArchive.Tests;

public sealed class FoundationTests : IDisposable
{
    private const string ApiHost = "127.0.0.1:8000";
    private const string DevHost = "127.0.0.1:4321";
    private const string Health = "/api/v1/health";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("jasbyte-test-");

    public void Dispose() => root.Delete(recursive: true);

    private static async Task<HttpClient> StartAsync(WebApplication app)
    {
        await app.StartAsync(TestContext.Current.CancellationToken);
        var address = new Uri(Assert.Single(app.Urls));
        Assert.Equal("127.0.0.1", address.Host);
        var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = address };
        client.DefaultRequestHeaders.Host = ApiHost;
        return client;
    }

    [Fact]
    public async Task DevelopmentDoesNotRequireUiOrData()
    {
        var data = Path.Join(root.FullName, "unused");
        LocalServer.ValidateSettings(name => name == "ARCHIVE_DATA_DIR" ? data : null);
        await using var app = LocalServer.Create(ServerMode.Dev, root.FullName, 0);
        using var client = await StartAsync(app);
        var token = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync(Health, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"status":"ok"}""", await response.Content.ReadAsStringAsync(token));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        client.DefaultRequestHeaders.Host = DevHost;
        client.DefaultRequestHeaders.Add("Origin", $"http://{DevHost}");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Health, token)).StatusCode);
        Assert.False(Directory.Exists(data));
    }

    [Theory]
    [InlineData("outside.invalid", null)]
    [InlineData(ApiHost, "null")]
    [InlineData(ApiHost, "http://outside.invalid")]
    [InlineData(ApiHost, "http://" + DevHost)]
    public async Task RejectsUntrustedRequests(string host, string? origin)
    {
        await using var app = LocalServer.Create(ServerMode.Dev, root.FullName, 0);
        using var client = await StartAsync(app);
        client.DefaultRequestHeaders.Host = host;
        if (origin is not null)
            client.DefaultRequestHeaders.Add("Origin", origin);
        using var response = await client.GetAsync(Health, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void MissingOrDuplicateHeadersAreRejected()
    {
        var headers = new HeaderDictionary();
        Assert.False(LocalServer.IsAllowed(headers, ServerMode.Dev));
        headers.Append("Host", ApiHost);
        headers.Append("Host", ApiHost);
        Assert.False(LocalServer.IsAllowed(headers, ServerMode.Dev));
        headers["Host"] = ApiHost;
        headers.Append("Origin", $"http://{ApiHost}");
        headers.Append("Origin", $"http://{ApiHost}");
        Assert.False(LocalServer.IsAllowed(headers, ServerMode.Dev));
    }

    [Fact]
    public void RejectsChangesToLocalSettings()
    {
        foreach (var name in new[] { "APP_HOST", "APP_PORT", "AI_ENABLED" })
            Assert.Throws<InvalidOperationException>(() =>
                LocalServer.ValidateSettings(key => key == name ? "true" : null));
        Assert.Throws<InvalidOperationException>(() => LocalServer.ParseMode(["--mode", "public"]));
    }

    [Fact]
    public async Task UpdatedPagesReferToCurrentAssetsWithoutCachingOldHtmlOrMissingFiles()
    {
        var backend = root.CreateSubdirectory("backend");
        File.WriteAllText(Path.Join(backend.FullName, "JasbyteArchive.slnx"), "");
        var dist = root.CreateSubdirectory("frontend/dist");
        var settings = dist.CreateSubdirectory("settings");
        var assets = dist.CreateSubdirectory("_astro");
        var home = Path.Join(dist.FullName, "index.html");
        const string oldCss = "Shell.old00_01.css";
        const string newCss = "Shell.new00-02.css";
        File.WriteAllText(home, $"<link rel='stylesheet' href='/_astro/{oldCss}'>");
        File.WriteAllText(Path.Join(settings.FullName, "index.html"), "settings");
        File.WriteAllText(Path.Join(assets.FullName, oldCss), "nav { width: 1px }");
        File.WriteAllText(Path.Join(assets.FullName, "app.abc12345.js"), "export {}");
        File.WriteAllText(Path.Join(assets.FullName, "plain.css"), "body {}");
        await using var app = LocalServer.Create(ServerMode.Built, backend.FullName, 0);
        using var client = await StartAsync(app);
        client.DefaultRequestHeaders.Host = client.BaseAddress!.Authority;
        var token = TestContext.Current.CancellationToken;

        foreach (var url in new[] { "/", "/index.html", "/settings/", "/settings/index.html?x=1" })
        {
            using var page = await client.GetAsync(url, token);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.True(page.Headers.CacheControl?.NoStore);
        }
        Assert.Contains(oldCss, await client.GetStringAsync("/", token));
        File.Delete(Path.Join(assets.FullName, oldCss));
        File.WriteAllText(Path.Join(assets.FullName, newCss), "nav { width: 2px }");
        File.WriteAllText(home, $"<link rel='stylesheet' href='/_astro/{newCss}'>");
        Assert.Contains(newCss, await client.GetStringAsync("/", token));

        using var missing = await client.GetAsync("/_astro/" + oldCss, token);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(missing.Headers.CacheControl?.NoStore);
        using var plain = await client.GetAsync("/_astro/plain.css", token);
        Assert.True(plain.Headers.CacheControl?.NoCache);
        foreach (var asset in new[] { newCss, "app.abc12345.js" })
        {
            using var response = await client.GetAsync("/_astro/" + asset, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var policy = response.Headers.CacheControl;
            Assert.NotNull(policy);
            Assert.True(policy.Private);
            Assert.Equal(TimeSpan.FromDays(365), policy.MaxAge);
            Assert.Contains(policy.Extensions, header => header.Name == "immutable");
        }
    }

    [Fact]
    public async Task BuiltUiCannotShadowApi()
    {
        var backend = root.CreateSubdirectory("backend");
        File.WriteAllText(Path.Join(backend.FullName, "JasbyteArchive.slnx"), "");
        var error = Assert.Throws<InvalidOperationException>(() => StaticUi.FindRoot(backend.FullName));
        Assert.Contains("npm.cmd run build", error.Message);
        var dist = root.CreateSubdirectory("frontend/dist");
        var api = dist.CreateSubdirectory("api");
        File.WriteAllText(Path.Join(dist.FullName, "index.html"), "home");
        File.WriteAllText(Path.Join(api.FullName, "unknown.html"), "must not be served");
        await using var app = LocalServer.Create(ServerMode.Built, backend.FullName, 0);
        using var client = await StartAsync(app);
        client.DefaultRequestHeaders.Host = client.BaseAddress!.Authority;
        var token = TestContext.Current.CancellationToken;
        Assert.Equal("home", await client.GetStringAsync("/", token));
        foreach (var path in new[] { "/api", "/api/unknown", "/api/unknown.html" })
        {
            using var response = await client.GetAsync(path, token);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            Assert.Equal("NOT_FOUND", json.RootElement.GetProperty("error").GetProperty("code").GetString());
        }
        client.DefaultRequestHeaders.Host = DevHost;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/", token)).StatusCode);
    }
}
