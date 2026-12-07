using Booking.Application;
using Booking.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.UnitTests.Composition;

public class DependencyInjectionTests
{
    [Fact]
    public void Layers_register_into_one_container()
    {
        var services = new ServiceCollection();

        var returned = services.AddApplication().AddInfrastructure(new ConfigurationBuilder().Build());

        returned.ShouldBeSameAs(services);
    }

    [Fact]
    public void Registration_requires_a_service_collection()
    {
        Should.Throw<ArgumentNullException>(() => Booking.Application.DependencyInjection.AddApplication(null!));
        Should.Throw<ArgumentNullException>(() => Booking.Infrastructure.DependencyInjection.AddInfrastructure(null!, new ConfigurationBuilder().Build()));
    }
}
