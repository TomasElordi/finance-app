using api.Data;
using api.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace api.Tests.Integration.Accounting;

// The rubro migrations against data as production has it: each one applied on a database of
// its own, created for the test, stopping where the data needs to be arranged.
[Collection(ApiCollection.Name)]
public class RubroMigrationTests(ApiFactory api)
{
    private const string BeforeRubros = "20261204220936_WebTokensRevokedAt";
    private const string AddAccountGroups = "20261205131724_AddAccountGroups";

    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Groceries = Guid.NewGuid();
    private static readonly Guid Butcher = Guid.NewGuid();
    private static readonly Guid Cash = Guid.NewGuid();

    [Fact]
    public async Task Migrations_GiveEachAccountItsRubro_AndMoveBudgetsToRubros()
    {
        var connectionString = await CreateDatabaseAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options);
        var migrator = db.GetService<IMigrator>();

        // Before rubros: three accounts, budgets for both expense accounts in March and one in April.
        await migrator.MigrateAsync(BeforeRubros);
        await ExecAsync(db, $"""
            INSERT INTO users (id, name, password, email) VALUES ('{User}', 'Fran', 'x', 'fran-{User:N}@test.local');
            INSERT INTO accounts (id, user_id, name, nature, balance) VALUES
                ('{Groceries}', '{User}', 'Supermercado', 4, 300),
                ('{Butcher}', '{User}', 'Carnicería', 4, 80),
                ('{Cash}', '{User}', 'Caja', 0, -380);
            INSERT INTO budgets (id, user_id, account_id, year, month, amount) VALUES
                (gen_random_uuid(), '{User}', '{Groceries}', 2026, 3, 500),
                (gen_random_uuid(), '{User}', '{Butcher}', 2026, 3, 200),
                (gen_random_uuid(), '{User}', '{Butcher}', 2026, 4, 150);
            """);

        // Phase 1: one rubro per account, with its name, nature and id.
        await migrator.MigrateAsync(AddAccountGroups);
        var groups = await QueryAsync(db, "SELECT id, name, nature FROM account_groups ORDER BY name",
            r => (r.GetGuid(0), r.GetString(1), r.GetInt32(2)));
        Assert.Equal([(Cash, "Caja", 0), (Butcher, "Carnicería", 4), (Groceries, "Supermercado", 4)], groups);
        Assert.Equal(0L, await ScalarAsync(db, "SELECT count(*) FROM accounts WHERE group_id IS NULL OR group_id <> id"));

        // Between deploys: Carnicería is moved into Supermercado's rubro, and old code creates an
        // account without a rubro.
        var legacy = Guid.NewGuid();
        await ExecAsync(db, $"""
            UPDATE accounts SET group_id = '{Groceries}' WHERE id = '{Butcher}';
            INSERT INTO accounts (id, user_id, name, nature, balance) VALUES ('{legacy}', '{User}', 'Farmacia', 4, 0);
            """);

        // Phase 2, up to budgets by account (BudgetsByAccount has its own test)
        await migrator.MigrateAsync(BeforeBudgetsByAccount);

        Assert.Equal(legacy, await QueryOneAsync(db, $"SELECT group_id FROM accounts WHERE id = '{legacy}'", r => r.GetGuid(0)));
        Assert.Equal("Farmacia", await QueryOneAsync(db, $"SELECT name FROM account_groups WHERE id = '{legacy}'", r => r.GetString(0)));
        var budgets = await QueryAsync(db, "SELECT group_id, year, month, amount FROM budgets ORDER BY year, month",
            r => (r.GetGuid(0), r.GetInt32(1), r.GetInt32(2), r.GetDecimal(3)));
        // March: both accounts are now in one rubro, so their budgets add up.
        Assert.Equal([(Groceries, 2026, 3, 700m), (Groceries, 2026, 4, 150m)], budgets);
        // Balances and accounts are untouched.
        Assert.Equal(0m, await QueryOneAsync(db, "SELECT sum(balance) FROM accounts", r => r.GetDecimal(0)));
        Assert.Equal(4L, await ScalarAsync(db, "SELECT count(*) FROM accounts"));
        // Closed to Supabase's public API even without its ensure_rls trigger (absent here).
        Assert.True(await QueryOneAsync(db, "SELECT relrowsecurity FROM pg_class WHERE oid = 'account_groups'::regclass", r => r.GetBoolean(0)));
    }

    private const string BeforeBudgetsByAccount = "20261205151836_ArchiveAccounts";

    [Fact]
    public async Task BudgetsByAccount_GivesEachRubroBudgetToItsAccountThatSpentTheMost()
    {
        var connectionString = await CreateDatabaseAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeBudgetsByAccount);

        // Alimentos has the id of Carnicería, its first account (phase 1 did that). Almacén is
        // archived. Farmacia has one account. Vacío has none.
        var user = Guid.NewGuid();
        var food = Guid.NewGuid();
        var butcher = food;
        var greengrocer = Guid.NewGuid();
        var store = Guid.NewGuid();
        var pharmacy = Guid.NewGuid();
        var pharmacyAccount = Guid.NewGuid();
        var empty = Guid.NewGuid();
        await ExecAsync(db, $"""
            INSERT INTO users (id, name, password, email) VALUES ('{user}', 'Fran', 'x', 'fran-{user:N}@test.local');
            INSERT INTO account_groups (id, user_id, name, nature, archived) VALUES
                ('{food}', '{user}', 'Alimentos', 4, false),
                ('{pharmacy}', '{user}', 'Farmacia', 4, false),
                ('{empty}', '{user}', 'Vacío', 4, false);
            INSERT INTO accounts (id, user_id, name, nature, balance, group_id, archived) VALUES
                ('{butcher}', '{user}', 'Carnicería', 4, 0, '{food}', false),
                ('{greengrocer}', '{user}', 'Verdulería', 4, 0, '{food}', false),
                ('{store}', '{user}', 'Almacén', 4, 0, '{food}', true),
                ('{pharmacyAccount}', '{user}', 'Farmacia', 4, 0, '{pharmacy}', false);
            INSERT INTO budgets (id, user_id, group_id, year, month, amount) VALUES
                (gen_random_uuid(), '{user}', '{food}', 2026, 3, 500),
                (gen_random_uuid(), '{user}', '{food}', 2026, 4, 450),
                (gen_random_uuid(), '{user}', '{food}', 2026, 5, 400),
                (gen_random_uuid(), '{user}', '{pharmacy}', 2026, 3, 100),
                (gen_random_uuid(), '{user}', '{empty}', 2026, 3, 70);
            """);
        // March: Verdulería spent more (80 against 50). April: no spending at all. May: Carnicería
        // bought 100 but got 90 back, so Verdulería's 20 is more. A closing entry doesn't count.
        await InsertExpenseAsync(db, user, Utc(2026, 3, 5), butcher, 50);
        await InsertExpenseAsync(db, user, Utc(2026, 3, 6), greengrocer, 80);
        await InsertExpenseAsync(db, user, Utc(2026, 3, 31), butcher, 1000, closing: true);
        await InsertExpenseAsync(db, user, Utc(2026, 5, 2), butcher, 100);
        await InsertExpenseAsync(db, user, Utc(2026, 5, 3), butcher, 90, credit: true);
        await InsertExpenseAsync(db, user, Utc(2026, 5, 4), greengrocer, 20);

        await migrator.MigrateAsync();

        var budgets = await QueryAsync(db, "SELECT account_id, year, month, amount FROM budgets ORDER BY year, month, amount",
            r => (r.GetGuid(0), r.GetInt32(1), r.GetInt32(2), r.GetDecimal(3)));
        Assert.Equal([
            (pharmacyAccount, 2026, 3, 100m),
            (greengrocer, 2026, 3, 500m),
            // No spending: the first active account by name, not the archived Almacén.
            (butcher, 2026, 4, 450m),
            (greengrocer, 2026, 5, 400m),
        ], budgets);
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static async Task InsertExpenseAsync(AppDbContext db, Guid user, DateTime date, Guid account, decimal amount, bool closing = false, bool credit = false)
    {
        var entry = Guid.NewGuid();
        await ExecAsync(db, $"""
            INSERT INTO entries (id, user_id, date, title, is_closing) VALUES ('{entry}', '{user}', '{date:yyyy-MM-dd HH:mm:ss}+00', 'Compra', {(closing ? "true" : "false")});
            INSERT INTO entry_lines (id, entry_id, account_id, amount, type) VALUES (gen_random_uuid(), '{entry}', '{account}', {amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}, {(credit ? 0 : 1)});
            """);
    }

    private async Task<string> CreateDatabaseAsync()
    {
        var name = $"migration_{Guid.NewGuid():N}";
        await using (var connection = new NpgsqlConnection(api.ConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await command.ExecuteNonQueryAsync();
        }
        return new NpgsqlConnectionStringBuilder(api.ConnectionString) { Database = name }.ConnectionString;
    }

    private static Task ExecAsync(AppDbContext db, string sql) => db.Database.ExecuteSqlRawAsync(sql);

    private static async Task<long> ScalarAsync(AppDbContext db, string sql) =>
        await QueryOneAsync(db, sql, r => r.GetInt64(0));

    private static async Task<T> QueryOneAsync<T>(AppDbContext db, string sql, Func<NpgsqlDataReader, T> read) =>
        Assert.Single(await QueryAsync(db, sql, read));

    private static async Task<List<T>> QueryAsync<T>(AppDbContext db, string sql, Func<NpgsqlDataReader, T> read)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
            await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync())
            rows.Add(read(reader));
        return rows;
    }
}
