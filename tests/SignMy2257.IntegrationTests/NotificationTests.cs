using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SignMy2257.Infrastructure;
using SignMy2257.Infrastructure.Notifications;

namespace SignMy2257.IntegrationTests;

public sealed class NotificationTests
{
    private const string Token = "app-token-0123456789abcdef";
    private const string GroupKey = "group-key-0123456789abcdef";

    private static readonly DateTimeOffset Noon = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private static HttpClient ClientFrom(TestApp app, string address)
    {
        app.From = IPAddress.Parse(address);
        return app.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
    }

    private static Dictionary<string, string?> Thresholds(string hits = "3", string minutes = "10") => new()
    {
        ["SignMy2257:Pushover:HoneypotHits"] = hits,
        ["SignMy2257:Pushover:HoneypotWindowMinutes"] = minutes,
    };

    // ---- honeypot hits ----

    [Fact]
    public async Task HoneypotHits_BelowTheThreshold_RaiseNoNotice()
    {
        using var app = new TestApp(settings: Thresholds());
        var client = ClientFrom(app, "203.0.113.5");

        await client.GetAsync("/wp-login.php");
        await client.GetAsync("/.env");

        app.Notices.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task HoneypotHits_AtTheThreshold_RaiseOneNoticeNamingNoAddress()
    {
        using var app = new TestApp(settings: Thresholds());
        var client = ClientFrom(app, "203.0.113.5");

        for (var i = 0; i < 6; i++)
        {
            await client.GetAsync("/wp-login.php");
        }

        var notice = app.Notices.Sent.Should().ContainSingle().Subject;
        notice.Message.Should().Contain("3 hits").And.Contain("10 minutes").And.NotContain("203.0.113.5");
    }

    [Fact]
    public async Task HoneypotHits_FromDifferentAddresses_AreCountedSeparately()
    {
        using var app = new TestApp(settings: Thresholds());
        for (var i = 0; i < 6; i++)
        {
            await ClientFrom(app, $"203.0.113.{i}").GetAsync("/wp-login.php");
        }

        app.Notices.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task HoneypotHits_InALaterWindow_RaiseAnotherNotice()
    {
        using var app = new TestApp(settings: Thresholds());
        app.Clock.Now = Noon;
        var client = ClientFrom(app, "203.0.113.5");
        for (var i = 0; i < 3; i++)
        {
            await client.GetAsync("/.env");
        }

        app.Clock.Now = Noon.AddMinutes(11);
        for (var i = 0; i < 3; i++)
        {
            await client.GetAsync("/.env");
        }

        app.Notices.Sent.Should().HaveCount(2);
    }

    [Fact]
    public async Task OrdinaryRequests_RaiseNoHoneypotNotice()
    {
        using var app = new TestApp(settings: Thresholds("1"));

        await app.CreateClient().GetAsync("/account/login");

        app.Notices.Sent.Should().BeEmpty();
    }

    [Fact]
    public void Counter_StopsCountingNewAddressesWhenFull_AndForgetsOldOnes()
    {
        var clock = new TestClock { Now = Noon };
        var counter = new HoneypotCounter(Options.Create(new SignMyOptions { Pushover = { HoneypotHits = 2 } }), clock);

        counter.Hit("a").Should().BeFalse();
        counter.Hit("a").Should().BeTrue();
        counter.Hit("a").Should().BeFalse("one notice for each window");
        clock.Now = Noon.AddMinutes(10);
        counter.Hit("a").Should().BeFalse("the new window has one hit");
        counter.Hit("a").Should().BeTrue();
    }

    // ---- account events ----

    [Fact]
    public async Task Registration_NotifiesWithoutTheAddress()
    {
        using var app = new TestApp();
        var browser = app.NewBrowser();

        await browser.RegisterAsync(app, "owner@example.com");

        var notice = app.Notices.Sent.Should().ContainSingle().Subject;
        notice.Message.Should().Be("A producer account was registered.");
    }

    [Fact]
    public async Task CompanyCreation_NotifiesWithoutTheName()
    {
        using var app = new TestApp();
        var owner = app.NewBrowser();
        await owner.SignUpAsync(app, "owner@example.com");
        app.Notices.Sent.Clear();

        await owner.CreateCompanyAsync();

        var notice = app.Notices.Sent.Should().ContainSingle().Subject;
        notice.Message.Should().Be("A producer company was created.");
        notice.Message.Should().NotContain("Example Studios");
    }

    [Fact]
    public async Task RejectedChange_RaisesNoNotice()
    {
        using var app = new TestApp();
        var owner = app.NewBrowser();
        await owner.SignUpAsync(app, "owner@example.com");
        app.Notices.Sent.Clear();

        await owner.SubmitAsync("/companies/new", "company", new() { ["Input.LegalName"] = string.Empty });

        app.Notices.Sent.Should().BeEmpty();
    }

    // ---- sending ----

    private sealed class Recorder(params HttpStatusCode[] answers) : HttpMessageHandler
    {
        private int _next;

        public List<Dictionary<string, string>> Forms { get; } = [];
        public List<Uri?> Uris { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uris.Add(request.RequestUri);
            var body = await (request.Content ?? new StringContent(string.Empty)).ReadAsStringAsync(cancellationToken);
            Forms.Add(body.Split('&').Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace('+', ' '))));
            var status = answers.Length == 0 ? HttpStatusCode.OK : answers[Math.Min(_next++, answers.Length - 1)];
            return new HttpResponseMessage(status);
        }
    }

    private sealed class Sending : IDisposable
    {
        private readonly TestVolume _volume = new();

        public Sending(Recorder handler, int dailyLimit = 200, bool configured = true)
        {
            Handler = handler;
            var options = new SignMyOptions();
            if (configured)
            {
                File.WriteAllText(Path.Combine(_volume.Root, "token"), Token + "\n");
                File.WriteAllText(Path.Combine(_volume.Root, "key"), GroupKey + "\n");
                options.Pushover.TokenFile = Path.Combine(_volume.Root, "token");
                options.Pushover.GroupKeyFile = Path.Combine(_volume.Root, "key");
            }

            options.Pushover.DailyLimit = dailyLimit;
            Clock.Now = Noon;
            Sender = new PushoverSender(new HttpClient(handler), Options.Create(options), Clock, NullLogger<PushoverSender>.Instance)
            {
                Delay = (_, _) =>
                {
                    Waits++;
                    return Task.CompletedTask;
                },
            };
        }

        public Recorder Handler { get; }
        public PushoverSender Sender { get; }
        public TestClock Clock { get; } = new();
        public int Waits { get; private set; }

        public Task<bool> SendAsync(string message = "hello") => Sender.SendAsync(new("Title", message), default);

        public void Dispose() => _volume.Dispose();
    }

    [Fact]
    public async Task Send_PostsTheTokenGroupKeyTitleAndMessageToPushover()
    {
        using var run = new Sending(new Recorder());

        (await run.SendAsync("Something happened.")).Should().BeTrue();

        run.Handler.Uris.Should().Equal(new Uri(PushoverSender.Endpoint));
        run.Handler.Forms.Should().ContainSingle().Which.Should().Equal(new Dictionary<string, string>
        {
            ["token"] = Token,
            ["user"] = GroupKey,
            ["title"] = "Title",
            ["message"] = "Something happened.",
        });
    }

    [Fact]
    public async Task Send_LongText_IsCutToPushoversLimits()
    {
        using var run = new Sending(new Recorder());

        await run.Sender.SendAsync(new(new string('t', 400), new string('m', 3000)), default);

        var form = run.Handler.Forms.Single();
        form["message"].Should().HaveLength(PushoverSender.MaxMessage);
        form["title"].Should().HaveLength(PushoverSender.MaxTitle);
    }

    [Fact]
    public async Task Send_WhenTheQuotaIsFullOrTheServerFails_RetriesThenSucceeds()
    {
        using var run = new Sending(new Recorder(HttpStatusCode.TooManyRequests, HttpStatusCode.BadGateway, HttpStatusCode.OK));

        (await run.SendAsync()).Should().BeTrue();

        run.Handler.Forms.Should().HaveCount(3);
        run.Waits.Should().Be(2);
    }

    [Fact]
    public async Task Send_WhenItKeepsFailing_GivesUpAfterThreeAttempts()
    {
        using var run = new Sending(new Recorder(HttpStatusCode.TooManyRequests));

        (await run.SendAsync()).Should().BeFalse();

        run.Handler.Forms.Should().HaveCount(3);
    }

    [Fact]
    public async Task Send_WhenPushoverRefusesTheRequest_DoesNotRetry()
    {
        using var run = new Sending(new Recorder(HttpStatusCode.BadRequest));

        (await run.SendAsync()).Should().BeFalse();

        run.Handler.Forms.Should().ContainSingle();
    }

    [Fact]
    public async Task Send_OverTheDailyLimit_DropsTheRestUntilTheNextDay()
    {
        using var run = new Sending(new Recorder(), dailyLimit: 2);

        (await run.SendAsync()).Should().BeTrue();
        (await run.SendAsync()).Should().BeTrue();
        (await run.SendAsync()).Should().BeFalse();
        run.Clock.Now = Noon.AddDays(1);
        (await run.SendAsync()).Should().BeTrue();

        run.Handler.Forms.Should().HaveCount(3);
    }

    [Fact]
    public async Task Send_WhenNotSetUp_SendsNothing()
    {
        using var run = new Sending(new Recorder(), configured: false);

        (await run.SendAsync()).Should().BeFalse();

        run.Handler.Forms.Should().BeEmpty();
    }

    [Fact]
    public async Task Queue_KeepsNoticesOnlyWhenSetUp()
    {
        using var run = new Sending(new Recorder());
        var on = new NotificationQueue(Options.Create(new SignMyOptions { Pushover = { TokenFile = "t", GroupKeyFile = "k" } }));
        var off = new NotificationQueue(Options.Create(new SignMyOptions()));

        on.Notify("a", "b");
        off.Notify("a", "b");

        on.Reader.TryRead(out var notice).Should().BeTrue();
        notice.Should().Be(new AdminNotice("a", "b"));
        off.Reader.TryRead(out _).Should().BeFalse();
    }

    // ---- settings ----

    [Fact]
    public void Settings_WithOnlyOneSecretFile_AreInvalid()
    {
        var options = new SignMyOptions { Pushover = { TokenFile = "/nonexistent/token" } };

        var errors = options.Pushover.Validate("SignMy2257:Pushover").ToList();

        errors.Should().Contain(e => e.Contains("must be set together"))
            .And.Contain(e => e.Contains("TokenFile must name a readable file"));
        errors.Should().NotContain(e => e.Contains("/nonexistent"));
    }

    [Theory]
    [InlineData(0, 10, 200)]
    [InlineData(10, 0, 200)]
    [InlineData(10, 10, 0)]
    [InlineData(10, 1441, 200)]
    public void Settings_OutOfRange_AreInvalid(int hits, int minutes, int daily)
    {
        var options = new PushoverOptions { HoneypotHits = hits, HoneypotWindowMinutes = minutes, DailyLimit = daily };

        options.Validate("P").Should().NotBeEmpty();
    }

    [Fact]
    public void Settings_Defaults_AreTenHitsInTenMinutes_AndValid()
    {
        var options = new PushoverOptions();

        options.HoneypotHits.Should().Be(10);
        options.HoneypotWindowMinutes.Should().Be(10);
        options.Validate("P").Should().BeEmpty();
        options.Enabled.Should().BeFalse();
    }
}
