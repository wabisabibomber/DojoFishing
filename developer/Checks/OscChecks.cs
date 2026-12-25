using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using DojoFishing;
using DojoFishing.Automation;
using DojoFishing.Audio;
using DojoFishing.Detection;
using NAudio.Wave;

public static class OscChecks
{
    public static async Task RunAudioAsync(SoundTemplate template, string sound, Action<bool, string> check)
    {
        await using var receiver = new Receiver();
        var settings = new Settings { OscEndpoint = $"127.0.0.1:{receiver.Port}", HoldMs = 50, IntervalMs = 60 };
        await using var session = new AudioSession(settings, template, Environment.ProcessId, () => false, () => true);
        string? fault = null;
        session.Faulted += message => fault = message;
        await session.StartLiveAsync(CancellationToken.None);
        await Task.Delay(500);
        using var audio = new AudioFileReader(sound);
        using var player = new WasapiPlayerBuilder().WithLatency(40).Build();
        player.Init(audio); player.Play();
        await Task.Delay(2500);
        player.Stop();
        var messages = receiver.Messages;
        check(fault == null && session.Detections == 1 && messages.Count(x => x.Value == 1) == 2 && messages.LastOrDefault()?.Value == 0,
            $"process audio → detection → background OSC pair: detections={session.Detections}, presses={messages.Count(x => x.Value == 1)}, fault={fault}");
    }

    private sealed record Message(string Address, int Value, long Timestamp);
    private sealed class Receiver : IAsyncDisposable
    {
        private readonly UdpClient udp = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly CancellationTokenSource cancellation = new();
        private readonly List<Message> messages = [];
        private readonly Task worker;
        public int Port => ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
        public Message[] Messages { get { lock (messages) return messages.ToArray(); } }
        public Receiver()
        {
            worker = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var packet = await udp.ReceiveAsync(cancellation.Token);
                        byte[] bytes = packet.Buffer;
                        int end = Array.IndexOf(bytes, (byte)0);
                        if (end < 0 || bytes.Length % 4 != 0) throw new InvalidDataException("Malformed OSC string.");
                        int tagOffset = (end + 4) & ~3;
                        if (bytes.Length != tagOffset + 8 || Encoding.ASCII.GetString(bytes, tagOffset, 4) != ",i\0\0")
                            throw new InvalidDataException("Wrong OSC type/padding.");
                        var item = new Message(Encoding.ASCII.GetString(bytes, 0, end), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(tagOffset + 4)), Stopwatch.GetTimestamp());
                        lock (messages) messages.Add(item);
                    }
                }
                catch (OperationCanceledException) { }
            });
        }
        public async Task WaitFor(Func<Message[], bool> predicate)
        {
            var clock = Stopwatch.StartNew();
            while (!predicate(Messages))
            {
                if (worker.IsFaulted) await worker;
                if (clock.Elapsed > TimeSpan.FromSeconds(3)) throw new TimeoutException("OSC test receiver timed out.");
                await Task.Delay(5);
            }
        }
        public async ValueTask DisposeAsync()
        {
            cancellation.Cancel(); await worker; udp.Dispose(); cancellation.Dispose();
        }
    }

    private sealed class FailingOutput : IOperationOutput
    {
        public string Description => "failing output";
        public int Releases;
        public Task ActivateAsync(CancellationToken token) => throw new IOException("simulated failure");
        public void Release() => Releases++;
        public void Dispose() { }
    }

    public static async Task RunAsync(Action<bool, string> check)
    {
        var defaults = new Settings();
        check(defaults.OperationMode == OperationMode.Osc && defaults.OscEndpoint == "127.0.0.1:9000" && defaults.HoldMs == 50,
            "OSC defaults: UseRight, shared 50ms, localhost:9000");
        string json = JsonSerializer.Serialize(defaults with { OscEndpoint = "192.0.2.1:9010", HoldMs = 75 });
        var restored = JsonSerializer.Deserialize<Settings>(json)!;
        check(restored.OscEndpoint == "192.0.2.1:9010" && restored.HoldMs == 75 && !json.Contains("OscOperation") && !json.Contains("Foreground"), "endpoint and common hold persist; removed options are absent");
        check((defaults with { OscEndpoint = "[::1]:9001" }).ParseOscEndpoint().Address.Equals(IPAddress.IPv6Loopback), "bracketed IPv6 endpoint accepted");
        foreach (var invalid in new[] { defaults with { OscEndpoint = "127.0.0.1:0" }, defaults with { OscEndpoint = "127.0.0.1:65536" }, defaults with { OscEndpoint = "localhost:9000" }, defaults with { OscEndpoint = "127.0.0.1" }, defaults with { HoldMs = 0 }, defaults with { OperationMode = (OperationMode)99 } })
        {
            bool rejected = false;
            try { invalid.Validate(); } catch (InvalidDataException) { rejected = true; }
            check(rejected, "invalid OSC options rejected");
        }
        byte[] golden = Encoding.ASCII.GetBytes("/input/UseRight\0,i\0\0").Concat(new byte[] { 0, 0, 0, 1 }).ToArray();
        check(OscOperationOutput.EncodeButton(1).SequenceEqual(golden), "OSC wire format: fixed UseRight, padded ASCII, int32 big endian");

        await using (var receiver = new Receiver())
        await using (var runner = new SequenceRunner(new OscOperationOutput(new(IPAddress.Loopback, receiver.Port), 50, _ => { }), _ => { }))
        {
            runner.TryStart([new ActivateStep(), new DelayStep(90), new ActivateStep()]);
            await runner.WaitForCompletionAsync();
            await receiver.WaitFor(m => m.Count(x => x.Value == 1) == 2 && m.Last().Value == 0);
            var messages = receiver.Messages;
            var presses = messages.Where(x => x.Value == 1).ToArray();
            var firstRelease = messages.First(x => x.Value == 0);
            double held = (firstRelease.Timestamp - presses[0].Timestamp) * 1000.0 / Stopwatch.Frequency;
            double interval = (presses[1].Timestamp - firstRelease.Timestamp) * 1000.0 / Stopwatch.Frequency;
            check(messages.All(x => x.Address == "/input/UseRight") && held >= 45 && interval >= 80,
                $"UDP two-pulse sequence / hold={held:F0}ms / release-to-next-press={interval:F0}ms");
        }

        await using (var receiver = new Receiver())
        await using (var runner = new SequenceRunner(new OscOperationOutput(new(IPAddress.Loopback, receiver.Port), 1500, _ => { }), _ => { }))
        {
            runner.TryStart([new ActivateStep(), new DelayStep(100), new ActivateStep()]);
            await receiver.WaitFor(m => m.Count(x => x.Value == 1) == 1);
            var clock = Stopwatch.StartNew();
            await runner.StopAsync();
            await receiver.WaitFor(m => m.Any(x => x.Address == "/input/UseRight" && x.Value == 0));
            await Task.Delay(150);
            check(clock.ElapsedMilliseconds < 800 && receiver.Messages.Count(x => x.Value == 1) == 1,
                "stop during hold releases UseRight and prevents second activation");
        }

        await using (var receiver = new Receiver())
        await using (var runner = new SequenceRunner(new OscOperationOutput(new(IPAddress.Loopback, receiver.Port), 20, _ => { }), _ => { }))
        {
            runner.TryStart([new ActivateStep(), new DelayStep(1500), new ActivateStep()]);
            await receiver.WaitFor(m => m.Any(x => x.Value == 0));
            await runner.StopAsync();
            await Task.Delay(60);
            check(receiver.Messages.Count(x => x.Value == 1) == 1 && receiver.Messages.All(x => x.Address == "/input/UseRight"), "stop during interval prevents second activation");
        }

        {
            await using var receiver = new Receiver();
            int foregroundChecks = 0;
            var settings = defaults with { OscEndpoint = $"127.0.0.1:{receiver.Port}", HoldMs = 20 };
            await using var runner = SequenceRunner.Create(settings, Environment.ProcessId, _ => { }, () => { foregroundChecks++; return false; }, () => true);
            runner.TryStart([new ActivateStep()]);
            await runner.WaitForCompletionAsync();
            await receiver.WaitFor(m => m.Any(x => x.Value == 0));
            check(receiver.Messages.Count(x => x.Value == 1) == 1 && foregroundChecks == 0, "OSC always works without foreground check");
        }

        await using (var receiver = new Receiver())
        await using (var runner = SequenceRunner.Create(defaults with { OscEndpoint = $"127.0.0.1:{receiver.Port}" }, Environment.ProcessId, _ => { }, () => false, () => false))
        {
            runner.TryStart([new ActivateStep()]);
            await runner.WaitForCompletionAsync();
            await receiver.WaitFor(m => m.Length > 0);
            check(!receiver.Messages.Any(x => x.Value == 1), "exited target blocks background activation");
        }

        var failure = new FailingOutput();
        await using (var runner = new SequenceRunner(failure, _ => { }))
        {
            runner.TryStart([new ActivateStep()]);
            await runner.WaitForCompletionAsync();
            check(failure.Releases > 0 && !runner.Busy, "operation failure releases input and clears busy state");
        }
    }
}
