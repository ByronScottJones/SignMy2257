using System.Net;
using System.Net.Mail;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Notifications;

namespace SignMy2257.Infrastructure;

public enum SmtpSecurity
{
    StartTls,
    Tls,
}

public sealed class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;
    public string? Username { get; set; }
    public string? PasswordFile { get; set; }
    public string? From { get; set; }

    /// <summary>
    /// Whether the server's certificate is checked for revocation. A certificate with no revocation information is
    /// refused while this is on.
    /// </summary>
    public bool CheckCertificateRevocation { get; set; } = true;
}

/// <summary>The "SignMy2257" configuration section (ENGINEERING.md section 3).</summary>
public sealed class SignMyOptions
{
    public const string Section = "SignMy2257";

    public string DataPath { get; set; } = "/data";
    public string? MasterKeyFile { get; set; }
    public string? PublicBaseUrl { get; set; }
    public string? AdminEmail { get; set; }
    public string? TrustedProxies { get; set; }
    public SmtpOptions Smtp { get; set; } = new();
    public PushoverOptions Pushover { get; set; } = new();

    /// <summary>Days after its last update that a production is deleted.</summary>
    public int RetentionDays { get; set; } = Retention.DefaultDays;

    /// <summary>Days after submission that the separate image files are deleted; the PDF keeps them.</summary>
    public int OriginalImageDays { get; set; } = Retention.DefaultOriginalImageDays;

    /// <summary>False when no SMTP server is set, which validation allows only in development.</summary>
    public bool EmailDeliveryEnabled => !string.IsNullOrWhiteSpace(Smtp.Host);

    /// <summary>The trusted proxies as networks; a bare address becomes a single-host network.</summary>
    public IReadOnlyList<IPNetwork> ProxyNetworks() => SplitProxies().Select(ParseNetwork).OfType<IPNetwork>().ToList();

    /// <summary>Returns one message per invalid key. Values are never echoed.</summary>
    public IReadOnlyList<string> Validate(bool isDevelopment)
    {
        var errors = new List<string>();
        void Fail(string key, string reason) => errors.Add($"{Section}:{key} {reason}");

        if (string.IsNullOrWhiteSpace(DataPath))
        {
            Fail(nameof(DataPath), "is required.");
        }

        if (string.IsNullOrWhiteSpace(MasterKeyFile))
        {
            Fail(nameof(MasterKeyFile), "is required.");
        }

        if (OriginalImageDays is < 1 or > Retention.MaxDays)
        {
            Fail(nameof(OriginalImageDays), $"must be a number of days from 1 to {Retention.MaxDays}.");
        }

        if (!Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out var url)
            || !(url.Scheme == Uri.UriSchemeHttps || (isDevelopment && url.Scheme == Uri.UriSchemeHttp)))
        {
            Fail(nameof(PublicBaseUrl), "must be an absolute HTTPS URL.");
        }

        if (!string.IsNullOrWhiteSpace(AdminEmail) && !MailAddress.TryCreate(AdminEmail, out _))
        {
            Fail(nameof(AdminEmail), "must be an email address.");
        }

        if (SplitProxies().Any(p => ParseNetwork(p) is null))
        {
            Fail(nameof(TrustedProxies), "must list addresses or CIDR ranges separated by commas.");
        }

        if (RetentionDays is < Retention.MinDays or > Retention.MaxDays)
        {
            Fail(nameof(RetentionDays), $"must be {Retention.MinDays} to {Retention.MaxDays}.");
        }

        var hasHost = !string.IsNullOrWhiteSpace(Smtp.Host);
        if (!hasHost && !isDevelopment)
        {
            Fail("Smtp:Host", "is required.");
        }

        if (Smtp.Port is < 1 or > 65535)
        {
            Fail("Smtp:Port", "must be 1 to 65535.");
        }

        if (!Enum.IsDefined(Smtp.Security))
        {
            Fail("Smtp:Security", "must be StartTls or Tls.");
        }

        if ((hasHost || !isDevelopment) && !MailAddress.TryCreate(Smtp.From, out _))
        {
            Fail("Smtp:From", "must be an email address.");
        }

        if (!string.IsNullOrWhiteSpace(Smtp.Username) && !File.Exists(Smtp.PasswordFile))
        {
            Fail("Smtp:PasswordFile", "must name a readable file when a username is set.");
        }

        errors.AddRange(Pushover.Validate($"{Section}:{nameof(Pushover)}"));
        return errors;
    }

    private IEnumerable<string> SplitProxies() =>
        (TrustedProxies ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IPNetwork? ParseNetwork(string value)
    {
        if (value.Contains('/'))
        {
            return IPNetwork.TryParse(value, out var network) ? network : null;
        }

        return IPAddress.TryParse(value, out var address)
            ? new IPNetwork(address, address.GetAddressBytes().Length * 8)
            : null;
    }
}
