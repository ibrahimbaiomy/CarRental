using CarRental.Core.Common;

namespace CarRental.Core.Tests.Infrastructure;

public sealed class TestCurrentUser : ICurrentUser
{
    private readonly HashSet<string> _roles = new(StringComparer.Ordinal);

    public int? UserId { get; set; }

    public bool IsAuthenticated => UserId is not null;

    public bool IsInRole(string role) => _roles.Contains(role);

    public void SetRoles(params string[] roles)
    {
        _roles.Clear();
        _roles.UnionWith(roles);
    }
}
