using BuildingBlocks.ServiceClients;
using Microsoft.Extensions.Options;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Notification.Worker.Application;
using Notification.Worker.Infrastructure.Contacts.Generated;

namespace Notification.Worker.Infrastructure.Contacts;

/// <summary><c>BookingApi:*</c>: booking-api's internal address and this worker's service client (ADR 0014 section 6).</summary>
public sealed class BookingApiOptions : ServiceClientOptions
{
    public const string SectionName = "BookingApi";

    /// <summary>The published demo secret (accepted residual RR-19), refused outside Development unless allowed.</summary>
    public const string DemoClientSecret = "dev-only-notification-client";

    /// <summary>Scope of this worker's service token.</summary>
    public const string Scope = "guests.contact";

    public BookingApiOptions() => ClientId = "notification";
}

/// <summary>
/// <see cref="IGuestContactClient"/> through the Kiota client generated from <c>docs/api/booking-internal.yaml</c>
/// (D-15, <c>scripts/generate-clients.sh</c>). Kiota's retry and redirect handlers are not attached: a token never
/// follows a redirect, and retries belong to the message (in-process attempts, delay tiers). 404 = the guest no longer
/// exists, 410 = the guest was erased (F-62); every other failure throws and the message is retried.
/// </summary>
internal sealed class BookingContactClient(HttpClient http, ServiceTokenProvider tokens, IOptions<BookingApiOptions> options) : IGuestContactClient
{
    public async Task<GuestContact?> FindAsync(Guid guestId, CancellationToken cancellationToken)
    {
        using var adapter = new HttpClientRequestAdapter(new BaseBearerTokenAuthenticationProvider(tokens), httpClient: http)
        {
            BaseUrl = options.Value.BaseUrl.ToString().TrimEnd('/'),
        };
        var client = new BookingInternalClient(adapter);
        try
        {
            var contact = await client.Internal.Guests[guestId].Contact.GetAsync(cancellationToken: cancellationToken);
            return contact is { Email: { Length: > 0 } email, FirstName: { } firstName }
                ? new GuestContact(email, firstName)
                : throw new InvalidOperationException("booking-api returned an incomplete contact.");
        }
        catch (ApiException ex) when (ex.ResponseStatusCode is 404 or 410)
        {
            return null;
        }
        catch (ApiException ex) when (ex.ResponseStatusCode == 401)
        {
            // The next attempt (in-process retry) asks for a new token.
            tokens.Invalidate();
            throw;
        }
    }
}
