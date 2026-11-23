namespace CarRental.Web.Infrastructure.Localization;

/// <summary>IANA time zone ids available on this server, with their current UTC offset, for the settings screen.</summary>
public static class TimeZoneChoices
{
    private static readonly Lazy<IReadOnlyList<(string Id, string Label)>> Cache = new(Build);

    public static IReadOnlyList<(string Id, string Label)> All => Cache.Value;

    private static IReadOnlyList<(string Id, string Label)> Build()
    {
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            // Windows reports Windows ids; store IANA ids so the value is portable (D52).
            if (zone.HasIanaId)
            {
                ids.Add(zone.Id);
            }
            else if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana))
            {
                ids.Add(iana);
            }
        }

        var now = DateTimeOffset.UtcNow;
        return ids
            .Select(id => (Id: id, Zone: TimeZoneInfo.FindSystemTimeZoneById(id)))
            .OrderBy(x => x.Zone.GetUtcOffset(now))
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .Select(x =>
            {
                var offset = x.Zone.GetUtcOffset(now);
                var sign = offset < TimeSpan.Zero ? "-" : "+";
                return (x.Id, $"(UTC{sign}{offset:hh\\:mm}) {x.Id}");
            })
            .ToList();
    }
}
