using NetArchTest.Rules;
using Pricing.Api.Application;

namespace Pricing.UnitTests;

/// <summary>ADR 0003 at "proportionate size": one project, the dependency rule enforced on namespaces.</summary>
public class ArchitectureTests
{
    private static readonly System.Reflection.Assembly Api = typeof(GetQuote).Assembly;

    [Fact]
    public void Domain_depends_on_nothing_else_in_the_service_or_on_frameworks()
    {
        var result = Types.InAssembly(Api).That().ResideInNamespace("Pricing.Api.Domain")
            .ShouldNot().HaveDependencyOnAny(
                "Pricing.Api.Application", "Pricing.Api.Infrastructure", "Pricing.Api.Endpoints", "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore", "RabbitMQ.Client", "BuildingBlocks", "Microsoft.Kiota")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_endpoints_or_their_libraries()
    {
        var result = Types.InAssembly(Api).That().ResideInNamespace("Pricing.Api.Application")
            .ShouldNot().HaveDependencyOnAny(
                "Pricing.Api.Infrastructure", "Pricing.Api.Endpoints", "Microsoft.EntityFrameworkCore", "Npgsql",
                "Microsoft.AspNetCore", "RabbitMQ.Client", "BuildingBlocks", "Microsoft.Kiota", "System.Net.Http")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }
}
