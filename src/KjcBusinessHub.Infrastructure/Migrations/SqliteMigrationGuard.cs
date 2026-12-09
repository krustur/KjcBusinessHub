using Microsoft.EntityFrameworkCore.Migrations;

namespace KjcBusinessHub.Infrastructure.Migrations;

/// <summary>
/// Data preconditions for SQLite migrations.
/// </summary>
/// <remarks>
/// SQLite only accepts <c>RAISE()</c> inside a trigger program; a bare
/// <c>SELECT CASE ... THEN RAISE(...)</c> fails at prepare time with
/// "RAISE() may only be used within a trigger-program" regardless of the data, which makes
/// the migration impossible to apply. The check is therefore routed through a temporary
/// trigger that fires only when the guarded query returns a row.
/// </remarks>
internal static class SqliteMigrationGuard
{
    /// <summary>
    /// Aborts the migration with <paramref name="message"/> when <paramref name="existsQuery"/>
    /// returns at least one row.
    /// </summary>
    public static void AbortIfExists(MigrationBuilder migrationBuilder, string existsQuery, string message)
    {
        var literal = message.Replace("'", "''");

        migrationBuilder.Sql($"""
CREATE TEMP TABLE IF NOT EXISTS __MigrationGuard (Id INTEGER NOT NULL);
CREATE TEMP TRIGGER IF NOT EXISTS __MigrationGuard_Abort BEFORE INSERT ON __MigrationGuard
BEGIN
    SELECT RAISE(ABORT, '{literal}');
END;
INSERT INTO __MigrationGuard (Id)
SELECT 1 WHERE EXISTS ({existsQuery});
DROP TRIGGER IF EXISTS __MigrationGuard_Abort;
DROP TABLE IF EXISTS __MigrationGuard;
""");
    }
}
