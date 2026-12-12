namespace CarRental.Core.Alerts;

/// <summary>A new alert for one user, as handed to the publisher after commit.</summary>
public readonly record struct StaffAlertPosted(int UserId, long AlertId);

/// <summary>
/// Tells the users' open screens about alerts (D72). Implemented in CarRental.Web (in-process, one server per
/// deployment, D19); Core registers a publisher that does nothing. Called only after the change committed, never
/// throws into the caller.
/// </summary>
public interface IStaffAlertPublisher
{
    /// <summary>New alerts, already saved.</summary>
    void Posted(IReadOnlyList<StaffAlertPosted> alerts);

    /// <summary>The user's read state changed (another tab updates its count).</summary>
    void ReadChanged(int userId);
}

internal sealed class NoStaffAlertPublisher : IStaffAlertPublisher
{
    public void Posted(IReadOnlyList<StaffAlertPosted> alerts)
    {
    }

    public void ReadChanged(int userId)
    {
    }
}
