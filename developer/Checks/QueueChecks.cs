using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DojoFishing;
using DojoFishing.Audio;
using DojoFishing.Detection;

public static class QueueChecks
{
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private static AudioPacket Packet(float value, double? time = null) => new([value], false, time ?? Now, 0);

    public static async Task RunAsync(SoundTemplate template, float[] sound, Action<bool, string> check)
    {
        var queue = new LatestAudioQueue(2);
        queue.Enqueue(Packet(1));
        var inFlight = await queue.ReadAsync(CancellationToken.None);
        queue.Enqueue(Packet(2)); queue.Enqueue(Packet(3)); queue.Enqueue(Packet(4));
        var newest = await queue.ReadAsync(CancellationToken.None);
        bool staleAction = false;
        check(queue.Recoveries == 1 && newest.Packet.Samples[0] == 4 &&
            !queue.IfCurrent(inFlight.Generation, () => staleAction = true) && !staleAction,
            "full queue retains latest packet and rejects in-flight old detection");
        queue.Enqueue(Packet(5));
        var fresh = await queue.ReadAsync(CancellationToken.None);
        check(fresh.Generation == newest.Generation && fresh.Packet.Samples[0] == 5, "fresh audio continues in same recovered generation");

        queue.Enqueue(Packet(6, Now - 2));
        var late = await queue.ReadAsync(CancellationToken.None);
        queue.Enqueue(Packet(7, Now - 1)); queue.Enqueue(Packet(8));
        check(queue.RecoverDelayed(late, Now, .25), "delayed consumer initiates recovery");
        newest = await queue.ReadAsync(CancellationToken.None);
        check(newest.Packet.Samples[0] == 8 && newest.Generation > late.Generation, "delay recovery keeps only newest fresh audio");
        queue.Enqueue(Packet(9, Now - 2));
        late = await queue.ReadAsync(CancellationToken.None);
        queue.RecoverDelayed(late, Now, .25);
        using (var cancellation = new CancellationTokenSource(30))
        {
            bool cancelled = false;
            try { await queue.ReadAsync(cancellation.Token); } catch (OperationCanceledException) { cancelled = true; }
            check(cancelled, "all-stale queue waits cancellably for new audio instead of replaying old audio");
        }

        // Exercise AudioSession itself: pre-fill before starting the worker, forcing deterministic overflow.
        // OSC is routed solely to a private local UDP socket, never VRChat's port or actual mouse input.
        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)receiver.Client.LocalEndPoint!).Port;
        var settings = new Settings { OscEndpoint = $"127.0.0.1:{port}", IntervalMs = 20, HoldMs = 10 };
        await using var session = new AudioSession(settings, template, Environment.ProcessId, () => false, () => true);
        string? fault = null;
        int recoveryLogs = 0;
        session.Faulted += value => fault = value;
        session.Log += value => { if (value.StartsWith("音声キューを復旧")) Interlocked.Increment(ref recoveryLogs); };
        // Entire matching sounds are discarded; only the final silent packet survives.
        for (int i = 0; i < 32; i++) session.AcceptAudio(new(sound, false, Now, 0));
        session.AcceptAudio(new(new float[480], false, Now, 0));
        session.StartAnalysis(24000);
        await Task.Delay(100);
        check(session.QueueRecoveries == 1 && session.Detections == 0 && fault == null && recoveryLogs == 1,
            "actual session overflow drops matching old audio, resets history, stays alive without stale activation");

        async Task FeedAsync(float[] samples)
        {
            foreach (var chunk in samples.Chunk(480))
            {
                session.AcceptAudio(new(chunk, false, Now, 0));
                await Task.Delay(20);
            }
        }
        await FeedAsync(new float[7200]);
        await FeedAsync(sound.Concat(new float[4800]).ToArray());
        await Task.Delay(120);
        check(session.Detections == 1 && fault == null, "actual session detects fresh complete sound after overflow without restart");

        session.AcceptAudio(new(sound, false, Now - 2, 0));
        await Task.Delay(120);
        check(session.Detections == 1 && session.QueueRecoveries == 2 && fault == null,
            "actual session discards >250ms old sound and continues monitoring");
        await FeedAsync(new float[7200]);
        await FeedAsync(sound.Concat(new float[4800]).ToArray());
        await Task.Delay(120);
        check(session.Detections == 2 && fault == null, "actual session detects again following delay recovery");

        await FeedAsync(new float[7200]);
        int midpoint = sound.Length / 2;
        await FeedAsync(sound[..midpoint]);
        int detectionsBefore = session.Detections;
        long recoveries = session.QueueRecoveries;
        // Empty packets flood the queue without inserting silence into spectral history.
        // Without the recovery reset, the following tail would complete the old partial match.
        for (int i = 0; i < 4096; i++) session.AcceptAudio(new([], false, Now, 0));
        await Task.Delay(100);
        double tailPeak = 0;
        foreach (var chunk in sound[midpoint..].Concat(new float[2400]).Chunk(480))
        {
            session.AcceptAudio(new(chunk, false, Now, 0));
            await Task.Delay(20);
            tailPeak = Math.Max(tailPeak, session.Latest.Score);
        }
        check(session.QueueRecoveries > recoveries && session.Detections == detectionsBefore && tailPeak < settings.Threshold && fault == null,
            $"overflow clears a partial spectral match: recoveries={recoveries}→{session.QueueRecoveries}, detections={detectionsBefore}→{session.Detections}, tail peak={tailPeak:F3}, fault={fault}");
        await FeedAsync(new float[7200]);
        await FeedAsync(sound.Concat(new float[4800]).ToArray());
        await Task.Delay(120);
        check(session.Detections == detectionsBefore + 1 && fault == null,
            $"monitoring continues after repeated queue recoveries: detections={session.Detections}, expected={detectionsBefore + 1}, fault={fault}");
    }
}
