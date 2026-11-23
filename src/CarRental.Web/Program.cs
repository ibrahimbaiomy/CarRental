using CarRental.Core;
using CarRental.Core.Common;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using CarRental.Web.Components;
using CarRental.Web.Infrastructure.Localization;
using CarRental.Web.Infrastructure.Security;
using Microsoft.AspNetCore.Components.Server.Circuits;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddAppLocalization();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Current user (HTTP request or Blazor circuit), consumed by Core.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
builder.Services.AddScoped<CircuitHandler, CurrentUserCircuitHandler>();

builder.Services.AddCore(builder.Configuration);

// Identity: Core registers users, roles, stores and rules; the web host adds sign-in, tokens and cookies.
new IdentityBuilder(typeof(ApplicationUser), typeof(ApplicationRole), builder.Services)
    .AddSignInManager()
    .AddDefaultTokenProviders();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();
builder.Services.AddAuthorization();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAppLocalization();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
