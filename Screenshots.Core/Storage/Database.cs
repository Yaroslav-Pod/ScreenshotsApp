using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Storage;

/// <summary>
/// The SQLite file. Creates and upgrades the schema, hands out read connections and runs
/// every write one at a time, each in its own transaction.
/// </summary>
public sealed class Database
{
    private const string MigrationResourceMarker = ".Storage.Migrations.";

    private readonly IAppPaths _paths;

    // SQLite allows one writer at a time; queueing writers here avoids "database is locked" errors.
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public Database(IAppPaths paths)
    {
        _paths = paths;
    }

    /// <summary>
    /// Applies every migration newer than the file's <c>PRAGMA user_version</c>, in order.
    /// Each migration and its version bump commit together, so a failing script leaves the
    /// file at the last good version and the next call retries it.
    /// </summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_paths.DataFolder);

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = CreateConnection(readOnly: false);
            await connection.OpenAsync(cancellationToken);

            // The journal mode is stored in the file, so this happens once. It cannot change inside a transaction.
            await ExecuteAsync(connection, null, "PRAGMA journal_mode = WAL", cancellationToken);

            var current = Convert.ToInt32(
                await ScalarAsync(connection, "PRAGMA user_version", cancellationToken),
                CultureInfo.InvariantCulture);

            foreach (var migration in LoadMigrations().Where(m => m.Version > current))
            {
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
                await ExecuteAsync(connection, transaction, migration.Sql, cancellationToken);

                // PRAGMA cannot take parameters; Version is an int we parsed ourselves.
                await ExecuteAsync(
                    connection,
                    transaction,
                    $"PRAGMA user_version = {migration.Version.ToString(CultureInfo.InvariantCulture)}",
                    cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>A read-only connection. The caller disposes it.</summary>
    internal SqliteConnection OpenRead()
    {
        var connection = CreateConnection(readOnly: true);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// Runs <paramref name="work"/> inside one transaction while holding the single-writer lock.
    /// Commits when it returns; rolls back and rethrows when it throws.
    /// </summary>
    internal async Task WriteAsync(
        Func<SqliteConnection, SqliteTransaction, Task> work,
        CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var connection = CreateConnection(readOnly: false);
            await connection.OpenAsync(cancellationToken);

            // Disposing an uncommitted transaction rolls it back.
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            await work(connection, transaction);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private SqliteConnection CreateConnection(bool readOnly)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _paths.DatabasePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,

            // SQLite ignores foreign keys unless each connection asks for them.
            ForeignKeys = true,
        };
        return new SqliteConnection(builder.ToString());
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ScalarAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    // Migration files are embedded as "<assembly>.Storage.Migrations.001_initial.sql"; the number before "_" is the version.
    private static List<(int Version, string Sql)> LoadMigrations()
    {
        var assembly = typeof(Database).Assembly;
        var migrations = new List<(int Version, string Sql)>();

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            var markerAt = resourceName.IndexOf(MigrationResourceMarker, StringComparison.Ordinal);
            if (markerAt < 0 || !resourceName.EndsWith(".sql", StringComparison.Ordinal))
            {
                continue;
            }

            var fileName = resourceName[(markerAt + MigrationResourceMarker.Length)..];
            var underscoreAt = fileName.IndexOf('_', StringComparison.Ordinal);
            if (underscoreAt <= 0 || !int.TryParse(fileName[..underscoreAt], CultureInfo.InvariantCulture, out var version))
            {
                throw new InvalidOperationException($"Migration file '{fileName}' must start with a number and an underscore.");
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)!;
            using var reader = new StreamReader(stream);
            migrations.Add((version, reader.ReadToEnd()));
        }

        return [.. migrations.OrderBy(m => m.Version)];
    }
}
