using System.Net;
using JasbyteArchive.Api.Endpoints;
using JasbyteArchive.Api.Repositories;
using JasbyteArchive.Api.Services;

namespace JasbyteArchive.Api;

internal enum ServerMode { Dev, Built }

internal static class LocalServer
{
    private const string ApiHost = "127.0.0.1:8000";
    private const string DevHost = "127.0.0.1:4321";

    internal static ServerMode ParseMode(string[] args) => args switch
    {
        ["--mode", "dev"] => ServerMode.Dev,
        ["--mode", "built"] => ServerMode.Built,
        _ => throw new InvalidOperationException("실행 옵션은 --mode dev 또는 --mode built 입니다.")
    };

    internal static void ValidateSettings(Func<string, string?> read)
    {
        if (read("APP_HOST") is not (null or "127.0.0.1") ||
            read("APP_PORT") is not (null or "8000") ||
            read("AI_ENABLED") is not (null or "false"))
        {
            throw new InvalidOperationException("APP_HOST=127.0.0.1, APP_PORT=8000, AI_ENABLED=false만 허용합니다.");
        }
    }

    internal static WebApplication Create(ServerMode mode, string baseDirectory, int port = 8000, string? dataDirectory = null,
        GetImage? imageTransport = null, Func<Task<string?>>? pickProject = null, IHarnessProtection? protection = null)
    {
        var dist = mode == ServerMode.Built ? StaticUi.FindRoot(baseDirectory) : null;

        // 기본 호스트 설정에서 추가 리스너나 전달 헤더 처리를 가져오지 않는다.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Listen(IPAddress.Loopback, port);
        });
        builder.Host.UseConsoleLifetime();
        builder.Services.AddRouting();
        var endpoints = new ArchiveEndpoints(dataDirectory, imageTransport, pickProject, protection);
        builder.Services.AddSingleton(endpoints);

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            var expected = mode == ServerMode.Built ? $"127.0.0.1:{context.Connection.LocalPort}" : ApiHost;
            if (!IsAllowed(context.Request.Headers, mode, expected))
            {
                await Error(403, "FORBIDDEN", "허용되지 않은 요청입니다.").ExecuteAsync(context);
                return;
            }
            await next(context);
        });

        app.MapGet("/api/v1/health", () => Results.Json(new { status = "ok" }));
        endpoints.Map(app);
        app.MapGet("/api/{**path}", () => Error(404, "NOT_FOUND", "요청한 API를 찾을 수 없습니다."));
        if (dist is not null)
            StaticUi.Mount(app, dist);
        return app;
    }

    internal static bool IsAllowed(IHeaderDictionary headers, ServerMode mode, string expected = ApiHost)
    {
        if (headers.Host.Count != 1)
            return false;
        var host = headers.Host[0];
        if (host != expected && !(mode == ServerMode.Dev && host == DevHost))
            return false;
        return !headers.TryGetValue("Origin", out var origins) ||
               (origins.Count == 1 && origins[0] == $"http://{host}");
    }

    private static IResult Error(int status, string code, string message) =>
        Results.Json(new { error = new { code, message } }, statusCode: status);
}
