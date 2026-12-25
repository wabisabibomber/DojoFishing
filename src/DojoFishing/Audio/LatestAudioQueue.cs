using System.Threading.Channels;

namespace DojoFishing.Audio;

public sealed record AudioPacket(float[] Samples, bool Gap, double CapturedSeconds, double SilenceMs);
public sealed record QueuedAudio(AudioPacket Packet, long Generation);

/// <summary>Bounded, non-blocking producer queue. A recovery invalidates queued and in-flight analysis.</summary>
public sealed class LatestAudioQueue(int capacity = 32)
{
    private readonly object sync = new();
    private readonly Queue<QueuedAudio> pending = new();
    private readonly Channel<bool> signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    { FullMode = BoundedChannelFullMode.DropWrite });
    private long generation;
    public long Recoveries { get { lock (sync) return generation; } }

    public void Enqueue(AudioPacket packet)
    {
        lock (sync)
        {
            if (pending.Count >= capacity) { pending.Clear(); generation++; }
            pending.Enqueue(new(packet, generation));
            signal.Writer.TryWrite(true);
        }
    }

    public async ValueTask<QueuedAudio> ReadAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            lock (sync) { if (pending.TryDequeue(out var packet)) return packet; }
            await signal.Reader.ReadAsync(token);
        }
    }

    // Also handle an old packet after a long scheduling pause without waiting for the queue to fill.
    public bool RecoverDelayed(QueuedAudio current, double nowSeconds, double maximumAgeSeconds)
    {
        lock (sync)
        {
            if (current.Generation != generation) return false;
            QueuedAudio? newest = pending.Count > 0 ? pending.Last() : null;
            pending.Clear();
            generation++;
            if (newest != null && nowSeconds - newest.Packet.CapturedSeconds <= maximumAgeSeconds)
                pending.Enqueue(new(newest.Packet, generation));
            signal.Writer.TryWrite(true);
            return true;
        }
    }

    // Fence publication and sequence dispatch against a concurrent overflow on the capture callback.
    // Actions must stay short; expensive resampling/FFT is deliberately done outside this lock.
    public bool IfCurrent(long expectedGeneration, Action action)
    {
        lock (sync)
        {
            if (expectedGeneration != generation) return false;
            action();
            return true;
        }
    }
}
