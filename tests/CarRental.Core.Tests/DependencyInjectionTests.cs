using CarRental.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests;

public class DependencyInjectionTests
{
    [Fact]
    public void AddCore_registers_without_error()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        services.AddCore(configuration);

        Assert.NotNull(services.BuildServiceProvider());
    }
}
