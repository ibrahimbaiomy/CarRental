using System.Text.Json;
using CarRental.Core.Bookings;

namespace CarRental.Web.Infrastructure.Bookings;

/// <summary>
/// What was chosen on the booking page (D67), kept in the browser's localStorage per car slug for 24 hours by
/// <c>js/book-draft.js</c>, so a visitor who signs in or registers (the confirmation link opens a new tab) finds
/// it again. Never in a URL. Read back defensively: the browser may hold anything.
/// </summary>
public sealed class BookingDraft
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Company-local "yyyy-MM-ddTHH:mm" (<see cref="LocalTimeParam"/>), both or neither.</summary>
    public string? Pickup { get; set; }

    public string? Return { get; set; }

    public bool WithDriver { get; set; }

    public bool WithDelivery { get; set; }

    public string? DeliveryAddress { get; set; }

    public bool WithCollection { get; set; }

    public string? CollectionAddress { get; set; }

    public string? Notes { get; set; }

    /// <summary>The stored draft, or null when it is missing or unreadable. Texts are cut to their field limits.</summary>
    public static BookingDraft? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        BookingDraft? draft;
        try
        {
            draft = JsonSerializer.Deserialize<BookingDraft>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (draft is null)
        {
            return null;
        }

        draft.DeliveryAddress = Cut(draft.DeliveryAddress, BookingRules.AddressMaxLength);
        draft.CollectionAddress = Cut(draft.CollectionAddress, BookingRules.AddressMaxLength);
        draft.Notes = Cut(draft.Notes, NotesMaxLength);
        return draft;
    }

    /// <summary>The notes field's limit on the booking page.</summary>
    public const int NotesMaxLength = 2000;

    /// <summary>The booking page of a car with the chosen dates (both or neither); a local URL for sign-in ReturnUrl.</summary>
    public static string PagePath(string slug, DateTime? pickupLocal, DateTime? returnLocal) =>
        pickupLocal is DateTime pickup && returnLocal is DateTime ret
            ? $"/book/{slug}?pickup={Uri.EscapeDataString(LocalTimeParam.ToParam(pickup))}&return={Uri.EscapeDataString(LocalTimeParam.ToParam(ret))}"
            : $"/book/{slug}";

    private static string? Cut(string? value, int max) => value is { Length: > 0 } v && v.Length > max ? v[..max] : value;
}
