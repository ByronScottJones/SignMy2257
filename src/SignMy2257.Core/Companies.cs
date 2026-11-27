namespace SignMy2257.Core;

public enum OrgRole
{
    Member = 0,
    Owner = 1,
}

/// <summary>The company and custodian fields a producer enters (REQ-ORG-2).</summary>
public sealed record CompanyDetails
{
    public string LegalName { get; init; } = string.Empty;
    public string ContactLegalName { get; init; } = string.Empty;
    public Address Address { get; init; } = new();
    public string CustodianName { get; init; } = string.Empty;
    public string CustodianTitle { get; init; } = string.Empty;
    public Address CustodianAddress { get; init; } = new();

    public CompanyDetails Normalized() => new()
    {
        LegalName = TextRules.Normalize(LegalName),
        ContactLegalName = TextRules.Normalize(ContactLegalName),
        Address = Address.Normalized(),
        CustodianName = TextRules.Normalize(CustodianName),
        CustodianTitle = TextRules.Normalize(CustodianTitle),
        CustodianAddress = CustodianAddress.Normalized(),
    };

    /// <summary>Validates normalized details and reports every error together.</summary>
    public IReadOnlyList<ValidationError> Validate()
    {
        var errors = new List<ValidationError>();
        TextRules.Check(errors, nameof(LegalName), "Company legal name", LegalName, 1, 200);
        TextRules.Check(errors, nameof(ContactLegalName), "Producer contact legal name", ContactLegalName, 1, 200);
        AddressRules.Check(errors, nameof(Address), "Company address", Address, allowPostOfficeBox: false);
        TextRules.Check(errors, nameof(CustodianName), "Custodian name", CustodianName, 1, 200);
        TextRules.Check(errors, nameof(CustodianTitle), "Custodian title", CustodianTitle, 1, 100);
        AddressRules.Check(errors, nameof(CustodianAddress), "Custodian address", CustodianAddress, allowPostOfficeBox: false);
        return errors;
    }
}

/// <summary>What a role may do. A null role means the user is not a member.</summary>
public static class CompanyAccess
{
    public static bool CanView(OrgRole? role) => role is OrgRole.Owner or OrgRole.Member;

    public static bool CanManage(OrgRole? role) => role is OrgRole.Owner;
}
