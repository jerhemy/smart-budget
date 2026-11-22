using Avalonia.Threading;

namespace SmartBudget.Desktop.Services;

public interface IAppStateStore
{
    /// <summary>Raised (on the UI thread) when the accounts list should be refreshed.</summary>
    event EventHandler? AccountsChanged;

    void NotifyAccountsChanged();
}

public sealed class AppStateStore : IAppStateStore
{
    public event EventHandler? AccountsChanged;

    public void NotifyAccountsChanged() =>
        Dispatcher.UIThread.Post(() => AccountsChanged?.Invoke(this, EventArgs.Empty));
}
