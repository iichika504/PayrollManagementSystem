using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class PayItemService : IPayItemService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public PayItemService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    // ===== Pay item types =====

    public async Task<List<PayItemType>> GetTypesAsync(bool activeOnly = false)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var query = db.PayItemTypes.AsNoTracking();
        if (activeOnly)
            query = query.Where(t => t.IsActive);

        return await query
            .OrderBy(t => t.Kind)
            .ThenBy(t => t.Name)
            .ToListAsync();
    }

    // Returns null when saved, or an error message.
    public async Task<string?> SaveTypeAsync(PayItemType type)
    {
        type.Name = (type.Name ?? "").Trim();

        if (type.Name.Length == 0)
            return "Name is required.";

        // Deductions are never taxable income and never count toward 13th month.
        if (type.Kind == PayItemKind.Deduction)
        {
            type.IsTaxable = false;
            type.CountsToward13thMonth = false;
        }

        await using var db = await _factory.CreateDbContextAsync();

        string lowered = type.Name.ToLower();
        bool duplicate = await db.PayItemTypes
            .AnyAsync(t => t.Name.ToLower() == lowered && t.Id != type.Id);

        if (duplicate)
            return "A pay item with that name already exists.";

        if (type.Id == 0)
            db.PayItemTypes.Add(type);
        else
            db.PayItemTypes.Update(type);

        await db.SaveChangesAsync();
        return null;
    }

    // Returns false when the type is still assigned to someone.
    public async Task<bool> DeleteTypeAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();

        bool inUse = await db.EmployeePayItems.AnyAsync(p => p.PayItemTypeId == id);
        if (inUse)
            return false;

        var type = await db.PayItemTypes.FindAsync(id);
        if (type is not null)
        {
            db.PayItemTypes.Remove(type);
            await db.SaveChangesAsync();
        }
        return true;
    }

    // ===== Assignments =====

    public async Task<List<EmployeePayItem>> GetForEmployeeAsync(int employeeId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.EmployeePayItems
            .AsNoTracking()
            .Include(p => p.PayItemType)
            .Where(p => p.EmployeeId == employeeId)
            .OrderByDescending(p => p.StartDate)
            .ToListAsync();
    }

    public async Task<string?> SaveAssignmentAsync(EmployeePayItem item)
    {
        if (item.PayItemTypeId == 0)
            return "Please choose a pay item.";

        if (item.Amount <= 0)
            return "Amount must be greater than zero.";

        item.StartDate = item.StartDate.Date;
        item.EndDate = item.Schedule == PayItemSchedule.OneTime ? null : item.EndDate?.Date;
        item.Remarks = (item.Remarks ?? "").Trim();

        if (item.EndDate.HasValue && item.EndDate.Value < item.StartDate)
            return "End date cannot be before the start date.";

        await using var db = await _factory.CreateDbContextAsync();

        bool typeAvailable = await db.PayItemTypes
            .AnyAsync(t => t.Id == item.PayItemTypeId && t.IsActive);

        if (!typeAvailable)
            return "That pay item is not available.";

        if (item.Id == 0)
            db.EmployeePayItems.Add(item);
        else
            db.EmployeePayItems.Update(item);

        await db.SaveChangesAsync();
        return null;
    }

    public async Task DeleteAssignmentAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var item = await db.EmployeePayItems.FindAsync(id);
        if (item is not null)
        {
            db.EmployeePayItems.Remove(item);
            await db.SaveChangesAsync();
        }
    }
}