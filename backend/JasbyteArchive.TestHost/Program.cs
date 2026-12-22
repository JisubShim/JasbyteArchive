using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using JasbyteArchive.Api;

// No paths, listener settings or application data are accepted from the caller.
var root = Directory.CreateTempSubdirectory("jasbyte-test-");
try
{
    using var listener = new MeterListener();
    var timings = new ConcurrentQueue<(string Name, double Elapsed)>();
    int copies = 0;
    if (args is ["--measure"])
    {
        listener.InstrumentPublished = (instrument, meter) =>
        {
            if (instrument.Meter.Name == "JasbyteArchive") meter.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((instrument, elapsed, _, _) =>
            timings.Enqueue((instrument.Name, elapsed)));
        listener.SetMeasurementEventCallback<int>((instrument, value, _, _) =>
        {
            if (instrument.Name == "archive.png.copy") Interlocked.Add(ref copies, value);
        });
        listener.Start();
    }
    // The browser test host never contacts an external image server.
    await using var app = LocalServer.Create(ServerMode.Built, AppContext.BaseDirectory, 0, root.FullName,
        (url, count, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (!url.StartsWith("https://velog.velcdn.com/images/fixture/",StringComparison.Ordinal))
                throw new JasbyteArchive.Api.Domain.ArchiveError(502,"IMAGE_REMOTE","예시 이미지를 받을 수 없습니다.");
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
            count(png.Length);
            return Task.FromResult((png,"image/png"));
        });
    await app.StartAsync();
    try
    {
        var url = app.Urls.Single();
        if (new Uri(url).Port == 8000) throw new InvalidOperationException("테스트 전용 포트가 필요합니다.");
        Console.WriteLine(JsonSerializer.Serialize(new { url, root = root.FullName }));
        using var process = Process.GetCurrentProcess();
        while (await Console.In.ReadLineAsync() is "metrics")
        {
            var events = timings.ToArray();
            timings.Clear();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                cpu = process.TotalProcessorTime.TotalMilliseconds,
                copies = Interlocked.Exchange(ref copies, 0),
                scans = events.Where(e => e.Name == "archive.scan").Select(e => e.Elapsed),
                waits = events.Where(e => e.Name == "archive.gate.wait").Select(e => e.Elapsed)
            }));
        }
    }
    finally { await app.StopAsync(); }
}
finally { root.Delete(recursive: true); }
