using System.Reflection;
using NetArchTest.Rules;

namespace Booking.UnitTests.Architecture;

/// <summary>Fitness functions for the Clean Architecture dependency rule (ADR 0003).</summary>
public class LayeringTests
{
    private static readonly Assembly Domain = typeof(Booking.Domain.AssemblyReference).Assembly;
    private static readonly Assembly Application = typeof(Booking.Application.AssemblyReference).Assembly;
    private static readonly Assembly Infrastructure = typeof(Booking.Infrastructure.AssemblyReference).Assembly;

    [Fact]
    public void Domain_depends_on_no_other_layer_or_framework()
    {
        var result = Types.InAssembly(Domain)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Booking.Application",
                "Booking.Infrastructure",
                "Booking.Api",
                "Booking.Contracts",
                "BuildingBlocks",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "Microsoft.Extensions",
                "RabbitMQ.Client")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Application_depends_on_no_outer_layer_or_infrastructure_framework()
    {
        var result = Types.InAssembly(Application)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Booking.Infrastructure",
                "Booking.Api",
                "Microsoft.EntityFrameworkCore",
                "Npgsql",
                "Microsoft.AspNetCore",
                "RabbitMQ.Client",
                // F-52: wire contracts and the messaging layer are adapters' business (ADR 0006).
                "Booking.Contracts",
                "BuildingBlocks")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_api()
    {
        var result = Types.InAssembly(Infrastructure)
            .ShouldNot()
            .HaveDependencyOn("Booking.Api")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Theory]
    [InlineData("Booking.Domain", new string[0])]
    [InlineData("Booking.Application", new[] { "Booking.Domain" })]
    [InlineData("Booking.Infrastructure", new[] { "Booking.Application", "Booking.Domain", "Booking.Contracts" })]
    [InlineData("Booking.Contracts", new string[0])]
    public void Project_references_follow_the_dependency_rule(string assemblyName, string[] allowed)
    {
        var assembly = Assembly.Load(assemblyName);
        var bookingReferences = assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => name.StartsWith("Booking.", StringComparison.Ordinal));

        bookingReferences.ShouldAllBe(name => allowed.Contains(name));
    }

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []);
}
