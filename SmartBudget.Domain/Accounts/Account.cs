namespace SmartBudget.Domain.Accounts;

/// <summary>How an account's balance is read.</summary>
public enum AccountKind
{
    /// <summary>Money held: checking, savings. Below $0 is an overdraft.</summary>
    Bank,

    /// <summary>Money owed: a credit card or line of credit. Below $0 is the amount owed.</summary>
    CreditCard,

    /// <summary>
    /// A card with no preset spending limit, paid in full each month. Money owed like a credit card,
    /// but with no limit there is no utilization to work out. Only ever chosen by the user.
    /// </summary>
    ChargeCard,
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
    public bool IsCreditCard => (KindOverride ?? DetectedKind) is AccountKind.CreditCard or AccountKind.ChargeCard;

    /// <summary>A card with no preset limit: counted as a card, left out of anything measured against a limit.</summary>
    public bool IsChargeCard => KindOverride == AccountKind.ChargeCard;

    /// <summary>
    /// The most that can be owed on a credit card or line of credit, entered by the user. With it the app shows
    /// available credit (limit plus the balance, which is negative while money is owed) instead of the amount owed.
    /// </summary>
    public long? CreditLimitCents { get; init; }

    /// <summary>The limit, when this is a credit card that has one. A limit left on a bank account is ignored.</summary>
    public long? EffectiveCreditLimitCents => IsCreditCard && !IsChargeCard && CreditLimitCents is > 0 ? CreditLimitCents : null;

    /// <summary>Where the bank's site is, so statements are a click away. Always an http(s) address.</summary>
    public string? WebsiteUrl { get; init; }

    /// <summary>
    /// Tidies a typed web address: "mybank.com/login" becomes "https://mybank.com/login".
    /// Returns null for anything that is not a web address, so only http(s) links are ever stored or opened.
    /// </summary>
    public static string? NormalizeWebsite(string? typed)
    {
        var text = typed?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 2000 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
               && uri.Host.Contains('.')
            ? uri.AbsoluteUri
            : null;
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
