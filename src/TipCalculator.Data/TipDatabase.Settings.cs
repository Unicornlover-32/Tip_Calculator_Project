using System.Globalization;
using TipCalculator.Core;

namespace TipCalculator.Data;

public sealed partial class TipDatabase
{
    private const string FloorShareKey = "Rules.FloorSharePercent";
    private const string GmRoundingKey = "Rules.GmRounding";
    private const string PayoutRoundingKey = "Payout.Rounding";
    private const string AutoLockKey = "Security.AutoLockMinutes";

    public string? GetSetting(string key)
    {
        using var connection = Open();
        using var command = Sql.Command(connection, "SELECT Value FROM Setting WHERE Key = $key;").With("$key", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>Stores a setting; a null value removes it.</summary>
    public void SetSetting(string key, string? value)
    {
        using var connection = Open();
        if (value is null)
        {
            Sql.Run(connection, null, "DELETE FROM Setting WHERE Key = $key;", ("$key", key));
        }
        else
        {
            Sql.Run(connection, null,
                "INSERT INTO Setting (Key, Value) VALUES ($key, $value) ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;",
                ("$key", key), ("$value", value));
        }
    }

    public AppSettings LoadSettings()
    {
        var defaults = new AppSettings();
        return new AppSettings
        {
            FloorSharePercent = decimal.TryParse(GetSetting(FloorShareKey), NumberStyles.Number, CultureInfo.InvariantCulture, out var share)
                && share is >= 0m and <= 100m
                ? share
                : defaults.FloorSharePercent,
            GmRounding = Enum.TryParse(GetSetting(GmRoundingKey), out GmRounding gm) && Enum.IsDefined(gm) ? gm : defaults.GmRounding,
            PayoutRounding = Enum.TryParse(GetSetting(PayoutRoundingKey), out PayoutRoundingMode payout) && Enum.IsDefined(payout)
                ? payout
                : defaults.PayoutRounding,
            AutoLockMinutes = int.TryParse(GetSetting(AutoLockKey), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                && AppSettings.AutoLockChoices.Contains(minutes)
                ? minutes
                : defaults.AutoLockMinutes,
        };
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SetSetting(FloorShareKey, settings.FloorSharePercent.ToString(CultureInfo.InvariantCulture));
        SetSetting(GmRoundingKey, settings.GmRounding.ToString());
        SetSetting(PayoutRoundingKey, settings.PayoutRounding.ToString());
        SetSetting(AutoLockKey, settings.AutoLockMinutes.ToString(CultureInfo.InvariantCulture));
    }
}
