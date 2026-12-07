using System.Reflection;

namespace Booking.Api.Docs;

/// <summary>
/// Swagger UI at <c>/swagger</c> (F-31) over the approved contract <c>docs/api/openapi.yaml</c>, embedded in the
/// assembly. Contract-first: the document is the reviewed file itself, and an integration test checks that every
/// route the API maps is in it and every operation in it is mapped. On in Development; elsewhere only when
/// <c>ApiDocs:Enabled</c> is <c>true</c> (F-40: the compose stack's opt-in <c>SWAGGER_UI</c>, Anton 2026-12-07),
/// and a start-up warning says so. Otherwise <c>/swagger</c> is answered like any unknown path (ASVS V13).
/// </summary>
internal static partial class ApiDocs
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Swagger UI is served at /swagger in environment {Environment} because ApiDocs:Enabled is true.")]
    private static partial void LogEnabledOutsideDevelopment(ILogger logger, string environment);

    public const string DocumentPath = "/swagger/v1/openapi.yaml";

    /// <summary>Opt-in outside Development (<c>ApiDocs__Enabled=true</c>).</summary>
    public const string EnabledKey = "ApiDocs:Enabled";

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
            if (!app.Configuration.GetValue<bool>(EnabledKey))
            {
                return app;
            }

            LogEnabledOutsideDevelopment(app.Logger, app.Environment.EnvironmentName);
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
