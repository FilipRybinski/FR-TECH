using System.Data;
using Microsoft.EntityFrameworkCore;
using PhotoDrop.Infrastructure.DAL.Context;

namespace PhotoDrop.Infrastructure.DAL;

/// <summary>
/// The Initial migration was rewritten in place (same migration id, no new migration), so a database created from an
/// older version looks "up to date" to EF but misses columns. Fail at startup with instructions instead of at the first query.
/// </summary>
internal static class PhotoDropSchemaCheck
{
    public const string AlignScript = "scripts/align-photodrop.sh";

    private static readonly (string Table, string Column)[] RequiredColumns =
    [
        ("Uploads", "FolderId"),
        ("EventStorages", "PreviousFolderId"),
        ("EventStorages", "PreviousFolderName"),
        ("EventStorages", "PreviousFolderWebUrl"),
        ("EventStorages", "PreviousFolderChangedAt"),
    ];

    private const string RequiredIndex = "IX_Uploads_EventId_FolderId_Status_CreatedAt";

    public static async Task EnsureAsync(PhotoDropDbContext context, CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        var wasClosed = connection.State != ConnectionState.Open;
        if (wasClosed)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            var missing = new List<string>();
            foreach (var (table, column) in RequiredColumns)
            {
                if (!await ExistsAsync(connection,
                        "SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = @a AND column_name = @b",
                        table, column, cancellationToken))
                {
                    missing.Add($"{table}.{column}");
                }
            }

            if (!await ExistsAsync(connection,
                    "SELECT 1 FROM pg_indexes WHERE schemaname = current_schema() AND indexname = @a AND @b = @b",
                    RequiredIndex, RequiredIndex, cancellationToken))
            {
                missing.Add("index " + RequiredIndex);
            }

            if (missing.Count > 0)
            {
                throw new InvalidOperationException(
                    "The PhotoDrop database schema is older than the code (the Initial migration was changed in place): missing "
                    + string.Join(", ", missing) + ". Back up and align it with: bash " + AlignScript
                    + " (see Shared/FR-TECH-Audit/PHOTODROP-BAZA-ALIGN.md), or recreate the local database.");
            }
        }
        finally
        {
            if (wasClosed)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static async Task<bool> ExistsAsync(System.Data.Common.DbConnection connection, string sql, string a, string b,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in new[] { ("a", a), ("b", b) })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }
}
