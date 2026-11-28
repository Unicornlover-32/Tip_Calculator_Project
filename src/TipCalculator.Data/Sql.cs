using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TipCalculator.Data;

/// <summary>Small helpers for writing and reading values. Money and hours are stored as exact decimal text.</summary>
internal static class Sql
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static SqliteCommand Command(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    public static SqliteCommand With(this SqliteCommand command, string name, object? value)
    {
        command.Parameters.AddWithValue(name, value switch
        {
            null => DBNull.Value,
            decimal d => Text(d),
            bool b => b ? 1 : 0,
            DateOnly date => Text(date),
            DateTime time => Text(time),
            Enum e => Convert.ToInt32(e, Invariant),
            _ => value,
        });
        return command;
    }

    public static int Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = Command(connection, sql, transaction);
        return command.ExecuteNonQuery();
    }

    /// <summary>Runs a statement with parameters and disposes the command.</summary>
    public static int Run(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, transaction);
        foreach (var (name, value) in parameters)
        {
            command.With(name, value);
        }

        return command.ExecuteNonQuery();
    }

    /// <summary>Runs a query that returns one number, and disposes the command.</summary>
    public static long RunScalar(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(connection, sql, transaction);
        foreach (var (name, value) in parameters)
        {
            command.With(name, value);
        }

        object? result = command.ExecuteScalar();
        return result is null or DBNull ? 0L : Convert.ToInt64(result, Invariant);
    }

    public static long Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = Command(connection, sql, transaction);
        return Convert.ToInt64(command.ExecuteScalar() ?? 0L, Invariant);
    }

    public static string Text(decimal value) => value.ToString(Invariant);

    public static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", Invariant);

    public static string Text(DateTime time) => time.ToUniversalTime().ToString("O", Invariant);

    public static decimal Decimal(this SqliteDataReader reader, string column) =>
        decimal.Parse(reader.GetString(reader.GetOrdinal(column)), NumberStyles.Number, Invariant);

    public static decimal? NullableDecimal(this SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : decimal.Parse(reader.GetString(ordinal), NumberStyles.Number, Invariant);
    }

    public static DateOnly Date(this SqliteDataReader reader, string column) =>
        DateOnly.ParseExact(reader.GetString(reader.GetOrdinal(column)), "yyyy-MM-dd", Invariant);

    public static DateTime Time(this SqliteDataReader reader, string column) =>
        DateTime.Parse(reader.GetString(reader.GetOrdinal(column)), Invariant, DateTimeStyles.RoundtripKind).ToLocalTime();

    public static DateTime? NullableTime(this SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? null
            : DateTime.Parse(reader.GetString(ordinal), Invariant, DateTimeStyles.RoundtripKind).ToLocalTime();
    }

    public static long Long(this SqliteDataReader reader, string column) => reader.GetInt64(reader.GetOrdinal(column));

    public static long? NullableLong(this SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt64(ordinal);
    }

    public static int Int(this SqliteDataReader reader, string column) => reader.GetInt32(reader.GetOrdinal(column));

    public static bool Bool(this SqliteDataReader reader, string column) => reader.GetInt64(reader.GetOrdinal(column)) != 0;

    public static string String(this SqliteDataReader reader, string column) => reader.GetString(reader.GetOrdinal(column));

    public static string? NullableString(this SqliteDataReader reader, string column)
    {
        int ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }
}
