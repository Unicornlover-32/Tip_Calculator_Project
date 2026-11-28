using System.IO;

namespace TipCalculator.App.Services;

/// <summary>
/// Spots folders that a cloud service copies to the internet (OneDrive, Dropbox, Google Drive, iCloud, Box), so the app
/// can warn before saving tip records there. Tip Calculator itself never sends anything anywhere.
/// </summary>
public static class CloudFolders
{
    private static readonly string[] OneDriveVariables = ["OneDriveCommercial", "OneDriveConsumer", "OneDrive"];

    /// <summary>The service that syncs <paramref name="path"/> (a file or folder), or null if it stays on this PC.</summary>
    public static string? SyncedBy(string? path) => SyncedBy(path, Environment.GetEnvironmentVariable,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>Testable version: <paramref name="variable"/> reads environment variables.</summary>
    public static string? SyncedBy(string? path, Func<string, string?> variable, string? userProfile)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        foreach (string name in OneDriveVariables)
        {
            if (variable(name) is { Length: > 0 } root && IsInside(full, root))
            {
                return "OneDrive";
            }
        }

        string[] parts = full.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            if (part.Equals("OneDrive", StringComparison.OrdinalIgnoreCase) || part.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase))
            {
                return "OneDrive";
            }

            if (part.Equals("Dropbox", StringComparison.OrdinalIgnoreCase) || part.StartsWith("Dropbox (", StringComparison.OrdinalIgnoreCase))
            {
                return "Dropbox";
            }

            if (part.Equals("Google Drive", StringComparison.OrdinalIgnoreCase) || part.Equals("My Drive", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("Shared drives", StringComparison.OrdinalIgnoreCase))
            {
                return "Google Drive";
            }

            if (part.Equals("iCloudDrive", StringComparison.OrdinalIgnoreCase) || part.Equals("iCloud Drive", StringComparison.OrdinalIgnoreCase))
            {
                return "iCloud Drive";
            }
        }

        // Box Drive lives in a "Box" folder directly in the user's own folder.
        if (!string.IsNullOrEmpty(userProfile) && IsInside(full, Path.Combine(userProfile, "Box")))
        {
            return "Box";
        }

        return null;
    }

    private static bool IsInside(string path, string folder)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
