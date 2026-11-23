using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;

namespace CarRental.Web.Infrastructure.Security;

/// <summary>
/// Keeps <see cref="CurrentUser"/> in sync with the circuit's authentication state,
/// so services called from interactive components see the right user.
/// </summary>
public sealed class CurrentUserCircuitHandler : CircuitHandler, IDisposable
{
    private readonly AuthenticationStateProvider _authenticationStateProvider;
    private readonly CurrentUser _currentUser;

    public CurrentUserCircuitHandler(AuthenticationStateProvider authenticationStateProvider, CurrentUser currentUser)
    {
        _authenticationStateProvider = authenticationStateProvider;
        _currentUser = currentUser;
    }

    public override async Task OnCircuitOpenedAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        _authenticationStateProvider.AuthenticationStateChanged += OnAuthenticationStateChanged;
        var state = await _authenticationStateProvider.GetAuthenticationStateAsync();
        _currentUser.SetCircuitUser(state.User);
    }

    public void Dispose()
    {
        _authenticationStateProvider.AuthenticationStateChanged -= OnAuthenticationStateChanged;
    }

    private async void OnAuthenticationStateChanged(Task<AuthenticationState> task)
    {
        try
        {
            var state = await task;
            _currentUser.SetCircuitUser(state.User);
        }
        catch
        {
            // A failed state change leaves the previous principal; the revalidating provider signs the user out.
        }
    }
}
