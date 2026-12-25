using System.Diagnostics;

namespace DojoFishing.Automation;

public abstract record ActionStep;
public sealed record ActivateStep : ActionStep;
public sealed record DelayStep(int Milliseconds) : ActionStep;

/// <summary>Shared single-run sequence logic; input transport and focus policy are independent.</summary>
public sealed class SequenceRunner(IOperationOutput output, Action<string> log, Action? ensureReady = null) : IAsyncDisposable
{
    private readonly object sync = new();
    private readonly CancellationTokenSource cancellation = new();
    private Task running = Task.CompletedTask;
    private bool busy, disposed;
    public bool Busy { get { lock (sync) return busy; } }
    public event Action? Completed;

    public static SequenceRunner Create(Settings settings, int targetPid, Action<string> log,
        Func<bool>? foreground = null, Func<bool>? targetAlive = null)
    {
        settings.Validate();
        IOperationOutput output = settings.OperationMode == OperationMode.Osc
            ? new OscOperationOutput(settings.ParseOscEndpoint(), settings.HoldMs, log)
            : new MouseOperationOutput(settings.HoldMs);
        return new SequenceRunner(output, log, () =>
        {
            if (!(targetAlive?.Invoke() ?? TargetExists(targetPid)))
                throw new InvalidOperationException("対象プロセスが終了したため中断しました。");
            if (settings.OperationMode == OperationMode.MouseClick &&
                !(foreground?.Invoke() ?? NativeInput.IsTargetForeground(targetPid)))
                throw new InvalidOperationException("対象アプリが最前面ではないため中断しました。");
        });
    }

    private static bool TargetExists(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch { return false; }
    }

    public bool TryStart(IReadOnlyList<ActionStep> steps)
    {
        var snapshot = steps.ToArray();
        lock (sync)
        {
            if (busy || disposed || cancellation.IsCancellationRequested) return false;
            busy = true;
            running = Task.Run(async () =>
            {
                try
                {
                    log("シーケンス開始: " + output.Description);
                    foreach (var step in snapshot)
                    {
                        cancellation.Token.ThrowIfCancellationRequested();
                        switch (step)
                        {
                            case ActivateStep:
                                ensureReady?.Invoke();
                                await output.ActivateAsync(cancellation.Token);
                                break;
                            case DelayStep delay:
                                await Task.Delay(delay.Milliseconds, cancellation.Token);
                                break;
                        }
                    }
                    log("シーケンス完了");
                }
                catch (OperationCanceledException) { log("シーケンス停止"); }
                catch (Exception ex) { log("操作エラー: " + ex.Message); }
                finally
                {
                    ReleaseSafely();
                    Completed?.Invoke();
                    lock (sync) busy = false;
                }
            });
            return true;
        }
    }

    private void ReleaseSafely()
    {
        try { output.Release(); }
        catch (Exception ex) { log("解放送信エラー: " + ex.Message); }
    }

    public async Task StopAsync()
    {
        Task task;
        lock (sync) { if (disposed) return; cancellation.Cancel(); task = running; }
        await task;
        ReleaseSafely();
    }

    public Task WaitForCompletionAsync() { lock (sync) return running; }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        await StopAsync();
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            output.Dispose();
            cancellation.Dispose();
        }
    }
}
