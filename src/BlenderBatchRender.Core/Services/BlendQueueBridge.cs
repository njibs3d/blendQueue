using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlenderBatchRender.Core.Models;

namespace BlenderBatchRender.Core.Services;

/// <summary>
/// Localhost loopback TCP bridge server allowing the Blender add-on and secondary blendQueue.exe
/// launches to enqueue .blend files into an already-running blendQueue instance.
/// </summary>
public sealed class BlendQueueBridgeServer : IDisposable
{
    private const int MaxPayloadBytes = 1024 * 1024;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Func<BridgeRequest, Task<BridgeResponse>> _handler;
    private readonly string _appVersion;
    private readonly string _executablePath;
    private readonly string? _bridgeFilePathOverride;
    private readonly CancellationTokenSource _cts = new();

    private TcpListener? _listener;
    private Task? _acceptLoopTask;
    private bool _disposed;

    public int Port { get; private set; }
    public string Token { get; private set; } = string.Empty;

    public BlendQueueBridgeServer(
        Func<BridgeRequest, Task<BridgeResponse>> handler,
        string appVersion = "1.0.0",
        string? executablePath = null,
        string? bridgeFilePathOverride = null)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "1.0.0" : appVersion;
        _executablePath = string.IsNullOrWhiteSpace(executablePath)
            ? (Environment.ProcessPath ?? string.Empty)
            : executablePath;
        _bridgeFilePathOverride = bridgeFilePathOverride;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_listener is not null)
            return;

        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;

        PersistBridgeInfo(active: true);
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                    break;
                await Task.Delay(50, ct).ConfigureAwait(false);
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

                var rawLine = await ReadLineBoundedAsync(stream, MaxPayloadBytes, timeoutCts.Token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(rawLine))
                    return;

                BridgeResponse response;
                try
                {
                    var request = JsonSerializer.Deserialize(rawLine, BridgeWireJsonContext.Default.BridgeRequest);
                    if (request is null)
                    {
                        response = ErrorResponse("Invalid JSON request.");
                    }
                    else if (!IsTokenValid(request.Token))
                    {
                        response = ErrorResponse("Unauthorized bridge token.");
                    }
                    else
                    {
                        response = await _handler(request).ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(response.AppVersion))
                            response.AppVersion = _appVersion;
                    }
                }
                catch (JsonException)
                {
                    response = ErrorResponse("Malformed JSON payload.");
                }
                catch (Exception ex)
                {
                    response = ErrorResponse(ex.Message);
                }

                var replyJson = JsonSerializer.Serialize(response, BridgeWireJsonContext.Default.BridgeResponse);
                var replyBytes = Utf8NoBom.GetBytes(replyJson + "\n");
                await stream.WriteAsync(replyBytes, timeoutCts.Token).ConfigureAwait(false);
                await stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch
            {
                // Ignore disconnected or timed-out local clients
            }
        }
    }

    private static async Task<string?> ReadLineBoundedAsync(NetworkStream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[1024];

        while (ms.Length < maxBytes)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0)
                break;

            var newlineIndex = Array.IndexOf(buffer, (byte)'\n', 0, read);
            if (newlineIndex >= 0)
            {
                ms.Write(buffer, 0, newlineIndex);
                break;
            }

            var allowed = (int)Math.Min(read, maxBytes - ms.Length);
            ms.Write(buffer, 0, allowed);
        }

        if (ms.Length == 0)
            return null;

        return Utf8NoBom.GetString(ms.ToArray()).TrimEnd('\r');
    }

    private bool IsTokenValid(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(Token))
            return false;

        var expectedBytes = Encoding.UTF8.GetBytes(Token);
        var actualBytes = Encoding.UTF8.GetBytes(candidate);
        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private BridgeResponse ErrorResponse(string message) => new()
    {
        Ok = false,
        Message = message,
        AppVersion = _appVersion
    };

    private void PersistBridgeInfo(bool active)
    {
        try
        {
            if (!active)
            {
                // Only clear active port/token if bridge.json still belongs to this server instance
                var current = SettingsStore.LoadBridgeInfo(_bridgeFilePathOverride);
                if (current is not null && current.Port != 0 && current.Port != Port)
                    return;
            }

            var info = new BridgeInfo
            {
                ProtocolVersion = 1,
                ExecutablePath = _executablePath,
                Port = active ? Port : 0,
                Token = active ? Token : string.Empty,
                Pid = active ? Environment.ProcessId : 0,
                UpdatedAtUtc = DateTime.UtcNow
            };
            SettingsStore.SaveBridgeInfo(info, _bridgeFilePathOverride);
        }
        catch
        {
            // Non-fatal if settings directory is read-only
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cts.Cancel();

        try { _listener?.Stop(); } catch { }
        _listener = null;

        PersistBridgeInfo(active: false);

        try { _acceptLoopTask?.Wait(250); } catch { }
        _cts.Dispose();
    }
}

/// <summary>
/// Client helper used by secondary blendQueue.exe launches to forward CLI arguments
/// to an already-running primary blendQueue instance.
/// </summary>
public static class BlendQueueBridgeClient
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static BridgeResponse? TrySend(
        BridgeRequest request,
        string? bridgeFilePathOverride = null,
        int timeoutMs = 1200)
    {
        try
        {
            return TrySendAsync(request, bridgeFilePathOverride, timeoutMs).GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }

    public static async Task<BridgeResponse?> TrySendAsync(
        BridgeRequest request,
        string? bridgeFilePathOverride = null,
        int timeoutMs = 1200)
    {
        var info = SettingsStore.LoadBridgeInfo(bridgeFilePathOverride);
        if (info is null || info.Port <= 0 || string.IsNullOrWhiteSpace(info.Token))
            return null;

        request.Token = info.Token;

        using var cts = new CancellationTokenSource(timeoutMs);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, info.Port, cts.Token).ConfigureAwait(false);
            client.NoDelay = true;

            using var stream = client.GetStream();
            var payload = JsonSerializer.Serialize(request, BridgeWireJsonContext.Default.BridgeRequest) + "\n";
            var bytes = Utf8NoBom.GetBytes(payload);
            await stream.WriteAsync(bytes, cts.Token).ConfigureAwait(false);
            await stream.FlushAsync(cts.Token).ConfigureAwait(false);

            using var reader = new StreamReader(stream, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
            var responseLine = await reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseLine))
                return null;

            return JsonSerializer.Deserialize(responseLine, BridgeWireJsonContext.Default.BridgeResponse);
        }
        catch
        {
            return null;
        }
    }
}
