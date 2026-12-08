using NAudio.Wave;
using System.Collections.Concurrent;

namespace TwitchTtsApp;

public sealed record TtsItem(string Id, string User, string Text, string? AudioPath);

public sealed class TtsQueue
{
    private readonly ConcurrentQueue<TtsItem> queue = new();
    private readonly AppConfig config;
    private readonly TtsEngine engine;
    private readonly object playerLock = new();
    private readonly SemaphoreSlim playbackLock = new(1, 1);
    private IWavePlayer? player;
    private TtsItem? current;

    public TtsQueue(AppConfig config, TtsEngine engine)
    {
        this.config = config;
        this.engine = engine;
    }

    public IReadOnlyCollection<TtsItem> Items => queue.ToArray();
    public TtsItem? Current => current;
    public event Action<Exception>? PlaybackError;

    public async Task AddAsync(
        string user,
        string text,
        CancellationToken cancellationToken,
        bool forceLocalPlayback = false)
    {
        var path = await engine.SynthesizeAsync(text, cancellationToken);
        queue.Enqueue(new TtsItem(Guid.NewGuid().ToString("N"), user, text, path));
        if (config.LocalPlayback || forceLocalPlayback)
            _ = Task.Run(() => PlayQueuedAsync(cancellationToken), cancellationToken);
    }

    public void Skip()
    {
        lock (playerLock)
            player?.Stop();
    }

    public void TogglePause()
    {
        lock (playerLock)
        {
            if (player is WaveOutEvent waveOut)
            {
                if (waveOut.PlaybackState == PlaybackState.Paused)
                    waveOut.Play();
                else
                    waveOut.Pause();
            }
        }
    }

    public void Clear()
    {
        while (queue.TryDequeue(out _)) { }
        current = null;
    }

    private async Task PlayQueuedAsync(CancellationToken cancellationToken)
    {
        await playbackLock.WaitAsync(cancellationToken);
        try
        {
            while (queue.TryDequeue(out var item))
            {
                current = item;
                if (string.IsNullOrWhiteSpace(item.AudioPath) || !File.Exists(item.AudioPath))
                    continue;
                try
                {
                    await PlayItemAsync(item.AudioPath, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    PlaybackError?.Invoke(ex);
                }
            }
        }
        finally
        {
            current = null;
            playbackLock.Release();
        }
    }

    private async Task PlayItemAsync(string audioPath, CancellationToken cancellationToken)
    {
        await using var reader = new AudioFileReader(audioPath);
        var completed = new TaskCompletionSource<StoppedEventArgs>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var waveOut = new WaveOutEvent
        {
            DeviceNumber = AudioOutputDeviceService.ResolveDeviceNumber(config),
            Volume = config.VolumePercent / 100f
        };
        waveOut.PlaybackStopped += (_, args) =>
        {
            if (args.Exception is null)
                completed.TrySetResult(args);
            else
                completed.TrySetException(args.Exception);
        };

        try
        {
            lock (playerLock)
            {
                player = waveOut;
                waveOut.Init(reader);
                waveOut.Play();
            }

            await completed.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            lock (playerLock)
            {
                if (ReferenceEquals(player, waveOut))
                    player = null;
            }
            waveOut.Dispose();
        }
    }
}
