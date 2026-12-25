using System.Diagnostics;
using DojoFishing.Automation;

public static class MouseChecks
{
    public static async Task RunAsync(Action<bool, string> check)
    {
        var edges = new List<(bool Down, long Time)>();
        using (var output = new MouseOperationOutput(50, () => edges.Add((true, Stopwatch.GetTimestamp())), () => edges.Add((false, Stopwatch.GetTimestamp()))))
        {
            await output.ActivateAsync(CancellationToken.None);
            output.Release();
            double held = (edges[1].Time - edges[0].Time) * 1000.0 / Stopwatch.Frequency;
            check(edges.Count == 2 && edges[0].Down && !edges[1].Down && held >= 50,
                $"mouse holds for at least 50ms then releases once: {held:F1}ms");
        }

        int down = 0, up = 0;
        using (var output = new MouseOperationOutput(50, () => down++, () => up++))
        using (var cancellation = new CancellationTokenSource())
        {
            Task pulse = output.ActivateAsync(cancellation.Token);
            cancellation.Cancel();
            try { await pulse; } catch (OperationCanceledException) { }
            check(down == 1 && up == 1, "cancelling a held mouse button always releases it");
        }

        down = up = 0;
        using (var output = new MouseOperationOutput(50, () => down++, () => up++))
        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            try { await output.ActivateAsync(cancellation.Token); } catch (OperationCanceledException) { }
            check(down == 0 && up == 0, "pre-cancelled mouse activation sends no input");
        }

        up = 0;
        using (var output = new MouseOperationOutput(50, () => throw new IOException("simulated send failure"), () => up++))
        {
            try { await output.ActivateAsync(CancellationToken.None); } catch (IOException) { }
            check(up == 1, "failed mouse-down still attempts release");
        }

        edges.Clear();
        await using (var runner = new SequenceRunner(new MouseOperationOutput(50, () => edges.Add((true, Stopwatch.GetTimestamp())), () => edges.Add((false, Stopwatch.GetTimestamp()))), _ => { }))
        {
            runner.TryStart([new ActivateStep(), new DelayStep(90), new ActivateStep()]);
            await runner.WaitForCompletionAsync();
            double firstHold = (edges[1].Time - edges[0].Time) * 1000.0 / Stopwatch.Frequency;
            double gap = (edges[2].Time - edges[1].Time) * 1000.0 / Stopwatch.Frequency;
            double secondHold = (edges[3].Time - edges[2].Time) * 1000.0 / Stopwatch.Frequency;
            check(edges.Count == 4 && firstHold >= 50 && secondHold >= 50 && gap >= 80,
                $"mouse pair preserves release-to-next-press interval: holds={firstHold:F1}/{secondHold:F1}ms, gap={gap:F1}ms");
        }
        edges.Clear();
        using (var output = new MouseOperationOutput(80, () => edges.Add((true, Stopwatch.GetTimestamp())), () => edges.Add((false, Stopwatch.GetTimestamp()))))
        {
            await output.ActivateAsync(CancellationToken.None);
            double held = (edges[1].Time - edges[0].Time) * 1000.0 / Stopwatch.Frequency;
            check(held >= 80, $"configured common hold changes mouse press duration: {held:F1}ms");
        }
    }
}
