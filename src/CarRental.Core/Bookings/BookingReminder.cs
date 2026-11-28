using CarRental.Core.Common;

namespace CarRental.Core.Bookings;

public enum BookingReminderKind
{
    /// <summary>To the renter, at half the D51 payment window.</summary>
    PaymentDeadline,

    /// <summary>To the renter, one day before the return.</summary>
    Return,

    /// <summary>To operations, once the return plus the saved grace has passed.</summary>
    Overdue,
}

/// <summary>
/// A scheduled reminder that was sent (D58). One row per booking, kind and target time (the deadline or the return
/// it is about), so each reminder goes out once, a moved deadline or an extension makes a new one due, and the
/// booking row (and its version, D55) is never touched by the job.
/// </summary>
public class BookingReminder : BaseEntity<int>
{
    public int BookingId { get; set; }

    public BookingReminderKind Kind { get; set; }

    /// <summary>The deadline (PaymentDeadline) or return time (Return, Overdue) the reminder is about.</summary>
    public DateTimeOffset TargetAt { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
