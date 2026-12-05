using api.Data;
using Microsoft.EntityFrameworkCore;

namespace api.Services;

// Writes to one user's journal run one at a time: the lock is held until the transaction
// ends. Closing a month takes it too, so an entry can't slip into a month while it's being
// closed, and archiving an account takes it so no entry moves its balance meanwhile. Call it
// right after beginning the transaction; an early throw disposes the transaction, which rolls
// back and releases the lock. When both are needed, take it before AccountLock, as the month
// closing does, so the two can't deadlock.
public static class JournalLock
{
    private const string Prefix = "journal:";

    public static async Task AcquireAsync(AppDbContext db, Guid userId) =>
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({Prefix + userId}, 0))");
}
