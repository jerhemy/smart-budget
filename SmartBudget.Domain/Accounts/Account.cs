namespace SmartBudget.Domain.Accounts;

public sealed record Account {
    public long Id { get; init; }

    /// <summary>What the app shows. Starts as <see cref="OriginalName"/>; the user can change it.</summary>
    public required string Name { get; init; }
    public long OpeningBalanceCents { get; init; } = 0;
    public required string CurrencyCode { get; init; }
    public bool IsActive { get; init; }
    public DateTime CreatedUtc { get; init; }

    /// <summary>
    /// The bank's identity for the account, which statements are matched on:
    /// "BANK|{bank id}|{account number}|{type}" or "CC||{account number}|CREDITCARD". Null for accounts not created by an import.
    /// </summary>
    public string? ExternalKey { get; init; }

    /// <summary>
    /// The name the account was given when it was first imported ("CHECKING - *****6789"), rebuilt from
    /// <see cref="ExternalKey"/> so it survives a rename. Null when the account has no bank identity.
    /// </summary>
    public string? OriginalName
    {
        get
        {
            var parts = ExternalKey?.Split('|');
            return parts is { Length: 4 } && parts[2].Length > 0 ? ImportName(parts[3], parts[2]) : null;
        }
    }

    public bool IsRenamed => OriginalName is { } original && original != Name;

    /// <summary>Name for a newly imported account: its type and the account number with all but the last four digits masked.</summary>
    public static string ImportName(string accountType, string accountNumber)
    {
        const int keep = 4;
        var masked = accountNumber.Length <= keep
            ? accountNumber
            : new string('*', accountNumber.Length - keep) + accountNumber[^keep..];
        return $"{accountType} - {masked}";
    }
}
