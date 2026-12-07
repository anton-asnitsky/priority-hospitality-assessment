using NetArchTest.Rules;
using Notification.Worker.Application;

namespace Notification.UnitTests;

/// <summary>ADR 0003 at "proportionate size": one project, the dependency rule enforced on namespaces.</summary>
public class ArchitectureTests
{
    private static readonly System.Reflection.Assembly Worker = typeof(NotifyGuest).Assembly;

    [Fact]
    public void Domain_depends_on_nothing_else_in_the_worker_or_on_frameworks()
    {
        var result = Types.InAssembly(Worker).That().ResideInNamespace("Notification.Worker.Domain")
            .ShouldNot().HaveDependencyOnAny(
                "Notification.Worker.Application", "Notification.Worker.Infrastructure", "Microsoft.EntityFrameworkCore",
                "RabbitMQ.Client", "BuildingBlocks.Messaging", "MailKit", "MimeKit", "Microsoft.Kiota")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_its_libraries()
    {
        var result = Types.InAssembly(Worker).That().ResideInNamespace("Notification.Worker.Application")
            .ShouldNot().HaveDependencyOnAny(
                "Notification.Worker.Infrastructure", "Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ.Client",
                "BuildingBlocks.Messaging", "MailKit", "MimeKit", "Microsoft.Kiota", "System.Net.Http")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(string.Join(", ", result.FailingTypeNames ?? []));
    }
}
