using System.IO;
using TipCalculator.App.Services;
using TipCalculator.Core;
using TipCalculator.Data;

namespace TipCalculator.Tests;

/// <summary>The app stays offline, and warns before tip records are saved into a folder synced to the internet.</summary>
public class OfflineTests
{
    private static readonly string[] NetworkingAssemblies =
    [
        "System.Net.Http", "System.Net.Http.Json", "System.Net.Sockets", "System.Net.Requests", "System.Net.WebClient",
        "System.Net.WebSockets", "System.Net.WebSockets.Client", "System.Net.Mail", "System.Net.NetworkInformation",
        "System.Net.Ping", "System.Net.NameResolution", "System.Net.Quic", "System.Net.Security", "System.Net.HttpListener",
        "System.Net.WebProxy", "System.ServiceModel", "System.ServiceModel.Http",
    ];

    /// <summary>
    /// None of the app's own code can open a network connection: it doesn't even reference the parts of .NET that do.
    /// If this fails, something has been added that could send data off the PC.
    /// </summary>
    [Fact]
    public void The_apps_own_code_cannot_reach_the_internet()
    {
        foreach (var assembly in new[] { typeof(TipShareCalculator).Assembly, typeof(TipDatabase).Assembly, typeof(ExportService).Assembly })
        {
            var references = assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
            Assert.DoesNotContain(references, name => NetworkingAssemblies.Contains(name, StringComparer.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData(@"C:\Users\Ann\OneDrive - Restaurant Ltd\Documents\Tips.xlsx", "OneDrive")]
    [InlineData(@"C:\Users\Ann\OneDrive\Desktop\Tips.xlsx", "OneDrive")]
    [InlineData(@"D:\Synced\Work\Tips.xlsx", "OneDrive")] // the OneDrive folder was moved: found from its variable
    [InlineData(@"C:\Users\Ann\Dropbox\Tips.xlsx", "Dropbox")]
    [InlineData(@"C:\Users\Ann\Dropbox (Restaurant)\Tips.xlsx", "Dropbox")]
    [InlineData(@"G:\My Drive\Tips.xlsx", "Google Drive")]
    [InlineData(@"C:\Users\Ann\iCloudDrive\Tips.xlsx", "iCloud Drive")]
    [InlineData(@"C:\Users\Ann\Box\Tips.xlsx", "Box")]
    [InlineData(@"C:\Users\Ann\Documents\Tips.xlsx", null)]
    [InlineData(@"E:\Tip backups\Tip Calculator backup.tipbackup", null)]
    [InlineData(@"C:\Users\Ann\Documents\Boxes\Tips.xlsx", null)]
    [InlineData(@"C:\Users\Ann\Documents\OneDriveNotes\Tips.xlsx", null)]
    public void Folders_synced_to_the_internet_are_spotted(string path, string? expected)
    {
        string? Variable(string name) => name == "OneDriveCommercial" ? @"D:\Synced" : null;

        Assert.Equal(expected, CloudFolders.SyncedBy(path, Variable, @"C:\Users\Ann"));
    }

    [Fact]
    public void A_missing_or_odd_path_is_treated_as_not_synced()
    {
        Assert.Null(CloudFolders.SyncedBy(null));
        Assert.Null(CloudFolders.SyncedBy(""));
        Assert.Null(CloudFolders.SyncedBy("\0bad"));
        Assert.Null(CloudFolders.SyncedBy(Path.Combine(Path.GetTempPath(), "Tips.xlsx"), _ => null, null));
    }
}
