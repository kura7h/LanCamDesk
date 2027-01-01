using LanCamDesk.Desktop.Models;
using LibVLCSharp.Shared;

namespace LanCamDesk.Desktop.Services;

public sealed record StreamStateChangedEventArgs(StreamState State, string? ErrorMessage = null);

/// <summary>Live RTSP playback abstraction (implemented with LibVLCSharp).</summary>
public interface IStreamPlayer : IDisposable
{
    /// <summary>The player bound to the Avalonia <c>VideoView</c>; <c>null</c> if LibVLC failed to load.</summary>
    MediaPlayer? MediaPlayer { get; }

    /// <summary>True when the underlying playback backend initialized successfully.</summary>
    bool IsAvailable { get; }

    string? InitializationError { get; }

    bool Mute { get; set; }

    /// <summary>Raised on a LibVLC/background thread.</summary>
    event EventHandler<StreamStateChangedEventArgs>? StateChanged;

    Task PlayAsync(string rtspUri, bool mute, CancellationToken cancellationToken = default);

    Task StopAsync();
}

/// <summary>
/// LibVLC-based player tuned for low-latency RTSP. Tries RTSP-over-TCP first
/// (most reliable through Wi-Fi/VPNs) and falls back once to UDP if the stream
/// cannot be opened.
/// </summary>
public sealed class LibVlcStreamPlayer : IStreamPlayer
{
    private const int NetworkCachingMs = 300;
    private static readonly TimeSpan SurfaceWaitTimeout = TimeSpan.FromSeconds(3);

    private readonly LibVLC? _libVlc;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MediaPlayer? _player;
    private Media? _media;
    private string? _currentUri;
    private bool _usingTcp;
    private bool _hasPlayed;
    private bool _stopRequested;
    private bool _mute;
    private int _playGeneration;
    private int _disposed;

    public LibVlcStreamPlayer()
    {
        try
        {
            Core.Initialize();
            _libVlc = new LibVLC("--no-video-title-show", "--no-osd", "--no-snapshot-preview", "--no-stats");
            _libVlc.Log += OnLibVlcLog;
            _player = new MediaPlayer(_libVlc) { EnableHardwareDecoding = true };
            _player.Opening += (_, _) => OnOpening();
            _player.Playing += OnPlaying;
            _player.EncounteredError += OnEncounteredError;
            _player.EndReached += OnEndReached;
            _player.Stopped += (_, _) => { if (_stopRequested) Raise(StreamState.Stopped); };
        }
        catch (Exception ex)
        {
            InitializationError = "The video engine (LibVLC) could not be initialized: " + ex.Message;
            AppLog.Error("LibVLC initialization failed.", ex);
        }
    }

    public event EventHandler<StreamStateChangedEventArgs>? StateChanged;

    public MediaPlayer? MediaPlayer => _player;

    public bool IsAvailable => _player is not null;

    public string? InitializationError { get; }

    public bool Mute
    {
        get => _mute;
        set
        {
            _mute = value;
            if (_player is not null) _player.Mute = value;
        }
    }

    public async Task PlayAsync(string rtspUri, bool mute, CancellationToken cancellationToken = default)
    {
        var player = _player ?? throw new InvalidOperationException(InitializationError ?? "Video engine unavailable.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync();
            await WaitForVideoSurfaceAsync(player, cancellationToken);

            _mute = mute;
            _currentUri = rtspUri;
            _hasPlayed = false;
            var gen = Interlocked.Increment(ref _playGeneration);
            await Task.Run(() => StartMedia(useTcp: true, gen), cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        var player = _player;
        if (player is null) return;
        Interlocked.Increment(ref _playGeneration);
        _currentUri = null;
        _stopRequested = true;
        // MediaPlayer.Stop() blocks while LibVLC tears down the RTSP session; keep it off the UI thread.
        await Task.Run(() => player.Stop());
        var media = _media;
        _media = null;
        media?.Dispose();
    }

    /// <summary>
    /// The VideoView provides its native window handle asynchronously after it is
    /// shown. Playing before that would make LibVLC open its own top-level window.
    /// </summary>
    private static async Task WaitForVideoSurfaceAsync(MediaPlayer player, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + SurfaceWaitTimeout;
        while (player.Hwnd == IntPtr.Zero)
        {
            if (DateTime.UtcNow > deadline)
                throw new InvalidOperationException("The video surface is not ready. Please try again.");
            await Task.Delay(30, cancellationToken);
        }
    }

    private void StartMedia(bool useTcp, int generation)
    {
        var player = _player;
        var uri = _currentUri;
        if (player is null || _libVlc is null || uri is null || generation != Volatile.Read(ref _playGeneration)) return;

        _usingTcp = useTcp;
        _stopRequested = false;
        var media = new Media(_libVlc, uri, FromType.FromLocation);
        media.AddOption($":network-caching={NetworkCachingMs}");
        media.AddOption(":clock-jitter=0");
        media.AddOption(":clock-synchro=0");
        if (useTcp) media.AddOption(":rtsp-tcp");

        var previous = _media;
        _media = media;
        player.Mute = _mute;
        var started = player.Play(media);
        previous?.Dispose();

        if (!started)
        {
            AppLog.Error($"LibVLC failed to start playback for {AppLog.Redactor.Redact(uri)}.");
            Raise(StreamState.Error, "The video engine could not start the live stream.");
            return;
        }

        AppLog.Info($"Opening stream {AppLog.Redactor.Redact(uri)} via {(useTcp ? "RTSP/TCP" : "RTSP/UDP")}.");
    }

    private void OnOpening()
    {
        if (_stopRequested) return;
        Raise(StreamState.Opening);
    }

    private void OnPlaying(object? sender, EventArgs e)
    {
        if (_stopRequested) return;
        _hasPlayed = true;
        if (_player is not null && _player.Mute != _mute)
        {
            // Audio output may not exist before playback starts; re-apply mute.
            ThreadPool.QueueUserWorkItem(_ => { try { if (_player is not null) _player.Mute = _mute; } catch (ObjectDisposedException) { } });
        }
        Raise(StreamState.Playing);
    }

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        if (_stopRequested) return;
        var generation = Volatile.Read(ref _playGeneration);
        if (!_hasPlayed && _usingTcp && _currentUri is not null)
        {
            AppLog.Warn("RTSP over TCP failed; retrying over UDP.");
            // Never call back into LibVLC from its own event thread.
            ThreadPool.QueueUserWorkItem(_ => RetryOverUdp(generation));
            return;
        }

        Raise(StreamState.Error, _hasPlayed
            ? "The live stream was interrupted. Press Reconnect to try again."
            : "The live stream could not be opened. Check the host, RTSP port and Camera Account credentials.");
    }

    private void RetryOverUdp(int generation)
    {
        if (!_gate.Wait(TimeSpan.FromSeconds(5))) return;
        try
        {
            if (_currentUri is null || _stopRequested || Volatile.Read(ref _disposed) == 1 || generation != Volatile.Read(ref _playGeneration)) return;
            _player?.Stop();
            StartMedia(useTcp: false, generation);
        }
        catch (Exception ex)
        {
            AppLog.Error("UDP fallback failed.", ex);
            Raise(StreamState.Error, "The live stream could not be opened.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private void OnEndReached(object? sender, EventArgs e)
    {
        if (_stopRequested) return;
        Raise(StreamState.Error, "The live stream ended unexpectedly. Press Reconnect to try again.");
    }

    private void OnLibVlcLog(object? sender, LogEventArgs e)
    {
        if (e.Level != LogLevel.Error || _stopRequested || Volatile.Read(ref _disposed) == 1) return;
        AppLog.Warn($"[vlc/{e.Module ?? "core"}] {e.Message}");
    }

    private void Raise(StreamState state, string? error = null) =>
        StateChanged?.Invoke(this, new StreamStateChangedEventArgs(state, error));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _stopRequested = true;
        var player = _player;
        _player = null;
        try
        {
            player?.Stop();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Error while stopping the player.", ex);
        }
        player?.Dispose();
        _media?.Dispose();
        _media = null;
        if (_libVlc is not null)
        {
            _libVlc.Log -= OnLibVlcLog;
            _libVlc.Dispose();
        }
        AppLog.Info("Video engine disposed.");
    }
}
