#pragma warning disable WPF0001 // WPF's built-in system theme API; isolated to theme verification.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DojoFishing;

public static class UiChecks
{
    public static Task RunAsync(Action<bool, string> check)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.System };
                var window = new MainWindow();
                var root = (Grid)window.Content;
                var mode = (ComboBox)window.FindName("ModeSelector");
                mode.SelectedValue = DojoFishing.Automation.OperationMode.Osc;
                Brush? light = null;
                foreach (var theme in new[] { ThemeMode.Light, ThemeMode.Dark })
                {
                    app.ThemeMode = theme;
                    root.Measure(new Size(992, 921)); root.Arrange(new Rect(0, 0, 992, 921)); root.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    foreach (string key in new[] { "ApplicationBackgroundBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "LayerFillColorDefaultBrush", "ControlStrokeColorDefaultBrush", "AccentFillColorDefaultBrush" })
                        check(window.TryFindResource(key) is Brush, $"{theme}: theme brush {key} exists");
                    var brush = (Brush?)window.TryFindResource("ApplicationBackgroundBrush");
                    if (theme == ThemeMode.Light) light = brush;
                    else check(brush?.ToString() != light?.ToString(), "light → dark changes palette without restarting window");
                    GroupBox Group(string name) => Walk(root).OfType<GroupBox>().Single(x => (string)x.Header == name);
                    Rect Bounds(FrameworkElement element) => element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
                    var process = Bounds(Group("監視対象のプロセス"));
                    var status = Bounds(Group("監視状態"));
                    var sensitivity = Bounds(Group("検出感度"));
                    var operations = Bounds(Group("操作設定"));
                    var graph = Bounds(Group("スコア履歴（赤線：検出閾値）"));
                    var log = Bounds(Group("イベントログ"));
                    var button = Bounds((FrameworkElement)window.FindName("MonitorButton"));
                    check(Math.Abs(process.Bottom - status.Bottom) < 1 && Math.Abs(sensitivity.Top - graph.Top) < 1 && Math.Abs(operations.Bottom - graph.Bottom) < 1,
                        $"{theme}: status/process and graph/settings edges align");
                    check(log.Height > 70 && log.Bottom <= button.Top && log.Width > 900 && operations.Bottom <= log.Top,
                        $"{theme}: full-width log fits without overlap (height={log.Height:F0})");
                    string directory = Path.GetFullPath("artifacts/ui-checks");
                    Directory.CreateDirectory(directory);
                    var bitmap = new RenderTargetBitmap(992, 921, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(directory, theme == ThemeMode.Light ? "light.png" : "dark.png"));
                    encoder.Save(output);
                }
                app.ThemeMode = ThemeMode.System;
                check(app.ThemeMode == ThemeMode.System && window.Title == "DojoFishing", "system-following theme and release window title");
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static IEnumerable<DependencyObject> Walk(DependencyObject parent)
    {
        yield return parent;
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            foreach (var descendant in Walk(child)) yield return descendant;
    }
}
