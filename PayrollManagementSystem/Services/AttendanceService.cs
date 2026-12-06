using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class AttendanceService : IAttendanceService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public AttendanceService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<List<AttendanceRecord>> GetByDateAsync(DateTime date)
    {
        var day = date.Date;

        await using var db = await _factory.CreateDbContextAsync();
        return await db.AttendanceRecords
            .AsNoTracking()
            .Include(a => a.Employee)
            .Where(a => a.Date == day)
            .OrderBy(a => a.Employee!.Lastname)
            .ThenBy(a => a.Employee!.Firstname)
            .ToListAsync();
    }

    // Returns null when saved, or an error message when something is wrong.
    public async Task<string?> SaveAsync(AttendanceRecord record)
    {
        record.Date = record.Date.Date;

        if (record.TimeIn.HasValue && record.TimeOut.HasValue
            && record.TimeOut <= record.TimeIn)
        {
            return "Time out must be later than time in.";
        }

        await using var db = await _factory.CreateDbContextAsync();

        // Block changes to a period that has already been finalized, both for the
        // new date and, when editing, for the date the record is moving away from.
        string? lockedPeriod = await FinalizedPeriodAsync(db, record.Date);

        if (lockedPeriod is null && record.Id != 0)
        {
            DateTime originalDate = await db.AttendanceRecords
                .AsNoTracking()
                .Where(a => a.Id == record.Id)
                .Select(a => a.Date)
                .FirstOrDefaultAsync();

            if (originalDate != default)
                lockedPeriod = await FinalizedPeriodAsync(db, originalDate);
        }

        if (lockedPeriod is not null)
            return LockedMessage(lockedPeriod);

        bool duplicate = await db.AttendanceRecords.AnyAsync(a =>
            a.EmployeeId == record.EmployeeId
            && a.Date == record.Date
            && a.Id != record.Id);

        if (duplicate)
            return "This employee already has a record for that date.";

        if (record.Id == 0)
            db.AttendanceRecords.Add(record);
        else
            db.AttendanceRecords.Update(record);

        await db.SaveChangesAsync();
        return null;
    }

    public async Task<string?> DeleteAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var record = await db.AttendanceRecords.FindAsync(id);
        if (record is null)
            return null;

        string? lockedPeriod = await FinalizedPeriodAsync(db, record.Date);
        if (lockedPeriod is not null)
            return LockedMessage(lockedPeriod);

        db.AttendanceRecords.Remove(record);
        await db.SaveChangesAsync();
        return null;
    }

    // Returns the period text when the date belongs to a finalized payroll run.
    private static async Task<string?> FinalizedPeriodAsync(ApplicationDbContext db, DateTime date)
    {
        var run = await db.PayrollRuns
            .AsNoTracking()
            .Where(r => r.Status == PayrollStatus.Finalized
                        && r.PeriodStart <= date
                        && r.PeriodEnd >= date)
            .FirstOrDefaultAsync();

        return run is null
            ? null
            : $"{run.PeriodStart:MMM dd} - {run.PeriodEnd:MMM dd, yyyy}";
    }

    private static string LockedMessage(string period) =>
        $"That date is in a finalized payroll run ({period}). Reopen the payroll run before changing attendance.";
}