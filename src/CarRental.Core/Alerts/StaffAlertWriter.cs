using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Alerts;

/// <summary>
/// Adds one alert per recipient to the caller's context, so the alerts commit or roll back with the business change and
/// its outbox rows (D33, D72). Recipients: the active staff users in the roles for the kind (StaffAlertRoles), whether
/// or not operations emails are set. Publishing happens after commit (StaffAlertPublishInterceptor).
/// </summary>
internal static class StaffAlertWriter
{
    public static async Task AddAsync(AppDbContext db, StaffAlert alert)
    {
        var roles = StaffAlertRoles.For(alert.Kind).ToList();
        var userIds = await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where u.IsActive && roles.Contains(r.Name!)
                select u.Id)
            .Distinct()
            .ToListAsync();

        foreach (var userId in userIds)
        {
            db.StaffAlerts.Add(new StaffAlert
            {
                UserId = userId,
                Kind = alert.Kind,
                BookingId = alert.BookingId,
                IncidentId = alert.IncidentId,
                MaintenanceRecordId = alert.MaintenanceRecordId,
                Number = alert.Number,
                CustomerName = alert.CustomerName,
                CarLabel = alert.CarLabel,
                Plate = alert.Plate,
                Amount = alert.Amount,
                Count = alert.Count,
            });
        }
    }
}
