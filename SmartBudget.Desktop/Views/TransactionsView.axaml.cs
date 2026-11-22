using Avalonia.Controls;
using Avalonia.Input;
using SmartBudget.Desktop.ViewModels;

namespace SmartBudget.Desktop.Views;

public partial class TransactionsView : UserControl
{
    public TransactionsView() => InitializeComponent();

    private void OnDayTransactionDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is TransactionsViewModel vm && vm.EditTransactionCommand.CanExecute(null))
            vm.EditTransactionCommand.Execute(null);
    }
}
