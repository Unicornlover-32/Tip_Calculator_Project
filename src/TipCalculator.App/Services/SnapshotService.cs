using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TipCalculator.App.Services;

/// <summary>
/// Diagnostic hook for automated UI checks. Only active when the app is started with
/// <c>--snapshot-dir &lt;folder&gt;</c>: whenever a file called <c>name.request</c> appears in that folder,
/// every open window of the app is drawn to <c>name-1.png</c>, <c>name-2.png</c>, … and <c>name.done</c> is written.
/// The app draws its own windows, so nothing else on the screen is ever captured.
/// </summary>
public sealed class SnapshotService
{
    private readonly string _folder;
    private readonly DispatcherTimer _timer;

    private SnapshotService(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    public static SnapshotService? StartIfRequested(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--snapshot-dir", StringComparison.OrdinalIgnoreCase))
            {
                return new SnapshotService(Path.GetFullPath(args[i + 1]));
            }
        }

        return null;
    }

    private void Poll()
    {
        foreach (string request in Directory.GetFiles(_folder, "*.request"))
        {
            string name = Path.GetFileNameWithoutExtension(request);
            try
            {
                int index = 1;
                foreach (Window window in Application.Current.Windows)
                {
                    if (window.IsVisible && window.Content is FrameworkElement content && content.ActualWidth > 0)
                    {
                        Save(window, content, Path.Combine(_folder, $"{name}-{index}.png"));
                        index++;
                    }
                }

                File.WriteAllText(Path.Combine(_folder, name + ".done"), (index - 1).ToString());
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(_folder, name + ".done"), "error: " + ex);
            }
            finally
            {
                File.Delete(request);
            }
        }
    }

    private static void Save(Window window, FrameworkElement content, string path)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen())
        {
            dc.DrawRectangle(window.Background ?? Brushes.White, null, bounds);
        }

        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(bounds.Width * dpi.DpiScaleX),
            (int)Math.Ceiling(bounds.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(background);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
