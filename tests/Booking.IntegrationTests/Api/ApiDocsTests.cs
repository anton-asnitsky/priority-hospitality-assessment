using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Booking.IntegrationTests.Api;

/// <summary>F-31: Swagger UI over the approved contract, the contract matching the mapped routes, Development only.</summary>
public partial class ApiDocsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Swagger_ui_is_served_in_development()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/swagger/index.html", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("swagger-ui");
    }

    [Fact]
    public async Task Document_is_the_approved_contract_with_this_origin_listed_first()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/swagger/v1/openapi.yaml", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/yaml");
        var served = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var contract = (await File.ReadAllTextAsync(ContractPath("openapi.yaml"), TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
        served.ShouldContain("servers:\n  - url: /\n");
        served.Replace("  - url: /\n    description: This API (the origin serving Swagger UI)\n", string.Empty, StringComparison.Ordinal)
            .ShouldBe(contract);
    }

    [Theory]
    [InlineData("/swagger/index.html")]
    [InlineData("/swagger/v1/openapi.yaml")]
    public async Task Docs_are_not_served_in_production_by_default(string path)
    {
        using var production = factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("Jwt:SigningKey", Auth.TestKeys.IssuerPem));
        using var client = production.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        using var unknown = await client.GetAsync(new Uri("/no-such-path", UriKind.Relative), TestContext.Current.CancellationToken);

        // Answered like any unknown path (deny-by-default makes that a 401 without a token), so nothing is served.
        response.StatusCode.ShouldBe(unknown.StatusCode);
        response.StatusCode.ShouldNotBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/swagger/index.html")]
    [InlineData("/swagger/v1/openapi.yaml")]
    public async Task Docs_are_served_in_production_when_explicitly_enabled(string path)
    {
        // F-40: the compose stack's opt-in SWAGGER_UI sets ApiDocs__Enabled=true.
        using var production = factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .UseSetting("ApiDocs:Enabled", "true")
            .UseSetting("Jwt:SigningKey", Auth.TestKeys.IssuerPem));
        using var client = production.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void Every_mapped_route_is_in_the_contract_and_every_contract_operation_is_mapped()
    {
        var mapped = MappedOperations()
            .Where(operation => !operation.Contains(" /health/", StringComparison.Ordinal) && !operation.Contains(" /swagger/", StringComparison.Ordinal)
                // Internal key document for token validators (F-50); never routed publicly, so not in the public contract.
                && !operation.Contains(" /.well-known/", StringComparison.Ordinal)
                // Service-to-service routes (F-52) are described only in booking-internal.yaml (next test).
                && !operation.Contains(" /internal/", StringComparison.Ordinal))
            .ToHashSet();

        var documented = ContractOperations(File.ReadAllText(ContractPath("openapi.yaml")));

        mapped.Except(documented).ShouldBeEmpty("routes the API maps but the contract does not document");
        documented.Except(mapped).ShouldBeEmpty("operations in the contract the API does not map");
    }

    [Fact]
    public void Internal_routes_match_the_internal_contract_and_stay_out_of_the_public_one()
    {
        var mapped = MappedOperations().Where(operation => operation.Contains(" /internal/", StringComparison.Ordinal)).ToHashSet();

        var documented = ContractOperations(File.ReadAllText(ContractPath("booking-internal.yaml")));

        mapped.ShouldNotBeEmpty();
        mapped.ShouldBe(documented, ignoreOrder: true);
        ContractOperations(File.ReadAllText(ContractPath("openapi.yaml")))
            .ShouldNotContain(operation => operation.Contains(" /internal/", StringComparison.Ordinal));
    }

    private HashSet<string> MappedOperations()
    {
        using var client = factory.CreateClient();
        return factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(method => $"{method.ToUpperInvariant()} /{Normalise(endpoint.RoutePattern.RawText ?? string.Empty)}"))
            .ToHashSet();
    }

    /// <summary><c>api/bookings/{id:guid}</c> -> <c>api/bookings/{id}</c>.</summary>
    private static string Normalise(string pattern) => RouteConstraint().Replace(pattern.TrimStart('/'), "{$1}");

    private static HashSet<string> ContractOperations(string yaml)
    {
        var operations = new HashSet<string>();
        string? path = null;
        foreach (var line in yaml.ReplaceLineEndings("\n").Split('\n'))
        {
            var pathMatch = PathLine().Match(line);
            if (pathMatch.Success)
            {
                path = pathMatch.Groups[1].Value;
                continue;
            }

            if (line.Length > 0 && !line.StartsWith(' '))
            {
                path = null; // left the `paths:` section
            }

            var methodMatch = MethodLine().Match(line);
            if (path is not null && methodMatch.Success)
            {
                operations.Add($"{methodMatch.Groups[1].Value.ToUpperInvariant()} {path}");
            }
        }

        return operations;
    }

    private static string ContractPath(string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "docs", "api", "openapi.yaml")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new InvalidOperationException("Repository root not found."), "docs", "api", file);
    }

    [GeneratedRegex(@"\{([A-Za-z]+)(:[^}]*)?\}")]
    private static partial Regex RouteConstraint();

    [GeneratedRegex(@"^  (/[^:\s]+):\s*$")]
    private static partial Regex PathLine();

    [GeneratedRegex(@"^    (get|post|put|delete|patch):\s*$")]
    private static partial Regex MethodLine();
}
