namespace SmartBudget.Domain.Accounts;

/// <summary>How an account's balance is read.</summary>
public enum AccountKind
{
    /// <summary>Money held: checking, savings. Below $0 is an overdraft.</summary>
    Bank,

    /// <summary>Money owed: a credit card or line of credit. Below $0 is the amount owed.</summary>
    CreditCard,
}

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

    /// <summary>The user's own choice of kind, stored as the <see cref="AccountKind"/> name. Null means "work it out".</summary>
    public string? Kind { get; init; }

    /// <summary>The kind the user chose for this account, or null to follow <see cref="DetectedKind"/>.</summary>
    public AccountKind? KindOverride => Enum.TryParse<AccountKind>(Kind, ignoreCase: true, out var k) ? k : null;

    /// <summary>
    /// What the statements say: a credit card statement, or a bank statement for a line of credit, is money owed.
    /// Read from <see cref="ExternalKey"/>, so accounts imported before this distinction existed are covered too.
    /// </summary>
    public AccountKind DetectedKind
    {
        get
        {
            var parts = ExternalKey?.Split('|');
            return parts is { Length: 4 }
                   && (parts[0].Equals("CC", StringComparison.OrdinalIgnoreCase)
                       || parts[3].Equals("CREDITCARD", StringComparison.OrdinalIgnoreCase)
                       || parts[3].Equals("CREDITLINE", StringComparison.OrdinalIgnoreCase))
                ? AccountKind.CreditCard
                : AccountKind.Bank;
        }
    }

    /// <summary>Money owed rather than money held. A negative balance is what is owed, not an overdraft.</summary>
    public bool IsCreditCard => (KindOverride ?? DetectedKind) == AccountKind.CreditCard;

    /// <summary>
    /// The most that can be owed on a credit card or line of credit, entered by the user. With it the app shows
    /// available credit (limit plus the balance, which is negative while money is owed) instead of the amount owed.
    /// </summary>
    public long? CreditLimitCents { get; init; }

    /// <summary>The limit, when this is a credit card that has one. A limit left on a bank account is ignored.</summary>
    public long? EffectiveCreditLimitCents => IsCreditCard && CreditLimitCents is > 0 ? CreditLimitCents : null;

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
