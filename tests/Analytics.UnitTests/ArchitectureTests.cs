using NetArchTest.Rules;
using Analytics.Api.Application;

namespace Analytics.UnitTests;

/// <summary>ADR 0003 at "proportionate size": one project, the dependency rule enforced on namespaces.</summary>
public class ArchitectureTests
{
    private static readonly System.Reflection.Assembly Api = typeof(GetReports).Assembly;

    [Fact]
    public void Domain_depends_on_nothing_else_in_the_service_or_on_frameworks()
    {
        var result = Types.InAssembly(Api).That().ResideInNamespace("Analytics.Api.Domain")
            .ShouldNot().HaveDependencyOnAny(
                "Analytics.Api.Application", "Analytics.Api.Infrastructure", "Analytics.Api.Endpoints", "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore", "RabbitMQ.Client", "BuildingBlocks", "Microsoft.Kiota")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_endpoints_or_their_libraries()
    {
        var result = Types.InAssembly(Api).That().ResideInNamespace("Analytics.Api.Application")
            .ShouldNot().HaveDependencyOnAny(
                "Analytics.Api.Infrastructure", "Analytics.Api.Endpoints", "Microsoft.EntityFrameworkCore", "Npgsql",
                "Microsoft.AspNetCore", "RabbitMQ.Client", "BuildingBlocks", "Microsoft.Kiota", "System.Net.Http")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }
}
