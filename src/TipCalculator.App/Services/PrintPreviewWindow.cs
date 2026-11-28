using System.IO;
using System.IO.Packaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Xps.Packaging;

namespace TipCalculator.App.Services;

/// <summary>Shows exactly what will be printed, with a Print button.</summary>
public sealed class PrintPreviewWindow : Window
{
    private readonly Func<Size, FlowDocument> _build;
    private readonly string _documentTitle;
    private Package? _package;
    private Uri? _packageUri;
    private XpsDocument? _xps;

    public PrintPreviewWindow(string title, Func<Size, FlowDocument> build)
    {
        _build = build;
        _documentTitle = title;
        Title = "Print preview – " + title;
        Width = 1000;
        Height = 860;
        MinWidth = 700;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.FindResource("AppBackgroundBrush");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        Icon = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.Icon is not null)?.Icon;

        var print = new Button
        {
            Content = "Print…",
            MinWidth = 130,
            Style = (Style)Application.Current.FindResource("PrimaryButton"),
        };
        print.Click += (_, _) => Print();
        var close = new Button { Content = "Close", MinWidth = 100, Margin = new Thickness(10, 0, 0, 0) };
        close.Click += (_, _) => Close();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(print);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Right);

        var heading = new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var toolbar = new DockPanel { Margin = new Thickness(18, 12, 18, 12) };
        toolbar.Children.Add(buttons);
        toolbar.Children.Add(heading);

        var toolbarBorder = new Border
        {
            Background = Brushes.White,
            BorderBrush = (Brush)Application.Current.FindResource("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = toolbar,
        };
        DockPanel.SetDock(toolbarBorder, Dock.Top);

        var viewer = new DocumentViewer { Document = ToFixedDocument(build(PrintService.A4)) };
        var root = new DockPanel();
        root.Children.Add(toolbarBorder);
        root.Children.Add(viewer);
        Content = root;
        Closed += (_, _) => Cleanup();
    }

    private void Print()
    {
        var dialog = new PrintDialog { UserPageRangeEnabled = false };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            using (new WaitCursor())
            {
                var size = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
                var document = _build(size);
                dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, "Tip Calculator – " + _documentTitle);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Printing");
            MessageBox.Show(this, "The document couldn't be printed: " + ex.Message, "Printing problem",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Lays the document out as fixed pages (via an in-memory XPS file) so the preview matches the print.</summary>
    private FixedDocumentSequence ToFixedDocument(FlowDocument document)
    {
        var stream = new MemoryStream();
        _package = Package.Open(stream, FileMode.Create, FileAccess.ReadWrite);
        _packageUri = new Uri($"pack://preview-{Guid.NewGuid():N}.xps");
        PackageStore.AddPackage(_packageUri, _package);
        _xps = new XpsDocument(_package, CompressionOption.NotCompressed, _packageUri.AbsoluteUri);
        XpsDocument.CreateXpsDocumentWriter(_xps).Write(((IDocumentPaginatorSource)document).DocumentPaginator);
        return _xps.GetFixedDocumentSequence();
    }

    private void Cleanup()
    {
        try
        {
            _xps?.Close();
            if (_packageUri is not null)
            {
                PackageStore.RemovePackage(_packageUri);
            }

            _package?.Close();
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Closing print preview");
        }
    }
}
