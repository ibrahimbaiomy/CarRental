namespace CarRental.Core.Notifications;

/// <summary>
/// Thrown by an <see cref="INotificationSender"/> when retrying cannot help (an invalid address, a recipient
/// or message the server refuses for good). The dispatcher marks the row Failed at once instead of backing off;
/// an Admin can still retry it from the notifications screen.
/// </summary>
public sealed class PermanentNotificationException : Exception
{
    public PermanentNotificationException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
