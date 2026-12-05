using api.Data;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

// Changes to one user's chart of accounts (accounts and rubros) run one at a time, until the
// transaction ends. Without it, two requests could create the same name twice, or a rubro
// could be deleted while an account is being moved into it. Call it right after beginning
// the transaction.
public static class AccountLock
{
    private const string Prefix = "accounts:";

    public static async Task AcquireAsync(AppDbContext db, Guid userId) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({Prefix + userId}, 0))");
}
