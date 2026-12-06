using System.ComponentModel.DataAnnotations;

namespace PayrollManagementSystem.Models;

public class PayItemType
{
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string Name { get; set; } = "";

    public PayItemKind Kind { get; set; } = PayItemKind.Earning;

    public bool IsTaxable { get; set; } = true;

    public bool CountsToward13thMonth { get; set; }

    public bool IsActive { get; set; } = true;
}