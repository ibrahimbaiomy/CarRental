using System.Globalization;
using System.Security.Claims;
using CarRental.Core.Common;

namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Scoped <see cref="ICurrentUser"/>. In a Blazor circuit the principal is pushed by
/// <see cref="CurrentUserCircuitHandler"/> (HttpContext must not be used there);
/// in a Static SSR request or controller it comes from the HttpContext.
/// Outside both (BackgroundService scopes) there is no user: system action, unless the system work
/// sets one for its own scope through <see cref="IActingUser"/> (the demo seed, D53).
/// </summary>
public sealed class CurrentUser : ICurrentUser, IActingUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private ClaimsPrincipal? _circuitUser;

    public CurrentUser(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public int? UserId =>
        int.TryParse(Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;

    private ClaimsPrincipal? Principal => _circuitUser ?? _httpContextAccessor.HttpContext?.User;

    internal void SetCircuitUser(ClaimsPrincipal user) => _circuitUser = user;

    void IActingUser.ActAs(int userId, IReadOnlyCollection<string> roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString(CultureInfo.InvariantCulture)) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        _circuitUser = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "System"));
    }
}
