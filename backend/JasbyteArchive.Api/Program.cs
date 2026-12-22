using JasbyteArchive.Api;

try
{
    LocalServer.ValidateSettings(Environment.GetEnvironmentVariable);
    if (args is ["restore" or "rescue-notes", ..]) return RestoreCommand.Run(args);
    var mode = LocalServer.ParseMode(args);
    await using var app = LocalServer.Create(mode, AppContext.BaseDirectory,
        dataDirectory: Environment.GetEnvironmentVariable("ARCHIVE_DATA_DIR"));
    app.Lifetime.ApplicationStarted.Register(() =>
        Console.WriteLine("Jasbyte Archive · http://127.0.0.1:8000"));
    await app.RunAsync();
    return 0;
}
catch (InvalidOperationException error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
catch (IOException)
{
    Console.Error.WriteLine("서버를 시작할 수 없습니다. 8000번 포트와 빌드 폴더를 확인하세요.");
    return 1;
}
catch (UnauthorizedAccessException)
{
    Console.Error.WriteLine("빌드 폴더 접근 권한을 확인하세요.");
    return 1;
}
