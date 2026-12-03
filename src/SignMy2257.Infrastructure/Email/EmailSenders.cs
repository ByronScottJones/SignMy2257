using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using SignMy2257.Infrastructure.Storage;

namespace SignMy2257.Infrastructure.Email;

/// <param name="Item">What a combined daily email holds for this message, if it can be combined.</param>
public sealed record EmailMessage(string To, string Subject, string Body, string? Item = null);

/// <summary>The provider seam: replace this to send through something other than SMTP.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Sends through the configured SMTP server. TLS is always required.</summary>
public sealed class SmtpEmailSender(IOptions<SignMyOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var smtp = options.Value.Smtp;
        var host = smtp.Host ?? throw new InvalidOperationException("SMTP is not configured.");
        var from = smtp.From ?? throw new InvalidOperationException("SMTP is not configured.");
        using var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(from));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new TextPart("plain") { Text = message.Body };

        using var client = new SmtpClient { Timeout = 30_000, CheckCertificateRevocation = smtp.CheckCertificateRevocation };
        var security = smtp.Security == SmtpSecurity.Tls ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(host, smtp.Port, security, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(smtp.Username) && smtp.PasswordFile is not null)
        {
            var password = (await File.ReadAllTextAsync(smtp.PasswordFile, cancellationToken).ConfigureAwait(false)).TrimEnd('\r', '\n');
            await client.AuthenticateAsync(smtp.Username, password, cancellationToken).ConfigureAwait(false);
        }

        await client.SendAsync(mime, cancellationToken).ConfigureAwait(false);
        await client.DisconnectAsync(quit: true, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Development only, when no SMTP host is set: writes each message to the data directory.</summary>
public sealed class FileEmailSender(DataDirectory data) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(data.Root, "dev-mail");
        DataDirectory.CreatePrivate(directory);
        var text = $"To: {message.To}\nSubject: {message.Subject}\n\n{message.Body}\n";
        await File.WriteAllTextAsync(Path.Combine(directory, $"{Guid.NewGuid():D}.txt"), text, cancellationToken).ConfigureAwait(false);
    }
}
