using ClaudeQuotaTracker.Models;
using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace ClaudeQuotaTracker.Services
{
    public interface IDatabaseService
    {
        Task InitializeDatabaseAsync(string databasePath);
        Task SaveQuotaDataAsync(QuotaData data);
        Task<List<QuotaData>> GetQuotaHistoryAsync(int days = 7);
        Task<QuotaData?> GetLatestQuotaAsync();
    }

    public class DatabaseService : IDatabaseService
    {
        private string _connectionString = string.Empty;
        private const string TableName = "QuotaData";

        public async Task InitializeDatabaseAsync(string databasePath)
        {
            try
            {
                var directoryPath = Path.GetDirectoryName(databasePath);
                if (!string.IsNullOrEmpty(directoryPath) && !Directory.Exists(directoryPath))
                {
                    Directory.CreateDirectory(directoryPath);
                }

                _connectionString = $"Data Source={databasePath};";

                using (var connection = new SqliteConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    var command = connection.CreateCommand();
                    command.CommandText = $@"
                        CREATE TABLE IF NOT EXISTS {TableName} (
                            Id INTEGER PRIMARY KEY AUTOINCREMENT,
                            Timestamp TEXT NOT NULL,
                            TokensUsed INTEGER NOT NULL,
                            QuotaLimit INTEGER NOT NULL,
                            PercentageUsed REAL NOT NULL,
                            Model TEXT NOT NULL,
                            Notes TEXT,
                            FiveHourPercent REAL NOT NULL DEFAULT 0,
                            FiveHourResetAt TEXT,
                            WeeklyResetAt TEXT
                        )";

                    await command.ExecuteNonQueryAsync();

                    // Add columns that older DBs (created before the schema grew)
                    // don't have, so the 5-hour percent and reset times become real
                    // columns instead of being smuggled through the Notes string.
                    await EnsureColumnAsync(connection, "FiveHourPercent", "REAL NOT NULL DEFAULT 0");
                    await EnsureColumnAsync(connection, "FiveHourResetAt", "TEXT");
                    await EnsureColumnAsync(connection, "WeeklyResetAt", "TEXT");

                    // Prune old rows so the DB doesn't grow forever
                    // (one row every refresh tick adds up to ~1M rows/year)
                    var prune = connection.CreateCommand();
                    prune.CommandText = $"DELETE FROM {TableName} WHERE Timestamp < @cutoff";
                    prune.Parameters.AddWithValue("@cutoff", DateTime.UtcNow.AddDays(-30).ToString("o"));
                    await prune.ExecuteNonQueryAsync();
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to initialize database: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Adds a column to the table if it isn't already present, so the schema
        /// can evolve without a destructive rebuild. SQLite's ADD COLUMN throws if
        /// the column exists, hence the PRAGMA check.
        /// </summary>
        private static async Task EnsureColumnAsync(SqliteConnection connection, string column, string definition)
        {
            var check = connection.CreateCommand();
            check.CommandText = $"PRAGMA table_info({TableName})";
            using (var reader = await check.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    // Column 1 of table_info is the column name
                    if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                        return;
                }
            }

            var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {TableName} ADD COLUMN {column} {definition}";
            await alter.ExecuteNonQueryAsync();
        }

        public async Task SaveQuotaDataAsync(QuotaData data)
        {
            try
            {
                using (var connection = new SqliteConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    var command = connection.CreateCommand();
                    command.CommandText = $@"
                        INSERT INTO {TableName} (Timestamp, TokensUsed, QuotaLimit, PercentageUsed, Model, Notes, FiveHourPercent, FiveHourResetAt, WeeklyResetAt)
                        VALUES (@timestamp, @tokensUsed, @quotaLimit, @percentageUsed, @model, @notes, @fiveHourPercent, @fiveHourResetAt, @weeklyResetAt)";

                    // Store UTC so string comparisons against UTC cutoffs are correct
                    command.Parameters.AddWithValue("@timestamp", data.Timestamp.ToUniversalTime().ToString("o"));
                    command.Parameters.AddWithValue("@tokensUsed", data.TokensUsed);
                    command.Parameters.AddWithValue("@quotaLimit", data.QuotaLimit);
                    command.Parameters.AddWithValue("@percentageUsed", data.PercentageUsed);
                    command.Parameters.AddWithValue("@model", data.Model);
                    command.Parameters.AddWithValue("@notes", data.Notes ?? (object)DBNull.Value);
                    command.Parameters.AddWithValue("@fiveHourPercent", data.FiveHourPercent);
                    command.Parameters.AddWithValue("@fiveHourResetAt", ToUtcString(data.FiveHourResetAt));
                    command.Parameters.AddWithValue("@weeklyResetAt", ToUtcString(data.WeeklyResetAt));

                    await command.ExecuteNonQueryAsync();
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to save quota data: {ex.Message}", ex);
            }
        }

        public async Task<List<QuotaData>> GetQuotaHistoryAsync(int days = 7)
        {
            var result = new List<QuotaData>();

            try
            {
                using (var connection = new SqliteConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    var command = connection.CreateCommand();
                    command.CommandText = $@"
                        SELECT Id, Timestamp, TokensUsed, QuotaLimit, PercentageUsed, Model, Notes, FiveHourPercent, FiveHourResetAt, WeeklyResetAt
                        FROM {TableName}
                        WHERE Timestamp >= @cutoff
                        ORDER BY Timestamp DESC";
                    command.Parameters.AddWithValue("@cutoff", DateTime.UtcNow.AddDays(-days).ToString("o"));

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        while (await reader.ReadAsync())
                        {
                            result.Add(ReadQuotaData(reader));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to retrieve quota history: {ex.Message}", ex);
            }

            return result;
        }

        public async Task<QuotaData?> GetLatestQuotaAsync()
        {
            try
            {
                using (var connection = new SqliteConnection(_connectionString))
                {
                    await connection.OpenAsync();

                    var command = connection.CreateCommand();
                    command.CommandText = $@"
                        SELECT Id, Timestamp, TokensUsed, QuotaLimit, PercentageUsed, Model, Notes, FiveHourPercent, FiveHourResetAt, WeeklyResetAt
                        FROM {TableName}
                        ORDER BY Timestamp DESC
                        LIMIT 1";

                    using (var reader = await command.ExecuteReaderAsync())
                    {
                        if (await reader.ReadAsync())
                        {
                            return ReadQuotaData(reader);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to retrieve latest quota: {ex.Message}", ex);
            }

            return null;
        }

        /// <summary>Maps the current row of a reader (the standard column order) to a QuotaData.</summary>
        private static QuotaData ReadQuotaData(SqliteDataReader reader)
        {
            return new QuotaData
            {
                Id = reader.GetInt32(0),
                Timestamp = ParseTimestamp(reader.GetString(1)),
                TokensUsed = reader.GetInt32(2),
                QuotaLimit = reader.GetInt32(3),
                PercentageUsed = reader.GetDouble(4),
                Model = reader.GetString(5),
                Notes = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                FiveHourPercent = reader.IsDBNull(7) ? 0 : reader.GetDouble(7),
                FiveHourResetAt = reader.IsDBNull(8) ? null : ParseTimestamp(reader.GetString(8)),
                WeeklyResetAt = reader.IsDBNull(9) ? null : ParseTimestamp(reader.GetString(9))
            };
        }

        /// <summary>Serializes a nullable local time as a UTC ISO-8601 string (or NULL for the DB).</summary>
        private static object ToUtcString(DateTime? value)
        {
            return value.HasValue ? value.Value.ToUniversalTime().ToString("o") : (object)DBNull.Value;
        }

        /// <summary>
        /// Parses a stored ISO-8601 timestamp preserving its UTC/offset kind
        /// (RoundtripKind), then converts to local time for display.
        /// </summary>
        private static DateTime ParseTimestamp(string value)
        {
            return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                .ToLocalTime();
        }
    }
}
