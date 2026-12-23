using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using JasbyteArchive.Api.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32.SafeHandles;

namespace JasbyteArchive.Launcher;

internal static class McpPipe
{
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private static readonly string Name = PipeName();

    private static string PipeName()
    {
        using var self = Process.GetCurrentProcess();
        var path = Encoding.UTF8.GetBytes(Environment.ProcessPath!.ToUpperInvariant());
        return $"JasbyteArchive.Mcp.{self.SessionId}." +
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(path));
    }
    private sealed record Call(string Name, JsonElement Args);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);

    private static bool SameProgram(int id)
    {
        using var process = Process.GetProcessById(id);
        using var self = Process.GetCurrentProcess();
        return self.SessionId == process.SessionId && Environment.ProcessPath is { } path &&
            path.Equals(process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task WriteAsync(Stream stream, byte[] data, CancellationToken token)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
        await stream.WriteAsync(length, token);
        await stream.WriteAsync(data, token);
    }

    private static async Task<byte[]> ReadAsync(Stream stream, int max, CancellationToken token)
    {
        var length = new byte[4];
        await stream.ReadExactlyAsync(length, token);
        var count = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (count < 1 || count > max) throw new InvalidDataException();
        var data = new byte[count];
        await stream.ReadExactlyAsync(data, token);
        return data;
    }

    internal static async Task<string?> SendAsync(string name, JsonElement args, CancellationToken token)
    {
        _ = Api.Services.McpQuery.Parse(name, args);
        var data = JsonSerializer.SerializeToUtf8Bytes(new Call(name, args));
        if (data.Length > 8192) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(53));
        using var client = new NamedPipeClientStream(".", Name, PipeDirection.InOut, Options);
        await client.ConnectAsync(1500, timeout.Token);
        if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out int pid) || !SameProgram(pid)) return null;
        await WriteAsync(client, data, timeout.Token);
        return Encoding.UTF8.GetString(await ReadAsync(client, 400000, timeout.Token));
    }

    internal static void Attach(WebApplication app, Func<string, string, CancellationToken, Task<bool>> approve,
        TimeProvider? clock = null)
    {
        var endpoints = app.Services.GetRequiredService<ArchiveEndpoints>();
        endpoints.MapMcp(app, clock);
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            _ = ListenAsync(endpoints, approve, app.Lifetime.ApplicationStopping);
        });
    }

    // Serve a single approval at a time. A busy or absent desktop never implies consent.
    private static async Task ListenAsync(ArchiveEndpoints endpoints,
        Func<string, string, CancellationToken, Task<bool>> approve, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);
                await pipe.WaitForConnectionAsync(stop);
                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid) || !SameProgram(pid)) continue;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(50));
                var token = timeout.Token;
                var request = JsonSerializer.Deserialize<Call>(await ReadAsync(pipe, 8192, token))!;
                // One request per connection. EOF or a second frame invalidates an open preview.
                var closed = pipe.ReadAsync(new byte[1], token).AsTask();
                try
                {
                    var pending = endpoints.QueryAsync(request.Name, request.Args, approve, token);
                    if (await Task.WhenAny(pending, closed) == closed) timeout.Cancel();
                    var result = await pending;
                    if (result != null && !closed.IsCompleted)
                        await WriteAsync(pipe, Encoding.UTF8.GetBytes(result), token);
                }
                finally
                {
                    timeout.Cancel();
                    try { await closed; }
                    catch (OperationCanceledException) { }
                }
            }
            catch (Exception) when (!stop.IsCancellationRequested)
            {
                // Refuse this call without leaking its details. Back off if another instance owns the pipe.
                await Task.Delay(150, CancellationToken.None);
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
        }
    }
}
