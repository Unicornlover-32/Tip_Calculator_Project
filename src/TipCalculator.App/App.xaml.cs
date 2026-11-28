using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using TipCalculator.App.Services;
using TipCalculator.App.ViewModels;
using TipCalculator.Core;

namespace TipCalculator.App;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Irish English: € amounts, day/month dates, "." for decimals.
        var culture = Display.Culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement), new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        DispatcherUnhandledException += OnUnhandledException;

        string dataFolder = ResolveDataFolder(e.Args);

        // One copy of the app at a time (per data folder), so two windows can't overwrite each other's work.
        string mutexName = "TipCalculator-" + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dataFolder.ToUpperInvariant())))[..16];
        _singleInstance = new Mutex(true, mutexName, out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("Tip Calculator is already open. Look for it on the taskbar.", "Tip Calculator",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AppServices services;
        try
        {
            services = AppServices.Create(dataFolder, new DialogService());
            if (e.Args.Contains("--seed-example", StringComparer.OrdinalIgnoreCase))
            {
                ExampleData.AddExampleStaff(services.Database);
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Starting up");
            MessageBox.Show(
                "Tip Calculator couldn't open its data file:\n\n" + ex.Message +
                $"\n\nData folder: {dataFolder}",
                "Tip Calculator", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var window = new MainWindow { DataContext = new MainViewModel(services) };
        MainWindow = window;
        window.Show();
        _snapshots = SnapshotService.StartIfRequested(e.Args);
    }

    private SnapshotService? _snapshots;

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Data lives in %LOCALAPPDATA%\TipCalculator. "--data-dir &lt;folder&gt;" or the TIPCALC_DATA_DIR environment
    /// variable can point somewhere else (used for testing and training copies).
    /// </summary>
    private static string ResolveDataFolder(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetFullPath(args[i + 1]);
            }
        }

        string? fromEnvironment = Environment.GetEnvironmentVariable("TIPCALC_DATA_DIR");
        return string.IsNullOrWhiteSpace(fromEnvironment) ? AppServices.DefaultDataFolder : Path.GetFullPath(fromEnvironment);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ErrorLog.Write(e.Exception, "Unexpected error");
        MessageBox.Show(
            "Sorry, something went wrong:\n\n" + e.Exception.Message +
            "\n\nYour saved data is safe. If this keeps happening, please send the file 'errors.log' from the data folder (Settings tab → Open data folder → Logs).",
            "Tip Calculator", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
