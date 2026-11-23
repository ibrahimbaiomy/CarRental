namespace CarRental.Core.Users;

/// <summary>
/// Absolute links put into account emails. Implemented by the web host. Identity confirmation and
/// reset links carry userId plus a token: the documented exception of D48.
/// </summary>
public interface IAccountLinkBuilder
{
    string EmailConfirmation(int userId, string encodedCode);

    string PasswordReset(string encodedCode);
}
