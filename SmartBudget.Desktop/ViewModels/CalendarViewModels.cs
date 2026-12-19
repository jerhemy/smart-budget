using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;
using SmartBudget.Application.Categories;
using SmartBudget.Application.Services;
using SmartBudget.Domain.Transactions;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>One transaction, shown both as a line in a calendar cell and as a row in the day panel.</summary>
public sealed partial class TransactionLineViewModel : ViewModelBase
{
    public TransactionLineViewModel(TransactionRow row, ResolvedCategory category, Action<TransactionLineViewModel> onSelect)
    {
        Category = category;
        Id = row.Id;
        Date = row.Date;
        Description = row.Description ?? string.Empty;
        Memo = row.Memo ?? string.Empty;
        Amount = row.AmountCents / 100m;
        Source = row.Source;
        SelectCommand = new RelayCommand(() => onSelect(this));
    }

    public long Id { get; }
    public DateOnly Date { get; }
    public string Description { get; }
    public string Memo { get; }
    public bool HasMemo => Memo.Length > 0;
    public decimal Amount { get; }
    public string Source { get; }

    /// <summary>Only manually-entered transactions can be edited or deleted; imported ones come from the bank.</summary>
    public bool IsManual => string.Equals(Source, "Manual", StringComparison.OrdinalIgnoreCase);

    /// <summary>Forecast from a recurring pattern, not a real transaction.</summary>
    public bool IsProjected => string.Equals(Source, RecurringService.ProjectedSource, StringComparison.Ordinal);

    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;

    public IRelayCommand SelectCommand { get; }

    [ObservableProperty] private bool _isSelected;

    public ResolvedCategory Category { get; }
    public bool ShowCategory => !IsProjected;
    public bool IsUncategorized => Category.Category is null;
    public string CategoryText => Category.Category?.Name ?? "Uncategorized";
    public string CategoryTip => Category.Source switch
    {
        CategorySource.Manual => $"{Category.Category?.DisplayName} (set for this transaction)",
        CategorySource.MerchantRule => $"{Category.Category?.DisplayName} (your rule for this merchant)",
        CategorySource.Automatic or CategorySource.RecurringDeposit => $"{Category.Category?.DisplayName} (automatic)",
        _ => "No category yet",
    };
}

/// <summary>One cell of the month grid.</summary>
public sealed partial class CalendarDayViewModel : ViewModelBase
{
    public CalendarDayViewModel(
        DateOnly date,
        bool isInMonth,
        bool isToday,
        bool isForecast,
        long? endingBalanceCents,
        long depositsCents,
        long chargesCents,
        IReadOnlyList<TransactionRow> rows,
        Func<TransactionRow, ResolvedCategory> categorize,
        Action<CalendarDayViewModel, TransactionLineViewModel?> onSelect)
    {
        Date = date;
        IsInMonth = isInMonth;
        IsToday = isToday;
        IsForecast = isForecast;
        EndingBalance = endingBalanceCents / 100m;
        Deposits = depositsCents / 100m;
        Charges = chargesCents / 100m;
        Lines = rows.Select(r => new TransactionLineViewModel(r, categorize(r), line => onSelect(this, line))).ToArray();
        SelectCommand = new RelayCommand(() => onSelect(this, null));
    }

    public DateOnly Date { get; }
    public int DayNumber => Date.Day;
    public bool IsInMonth { get; }
    public bool IsOutsideMonth => !IsInMonth;
    public bool IsToday { get; }

    /// <summary>After the last statement date: the balance is a projection.</summary>
    public bool IsForecast { get; }

    public decimal? EndingBalance { get; }
    public bool HasBalance => EndingBalance.HasValue;

    /// <summary>On a credit card a balance below $0 is what is owed, so it is not shown as an overdraft.</summary>
    public bool IsCreditCard { get; init; }

    /// <summary>The card's credit limit, when the user has set one.</summary>
    public decimal? CreditLimit { get; init; }

    /// <summary>
    /// The running figure shown for the day. A bank account shows its balance. A credit card shows the balance
    /// owed the way a card statement does: a positive amount, or a negative one when the card is in credit.
    /// </summary>
    public decimal? ShownBalance => IsCreditCard ? -EndingBalance : EndingBalance;
    public string BalanceLabel => IsCreditCard ? "Balance owed" : "Balance";
    public string BalanceText => ShownBalance is { } b
        ? (IsForecast ? "≈ " : "") + b.ToString("C", CultureInfo.CurrentCulture)
        : string.Empty;
    public bool IsBalancePositive => EndingBalance > 0;

    /// <summary>What is left of the limit at the end of the day; null without a limit.</summary>
    public decimal? AvailableCredit => IsCreditCard && CreditLimit is { } limit ? limit + EndingBalance : null;
    public bool HasAvailableCredit => AvailableCredit.HasValue;
    public string AvailableCreditText => AvailableCredit is { } a
        ? (IsForecast ? "≈ " : "") + a.ToString("C", CultureInfo.CurrentCulture)
        : string.Empty;
    public bool IsOverLimit => AvailableCredit < 0;

    /// <summary>Red for an overdrawn bank account or a card over its limit, never for money owed within the limit.</summary>
    public bool IsBalanceNegative => IsCreditCard ? IsOverLimit : EndingBalance < 0;

    public decimal Deposits { get; }
    public decimal Charges { get; }

    public IReadOnlyList<TransactionLineViewModel> Lines { get; }

    public IRelayCommand SelectCommand { get; }

    [ObservableProperty] private bool _isSelected;
}
