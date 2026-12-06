using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Data;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Services;

public class EmployeeService : IEmployeeService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public EmployeeService(IDbContextFactory<ApplicationDbContext> factory)
    {
        _factory = factory;
    }

    public async Task<List<Employee>> GetAllAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Employees
            .AsNoTracking()
            .Include(e => e.Department)
            .OrderBy(e => e.Lastname)
            .ThenBy(e => e.Firstname)
            .ToListAsync();
    }

    public async Task<Employee?> GetByIdAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id);
    }

    public async Task AddAsync(Employee employee)
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.Employees.Add(employee);
        // await db.SaveChangesAsync();
        db.SalaryHistories.Add(new SalaryHistory
        {
            Employee = employee,
            PayType = employee.PayType,
            Rate = employee.BasicSalary,
            EffectiveDate = employee.DateHired.Date,
            Reason = "Initial rate"
        });

        await db.SaveChangesAsync();
    }

    public async Task UpdateAsync(Employee employee)
    {
        await using var db = await _factory.CreateDbContextAsync();

        var existing = await db.Employees.FirstOrDefaultAsync(e => e.Id == employee.Id);
        if (existing is null)
            throw new InvalidOperationException("This employee no longer exists.");

        existing.Firstname = employee.Firstname;
        existing.Lastname = employee.Lastname;
        existing.Phonenumber = employee.Phonenumber;
        existing.Email = employee.Email;
        existing.Position = employee.Position;
        existing.DepartmentId = employee.DepartmentId;
        existing.DateHired = employee.DateHired;
        existing.IsActive = employee.IsActive;

        // BasicSalary and PayType are deliberately not copied.
        // Pay changes only through the salary history, which records the date and reason.

        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var employee = await db.Employees.FindAsync(id);
        if (employee is not null)
        {
            db.Employees.Remove(employee);
            await db.SaveChangesAsync();
        }
    }
}