using KjcBusinessHub.Application.Enums;
using KjcBusinessHub.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace KjcBusinessHub.Integration.Tests.Data;

/// <summary>
/// Runs the real migrations against a real SQLite database, which is what
/// <c>Program.Main</c> does on every start. The repository tests use the InMemory provider
/// and therefore never exercise the migration SQL.
/// </summary>
public sealed class MigrationTests : IDisposable
{
    private const string AddOffDaysTableMigration = "20260821194210_AddOffDaysTable";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly AppDbContext _db;

    public MigrationTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;
        _db = new AppDbContext(options);
    }

    [Fact]
    public void Migrate_applies_all_migrations_to_a_fresh_database()
    {
        _db.Database.Migrate();

        Assert.Empty(_db.Database.GetPendingMigrations());
        Assert.False(_db.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Migrate_converts_legacy_off_day_rows()
    {
        MigrateTo(AddOffDaysTableMigration);
        InsertLegacyOffDay(new DateOnly(2026, 1, 1), offDayType: 0, description: "New Year's Day");
        InsertLegacyOffDay(new DateOnly(2026, 7, 6), offDayType: 1, description: "Summer");

        _db.Database.Migrate();

        var offDays = _db.OffDays.AsNoTracking().OrderBy(o => o.Date).ToList();
        Assert.Collection(
            offDays,
            holiday =>
            {
                Assert.True(holiday.IsPublicHoliday);
                Assert.Equal("New Year's Day", holiday.PublicHolidayDescription);
                Assert.Equal(AbsenceType.None, holiday.AbsenceType);
            },
            vacation =>
            {
                Assert.False(vacation.IsPublicHoliday);
                Assert.Equal(string.Empty, vacation.PublicHolidayDescription);
                Assert.Equal(AbsenceType.Vacation, vacation.AbsenceType);
            });
    }

    [Fact]
    public void Migrate_aborts_when_legacy_off_day_rows_cannot_be_converted()
    {
        MigrateTo(AddOffDaysTableMigration);
        InsertLegacyOffDay(new DateOnly(2026, 5, 15), offDayType: 2, description: "Bridging day");

        var ex = Assert.Throws<SqliteException>(() => _db.Database.Migrate());

        Assert.Contains("BridgingDay", ex.Message);
        Assert.Contains(AddOffDaysTableMigration, _db.Database.GetAppliedMigrations());
    }

    private void MigrateTo(string migration) =>
        _db.GetService<IMigrator>().Migrate(migration);

    private void InsertLegacyOffDay(DateOnly date, int offDayType, string description) =>
        _db.Database.ExecuteSqlRaw(
            """
            INSERT INTO OffDays (Id, Year, Date, OffDayType, Description, CreatedAt, UpdatedAt)
            VALUES ({0}, {1}, {2}, {3}, {4}, {5}, NULL)
            """,
            Guid.NewGuid().ToString().ToUpperInvariant(),
            date.Year,
            date.ToString("yyyy-MM-dd"),
            offDayType,
            description,
            "2026-01-01 00:00:00+00:00");

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
