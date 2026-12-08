using System.Net;
using System.Text;
using BuildingBlocks.ServiceClients;
using Microsoft.Extensions.Options;
using Notification.Worker.Infrastructure.Contacts;

namespace Notification.UnitTests;

/// <summary>The Kiota adapter and the client-credentials token provider on a stub handler (D-15, T-51).</summary>
public class ContactClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly IOptions<BookingApiOptions> Options = Microsoft.Extensions.Options.Options.Create(new BookingApiOptions
    {
        BaseUrl = new Uri("http://booking-api:8080"),
        ClientId = "notification",
        ClientSecret = "test-secret",
    });

    [Fact]
    public async Task Contact_is_read_with_a_service_token_for_booking_api_only()
    {
        var stub = new Stub();
        stub.Contact = """{"guestId":"0193f1c2-8d4e-7b3a-9f10-2c4d6e8fa1b3","email":"guest1@grandhotel.example","firstName":"Avery"}""";
        var (client, _) = Create(stub);

        var contact = await client.FindAsync(Samples.GuestId, Ct);

        contact.ShouldNotBeNull();
        contact.Email.ShouldBe("guest1@grandhotel.example");
        contact.FirstName.ShouldBe("Avery");
        stub.TokenForm.ShouldBe("grant_type=client_credentials&client_id=notification&client_secret=test-secret&scope=guests.contact");
        stub.ContactRequest!.RequestUri!.ToString().ShouldBe($"http://booking-api:8080/internal/guests/{Samples.GuestId}/contact");
        stub.ContactRequest.Headers.Authorization!.ToString().ShouldBe("Bearer token-1");
    }

    [Fact]
    public async Task Unknown_guest_is_null()
    {
        var stub = new Stub { ContactStatus = HttpStatusCode.NotFound, Contact = """{"type":"about:blank","title":"Not found","status":404,"traceId":"x","code":"guest_not_found"}""" };
        var (client, _) = Create(stub);

        (await client.FindAsync(Samples.GuestId, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Erased_guest_is_null_so_the_email_is_skipped()
    {
        var stub = new Stub { ContactStatus = HttpStatusCode.Gone, Contact = """{"type":"about:blank","title":"Guest erased","status":410,"traceId":"x","code":"guest_erased"}""" };
        var (client, _) = Create(stub);

        (await client.FindAsync(Samples.GuestId, Ct)).ShouldBeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Other_failures_throw_so_the_message_is_retried(HttpStatusCode status)
    {
        var stub = new Stub { ContactStatus = status, Contact = """{"type":"about:blank","title":"x","status":500,"traceId":"x"}""" };
        var (client, _) = Create(stub);

        await Should.ThrowAsync<Exception>(() => client.FindAsync(Samples.GuestId, Ct));
    }

    [Fact]
    public async Task Refused_token_request_throws()
    {
        var stub = new Stub { TokenStatus = HttpStatusCode.Unauthorized };
        var (client, _) = Create(stub);

        await Should.ThrowAsync<HttpRequestException>(() => client.FindAsync(Samples.GuestId, Ct));
    }

    [Fact]
    public async Task Token_is_cached_until_30_seconds_before_expiry()
    {
        var stub = new Stub();
        var time = new ManualTime();
        var (_, tokens) = Create(stub, time);
        var api = new Uri("http://booking-api:8080/internal/guests/x/contact");

        (await tokens.GetAuthorizationTokenAsync(api, cancellationToken: Ct)).ShouldBe("token-1");
        time.Advance(TimeSpan.FromSeconds(269));
        (await tokens.GetAuthorizationTokenAsync(api, cancellationToken: Ct)).ShouldBe("token-1");
        time.Advance(TimeSpan.FromSeconds(2));
        (await tokens.GetAuthorizationTokenAsync(api, cancellationToken: Ct)).ShouldBe("token-2");
        stub.TokenRequests.ShouldBe(2);
    }

    [Theory]
    [InlineData("http://evil.example:8080/internal/guests/x/contact")]
    [InlineData("https://booking-api:8080/internal/guests/x/contact")]
    [InlineData("http://booking-api:9999/internal/guests/x/contact")]
    public async Task No_token_for_any_other_host_scheme_or_port(string url)
    {
        var stub = new Stub();
        var (_, tokens) = Create(stub);

        (await tokens.GetAuthorizationTokenAsync(new Uri(url), cancellationToken: Ct)).ShouldBeEmpty();
        stub.TokenRequests.ShouldBe(0);
    }

    private static (BookingContactClient Client, ServiceTokenProvider Tokens) Create(Stub stub, TimeProvider? time = null)
    {
#pragma warning disable CA2000 // The clients own the stub for the test's lifetime.
        var tokens = new ServiceTokenProvider(new HttpClient(stub, disposeHandler: false), Options.Value, BookingApiOptions.Scope, time ?? TimeProvider.System);
        return (new BookingContactClient(new HttpClient(stub, disposeHandler: false), tokens, Options), tokens);
#pragma warning restore CA2000
    }

    private sealed class Stub : HttpMessageHandler
    {
        public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode ContactStatus { get; set; } = HttpStatusCode.OK;

        public string Contact { get; set; } = "{}";

        public int TokenRequests { get; private set; }

        public string? TokenForm { get; private set; }

        public HttpRequestMessage? ContactRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/internal/auth/token")
            {
                TokenRequests++;
                TokenForm = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(TokenStatus)
                {
                    Content = new StringContent(
                        $$"""{"access_token":"token-{{TokenRequests}}","token_type":"Bearer","expires_in":300,"scope":"guests.contact"}""",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            ContactRequest = request;
            return new HttpResponseMessage(ContactStatus)
            {
                Content = new StringContent(Contact, Encoding.UTF8, ContactStatus == HttpStatusCode.OK ? "application/json" : "application/problem+json"),
            };
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
