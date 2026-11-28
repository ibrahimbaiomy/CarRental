using CarRental.Core.Demo;

namespace CarRental.Web.Infrastructure.Demo;

/// <summary>Demo mode wiring (D53). Nothing is registered unless <c>Demo:Seed</c> is on.</summary>
public static class DemoSetup
{
    /// <summary>Call before <c>AddCore</c>: the demo time provider replaces the system one.</summary>
    public static void AddDemo(this WebApplicationBuilder builder)
    {
        if (!DemoSeeder.IsEnabled(builder.Configuration))
        {
            if (builder.Configuration.GetValue<bool>(DemoSeeder.ResetFlag))
            {
                throw new InvalidOperationException($"{DemoSeeder.ResetFlag} needs {DemoSeeder.SeedFlag}.");
            }

            return;
        }

        builder.Services.AddSingleton<TimeProvider>(new DemoTimeProvider(TimeProvider.System));
        builder.Services.AddSingleton<IDemoPhotoSource, FolderDemoPhotoSource>();
        if (builder.Configuration.GetValue<bool>(DemoSeeder.ResetFlag))
        {
            builder.Services.AddHostedService<DemoResetWorker>();
        }
    }
}
