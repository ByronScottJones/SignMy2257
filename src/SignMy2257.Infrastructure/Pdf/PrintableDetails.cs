using SignMy2257.Core;

namespace SignMy2257.Infrastructure.Pdf;

/// <summary>Printability checks for the values each form puts on a record, named after the form's fields.</summary>
public static class PrintableDetails
{
    public static void Check(ICollection<ValidationError> errors, CompanyDetails company)
    {
        PdfFonts.Check(errors, nameof(company.LegalName), "Company legal name", company.LegalName);
        PdfFonts.Check(errors, nameof(company.ContactLegalName), "Producer contact name", company.ContactLegalName);
        PdfFonts.Check(errors, nameof(company.CustodianName), "Custodian name", company.CustodianName);
        PdfFonts.Check(errors, nameof(company.CustodianTitle), "Custodian title", company.CustodianTitle);
        Check(errors, nameof(company.Address), "Company address", company.Address);
        Check(errors, nameof(company.CustodianAddress), "Custodian address", company.CustodianAddress);
    }

    public static void Check(ICollection<ValidationError> errors, ProductionDetails production)
    {
        PdfFonts.Check(errors, nameof(production.Title), "Production title", production.Title);
        PdfFonts.Check(errors, nameof(production.Identifier), "Production identifier", production.Identifier);
        PdfFonts.Check(errors, nameof(production.Location), "Production location", production.Location);
        PdfFonts.Check(errors, nameof(production.Urls), "A production URL", production.Urls);
    }

    public static void Check(ICollection<ValidationError> errors, PerformerDetails performer)
    {
        PdfFonts.Check(errors, nameof(performer.FirstName), "First name", performer.FirstName);
        PdfFonts.Check(errors, nameof(performer.MiddleName), "Middle name", performer.MiddleName);
        PdfFonts.Check(errors, nameof(performer.LastName), "Last name", performer.LastName);
        PdfFonts.Check(errors, nameof(performer.StageName), "Stage name", performer.StageName);
        PdfFonts.Check(errors, nameof(performer.OtherNames), "An other name", performer.OtherNames);
        Check(errors, nameof(performer.Address), "Address", performer.Address);
        PdfFonts.Check(errors, nameof(performer.IdNumber), "ID number", performer.IdNumber);
        PdfFonts.Check(errors, nameof(performer.SocialAccounts), "A social media entry",
            performer.SocialAccounts.SelectMany(s => new[] { s.Platform, s.Account, s.Url }));
    }

    private static void Check(ICollection<ValidationError> errors, string field, string label, Address a) =>
        PdfFonts.Check(errors, $"{field}.Line1", label, a.Line1, a.Line2, a.City, a.Region, a.PostalCode);
}
