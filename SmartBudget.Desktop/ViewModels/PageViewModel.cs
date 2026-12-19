namespace SmartBudget.Desktop.ViewModels;

public enum PageKey
{
    Dashboard,
    Accounts,
    CreditUtilization,
    Reports,
    Transactions,
    Import,
    Recurring,
    Categories,
    Budgets,
    Settings,
}

public sealed record NavigationContext(long? AccountId = null, object? Payload = null);

/// <summary>Payload asking the account calendar to open on a specific day (and optionally select a transaction).</summary>
public sealed record FocusDate(DateOnly Date, long? TransactionId = null);

/// <summary>Lets pages send the user elsewhere while keeping the side-nav selection in sync.</summary>
public interface INavigator
{
    Task NavigateToAsync(PageKey key, NavigationContext context);
}

/// <summary>Avalonia counterpart of the WinForms <c>IPage</c>: a view-model the shell can show.</summary>
public abstract class PageViewModel : ViewModelBase
{
    public abstract string Title { get; }

    /// <summary>Called every time the page becomes active.</summary>
    public virtual Task OnNavigatedToAsync(NavigationContext context) => Task.CompletedTask;

    /// <summary>Optional: allow the page to block navigation (unsaved changes, etc.).</summary>
    public virtual bool CanNavigateAway() => true;
}
