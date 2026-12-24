namespace CarRental.Web.Infrastructure.Security;

public static class CookieOnlySignIn
{
    /// <summary>
    /// Only our Identity cookie signs a user in (D73). By default IIS hands its own user (Basic or Windows
    /// Authentication on the site) to every request, and without our cookie that user stays: a signed-in visitor
    /// with no name and no roles, whom signing out cannot remove. The first line covers in-process hosting, the
    /// second out-of-process; neither has any effect without IIS.
    /// </summary>
    public static IServiceCollection AddCookieOnlySignIn(this IServiceCollection services)
    {
        services.Configure<IISServerOptions>(options => options.AutomaticAuthentication = false);
        services.Configure<IISOptions>(options => options.AutomaticAuthentication = false);
        return services;
    }
}
