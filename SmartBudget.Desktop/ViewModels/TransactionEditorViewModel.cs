using SmartBudget.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Domain.Abstractions.Infrastructure;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>Add/edit dialog for a manual transaction (replaces AddTransactionForm).</summary>
public sealed partial class TransactionEditorViewModel : ViewModelBase
{
    private readonly ITransactionRepository _transactions;
    private readonly long _accountId;
    private readonly long? _transactionId;

    public TransactionEditorViewModel(
        ITransactionRepository transactions,
        long accountId,
        DateOnly date,
        IReadOnlyList<Category> categories,
        long? transactionId = null,
        string? description = null,
        string? memo = null,
        decimal? amount = null,
        long? categoryId = null)
    {
        CategoryOptions = CategoryOption.Build(categories);
        _selectedCategory = CategoryOptions.FirstOrDefault(o => o.Id == categoryId) ?? CategoryOption.None;
        _transactions = transactions;
        _accountId = accountId;
        _transactionId = transactionId;

        _date = date.ToDateTime(TimeOnly.MinValue);
        _description = description ?? string.Empty;
        _memo = memo ?? string.Empty;
        _amountText = amount?.ToString("0.00") ?? string.Empty;
    }

    public string Heading => _transactionId.HasValue ? "Edit Transaction" : "Add Transaction";

    /// <summary>Raised with true after a successful save, false on cancel.</summary>
    public event Action<bool>? CloseRequested;

    [ObservableProperty] private DateTime? _date;
    [ObservableProperty] private string _description;
    [ObservableProperty] private string _memo;
    [ObservableProperty] private string _amountText;
    [ObservableProperty] private string _error = string.Empty;

    public IReadOnlyList<CategoryOption> CategoryOptions { get; }

    /// <summary>Leave on "Uncategorized" to let merchant and built-in rules decide.</summary>
    [ObservableProperty] private CategoryOption _selectedCategory;

    [RelayCommand]
    private async Task SaveAsync()
    {
        Error = string.Empty;

        var description = Description.Trim();
        if (string.IsNullOrWhiteSpace(description))
        {
            Error = "Description is required.";
            return;
        }

        if (!decimal.TryParse(AmountText.Trim(), out var amount))
        {
            Error = "Please enter a valid amount (e.g. 12.50 or -25.00).";
            return;
        }

        if (Date is null)
        {
            Error = "Please choose a date.";
            return;
        }

        try
        {
            await _transactions.SaveManualAsync(
                _transactionId, _accountId, DateOnly.FromDateTime(Date.Value),
                description, Memo.Trim(), amount, SelectedCategory.Id, CancellationToken.None);

            CloseRequested?.Invoke(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("TransactionEditor", "Caught exception", ex);
            Error = $"Failed to save: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}
