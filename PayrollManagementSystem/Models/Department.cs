using System.ComponentModel.DataAnnotations;

namespace PayrollManagementSystem.Models
{
    public class Department
    {
        public int Id { get; set; }

        [Required, StringLength(100)]
        public string Name { get; set; } = "";

        [StringLength(250)]
        public string Description { get; set; } = "";

        public List<Employee> Employees { get; set; } = new();
    }
}
