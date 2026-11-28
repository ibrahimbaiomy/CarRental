using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Notifications;

/// <summary>Operations emails (<c>Notifications.OpsEmails</c>, D22) and their language (the company's DefaultLanguage, D33).</summary>
internal static class OperationsRecipients
{
    public static async Task<(IReadOnlyList<string> Emails, string Language)> LoadAsync(AppDbContext db)
    {
        var emails = RentalSettingsRules.SplitEmails(await db.AppSettings.AsNoTracking()
            .Where(a => a.Key == AppSettingKeys.OpsEmails)
            .Select(a => a.Value)
            .FirstOrDefaultAsync());
        if (emails.Count == 0)
        {
            return (emails, Languages.Arabic);
        }

        var language = Languages.OrDefault(await db.RentalSettings.AsNoTracking().Select(s => s.DefaultLanguage).SingleAsync());
        return (emails, language);
    }
}
