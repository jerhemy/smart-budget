using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Application.Abstractions;
using SmartBudget.Application.Parsers;
using SmartBudget.Desktop.Services;

namespace SmartBudget.Desktop.ViewModels;

public sealed record ImportPreviewRow(
    string Account,
    DateOnly Date,
    string Description,
    string Memo,
    decimal Amount,
    string CheckNumber,
    string Type)
{
    public bool IsPositive => Amount > 0;
    public bool IsNegative => Amount < 0;
}

/// <summary>Drop a QFX/OFX file, preview it, confirm the import (replaces ImportTransactions).</summary>
public sealed partial class ImportViewModel(
    IStatementImportService importService,
    IAppStateStore appState,
    IDialogService dialogs,
    SmartBudget.Infrastructure.IAccountRepository accounts,
    WatchFolderViewModel watch) : PageViewModel
{
    /// <summary>Accounts with a website saved: one click to the bank to download a statement.</summary>
    public ObservableCollection<AccountWebsiteLink> Websites { get; } = [];

    [ObservableProperty] private bool _hasWebsites;

    public override async Task OnNavigatedToAsync(NavigationContext context)
    {
        var all = await accounts.GetAllAsync(CancellationToken.None);
        Websites.Clear();
        foreach (var a in all)
            if (SmartBudget.Domain.Accounts.Account.NormalizeWebsite(a.WebsiteUrl) is { } url)
                Websites.Add(new AccountWebsiteLink(a.Name, url, dialogs));
        HasWebsites = Websites.Count > 0;
    }

    public WatchFolderViewModel Watch => watch;

    public static readonly IReadOnlyList<string> AllowedExtensions = [".qfx", ".ofx"];

    private string? _pendingFilePath;

    public override string Title => "Import Statements";

    public ObservableCollection<ImportPreviewRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDropState))]
    private bool _isPreviewState;

    public bool IsDropState => !IsPreviewState;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand), nameof(CancelCommand), nameof(BrowseCommand))]
    private bool _isBusy;

    [ObservableProperty] private string _status = string.Empty;

    public static bool IsAllowedFile(string path) =>
        AllowedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public async Task LoadFileAsync(string path)
    {
        if (!IsAllowedFile(path))
        {
            Status = $"Unsupported file type. Please choose a {string.Join(" or ", AllowedExtensions)} file.";
            return;
        }

        try
        {
            IsBusy = true;
            var statements = await new QfxParser().ParseAsync(path);

            Rows.Clear();
            foreach (var stmt in statements)
            {
                var account = Mask(stmt.AccountId);
                foreach (var t in stmt.Transactions)
                {
                    Rows.Add(new ImportPreviewRow(account, t.PostedDate, t.Name ?? "", t.Memo ?? "",
                        t.Amount, t.CheckNumber ?? "", t.Type ?? ""));
                }
            }

            _pendingFilePath = path;
            Status = $"Found {Rows.Count} transaction{(Rows.Count == 1 ? "" : "s")} in {Path.GetFileName(path)}";
            IsPreviewState = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Import", "Caught exception", ex);
            ResetToDropState();
            Status = $"Error parsing file: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanInteract() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task BrowseAsync()
    {
        var path = await dialogs.PickFileAsync("Select a bank statement", "Bank statements (QFX/OFX)",
            AllowedExtensions.Select(e => "*" + e).ToArray());
        if (path is not null)
            await LoadFileAsync(path);
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private async Task ConfirmAsync()
    {
        if (_pendingFilePath is null) return;

        try
        {
            IsBusy = true;
            var result = await importService.ImportStatementAsync(_pendingFilePath);
            appState.NotifyAccountsChanged();

            // Unlike the WinForms page (which cleared the message after 2s), keep the result visible.
            ResetToDropState();
            Status = $"Imported {result.Inserted}, skipped {result.SkippedAsDuplicate} duplicate{(result.SkippedAsDuplicate == 1 ? "" : "s")}.";
        }
        catch (Exception ex)
        {
            AppLog.Error("Import", "Caught exception", ex);
            Status = $"Import failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private void Cancel()
    {
        ResetToDropState();
        Status = string.Empty;
    }

    private void ResetToDropState()
    {
        _pendingFilePath = null;
        Rows.Clear();
        IsPreviewState = false;
    }

    private static string Mask(string? input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        return input.Length <= 4 ? input : new string('*', input.Length - 4) + input[^4..];
    }
}

/// <summary>A link to an account's bank website.</summary>
public sealed class AccountWebsiteLink(string name, string url, IDialogService dialogs)
{
    public string Name { get; } = name;
    public string Tip { get; } = $"Open {new Uri(url).Host} in your browser";

    public IAsyncRelayCommand OpenCommand { get; } = new AsyncRelayCommand(async () =>
    {
        if (!LinkOpener.Open(url))
            await dialogs.ShowErrorAsync("Could not open the website", "The browser could not be started for this address.");
    });
}
