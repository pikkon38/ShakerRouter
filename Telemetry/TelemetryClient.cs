using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Grpc.Net.Client;
using Sc.Game.Telemetry.V1;

namespace ShakerRouter.Telemetry;

public enum TelemetryState
{
    Stopped,
    Waiting,
    NeedsPassphrase,
    WrongPassphrase,
    Connected,
    Streaming,
}

/// <summary>
/// Connects to the game's telemetry service (gRPC on 127.0.0.1:2942 by default), streams frames
/// into a <see cref="TelemetryFeed"/>, and reconnects on its own when the game restarts.
/// Read only: this never sends game actions.
/// </summary>
public sealed class TelemetryClient : IDisposable
{
    public const string DefaultAddress = "127.0.0.1:2942";

    /// <summary>After this long without a frame, continuous effects stop.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(1);

    private readonly TelemetryFeed _feed;
    private readonly TelemetryMapper _mapper;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private long _lastFrameTicks;
    private int _framesThisSecond;

    public TelemetryClient(TelemetryFeed feed)
    {
        _feed = feed;
        _mapper = new TelemetryMapper(feed);
    }

    /// <summary>Raised from a worker thread.</summary>
    public event Action<TelemetryState, string>? StatusChanged;

    public TelemetryState State { get; private set; } = TelemetryState.Stopped;

    public bool IsRunning => _cts != null;

    /// <summary>Frames received in the last second, for the status line.</summary>
    public int FramesPerSecond { get; private set; }

    /// <param name="address">host:port or an http:// URI.</param>
    /// <param name="passphrase">Called before each connection attempt. Returns null when none is known yet.</param>
    public void Start(string address, Func<string?> passphrase)
    {
        Stop();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _loop = Task.Run(() => RunAsync(address, passphrase, ct));
        _ = Task.Run(() => WatchdogAsync(ct));
    }

    public void Stop()
    {
        var cts = _cts;
        if (cts == null) return;
        _cts = null;
        cts.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch { /* cancelled */ }
        cts.Dispose();
        _loop = null;
        _mapper.Reset();
        FramesPerSecond = 0;
        Report(TelemetryState.Stopped, "Telemetry off");
    }

    public void Dispose() => Stop();

    private async Task RunAsync(string address, Func<string?> passphrase, CancellationToken ct)
    {
        string uri = NormalizeAddress(address);
        var delay = TimeSpan.FromSeconds(1);

        while (!ct.IsCancellationRequested)
        {
            string? pass = passphrase();
            if (pass == null)
            {
                Report(TelemetryState.NeedsPassphrase,
                    "Telemetry: no passphrase. Start the game once with telemetry on, or paste it from Options > Comms.");
                await Sleep(TimeSpan.FromSeconds(3), ct);
                continue;
            }

            try
            {
                using var handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(5),
                    KeepAlivePingDelay = TimeSpan.FromSeconds(10),
                    KeepAlivePingTimeout = TimeSpan.FromSeconds(5),
                };
                using var channel = GrpcChannel.ForAddress(uri, new GrpcChannelOptions { HttpHandler = handler, DisposeHttpClient = false });
                var client = new GameTelemetryService.GameTelemetryServiceClient(channel);
                var headers = new Metadata { { "authorization", "Bearer " + pass } };

                using var call = client.TelemetryStream(new TelemetryStreamRequest(), headers, cancellationToken: ct);
                _mapper.Reset();

                // A game on the main menu may not send frames, so an open stream counts as connected.
                await call.ResponseHeadersAsync;
                Report(TelemetryState.Connected, $"Telemetry: connected to {address}. Waiting for data...");
                delay = TimeSpan.FromSeconds(1);

                while (await call.ResponseStream.MoveNext(ct))
                {
                    _mapper.Apply(call.ResponseStream.Current);
                    Interlocked.Exchange(ref _lastFrameTicks, Stopwatch.GetTimestamp());
                    Interlocked.Increment(ref _framesThisSecond);
                }

                Report(TelemetryState.Waiting, "Telemetry: the game closed the stream. Reconnecting...");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && ct.IsCancellationRequested)
            {
                break;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated)
            {
                Report(TelemetryState.WrongPassphrase,
                    "Telemetry: the game refused the passphrase. Copy it again from Options > Comms, FOIP, VR & Head Tracking.");
                delay = TimeSpan.FromSeconds(5);
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.ResourceExhausted)
            {
                delay = TimeSpan.FromSeconds(1);
            }
            catch (Exception)
            {
                Report(TelemetryState.Waiting,
                    $"Telemetry: waiting for Star Citizen on {address}. Check Options > Comms: Local Services Access = Local Only, Game Telemetry = Yes.");
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 5));
            }

            _mapper.Reset();
            await Sleep(delay, ct);
        }
    }

    /// <summary>Clears stale values and keeps the frame rate fresh for the status line.</summary>
    private async Task WatchdogAsync(CancellationToken ct)
    {
        bool stale = true;
        while (!ct.IsCancellationRequested)
        {
            await Sleep(TimeSpan.FromSeconds(1), ct);
            if (ct.IsCancellationRequested) break;

            FramesPerSecond = Interlocked.Exchange(ref _framesThisSecond, 0);
            long last = Interlocked.Read(ref _lastFrameTicks);
            bool nowStale = last == 0 || Stopwatch.GetElapsedTime(last) > StaleAfter;

            if (nowStale && !stale) _feed.Clear();
            if (State is TelemetryState.Connected or TelemetryState.Streaming)
            {
                if (nowStale)
                    Report(TelemetryState.Connected, "Telemetry: connected. No data right now (main menu or loading).");
                else
                    Report(TelemetryState.Streaming, $"Telemetry: live, {FramesPerSecond} updates/s");
            }
            stale = nowStale;
        }
    }

    private void Report(TelemetryState state, string text)
    {
        State = state;
        StatusChanged?.Invoke(state, text);
    }

    private static async Task Sleep(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, ct); } catch (OperationCanceledException) { }
    }

    public static string NormalizeAddress(string? address)
    {
        string a = string.IsNullOrWhiteSpace(address) ? DefaultAddress : address.Trim();
        return a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || a.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? a
            : "http://" + a;
    }
}
