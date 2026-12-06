using System.Net;
using api.Models.Enums;
using api.Tests.Integration.Accounting;
using api.Tests.Integration.Cards;
using api.Tests.Integration.Infrastructure;
using api.Tests.Integration.Investments;
using api.Tests.Integration.SharedExpenses;
using Npgsql;

namespace api.Tests.Integration.Security;

// Row level security per user (migration AddRowLevelSecurityPolicies): the database itself
// keeps each user's rows apart, even for a query that forgot its Where(UserId). These go
// straight to the database as the API's role, with app.user_id set like the API sets it.
[Collection(ApiCollection.Name)]
public class RowLevelSecurityTests(ApiFactory api)
{
    private const string InsufficientPrivilege = "42501";

    // Every table with user data, and how to tell the rows of a given user (@user).
    public static readonly TheoryData<string, string> UserTables = new()
    {
        { "accounts", "user_id = @user" },
        { "account_groups", "user_id = @user" },
        { "entries", "user_id = @user" },
        { "entry_lines", "entry_id IN (SELECT id FROM entries WHERE user_id = @user)" },
        { "budgets", "user_id = @user" },
        { "people", "user_id = @user" },
        { "card_items", "user_id = @user" },
        { "investment_portfolios", "user_id = @user" },
        { "investment_groups", "user_id = @user" },
        { "investment_holdings", "user_id = @user" },
        { "investment_trades", "user_id = @user" },
        { "investment_incomes", "user_id = @user" },
        { "investment_snapshots", "user_id = @user" },
        { "investment_snapshot_groups", "snapshot_id IN (SELECT id FROM investment_snapshots WHERE user_id = @user)" },
        { "iol_login_failures", "user_id = @user" },
        { "shared_groups", "id IN (SELECT group_id FROM shared_group_members WHERE user_id = @user)" },
        { "shared_group_members", "group_id IN (SELECT group_id FROM shared_group_members WHERE user_id = @user)" },
        { "shared_categories", "group_id IN (SELECT group_id FROM shared_group_members WHERE user_id = @user)" },
        { "shared_expenses", "group_id IN (SELECT group_id FROM shared_group_members WHERE user_id = @user)" },
        { "shared_expense_splits", "expense_id IN (SELECT e.id FROM shared_expenses e JOIN shared_group_members m ON m.group_id = e.group_id WHERE m.user_id = @user)" },
        { "shared_settlements", "group_id IN (SELECT group_id FROM shared_group_members WHERE user_id = @user)" },
    };

    // A table created by a future migration without a policy fails here, not in production.
    [Fact]
    public async Task EveryTable_HasRlsEnabledAndAPolicy()
    {
        await using var owner = await OpenAsync(api.ConnectionString);
        await using var command = new NpgsqlCommand("""
            SELECT c.relname FROM pg_class c
            WHERE c.relnamespace = 'public'::regnamespace AND c.relkind = 'r'
              AND c.relname <> '__EFMigrationsHistory'
              AND c.relname NOT LIKE 'app_role_test_%'
              AND (NOT c.relrowsecurity OR NOT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid))
            """, owner);
        var missing = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                missing.Add(reader.GetString(0));

        Assert.Empty(missing);
    }

    [Theory]
    [MemberData(nameof(UserTables))]
    public async Task OtherUsersRows_AreInvisibleAndUntouchable(string table, string ownedBy)
    {
        var (a, b) = await TwoUsersWithDataAsync();

        await using (var owner = await OpenAsync(api.ConnectionString))
            Assert.True(await CountAsync(owner, $"SELECT count(*) FROM {table} WHERE {ownedBy}", b.Id) > 0,
                $"The test needs rows of the other user in {table}.");

        await using var app = await OpenAsAsync(a.Id);
        Assert.Equal(0, await CountAsync(app, $"SELECT count(*) FROM {table} WHERE {ownedBy}", b.Id));
        Assert.Equal(0, await ExecuteAsync(app, $"UPDATE {table} SET id = id WHERE {ownedBy}", b.Id));
        Assert.Equal(0, await ExecuteAsync(app, $"DELETE FROM {table} WHERE {ownedBy}", b.Id));

        await using var owner2 = await OpenAsync(api.ConnectionString);
        Assert.True(await CountAsync(owner2, $"SELECT count(*) FROM {table} WHERE {ownedBy}", b.Id) > 0);
    }

    [Theory]
    [MemberData(nameof(UserTables))]
    public async Task OwnRows_AreVisible(string table, string ownedBy)
    {
        var (a, _) = await TwoUsersWithDataAsync();

        await using var owner = await OpenAsync(api.ConnectionString);
        var stored = await CountAsync(owner, $"SELECT count(*) FROM {table} WHERE {ownedBy}", a.Id);
        await using var app = await OpenAsAsync(a.Id);

        Assert.True(stored > 0);
        Assert.Equal(stored, await CountAsync(app, $"SELECT count(*) FROM {table} WHERE {ownedBy}", a.Id));
    }

    [Theory]
    [MemberData(nameof(UserTables))]
    public async Task WithoutUser_NothingIsVisible(string table, string _)
    {
        await TwoUsersWithDataAsync();

        await using var app = await OpenAsync(api.AppConnectionString);

        Assert.Equal(0, await CountAsync(app, $"SELECT count(*) FROM {table}"));
    }

    [Fact]
    public async Task Insert_ForAnotherUser_IsRejected()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        await using var app = await OpenAsAsync(a.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(app,
            "INSERT INTO people (id, user_id, name) VALUES (gen_random_uuid(), @user, 'Intrusa')", b.Id));

        Assert.Equal(InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task Update_MovingOwnRowToAnotherUser_IsRejected()
    {
        var a = await api.CreateUserAsync();
        var b = await api.CreateUserAsync();
        var person = await a.CreatePerson("Ana");
        await using var app = await OpenAsAsync(a.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(app,
            $"UPDATE people SET user_id = @user WHERE id = '{person.Id}'", b.Id));

        Assert.Equal(InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task Insert_ExpenseInAGroupOfOthers_IsRejected()
    {
        var (group, _) = await SharedApi.GroupWith(api, 2);
        var outsider = await api.CreateUserAsync();
        await using var app = await OpenAsAsync(outsider.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(app, $"""
            INSERT INTO shared_categories (id, group_id, name) VALUES (gen_random_uuid(), '{group.Id}', 'Intrusa')
            """));

        Assert.Equal(InsufficientPrivilege, error.SqlState);
    }

    // The app's role sees a group's rows only while it's a member: once out, nothing.
    [Fact]
    public async Task FormerMember_SeesNothingOfTheGroup()
    {
        var (group, members) = await SharedApi.GroupWith(api, 2);
        var leave = await members[1].Client.DeleteAsync($"/api/shared-groups/{group.Id}/members/me");
        Assert.True(leave.IsSuccessStatusCode);

        await using var app = await OpenAsAsync(members[1].Id);

        Assert.Equal(0, await CountAsync(app, $"SELECT count(*) FROM shared_groups WHERE id = '{group.Id}'"));
        Assert.Equal(0, await CountAsync(app, $"SELECT count(*) FROM shared_categories WHERE group_id = '{group.Id}'"));
    }

    // Supabase exposes functions in public through its Data API: only the app may run these.
    [Theory]
    [InlineData("app_user_id")]
    [InlineData("app_is_group_member")]
    [InlineData("shared_group_join")]
    [InlineData("shared_group_invite_code_exists")]
    public async Task Functions_AreOnlyExecutableByTheAppRole(string function)
    {
        await using var owner = await OpenAsync(api.ConnectionString);
        await using var command = new NpgsqlCommand("""
            SELECT p.proacl IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM aclexplode(p.proacl) a WHERE a.grantee = 0)
               AND has_function_privilege(@role, p.oid, 'EXECUTE')
            FROM pg_proc p
            WHERE p.pronamespace = 'public'::regnamespace AND p.proname = @name
            """, owner);
        command.Parameters.AddWithValue("role", ApiFactory.AppRole);
        command.Parameters.AddWithValue("name", function);

        Assert.True((bool)(await command.ExecuteScalarAsync())!);
    }

    // Users a and b, each with rows in every table with user data, and in a shared group
    // with a third user (a and b in different groups).
    private async Task<(TestUser A, TestUser B)> TwoUsersWithDataAsync()
    {
        var a = await UserWithDataAsync();
        var b = await UserWithDataAsync();
        return (a, b);
    }

    private async Task<TestUser> UserWithDataAsync()
    {
        var user = await api.CreateUserAsync();

        var chart = await user.CreateChartAsync();
        await user.CreateEntryAsync(AccountingApi.Utc(2026, 3, 10),
            AccountingApi.Dr(chart.Groceries.Id, 100), AccountingApi.Cr(chart.Cash.Id, 100));
        var person = await user.CreatePerson("Ana");
        await user.CreateItem(CardApi.Item(personId: person.Id));

        var (_, holding) = await user.CreateGroupAndHoldingAsync();
        await user.TradeAsync(holding.Id, "Buy", 1, 1000);
        var income = await user.PostIncomeAsync(holding.Id, 1);
        Assert.Equal(HttpStatusCode.OK, income.StatusCode);

        // Budgets, snapshots and IOL failures need a clock or a third party: stored directly.
        await using (var owner = await OpenAsync(api.ConnectionString))
        {
            await ExecuteAsync(owner, $"""
                INSERT INTO budgets (id, user_id, group_id, year, month, amount)
                SELECT gen_random_uuid(), user_id, group_id, 2026, 3, 500 FROM accounts WHERE id = '{chart.Groceries.Id}';
                INSERT INTO iol_login_failures (id, user_id, created_at) VALUES (gen_random_uuid(), @user, now());
                WITH s AS (
                    INSERT INTO investment_snapshots (id, user_id, date, value_usd, cost_usd, invested_usd, income_usd, realized_gain_usd, usd_rate)
                    VALUES (gen_random_uuid(), @user, '2026-03-10', 1, 1, 1, 0, 0, 1000) RETURNING id)
                INSERT INTO investment_snapshot_groups (id, snapshot_id, name, color, value_usd, cost_usd)
                SELECT gen_random_uuid(), id, 'Grupo', '#000000', 1, 1 FROM s;
                """, user.Id);
        }

        var friend = await api.CreateUserAsync();
        var group = await user.CreateGroup();
        await friend.Join(group.InviteCode);
        var expense = await user.Client.PostJson($"/api/shared-groups/{group.Id}/expenses",
            SharedApi.Expense(100, user.Id, (user.Id, 50), (friend.Id, 50)));
        Assert.Equal(HttpStatusCode.OK, expense.StatusCode);
        var settlement = await friend.Client.PostJson($"/api/shared-groups/{group.Id}/settlements",
            new { FromUserId = friend.Id, ToUserId = user.Id, Amount = 50, Date = SharedApi.Day });
        Assert.Equal(HttpStatusCode.OK, settlement.StatusCode);

        return user;
    }

    // A connection of the API's role for the given user, as UserContextConnectionInterceptor sets it.
    private async Task<NpgsqlConnection> OpenAsAsync(Guid userId)
    {
        var connection = await OpenAsync(api.AppConnectionString);
        await using var command = new NpgsqlCommand("SELECT set_config('app.user_id', @id, false)", connection);
        command.Parameters.AddWithValue("id", userId.ToString());
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql, Guid? user = null)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        if (user is { } id)
            command.Parameters.AddWithValue("user", id);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, Guid? user = null)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        if (user is { } id)
            command.Parameters.AddWithValue("user", id);
        return await command.ExecuteNonQueryAsync();
    }
}
