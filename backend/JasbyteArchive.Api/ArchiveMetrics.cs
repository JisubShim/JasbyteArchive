using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace JasbyteArchive.Api;

internal static class ArchiveMetrics
{
    private static readonly Meter Meter = new("JasbyteArchive");
    private static readonly Histogram<double> Scan = Meter.CreateHistogram<double>("archive.scan", "ms");
    private static readonly Histogram<double> Wait = Meter.CreateHistogram<double>("archive.gate.wait", "ms");
    internal static readonly Counter<int> PublicCopies = Meter.CreateCounter<int>("archive.png.copy");

    internal static void RecordWait(long start) =>
        Wait.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);

    internal static ScanTimer StartScan() => new(Stopwatch.GetTimestamp());

    internal readonly struct ScanTimer(long start) : IDisposable
    {
        public void Dispose() => Scan.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
}
