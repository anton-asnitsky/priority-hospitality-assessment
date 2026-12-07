using System.Reflection;

namespace Booking.Api.Docs;

/// <summary>
/// Swagger UI at <c>/swagger</c> (F-31) over the approved contract <c>docs/api/openapi.yaml</c>, embedded in the
/// assembly. Contract-first: the document is the reviewed file itself, and an integration test checks that every
/// route the API maps is in it and every operation in it is mapped. Development only (ASVS V13), with no
/// override: in other environments <c>/swagger</c> is answered like any unknown path.
/// </summary>
internal static class ApiDocs
{
    public const string DocumentPath = "/swagger/v1/openapi.yaml";

    private const string ResourceName = "openapi.yaml";

    /// <summary>The contract as shipped in the assembly.</summary>
    public static string ReadContract()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        // One line-ending form whatever the checkout (Windows clones may have CRLF).
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>Serves the document and the UI; call before authentication (both are public, read-only).</summary>
    public static WebApplication UseApiDocs(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Environment.IsDevelopment())
        {
            return app;
        }

        // "Try it out" should call the API that serves the page, so this origin is listed first; the contract's own
        // servers (SPA proxy, gateway) follow.
        var document = WithThisOriginFirst(ReadContract());

        app.MapGet(DocumentPath, () => Results.Text(document, "application/yaml"))
            .AllowAnonymous()
            .ExcludeFromDescription();

        app.UseSwaggerUI(options =>
        {
            options.RoutePrefix = "swagger";
            options.DocumentTitle = "Grand Hotel - Booking API";
            options.SwaggerEndpoint(DocumentPath, "Booking API v1");
            options.EnableTryItOutByDefault();
            options.DisplayRequestDuration();
        });

        return app;
    }

    private const string TopLevelServers = "\nservers:\n";

    /// <summary>Adds <c>/</c> to the top-level <c>servers</c> list; fails fast if the contract's layout changed.</summary>
    internal static string WithThisOriginFirst(string contract)
    {
        var index = contract.IndexOf(TopLevelServers, StringComparison.Ordinal);
        if (index < 0 || contract.IndexOf(TopLevelServers, index + 1, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException("openapi.yaml must have exactly one top-level 'servers:' list.");
        }

        return contract.Insert(index + TopLevelServers.Length, "  - url: /\n    description: This API (the origin serving Swagger UI)\n");
    }
}
