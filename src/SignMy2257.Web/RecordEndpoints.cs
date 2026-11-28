using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using SignMy2257.Core;
using SignMy2257.Infrastructure.Companies;
using SignMy2257.Infrastructure.Productions;

namespace SignMy2257.Web;

/// <summary>Lets the performer who just submitted download the PDF for a short while (REQ-PERF-9).</summary>
public sealed class Receipts(IDataProtectionProvider protection)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private readonly ITimeLimitedDataProtector _protector =
        protection.CreateProtector("SignMy2257.Receipt").ToTimeLimitedDataProtector();

    private static string Name(Guid submissionId) => $"signmy-receipt-{submissionId:N}";

    // A cookie without an expiry date ends with the browser session; the value carries its own limit.
    public void Issue(HttpContext http, Guid submissionId) =>
        http.Response.Cookies.Append(Name(submissionId), _protector.Protect(submissionId.ToString("N"), Lifetime),
            new CookieOptions { Path = "/receipt", IsEssential = true, HttpOnly = true, SameSite = SameSiteMode.Strict });

    public bool Holds(HttpContext http, Guid submissionId)
    {
        if (http.Request.Cookies[Name(submissionId)] is not { } value)
        {
            return false;
        }

        try
        {
            return _protector.Unprotect(value) == submissionId.ToString("N");
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }
}

public static class RecordEndpoints
{
    public static void MapRecords(this WebApplication app)
    {
        app.MapGet("/receipt/{submissionId:guid}/pdf",
            async (Guid submissionId, HttpContext http, Receipts receipts, SubmissionService submissions) =>
                receipts.Holds(http, submissionId)
                    ? File(await submissions.ReadReceiptPdfAsync(submissionId, http.RequestAborted))
                    : Results.NotFound());

        app.MapGet("/productions/{productionId:guid}/records.zip",
            async (Guid productionId, HttpContext http, RecordExportService exports) =>
            {
                if (await exports.PrepareAsync(UserId(http), productionId, http.RequestAborted) is not { } export)
                {
                    return Results.NotFound();
                }

                http.Response.Headers.CacheControl = "no-store";
                return Results.Stream(
                    body => exports.WriteAsync(export, body, http.RequestAborted), "application/zip", export.FileName);
            }).RequireAuthorization();

        app.MapGet("/companies/{companyId:guid}/closure.zip",
            async (Guid companyId, HttpContext http, ClosureService closures) =>
            {
                if (await closures.PrepareDownloadAsync(UserId(http), companyId, http.RequestAborted) is not { } download)
                {
                    return Results.NotFound();
                }

                http.Response.Headers.CacheControl = "no-store";
                return Results.Stream(
                    body => closures.WriteDownloadAsync(download, body, http.RequestAborted),
                    "application/zip", download.FileName);
            }).RequireAuthorization();

        var records = app.MapGroup("/productions/{productionId:guid}/submissions/{participationId:guid}")
            .RequireAuthorization();
        records.MapGet("/pdf",
            async (Guid productionId, Guid participationId, int? version, HttpContext http, SubmissionService submissions) =>
                File(await submissions.ReadPdfAsync(
                    UserId(http), productionId, participationId, version, http.RequestAborted)));
        records.MapGet("/documents/{kind}",
            async (Guid productionId, Guid participationId, string kind, int? version, HttpContext http,
                SubmissionService submissions) =>
                Enum.TryParse<DocumentKind>(kind, out var parsed) && Enum.IsDefined(parsed)
                    ? File(await submissions.ReadImageAsync(
                        UserId(http), productionId, participationId, version, parsed, http.RequestAborted))
                    : Results.NotFound());
    }

    private static Guid UserId(HttpContext http) =>
        Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static IResult File(RecordFile? file) =>
        file is null ? Results.NotFound() : Results.File(file.Content, file.ContentType, file.FileName);
}
