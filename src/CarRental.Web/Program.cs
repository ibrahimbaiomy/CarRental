using CarRental.Core;
using CarRental.Core.Common;
using CarRental.Core.Users;
using CarRental.Web.Components;
using CarRental.Web.Infrastructure;
using CarRental.Web.Infrastructure.Background;
using CarRental.Web.Infrastructure.Demo;
using CarRental.Web.Infrastructure.Payments;
using CarRental.Web.Infrastructure.Notifications;
using CarRental.Core.Notifications;
using Microsoft.AspNetCore.Components.Authorization;
using CarRental.Web.Infrastructure.Localization;
using CarRental.Web.Infrastructure.Security;
using CarRental.Web.Infrastructure.Storage;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Identity;
using Serilog;

// Bootstrap logger catches startup failures (bad config, unknown time zone) before the host logger exists.
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    // D38: "--migrate" runs the one-shot migration step instead of the web app.
    var migrateOnly = StartupTasks.IsMigrateCommand(args);
    var builder = WebApplication.CreateBuilder(StartupTasks.HostArguments(args));

    // D37: browser checks run against a throwaway E2E database (scripts/e2e.ps1), never the dev one.
    E2EDatabase.Apply(builder);

    // Emails need the public address for links and the logo; required outside Development.
    PublicBaseUrlSetup.Validate(builder);

    // Serilog: console + rolling file, configured in the "Serilog" section (D36).
    builder.Services.AddSerilog((services, configuration) => configuration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext());

    builder.Services.AddAppLocalization();

    builder.Services.AddRazorComponents()
        .AddInteractiveServerComponents();

    // Current user (HTTP request or Blazor circuit), consumed by Core.
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddScoped<CurrentUser>();
    builder.Services.AddScoped<BlazorKit.Feedback.ToastService>(); // success toasts, one set per circuit
    builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
    builder.Services.AddScoped<IActingUser>(sp => sp.GetRequiredService<CurrentUser>());
    builder.Services.AddScoped<CircuitHandler, CurrentUserCircuitHandler>();
    builder.Services.AddSingleton<CarRental.Web.Infrastructure.Bookings.SentBookingNotice>();

    // D53: demo mode (time provider, photos, nightly reset) before AddCore; nothing when Demo:Seed is off.
    builder.AddDemo();
    builder.Services.AddCore(builder.Configuration);

    // D72: staff alerts pushed live to the open staff circuits (in-process, one server, D19); replaces Core's no-op publisher.
    builder.Services.AddSingleton<CarRental.Web.Infrastructure.Alerts.StaffAlertHub>();
    builder.Services.AddSingleton<CarRental.Core.Alerts.IStaffAlertPublisher>(sp => sp.GetRequiredService<CarRental.Web.Infrastructure.Alerts.StaffAlertHub>());
    builder.Services.AddScoped<CarRental.Web.Infrastructure.Alerts.AlertTargets>();
    builder.Services.AddScoped<CarRental.Web.Infrastructure.Alerts.EntityChanges>();

    // D34: online payment gateway (Payments:Gateway); the fake one is checked against the database at startup.
    builder.AddPaymentGateway();

    // Identity: Core registers users, roles, stores and rules; the web host adds sign-in, tokens and cookies.
    new IdentityBuilder(typeof(ApplicationUser), typeof(ApplicationRole), builder.Services)
        .AddSignInManager()
        .AddDefaultTokenProviders();
    builder.Services.AddCascadingAuthenticationState();
    builder.Services.AddScoped<AuthenticationStateProvider, RevalidatingIdentityAuthenticationStateProvider>();
    builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = IdentityConstants.ApplicationScheme;
            options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
        })
        .AddIdentityCookies();
    builder.Services.AddCookieOnlySignIn();
    builder.Services.AddAuthorization();
    builder.Services.AddAppRateLimiting(builder.Configuration);
    builder.Services.AddAppHsts();

    // Files (D17): storage roots, upload limits, private-file tokens, persisted Data Protection keys (D18).
    builder.Services.AddAppStorage(builder.Configuration, builder.Environment);
    builder.Services.AddControllers();

    // Cookies re-check the security stamp every minute, like circuits (D14): deactivation ends sessions quickly.
    builder.Services.Configure<SecurityStampValidatorOptions>(options =>
        options.ValidationInterval = RevalidatingIdentityAuthenticationStateProvider.Interval);

    // Notifications: SMTP email sender (validated at startup, D15) and the outbox dispatcher (D33).
    builder.Services.AddOptions<SmtpOptions>()
        .Bind(builder.Configuration.GetSection(SmtpOptions.SectionName))
        .ValidateDataAnnotations()
        .ValidateOnStart();
    builder.Services.AddSingleton<INotificationSender, SmtpEmailSender>();
    builder.Services.AddHostedService<NotificationDispatchWorker>();
    builder.Services.AddSingleton<IAccountLinkBuilder, AccountLinkBuilder>();

    var app = builder.Build();

    if (migrateOnly)
    {
        await app.MigrateOnlyAsync();
        return;
    }

    await app.InitializeDatabaseAsync();

    if (!app.Environment.IsDevelopment())
    {
        app.UseExceptionHandler("/Error", createScopeForErrors: true);
        app.UseHsts();
    }

    // D18: nosniff, frame-ancestors 'self', referrer policy on every response.
    app.UseSecurityHeaders();

    app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
    app.UseHttpsRedirection();
    app.UseSerilogRequestLogging();

    app.UseAppLocalization();
    app.UseRateLimiter();

    // Explicit, so they run after the security headers and HSTS: otherwise WebApplication puts them at the very start
    // and a sign-in challenge (401/302) would leave without those headers.
    app.UseAuthentication();
    app.UseAuthorization();

    app.UseAntiforgery();

    app.MapStaticAssets();
    app.UsePublicMedia();
    app.MapRazorComponents<App>()
        .AddInteractiveServerRenderMode();
    app.MapAccountEndpoints();
    app.MapControllers();

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

/// <summary>Entry point type, public for WebApplicationFactory in CarRental.Web.Tests.</summary>
public partial class Program;
