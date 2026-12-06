using PayrollManagementSystem.Models;

namespace PayrollManagementSystem.Helpers;

public static class StatusUi
{
    public static string Pill(RequestStatus status) => status switch
    {
        RequestStatus.Approved => "status-pill ok",
        RequestStatus.Rejected => "status-pill danger",
        RequestStatus.Cancelled => "status-pill off",
        _ => "status-pill warn"
    };

    public static string FileSize(long bytes) =>
        bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / 1024.0 / 1024.0:0.0} MB";
}