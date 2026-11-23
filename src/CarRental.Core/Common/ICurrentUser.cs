namespace CarRental.Core.Common;

/// <summary>
/// The user behind the current operation. Implemented in CarRental.Web (HTTP request or Blazor circuit).
/// <see cref="UserId"/> is null for anonymous requests and system work (BackgroundService, seed).
/// </summary>
public interface ICurrentUser
{
    int? UserId { get; }

    bool IsAuthenticated { get; }

    bool IsInRole(string role);
}
