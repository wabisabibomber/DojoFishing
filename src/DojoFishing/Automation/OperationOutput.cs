using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DojoFishing.Automation;

public enum OperationMode { Osc, MouseClick }

public interface IOperationOutput : IDisposable
{
    string Description { get; }
    Task ActivateAsync(CancellationToken token);
    void Release();
}

internal static class PressDuration
{
    public static async Task WaitAsync(int milliseconds, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        while (duration - clock.Elapsed is var remaining && remaining > TimeSpan.Zero)
            await Task.Delay(remaining, token);
    }
}

public sealed class MouseOperationOutput(int holdMs = 50, Action? buttonDown = null, Action? buttonUp = null) : IOperationOutput
{
    private bool pressed;
    public string Description => $"左クリック（押下{holdMs}ms）";
    public async Task ActivateAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            pressed = true;
            (buttonDown ?? NativeInput.LeftButtonDown)();
            await PressDuration.WaitAsync(holdMs, token);
        }
        finally { Release(); }
    }
    public void Release()
    {
        if (!pressed) return;
        (buttonUp ?? NativeInput.LeftButtonUp)();
        pressed = false;
    }
    public void Dispose() => Release();
}

public sealed class OscOperationOutput : IOperationOutput
{
    public const string Address = "/input/UseRight";
    private readonly UdpClient client;
    private readonly int holdMs;
    private readonly Action<string> log;
    private bool disposed;
    public string Description { get; }

    public OscOperationOutput(IPEndPoint endpoint, int holdMs, Action<string> log)
    {
        if (endpoint.Port is < 1 or > 65535 || holdMs is < 10 or > 2000)
            throw new ArgumentOutOfRangeException(nameof(holdMs));
        this.holdMs = holdMs;
        this.log = log;
        client = new UdpClient(endpoint.AddressFamily);
        try { client.Connect(endpoint); }
        catch { client.Dispose(); throw; }
        Description = $"OSC UseRight → {endpoint} / 押下{holdMs}ms";
    }

    public static byte[] EncodeButton(int value)
    {
        if (value is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(value));
        int addressLength = (Encoding.ASCII.GetByteCount(Address) + 4) & ~3;
        var message = new byte[addressLength + 8];
        Encoding.ASCII.GetBytes(Address, message);
        message[addressLength] = (byte)',';
        message[addressLength + 1] = (byte)'i';
        BinaryPrimitives.WriteInt32BigEndian(message.AsSpan(addressLength + 4), value);
        return message;
    }

    private void Send(int value)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        byte[] message = EncodeButton(value);
        if (client.Send(message, message.Length) != message.Length)
            throw new IOException("OSCメッセージを送信できませんでした。");
        log($"OSC送信 {Address} = {value}");
    }

    public async Task ActivateAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { Send(1); await PressDuration.WaitAsync(holdMs, token); }
        finally { Release(); }
    }

    // Redundant releases on stop/completion are intentional: UDP has no delivery acknowledgement.
    public void Release() => Send(0);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        client.Dispose();
    }
}
