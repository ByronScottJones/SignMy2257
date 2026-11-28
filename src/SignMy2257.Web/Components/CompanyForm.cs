using SignMy2257.Core;

namespace SignMy2257.Web.Components;

/// <summary>The mutable shapes that form posts bind to; empty fields arrive as null.</summary>
public static class CompanyForm
{
    public sealed class AddressInput
    {
        public string? Line1 { get; set; }
        public string? Line2 { get; set; }
        public string? City { get; set; }
        public string? Region { get; set; }
        public string? PostalCode { get; set; }
        public string? Country { get; set; }

        public Address ToAddress() => new()
        {
            Line1 = Line1 ?? "",
            Line2 = Line2 ?? "",
            City = City ?? "",
            Region = Region ?? "",
            PostalCode = PostalCode ?? "",
            Country = Country ?? "",
        };

        public static AddressInput From(Address a) => new()
        {
            Line1 = a.Line1,
            Line2 = a.Line2,
            City = a.City,
            Region = a.Region,
            PostalCode = a.PostalCode,
            Country = a.Country,
        };
    }

    public sealed class Input
    {
        public string? LegalName { get; set; }
        public string? ContactLegalName { get; set; }
        public string? CustodianName { get; set; }
        public string? CustodianTitle { get; set; }
        public AddressInput Address { get; set; } = new();
        public AddressInput CustodianAddress { get; set; } = new();

        public CompanyDetails ToDetails() => new()
        {
            LegalName = LegalName ?? "",
            ContactLegalName = ContactLegalName ?? "",
            CustodianName = CustodianName ?? "",
            CustodianTitle = CustodianTitle ?? "",
            Address = Address.ToAddress(),
            CustodianAddress = CustodianAddress.ToAddress(),
        };

        public static Input From(CompanyDetails d) => new()
        {
            LegalName = d.LegalName,
            ContactLegalName = d.ContactLegalName,
            CustodianName = d.CustodianName,
            CustodianTitle = d.CustodianTitle,
            Address = AddressInput.From(d.Address),
            CustodianAddress = AddressInput.From(d.CustodianAddress),
        };
    }
}
