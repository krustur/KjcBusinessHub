# Database

This document describes the database schema, migrations strategy, and EF Core setup for KjcBusinessHub.

---

## Technology

- **Database:** SQLite (development)
- **ORM:** Entity Framework Core
- **Migrations:** EF Core code-first migrations

---

## Principles

- Prefer DATETIMEOFFSET

- Data may never be DELETED, use Statuses when deleting entities

## Schema Overview

### Transactions

| Column          | Type             | Constraints                |
|-----------------|------------------|----------------------------|
| Id              | UNIQUEIDENTIFIER | PK, NOT NULL               |
| AccountingDate  | DATE             | NOT NULL                   |
| TransactionDate | DATE             | NOT NULL                   |
| TransactionType | INT              | NOT NULL                   |
| Amount          | DECIMAL(18,2)    | NOT NULL                   |
| Description     | NVARCHAR(500)    | NOT NULL                   |
| Status          | INT              | NOT NULL, default 0        |
| CreatedAt       | DATETIMEOFFSET   | NOT NULL                   |
| UpdatedAt       | DATETIMEOFFSET   | NULL                       |

---

### SourceDocuments

| Column               | Type             | Constraints                |
|----------------------|------------------|----------------------------|
| Id                   | UNIQUEIDENTIFIER | PK, NOT NULL               |
| FileSubPath          | NVARCHAR(1000)   | NOT NULL                   |
| FileHash             | TEXT             | NOT NULL                   |
| FileNameDate         | DATE             | NOT NULL                   |
| Description          | NVARCHAR(1000)   | NOT NULL                   |
| Amount               | DECIMAL(18,2)    | NULL                       |
| FileCreatedDate      | DATETIMEOFFSET   | NOT NULL                   |
| FileModifiedDate     | DATETIMEOFFSET   | NOT NULL                   |
| Status               | INT              | NOT NULL, default 0        |
| IsFutureTransaction  | BIT              | NOT NULL, default 0        |
| CreatedAt            | DATETIMEOFFSET   | NOT NULL                   |
| UpdatedAt            | DATETIMEOFFSET   | NULL                       |

---

### TransactionSourceDocuments (join table)

| Column             | Type             | Constraints     |
|--------------------|------------------|-----------------|
| TransactionId      | UNIQUEIDENTIFIER | PK, FK          |
| SourceDocumentId   | UNIQUEIDENTIFIER | PK, FK          |
| CreatedAt          | DATETIMEOFFSET   | NOT NULL        |

### OffDays

| Column      | Type             | Constraints                              |
|-------------|------------------|------------------------------------------|
| Id          | UNIQUEIDENTIFIER | PK, NOT NULL                             |
| Year        | INT              | NOT NULL                                 |
| Date        | DATE             | NOT NULL                                 |
| IsPublicHoliday | BIT          | NOT NULL, default `0`                    |
| PublicHolidayDescription | NVARCHAR(500) | NOT NULL, default ''          |
| AbsenceType | INT              | NOT NULL, default `0` (`0 = None`, `1 = Vacation`, `2 = SickLeave`) |
| CreatedAt   | DATETIMEOFFSET   | NOT NULL                                 |
| UpdatedAt   | DATETIMEOFFSET   | NULL                                     |

**Unique index:** `(Year, Date)` — a date may appear at most once per year.

---

## EF Core Setup

### DbContext Example

```csharp
public class AppDbContext : DbContext
{
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<SourceDocument> SourceDocuments => Set<SourceDocument>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
```

### Entity Configuration Example

All entity configuration — including keys, properties, relationships, and computed/unmapped properties — must be done exclusively via `IEntityTypeConfiguration<T>` classes. Do **not** use data annotation attributes (e.g. `[NotMapped]`, `[Column]`) on entity classes; use `builder.Ignore()` and other fluent API calls instead.

```csharp
public class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Amount).HasColumnType("decimal(18,2)");
        builder.Property(t => t.Description).HasMaxLength(500).IsRequired();

        // Computed properties that are not persisted must be ignored here,
        // not annotated with [NotMapped] on the entity class.
        builder.Ignore(t => t.IsLinked);

        builder.HasMany(t => t.SourceDocuments)
               .WithMany()
               .UsingEntity("TransactionSourceDocuments");
    }
}
```

---

## Migrations

### Creating a Migration

```bash
dotnet ef migrations add <MigrationName> --project src/KjcBusinessHub.Infrastructure --startup-project src/KjcBusinessHub.Web
```

### Applying Migrations

```bash
dotnet ef database update --project src/KjcBusinessHub.Infrastructure --startup-project src/KjcBusinessHub.Web
```

### Rolling Back

```bash
dotnet ef database update <PreviousMigrationName> --project src/KjcBusinessHub.Infrastructure --startup-project src/KjcBusinessHub.Web
```

### Data Guards in Migrations

`Program.Main` runs `Database.Migrate()` on every start, so a migration that cannot be applied crashes the installed app. Keep these rules in mind when a migration needs to abort on data it cannot convert:

- SQLite only accepts `RAISE()` inside a trigger program. A bare `SELECT CASE ... THEN RAISE(ABORT, ...)` fails at prepare time – regardless of the data – with `RAISE() may only be used within a trigger-program`. Use `SqliteMigrationGuard.AbortIfExists(...)` (in `src/KjcBusinessHub.Infrastructure/Migrations/`), which routes the check through a temporary trigger.
- The repository tests use the EF InMemory provider and never execute migration SQL. `tests/KjcBusinessHub.Integration.Tests/Data/MigrationTests.cs` runs the real migrations against a real SQLite database (fresh database, legacy-data upgrade, and guard abort); extend it when adding migrations with custom SQL.

---

## Seeding

> _Placeholder: Describe data seeding strategy (e.g., dev seed data, reference data for expense categories)._

---
