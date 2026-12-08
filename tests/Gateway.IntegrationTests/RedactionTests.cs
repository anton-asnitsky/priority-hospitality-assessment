using System.Globalization;
using BuildingBlocks.Observability;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Gateway.IntegrationTests;

/// <summary>
/// F-64 (D-18, ADR 0012 section 3, T-43, ASVS V16): the Serilog redaction applies before both sinks - the compact JSON
/// written to stdout and the events handed to the OTLP sink (captured here as an <see cref="ILogEventSink"/>).
/// </summary>
public sealed class RedactionTests
{
    private sealed record GuestDto(Guid Id, string FirstName, string LastName, string Email, string Phone, string RoomType);

    private sealed class Capture : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    /// <summary>The stdout sink's formatter (compact JSON), into a string.</summary>
    private sealed class JsonSink(TextWriter writer) : ILogEventSink
    {
        private readonly CompactJsonFormatter _formatter = new();

        public void Emit(LogEvent logEvent) => _formatter.Format(logEvent, writer);
    }

    private static (string Json, LogEvent Event) Log(Action<ILogger> write)
    {
        using var stdout = new StringWriter();
        var otlp = new Capture();
        using (var logger = new LoggerConfiguration()
                   .WithPiiRedaction()
                   .WriteTo.Sink(new JsonSink(stdout))
                   .WriteTo.Sink(otlp)
                   .CreateLogger())
        {
            write(logger);
        }

        return (stdout.ToString(), otlp.Events.Single());
    }

    private const string Jwt = "eyJhbGciOiJFUzI1NiJ9.eyJzdWIiOiIxMjMifQ.c2lnbmF0dXJl";

    [Fact]
    public void Destructured_objects_lose_contact_data_and_names()
    {
        var guest = new GuestDto(Guid.Empty, "Avery", "Demo", "guest1@grandhotel.example", "+1-202-555-0101", "Suite");

        var (json, logEvent) = Log(logger => logger.Information("Guest {@Guest} checked", guest));

        foreach (var output in new[] { json, logEvent.RenderMessage(CultureInfo.InvariantCulture), logEvent.Properties["Guest"].ToString() })
        {
            output.ShouldNotContain("Avery");
            output.ShouldNotContain("guest1@grandhotel.example");
            output.ShouldNotContain("555-0101");
            output.ShouldContain("Suite");
        }
    }

    [Fact]
    public void Emails_and_tokens_in_scalar_properties_are_masked()
    {
        var (json, logEvent) = Log(logger => logger.Information("Sent to {Recipient} with {Header}", "guest2@grandhotel.example", $"Bearer {Jwt}"));

        json.ShouldNotContain("guest2@grandhotel.example");
        json.ShouldNotContain(Jwt);
        logEvent.RenderMessage(CultureInfo.InvariantCulture).ShouldBe("Sent to \"***\" with \"Bearer ***\"");
    }

    [Theory]
    [InlineData("Email")]
    [InlineData("GuestPhone")]
    [InlineData("password")]
    [InlineData("access_token")]
    public void Properties_named_like_personal_data_are_masked_whole(string name)
    {
        var (json, logEvent) = Log(logger => logger.ForContext(name, "plain-value").Information("x"));

        json.ShouldNotContain("plain-value");
        logEvent.Properties[name].ToString().ShouldBe("\"***\"");
    }

    [Fact]
    public void Ids_and_correlation_ids_are_kept()
    {
        var id = Guid.CreateVersion7();

        var (json, _) = Log(logger => logger.ForContext("correlation.id", "abc-123").Information("Booking {BookingId} created", id));

        json.ShouldContain(id.ToString());
        json.ShouldContain("abc-123");
    }

    [Fact]
    public void Free_text_masking_covers_both_patterns() =>
        PiiRedaction.MaskText($"mail a.b@x.example token {Jwt}.").ShouldBe("mail *** token ***.");
}
