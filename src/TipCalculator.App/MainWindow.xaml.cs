using System.ComponentModel;
using System.Windows;
using TipCalculator.App.ViewModels;

namespace TipCalculator.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        FitToScreen();
    }

    /// <summary>Opens at a comfortable size, but never bigger than the screen (small laptops open maximised).</summary>
    private void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width - 40);
        Height = Math.Min(Height, area.Height - 40);
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        if (area.Width < 1280 || area.Height < 760)
        {
            WindowState = WindowState.Maximized;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Anything typed on the tip sheet is kept for next time (brief section 8: nothing is lost on closing).
        (DataContext as MainViewModel)?.OnClosing();
        base.OnClosing(e);
    }
}
