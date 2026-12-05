using api.Data;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

// Budget writes of one user run one at a time, until the transaction ends. Without it, two
// requests inserting the same (rubro, month) both see no row and the second one hits the
// unique index, or a rubro could be deleted while a budget is being added to it. Call it
// right after beginning the transaction. Whoever also needs AccountLock takes that one
// first, so the two can't deadlock.
public static class BudgetLock
{
    private const string Prefix = "budget:";

    public static async Task AcquireAsync(AppDbContext db, Guid userId) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({Prefix + userId}, 0))");
}
