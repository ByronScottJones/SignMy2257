using System.Net;
using System.Text.RegularExpressions;
using ImageMagick;
using ImageMagick.Drawing;
using KillerPdf.Engine.Documents;
using KillerPdf.Engine.Objects;
using QRCoder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Images;
using SignMy2257.Infrastructure.Pdf;
using SignMy2257.Infrastructure.Persistence;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.IntegrationTests;

internal static class TestSignatures
{
    public static byte[] Draw(uint width = 1200, uint height = 400, double inkWidth = 600, double inkHeight = 120)
    {
        using var image = new MagickImage(MagickColors.White, width, height);
        if (inkWidth > 0)
        {
            new Drawables().FillColor(MagickColors.Black).Rectangle(50, 50, 50 + inkWidth - 1, 50 + inkHeight - 1).Draw(image);
        }

        image.Format = MagickFormat.Png;
        return image.ToByteArray();
    }

    public static string DataUrl(byte[] png) => "data:image/png;base64," + Convert.ToBase64String(png);
}

public sealed partial class SubmissionTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private sealed record Setup(Browser Owner, string Production, string Performers, string Link, Browser Performer);

    /// <summary>An invitation whose performer has uploaded a passport front and face photo.</summary>
    private async Task<Setup> PrepareAsync()
    {
        var owner = _app.NewBrowser();
        await owner.SignUpAsync(_app, "owner@example.com");
        var company = await owner.CreateCompanyAsync();
        var created = await owner.SubmitAsync($"/companies/{company}/productions/new", "production", new()
        {
            ["Input.Title"] = "Signed Title",
            ["Input.Identifier"] = "SIG-7",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Springfield Studio",
            ["Input.Urls"] = "https://example.com/" + new string('a', 300),
        });
        var production = created.Headers.Location!.OriginalString.Split('?')[0].Split('/')[^1];
        var performers = $"/productions/{production}/performers";
        var response = await owner.SubmitAsync(performers, "invite-performer", new() { ["Invite.Label"] = "Performer One" });
        var link = Regex.Match(await response.Content.ReadAsStringAsync(), "value=\"https://signmy.example.com(/invite/[^\"]+)\"")
            .Groups[1].Value;
        var performer = _app.NewBrowser();
        foreach (var kind in new[] { "IdFront", "Face" })
        {
            await performer.SubmitFilesAsync($"{link}/photos/{kind}", "upload", [], ("photo", TestImages.Jpeg(1200, 800)));
        }

        return new(owner, production, performers, link, performer);
    }

    private static Task<Dictionary<string, string>> FieldsAsync(Setup setup)
    {
        var fields = InvitationTests.PerformerFields();
        fields["Input.MiddleName"] = "Quinn";
        fields["Input.LastName"] = "Łukasz-Жанна";
        fields["Input.AcceptDataHandling"] = "true";
        fields["Input.Attest"] = "true";
        fields["Input.Signature"] = TestSignatures.DataUrl(TestSignatures.Draw());
        return Task.FromResult(fields);
    }

    private static Task<HttpResponseMessage> SubmitAsync(Setup setup, Dictionary<string, string> fields) =>
        Signing.SubmitAsync(setup.Performer, setup.Link, fields);

    private async Task<Setup> SubmittedAsync()
    {
        var setup = await PrepareAsync();
        (await SubmitAsync(setup, await FieldsAsync(setup))).StatusCode.Should().Be(HttpStatusCode.Found);
        return setup;
    }

    private async Task<T> DatabaseAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private string[] StoredFiles() =>
        Directory.GetFiles(Path.Combine(_app.Volume.DataPath, "files"), "*", SearchOption.AllDirectories);

    private static async Task<string> RecordPathAsync(Setup setup) =>
        Regex.Match(await (await setup.Owner.GetAsync(setup.Performers)).Content.ReadAsStringAsync(),
            "href=\"(productions/[^\"]+/submissions/[^\"]+)\"").Groups[1].Value.Insert(0, "/");

    private static (int Pages, string Text) Read(byte[] pdf)
    {
        var reader = new PdfPageContentReader(PdfDocument.Open(pdf));
        var text = string.Join("\n", Enumerable.Range(0, reader.PageCount).Select(i => reader.Read(i, default).Text));
        return (reader.PageCount, text);
    }

    [Fact]
    public async Task DetailsPage_CarriesWhatTheSignatureChecksNeed()
    {
        var setup = await PrepareAsync();

        var html = await (await setup.Performer.GetAsync($"{setup.Link}/details")).Content.ReadAsStringAsync();

        html.Should().Contain("data-readiness").And.Contain("data-blockers").And.Contain("data-goal=\"continue\"")
            .And.NotContain("data-signature").And.NotContain("AcceptDataHandling")
            .And.Contain($"data-production-date=\"{DateTime.UtcNow:yyyy-MM-dd}\"")
            .And.MatchRegex("data-countries=\"[A-Z ]*\\bUS\\b").And.Contain("data-photos=\"IdFront Face\"")
            .And.Contain($"data-photo-page=\"invite/{setup.Link.Split('/')[^1]}/photos\"")
            .And.Contain("readiness.js");
        (await setup.Performer.GetAsync("/readiness.js")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Submit_Valid_StoresEncryptedRecordAndEndsTheInvitation()
    {
        var setup = await SubmittedAsync();

        (await DatabaseAsync(db => db.Participations.Select(p => p.State).SingleAsync())).Should().Be(ParticipationState.Submitted);
        (await DatabaseAsync(db => db.Documents.Select(d => d.Kind).ToListAsync()))
            .Should().BeEquivalentTo([DocumentKind.IdFront, DocumentKind.Face, DocumentKind.Signature]);
        (await DatabaseAsync(db => db.StagedImages.CountAsync())).Should().Be(0);
        (await DatabaseAsync(db => db.Submissions.Select(s => s.SnapshotProtected).SingleAsync()))
            .Should().NotContain("X1234567").And.NotContain("Quinn");
        // Two photos, the signature, and the PDF, none of them readable.
        StoredFiles().Should().HaveCount(4).And.OnlyContain(
            path => !File.ReadAllText(path).Contains("%PDF") && File.ReadAllBytes(path)[0] != 0xff);
        (await (await setup.Performer.GetAsync($"{setup.Link}/details")).Content.ReadAsStringAsync())
            .Should().Contain("This invitation link is not valid");
        _app.Logs.Lines.Should().NotContain(line => line.Contains("X1234567") || line.Contains("1990-05-01"));
    }

    [Fact]
    public async Task Submit_Pdf_ContainsEveryFieldStatementAndImage()
    {
        var setup = await PrepareAsync();
        var response = await SubmitAsync(setup, await FieldsAsync(setup));
        var receipt = new Uri(new Uri("https://localhost/"), response.Headers.Location!).AbsolutePath;

        var download = await setup.Performer.GetAsync($"{receipt}/pdf");

        download.StatusCode.Should().Be(HttpStatusCode.OK);
        download.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        download.Content.Headers.ContentDisposition!.FileName.Should().MatchRegex(@"^[0-9a-f-]{36}_\d{8}T\d{9}Z\.pdf$");
        var bytes = await download.Content.ReadAsByteArrayAsync();
        var (pages, text) = Read(bytes);
        var flat = Regex.Replace(text, @"\s+", "");
        foreach (var expected in new[]
        {
            "18 U.S.C. § 2257 Performer Record", "Example Studios", "742 Distinctive Lane", "Custodian of records",
            "Signed Title", "SIG-7", "Springfield Studio", new string('a', 60), "Alex", "Quinn", "Łukasz-Жанна", "Stage",
            "1990-05-01", "1 Example Street", "Passport", "X1234567", "2035-01-01", "handle", "Data handling",
            "30 days after I submit", "365 days", "I am at least 18 years old", "Signed by Alex Quinn Łukasz-Жанна",
            "ID front", "Face with ID", "Generated 20", "Page 1 of " + pages, $"Page {pages} of {pages}",
        })
        {
            flat.Should().Contain(Regex.Replace(expected, @"\s+", ""));
        }

        text.Should().NotContain("ID back").And.NotContain("FBI");
        PdfDocument.Open(bytes).Should().NotBeNull();
        var stored = await DatabaseAsync(db => db.GeneratedPdfs.Select(p => p.Sha256).SingleAsync());
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).Should().Be(stored);
    }

    [Theory]
    [InlineData("Input.AcceptDataHandling", "false", "Accept the data handling statement")]
    [InlineData("Input.Attest", "false", "certify the attestation")]
    [InlineData("Input.Signature", "", "Draw your signature")]
    [InlineData("Input.Signature", "data:image/png;base64,not-base64", "Draw your signature")]
    [InlineData("Input.Reviewed", "stale", "changed since you opened it")]
    [InlineData("Input.LastName", "王", "cannot be printed")]
    [InlineData("Input.DateOfBirth", "2015-01-01", "at least 18")]
    public async Task Submit_Invalid_IsRefusedAndStoresNothingNew(string field, string value, string message)
    {
        var setup = await PrepareAsync();
        var fields = await FieldsAsync(setup);
        fields[field] = value;

        var response = await SubmitAsync(setup, fields);

        (await response.Content.ReadAsStringAsync()).Should().Contain(message);
        (await DatabaseAsync(db => db.Submissions.CountAsync())).Should().Be(0);
        StoredFiles().Should().HaveCount(2);
    }

    [Fact]
    public async Task Submit_PhotoChangedAfterReview_AsksToReviewAgain()
    {
        var setup = await EnteredAsync();
        var fields = await OpenedAsync(setup);
        await setup.Performer.SubmitFilesAsync($"{setup.Link}/photos/Face", "upload", [], ("photo", TestImages.Jpeg(1500, 900)));

        var response = await setup.Performer.SubmitAsync($"{setup.Link}/review", "sign", fields);

        (await response.Content.ReadAsStringAsync()).Should().Contain("changed since you opened it");
    }

    [Fact]
    public async Task Submit_ProductionChangedAfterReview_AsksToReviewAgain()
    {
        var setup = await EnteredAsync();
        var fields = await OpenedAsync(setup);
        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "production", new()
        {
            ["Input.Title"] = "Renamed Title",
            ["Input.OriginalDate"] = DateTime.UtcNow.ToString("yyyy-MM-dd"),
            ["Input.Location"] = "Elsewhere",
        });

        var html = await (await setup.Performer.SubmitAsync($"{setup.Link}/review", "sign", fields)).Content.ReadAsStringAsync();

        html.Should().Contain("changed since you opened it").And.Contain("Renamed Title");
    }

    private static readonly PerformerDetails TwiceDetails = new()
    {
        FirstName = "Alex",
        LastName = "Example",
        StageName = "Stage",
        NoOtherNames = true,
        DateOfBirth = new DateOnly(1990, 5, 1),
        Address = new Address { Line1 = "1 Street", City = "City", Country = "GB" },
        IdType = IdType.Passport,
        IdNumber = "X1",
        IdCountry = "GB",
        IdExpiry = new DateOnly(2035, 1, 1),
    };

    [Fact]
    public async Task Submit_Twice_OnlyTheFirstSucceeds()
    {
        var setup = await PrepareAsync();
        var token = setup.Link.Split('/')[^1];
        const string key = "a-browser-key";
        string reviewed;
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var uploads = scope.ServiceProvider.GetRequiredService<UploadService>();
            foreach (var kind in new[] { ImageKind.IdFront, ImageKind.Face })
            {
                await uploads.SaveAsync(token, key, kind, TestImages.Jpeg(1200, 800), CancellationToken.None);
            }

            await scope.ServiceProvider.GetRequiredService<DraftService>()
                .SaveAsync(token, key, TwiceDetails, CancellationToken.None);
            reviewed = (await scope.ServiceProvider.GetRequiredService<SubmissionService>()
                .ReviewAsync(token, key, CancellationToken.None))!.Version;
        }

        // Both copies of the form are loaded before either is sent.
        var request = new SubmissionRequest(true, true, TestSignatures.Draw(), reviewed);

        async Task<SignMy2257.Infrastructure.Companies.Outcome> RunAsync()
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<SubmissionService>();
            return (await service.SubmitAsync(token, key, request, CancellationToken.None)).Outcome;
        }

        var outcomes = await Task.WhenAll(Task.Run(RunAsync), Task.Run(RunAsync));

        outcomes.Count(o => o == SignMy2257.Infrastructure.Companies.Outcome.Ok).Should().Be(1);
        (await DatabaseAsync(db => db.Submissions.CountAsync())).Should().Be(1);
        StoredFiles().Should().HaveCount(4);
    }

    [Fact]
    public async Task Receipt_OtherBrowserOrExpired_CannotDownload()
    {
        var setup = await SubmittedAsync();
        var id = await DatabaseAsync(db => db.Submissions.Select(s => s.Id).SingleAsync());

        (await _app.NewBrowser().GetAsync($"/receipt/{id}/pdf")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _app.NewBrowser().GetAsync($"/receipt/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await setup.Performer.GetAsync($"/receipt/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var expired = _app.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("SignMy2257.Receipt").ToTimeLimitedDataProtector()
            .Protect(id.ToString("N"), DateTimeOffset.UtcNow.AddSeconds(-1));
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"signmy-receipt-{id:N}={expired}");
        (await client.GetAsync($"/receipt/{id}/pdf")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Record_Producer_SeesDetailsImagesAndPdf()
    {
        var setup = await SubmittedAsync();
        var path = await RecordPathAsync(setup);

        var html = await (await setup.Owner.GetAsync(path)).Content.ReadAsStringAsync();

        html.Should().Contain("Not yet reviewed").And.Contain("X1234567").And.Contain("documents/Signature");
        (await setup.Owner.GetAsync($"{path}/documents/IdFront")).Content.Headers.ContentType!.MediaType.Should().Be("image/jpeg");
        (await setup.Owner.GetAsync($"{path}/documents/Signature")).Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        (await setup.Owner.GetAsync($"{path}/documents/IdBack")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await setup.Owner.GetAsync($"{path}/pdf")).Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        (await DatabaseAsync(db => db.AuditEvents.Select(e => e.Action).ToListAsync()))
            .Should().Contain(["submission.created", "submission.viewed", "document.viewed", "pdf.downloaded"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/pdf")]
    [InlineData("/documents/IdFront")]
    public async Task Record_Outsider_IsRefused(string suffix)
    {
        var setup = await SubmittedAsync();
        var path = await RecordPathAsync(setup) + suffix;
        var outsider = _app.NewBrowser();
        await outsider.SignUpAsync(_app, "outsider@example.com");
        await outsider.CreateCompanyAsync("Other Company");

        (await outsider.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _app.NewBrowser().GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Found);
        (await setup.Performer.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    /// <summary>The dark modules drawn on the first page, as rows and columns counted from the top left one.</summary>
    private static HashSet<(int Row, int Column)> DrawnCode(byte[] pdf)
    {
        static double Number(PdfObject value) => value is PdfInteger whole ? whole.Value : (double)((PdfReal)value).Value;
        var shapes = new PdfPageContentReader(PdfDocument.Open(pdf)).ReadInstructions(0, default)
            .Where(i => i.Operator == "re")
            .Select(i => i.Operands.Select(Number).ToArray())
            .Select(o => (X: o[0], Y: o[1], Width: o[2], Height: o[3]))
            .ToList();
        var module = shapes[0].Height;
        double left = shapes.Min(s => s.X), top = shapes.Max(s => s.Y + s.Height);
        return shapes.SelectMany(s => Enumerable.Range(0, (int)Math.Round(s.Width / module)).Select(n =>
            ((int)Math.Round((top - s.Y - s.Height) / module), (int)Math.Round((s.X - left) / module) + n))).ToHashSet();
    }

    private static HashSet<(int Row, int Column)> ExpectedCode(string link)
    {
        using var data = new QRCodeGenerator().CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        // The library surrounds the code with four blank modules, which nothing is drawn for.
        return Enumerable.Range(0, rows.Count)
            .SelectMany(r => Enumerable.Range(0, rows.Count).Where(c => rows[r][c]).Select(c => (r - 4, c - 4)))
            .ToHashSet();
    }

    private async Task<(Setup Setup, Guid Id)> RecordAsync()
    {
        var setup = await SubmittedAsync();
        return (setup, await DatabaseAsync(db => db.Submissions.Select(s => s.Id).SingleAsync()));
    }

    [Fact]
    public async Task Pdf_QrCode_AndPrintedAddress_LinkToTheRecord()
    {
        var (setup, id) = await RecordAsync();
        var link = $"{TestApp.BaseUrl}/record/{id}";

        var pdf = await (await setup.Owner.GetAsync($"{await RecordPathAsync(setup)}/pdf")).Content.ReadAsByteArrayAsync();

        DrawnCode(pdf).Should().NotBeEmpty().And.BeEquivalentTo(ExpectedCode(link));
        Regex.Replace(Read(pdf).Text, @"\s+", "").Should().Contain(link);
    }

    [Fact]
    public async Task ScannedRecord_SignedOut_ShowsOnlyProductionDateAndPrimaryProducer()
    {
        var (_, id) = await RecordAsync();

        var response = await _app.NewBrowser().GetAsync($"/record/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync();
        var first = await _app.NewBrowser(accepted: false).GetAsync($"/record/{id}");
        first.Headers.Contains("Set-Cookie").Should().BeFalse();
        (await first.Content.ReadAsStringAsync()).Should().Contain("Signed Title").And.Contain("value=\"accept\"");
        html.Should().Contain("Signed Title").And.Contain(DateTime.UtcNow.ToString("yyyy-MM-dd"))
            .And.Contain("Example Studios").And.Contain("noindex")
            .And.Contain($"account/login?ReturnUrl=%2Frecord%2F{id}");
        foreach (var hidden in new[]
        {
            "Alex", "Quinn", "Stage", "1990-05-01", "Example Street", "X1234567", "SIG-7", "Springfield", "Distinctive",
            "Pat Example", "Sam Example", "/productions/", "<img src=\"productions",
        })
        {
            html.Should().NotContain(hidden);
        }
    }

    [Fact]
    public async Task ScannedRecord_AfterTheProductionChanges_StillShowsWhatWasSigned()
    {
        var (setup, id) = await RecordAsync();
        await setup.Owner.SubmitAsync($"/productions/{setup.Production}", "production", new()
        {
            ["Input.Title"] = "Renamed Title",
            ["Input.OriginalDate"] = "2020-01-01",
            ["Input.Location"] = "Elsewhere",
        });

        var html = await (await _app.NewBrowser().GetAsync($"/record/{id}")).Content.ReadAsStringAsync();

        html.Should().Contain("Signed Title").And.NotContain("Renamed Title").And.NotContain("2020-01-01");
    }

    [Fact]
    public async Task ScannedRecord_ProducerMember_IsSentToTheProduction()
    {
        var (setup, id) = await RecordAsync();

        var response = await setup.Owner.GetAsync($"/record/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.OriginalString.Should().EndWith($"productions/{setup.Production}");
    }

    [Fact]
    public async Task ScannedRecord_OtherAccount_SeesTheSummaryOnly()
    {
        var (_, id) = await RecordAsync();
        var outsider = _app.NewBrowser();
        await outsider.SignUpAsync(_app, "outsider@example.com");
        await outsider.CreateCompanyAsync("Other Company");

        var response = await outsider.GetAsync($"/record/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync())
            .Should().Contain("Signed Title").And.NotContain("sign in to open").And.NotContain("/productions/");
    }

    [Fact]
    public async Task ScannedRecord_UnknownOrDeleted_IsNotFound()
    {
        var (setup, id) = await RecordAsync();

        (await _app.NewBrowser().GetAsync($"/record/{Guid.NewGuid()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await DatabaseAsync(db => db.Productions.ExecuteDeleteAsync());
        (await _app.NewBrowser().GetAsync($"/record/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await setup.Owner.GetAsync($"/record/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private sealed record Placement(int Page, double X, double Y, double Width, double Height);

    /// <summary>Where each picture is drawn: the transformation set just before it.</summary>
    private static List<Placement> Pictures(byte[] pdf)
    {
        var reader = new PdfPageContentReader(PdfDocument.Open(pdf));
        var placements = new List<Placement>();
        for (var page = 0; page < reader.PageCount; page++)
        {
            double[] matrix = [];
            foreach (var instruction in reader.ReadInstructions(page, default))
            {
                if (instruction.Operator == "cm")
                {
                    matrix = instruction.Operands
                        .Select(v => v is PdfInteger whole ? whole.Value : (double)((PdfReal)v).Value).ToArray();
                }
                else if (instruction.Operator == "Do")
                {
                    placements.Add(new(page, matrix[4], matrix[5], matrix[0], matrix[3]));
                }
            }
        }

        return placements;
    }

    [Theory]
    [InlineData(false, 1600, 1000)]
    [InlineData(true, 1600, 1000)]
    [InlineData(true, 1000, 1600)]
    [InlineData(true, 2400, 700)]
    public async Task Pdf_Photos_ShareOnePageInQuarterPageBlocks(bool withBack, int width, int height)
    {
        var setup = await PrepareAsync();
        string[] kinds = withBack ? ["IdFront", "IdBack", "Face"] : ["IdFront", "Face"];
        foreach (var kind in kinds)
        {
            await setup.Performer.SubmitFilesAsync(
                $"{setup.Link}/photos/{kind}", "upload", [], ("photo", TestImages.Jpeg((uint)width, (uint)height)));
        }

        var fields = await FieldsAsync(setup);
        fields["Input.IdType"] = withBack ? "DriverLicense" : "Passport";
        (await SubmitAsync(setup, fields)).StatusCode.Should().Be(HttpStatusCode.Found);
        var pdf = await (await setup.Owner.GetAsync($"{await RecordPathAsync(setup)}/pdf")).Content.ReadAsByteArrayAsync();

        var (pages, _) = Read(pdf);
        // The first picture drawn is the signature.
        var photos = Pictures(pdf).Skip(1).ToList();
        photos.Should().HaveCount(kinds.Length).And.OnlyContain(p => p.Page == pages - 1);
        // A quarter of a Letter page inside its margins.
        photos.Should().OnlyContain(p => p.Width <= 248.01 && p.Height <= 320
            && p.X >= 53.99 && p.X + p.Width <= 558.01 && p.Y >= 53.99 && p.Y + p.Height <= 738.01);
        photos.Should().OnlyContain(p => Math.Abs((p.Width / p.Height) - ((double)width / height)) < 0.01);
        // As large as its block allows in at least one direction.
        photos.Should().OnlyContain(p => p.Width > 247.9 || p.Height > 290);
        foreach (var (first, second) in photos.SelectMany((a, i) => photos.Skip(i + 1).Select(b => (a, b))))
        {
            var apart = first.X + first.Width <= second.X || second.X + second.Width <= first.X
                || first.Y + first.Height <= second.Y || second.Y + second.Height <= first.Y;
            apart.Should().BeTrue();
        }

        // Two across, then the next row.
        photos[1].X.Should().BeGreaterThan(photos[0].X);
        (photos[1].Y + photos[1].Height).Should().BeApproximately(photos[0].Y + photos[0].Height, 0.01);
        var last = new PdfPageContentReader(PdfDocument.Open(pdf)).Read(pages - 1, default).Text;
        last.Should().Contain("ID front").And.Contain("Face with ID").And.Contain("Generated");
        last.Contains("ID back").Should().Be(withBack);
    }

    [Theory]
    [InlineData(29, 3)]
    [InlineData(31, 0)]
    public async Task Originals_AfterTheConfiguredDays_AreRemovedAndThePdfStays(int age, int remaining)
    {
        var setup = await SubmittedAsync();
        var path = await RecordPathAsync(setup);
        await DatabaseAsync(db => db.Submissions.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SignedUtc, DateTime.UtcNow.AddDays(-age))));

        await using (var scope = _app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SubmissionService>().RemoveOriginalsAsync(CancellationToken.None);
        }

        (await DatabaseAsync(db => db.Documents.CountAsync())).Should().Be(remaining);
        StoredFiles().Should().HaveCount(remaining + 1);
        (await setup.Owner.GetAsync($"{path}/pdf")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await setup.Owner.GetAsync(path)).Content.ReadAsStringAsync())
            .Contains("have been removed").Should().Be(remaining == 0);
    }

    [Theory]
    [InlineData(1200u, 400u, 100, 20, true)]
    [InlineData(600u, 200u, 300, 50, true)]
    [InlineData(2400u, 800u, 300, 50, true)]
    [InlineData(1200u, 400u, 99, 50, false)]
    [InlineData(1200u, 400u, 300, 19, false)]
    [InlineData(1200u, 400u, 0, 0, false)]
    [InlineData(599u, 200u, 300, 50, false)]
    [InlineData(2401u, 400u, 300, 50, false)]
    [InlineData(1200u, 801u, 300, 50, false)]
    public void Signature_Size_AndInk_AreChecked(uint width, uint height, int inkWidth, int inkHeight, bool accepted) =>
        (SignatureProcessor.Process(TestSignatures.Draw(width, height, inkWidth, inkHeight)).Signature is not null)
            .Should().Be(accepted);

    [Fact]
    public void Signature_NotAPng_IsRefused()
    {
        SignatureProcessor.Process(TestImages.Jpeg(1200, 400)).Signature.Should().BeNull();
        SignatureProcessor.Process(new byte[SignatureProcessor.MaxBytes + 1]).Signature.Should().BeNull();
    }

    [Theory]
    [InlineData("Zoë Łukasz Ωμέγα Жанна § O'Neil-Smith", true)]
    [InlineData("王小明", false)]
    [InlineData("שלום", false)]
    [InlineData("مرحبا", false)]
    [InlineData("Smile 😀", false)]
    public void Fonts_OnlyPrintableTextIsAccepted(string text, bool printable) =>
        PdfFonts.CanPrint(text).Should().Be(printable);
}
