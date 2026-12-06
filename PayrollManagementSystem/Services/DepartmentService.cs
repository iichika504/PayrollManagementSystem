using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class DepartmentService : IDepartmentService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public DepartmentService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<List<Department>> GetAllAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Departments
            .AsNoTracking()
            .Include(d => d.Employees)
            .OrderBy(d => d.Name)
            .ToListAsync();
    }

    public async Task AddAsync(Department department)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Departments.Add(department);
        await db.SaveChangesAsync();
    }

    public async Task UpdateAsync(Department department)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Departments.Update(department);
        await db.SaveChangesAsync();
    }

    public async Task<bool> DeleteAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();

        bool inUse = await db.Employees.AnyAsync(e => e.DepartmentId == id);
        if (inUse)
            return false;

        var department = await db.Departments.FindAsync(id);
        if (department is not null)
        {
            db.Departments.Remove(department);
            await db.SaveChangesAsync();
        }
        return true;
    }
}