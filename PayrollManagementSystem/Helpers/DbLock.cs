using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PayrollManagementSystem.Data;

namespace PayrollManagementSystem.Helpers;

public static class DbLock
{
    private const long PayrollLockKey = 727001;

    // Use as: await using var tx = await DbLock.BeginWriteAsync(db); ... await tx.CommitAsync();
    // An early return without CommitAsync undoes everything. The lock is released automatically.
    // Never write the audit log (another connection) before CommitAsync: it would not see these changes yet.
    public static async Task<IDbContextTransaction> BeginWriteAsync(ApplicationDbContext db)
    {
        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(727001)");
        return transaction;
    }
}