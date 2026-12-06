using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PayrollManagementSystem.Data;

namespace PayrollManagementSystem.Helpers;

public static class DbLock
{
    // Use as: await using var tx = await DbLock.BeginWriteAsync(db); ... await tx.CommitAsync();
    // An early return without CommitAsync undoes everything.
    // Never write the audit log (another connection) before CommitAsync: it would wait for this lock.
    public static async Task<IDbContextTransaction> BeginWriteAsync(ApplicationDbContext db)
    {
        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();

        // A statement that changes nothing but takes the write lock immediately.
        await db.Database.ExecuteSqlRawAsync("UPDATE PayrollSettings SET Id = Id WHERE 1 = 0");

        return transaction;
    }
}