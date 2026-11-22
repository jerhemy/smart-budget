using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBudget.Domain.Categories;

namespace SmartBudget.Desktop.ViewModels;

/// <summary>A choice in a category drop-down; <see cref="Category"/> is null for "Uncategorized".</summary>
public sealed record CategoryOption(Category? Category)
{
    public static readonly CategoryOption None = new((Category?)null);
    public long? Id => Category?.Id;
    public string Text => Category?.DisplayName ?? "— Uncategorized —";
    public override string ToString() => Text;

    public static IReadOnlyList<CategoryOption> Build(IEnumerable<Category> categories) =>
        new[] { None }.Concat(categories.Select(c => new CategoryOption(c))).ToArray();
}

/// <summary>"Categorize transaction" dialog.</summary>
public sealed partial class CategorizeViewModel : ViewModelBase
{
    public CategorizeViewModel(string description, decimal amount, DateOnly date, IReadOnlyList<Category> categories, long? currentCategoryId)
    {
        Description = description;
        Details = $"{amount.ToString("C", CultureInfo.CurrentCulture)}  •  {date:MMM d, yyyy}";
        Options = CategoryOption.Build(categories);
        _selected = Options.FirstOrDefault(o => o.Id == currentCategoryId) ?? CategoryOption.None;
        _applyToMerchant = CanApplyToMerchant;
    }

    public string Description { get; }
    public string Details { get; }
    public IReadOnlyList<CategoryOption> Options { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyToMerchant))]
    private CategoryOption _selected;

    /// <summary>Save a merchant rule so all transactions from this merchant follow (default).</summary>
    [ObservableProperty] private bool _applyToMerchant;

    /// <summary>An initial balance is one-off: as a rule it would hide every later deposit with that description.</summary>
    public bool CanApplyToMerchant => Selected?.Category is not { IsInitialBalance: true };

    partial void OnSelectedChanged(CategoryOption? oldValue, CategoryOption newValue)
    {
        var wasAllowed = oldValue?.Category is not { IsInitialBalance: true };
        if (wasAllowed != CanApplyToMerchant) ApplyToMerchant = CanApplyToMerchant;
    }

    public event Action<bool>? CloseRequested;

    [RelayCommand] private void Save() => CloseRequested?.Invoke(true);
    [RelayCommand] private void Cancel() => CloseRequested?.Invoke(false);
}
