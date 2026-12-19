using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Dashboard;
using SmartBudget.Desktop.Controls;
using SmartBudget.Desktop.Services;
using SmartBudget.Domain.Accounts;
using SmartBudget.Infrastructure;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>One level for one row: what to pay to get there, and what is left afterwards.</summary>
public sealed class UtilizationCellViewModel(UtilizationTarget target, long limitCents)
{
    public bool IsMet => target.IsMet;
    public bool IsDue => !target.IsMet;
    public string PaymentText => Money(target.PaymentCents);
    public string AfterText => $"leaves {Money(target.BalanceAfterCents)}";

    public string Tip => target.IsMet
        ? $"Already at or under {target.Percent}%: up to {Money(CreditUtilization.BalanceAt(limitCents, target.Percent))} can be owed at this level."
        : $"Pay {Money(target.PaymentCents)} to owe {Money(target.BalanceAfterCents)}, which is {target.Percent}% of the {Money(limitCents)} limit.";

    internal static string Money(long cents) => (cents / 100m).ToString("C", CultureInfo.CurrentCulture);
}

/// <summary>A credit card: what is owed against its limit, and the payment for each level.</summary>
public sealed class CardUtilizationRowViewModel(CardUtilization card, Func<long, Task> onOpen)
{
    public string Name => card.Name;
    public bool HasLimit => card.LimitCents is not null;
    public bool IsChargeCard => card.IsChargeCard;

    /// <summary>A credit card whose limit has not been entered yet.</summary>
    public bool NoLimit => !HasLimit && !IsChargeCard;
    public string OwedText => UtilizationCellViewModel.Money(card.OwedCents);
    public string LimitText => card.LimitCents is { } l ? $"of {UtilizationCellViewModel.Money(l)}"
        : card.IsChargeCard ? "Charge card" : "No limit set";
    public string PercentText => CreditUtilizationViewModel.PercentText(card.Percent);
    public double Fraction => (double)(card.Percent ?? 0) / 100;
    public MeterTone Tone => CreditUtilizationViewModel.ToneFor(card.Percent);

    public IReadOnlyList<UtilizationCellViewModel> Cells { get; } =
        card.Targets.Select(t => new UtilizationCellViewModel(t, card.LimitCents ?? 0)).ToArray();

    public IAsyncRelayCommand OpenCommand { get; } = new AsyncRelayCommand(() => onOpen(card.AccountId));
}

/// <summary>A totals row across every card with a limit.</summary>
public sealed class UtilizationSummaryRowViewModel(string label, string description, IReadOnlyList<UtilizationCellViewModel> cells)
{
    public string Label { get; } = label;
    public string Description { get; } = description;
    public IReadOnlyList<UtilizationCellViewModel> Cells { get; } = cells;
}

/// <summary>Credit cards against their limits, and what it takes to bring utilization down to set levels.</summary>
public sealed partial class CreditUtilizationViewModel(
    DashboardService dashboard,
    IAccountRepository accounts,
    IAppStateStore appState,
    IDialogService dialogs,
    INavigator navigator) : PageViewModel
{
    public override string Title => "Credit utilization";

    /// <summary>Column headings: "75%", "49%", …</summary>
    public IReadOnlyList<string> Levels { get; } = CreditUtilization.Levels.Select(l => $"{l}%").ToArray();

    public ObservableCollection<CardUtilizationRowViewModel> Cards { get; } = [];
    public ObservableCollection<UtilizationSummaryRowViewModel> SummaryRows { get; } = [];

    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private bool _hasCards;
    [ObservableProperty] private bool _hasSummary;

    /// <summary>Shown when some cards have no limit, so they are missing from the totals.</summary>
    [ObservableProperty] private string? _missingLimitNote;

    [ObservableProperty] private string _totalOwedText = string.Empty;
    [ObservableProperty] private string _totalLimitText = string.Empty;
    [ObservableProperty] private string _totalPercentText = string.Empty;
    [ObservableProperty] private double _totalFraction;
    [ObservableProperty] private MeterTone _totalTone;

    // ---- Adding a card by hand, for one with no statements to import ----
    [ObservableProperty] private bool _isAddingCard;
    [ObservableProperty] private string _newCardName = string.Empty;
    [ObservableProperty] private string _newCardOwed = string.Empty;
    [ObservableProperty] private string _newCardLimit = string.Empty;

    /// <summary>A charge card has no preset limit, so the form does not ask for one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewCardIsCredit))]
    private bool _newCardIsCharge;

    public bool NewCardIsCredit => !NewCardIsCharge;

    [RelayCommand]
    private void SetNewCardIsCharge(string value) => NewCardIsCharge = bool.Parse(value);
    [ObservableProperty] private string? _newCardMessage;

    [RelayCommand]
    private void StartAddCard()
    {
        NewCardName = NewCardOwed = NewCardLimit = string.Empty;
        NewCardMessage = null;
        NewCardIsCharge = false;
        IsAddingCard = true;
    }

    [RelayCommand]
    private void CancelAddCard() => IsAddingCard = false;

    [RelayCommand]
    private async Task AddCardAsync()
    {
        var name = NewCardName.Trim();
        if (name.Length == 0)
        {
            NewCardMessage = "Give the card a name.";
            return;
        }
        if (name.Length > 80)
        {
            NewCardMessage = "Keep the name under 80 characters.";
            return;
        }
        if (!TryAmount(NewCardOwed, allowZero: true, out var owed))
        {
            NewCardMessage = "Enter the balance owed as an amount, such as 1250.50. Leave it empty for nothing owed.";
            return;
        }
        long? limit = null;
        if (NewCardIsCredit && NewCardLimit.Trim().Length > 0)
        {
            if (!TryAmount(NewCardLimit, allowZero: false, out var l))
            {
                NewCardMessage = "Enter the credit limit as an amount above zero, such as 5000.";
                return;
            }
            limit = l;
        }

        try
        {
            // Money owed is a negative balance.
            await accounts.CreateManualAsync(name, NewCardIsCharge ? AccountKind.ChargeCard : AccountKind.CreditCard, -owed, limit, CancellationToken.None);
            IsAddingCard = false;
            appState.NotifyAccountsChanged(); // the sidebar lists the new card
            await OnNavigatedToAsync(new NavigationContext());
        }
        catch (Exception ex)
        {
            AppLog.Error("CreditUtilization", "Caught exception", ex);
            await dialogs.ShowErrorAsync("Error adding the credit card", ex.Message);
        }
    }

    private static bool TryAmount(string text, bool allowZero, out long cents)
    {
        cents = 0;
        var typed = text.Trim();
        if (typed.Length == 0) return allowZero;
        if (!decimal.TryParse(typed, NumberStyles.Currency, CultureInfo.CurrentCulture, out var amount)
            || amount < 0 || amount > 100_000_000m || (amount == 0 && !allowZero))
            return false;
        cents = (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
        return true;
    }

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var snapshot = await dashboard.GetAsync(today, CancellationToken.None);
        var s = CreditUtilization.Build(snapshot.Accounts);
        string Money(long cents) => UtilizationCellViewModel.Money(cents);

        Cards.Clear();
        foreach (var c in s.Cards) Cards.Add(new CardUtilizationRowViewModel(c, OpenAccountAsync));
        HasCards = s.Cards.Count > 0;
        HasSummary = s.CardsWithLimit > 0;

        var count = s.Cards.Count == 1 ? "1 card" : $"{s.Cards.Count} cards";
        Summary = !HasCards ? "No credit cards yet"
            : !HasSummary ? (s.CardsWithoutLimit > 0
                ? $"{count}  •  Set a credit limit to see utilization"
                : $"{count}  •  Charge cards have no limit, so there is no utilization to show")
            : $"{count}  •  {Money(s.OwedCents)} owed of {Money(s.LimitCents)}  •  {PercentText(s.Percent)} used";

        MissingLimitNote = s.CardsWithoutLimit == 0 ? null
            : (s.CardsWithoutLimit == 1 ? "1 card has" : $"{s.CardsWithoutLimit} cards have")
              + " no credit limit, so it is left out of the totals. Open the card and set the limit under Account settings.";

        TotalOwedText = Money(s.OwedCents);
        TotalLimitText = $"of {Money(s.LimitCents)}";
        TotalPercentText = PercentText(s.Percent);
        TotalFraction = (double)(s.Percent ?? 0) / 100;
        TotalTone = ToneFor(s.Percent);

        SummaryRows.Clear();
        if (HasSummary)
        {
            SummaryRows.Add(new UtilizationSummaryRowViewModel(
                "Every card at this level",
                "Each card paid down on its own",
                s.EachCardTargets.Select(t => new UtilizationCellViewModel(t, s.LimitCents)).ToArray()));
            SummaryRows.Add(new UtilizationSummaryRowViewModel(
                "Combined at this level",
                "Total owed against total limit, paid on any card",
                s.CombinedTargets.Select(t => new UtilizationCellViewModel(t, s.LimitCents)).ToArray()));
        }
    }

    [RelayCommand]
    private Task OpenImportAsync() => navigator.NavigateToAsync(PageKey.Import, new NavigationContext());

    private Task OpenAccountAsync(long accountId) =>
        navigator.NavigateToAsync(PageKey.Transactions, new NavigationContext(AccountId: accountId));

    internal static string PercentText(decimal? percent) => percent is { } p
        ? (p is > 0 and < 1 ? "<1%" : $"{Math.Round(p, MidpointRounding.AwayFromZero):0}%")
        : "—";

    /// <summary>Under 30% is the usual advice; 75% and up is close to maxed out.</summary>
    internal static MeterTone ToneFor(decimal? percent) => percent switch
    {
        >= 75 => MeterTone.Over,
        >= 30 => MeterTone.Warning,
        _ => MeterTone.Normal,
    };
}
