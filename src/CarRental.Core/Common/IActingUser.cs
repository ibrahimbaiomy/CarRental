namespace CarRental.Core.Common;

/// <summary>
/// Lets system work run Core services as a given user inside its own DI scope, so the services' own role
/// checks and audit columns apply (the demo seed, D53). Implemented by the host's scoped
/// <see cref="ICurrentUser"/>; nothing reachable from a request calls it.
/// </summary>
public interface IActingUser
{
    void ActAs(int userId, IReadOnlyCollection<string> roles);
}
