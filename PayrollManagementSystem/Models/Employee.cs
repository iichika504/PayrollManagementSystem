using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

/*
 * Note: Represents employee record.
 * Note: Equivalent to winforms project would be 
 * a model class that represents a database table.
*/

namespace PayrollManagementSystem.Models
{
    public class Employee
    {
        // Employee
        public int Id { get; set; }

        [Required, StringLength(50)]
        public string Firstname { get; set; } = "";

        [Required, StringLength(50)]
        public string Lastname { get; set; } = "";

        [Required,StringLength(50)]
        public string Phonenumber { get; set; } = "";

        [StringLength(50)]
        public string Email { get; set; } = "";

        [StringLength(50)]
        public string Position { get; set; } = "";

        [Precision(18, 2)]
        public decimal BasicSalary { get; set; }
        public DateTime DateHired { get; set; } = DateTime.Today;
        public bool IsActive { get; set; } = true;


        // Department
        public int? DepartmentId { get; set; }
        public Department? Department { get; set; }

        // Payroll
        public PayType PayType { get; set; } = PayType.Monthly;
    }
}
