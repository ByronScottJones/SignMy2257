using System.Net;
using System.Text.RegularExpressions;

namespace SignMy2257.IntegrationTests.Documents;

/// <summary>
/// Caddy and Docker do not run in the tests, so these check the deployment files for the lines that make the
/// visitor's address reach the application (REQ-SEC-7), and that the ranges file is well formed.
/// </summary>
public class DeploymentFileTests
{
    private const string RangesPath = "/etc/caddy/cloudflare-ips.caddy";

    private static readonly string Caddyfile = Repository.Read("Caddyfile");

    [Fact]
    public void Caddyfile_TrustsCloudflareOnly_AndSendsTheVisitorAsTheOnlyForwardedAddress()
    {
        Caddyfile.Should().Contain($"import {RangesPath}");
        Caddyfile.Should().MatchRegex(@"(?m)^\s*client_ip_headers CF-Connecting-IP\s*$");
        Caddyfile.Should().MatchRegex(@"(?m)^\s*header_up X-Forwarded-For \{client_ip\}\s*$");
        // Trusting every sender would let a visitor choose their own address.
        Caddyfile.Should().NotContain("trusted_proxies static private_ranges").And.NotContain("0.0.0.0/0");
    }

    [Fact]
    public void Caddyfile_ChecksTheApplicationOftenEnoughToTakeTrafficSoonAfterARestart()
    {
        Caddyfile.Should().MatchRegex(@"(?m)^\s*health_uri /health/ready\s*$");
        var interval = Regex.Match(Caddyfile, @"(?m)^\s*health_interval (\d+)s\s*$");
        interval.Success.Should().BeTrue("Caddy's default of 30 seconds left a restarted application unreachable for that long");
        int.Parse(interval.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture).Should().BeInRange(1, 5);
    }

    [Fact]
    public void Compose_MountsTheRangesWhereTheCaddyfileImportsThem()
    {
        Repository.Read("compose.yaml").Should().Contain($"./cloudflare-ips.caddy:{RangesPath}:ro");
    }

    [Fact]
    public void Compose_TrustsOnlyTheNetworkThatCaddyUsesForTheApplication()
    {
        var compose = Repository.Read("compose.yaml");

        var trusted = Regex.Match(compose, @"SignMy2257__TrustedProxies: (\S+)").Groups[1].Value;
        var network = Regex.Match(compose, @"subnet: (\S+)").Groups[1].Value;

        trusted.Should().Be(network);
    }

    [Fact]
    public void RangesFile_IsOneLineOfValidAddressRanges_FromBothFamilies()
    {
        var lines = Repository.Read("cloudflare-ips.caddy").Split('\n')
            .Where(line => line.Length > 0 && !line.StartsWith('#')).ToList();

        lines.Should().ContainSingle().Which.Should().StartWith("trusted_proxies static ");
        var ranges = lines[0]["trusted_proxies static ".Length..].Split(' ');
        ranges.Should().HaveCountGreaterThan(10).And.OnlyHaveUniqueItems();
        foreach (var range in ranges)
        {
            IPNetwork.TryParse(range, out var network).Should().BeTrue($"{range} should be an address range");
            network.PrefixLength.Should().BeGreaterThan(0, "a range covering every address would trust everyone");
        }

        ranges.Should().Contain(range => range.Contains('.')).And.Contain(range => range.Contains(':'));
    }

    [Fact]
    public void RefreshScript_ExistsAndIsNamedWhereTheRangesFileSaysToFindIt()
    {
        File.Exists(Path.Combine(Repository.Root, "tools", "cloudflare-ranges.sh")).Should().BeTrue();
        Repository.Read("cloudflare-ips.caddy").Should().Contain("tools/cloudflare-ranges.sh");
        Repository.Read("ENGINEERING.md").Should().Contain("tools/cloudflare-ranges.sh");
    }
}
