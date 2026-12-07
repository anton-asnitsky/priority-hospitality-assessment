using BuildingBlocks.Messaging;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using Notification.Worker.Application;

namespace Notification.Worker.Infrastructure.Email;

/// <summary><c>Smtp:*</c>. Locally Mailpit on the internal network (no auth, no TLS; never leaves the host).</summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "mailpit";

    public int Port { get; set; } = 1025;

    /// <summary><c>None</c> locally (Mailpit); <c>StartTls</c> or <c>SslOnConnect</c> for a real relay.</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.None;

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string FromAddress { get; set; } = "reservations@grandhotel.example";

    public string FromName { get; set; } = "Grand Hotel";

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
}

/// <summary>Sends one message per connection with MailKit (simple and enough for the volume of a hotel).</summary>
internal sealed class SmtpEmailSender(IOptions<SmtpOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var settings = options.Value;
        using var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        try
        {
            mime.To.Add(new MailboxAddress(message.ToName, message.To));
        }
        catch (ParseException ex)
        {
            // An address that cannot be parsed never will be: straight to the dead-letter queue, no retries.
            throw new PermanentMessageException("invalid_address", "The guest's e-mail address cannot be parsed.", ex);
        }
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var smtp = new SmtpClient { Timeout = (int)settings.Timeout.TotalMilliseconds };
        await smtp.ConnectAsync(settings.Host, settings.Port, settings.Security, cancellationToken);
        if (!string.IsNullOrEmpty(settings.Username))
        {
            await smtp.AuthenticateAsync(settings.Username, settings.Password ?? string.Empty, cancellationToken);
        }

        await smtp.SendAsync(mime, cancellationToken);
        await smtp.DisconnectAsync(quit: true, cancellationToken);
    }
}
