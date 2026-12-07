using Microsoft.EntityFrameworkCore;
using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Employee> Employees { get; set; }
        public DbSet<Department> Departments { get; set; }
        public DbSet<AttendanceRecord> AttendanceRecords { get; set; }
        public DbSet<SalaryHistory> SalaryHistories { get; set; }
        public DbSet<PayrollSettings> PayrollSettings { get; set; }
        public DbSet<PayItemType> PayItemTypes { get; set; }
        public DbSet<EmployeePayItem> EmployeePayItems { get; set; }
        public DbSet<PayrollRun> PayrollRuns { get; set; }
        public DbSet<Payslip> Payslips { get; set; }
        public DbSet<PayslipLine> PayslipLines { get; set; }

        public DbSet<UserAccount> UserAccounts { get; set; }
        public DbSet<AccessKey> AccessKeys { get; set; }
        public DbSet<SupervisorDepartment> SupervisorDepartments { get; set; }
        public DbSet<RolePermission> RolePermissions { get; set; }
        public DbSet<FeatureFlag> FeatureFlags { get; set; }
        public DbSet<SecuritySettings> SecuritySettings { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }

        public DbSet<LeaveType> LeaveTypes { get; set; }
        public DbSet<LeaveBalance> LeaveBalances { get; set; }
        public DbSet<LeaveRequest> LeaveRequests { get; set; }
        public DbSet<AttendanceCorrection> AttendanceCorrections { get; set; }
        public DbSet<CompanyDocument> CompanyDocuments { get; set; }
        public DbSet<OvertimeRequest> OvertimeRequests { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Employee>()
                .HasOne(e => e.Department)
                .WithMany(d => d.Employees)
                .HasForeignKey(e => e.DepartmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<AttendanceRecord>()
                .HasOne(a => a.Employee)
                .WithMany()
                .HasForeignKey(a => a.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<AttendanceRecord>()
                .HasIndex(a => new { a.EmployeeId, a.Date })
                .IsUnique();

            modelBuilder.Entity<SalaryHistory>()
                .HasOne(h => h.Employee)
                .WithMany()
                .HasForeignKey(h => h.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SalaryHistory>()
                .HasIndex(h => new { h.EmployeeId, h.EffectiveDate })
                .IsUnique();

            modelBuilder.Entity<EmployeePayItem>()
                .HasOne(p => p.Employee)
                .WithMany()
                .HasForeignKey(p => p.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<EmployeePayItem>()
                .HasOne(p => p.PayItemType)
                .WithMany()
                .HasForeignKey(p => p.PayItemTypeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<PayrollSettings>(entity =>
            {
                entity.Property(s => s.WorkStartTime).HasDefaultValue(new TimeSpan(8, 0, 0));
                entity.Property(s => s.PrimaryColor).HasDefaultValue("#4F46E5");
                entity.Property(s => s.SecondaryColor).HasDefaultValue("#0EA5E9");
                entity.Property(s => s.FontFamily).HasDefaultValue("Inter");
                entity.Property(s => s.BorderRadius).HasDefaultValue(12);
                entity.Property(s => s.FontScale).HasDefaultValue(100);
                entity.Property(s => s.OvertimeMultiplier).HasDefaultValue(1.25m);
            });

            modelBuilder.Entity<Payslip>()
                .HasOne(p => p.PayrollRun)
                .WithMany(r => r.Payslips)
                .HasForeignKey(p => p.PayrollRunId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Payslip>()
                .HasOne(p => p.Employee)
                .WithMany()
                .HasForeignKey(p => p.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Payslip>()
                .HasIndex(p => new { p.PayrollRunId, p.EmployeeId })
                .IsUnique();

            modelBuilder.Entity<PayslipLine>()
                .HasOne(l => l.Payslip)
                .WithMany(p => p.Lines)
                .HasForeignKey(l => l.PayslipId)
                .OnDelete(DeleteBehavior.Cascade);

            // ===== Access control =====

            modelBuilder.Entity<UserAccount>(entity =>
            {
                entity.HasIndex(a => a.UsernameNormalized).IsUnique();
                entity.HasIndex(a => a.EmployeeId).IsUnique();

                entity.HasOne(a => a.Employee)
                    .WithMany()
                    .HasForeignKey(a => a.EmployeeId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AccessKey>(entity =>
            {
                entity.HasIndex(k => k.UserAccountId);

                entity.HasOne(k => k.UserAccount)
                    .WithMany(a => a.Keys)
                    .HasForeignKey(k => k.UserAccountId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<SupervisorDepartment>(entity =>
            {
                entity.HasIndex(s => new { s.UserAccountId, s.DepartmentId }).IsUnique();

                entity.HasOne(s => s.UserAccount)
                    .WithMany(a => a.SupervisedDepartments)
                    .HasForeignKey(s => s.UserAccountId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(s => s.Department)
                    .WithMany()
                    .HasForeignKey(s => s.DepartmentId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<RolePermission>()
                .HasIndex(r => new { r.Role, r.Permission })
                .IsUnique();

            modelBuilder.Entity<FeatureFlag>()
                .HasIndex(f => f.Key)
                .IsUnique();

            modelBuilder.Entity<AuditLog>()
                .HasIndex(a => a.At);

            modelBuilder.Entity<SecuritySettings>(entity =>
            {
                entity.Property(s => s.AutoBackupHour).HasDefaultValue(2);
                entity.Property(s => s.BackupKeepCount).HasDefaultValue(14);
            });

            // ===== Self-service =====

            modelBuilder.Entity<LeaveType>()
                .HasIndex(t => t.Name)
                .IsUnique();

            modelBuilder.Entity<LeaveBalance>(entity =>
            {
                entity.HasIndex(b => new { b.EmployeeId, b.LeaveTypeId, b.Year }).IsUnique();

                entity.HasOne(b => b.Employee).WithMany()
                    .HasForeignKey(b => b.EmployeeId).OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(b => b.LeaveType).WithMany()
                    .HasForeignKey(b => b.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<LeaveRequest>(entity =>
            {
                entity.HasIndex(r => new { r.EmployeeId, r.StartDate });

                entity.HasOne(r => r.Employee).WithMany()
                    .HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Cascade);

                entity.HasOne(r => r.LeaveType).WithMany()
                    .HasForeignKey(r => r.LeaveTypeId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<AttendanceCorrection>(entity =>
            {
                entity.HasIndex(c => new { c.EmployeeId, c.Date });

                entity.HasOne(c => c.Employee).WithMany()
                    .HasForeignKey(c => c.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<CompanyDocument>()
                .HasOne(d => d.Employee).WithMany()
                .HasForeignKey(d => d.EmployeeId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<OvertimeRequest>(entity =>
            {
                entity.HasIndex(o => new { o.EmployeeId, o.Date });

                entity.HasOne(o => o.Employee).WithMany()
                    .HasForeignKey(o => o.EmployeeId).OnDelete(DeleteBehavior.Cascade);
            });
            // PostgreSQL: store every DateTime as "timestamp without time zone", exactly as written.
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTime))
                    {
                        property.SetColumnType("timestamp without time zone");
                        property.SetValueConverter(UnspecifiedDateTime.Converter);
                    }
                    else if (property.ClrType == typeof(DateTime?))
                    {
                        property.SetColumnType("timestamp without time zone");
                        property.SetValueConverter(UnspecifiedDateTime.NullableConverter);
                    }
                }
            }
        }
    }
}