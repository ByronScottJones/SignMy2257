namespace SignMy2257.Core;

public enum IdType
{
    Passport = 1,
    DriverLicense = 2,
    NationalId = 3,
}

public enum ParticipationState
{
    Invited = 0,
    Submitted = 1,
    Rejected = 2,
    Revoked = 3,
}

public sealed record SocialAccount(string Platform, string Account, string Url);

/// <summary>The fields a performer enters (ENGINEERING.md section 4).</summary>
public sealed record PerformerDetails
{
    public const int MaxOtherNames = 50;
    public const int MaxSocialAccounts = 20;
    public const int AdultAge = 18;
    private static readonly DateOnly EarliestBirth = new(1900, 1, 1);

    public string FirstName { get; init; } = string.Empty;
    public bool NoFirstName { get; init; }
    public string MiddleName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
    public string StageName { get; init; } = string.Empty;
    public IReadOnlyList<string> OtherNames { get; init; } = [];

    /// <summary>The performer states that no other name was ever used.</summary>
    public bool NoOtherNames { get; init; }

    public DateOnly? DateOfBirth { get; init; }
    public Address Address { get; init; } = new();
    public IdType? IdType { get; init; }
    public string IdNumber { get; init; } = string.Empty;
    public string IdCountry { get; init; } = string.Empty;
    public DateOnly? IdExpiry { get; init; }
    public IReadOnlyList<SocialAccount> SocialAccounts { get; init; } = [];

    public PerformerDetails Normalized() => this with
    {
        FirstName = TextRules.Normalize(FirstName),
        MiddleName = TextRules.Normalize(MiddleName),
        LastName = TextRules.Normalize(LastName),
        StageName = TextRules.Normalize(StageName),
        OtherNames = OtherNames.Select(TextRules.Normalize).Where(n => n.Length > 0).ToList(),
        Address = Address.Normalized(),
        IdNumber = TextRules.Normalize(IdNumber),
        IdCountry = TextRules.Normalize(IdCountry).ToUpperInvariant(),
        SocialAccounts = SocialAccounts
            .Select(s => new SocialAccount(
                TextRules.Normalize(s.Platform), TextRules.Normalize(s.Account), TextRules.Normalize(s.Url)))
            .ToList(),
    };

    /// <summary>
    /// These details with a profile's stage names and social accounts filled in, for the performer to check.
    /// The first stage name is used if there is none; the others join the other names, so none is left out.
    /// Profile social accounts, when there are any, replace those here.
    /// </summary>
    public PerformerDetails WithProfile(
        IReadOnlyList<string> stageNames, IReadOnlyList<SocialAccount> socialAccounts)
    {
        var stageName = StageName.Length > 0 || stageNames.Count == 0 ? StageName : stageNames[0];
        var added = stageNames
            .Where(name => !OtherNames.Append(stageName).Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();
        return this with
        {
            StageName = stageName,
            OtherNames = [.. OtherNames, .. added],
            NoOtherNames = NoOtherNames && added.Count == 0,
            SocialAccounts = socialAccounts.Count > 0 ? socialAccounts : SocialAccounts,
        };
    }

    /// <summary>Validates normalized details against the production date and today, reporting every error.</summary>
    public IReadOnlyList<ValidationError> Validate(DateOnly productionDate, DateOnly today)
    {
        var errors = new List<ValidationError>();
        if (NoFirstName && FirstName.Length > 0)
        {
            errors.Add(new(nameof(FirstName), "Leave the first name empty, or clear \"I have no first name\"."));
        }
        else
        {
            TextRules.Check(errors, nameof(FirstName), "First name", FirstName, NoFirstName ? 0 : 1, 100);
        }

        TextRules.Check(errors, nameof(MiddleName), "Middle name", MiddleName, 0, 100);
        TextRules.Check(errors, nameof(LastName), "Last name", LastName, 1, 100);
        TextRules.Check(errors, nameof(StageName), "Stage name", StageName, 1, 100);
        CheckOtherNames(errors);
        CheckBirth(errors, productionDate, today);
        AddressRules.Check(errors, nameof(Address), "Address", Address, allowPostOfficeBox: true);
        CheckIdentity(errors, productionDate);
        CheckSocialAccounts(errors);
        return errors;
    }

    /// <summary>The day a person reaches an age; 29 February counts from 1 March in a common year.</summary>
    public static DateOnly Birthday(DateOnly born, int age)
    {
        var year = born.Year + age;
        return born is { Month: 2, Day: 29 } && !DateTime.IsLeapYear(year)
            ? new DateOnly(year, 3, 1)
            : new DateOnly(year, born.Month, born.Day);
    }

    private void CheckOtherNames(List<ValidationError> errors)
    {
        if (OtherNames.Count == 0)
        {
            if (!NoOtherNames)
            {
                errors.Add(new(nameof(OtherNames), "List every other name you have used, or confirm that there is none."));
            }
        }
        else if (NoOtherNames)
        {
            errors.Add(new(nameof(OtherNames), "Remove the other names, or clear \"I have used no other name\"."));
        }
        else if (OtherNames.Count > MaxOtherNames)
        {
            errors.Add(new(nameof(OtherNames), $"List at most {MaxOtherNames} other names."));
        }
        else
        {
            foreach (var name in OtherNames)
            {
                TextRules.Check(errors, nameof(OtherNames), "Each other name", name, 1, 200);
            }
        }
    }

    private void CheckBirth(List<ValidationError> errors, DateOnly productionDate, DateOnly today)
    {
        if (DateOfBirth is not { } born)
        {
            errors.Add(new(nameof(DateOfBirth), "Enter your date of birth as YYYY-MM-DD."));
            return;
        }

        if (born <= EarliestBirth || born > today)
        {
            errors.Add(new(nameof(DateOfBirth), "Enter a date of birth after 1900-01-01 that is not in the future."));
            return;
        }

        var adult = Birthday(born, AdultAge);
        // A production date in the future must not let someone who is under age today submit.
        if (adult > today || adult > productionDate)
        {
            errors.Add(new(nameof(DateOfBirth),
                $"You must be at least {AdultAge} today and on the date of original production."));
        }
    }

    /// <summary>
    /// What would now disqualify a signed record if the date of original production were the one given.
    /// </summary>
    public IReadOnlyList<string> ProblemsFor(DateOnly productionDate)
    {
        var problems = new List<string>();
        if (DateOfBirth is { } born && Birthday(born, AdultAge) > productionDate)
        {
            problems.Add($"The performer was under {AdultAge} on the date of original production.");
        }

        if (IdExpiry is { } expiry && expiry < productionDate)
        {
            problems.Add("The ID had expired by the date of original production.");
        }

        return problems;
    }

    private void CheckIdentity(List<ValidationError> errors, DateOnly productionDate)
    {
        if (IdType is not { } type || !Enum.IsDefined(type))
        {
            errors.Add(new(nameof(IdType), "Choose the type of ID."));
        }

        TextRules.Check(errors, nameof(IdNumber), "ID number", IdNumber, 1, 50);
        if (IdNumber.Any(c => !char.IsLetterOrDigit(c) && c is not (' ' or '-')))
        {
            errors.Add(new(nameof(IdNumber), "ID number may hold only letters, digits, spaces, and hyphens."));
        }

        if (!Countries.IsValid(IdCountry))
        {
            errors.Add(new(nameof(IdCountry), "ID issuing country must be a two-letter country code."));
        }

        if (IdExpiry is not { } expiry)
        {
            errors.Add(new(nameof(IdExpiry), "Enter the ID expiry date as YYYY-MM-DD."));
        }
        else if (expiry < productionDate)
        {
            errors.Add(new(nameof(IdExpiry), "The ID must not expire before the date of original production."));
        }
    }

    private void CheckSocialAccounts(List<ValidationError> errors)
    {
        if (SocialAccounts.Count > MaxSocialAccounts)
        {
            errors.Add(new(nameof(SocialAccounts), $"List at most {MaxSocialAccounts} social media accounts."));
            return;
        }

        foreach (var social in SocialAccounts)
        {
            TextRules.Check(errors, nameof(SocialAccounts), "Social media platform", social.Platform, 1, 50);
            TextRules.Check(errors, nameof(SocialAccounts), "Social media account", social.Account, 1, 100);
            if (social.Url.Length > 0 && !WebUrl.IsValid(social.Url))
            {
                errors.Add(new(nameof(SocialAccounts), "A social media URL must be an absolute http or https address."));
            }
        }
    }
}

public enum ImageKind
{
    IdFront = 1,
    IdBack = 2,

    /// <summary>The performer's face together with the front of the ID.</summary>
    Face = 3,
}

public static class RequiredImages
{
    /// <summary>The ID back is needed unless the ID is a passport (REQ-IMG-1, REQ-IMG-2).</summary>
    public static IReadOnlyList<ValidationError> Check(IdType? idType, IReadOnlySet<ImageKind> present)
    {
        var errors = new List<ValidationError>();
        if (!present.Contains(ImageKind.IdFront))
        {
            errors.Add(new(nameof(ImageKind.IdFront), "Add a photo of the front of your ID."));
        }

        if (idType is not null and not IdType.Passport && !present.Contains(ImageKind.IdBack))
        {
            errors.Add(new(nameof(ImageKind.IdBack), "Add a photo of the back of your ID."));
        }

        if (!present.Contains(ImageKind.Face))
        {
            errors.Add(new(nameof(ImageKind.Face), "Add a photo showing your face with the front of your ID."));
        }

        return errors;
    }
}
